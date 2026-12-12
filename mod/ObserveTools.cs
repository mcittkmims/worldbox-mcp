using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace WorldBoxMcp
{
    // Phase 3 tools: reading the world so an AI knows what exists and where the action is.
    public static class ObserveTools
    {
        public static void Register()
        {
            Registry.Add("world_summary", "Overview of the world: date, age, population by species, kingdoms, and running totals such as deaths and wars.", true, a => WorldSummary());
            Registry.Add("map_grid", "The map as rows of characters, one per 8x8-tile zone: terrain, or which kingdom owns each zone. The first row is the TOP of the map.", true,
                a => MapGrid(Args.Str(a, "layer", "terrain")), P.Str("layer", "terrain (default) or owners."));
            Registry.Add("tile_info", "What is at one map tile: terrain, height, fire, owner, building, units.", true, a => TileInfo(Args.Int(a, "x", -1), Args.Int(a, "y", -1)),
                P.Int("x", "Tile x.", true), P.Int("y", "Tile y (0 is the bottom edge).", true));
            Registry.Add("minimap", "A picture of the whole world, one pixel per tile, saved as a PNG.", true, a => Minimap(Args.Int(a, "scale", 3)),
                P.Int("scale", "Enlarge each tile to this many pixels (default 3)."));
            Registry.Add("list_kingdoms", "Every civilized kingdom: king, capital, cities, population, army, wars, alliance.", true, a => ListKingdoms());
            Registry.Add("list_cities", "Every city: kingdom, position, population, warriors, leader.", true, a => ListCities(Args.Str(a, "kingdom")),
                P.Str("kingdom", "Only cities of the kingdom with this name or id."));
            Registry.Add("list_wars", "Wars in progress: attackers, defenders, deaths.", true, a => ListWars());
            Registry.Add("get_unit", "Full details of one unit: stats, traits, status, what it is doing, and what it belongs to.", true, a => GetUnit(Args.Need(a, "unit_id")),
                P.Str("unit_id", "Unit id from find_units.", true));
            Registry.Add("recent_events", "The world log (kingdoms founded and destroyed, wars, disasters, deaths of kings ...), newest first, with map positions where the game records one.", true,
                a => RecentEvents(Args.Int(a, "after", -1), Args.Int(a, "limit", 30)),
                P.Int("after", "Only events with a timestamp greater than this (use 'latest_timestamp' from the previous call)."), P.Int("limit", "Max events (default 30)."));
            Registry.Add("find_action", "Where things are happening right now: active battles (by deaths), then recent located events. Use it to point the camera.", true, a => FindAction());
            Registry.Add("area_snapshot", "Counts of everything in a small area (terrain types, fire, buildings, units and their health, traits and statuses) plus world-wide counts. Take one before and after an action to see what it changed.", true,
                a => AreaSnapshot(Args.Int(a, "x", -1), Args.Int(a, "y", -1), Args.Int(a, "radius", 4)),
                P.Int("x", "Centre tile x.", true), P.Int("y", "Centre tile y.", true), P.Int("radius", "Radius in tiles (default 4)."));
            Registry.Add("statistics", "The game's statistics panel values (deaths, births, wars ...).", true, a => Statistics(Args.Str(a, "contains")),
                P.Str("contains", "Only statistics whose id contains this text."));
        }

        static string KingdomOf(City c)
        {
            var k = c != null ? Bind.CityKingdom.Get(c) as Kingdom : null;
            return k != null ? k.name : null;
        }

        static JObject WorldSummary()
        {
            MapBox w = MapBox.instance;
            var stats = Bind.MapStats.Get(w) as MapStats;
            var o = new JObject
            {
                ["world_name"] = stats.name,
                ["year"] = Date.getCurrentYear(),
                ["month"] = Date.getCurrentMonth(),
                ["age"] = stats.world_age_id,
                ["map_size"] = new JObject { ["width"] = MapBox.width, ["height"] = MapBox.height },
                ["units"] = w.units.Count,
                ["cities"] = w.cities.Count,
                ["kingdoms"] = w.kingdoms.Count,
                ["wars"] = w.wars.Count,
                ["alliances"] = w.alliances.Count,
                ["cultures"] = w.cultures.Count,
                ["religions"] = w.religions.Count,
            };
            var counts = new Dictionary<string, int>();
            foreach (Actor u in w.units)
            {
                if (u == null || !u.isAlive() || u.asset == null) continue;
                int c; counts.TryGetValue(u.asset.id, out c); counts[u.asset.id] = c + 1;
            }
            var species = new List<KeyValuePair<string, int>>(counts);
            species.Sort((p, q) => q.Value.CompareTo(p.Value));
            var pop = new JObject();
            for (int i = 0; i < species.Count && i < 25; i++) pop[species[i].Key] = species[i].Value;
            o["population_by_species"] = pop;
            o["kingdom_list"] = ListKingdoms();
            // Every running total the game keeps for this world, read by reflection so new counters appear on their own.
            var totals = new JObject();
            foreach (FieldInfo f in typeof(MapStats).GetFields(BindingFlags.Instance | BindingFlags.Public))
                if (f.FieldType == typeof(long)) { long v = (long)f.GetValue(stats); if (v != 0) totals[f.Name] = v; }
            foreach (PropertyInfo p in typeof(MapStats).GetProperties(BindingFlags.Instance | BindingFlags.Public))
                if (p.PropertyType == typeof(long) && p.CanRead && p.GetIndexParameters().Length == 0)
                {
                    try { long v = (long)p.GetValue(stats, null); if (v != 0) totals[p.Name] = v; } catch { }
                }
            o["totals"] = totals;
            return o;
        }

        static JToken MapGrid(string layer)
        {
            object zc = Bind.ZoneCalculator.Get(MapBox.instance);
            var calc = zc as ZoneCalculator;
            if (calc == null) throw new GameBindingException("not available on this game version: zone calculator");
            bool owners = layer == "owners";
            if (!owners && layer != "terrain") throw new ArgumentException("layer must be terrain or owners");
            var letters = new Dictionary<string, char>();
            const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
            var rows = new JArray();
            for (int zy = calc.zones_total_y - 1; zy >= 0; zy--)
            {
                var sb = new StringBuilder(calc.zones_total_x);
                for (int zx = 0; zx < calc.zones_total_x; zx++)
                {
                    TileZone z = calc.getZone(zx, zy);
                    WorldTile t = z != null ? z.centerTile : null;
                    if (t == null) { sb.Append(' '); continue; }
                    TileTypeBase type = t.Type;
                    char terrain = type.lava ? '!' : type.ocean || type.liquid ? '~' : type.mountains ? '^' : '.';
                    if (!owners) { sb.Append(terrain); continue; }
                    string kingdom = KingdomOf(z.city);
                    if (kingdom == null) { sb.Append(terrain == '~' ? '~' : '.'); continue; }
                    char letter;
                    if (!letters.TryGetValue(kingdom, out letter))
                    {
                        letter = letters.Count < alphabet.Length ? alphabet[letters.Count] : '#';
                        letters[kingdom] = letter;
                    }
                    sb.Append(letter);
                }
                rows.Add(sb.ToString());
            }
            var legend = new JObject { ["~"] = "water", ["."] = owners ? "unclaimed land" : "land" };
            if (!owners) { legend["^"] = "mountain"; legend["!"] = "lava"; }
            foreach (KeyValuePair<string, char> kv in letters) legend[kv.Value.ToString()] = kv.Key;
            return new JObject
            {
                ["layer"] = layer, ["tiles_per_cell"] = 8, ["columns"] = calc.zones_total_x, ["rows_count"] = calc.zones_total_y,
                ["how_to_read"] = "rows[0] is the top of the map (highest y). Cell (col,row) covers tiles x = col*8 .. col*8+7, y = (rows_count-1-row)*8 .. +7.",
                ["legend"] = legend, ["rows"] = rows,
            };
        }

        static JToken TileInfo(int x, int y)
        {
            WorldTile t = Game.Tile(x, y);
            var o = new JObject
            {
                ["x"] = x, ["y"] = y,
                ["type"] = t.main_type != null ? t.main_type.id : null,
                ["top_type"] = t.top_type != null ? t.top_type.id : null,
                ["water"] = t.Type.liquid, ["mountain"] = t.Type.mountains, ["lava"] = t.Type.lava,
                ["height"] = t.Height,
                ["on_fire"] = t.isOnFire(), ["frozen"] = t.isFrozen(),
                ["units"] = t.countUnits(),
            };
            if (t.building != null)
            {
                var asset = Bind.BuildingAsset.Get(t.building) as Asset;
                if (asset != null) o["building"] = asset.id;
            }
            City c = t.zone != null ? t.zone.city : null;
            if (c != null) { o["city"] = c.name; o["kingdom"] = KingdomOf(c); }
            return o;
        }

        static JToken Minimap(int scale)
        {
            scale = Mathf.Clamp(scale, 1, 8);
            MapBox.instance.redrawMiniMap(true);
            Texture2D tex = PreviewHelper.convertMapToTexture();
            int w = tex.width * scale, h = tex.height * scale;
            RenderTexture rt = RenderTexture.GetTemporary(w, h, 0);
            FilterMode old = tex.filterMode;
            tex.filterMode = FilterMode.Point;
            Graphics.Blit(tex, rt);
            tex.filterMode = old;
            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = rt;
            var big = new Texture2D(w, h, TextureFormat.RGB24, false);
            big.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            big.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            string dir = Path.Combine(Application.temporaryCachePath, "worldbox-mcp");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "minimap_" + Time.frameCount + ".png");
            File.WriteAllBytes(path, big.EncodeToPNG());
            UnityEngine.Object.Destroy(big);
            UnityEngine.Object.Destroy(tex);
            return new JObject { ["file"] = path, ["width"] = w, ["height"] = h, ["pixels_per_tile"] = scale, ["note"] = "The top of the image is the top of the map (highest y)." };
        }

        static JArray ListKingdoms()
        {
            var a = new JArray();
            foreach (Kingdom k in MapBox.instance.kingdoms)
            {
                if (k == null || !k.isAlive()) continue;
                var o = new JObject
                {
                    ["id"] = k.id.ToString(), ["name"] = k.name,
                    ["cities"] = k.countCities(), ["population"] = k.getPopulationPeople(), ["warriors"] = k.countTotalWarriors(),
                };
                if (k.king != null) o["king"] = k.king.getName();
                if (k.capital != null)
                {
                    o["capital"] = k.capital.name;
                    WorldTile t = k.capital.getTile();
                    if (t != null) { o["capital_x"] = t.pos.x; o["capital_y"] = t.pos.y; }
                }
                var wars = new JArray();
                foreach (War war in k.getWars()) if (war != null && !war.hasEnded()) wars.Add(war.name);
                if (wars.Count > 0) o["wars"] = wars;
                Alliance al = k.getAlliance();
                if (al != null) o["alliance"] = al.name;
                a.Add(o);
            }
            return a;
        }

        static JToken ListCities(string kingdom)
        {
            var a = new JArray();
            foreach (City c in MapBox.instance.cities)
            {
                if (c == null || !c.isAlive()) continue;
                var k = Bind.CityKingdom.Get(c) as Kingdom;
                if (kingdom != null && (k == null || (k.name != kingdom && k.id.ToString() != kingdom))) continue;
                var o = new JObject
                {
                    ["id"] = c.id.ToString(), ["name"] = c.name, ["kingdom"] = k != null ? k.name : null,
                    ["population"] = c.getPopulationPeople(), ["warriors"] = c.countWarriors(), ["zones"] = c.countZones(),
                };
                WorldTile t = c.getTile();
                if (t != null) { o["x"] = t.pos.x; o["y"] = t.pos.y; }
                if (c.isCapitalCity()) o["capital"] = true;
                if (c.leader != null) o["leader"] = c.leader.getName();
                a.Add(o);
            }
            return a;
        }

        static JToken ListWars()
        {
            var a = new JArray();
            foreach (War war in MapBox.instance.wars)
            {
                if (war == null || !war.isAlive() || war.hasEnded()) continue;
                var attackers = new JArray(); foreach (Kingdom k in war.getAttackers()) attackers.Add(k.name);
                var defenders = new JArray(); foreach (Kingdom k in war.getDefenders()) defenders.Add(k.name);
                a.Add(new JObject
                {
                    ["id"] = war.id.ToString(), ["name"] = war.name, ["attackers"] = attackers, ["defenders"] = defenders,
                    ["total_war"] = war.isTotalWar(), ["dead_attackers"] = war.getDeadAttackers(),
                });
            }
            return a;
        }

        static JToken GetUnit(string id)
        {
            Actor u = UnitTools.Unit(id);
            JObject o = UnitTools.Brief(u);
            o["health_max"] = u.getMaxHealth();
            var traits = new JArray(); foreach (ActorTrait t in u.getTraits()) traits.Add(t.id);
            o["traits"] = traits;
            var statuses = new JArray();
            foreach (Status st in u.getStatuses()) if (!st.is_finished) statuses.Add(st.asset.id);
            o["statuses"] = statuses;
            o["doing"] = Clean(u.getTaskText());
            o["profession"] = u.getProfession().ToString();
            if (u.clan != null) o["clan"] = u.clan.name;
            if (u.culture != null) o["culture"] = u.culture.name;
            if (u.religion != null) o["religion"] = u.religion.name;
            if (u.language != null) o["language"] = u.language.name;
            if (u.family != null) o["family"] = u.family.name;
            if (u.subspecies != null) o["subspecies"] = u.subspecies.name;
            var data = Bind.ActorData.Get(u) as ActorData;
            if (data != null) o["data"] = CoreTools.DescribeProperties(data);
            return o;
        }

        static readonly Regex Tags = new Regex("<[^>]+>");
        static string Clean(string s) { return s == null ? null : Tags.Replace(s, "").Trim(); }

        // Same steps as the game's own log window, without needing a UI text field.
        static string Render(WorldLogMessage m)
        {
            try
            {
                WorldLogAsset asset = m.getAsset();
                if (asset == null) return m.asset_id;
                string key = asset.random_ids > 0 ? asset.getLocaleID(m.timestamp % asset.random_ids + 1) : asset.getLocaleID();
                string text = LocalizedTextManager.getText(key);
                if (asset.text_replacer != null) asset.text_replacer(m, ref text);
                return Clean(text);
            }
            catch { return m.asset_id; }
        }

        static JObject Event(WorldLogMessage m)
        {
            var o = new JObject { ["timestamp"] = m.timestamp, ["date"] = Date.getDate(m.timestamp), ["type"] = m.asset_id, ["text"] = Render(m) };
            if (m.x.HasValue && m.y.HasValue) { o["x"] = m.x.Value; o["y"] = m.y.Value; }
            if (m.unit_id >= 0) o["unit_id"] = m.unit_id.ToString();
            if (m.kingdom_id >= 0) o["kingdom_id"] = m.kingdom_id.ToString();
            return o;
        }

        static JToken RecentEvents(int after, int limit)
        {
            var a = new JArray();
            int latest = after;
            using (ListPool<WorldLogMessage> msgs = db.DBGetter.getWorldLogMessages())
            {
                foreach (WorldLogMessage m in msgs)
                {
                    if (m.timestamp > latest) latest = m.timestamp;
                    if (m.timestamp <= after || a.Count >= limit) continue;
                    a.Add(Event(m));
                }
            }
            return new JObject { ["latest_timestamp"] = latest, ["count"] = a.Count, ["events"] = a };
        }

        static JToken FindAction()
        {
            var battles = new List<BattleContainer>();
            HashSet<BattleContainer> set = BattleKeeperManager.get();
            if (set != null) foreach (BattleContainer b in set) if (b != null && b.tile != null) battles.Add(b);
            battles.Sort((p, q) => q.getDeathsTotal().CompareTo(p.getDeathsTotal()));
            var bs = new JArray();
            foreach (BattleContainer b in battles)
            {
                var o = new JObject { ["x"] = b.tile.pos.x, ["y"] = b.tile.pos.y, ["deaths"] = b.getDeathsTotal() };
                City c = b.tile.zone != null ? b.tile.zone.city : null;
                if (c != null) { o["near_city"] = c.name; o["kingdom"] = KingdomOf(c); }
                bs.Add(o);
            }
            var located = new JArray();
            using (ListPool<WorldLogMessage> msgs = db.DBGetter.getWorldLogMessages())
            {
                foreach (WorldLogMessage m in msgs)
                {
                    if (located.Count >= 8) break;
                    if (m.x.HasValue && m.y.HasValue) located.Add(Event(m));
                }
            }
            return new JObject
            {
                ["battles"] = bs,
                ["battles_note"] = "Battles appear after deaths in combat and fade a couple of seconds after the last one, so check while the world is running.",
                ["recent_located_events"] = located,
            };
        }

        static JToken AreaSnapshot(int cx, int cy, int r)
        {
            Game.Tile(cx, cy);
            MapBox w = MapBox.instance;
            var terrain = new SortedDictionary<string, int>();
            int fire = 0, frozen = 0, buildings = 0, heightSum = 0;
            for (int y = cy - r; y <= cy + r; y++)
                for (int x = cx - r; x <= cx + r; x++)
                {
                    if (x < 0 || y < 0 || x >= MapBox.width || y >= MapBox.height) continue;
                    WorldTile t = w.GetTile(x, y);
                    string key = (t.main_type != null ? t.main_type.id : "?") + (t.top_type != null ? "+" + t.top_type.id : "");
                    int c; terrain.TryGetValue(key, out c); terrain[key] = c + 1;
                    if (t.isOnFire()) fire++;
                    if (t.isFrozen()) frozen++;
                    if (t.building != null) buildings++;
                    heightSum += t.Height;
                }
            int units = 0, health = 0, traits = 0, statuses = 0;
            var species = new SortedDictionary<string, int>();
            foreach (Actor u in w.units)
            {
                if (u == null || !u.isAlive() || u.asset == null) continue;
                if ((u.current_position - new Vector2(cx, cy)).sqrMagnitude > (r + 2) * (r + 2)) continue;
                units++; health += u.getHealth(); traits += u.getTraits().Count; statuses += u.countStatusEffects();
                int c; species.TryGetValue(u.asset.id, out c); species[u.asset.id] = c + 1;
            }
            var terrainJson = new JObject(); foreach (KeyValuePair<string, int> kv in terrain) terrainJson[kv.Key] = kv.Value;
            var speciesJson = new JObject(); foreach (KeyValuePair<string, int> kv in species) speciesJson[kv.Key] = kv.Value;
            ScrollWindow win = ScrollWindow.isWindowActive() ? ScrollWindow.getCurrentWindow() : null;
            return new JObject
            {
                ["area"] = new JObject
                {
                    ["terrain"] = terrainJson, ["tiles_on_fire"] = fire, ["tiles_frozen"] = frozen, ["buildings"] = buildings, ["height_sum"] = heightSum,
                    ["units"] = units, ["units_health"] = health, ["units_traits"] = traits, ["units_statuses"] = statuses, ["species"] = speciesJson,
                },
                ["world"] = new JObject
                {
                    ["units"] = w.units.Count, ["buildings"] = w.buildings.Count, ["cities"] = w.cities.Count, ["kingdoms"] = w.kingdoms.Count,
                    ["wars"] = w.wars.Count, ["alliances"] = w.alliances.Count,
                    ["drops_in_air"] = Convert.ToInt32(Bind.DropsActive.Get(w.drop_manager)),
                    ["effects_playing"] = Convert.ToInt32(Bind.EffectsActive.Call(Bind.StackEffects.Get(w))),
                    ["open_window"] = win != null ? win.screen_id : null,
                    ["age"] = (Bind.MapStats.Get(w) as MapStats).world_age_id,
                },
            };
        }

        static JToken Statistics(string contains)
        {
            var o = new JObject();
            foreach (StatisticsAsset s in AssetManager.statistics_library.list)
            {
                if (contains != null && s.id.IndexOf(contains, StringComparison.OrdinalIgnoreCase) < 0) continue;
                try { string v = s.string_action != null ? s.string_action(s) : null; if (v != null) o[s.id] = Clean(v); }
                catch { }
            }
            return o;
        }
    }
}
