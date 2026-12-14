using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace WorldBoxMcp
{
    // Phase 1 tools: session, catalogs, time, camera, UI, screenshot, powers, debug options.
    public static class CoreTools
    {
        // Total errors the game has logged since launch (0 is the healthy value).
        public static int GameErrors() { return Convert.ToInt32(Bind.ErrorNum.Get()); }

        public static void Register()
        {
            Registry.Add("status", "Game and world state: version, whether a world is ready, pause, speed, date, counts, open window.", false, a => Status());
            Registry.Add("compatibility", "Which game internals the mod found or is missing on this game version. The simulate options are for testing how the mod behaves after a game update.", false, a =>
            {
                if (Args.Bool(a, "clear_simulation", false)) { Bind.SimulatedVersion = null; Bind.SimulateMissing(null); }
                if (Args.Str(a, "simulate_missing") != null) Bind.SimulateMissing(Args.Str(a, "simulate_missing"));
                if (Args.Str(a, "simulate_version") != null) Bind.SimulatedVersion = Args.Str(a, "simulate_version");
                return Compatibility();
            },
                P.Str("simulate_missing", "Testing: pretend this internal (as written in 'resolved', e.g. PlayerControl.clickedFinal) does not exist."),
                P.Str("simulate_version", "Testing: pretend the game reports this version."),
                P.Bool("clear_simulation", "Testing: stop pretending."));
            Registry.Add("wait_ready", "Wait until the world has finished loading or generating.", false, a => WaitReady(Args.Num(a, "timeout", 120f)),
                P.Num("timeout", "Seconds to wait (default 120)."));

            Registry.Add("list_libraries", "List every content library the game has (powers, creatures, traits, laws, ...), discovered at runtime.", false, a => ListLibraries());
            Registry.Add("list_assets", "List the ids in one content library, e.g. library='powers'. Use 'contains' to filter.", false,
                a => ListAssets(Args.Need(a, "library"), Args.Str(a, "contains"), Args.Int(a, "limit", 200), Args.Int(a, "offset", 0)),
                P.Str("library", "Library name from list_libraries.", true), P.Str("contains", "Only ids containing this text."),
                P.Int("limit", "Max ids to return (default 200)."), P.Int("offset", "Skip this many ids."));
            Registry.Add("get_asset", "Show the simple fields (text, numbers, flags) of one entry in a content library.", false,
                a => GetAsset(Args.Need(a, "library"), Args.Need(a, "id")),
                P.Str("library", "Library name from list_libraries.", true), P.Str("id", "Entry id.", true));

            Registry.Add("pause", "Pause or resume the simulation.", true, a => { Config.paused = Args.Bool(a, "paused", true); return Status(); },
                P.Bool("paused", "true to pause, false to resume.", true));
            Registry.Add("set_speed", "Set the game speed. Pass a built-in id from list_assets library='time_scales' (slow_mo, x1 ... x40), a custom shorthand like x100 or x500 (up to x2000), or explicit multiplier/ticks values. Raising ticks keeps unit AI clean while fast-forwarding centuries.", true,
                a => SetSpeedTool(a),
                P.Str("id", "Built-in speed id (e.g. x5, x40) or custom shorthand like x100, x500 (0.1 to 2000)."),
                P.Num("multiplier", "Custom per-tick time multiplier (0.1 to 100; vanilla x40 uses 20)."),
                P.Int("ticks", "Custom simulation ticks per frame (1 to 200; vanilla x40 uses 2). Effective speed is multiplier * ticks."),
                P.Bool("render_skip", "Skip intermediate render frames while fast-forwarding (default true when effective speed > 40)."));
            Registry.Add("run", "Unpause and let the world run for a number of in-game months or real seconds, then pause again.", true, a => Run(a),
                P.Num("months", "In-game months to run (12 per year)."), P.Num("seconds", "Real seconds to run."),
                P.Str("speed", "Optional speed id to set first (e.g. x5, x40, or custom x200)."), P.Bool("pause_after", "Pause when done (default true)."),
                P.Num("timeout", "Give up after this many real seconds (default 300)."));

            Registry.Add("camera_get", "Camera position (in map tiles), zoom, and zoom limits.", true, a => CameraGet());
            Registry.Add("camera_set", "Move and zoom the camera. With duration > 0 the move is smooth and the call returns when it ends.", true, a => CameraSet(a),
                P.Num("x", "Target x in map tiles."), P.Num("y", "Target y in map tiles."),
                P.Num("zoom", "Target zoom (orthographic size; smaller is closer)."), P.Num("duration", "Seconds for a smooth move (default 0 = instant)."));
            Registry.Add("ui_set", "Show or hide the game's interface layers.", false, a => UiSet(a),
                P.Bool("visible", "All three layers at once."), P.Bool("main_ui", "Bottom bar and buttons."), P.Bool("nameplates", "Kingdom and city name labels."), P.Bool("tooltips", "Tooltips."));
            Registry.Add("close_windows", "Close every open game window and the log console (open windows pause the world).", false,
                a => { ScrollWindow.hideAllEvent(false); HideConsole(); return Status(); });
            Registry.Add("screenshot", "Capture what the game window shows right now to a JPEG file.", false, a => Screenshot(Args.Int(a, "max_width", 1280)),
                P.Int("max_width", "Scale the image down to this width (default 1280)."));

            PowerTools.Register();
            UnitTools.Register();
            ObserveTools.Register();
            EditTools.Register();
            SessionTools.Register();
            WorldTools.Register();
            MoreEditTools.Register();
            ShotTools.Register();
            InputTools.Register();
            SafetyTools.Register();
            UiTools.Register();
            DeterminismTools.Register();

            Registry.Add("debug_list", "List the game's hidden debug-menu options and whether each is on.", false, a => DebugList(Args.Str(a, "contains")),
                P.Str("contains", "Only options containing this text."));
            Registry.Add("debug_set", "Turn a hidden debug-menu option on or off.", false, a => DebugSet(Args.Need(a, "option"), Args.Bool(a, "on", true)),
                P.Str("option", "Option name from debug_list.", true), P.Bool("on", "true or false.", true));

            Registry.Add("quit_game", "Quit WorldBox. Unsaved changes to the world are lost. The player's settings are put back first (see restore_settings).", false, a =>
            {
                JToken restored = null;
                try { restored = SafetyTools.Restore()["restored"]; } catch (Exception e) { restored = "not restored: " + WorldBoxMod.Describe(e); }
                Application.Quit();
                return new JObject { ["quitting"] = true, ["settings_restored"] = restored };
            });
        }

        // ---------- session ----------

        public static JObject StatusPublic() { return Status(); }
        public static void SetSpeedPublic(string id) { SetSpeed(id); }

        static JObject Status()
        {
            var o = new JObject
            {
                ["mod_version"] = WorldBoxMod.ModVersion,
                ["game_version"] = Bind.GameVersion, ["built_for_game_version"] = Bind.SupportedGameVersion, ["mods_loaded"] = Mods(), ["fps"] = Math.Round(WorldBoxMod.Fps, 1),
                ["world_ready"] = Game.WorldReady(),
                ["focused"] = Application.isFocused,
                ["has_premium"] = Config.hasPremium,
            };
            if (!Game.WorldReady())
            {
                o["loading_step"] = SmoothLoader.latest_called_id;
                return o;
            }
            MapBox w = MapBox.instance;
            var stats = Bind.MapStats.Get(w) as MapStats;
            o["world_name"] = stats != null ? stats.name : null;
            o["world_id"] = Convert.ToInt32(Bind.WorldSeedId.Get());
            o["map_size"] = new JObject { ["width"] = MapBox.width, ["height"] = MapBox.height };
            o["year"] = Date.getCurrentYear();
            o["month"] = Date.getCurrentMonth();
            o["world_time"] = w.getCurWorldTime();
            o["paused"] = Config.paused;
            ScrollWindow win = ScrollWindow.isWindowActive() ? ScrollWindow.getCurrentWindow() : null;
            o["open_window"] = win != null ? win.screen_id : null;
            o["effectively_paused"] = Config.paused || win != null;
            o["speed"] = Config.time_scale_asset != null ? Config.time_scale_asset.id : null;
            var console = Bind.Console.Get(w) as WorldBoxConsole.Console;
            o["console_open"] = console != null && console.isActive();
            o["game_errors_logged"] = Convert.ToInt32(Bind.ErrorNum.Get());
            o["autosaves"] = Config.autosaves;
            o["units"] = w.units.Count;
            o["cities"] = w.cities.Count;
            o["kingdoms"] = w.kingdoms.Count;
            o["buildings"] = w.buildings.Count;
            return o;
        }

        // The game opens its log console over the screen the first time any error is logged.
        static void HideConsole()
        {
            var console = Bind.Console.Get(MapBox.instance) as WorldBoxConsole.Console;
            if (console != null && console.isActive()) console.Hide();
        }

        // Every mod the game's loader has loaded, this one included.
        static JArray Mods()
        {
            var arr = new JArray();
            try
            {
                var m = typeof(ModLoader).GetMethod("getModsLoaded", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
                var list = m != null ? m.Invoke(null, null) as System.Collections.Generic.List<string> : null;
                if (list != null) foreach (string name in list) arr.Add(name);
            }
            catch { }
            return arr;
        }

        static JObject Compatibility()
        {
            JObject report = Bind.Report();
            report["game_version"] = Bind.GameVersion;
            report["built_for"] = Bind.SupportedGameVersion;
            report["version_matches"] = Bind.VersionMatches;
            if (!Bind.VersionMatches) report["advice"] = "the mod was built for another game version: tools whose internals are listed under 'missing' will refuse with a reason, the rest should work; run the coverage scripts to be sure";
            if (Bind.Simulating) report["simulation_active"] = true;
            report["libraries"] = Libraries().Count;
            report["tools"] = Registry.Ordered.Count;
            return report;
        }

        static Pending WaitReady(float timeout)
        {
            return new Pending
            {
                TimeoutSeconds = timeout,
                What = "the world to load",
                Poll = () => Game.WorldReady() ? Status() : null,
            };
        }

        // ---------- catalogs ----------

        // Every static field on AssetManager that holds a library, found by reflection so new libraries appear on their own.
        static Dictionary<string, BaseAssetLibrary> Libraries()
        {
            var d = new Dictionary<string, BaseAssetLibrary>();
            foreach (FieldInfo f in typeof(AssetManager).GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (!typeof(BaseAssetLibrary).IsAssignableFrom(f.FieldType)) continue;
                var lib = f.GetValue(null) as BaseAssetLibrary;
                if (lib != null) d[f.Name] = lib;
            }
            return d;
        }

        static BaseAssetLibrary Library(string name)
        {
            Dictionary<string, BaseAssetLibrary> libs = Libraries();
            if (libs.TryGetValue(name, out BaseAssetLibrary lib)) return lib;
            foreach (KeyValuePair<string, BaseAssetLibrary> kv in libs)
                if (kv.Value.id == name) return kv.Value;
            throw new ArgumentException("unknown library: " + name + " (see list_libraries)");
        }

        static IList Entries(BaseAssetLibrary lib)
        {
            FieldInfo f = lib.GetType().GetField("list", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy);
            for (Type t = lib.GetType(); f == null && t != null; t = t.BaseType)
                f = t.GetField("list", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var list = f != null ? f.GetValue(lib) as IList : null;
            if (list == null) throw new GameBindingException("not available on this game version: library has no entry list");
            return list;
        }

        static JToken ListLibraries()
        {
            var a = new JArray();
            foreach (KeyValuePair<string, BaseAssetLibrary> kv in Libraries())
                a.Add(new JObject { ["library"] = kv.Key, ["type"] = kv.Value.GetType().Name, ["entries"] = kv.Value.total_items });
            return a;
        }

        static JToken ListAssets(string library, string contains, int limit, int offset)
        {
            IList list = Entries(Library(library));
            var ids = new JArray();
            int matched = 0;
            foreach (object e in list)
            {
                var asset = e as Asset;
                if (asset == null) continue;
                if (contains != null && asset.id.IndexOf(contains, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (matched++ < offset) continue;
                if (ids.Count < limit) ids.Add(asset.id);
            }
            return new JObject { ["library"] = library, ["total"] = list.Count, ["matched"] = matched, ["ids"] = ids };
        }

        static JToken GetAsset(string library, string id)
        {
            foreach (object e in Entries(Library(library)))
            {
                var asset = e as Asset;
                if (asset != null && asset.id == id) return Describe(asset);
            }
            throw new ArgumentException("no entry '" + id + "' in library " + library);
        }

        // Simple fields only: text, numbers, flags, enums, short text lists. Delegates are listed by name.
        public static JObject Describe(object obj)
        {
            var o = new JObject();
            var actions = new JArray();
            foreach (FieldInfo f in obj.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public))
            {
                object v;
                try { v = f.GetValue(obj); } catch { continue; }
                Type t = f.FieldType;
                if (typeof(Delegate).IsAssignableFrom(t)) { if (v != null) actions.Add(f.Name); continue; }
                if (v == null) continue;
                if (t == typeof(string)) { if (((string)v).Length > 0) o[f.Name] = (string)v; }
                else if (t == typeof(bool)) o[f.Name] = (bool)v;
                else if (t == typeof(int) || t == typeof(long) || t == typeof(short) || t == typeof(byte)) o[f.Name] = Convert.ToInt64(v);
                else if (t == typeof(float) || t == typeof(double)) o[f.Name] = Convert.ToDouble(v);
                else if (t.IsEnum) o[f.Name] = v.ToString();
                else if (v is IList<string> strings && strings.Count > 0 && strings.Count <= 40) o[f.Name] = new JArray(strings);
                else if (v is string[] arr && arr.Length > 0 && arr.Length <= 40) o[f.Name] = new JArray(arr);
            }
            if (actions.Count > 0) o["_actions"] = actions;
            return o;
        }

        // Same idea for objects that keep their data in properties (the game's saved-data classes).
        public static JObject DescribeProperties(object obj)
        {
            var o = new JObject();
            foreach (PropertyInfo p in obj.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public))
            {
                if (!p.CanRead || p.GetIndexParameters().Length > 0) continue;
                object v;
                try { v = p.GetValue(obj, null); } catch { continue; }
                if (v == null) continue;
                Type t = p.PropertyType;
                if (t == typeof(string)) { if (((string)v).Length > 0) o[p.Name] = (string)v; }
                else if (t == typeof(bool)) o[p.Name] = (bool)v;
                else if (t == typeof(int) || t == typeof(long) || t == typeof(short) || t == typeof(byte)) o[p.Name] = Convert.ToInt64(v);
                else if (t == typeof(float) || t == typeof(double)) o[p.Name] = Convert.ToDouble(v);
                else if (t.IsEnum) o[p.Name] = v.ToString();
            }
            return o;
        }

        // ---------- time ----------

        static JObject SetSpeedTool(JObject a)
        {
            bool hasId = Args.Has(a, "id");
            bool hasMult = Args.Has(a, "multiplier");
            bool hasTicks = Args.Has(a, "ticks");
            bool hasSkip = Args.Has(a, "render_skip");
            if (!hasId && !hasMult && !hasTicks)
                throw new ArgumentException("give id (e.g. 'x5', 'x40', 'x200') or multiplier/ticks");

            if (hasId && !hasMult && !hasTicks && !hasSkip)
            {
                SetSpeed(Args.Str(a, "id"));
            }
            else
            {
                float mult = hasMult ? Args.Num(a, "multiplier", 20f) : 20f;
                int ticks = hasTicks ? Args.Int(a, "ticks", 1) : 1;
                if (hasId)
                {
                    string id = Args.Str(a, "id");
                    WorldTimeScaleAsset stock = AssetManager.time_scales.get(id);
                    if (stock != null)
                    {
                        if (!hasMult) mult = stock.multiplier;
                        if (!hasTicks) ticks = stock.ticks;
                    }
                    else
                    {
                        float target = ParseCustomSpeed(id);
                        if (!hasMult && !hasTicks) SplitSpeed(target, out mult, out ticks);
                        else if (!hasMult) mult = target / Math.Max(1, ticks);
                        else if (!hasTicks) ticks = Math.Max(1, (int)Math.Round(target / Math.Max(0.1f, mult)));
                    }
                }
                bool skip = hasSkip ? Args.Bool(a, "render_skip", false) : (mult * ticks > 40f);
                ApplyCustomSpeed(mult, ticks, skip);
            }

            JObject o = Status();
            if (Config.time_scale_asset != null)
            {
                o["speed_multiplier"] = Config.time_scale_asset.multiplier;
                o["speed_ticks"] = Config.time_scale_asset.ticks;
                o["effective_speed"] = Math.Round(Config.time_scale_asset.multiplier * Config.time_scale_asset.ticks, 2);
                o["render_skip"] = Config.time_scale_asset.render_skip;
            }
            return o;
        }

        static void SetSpeed(string id)
        {
            if (AssetManager.time_scales.get(id) != null)
            {
                Config.setWorldSpeed(id);
                return;
            }
            float target = ParseCustomSpeed(id);
            SplitSpeed(target, out float mult, out int ticks);
            ApplyCustomSpeed(mult, ticks, target > 40f);
        }

        static float ParseCustomSpeed(string id)
        {
            if (!string.IsNullOrEmpty(id) && (id[0] == 'x' || id[0] == 'X') &&
                float.TryParse(id.Substring(1), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float val))
            {
                if (val < 0.1f || val > 2000f)
                    throw new ArgumentException("custom speed must be between x0.1 and x2000, got: " + id);
                return val;
            }
            throw new ArgumentException("unknown speed: " + id + " (use list_assets library='time_scales' or custom x<number> up to x2000)");
        }

        static void SplitSpeed(float target, out float mult, out int ticks)
        {
            // Keep per-tick multiplier <= 20 (same as vanilla x40) whenever possible so unit AI stays smooth.
            if (target <= 20f)
            {
                mult = target;
                ticks = 1;
            }
            else
            {
                ticks = Math.Min(100, Math.Max(1, (int)Math.Ceiling(target / 20f)));
                mult = target / ticks;
            }
        }

        static void ApplyCustomSpeed(float mult, int ticks, bool renderSkip)
        {
            if (mult < 0.1f || mult > 100f) throw new ArgumentException("multiplier must be between 0.1 and 100");
            if (ticks < 1 || ticks > 200) throw new ArgumentException("ticks must be between 1 and 200");
            float eff = mult * ticks;
            string label = "x" + (Math.Abs(eff - Math.Round(eff)) < 0.01f ? ((int)Math.Round(eff)).ToString() : eff.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
            var custom = new WorldTimeScaleAsset
            {
                id = label,
                locale_key = "speed_x40",
                multiplier = mult,
                ticks = ticks,
                conway_ticks = Math.Min(200, Math.Max(1, (int)Math.Round(eff))),
                sonic = eff >= 20f,
                render_skip = renderSkip,
                path_icon = "ui/Icons/iconClockXSonic",
            };
            Config.setWorldSpeed(custom);
        }

        static object Run(JObject a)
        {
            bool hasMonths = Args.Has(a, "months"), hasSeconds = Args.Has(a, "seconds");
            if (hasMonths == hasSeconds) throw new ArgumentException("give exactly one of: months, seconds");
            if (Args.Has(a, "speed")) SetSpeed(Args.Str(a, "speed"));
            bool pauseAfter = Args.Bool(a, "pause_after", true);
            ScrollWindow.hideAllEvent(false);   // an open window would keep the world paused
            MapBox w = MapBox.instance;
            double startTime = w.getCurWorldTime();
            // One in-game month is 5.0 units of world time.
            double targetWorld = hasMonths ? startTime + Args.Num(a, "months", 0f) * 5.0 : double.MaxValue;
            float targetReal = hasSeconds ? Time.realtimeSinceStartup + Args.Num(a, "seconds", 0f) : float.MaxValue;
            int world = Convert.ToInt32(Bind.WorldSeedId.Get());
            Config.paused = false;
            return new Pending
            {
                TimeoutSeconds = Args.Num(a, "timeout", 300f),
                What = "the world to run",
                Poll = () =>
                {
                    if (Convert.ToInt32(Bind.WorldSeedId.Get()) != world) throw new InvalidOperationException("the world was replaced while running");
                    if (w.getCurWorldTime() < targetWorld && Time.realtimeSinceStartup < targetReal) return null;
                    if (pauseAfter) Config.paused = true;
                    JObject s = Status();
                    s["months_elapsed"] = (w.getCurWorldTime() - startTime) / 5.0;
                    return s;
                },
            };
        }

        // ---------- camera ----------

        static JObject CameraGet()
        {
            MoveCamera mc = Game.Camera();
            Camera cam = Camera.main;
            Vector3 p = mc.transform.position;
            var o = new JObject
            {
                ["x"] = Math.Round(p.x, 2),
                ["y"] = Math.Round(p.y, 2),
                ["zoom"] = Math.Round(cam.orthographicSize, 2),
                ["zoom_min"] = 10,
                ["zoom_max"] = Convert.ToSingle(Bind.CameraMaxZoom.Get(mc)),
                ["zoomed_out_map_mode"] = MapBox.isRenderMiniMap(),
            };
            try { o["zoomed_out_map_mode_above_zoom"] = Convert.ToSingle(Bind.ZoomBoundLow.Call(Bind.QualityChanger.Get(MapBox.instance))); } catch (GameBindingException) { }
            // Half-extents of the visible area in tiles, so callers can frame things.
            o["view_half_height"] = Math.Round(cam.orthographicSize, 2);
            o["view_half_width"] = Math.Round(cam.orthographicSize * cam.aspect, 2);
            return o;
        }

        public static object CameraSet(JObject a)
        {
            MoveCamera mc = Game.Camera();
            Camera cam = Camera.main;
            Vector3 from = mc.transform.position;
            float fromZoom = cam.orthographicSize;
            float maxZoom = Convert.ToSingle(Bind.CameraMaxZoom.Get(mc));
            float toX = Mathf.Clamp(Args.Num(a, "x", from.x), 0f, MapBox.width);
            float toY = Mathf.Clamp(Args.Num(a, "y", from.y), 0f, MapBox.height);
            float toZoom = Mathf.Clamp(Args.Num(a, "zoom", fromZoom), 10f, maxZoom);
            float duration = Args.Num(a, "duration", 0f);
            MoveCamera.clearFocusUnitOnly();
            if (duration <= 0f)
            {
                mc.transform.position = new Vector3(toX, toY, from.z);
                mc.forceZoom(toZoom);
                return CameraGet();
            }
            float t = 0f;
            bool done = false;
            WorldBoxMod.Instance.AddFrameJob(() =>
            {
                t += Time.unscaledDeltaTime / duration;
                float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t));
                mc.transform.position = new Vector3(Mathf.Lerp(from.x, toX, k), Mathf.Lerp(from.y, toY, k), from.z);
                // Zoom eases in log space so the move feels even at every zoom level.
                mc.forceZoom(Mathf.Exp(Mathf.Lerp(Mathf.Log(fromZoom), Mathf.Log(toZoom), k)));
                done = t >= 1f;
                return done;
            });
            return new Pending { TimeoutSeconds = duration + 10f, What = "the camera move", Poll = () => done ? CameraGet() : null };
        }

        // ---------- UI ----------

        static JObject UiSet(JObject a)
        {
            CanvasMain c = CanvasMain.instance;
            if (c == null) throw new InvalidOperationException("the UI is not ready");
            if (Args.Has(a, "visible")) c.canvas_ui.enabled = c.canvas_map_names.enabled = c.canvas_tooltip.enabled = Args.Bool(a, "visible", true);
            if (Args.Has(a, "main_ui")) c.canvas_ui.enabled = Args.Bool(a, "main_ui", true);
            if (Args.Has(a, "nameplates")) c.canvas_map_names.enabled = Args.Bool(a, "nameplates", true);
            if (Args.Has(a, "tooltips")) c.canvas_tooltip.enabled = Args.Bool(a, "tooltips", true);
            return new JObject { ["main_ui"] = c.canvas_ui.enabled, ["nameplates"] = c.canvas_map_names.enabled, ["tooltips"] = c.canvas_tooltip.enabled };
        }

        static object Screenshot(int maxWidth)
        {
            JObject result = null;
            Exception error = null;
            WorldBoxMod.Instance.StartCoroutine(Capture(maxWidth, r => result = r, e => error = e));
            return new Pending
            {
                TimeoutSeconds = 15f,
                What = "the screenshot",
                Poll = () => { if (error != null) throw error; return result; },
            };
        }

        static IEnumerator Capture(int maxWidth, Action<JObject> done, Action<Exception> fail)
        {
            yield return new WaitForEndOfFrame();
            try
            {
                Texture2D full = ScreenCapture.CaptureScreenshotAsTexture();
                int w = full.width, h = full.height;
                Texture2D outTex = full;
                if (maxWidth > 0 && w > maxWidth)
                {
                    int nw = maxWidth, nh = Mathf.RoundToInt(h * (maxWidth / (float)w));
                    RenderTexture rt = RenderTexture.GetTemporary(nw, nh, 0);
                    Graphics.Blit(full, rt);
                    RenderTexture prev = RenderTexture.active;
                    RenderTexture.active = rt;
                    outTex = new Texture2D(nw, nh, TextureFormat.RGB24, false);
                    outTex.ReadPixels(new Rect(0, 0, nw, nh), 0, 0);
                    outTex.Apply();
                    RenderTexture.active = prev;
                    RenderTexture.ReleaseTemporary(rt);
                    UnityEngine.Object.Destroy(full);
                }
                byte[] jpg = outTex.EncodeToJPG(85);
                string dir = Path.Combine(Application.temporaryCachePath, "worldbox-mcp");
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, "shot_" + Time.frameCount + ".jpg");
                File.WriteAllBytes(path, jpg);
                var r = new JObject { ["file"] = path, ["width"] = outTex.width, ["height"] = outTex.height, ["screen_width"] = w, ["screen_height"] = h };
                UnityEngine.Object.Destroy(outTex);
                done(r);
            }
            catch (Exception e) { fail(e); }
        }

        // ---------- debug menu ----------

        static bool Forbidden(string option)
        {
            // Developer toggles for the mobile version's paid features. Never touched.
            return option == "DisablePremium" || option == "TestAds";
        }

        static JToken DebugList(string contains)
        {
            var o = new JObject();
            foreach (DebugOption opt in Enum.GetValues(typeof(DebugOption)))
            {
                string name = opt.ToString();
                if (Forbidden(name)) continue;
                if (contains != null && name.IndexOf(contains, StringComparison.OrdinalIgnoreCase) < 0) continue;
                o[name] = DebugConfig.isOn(opt);
            }
            return o;
        }

        static JToken DebugSet(string option, bool on)
        {
            if (Forbidden(option)) throw new InvalidOperationException("'" + option + "' is off limits: it changes saved settings tied to the game purchase");
            DebugOption opt;
            try { opt = (DebugOption)Enum.Parse(typeof(DebugOption), option, true); }
            catch { throw new ArgumentException("unknown debug option: " + option + " (see debug_list)"); }
            DebugConfig.setOption(opt, on);
            return new JObject { [opt.ToString()] = DebugConfig.isOn(opt) };
        }
    }
}
