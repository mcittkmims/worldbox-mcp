using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace WorldBoxMcp
{
    // Timed sequences for recorded shots, and the game window's shape.
    public static class ShotTools
    {
        static bool _running;

        public static void Register()
        {
            Registry.Add("run_timeline", "Run a timed sequence inside the game: each step calls another tool at a set second, on the exact frame. Use it for anything that must happen on cue (camera moves, powers, speed changes). The MCP server's run_shot records video around it.", false, a => RunTimeline(a),
                P.Objs("steps", "Steps: {\"at\": seconds from start, \"tool\": tool name, \"args\": {...}}. Example: [{\"at\":0,\"tool\":\"pause\",\"args\":{\"paused\":false}},{\"at\":2,\"tool\":\"use_power\",\"args\":{\"id\":\"lightning\",\"x\":100,\"y\":90}}]", true),
                P.Num("duration", "Total seconds (default: the last step's time plus 1)."),
                P.Bool("pause_after", "Pause the world when the sequence ends (default true)."));
            Registry.Add("frame_stats", "How smoothly the game itself has been drawing: frame count, average rate and every slow frame over the last seconds. Use it to tell a stutter in the game from a stutter in the recording.", false, a => FrameStats(Args.Num(a, "seconds", 10f), Args.Num(a, "slow_ms", 27f)),
                P.Num("seconds", "How far back to look (default 10, at most about 60)."), P.Num("slow_ms", "Frames longer than this count as slow (default 27)."));
            Registry.Add("get_window", "Show the game window's size and whether it is fullscreen.", false, a => GetWindow());
            Registry.Add("set_window", "Make the game fullscreen, or a window of a given size. A tall window (for example 9:16) gives vertical video and the game lays its interface out for it.", false, a => SetWindow(a),
                P.Bool("fullscreen", "true for fullscreen."), P.Int("width", "Window width in pixels."), P.Int("height", "Window height in pixels."),
                P.Str("shape", "Shortcut instead of width/height: vertical (9:16), square (1:1), wide (16:9). Sized to fit the screen."));
        }

        static JObject FrameStats(float seconds, float slowMs)
        {
            float now = Time.realtimeSinceStartup;
            int n = Math.Min(WorldBoxMod.FrameIndex, WorldBoxMod.FrameLog), frames = 0;
            float worst = 0f, total = 0f;
            var slow = new JArray();
            for (int k = n; k >= 1; k--)
            {
                int i = (WorldBoxMod.FrameIndex - k) % WorldBoxMod.FrameLog;
                float ago = now - WorldBoxMod.FrameAt[i];
                if (ago > seconds) continue;
                float ms = WorldBoxMod.FrameMs[i];
                frames++; total += ms; if (ms > worst) worst = ms;
                if (ms > slowMs && slow.Count < 60) slow.Add(new JObject { ["seconds_ago"] = Math.Round(ago, 2), ["ms"] = Math.Round(ms) });
            }
            return new JObject { ["seconds"] = seconds, ["frames"] = frames, ["average_fps"] = total > 0 ? Math.Round(frames * 1000f / total, 1) : 0, ["worst_frame_ms"] = Math.Round(worst), ["slow_frames"] = slow, ["focused"] = Application.isFocused, ["vsync"] = QualitySettings.vSyncCount, ["target_fps"] = Application.targetFrameRate };
        }

        sealed class Step { public float At; public string Tool; public JObject Args; public JObject Report; public Pending Pending; public float Deadline; public bool Started; }

        static object RunTimeline(JObject a)
        {
            if (_running) throw new InvalidOperationException("a timeline is already running");
            var arr = a["steps"] as JArray;
            if (arr == null || arr.Count == 0) throw new ArgumentException("steps must be a non-empty list");
            var steps = new List<Step>();
            foreach (JToken t in arr)
            {
                var o = t as JObject;
                if (o == null) throw new ArgumentException("each step must be an object with at, tool and args");
                string tool = (string)o["tool"];
                if (tool == null || !Registry.Tools.ContainsKey(tool)) throw new ArgumentException("unknown tool in step: " + tool);
                if (tool == "run_timeline" || tool == "quit_game") throw new ArgumentException(tool + " cannot be used inside a timeline");
                steps.Add(new Step { At = Math.Max(0f, o["at"] != null ? (float)o["at"] : 0f), Tool = tool, Args = o["args"] as JObject ?? new JObject() });
            }
            steps.Sort((p, q) => p.At.CompareTo(q.At));
            float duration = Args.Num(a, "duration", steps[steps.Count - 1].At + 1f);
            bool pauseAfter = Args.Bool(a, "pause_after", true);
            float start = Time.realtimeSinceStartup;
            int timelineFrames = 0;
            bool detClock = DeterminismTools.Enabled && DeterminismTools.Fps > 0;
            int errors = CoreTools.GameErrors();
            bool done = false;
            _running = true;
            WorldBoxMod.Instance.AddFrameJob(() =>
            {
                float now = detClock ? (timelineFrames / (float)DeterminismTools.Fps) : (Time.realtimeSinceStartup - start);
                timelineFrames++;
                bool waiting = false;
                foreach (Step s in steps)
                {
                    if (!s.Started && now >= s.At)
                    {
                        s.Started = true;
                        s.Report = new JObject { ["at"] = s.At, ["ran_at"] = Math.Round(now, 3), ["tool"] = s.Tool };
                        try
                        {
                            Tool tool = Registry.Tools[s.Tool];
                            if (tool.NeedsWorld && !Game.WorldReady()) throw new InvalidOperationException("the world is not ready");
                            object r = Registry.Invoke(tool, s.Args);
                            if (r is Pending) { s.Pending = (Pending)r; s.Deadline = Time.realtimeSinceStartup + s.Pending.TimeoutSeconds; }
                            else { s.Report["ok"] = true; s.Report["result"] = (JToken)r ?? JValue.CreateNull(); }
                        }
                        catch (Exception e) { s.Report["ok"] = false; s.Report["error"] = WorldBoxMod.Describe(e); }
                    }
                    if (s.Pending != null)
                    {
                        try
                        {
                            JToken r = s.Pending.Poll();
                            if (r != null) { s.Report["ok"] = true; s.Report["result"] = r; s.Pending = null; }
                            else if (Time.realtimeSinceStartup > s.Deadline) { s.Report["ok"] = false; s.Report["error"] = "timed out"; s.Pending = null; }
                        }
                        catch (Exception e) { s.Report["ok"] = false; s.Report["error"] = WorldBoxMod.Describe(e); s.Pending = null; }
                    }
                    if (!s.Started || s.Pending != null) waiting = true;
                }
                if (now < duration || (waiting && now < duration + 30f)) return false;
                if (pauseAfter) Config.paused = true;
                _running = false;
                done = true;
                return true;
            });
            return new Pending
            {
                What = "the timeline", TimeoutSeconds = duration + 60f,
                Poll = () =>
                {
                    if (!done) return null;
                    var reports = new JArray();
                    int failed = 0;
                    foreach (Step s in steps)
                    {
                        if (s.Report == null) s.Report = new JObject { ["at"] = s.At, ["tool"] = s.Tool, ["ok"] = false, ["error"] = "never ran" };
                        if (s.Report["ok"] == null) { s.Report["ok"] = false; s.Report["error"] = "still running when the timeline ended"; }
                        if (!(bool)s.Report["ok"]) failed++;
                        reports.Add(s.Report);
                    }
                    return new JObject { ["seconds"] = Math.Round(Time.realtimeSinceStartup - start, 2), ["steps"] = reports, ["failed_steps"] = failed, ["game_errors"] = CoreTools.GameErrors() - errors };
                },
            };
        }

        static JToken GetWindow()
        {
            Resolution r = Screen.currentResolution;
            return new JObject
            {
                ["width"] = Screen.width, ["height"] = Screen.height, ["fullscreen"] = Screen.fullScreen, ["mode"] = Screen.fullScreenMode.ToString(),
                ["display_width"] = r.width, ["display_height"] = r.height, ["focused"] = Application.isFocused,
            };
        }

        static object SetWindow(JObject a)
        {
            Resolution d = Screen.currentResolution;
            int w, h;
            bool full = Args.Bool(a, "fullscreen", false);
            if (full) { w = d.width; h = d.height; }
            else if (Args.Has(a, "shape"))
            {
                string shape = Args.Str(a, "shape");
                int maxH = (int)(d.height * 0.88f), maxW = (int)(d.width * 0.95f);   // leave room for the menu bar and title bar
                float ratio = shape == "vertical" ? 9f / 16f : shape == "square" ? 1f : shape == "wide" ? 16f / 9f : 0f;
                if (ratio == 0f) throw new ArgumentException("shape must be vertical, square or wide");
                h = maxH; w = Mathf.RoundToInt(h * ratio);
                if (w > maxW) { w = maxW; h = Mathf.RoundToInt(w / ratio); }
                w -= w % 2; h -= h % 2;
            }
            else
            {
                if (!Args.Has(a, "width") || !Args.Has(a, "height")) throw new ArgumentException("give fullscreen=true, a shape, or width and height");
                w = Mathf.Clamp(Args.Int(a, "width", 1280), 320, d.width); h = Mathf.Clamp(Args.Int(a, "height", 720), 320, d.height);
            }
            Screen.SetResolution(w, h, full ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed);
            // The window changes over the next frames, and leaving fullscreen plays a system animation.
            // Answer once the new size has held for a second and a half.
            // If the system refuses the size (taller than the screen, narrower than the smallest window), answer
            // with the size the window ended up at and say so.
            int reqW = Args.Int(a, "width", w), reqH = Args.Int(a, "height", h);
            float started = Time.realtimeSinceStartup, settled = started;
            int lastW = -1, lastH = -1; bool lastFull = !full;
            return new Pending
            {
                What = "resizing the window", TimeoutSeconds = 20f,
                Poll = () =>
                {
                    float now = Time.realtimeSinceStartup;
                    if (Screen.width != lastW || Screen.height != lastH || Screen.fullScreen != lastFull)
                    { lastW = Screen.width; lastH = Screen.height; lastFull = Screen.fullScreen; settled = now; return null; }
                    bool match = Screen.fullScreen == full && (full || (Screen.width == w && Screen.height == h));
                    // A matching size must hold 1.5 s; a different one gets 5 s for the change to arrive first.
                    if (now - settled < 1.5f || (!match && now - started < 5f)) return null;
                    JObject r = JObject.FromObject(GetWindow());
                    bool asked = !full && !Args.Has(a, "shape");
                    if (!match || (asked && (reqW != w || reqH != h)))
                    {
                        r["requested"] = new JObject { ["width"] = asked ? reqW : w, ["height"] = asked ? reqH : h, ["fullscreen"] = full };
                        r["note"] = "the system did not allow the requested size; the window is at the nearest size it allows (it cannot be larger than the screen or smaller than the system's smallest window)";
                    }
                    return r;
                },
            };
        }
    }
}
