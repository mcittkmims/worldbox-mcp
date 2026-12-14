using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace WorldBoxMcp
{
    // Remembers the player's settings as they were when the mod loaded, and puts them back.
    public static class SafetyTools
    {
        sealed class Opt { public bool B; public int I; public string S; }
        static readonly Dictionary<string, Opt> _options = new Dictionary<string, Opt>();
        static readonly Dictionary<string, List<string>> _lists = new Dictionary<string, List<string>>();
        static readonly Dictionary<string, object> _states = new Dictionary<string, object>();
        static readonly string[] ListFields = { "trait_editor_gamma", "trait_editor_delta", "trait_editor_omega", "equipment_editor" };
        static bool _fullscreen; static int _width, _height;
        static bool _taken;

        public static void Register()
        {
            Registry.Add("session_changes", "What differs now from the player's settings as they were when the game started (settings, rain selections, window).", false, a => Changes());
            Registry.Add("set_autosave", "The game's autosave is held off while this server is in use, so test and video worlds do not fill the player's autosave folder (the game keeps 30 and deletes the oldest). Pass on=true to let the game autosave anyway.", false, a =>
            {
                WorldBoxMod.AllowAutosaves = Args.Bool(a, "on", false);
                Config.autosaves = WorldBoxMod.AllowAutosaves && PlayerConfig.optionBoolEnabled("autosaves");
                return new JObject { ["autosaves"] = Config.autosaves, ["player_setting"] = PlayerConfig.optionBoolEnabled("autosaves") };
            }, P.Bool("on", "true to allow autosaves, false to hold them off.", true));
            Registry.Add("restore_settings", "Put the player's settings, rain selections and window back to how they were when the game started. quit_game does this by itself.", false, a => Restore());
        }

        public static void Snapshot()
        {
            try
            {
                foreach (KeyValuePair<string, PlayerOptionData> kv in PlayerConfig.dict)
                    _options[kv.Key] = new Opt { B = kv.Value.boolVal, I = kv.Value.intVal, S = kv.Value.stringVal };
                object data = EditTools.Field(PlayerConfig.instance, "data");
                foreach (string f in ListFields)
                {
                    var list = FieldOrNull(data, f) as List<string>;
                    if (list != null) _lists[f] = new List<string>(list);
                    FieldInfo state = data.GetType().GetField(f + "_state");
                    if (state != null) _states[f] = state.GetValue(data);
                }
                _fullscreen = Screen.fullScreen; _width = Screen.width; _height = Screen.height;
                _taken = true;
            }
            catch (Exception e) { Debug.Log("[WorldBoxMcp] settings snapshot failed: " + WorldBoxMod.Describe(e)); }
        }

        static object FieldOrNull(object target, string name)
        {
            FieldInfo f = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            return f != null ? f.GetValue(target) : null;
        }

        static bool Same(List<string> a, List<string> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++) if (a[i] != b[i]) return false;
            return true;
        }

        static JObject Changes()
        {
            if (!_taken) throw new InvalidOperationException("no snapshot of the settings was taken at start");
            var settings = new JArray();
            foreach (KeyValuePair<string, Opt> kv in _options)
            {
                PlayerOptionData d;
                if (!PlayerConfig.dict.TryGetValue(kv.Key, out d)) continue;
                if (d.boolVal != kv.Value.B || d.intVal != kv.Value.I || d.stringVal != kv.Value.S)
                    settings.Add(new JObject { ["id"] = kv.Key, ["at_start"] = new JObject { ["on"] = kv.Value.B, ["value"] = kv.Value.I, ["text"] = kv.Value.S }, ["now"] = new JObject { ["on"] = d.boolVal, ["value"] = d.intVal, ["text"] = d.stringVal } });
            }
            var lists = new JArray();
            object data = EditTools.Field(PlayerConfig.instance, "data");
            foreach (KeyValuePair<string, List<string>> kv in _lists)
            {
                var now = FieldOrNull(data, kv.Key) as List<string>;
                if (now != null && !Same(now, kv.Value)) lists.Add(new JObject { ["id"] = kv.Key, ["at_start"] = new JArray(kv.Value.ToArray()), ["now"] = new JArray(now.ToArray()) });
            }
            var o = new JObject { ["settings"] = settings, ["rain_selections"] = lists };
            if (Screen.fullScreen != _fullscreen || (!_fullscreen && (Screen.width != _width || Screen.height != _height)))
                o["window"] = new JObject { ["at_start"] = _fullscreen ? "fullscreen" : _width + "x" + _height, ["now"] = Screen.fullScreen ? "fullscreen" : Screen.width + "x" + Screen.height };
            o["changed"] = settings.Count + lists.Count + (o["window"] != null ? 1 : 0);
            return o;
        }

        public static JObject Restore()
        {
            JObject before = Changes();
            foreach (JToken s in (JArray)before["settings"])
            {
                string id = (string)s["id"];
                Opt v = _options[id];
                PlayerConfig.setOptionBool(id, v.B);
                PlayerConfig.setOptionInt(id, v.I);
                PlayerConfig.setOptionString(id, v.S);
                OptionAsset asset = AssetManager.options_library.dict.ContainsKey(id) ? AssetManager.options_library.get(id) : null;
                try { if (asset != null && asset.action != null) asset.action(asset); } catch (Exception e) { Debug.Log("[WorldBoxMcp] applying " + id + " failed: " + WorldBoxMod.Describe(e)); }
            }
            object data = EditTools.Field(PlayerConfig.instance, "data");
            foreach (JToken l in (JArray)before["rain_selections"])
            {
                string id = (string)l["id"];
                var now = FieldOrNull(data, id) as List<string>;
                now.Clear(); now.AddRange(_lists[id]);
                FieldInfo state = data.GetType().GetField(id + "_state");
                if (state != null && _states.ContainsKey(id)) state.SetValue(data, _states[id]);
            }
            if (before["window"] != null)
            {
                if (_fullscreen) { Resolution r = Screen.currentResolution; Screen.SetResolution(r.width, r.height, FullScreenMode.FullScreenWindow); }
                else Screen.SetResolution(_width, _height, FullScreenMode.Windowed);
            }
            if (Config.time_scale_asset != null && AssetManager.time_scales.get(Config.time_scale_asset.id) == null)
                Config.setWorldSpeed("x1");
            DeterminismTools.Disable();
            // The game may have written the changed values to its settings file meanwhile; write the restored ones.
            if ((int)before["changed"] > 0) PlayerConfig.saveData();
            return new JObject { ["restored"] = before, ["left_changed"] = (int)Changes()["changed"] - (before["window"] != null ? 1 : 0) };
        }
    }
}
