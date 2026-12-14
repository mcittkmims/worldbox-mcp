using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace WorldBoxMcp
{
    // Saves, game settings, game windows, and diplomacy between kingdoms.
    public static class SessionTools
    {
        const string AiFolder = "mcp_saves";   // AI saves live next to the game's own 'saves' folder, never inside it

        public static void Register()
        {
            Registry.Add("list_saves", "List saved worlds: the game's own save slots and the saves made through this server.", false, a => ListSaves());
            Registry.Add("save_world", "Save the current world. By default it goes into this server's own folder under a name; give 'slot' to write a game save slot instead.", true, a => SaveWorld(a),
                P.Str("name", "Name for a save in this server's folder (letters, digits, - and _)."),
                P.Int("slot", "Game save slot number to write instead."),
                P.Bool("overwrite", "Allow replacing an existing save (default false)."));
            Registry.Add("load_world", "Load a saved world, replacing the current one (unsaved progress is lost).", false, a => LoadWorld(a),
                P.Str("name", "Name of a save in this server's folder."), P.Int("slot", "Or a game save slot number."),
                P.Str("autosave", "Or an autosave folder name from list_saves."),
                P.Num("timeout", "Seconds to wait for loading (default 300)."));
            Registry.Add("delete_save", "Delete a saved world permanently.", false, a => DeleteSave(a),
                P.Str("name", "Name of a save in this server's folder."), P.Int("slot", "Or a game save slot number."));

            Registry.Add("list_settings", "List the game's settings (graphics, sound, interface, autosave, ...) with current values.", false, a => ListSettings(Args.Str(a, "contains")),
                P.Str("contains", "Only settings whose id contains this text."));
            Registry.Add("set_setting", "Change one game setting, the same way the settings window does.", false, a => SetSetting(a),
                P.Str("id", "Setting id from list_settings.", true),
                P.Bool("on", "For on/off settings."), P.Int("value", "For number settings."), P.Str("text", "For text settings."),
                P.Bool("reset", "true puts the setting back to the game's default."),
                P.Bool("keep", "Write the change to the game's settings file so it survives a restart (default false)."));

            Registry.Add("list_windows", "List the ids of the game's windows (menus and panels).", false, a => ListWindows(Args.Str(a, "contains")),
                P.Str("contains", "Only window ids containing this text."));
            Registry.Add("open_window", "Open a game window by id. The world is paused while any window is open; use close_windows to resume.", false,
                a => OpenWindow(Args.Need(a, "id"), Args.Str(a, "subject")), P.Str("id", "Window id from list_windows.", true),
                P.Str("subject", "Needed by three windows: trait_rain_editor takes gamma, delta or omega; actor_asset takes a creature id; building_asset takes a building type id. Pages of units, kingdoms etc. are opened with 'inspect' instead."));

            Registry.Add("window_nav", "Inside an open game window: list its tabs, switch tab, or go back to the previous window.", false, a => WindowNav(a),
                P.Str("action", "tabs (list), tab_next, tab_previous, tab (with 'index'), or back.", true), P.Int("index", "Tab number for action=tab (0-based, from action=tabs)."));

            Registry.Add("diplomacy", "Change relations between kingdoms: start a war or force an alliance (the same as the Whisper of War and Unity powers), end a war, leave or dissolve an alliance.", true, a => Diplomacy(a),
                P.Str("action", "war, alliance, end_war, leave_alliance, dissolve_alliance.", true),
                P.Str("kingdom", "Kingdom id from list_kingdoms (the attacker for war).", true),
                P.Str("other", "Second kingdom id (war, alliance, end_war)."));
        }

        // ---------- saves ----------

        static string AiPath(string name)
        {
            foreach (char c in name)
                if (!(char.IsLetterOrDigit(c) || c == '-' || c == '_')) throw new ArgumentException("save names may only use letters, digits, - and _");
            return SaveManager.generateMainPath(AiFolder) + SaveManager.folderPath(name);
        }

        static string PathFor(JObject a, out string label)
        {
            if (Args.Has(a, "slot"))
            {
                int slot = Args.Int(a, "slot", 0);
                if (slot < 1) throw new ArgumentException("slot numbers start at 1");
                label = "slot " + slot;
                return SaveManager.getSlotSavePath(slot);
            }
            if (Args.Has(a, "autosave"))
            {
                string auto = Args.Str(a, "autosave");
                if (auto.IndexOf('/') >= 0 || auto.IndexOf('\\') >= 0 || auto.Contains("..")) throw new ArgumentException("autosave must be a folder name from list_saves");
                label = "autosave " + auto;
                return SaveManager.generateAutosavesPath(auto);
            }
            string name = Args.Need(a, "name");
            label = name;
            return AiPath(name);
        }

        static JObject SaveInfo(string path)
        {
            var o = new JObject();
            try
            {
                MapMetaData m = SaveManager.getMetaFor(path);
                if (m == null) return o;
                if (m.mapStats != null) { o["world_name"] = m.mapStats.name; o["year"] = Date.getYear(m.mapStats.world_time); }
                o["width"] = m.width * 64; o["height"] = m.height * 64;
                o["population"] = m.population; o["kingdoms"] = m.kingdoms; o["cities"] = m.cities;
            }
            catch (Exception e) { o["info_error"] = e.Message; }
            return o;
        }

        static JToken ListSaves()
        {
            var slots = new JArray();
            string root = SaveManager.generateMainPath("saves");
            if (Directory.Exists(root))
                foreach (string dir in Directory.GetDirectories(root))
                {
                    string n = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar));
                    int slot;
                    if (!n.StartsWith("save") || !int.TryParse(n.Substring(4), out slot) || SaveManager.getSavePath(dir) == null) continue;
                    JObject o = SaveInfo(dir);
                    o["slot"] = slot;
                    slots.Add(o);
                }
            var mine = new JArray();
            string ai = SaveManager.generateMainPath(AiFolder);
            if (Directory.Exists(ai))
                foreach (string dir in Directory.GetDirectories(ai))
                {
                    if (SaveManager.getSavePath(dir) == null) continue;
                    JObject o = SaveInfo(dir);
                    o["name"] = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar));
                    mine.Add(o);
                }
            var autos = new JArray();
            string auto = SaveManager.generateAutosavesPath();
            if (Directory.Exists(auto))
                foreach (string dir in Directory.GetDirectories(auto))
                {
                    if (SaveManager.getSavePath(dir) == null) continue;
                    JObject o = SaveInfo(dir);
                    o["autosave"] = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar));
                    autos.Add(o);
                }
            return new JObject { ["game_slots"] = slots, ["server_saves"] = mine, ["autosaves"] = autos };
        }

        static JToken SaveWorld(JObject a)
        {
            string label;
            string path = PathFor(a, out label);
            bool exists = SaveManager.getSavePath(path) != null;
            if (exists && !Args.Bool(a, "overwrite", false))
                throw new InvalidOperationException("a save already exists at " + label + "; pass overwrite=true to replace it");
            SaveManager.saveWorldToDirectory(path);
            if (SaveManager.getSavePath(path) == null) throw new InvalidOperationException("the game did not write the save");
            JObject o = SaveInfo(path);
            o["saved"] = label; o["replaced_existing"] = exists; o["game_errors_logged"] = CoreTools.GameErrors();
            return o;
        }

        static object LoadWorld(JObject a)
        {
            if (!Config.game_loaded || MapBox.instance == null || SmoothLoader.isLoading())
                throw new InvalidOperationException("the game is still loading; call wait_ready first");
            string label;
            string path = PathFor(a, out label);
            if (SaveManager.getSavePath(path) == null) throw new ArgumentException("there is no save at " + label + " (see list_saves)");
            ScrollWindow.hideAllEvent(false);
            DeterminismTools.OnBeforeLoadWorld();
            object manager = Bind.SaveManagerInstance.Get(MapBox.instance);
            Bind.LoadWorld.Call(manager, path, false);
            DeterminismTools.OnLoadQueued();
            float started = Time.realtimeSinceStartup;
            int errors = CoreTools.GameErrors();
            return new Pending
            {
                What = "loading the world",
                TimeoutSeconds = Args.Num(a, "timeout", 300f),
                Poll = () =>
                {
                    if (!Game.WorldReady()) return null;
                    DeterminismTools.OnAfterLoadWorld();
                    return new JObject
                    {
                        ["loaded"] = label, ["width"] = MapBox.width, ["height"] = MapBox.height,
                        ["seconds"] = Math.Round(Time.realtimeSinceStartup - started, 1),
                        ["game_errors"] = CoreTools.GameErrors() - errors,
                    };
                },
            };
        }

        static JToken DeleteSave(JObject a)
        {
            string label;
            string path = PathFor(a, out label);
            if (!Directory.Exists(path)) throw new ArgumentException("there is no save at " + label + " (see list_saves)");
            SaveManager.deleteSavePath(path);
            return new JObject { ["deleted"] = label };
        }

        // ---------- settings ----------

        static JObject Setting(OptionAsset o)
        {
            var j = new JObject { ["id"] = o.id, ["type"] = o.type.ToString().ToLowerInvariant() };
            PlayerOptionData d;
            if (!PlayerConfig.dict.TryGetValue(o.id, out d)) return j;
            if (o.type == OptionType.Bool) j["on"] = d.boolVal;
            else if (o.type == OptionType.Int) { j["value"] = d.intVal; j["min"] = o.min_value; j["max"] = o.max_value; }
            else j["text"] = d.stringVal;
            return j;
        }

        static JToken ListSettings(string contains)
        {
            var arr = new JArray();
            foreach (OptionAsset o in AssetManager.options_library.list)
                if (contains == null || o.id.IndexOf(contains, StringComparison.OrdinalIgnoreCase) >= 0) arr.Add(Setting(o));
            return new JObject { ["count"] = arr.Count, ["settings"] = arr };
        }

        static JToken SetSetting(JObject a)
        {
            string id = Args.Need(a, "id");
            OptionAsset o = AssetManager.options_library.dict.ContainsKey(id) ? AssetManager.options_library.get(id) : null;
            if (o == null || !PlayerConfig.dict.ContainsKey(id)) throw new ArgumentException("unknown setting: " + id + " (see list_settings)");
            JObject before = Setting(o);
            if (Args.Bool(a, "reset", false))
            {
                PlayerConfig.setOptionBool(id, o.default_bool);
                PlayerConfig.setOptionInt(id, o.default_int);
                PlayerConfig.setOptionString(id, o.default_string);
            }
            else if (o.type == OptionType.Bool)
            {
                if (!Args.Has(a, "on")) throw new ArgumentException(id + " is an on/off setting; pass on=true or on=false");
                PlayerConfig.setOptionBool(id, Args.Bool(a, "on", true));
            }
            else if (o.type == OptionType.Int)
            {
                if (!Args.Has(a, "value")) throw new ArgumentException(id + " is a number setting; pass value");
                PlayerConfig.setOptionInt(id, Mathf.Clamp(Args.Int(a, "value", 0), o.min_value, o.max_value));
            }
            else
            {
                if (!Args.Has(a, "text")) throw new ArgumentException(id + " is a text setting; pass text");
                PlayerConfig.setOptionString(id, Args.Str(a, "text"));
            }
            if (o.action != null) o.action(o);
            bool keep = Args.Bool(a, "keep", false);
            if (keep) PlayerConfig.saveData();
            var r = new JObject { ["before"] = before, ["after"] = Setting(o), ["kept_after_restart"] = keep, ["game_errors_logged"] = CoreTools.GameErrors() };
            if (id == "experimental" && !PlayerConfig.optionBoolEnabled(id))
                r["warning"] = "experimental mode is now off: if this is kept, the game will not load this server's mod on next launch";
            return r;
        }

        // ---------- windows ----------

        static JToken ListWindows(string contains)
        {
            var arr = new JArray();
            foreach (WindowAsset w in AssetManager.window_library.list)
                if (contains == null || w.id.IndexOf(contains, StringComparison.OrdinalIgnoreCase) >= 0) arr.Add(w.id);
            ScrollWindow cur = ScrollWindow.getCurrentWindow();
            return new JObject { ["count"] = arr.Count, ["open"] = cur != null && ScrollWindow.isWindowActive() ? cur.screen_id : null, ["windows"] = arr };
        }

        static object OpenWindow(string id, string subject)
        {
            // Windows that show "the selected thing" need it chosen first, as the game's own buttons do.
            if (id == "trait_rain_editor")
            {
                if (subject != "gamma" && subject != "delta" && subject != "omega") throw new ArgumentException("trait_rain_editor needs subject = gamma, delta or omega");
                Config.selected_trait_editor = "traits_" + subject + "_rain_edit";
            }
            else if (id == "actor_asset")
            {
                ActorAsset asset = subject != null && AssetManager.actor_library.dict.ContainsKey(subject) ? AssetManager.actor_library.get(subject) : null;
                if (asset == null) throw new ArgumentException("actor_asset needs subject = a creature id (list_assets library='actor_library')");
                BaseDebugAssetElement<ActorAsset>.selected_asset = asset;
            }
            else if (id == "building_asset")
            {
                BuildingAsset asset = subject != null && AssetManager.buildings.dict.ContainsKey(subject) ? AssetManager.buildings.get(subject) : null;
                if (asset == null) throw new ArgumentException("building_asset needs subject = a building type id (list_assets library='buildings')");
                BaseDebugAssetElement<BuildingAsset>.selected_asset = asset;
            }
            if (!AssetManager.window_library.dict.ContainsKey(id)) throw new ArgumentException("unknown window: " + id + " (see list_windows)");
            if (id == "premium_menu" || id.StartsWith("premium")) throw new InvalidOperationException("the purchase windows are not opened by this server");
            int errors = CoreTools.GameErrors();
            ScrollWindow.showWindow(id);
            float until = Time.realtimeSinceStartup + 0.6f;   // let the open animation finish
            return new Pending
            {
                What = "opening the window",
                TimeoutSeconds = 10f,
                Poll = () =>
                {
                    if (Time.realtimeSinceStartup < until) return null;
                    ScrollWindow cur = ScrollWindow.getCurrentWindow();
                    return new JObject
                    {
                        ["open"] = cur != null && ScrollWindow.isWindowActive() ? cur.screen_id : null,
                        ["game_errors"] = CoreTools.GameErrors() - errors,
                        ["note"] = "the world is paused while a window is open",
                    };
                },
            };
        }

        static object WindowNav(JObject a)
        {
            string action = Args.Need(a, "action");
            if (!ScrollWindow.isWindowActive()) throw new InvalidOperationException("no window is open (use open_window or inspect first)");
            ScrollWindow win = ScrollWindow.getCurrentWindow();
            int errors = CoreTools.GameErrors();
            Func<JObject> state = () =>
            {
                ScrollWindow cur = ScrollWindow.getCurrentWindow();
                var o = new JObject { ["open"] = cur != null && ScrollWindow.isWindowActive() ? cur.screen_id : null, ["game_errors"] = CoreTools.GameErrors() - errors };
                if (cur != null && ScrollWindow.isWindowActive() && cur.tabs != null)
                {
                    List<WindowMetaTab> tabs = cur.tabs.getContentTabs();
                    WindowMetaTab active = cur.tabs.getActiveTab();
                    var arr = new JArray();
                    for (int i = 0; i < tabs.Count; i++) arr.Add(new JObject { ["index"] = i, ["name"] = tabs[i].name, ["active"] = tabs[i] == active });
                    o["tabs"] = arr;
                }
                return o;
            };
            if (action == "tabs") return state();
            if (action == "back")
            {
                if (ScrollWindow.isAnimationActive()) ScrollWindow.finishAnimations();
                WindowHistory.clickBack();
            }
            else
            {
                List<WindowMetaTab> tabs = win.tabs != null ? win.tabs.getContentTabs() : new List<WindowMetaTab>();
                if (tabs.Count < 2) throw new InvalidOperationException("this window has no tabs to switch");
                int i = tabs.IndexOf(win.tabs.getActiveTab());
                if (action == "tab_next") i++;
                else if (action == "tab_previous") i--;
                else if (action == "tab") { if (!Args.Has(a, "index")) throw new ArgumentException("action=tab needs index"); i = Args.Int(a, "index", 0); if (i < 0 || i >= tabs.Count) throw new ArgumentException("index must be 0.." + (tabs.Count - 1)); }
                else throw new ArgumentException("action must be tabs, tab_next, tab_previous, tab or back");
                tabs[((i % tabs.Count) + tabs.Count) % tabs.Count].doAction();
            }
            float until = Time.realtimeSinceStartup + 0.6f;
            return new Pending { What = "window navigation", TimeoutSeconds = 10f, Poll = () => Time.realtimeSinceStartup < until ? null : state() };
        }

        // ---------- diplomacy ----------

        static Kingdom Kingdom(string id)
        {
            long n;
            if (!long.TryParse(id, out n)) throw new ArgumentException("kingdom ids are numbers, got: " + id);
            Kingdom k = MapBox.instance.kingdoms.get(n);
            if (k == null || !k.isAlive()) throw new ArgumentException("no living kingdom with id " + id + " (see list_kingdoms)");
            return k;
        }

        static Vector2Int Capital(Kingdom k)
        {
            WorldTile t = k.capital != null ? k.capital.getTile() : null;
            if (t == null) throw new InvalidOperationException("kingdom " + k.name + " has no capital to target");
            return new Vector2Int(t.pos.x, t.pos.y);
        }

        static JToken Diplomacy(JObject a)
        {
            string action = Args.Need(a, "action");
            Kingdom k = Kingdom(Args.Need(a, "kingdom"));
            Kingdom other = Args.Has(a, "other") ? Kingdom(Args.Str(a, "other")) : null;
            int errors = CoreTools.GameErrors();
            var r = new JObject { ["action"] = action, ["kingdom"] = k.name };
            if (other != null) r["other"] = other.name;
            Action needOther = () => { if (other == null || other == k) throw new ArgumentException(action + " needs a second, different kingdom in 'other'"); };

            if (action == "war")
            {
                needOther();
                if (k.isEnemy(other)) throw new InvalidOperationException(k.name + " and " + other.name + " are already at war");
                Config.whisper_A = null; Config.whisper_B = null;
                PowerTools.Click("whisper_of_war", Capital(k));
                PowerTools.Click("whisper_of_war", Capital(other));
                Config.whisper_A = null; Config.whisper_B = null;
                r["at_war"] = k.isEnemy(other);
            }
            else if (action == "alliance")
            {
                needOther();
                if (k.isEnemy(other)) throw new InvalidOperationException(k.name + " and " + other.name + " are at war; end the war first");
                Config.unity_A = null; Config.unity_B = null;
                PowerTools.Click("unity", Capital(k));
                PowerTools.Click("unity", Capital(other));
                Config.unity_A = null; Config.unity_B = null;
                r["allied"] = k.hasAlliance() && k.getAlliance() == other.getAlliance();
                if (k.hasAlliance()) r["alliance"] = k.getAlliance().name;
            }
            else if (action == "end_war")
            {
                needOther();
                War war = MapBox.instance.wars.getWar(k, other, false) ?? MapBox.instance.wars.getWar(other, k, false);
                if (war == null) throw new InvalidOperationException("there is no war between " + k.name + " and " + other.name);
                r["war"] = war.name;
                MapBox.instance.wars.endWar(war);
                r["at_war"] = k.isEnemy(other);
            }
            else if (action == "leave_alliance")
            {
                if (!k.hasAlliance()) throw new InvalidOperationException(k.name + " is not in an alliance");
                Alliance al = k.getAlliance();
                r["alliance"] = al.name;
                al.leave(k);
                r["in_alliance"] = k.hasAlliance();
            }
            else if (action == "dissolve_alliance")
            {
                if (!k.hasAlliance()) throw new InvalidOperationException(k.name + " is not in an alliance");
                Alliance al = k.getAlliance();
                r["alliance"] = al.name;
                MapBox.instance.alliances.dissolveAlliance(al);
                r["in_alliance"] = k.hasAlliance();
            }
            else throw new ArgumentException("unknown action: " + action + " (war, alliance, end_war, leave_alliance, dissolve_alliance)");
            r["game_errors"] = CoreTools.GameErrors() - errors;
            return r;
        }
    }
}
