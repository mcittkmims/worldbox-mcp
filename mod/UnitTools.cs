using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace WorldBoxMcp
{
    // First unit tools: find units and follow one with the camera. Editing comes in phase 4.
    public static class UnitTools
    {
        public static void Register()
        {
            Registry.Add("find_units", "Find living units, optionally by species, near a tile, or the ones with most kills. Returns ids for other unit tools.", true, a => FindUnits(a),
                P.Str("species", "Creature id from list_assets library='actor_library', e.g. human, dragon."),
                P.Num("x", "Centre tile x for a nearby search."), P.Num("y", "Centre tile y."), P.Num("radius", "Search radius in tiles (default 20 when x,y are given)."),
                P.Str("sort", "nearest (default with x,y), kills, age or level."), P.Int("limit", "Max units to return (default 20)."));
            Registry.Add("spawn_unit", "Spawn any creature by its id at a tile, including ones that have no toolbar power. Returns the new unit ids.", true, a => Spawn(a),
                P.Str("species", "Creature id from list_assets library='actor_library'.", true),
                P.Int("x", "Tile x.", true), P.Int("y", "Tile y.", true), P.Int("count", "How many (default 1, max 200)."));
            Registry.Add("camera_follow", "Lock the camera onto a unit, or stop following when no id is given.", true, a => Follow(a),
                P.Str("unit_id", "Unit id from find_units. Omit to stop following."), P.Num("zoom", "Optional zoom to set."));
        }

        public static Actor Unit(string id)
        {
            long n;
            if (!long.TryParse(id, out n)) throw new ArgumentException("unit ids are numbers, got: " + id);
            Actor a = MapBox.instance.units.get(n);
            if (a == null || !a.isAlive()) throw new ArgumentException("no living unit with id " + id);
            return a;
        }

        public static JObject Brief(Actor u)
        {
            var o = new JObject
            {
                ["id"] = u.id.ToString(),
                ["name"] = u.getName(),
                ["species"] = u.asset != null ? u.asset.id : null,
                ["x"] = Mathf.RoundToInt(u.current_position.x),
                ["y"] = Mathf.RoundToInt(u.current_position.y),
                ["age"] = u.getAge(),
                ["level"] = u.level,
            };
            var data = Bind.ActorData.Get(u) as ActorData;
            if (data != null) { o["kills"] = data.kills; o["health"] = data.health; }
            if (u.kingdom != null) o["kingdom"] = u.kingdom.name;
            if (u.city != null) o["city"] = u.city.name;
            if (u.isKing()) o["king"] = true;
            if (u.isFavorite()) o["favorite"] = true;
            return o;
        }

        static JToken FindUnits(JObject a)
        {
            string species = Args.Str(a, "species");
            bool near = Args.Has(a, "x") && Args.Has(a, "y");
            float cx = Args.Num(a, "x", 0f), cy = Args.Num(a, "y", 0f);
            float radius = Args.Num(a, "radius", 20f);
            string sort = Args.Str(a, "sort", near ? "nearest" : "kills");
            int limit = Math.Max(1, Args.Int(a, "limit", 20));
            var found = new List<Actor>();
            var counts = new Dictionary<string, int>();
            foreach (Actor u in MapBox.instance.units)
            {
                if (u == null || !u.isAlive() || u.asset == null) continue;
                if (species != null && u.asset.id != species) continue;
                if (near && (u.current_position - new Vector2(cx, cy)).sqrMagnitude > radius * radius) continue;
                found.Add(u);
                int c; counts.TryGetValue(u.asset.id, out c); counts[u.asset.id] = c + 1;
            }
            Func<Actor, double> key;
            if (sort == "nearest") key = u => (u.current_position - new Vector2(cx, cy)).sqrMagnitude;
            else if (sort == "age") key = u => -u.getAge();
            else if (sort == "level") key = u => -u.level;
            else if (sort == "kills") key = u => { var d = Bind.ActorData.Get(u) as ActorData; return d != null ? -d.kills : 0; };
            else throw new ArgumentException("unknown sort: " + sort);
            found.Sort((p, q) => key(p).CompareTo(key(q)));
            var list = new JArray();
            for (int i = 0; i < found.Count && i < limit; i++) list.Add(Brief(found[i]));
            var bySpecies = new JObject();
            foreach (KeyValuePair<string, int> kv in counts) bySpecies[kv.Key] = kv.Value;
            return new JObject { ["matched"] = found.Count, ["by_species"] = bySpecies, ["units"] = list };
        }

        static JToken Spawn(JObject a)
        {
            string species = Args.Need(a, "species");
            if (!AssetManager.actor_library.dict.ContainsKey(species)) throw new ArgumentException("unknown creature: " + species + " (list_assets library='actor_library')");
            WorldTile tile = Game.Tile(Args.Int(a, "x", -1), Args.Int(a, "y", -1));
            int count = Mathf.Clamp(Args.Int(a, "count", 1), 1, 200);
            int errors = CoreTools.GameErrors();
            var ids = new JArray();
            for (int i = 0; i < count; i++)
            {
                Actor u = MapBox.instance.units.spawnNewUnitByPlayer(species, tile, false, true, 6f, null);
                if (u != null) ids.Add(u.id.ToString());
            }
            return new JObject { ["species"] = species, ["spawned"] = ids.Count, ["unit_ids"] = ids, ["game_errors"] = CoreTools.GameErrors() - errors };
        }

        static JToken Follow(JObject a)
        {
            if (!Args.Has(a, "unit_id"))
            {
                MoveCamera.clearFocusUnitOnly();
                return new JObject { ["following"] = null };
            }
            Actor u = Unit(Args.Str(a, "unit_id"));
            if (Args.Has(a, "zoom")) Game.Camera().forceZoom(Args.Num(a, "zoom", 30f));
            MoveCamera.setFocusUnit(u);
            return new JObject { ["following"] = Brief(u) };
        }
    }
}
