using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace WorldBoxMcp
{
    // Loaded by the game's built-in ModLoader, which looks for "<DllName>.WorldBoxMod".
    // Runs a loopback-only server; every request is executed on the game's main thread.
    public class WorldBoxMod : MonoBehaviour
    {
        public const int Port = 47017;
        public const string ModVersion = "0.1.0";
        const string Tag = "[WorldBoxMcp] ";
        public static WorldBoxMod Instance;

        class Request
        {
            public JObject body;
            public string response;
            public Pending pending;
            public float deadline;
            public readonly ManualResetEventSlim done = new ManualResetEventSlim(false);
        }

        readonly ConcurrentQueue<Request> _queue = new ConcurrentQueue<Request>();
        readonly List<Request> _waiting = new List<Request>();
        // Per-frame jobs (camera moves, held powers). Each returns true when finished.
        readonly List<Func<bool>> _frameJobs = new List<Func<bool>>();
        TcpListener _listener;
        volatile bool _running;

        static bool _resolverRegistered;

        static void RegisterEmbeddedAssemblyResolver()
        {
            if (_resolverRegistered) return;
            _resolverRegistered = true;
            AppDomain.CurrentDomain.AssemblyResolve += (sender, args) =>
            {
                if (args.Name != null && args.Name.StartsWith("0Harmony", StringComparison.OrdinalIgnoreCase))
                {
                    using (Stream s = typeof(WorldBoxMod).Assembly.GetManifestResourceStream("WorldBoxMcp.0Harmony.dll"))
                    {
                        if (s == null) return null;
                        byte[] buf = new byte[s.Length];
                        int read = 0;
                        while (read < buf.Length)
                        {
                            int n = s.Read(buf, read, buf.Length - read);
                            if (n <= 0) break;
                            read += n;
                        }
                        return Assembly.Load(buf);
                    }
                }
                return null;
            };
        }

        void Awake()
        {
            Instance = this;
            try
            {
                RegisterEmbeddedAssemblyResolver();
                Application.runInBackground = true;
                CoreTools.Register();
                SafetyTools.Snapshot();
                _running = true;
                // HttpListener and IPAddress.Parse are reported not to work in this game's Mono; TcpListener on Loopback does.
                _listener = new TcpListener(IPAddress.Loopback, Port);
                _listener.Start();
                new Thread(AcceptLoop) { IsBackground = true, Name = "WorldBoxMcp-accept" }.Start();
                Debug.Log(Tag + "v" + ModVersion + " loaded, " + Registry.Ordered.Count + " tools, listening on 127.0.0.1:" + Port);
            }
            catch (Exception e)
            {
                // Debug.Log, not LogError: a logged error opens the in-game console.
                Debug.Log(Tag + "failed to start: " + e);
            }
        }

        void OnDestroy()
        {
            _running = false;
            try { _listener?.Stop(); } catch { }
        }

        public void AddFrameJob(Func<bool> job) { _frameJobs.Add(job); }

        void AcceptLoop()
        {
            while (_running)
            {
                try
                {
                    TcpClient client = _listener.AcceptTcpClient();
                    new Thread(() => ClientLoop(client)) { IsBackground = true, Name = "WorldBoxMcp-client" }.Start();
                }
                catch
                {
                    if (!_running) return;
                }
            }
        }

        // Protocol: one JSON object per line in, one JSON object per line out.
        //   {"id":1,"cmd":"manifest"}
        //   {"id":2,"cmd":"call","tool":"status","args":{}}
        void ClientLoop(TcpClient client)
        {
            try
            {
                using (client)
                using (NetworkStream stream = client.GetStream())
                using (var reader = new StreamReader(stream, new UTF8Encoding(false)))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)) { NewLine = "\n", AutoFlush = true })
                {
                    string line;
                    while (_running && (line = reader.ReadLine()) != null)
                    {
                        if (line.Length == 0) continue;
                        var req = new Request();
                        try { req.body = JObject.Parse(line); }
                        catch (Exception e)
                        {
                            writer.WriteLine(Error(null, "bad json: " + e.Message));
                            continue;
                        }
                        _queue.Enqueue(req);
                        req.done.Wait();
                        writer.WriteLine(req.response);
                    }
                }
            }
            catch { }
        }

        // Set once a client has used the server in this run of the game. Until then the mod changes nothing.
        public static bool SessionActive;
        public static bool AllowAutosaves;

        // Frames per second, smoothed over roughly the last half second.
        public static float Fps;
        // The last few thousand frames: when each was drawn and how long it took.
        public const int FrameLog = 4096;
        public static readonly float[] FrameAt = new float[FrameLog];
        public static readonly float[] FrameMs = new float[FrameLog];
        public static int FrameIndex;

        void Update()
        {
            FrameAt[FrameIndex % FrameLog] = Time.realtimeSinceStartup; FrameMs[FrameIndex % FrameLog] = Time.unscaledDeltaTime * 1000f; FrameIndex++;
            if (Time.unscaledDeltaTime > 0f) Fps = Fps <= 0f ? 1f / Time.unscaledDeltaTime : Mathf.Lerp(Fps, 1f / Time.unscaledDeltaTime, 0.06f);
            DeterminismTools.OnFrameUpdate(false);
            int budget = 64;
            while (budget-- > 0 && _queue.TryDequeue(out Request req))
            {
                SessionActive = true;
                Begin(req);
            }
            // Test and video worlds must not fill the player's autosave folder (the game deletes the oldest past 30).
            // In memory only, and only once a client is using the server: the player's saved setting is untouched,
            // and the game re-applies it by itself now and then, hence every frame.
            if (SessionActive && !AllowAutosaves && Config.autosaves) Config.autosaves = false;

            for (int i = _waiting.Count - 1; i >= 0; i--)
            {
                Request req = _waiting[i];
                try
                {
                    JToken result = req.pending.Poll();
                    if (result != null) { Finish(req, Ok(req.body["id"], result)); _waiting.RemoveAt(i); }
                    else if (Time.realtimeSinceStartup > req.deadline)
                    {
                        Finish(req, Error(req.body["id"], "timed out after " + req.pending.TimeoutSeconds + "s waiting for " + req.pending.What));
                        _waiting.RemoveAt(i);
                    }
                }
                catch (Exception e)
                {
                    Finish(req, Error(req.body["id"], Describe(e)));
                    _waiting.RemoveAt(i);
                }
            }
        }

        void LateUpdate()
        {
            DeterminismTools.OnFrameUpdate(true);
            for (int i = _frameJobs.Count - 1; i >= 0; i--)
            {
                bool finished;
                try { finished = _frameJobs[i](); }
                catch (Exception e) { finished = true; Debug.Log(Tag + "frame job failed: " + Describe(e)); }
                if (finished) _frameJobs.RemoveAt(i);
            }
        }

        // Not named Start: Unity treats a method called Start as its own message and logs an error if it takes parameters.
        void Begin(Request req)
        {
            JToken id = req.body["id"];
            try
            {
                string cmd = (string)req.body["cmd"];
                if (cmd == "manifest")
                {
                    Finish(req, Ok(id, new JObject { ["mod_version"] = ModVersion, ["game_version"] = Application.version, ["tools"] = Registry.Manifest() }));
                    return;
                }
                if (cmd != "call") throw new ArgumentException("unknown cmd: " + cmd);
                string name = (string)req.body["tool"];
                if (name == null || !Registry.Tools.TryGetValue(name, out Tool tool)) throw new ArgumentException("unknown tool: " + name);
                if (tool.NeedsWorld && !Game.WorldReady()) throw new InvalidOperationException("the world is not ready (loading: " + SmoothLoader.latest_called_id + "); call wait_ready first");
                object result = Registry.Invoke(tool, req.body["args"] as JObject ?? new JObject());
                if (result is Pending pending)
                {
                    req.pending = pending;
                    req.deadline = Time.realtimeSinceStartup + pending.TimeoutSeconds;
                    _waiting.Add(req);
                    return;
                }
                Finish(req, Ok(id, (JToken)result ?? JValue.CreateNull()));
            }
            catch (Exception e)
            {
                Finish(req, Error(id, Describe(e)));
            }
        }

        static void Finish(Request req, string response)
        {
            req.response = response;
            req.done.Set();
        }

        public static string Describe(Exception e)
        {
            if (e is TargetInvocationException && e.InnerException != null) e = e.InnerException;
            if (e is GameBindingException) return e.Message;
            if (e is MissingMemberException || e is TypeLoadException)
                return "not available on this game version: " + e.Message;
            string text = e.GetType().Name + ": " + e.Message;
            // An unexpected failure on a game version the mod was not built for is most likely caused by the update.
            if (!Bind.VersionMatches) text += " (the game is version " + Bind.GameVersion + ", the mod was built for " + Bind.SupportedGameVersion + "; see the compatibility tool)";
            return text;
        }

        static string Ok(JToken id, JToken result)
        {
            return new JObject { ["id"] = id, ["ok"] = true, ["result"] = result }.ToString(Newtonsoft.Json.Formatting.None);
        }

        static string Error(JToken id, string message)
        {
            return new JObject { ["id"] = id, ["ok"] = false, ["error"] = message }.ToString(Newtonsoft.Json.Formatting.None);
        }
    }

    public static class Game
    {
        public static bool WorldReady()
        {
            return Config.game_loaded && MapBox.instance != null && !SmoothLoader.isLoading();
        }

        public static MoveCamera Camera()
        {
            var mc = Bind.MoveCameraInstance.Get() as MoveCamera;
            if (mc == null) throw new InvalidOperationException("camera is not ready");
            return mc;
        }

        public static WorldTile Tile(int x, int y)
        {
            if (x < 0 || y < 0 || x >= MapBox.width || y >= MapBox.height)
                throw new ArgumentException("tile (" + x + "," + y + ") is outside the map, which is " + MapBox.width + "x" + MapBox.height);
            return MapBox.instance.GetTile(x, y);
        }
    }
}
