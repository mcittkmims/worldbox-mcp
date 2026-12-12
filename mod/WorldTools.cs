using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace WorldBoxMcp
{
    // Object pages, disasters, plots, items and buildings.
    public static class WorldTools
    {
        public static void Register()
        {
            Registry.Add("inspect", "Select a unit, kingdom, city, culture, religion, clan, language, subspecies, family, alliance, war, army or plot and open its page in the game, as clicking it would. The world is paused while the page is open; close_windows resumes.", true, a => Inspect(a),
                P.Str("kind", "unit, or a kind from list_meta.", true), P.Str("id", "Id from find_units or list_meta.", true),
                P.Bool("open_page", "false selects it (shows its bar on the toolbar) without opening the page (default true)."));

            Registry.Add("list_disasters", "List the natural disasters the game can throw (tornado, meteorite, invasions ...).", false, a => ListDisasters());
            Registry.Add("trigger_disaster", "Make one of the game's natural disasters happen now, somewhere the game chooses.", true, a => TriggerDisaster(Args.Need(a, "id")),
                P.Str("id", "Disaster id from list_disasters.", true));

            Registry.Add("start_plot", "Make a unit start a plot (rebellion, new war, alliance, summon ... see list_assets library='plots_library'). Running plots: list_meta kind='plot'.", true, a => StartPlot(a),
                P.Str("unit_id", "The plotter, usually a king, leader or clan member.", true), P.Str("plot", "Plot id.", true));
            Registry.Add("cancel_plot", "Cancel a running plot.", true, a => CancelPlot(Args.Need(a, "id")), P.Str("id", "Plot id from list_meta kind='plot'.", true));

            Registry.Add("edit_items", "Show a unit's equipment, give it an item, or take one away (ids: list_assets library='items').", true, a => EditItems(a),
                P.Str("unit_id", "Unit id.", true), P.List("give", "Item ids to give."), P.List("take", "Item ids to take away."));

            Registry.Add("find_buildings", "Find buildings (houses, trees, minerals, ruins ...) near a tile.", true, a => FindBuildings(a),
                P.Int("x", "Centre tile x.", true), P.Int("y", "Centre tile y.", true), P.Int("radius", "Radius in tiles (default 10)."),
                P.Str("contains", "Only building types whose id contains this text, e.g. house, tree."),
                P.Bool("city_only", "Only buildings that belong to a city."), P.Int("limit", "Max buildings to list (default 40)."));
            Registry.Add("edit_building", "Turn a building into ruins or remove it.", true, a => EditBuilding(Args.Need(a, "id"), Args.Need(a, "action")),
                P.Str("id", "Building id from find_buildings.", true), P.Str("action", "ruin or destroy.", true));
        }

        static object Inspect(JObject a)
        {
            string kind = Args.Need(a, "kind"), id = Args.Need(a, "id");
            bool open = Args.Bool(a, "open_page", true);
            int errors = CoreTools.GameErrors();
            string window;
            ScrollWindow.hideAllEvent(false);
            if (kind == "unit")
            {
                Actor u = UnitTools.Unit(id);
                SelectedUnit.clear();
                SelectedUnit.select(u);
                window = "unit";
            }
            else
            {
                NanoObject o = EditTools.Meta(kind, id);
                MetaTypeAsset meta = o.getMetaTypeAsset();
                if (meta == null || meta.set_selected == null || string.IsNullOrEmpty(meta.window_name)) throw new ArgumentException(kind + " has no page in the game");
                meta.set_selected(o);
                SelectedObjects.setNanoObject(o);
                window = meta.window_name;
            }
            if (!open) return new JObject { ["selected"] = kind + " " + id };
            ScrollWindow.showWindow(window);
            float until = Time.realtimeSinceStartup + 0.6f;
            return new Pending
            {
                What = "opening the page", TimeoutSeconds = 10f,
                Poll = () =>
                {
                    if (Time.realtimeSinceStartup < until) return null;
                    ScrollWindow cur = ScrollWindow.getCurrentWindow();
                    return new JObject
                    {
                        ["open"] = cur != null && ScrollWindow.isWindowActive() ? cur.screen_id : null,
                        ["game_errors"] = CoreTools.GameErrors() - errors,
                        ["note"] = "the world is paused while a page is open",
                    };
                },
            };
        }

        static JToken ListDisasters()
        {
            var arr = new JArray();
            foreach (DisasterAsset d in AssetManager.disasters.list)
            {
                var o = new JObject { ["id"] = d.id, ["type"] = d.type.ToString() };
                if (!string.IsNullOrEmpty(d.spawn_asset_unit)) o["spawns"] = d.spawn_asset_unit;
                if (d.min_world_population > 0) o["natural_min_population"] = d.min_world_population;
                if (d.min_world_cities > 0) o["natural_min_cities"] = d.min_world_cities;
                if (d.premium_only) o["premium"] = true;
                arr.Add(o);
            }
            return new JObject { ["disasters"] = arr };
        }

        static JToken TriggerDisaster(string id)
        {
            DisasterAsset d = AssetManager.disasters.dict.ContainsKey(id) ? AssetManager.disasters.get(id) : null;
            if (d == null) throw new ArgumentException("unknown disaster: " + id + " (see list_disasters)");
            if (d.action == null) throw new InvalidOperationException("disaster " + id + " has no action");
            if (d.premium_only && !Config.hasPremium) throw new InvalidOperationException("disaster " + id + " needs the premium version of the game");
            int errors = CoreTools.GameErrors();
            int units = MapBox.instance.units.Count;
            d.action(d);
            return new JObject { ["triggered"] = id, ["units_before"] = units, ["units_after"] = MapBox.instance.units.Count, ["game_errors"] = CoreTools.GameErrors() - errors,
                ["note"] = "the game picks the place and may do nothing if the world does not suit this disaster; check recent_events" };
        }

        static JToken StartPlot(JObject a)
        {
            Actor u = UnitTools.Unit(Args.Need(a, "unit_id"));
            string id = Args.Need(a, "plot");
            PlotAsset plot = AssetManager.plots_library.dict.ContainsKey(id) ? AssetManager.plots_library.get(id) : null;
            if (plot == null) throw new ArgumentException("unknown plot: " + id + " (list_assets library='plots_library')");
            int errors = CoreTools.GameErrors();
            long before = MapBox.instance.plots.Count;
            bool possible = plot.check_is_possible == null || plot.check_is_possible(u);
            bool started = MapBox.instance.plots.tryStartPlot(u, plot, true);
            var r = new JObject { ["plot"] = id, ["by"] = UnitTools.Brief(u), ["game_says_possible"] = possible, ["started"] = started && MapBox.instance.plots.Count > before,
                ["running_plots"] = MapBox.instance.plots.Count, ["game_errors"] = CoreTools.GameErrors() - errors };
            return r;
        }

        static JToken CancelPlot(string id)
        {
            var plot = (Plot)EditTools.Meta("plot", id);
            string name = plot.name;
            MapBox.instance.plots.cancelPlot(plot);
            return new JObject { ["cancelled"] = name, ["running_plots"] = MapBox.instance.plots.Count };
        }

        static JArray Equipment(Actor u)
        {
            var arr = new JArray();
            if (u.equipment == null) return arr;
            foreach (ActorEquipmentSlot slot in u.equipment)
            {
                if (slot.isEmpty()) continue;
                Item it = slot.getItem();
                arr.Add(new JObject { ["id"] = it.id.ToString(), ["item"] = it.asset.id, ["name"] = it.getName() });
            }
            return arr;
        }

        static JToken EditItems(JObject a)
        {
            Actor u = UnitTools.Unit(Args.Need(a, "unit_id"));
            List<string> give = Args.List(a, "give"), take = Args.List(a, "take");
            var done = new JArray();
            var refused = new JArray();
            int errors = CoreTools.GameErrors();
            if ((give.Count > 0 || take.Count > 0) && (!u.canEditEquipment() || u.equipment == null))
                throw new InvalidOperationException("this kind of unit cannot carry equipment");
            foreach (string id in take)
            {
                bool found = false;
                foreach (ActorEquipmentSlot slot in u.equipment)
                    if (!slot.isEmpty() && slot.getItem().asset.id == id) { slot.takeAwayItem(); found = true; done.Add("took " + id); break; }
                if (!found) refused.Add("did not carry " + id);
            }
            foreach (string id in give)
            {
                EquipmentAsset asset = AssetManager.items.dict.ContainsKey(id) ? AssetManager.items.get(id) : null;
                if (asset == null) throw new ArgumentException("unknown item: " + id + " (list_assets library='items')");
                if (!asset.can_be_given || !asset.show_in_meta_editor) { refused.Add(id + " is a built-in attack, not equipment a unit can be given"); continue; }
                if (!u.asset.canEditItem(asset)) { refused.Add("this unit cannot use " + id); continue; }
                Item item = MapBox.instance.items.generateItem(asset, u.kingdom, null, 1, u, 0, true);
                u.equipment.setItem(item, u);
                done.Add("gave " + id);
            }
            u.setStatsDirty();
            return new JObject { ["done"] = done, ["refused"] = refused, ["equipment"] = Equipment(u), ["game_errors"] = CoreTools.GameErrors() - errors };
        }

        static JObject BuildingBrief(Building b)
        {
            var asset = Bind.BuildingAsset.Get(b) as BuildingAsset;
            var o = new JObject { ["id"] = b.id.ToString(), ["type"] = asset != null ? asset.id : null };
            if (b.current_tile != null) { o["x"] = b.current_tile.pos.x; o["y"] = b.current_tile.pos.y; }
            if (b.current_tile != null && b.city != null) o["city"] = b.city.name;
            if ((bool)EditTools.Invoke(b, "isRuin")) o["ruin"] = true;
            return o;
        }

        static JToken FindBuildings(JObject a)
        {
            int cx = Args.Int(a, "x", 0), cy = Args.Int(a, "y", 0), r = Math.Max(0, Args.Int(a, "radius", 10));
            Game.Tile(cx, cy);
            string contains = Args.Str(a, "contains");
            bool cityOnly = Args.Bool(a, "city_only", false);
            int limit = Math.Max(1, Args.Int(a, "limit", 40));
            var seen = new HashSet<Building>();
            var byType = new SortedDictionary<string, int>();
            var list = new JArray();
            for (int y = cy - r; y <= cy + r; y++)
                for (int x = cx - r; x <= cx + r; x++)
                {
                    if (x < 0 || y < 0 || x >= MapBox.width || y >= MapBox.height) continue;
                    Building b = MapBox.instance.GetTileSimple(x, y).building;
                    if (b == null || !b.isAlive() || !seen.Add(b)) continue;
                    var asset = Bind.BuildingAsset.Get(b) as BuildingAsset;
                    string type = asset != null ? asset.id : "?";
                    if (contains != null && type.IndexOf(contains, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (cityOnly && b.city == null) continue;
                    int c; byType.TryGetValue(type, out c); byType[type] = c + 1;
                    if (list.Count < limit) list.Add(BuildingBrief(b));
                }
            var types = new JObject();
            int total = 0;
            foreach (KeyValuePair<string, int> kv in byType) { types[kv.Key] = kv.Value; total += kv.Value; }
            return new JObject { ["matched"] = total, ["by_type"] = types, ["buildings"] = list };
        }

        static JToken EditBuilding(string id, string action)
        {
            long n;
            if (!long.TryParse(id, out n)) throw new ArgumentException("building ids are numbers, got: " + id);
            Building b = MapBox.instance.buildings.get(n);
            if (b == null || !b.isAlive()) throw new ArgumentException("no building with id " + id + " (see find_buildings)");
            JObject before = BuildingBrief(b);
            int errors = CoreTools.GameErrors();
            if (action == "ruin") EditTools.Invoke(b, "makeRuins");
            else if (action == "destroy") EditTools.Invoke(b, "startDestroyBuilding");
            else throw new ArgumentException("action must be ruin or destroy");
            return new JObject { ["action"] = action, ["building"] = before, ["game_errors"] = CoreTools.GameErrors() - errors };
        }
    }
}
