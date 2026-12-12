using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace WorldBoxMcp
{
    // Editing tools: new worlds, terrain painting, unit edits, traits of kingdoms/cultures/..., DNA, world laws, ages.
    public static class EditTools
    {
        public static void Register()
        {
            Registry.Add("list_world_options", "List the world templates, map sizes and generator settings (with allowed ranges) that generate_world accepts.", false, a => WorldOptions(Args.Str(a, "template")),
                P.Str("template", "Show generator settings as they apply to this template (default: the current one)."));
            Registry.Add("generate_world", "Create a brand new world, replacing the current one (unsaved progress is lost). Template 'empty' gives a blank map to build on.", false, a => GenerateWorld(a),
                P.Str("template", "Template id from list_world_options, e.g. continent, islands, empty."),
                P.Str("size", "Map size id: tiny, small, standard, large, huge, gigantic, titanic, iceberg."),
                P.Obj("settings", "Generator settings to change, e.g. {\"gen_random_shapes\": 10}. Ids and ranges come from list_world_options."),
                P.Num("timeout", "Seconds to wait for generation (default 180)."));

            Registry.Add("list_tiles", "List the terrain tile ids paint_terrain accepts: ground types (main) and surface types (top, e.g. biome grass).", false, a => ListTiles());
            Registry.Add("paint_terrain", "Set terrain directly, without brush powers. Either fill a rectangle with one tile, or draw a picture from rows of characters with a legend. y grows upward; x,y is the bottom-left corner.", true, a => PaintTerrain(a),
                P.Int("x", "Left tile x.", true), P.Int("y", "Bottom tile y.", true),
                P.Str("tile", "Rectangle mode: tile id, or 'ground+surface' such as soil_low+grass_low."),
                P.Int("width", "Rectangle mode: width in tiles."), P.Int("height", "Rectangle mode: height in tiles."),
                P.List("rows", "Picture mode: rows of characters, top row first. Each character is one cell."),
                P.Obj("legend", "Picture mode: character -> tile id (or 'ground+surface'). Characters not in the legend are left untouched."),
                P.Int("scale", "Picture mode: tiles per character cell (default 1)."));

            Registry.Add("edit_unit", "Change one unit: traits, name, status effects, health, favorite, or kill it.", true, a => EditUnit(a),
                P.Str("unit_id", "Unit id from find_units.", true),
                P.List("add_traits", "Trait ids to add (list_assets library='traits')."), P.List("remove_traits", "Trait ids to remove."),
                P.Bool("remove_opposites", "When adding, remove conflicting traits first (default true)."),
                P.Str("name", "New name."),
                P.List("add_statuses", "Status effect ids to apply (list_assets library='status'), e.g. burning, frozen."),
                P.List("remove_statuses", "Status effect ids to end."),
                P.Num("status_seconds", "Override duration for added statuses."),
                P.Int("health", "Set current health."), P.Bool("full_health", "Restore to full health."),
                P.Bool("favorite", "Mark or unmark as favorite."), P.Bool("kill", "Kill the unit."));

            Registry.Add("list_meta", "List the living kingdoms, cities, cultures, religions, clans, languages, subspecies, families or alliances with their ids and traits.", true,
                a => ListMeta(Args.Need(a, "kind"), Args.Int(a, "limit", 50)),
                P.Str("kind", "kingdom, city, culture, religion, clan, language, subspecies, family, alliance, plot, war, army, item, book.", true), P.Int("limit", "Max entries (default 50)."));
            Registry.Add("edit_meta", "Rename a kingdom, city, culture, religion, clan, language or subspecies, or add/remove its traits.", true, a => EditMeta(a),
                P.Str("kind", "kingdom, city, culture, religion, clan, language, subspecies, family, alliance.", true),
                P.Str("id", "Id from list_meta.", true),
                P.List("add_traits", "Trait ids to add (libraries: kingdoms_traits, culture_traits, religion_traits, clan_traits, language_traits, subspecies_traits)."),
                P.List("remove_traits", "Trait ids to remove."),
                P.Bool("remove_opposites", "When adding, remove conflicting traits first (default true)."),
                P.Str("name", "New name."), P.Bool("favorite", "Mark or unmark as favorite."), P.Str("motto", "Kingdoms only: new motto."));

            Registry.Add("get_dna", "Show the genes of a subspecies: every chromosome and what sits at each position.", true, a => GetDna(Subspecies(a)),
                P.Str("subspecies_id", "Subspecies id from list_meta kind='subspecies'."), P.Str("unit_id", "Or a unit; its subspecies is used."));
            Registry.Add("set_gene", "Put a gene at one position of a subspecies' chromosome (ids: list_assets library='gene_library'). Affects every unit of that subspecies.", true, a => SetGene(a),
                P.Str("subspecies_id", "Subspecies id."), P.Str("unit_id", "Or a unit; its subspecies is used."),
                P.Int("chromosome", "Chromosome number from get_dna (0-based).", true), P.Int("position", "Position in the chromosome (0-based).", true),
                P.Str("gene", "Gene id; use 'empty' to clear the position.", true));

            Registry.Add("set_trait_rain", "Choose which traits a trait rain power gives or takes away (the rain's editor window). Then use the power traits_gamma_rain, traits_delta_rain or traits_omega_rain on units.", false, a => SetTraitRain(a),
                P.Str("rain", "gamma, delta or omega.", true),
                P.List("traits", "Trait ids (list_assets library='traits'). Omit to only read the current choice."),
                P.Str("mode", "add (the rain gives the traits) or remove (it takes them away)."));

            Registry.Add("list_world_laws", "List all world laws and whether each is on.", true, a => ListLaws());
            Registry.Add("set_world_law", "Turn a world law on or off, the same way the laws window does.", true,
                a => SetLaw(Args.Need(a, "id"), Args.Bool(a, "enabled", true)),
                P.Str("id", "Law id from list_world_laws.", true), P.Bool("enabled", "true = on, false = off.", true));

            Registry.Add("get_age", "Show the current world age, the age wheel slots and whether ages advance.", true, a => GetAge());
            Registry.Add("set_age", "Change the world age now, pause or resume the age wheel, or change how fast ages pass.", true, a => SetAge(a),
                P.Str("age", "Age id (list_assets library='era_library') to switch to right now."),
                P.Bool("next", "Skip to the next age on the wheel."),
                P.Bool("randomize", "Re-roll which ages sit on the wheel."),
                P.Bool("playing", "false freezes the current age, true lets ages advance."),
                P.Num("speed", "Age speed multiplier."));
        }

        // ---------- small reflection helpers for public game members reached by name ----------

        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy;

        internal static object Field(object target, string name)
        {
            for (Type t = target.GetType(); t != null; t = t.BaseType)
            {
                FieldInfo f = t.GetField(name, Any | BindingFlags.DeclaredOnly);
                if (f != null) return f.GetValue(target);
                PropertyInfo p = t.GetProperty(name, Any | BindingFlags.DeclaredOnly);
                if (p != null) return p.GetValue(target, null);
            }
            throw new GameBindingException("not available on this game version: " + target.GetType().Name + "." + name + " is missing");
        }

        internal static MethodInfo Method(object target, string name, params Type[] first)
        {
            foreach (MethodInfo m in target.GetType().GetMethods(Any))
            {
                if (m.Name != name) continue;
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length < first.Length) continue;
                bool ok = true;
                for (int i = 0; i < ps.Length && ok; i++)
                    ok = i < first.Length ? ps[i].ParameterType == first[i] : ps[i].IsOptional;
                if (ok) return m;
            }
            return null;
        }

        internal static object Invoke(object target, string name, params object[] args)
        {
            var types = new Type[args.Length];
            for (int i = 0; i < args.Length; i++) types[i] = args[i].GetType();
            MethodInfo m = Method(target, name, types);
            if (m == null) throw new GameBindingException("not available on this game version: " + target.GetType().Name + "." + name + " is missing");
            ParameterInfo[] ps = m.GetParameters();
            var full = new object[ps.Length];
            for (int i = 0; i < ps.Length; i++) full[i] = i < args.Length ? args[i] : ps[i].DefaultValue;
            try { return m.Invoke(target, full); }
            catch (TargetInvocationException e) { throw e.InnerException ?? e; }
        }

        // ---------- world generation ----------

        static JToken WorldOptions(string template)
        {
            string tid = template ?? Config.current_map_template;
            MapGenTemplate tpl = AssetManager.map_gen_templates.get(tid);
            if (tpl == null) throw new ArgumentException("unknown template: " + tid);
            var templates = new JArray();
            foreach (MapGenTemplate t in AssetManager.map_gen_templates.list) templates.Add(t.id);
            var sizes = new JArray();
            foreach (MapSizeAsset s in AssetManager.map_sizes.list)
                sizes.Add(new JObject { ["id"] = s.id, ["tiles_per_side"] = s.size * 64 });
            string keep = Config.current_map_template;
            var settings = new JArray();
            try
            {
                Config.current_map_template = tid;   // the settings read from the current template
                foreach (MapGenSettingsAsset s in AssetManager.map_gen_settings.list)
                {
                    var o = new JObject { ["id"] = s.id, ["min"] = s.min_value, ["max"] = s.max_value };
                    if (s.is_switch) o["switch"] = true;
                    o["editable"] = s.allowed_check == null || s.allowed_check(tpl);
                    if (s.action_get != null) o["value"] = s.action_get();
                    settings.Add(o);
                }
            }
            finally { Config.current_map_template = keep; }
            return new JObject
            {
                ["current_template"] = keep, ["current_size"] = Config.customMapSize,
                ["templates"] = templates, ["sizes"] = sizes, ["settings_for"] = tid, ["settings"] = settings,
            };
        }

        static object GenerateWorld(JObject a)
        {
            if (!Config.game_loaded || MapBox.instance == null || SmoothLoader.isLoading())
                throw new InvalidOperationException("the game is still loading; call wait_ready first");
            string template = Args.Str(a, "template", Config.current_map_template);
            MapGenTemplate tpl = AssetManager.map_gen_templates.get(template);
            if (tpl == null) throw new ArgumentException("unknown template: " + template + " (see list_world_options)");
            string size = Args.Str(a, "size", Config.customMapSize);
            if (AssetManager.map_sizes.get(size) == null) throw new ArgumentException("unknown size: " + size + " (see list_world_options)");

            Config.current_map_template = template;
            Config.customMapSize = size;
            var applied = new JObject();
            var settings = a["settings"] as JObject;
            if (settings != null)
            {
                foreach (JProperty p in settings.Properties())
                {
                    MapGenSettingsAsset s = AssetManager.map_gen_settings.get(p.Name);
                    if (s == null) throw new ArgumentException("unknown generator setting: " + p.Name);
                    if (s.allowed_check != null && !s.allowed_check(tpl)) throw new ArgumentException("setting " + p.Name + " cannot be changed for template " + template);
                    if (s.action_set == null) throw new ArgumentException("setting " + p.Name + " has no value to set");
                    int v = p.Value.Type == JTokenType.Boolean ? ((bool)p.Value ? 1 : 0) : (int)p.Value;
                    v = Mathf.Clamp(v, s.min_value, s.max_value);
                    s.action_set(v);
                    applied[p.Name] = v;
                }
            }

            ScrollWindow.hideAllEvent(false);
            MapBox.instance.generateNewMap();
            if (!SmoothLoader.isLoading()) throw new InvalidOperationException("the game did not start generating a world");
            float started = Time.realtimeSinceStartup;
            return new Pending
            {
                What = "world generation",
                TimeoutSeconds = Args.Num(a, "timeout", 180f),
                Poll = () =>
                {
                    if (!Game.WorldReady()) return null;
                    return new JObject
                    {
                        ["template"] = template, ["size"] = size, ["settings_applied"] = applied,
                        ["width"] = MapBox.width, ["height"] = MapBox.height,
                        ["seconds"] = Math.Round(Time.realtimeSinceStartup - started, 1),
                    };
                },
            };
        }

        // ---------- terrain ----------

        static JToken ListTiles()
        {
            var main = new JArray();
            foreach (TileType t in AssetManager.tiles.list) main.Add(t.id);
            var top = new JArray();
            foreach (TopTileType t in AssetManager.top_tiles.list) top.Add(t.id);
            return new JObject { ["main"] = main, ["top"] = top, ["note"] = "use 'main+top' to set both, e.g. soil_low+grass_low" };
        }

        sealed class TileSpec { public TileType Main; public TopTileType Top; }

        static TileSpec ParseTile(string spec)
        {
            var r = new TileSpec();
            foreach (string part in spec.Split('+'))
            {
                string id = part.Trim();
                TileType m = AssetManager.tiles.dict.ContainsKey(id) ? AssetManager.tiles.get(id) : null;
                TopTileType t = m == null && AssetManager.top_tiles.dict.ContainsKey(id) ? AssetManager.top_tiles.get(id) : null;
                if (m != null) r.Main = m;
                else if (t != null) r.Top = t;
                else throw new ArgumentException("unknown tile id: " + id + " (see list_tiles)");
            }
            return r;
        }

        static bool Apply(TileSpec s, int x, int y)
        {
            if (x < 0 || y < 0 || x >= MapBox.width || y >= MapBox.height) return false;
            WorldTile tile = MapBox.instance.GetTileSimple(x, y);
            if (tile == null) return false;
            if (s.Main != null && s.Top != null) MapAction.terraformTile(tile, s.Main, s.Top);
            else if (s.Main != null) MapAction.terraformMain(tile, s.Main);
            else MapAction.terraformTop(tile, s.Top);
            return true;
        }

        static JToken PaintTerrain(JObject a)
        {
            int x0 = Args.Int(a, "x", 0), y0 = Args.Int(a, "y", 0);
            int changed = 0, outside = 0;
            List<string> rows = Args.List(a, "rows");
            if (rows.Count > 0)
            {
                var legendArg = a["legend"] as JObject;
                if (legendArg == null) throw new ArgumentException("picture mode needs a legend");
                var legend = new Dictionary<char, TileSpec>();
                foreach (JProperty p in legendArg.Properties())
                {
                    if (p.Name.Length != 1) throw new ArgumentException("legend keys must be single characters, got: " + p.Name);
                    legend[p.Name[0]] = ParseTile((string)p.Value);
                }
                int scale = Math.Max(1, Args.Int(a, "scale", 1));
                int h = rows.Count;
                for (int r = 0; r < h; r++)
                {
                    string row = rows[r];
                    for (int c = 0; c < row.Length; c++)
                    {
                        TileSpec s;
                        if (!legend.TryGetValue(row[c], out s)) continue;
                        for (int dy = 0; dy < scale; dy++)
                            for (int dx = 0; dx < scale; dx++)
                            {
                                if (Apply(s, x0 + c * scale + dx, y0 + (h - 1 - r) * scale + dy)) changed++; else outside++;
                            }
                    }
                }
            }
            else
            {
                TileSpec s = ParseTile(Args.Need(a, "tile"));
                int w = Math.Max(1, Args.Int(a, "width", 1)), h = Math.Max(1, Args.Int(a, "height", 1));
                for (int y = y0; y < y0 + h; y++)
                    for (int x = x0; x < x0 + w; x++)
                    {
                        if (Apply(s, x, y)) changed++; else outside++;
                    }
            }
            return new JObject { ["tiles_set"] = changed, ["outside_map"] = outside, ["game_errors_logged"] = CoreTools.GameErrors() };
        }

        // ---------- units ----------

        static JArray TraitIds(IEnumerable traits)
        {
            var arr = new JArray();
            if (traits != null) foreach (object t in traits) { var asset = t as Asset; if (asset != null) arr.Add(asset.id); }
            return arr;
        }

        static JToken EditUnit(JObject a)
        {
            Actor u = UnitTools.Unit(Args.Need(a, "unit_id"));
            bool opposites = Args.Bool(a, "remove_opposites", true);
            var done = new JArray();
            var refused = new JArray();

            foreach (string id in Args.List(a, "remove_traits"))
            {
                if (AssetManager.traits.get(id) == null) throw new ArgumentException("unknown trait: " + id);
                if (u.hasTrait(id)) { u.removeTrait(id); done.Add("removed trait " + id); } else refused.Add("did not have trait " + id);
            }
            foreach (string id in Args.List(a, "add_traits"))
            {
                if (!AssetManager.traits.dict.ContainsKey(id)) throw new ArgumentException("unknown trait: " + id + " (list_assets library='traits')");
                if (u.hasTrait(id)) refused.Add("already had trait " + id);
                else if (u.addTrait(id, opposites)) done.Add("added trait " + id);
                else refused.Add("the game refused trait " + id);
            }
            if (Args.Has(a, "name")) { u.setName(Args.Str(a, "name")); done.Add("renamed"); }
            foreach (string id in Args.List(a, "remove_statuses")) { u.finishStatusEffect(id); done.Add("ended status " + id); }
            foreach (string id in Args.List(a, "add_statuses"))
            {
                if (!AssetManager.status.dict.ContainsKey(id)) throw new ArgumentException("unknown status: " + id + " (list_assets library='status')");
                object ok = Bind.AddStatus.Call(u, id, Args.Num(a, "status_seconds", 0f), true);
                if (ok is bool && (bool)ok) done.Add("added status " + id); else refused.Add("the game refused status " + id);
            }
            if (Args.Bool(a, "full_health", false)) { u.setMaxHealth(); done.Add("health restored"); }
            if (Args.Has(a, "health")) { u.setHealth(Args.Int(a, "health", 1)); done.Add("health set"); }
            if (Args.Has(a, "favorite") && u.isFavorite() != Args.Bool(a, "favorite", true)) { u.switchFavorite(); done.Add("favorite switched"); }
            if (Args.Bool(a, "kill", false))
            {
                JObject last = UnitTools.Brief(u);
                u.dieAndDestroy(AttackType.Other);
                return new JObject { ["done"] = done, ["refused"] = refused, ["killed"] = last };
            }
            u.setStatsDirty();
            JObject brief = UnitTools.Brief(u);
            brief["traits"] = TraitIds(u.getTraits());
            var st = new JArray();
            foreach (Status s in u.getStatuses()) if (!s.is_finished) st.Add(s.asset.id);   // ended ones linger until the next game tick
            brief["statuses"] = st;
            return new JObject { ["done"] = done, ["refused"] = refused, ["unit"] = brief, ["game_errors_logged"] = CoreTools.GameErrors() };
        }

        // ---------- kingdoms, cultures, ... ----------

        static readonly Dictionary<string, string> Managers = new Dictionary<string, string>
        {
            { "kingdom", "kingdoms" }, { "city", "cities" }, { "culture", "cultures" }, { "religion", "religions" },
            { "clan", "clans" }, { "language", "languages" }, { "subspecies", "subspecies" }, { "family", "families" }, { "alliance", "alliances" },
            { "plot", "plots" }, { "war", "wars" }, { "army", "armies" }, { "item", "items" }, { "book", "books" },
        };

        static object Manager(string kind)
        {
            string field;
            if (!Managers.TryGetValue(kind, out field)) throw new ArgumentException("unknown kind: " + kind + " (kingdom, city, culture, religion, clan, language, subspecies, family, alliance, plot, war, army, item, book)");
            return Field(MapBox.instance, field);
        }

        internal static NanoObject Meta(string kind, string id)
        {
            long n;
            if (!long.TryParse(id, out n)) throw new ArgumentException("ids are numbers, got: " + id);
            var o = Invoke(Manager(kind), "get", n) as NanoObject;
            if (o == null || !o.isAlive()) throw new ArgumentException("no living " + kind + " with id " + id);
            return o;
        }

        internal static JObject MetaBrief(NanoObject o)
        {
            var j = new JObject { ["id"] = o.id.ToString(), ["name"] = o.name };
            if (Method(o, "getTraits") != null) j["traits"] = TraitIds(Invoke(o, "getTraits") as IEnumerable);
            if (Method(o, "isFavorite") != null && (bool)Invoke(o, "isFavorite")) j["favorite"] = true;
            if (o is Kingdom) j["motto"] = ((Kingdom)o).getMotto();
            if (o is War) j["ended"] = ((War)o).hasEnded();   // the game keeps finished wars in its list as history
            if (Method(o, "countUnits") != null) j["units"] = Convert.ToInt32(Invoke(o, "countUnits"));
            return j;
        }

        static JToken ListMeta(string kind, int limit)
        {
            var list = new JArray();
            int total = 0;
            foreach (object x in (IEnumerable)Manager(kind))
            {
                var o = x as NanoObject;
                if (o == null || !o.isAlive()) continue;
                total++;
                if (list.Count < limit) list.Add(MetaBrief(o));
            }
            return new JObject { ["kind"] = kind, ["total"] = total, ["items"] = list };
        }

        static JToken EditMeta(JObject a)
        {
            string kind = Args.Need(a, "kind");
            NanoObject o = Meta(kind, Args.Need(a, "id"));
            bool opposites = Args.Bool(a, "remove_opposites", true);
            var done = new JArray();
            var refused = new JArray();
            List<string> add = Args.List(a, "add_traits"), remove = Args.List(a, "remove_traits");
            if ((add.Count > 0 || remove.Count > 0) && Method(o, "addTrait", typeof(string), typeof(bool)) == null)
                throw new ArgumentException(kind + " has no traits");
            foreach (string id in remove)
            {
                if ((bool)Invoke(o, "hasTrait", id)) { Invoke(o, "removeTrait", id); done.Add("removed trait " + id); } else refused.Add("did not have trait " + id);
            }
            foreach (string id in add)
            {
                if ((bool)Invoke(o, "hasTrait", id)) { refused.Add("already had trait " + id); continue; }
                object ok;
                try { ok = Invoke(o, "addTrait", id, opposites); }
                catch (GameBindingException) { throw; }
                catch (Exception e) { throw new ArgumentException("could not add trait " + id + " to this " + kind + ": " + e.Message); }
                if (ok is bool && (bool)ok) done.Add("added trait " + id); else refused.Add("the game refused trait " + id);
            }
            if (Args.Has(a, "name")) { o.setName(Args.Str(a, "name")); done.Add("renamed"); }
            if (Args.Has(a, "favorite"))
            {
                if (Method(o, "setFavorite", typeof(bool)) == null) throw new ArgumentException(kind + " cannot be a favorite");
                Invoke(o, "setFavorite", Args.Bool(a, "favorite", true)); done.Add("favorite set");
            }
            if (Args.Has(a, "motto"))
            {
                var k = o as Kingdom;
                if (k == null) throw new ArgumentException("only kingdoms have a motto");
                k.data.motto = Args.Str(a, "motto"); done.Add("motto set");
            }
            return new JObject { ["done"] = done, ["refused"] = refused, [kind] = MetaBrief(o), ["game_errors_logged"] = CoreTools.GameErrors() };
        }

        // ---------- DNA ----------

        static Subspecies Subspecies(JObject a)
        {
            if (Args.Has(a, "subspecies_id")) return (Subspecies)Meta("subspecies", Args.Str(a, "subspecies_id"));
            if (Args.Has(a, "unit_id"))
            {
                Actor u = UnitTools.Unit(Args.Str(a, "unit_id"));
                if (u.subspecies == null) throw new ArgumentException("that unit has no subspecies");
                return u.subspecies;
            }
            throw new ArgumentException("give subspecies_id or unit_id");
        }

        static JToken GetDna(Subspecies s)
        {
            var chromosomes = new JArray();
            int ci = 0;
            foreach (Chromosome c in s.nucleus.chromosomes)
            {
                var genes = new JArray();
                for (int i = 0; i < c.genes.Count; i++)
                {
                    string kind = c.isLocusAmplifier(i) ? "amplifier" : c.isVoidLocus(i) ? "void" : null;
                    genes.Add(kind != null ? kind : c.genes[i].id);
                }
                chromosomes.Add(new JObject { ["chromosome"] = ci++, ["type"] = c.chromosome_type, ["genes"] = genes });
            }
            JObject brief = MetaBrief(s);
            brief["chromosomes"] = chromosomes;
            brief["note"] = "positions marked amplifier or void cannot hold a gene";
            return brief;
        }

        static JToken SetGene(JObject a)
        {
            Subspecies s = Subspecies(a);
            int ci = Args.Int(a, "chromosome", 0), pos = Args.Int(a, "position", 0);
            if (ci < 0 || ci >= s.nucleus.chromosomes.Count) throw new ArgumentException("chromosome must be 0.." + (s.nucleus.chromosomes.Count - 1));
            Chromosome c = s.nucleus.chromosomes[ci];
            if (pos < 0 || pos >= c.genes.Count) throw new ArgumentException("position must be 0.." + (c.genes.Count - 1));
            if (!c.canAddToLocus(pos)) throw new ArgumentException("that position is an amplifier or void and cannot hold a gene");
            string id = Args.Need(a, "gene");
            if (!AssetManager.gene_library.dict.ContainsKey(id)) throw new ArgumentException("unknown gene: " + id + " (list_assets library='gene_library')");
            string before = c.genes[pos].id;
            c.setGene(AssetManager.gene_library.get(id), pos);
            c.setDirty();
            s.genesChangedEvent();
            return new JObject { ["subspecies"] = s.name, ["chromosome"] = ci, ["position"] = pos, ["before"] = before, ["after"] = id, ["game_errors_logged"] = CoreTools.GameErrors() };
        }

        static JToken SetTraitRain(JObject a)
        {
            string rain = Args.Need(a, "rain");
            if (rain != "gamma" && rain != "delta" && rain != "omega") throw new ArgumentException("rain must be gamma, delta or omega");
            object data = Field(PlayerConfig.instance, "data");
            var list = Field(data, "trait_editor_" + rain) as List<string>;
            FieldInfo stateField = data.GetType().GetField("trait_editor_" + rain + "_state");
            if (list == null || stateField == null) throw new GameBindingException("not available on this game version: the " + rain + " rain editor data is missing");
            var before = new JArray();
            foreach (string t in list) before.Add(t);
            if (a["traits"] != null && a["traits"].Type != JTokenType.Null)
            {
                List<string> traits = Args.List(a, "traits");
                foreach (string id in traits)
                    if (!AssetManager.traits.dict.ContainsKey(id)) throw new ArgumentException("unknown trait: " + id + " (list_assets library='traits')");
                list.Clear();
                list.AddRange(traits);
            }
            if (Args.Has(a, "mode"))
            {
                string mode = Args.Str(a, "mode");
                if (mode != "add" && mode != "remove") throw new ArgumentException("mode must be add or remove");
                stateField.SetValue(data, mode == "add" ? RainState.Add : RainState.Remove);
            }
            var now = new JArray();
            var locked = new JArray();
            foreach (string t in list)
            {
                now.Add(t);
                ActorTrait tr = AssetManager.traits.get(t);
                if (tr != null && !tr.isAvailable()) locked.Add(t);
            }
            return new JObject { ["not_unlocked_will_be_skipped"] = locked, ["rain"] = rain, ["power"] = "traits_" + rain + "_rain", ["before"] = before, ["traits"] = now, ["mode"] = stateField.GetValue(data).ToString().ToLowerInvariant() };
        }

        // ---------- world laws ----------

        static WorldLaws Laws()
        {
            var laws = Bind.WorldLaws.Get(MapBox.instance) as WorldLaws;
            if (laws == null) throw new InvalidOperationException("world laws are not ready");
            return laws;
        }

        static JToken ListLaws()
        {
            WorldLaws laws = Laws();
            var arr = new JArray();
            foreach (WorldLawAsset law in AssetManager.world_laws_library.list)
            {
                var o = new JObject { ["id"] = law.id, ["enabled"] = laws.isEnabled(law.id) };
                if (!law.can_turn_off) o["cannot_turn_off"] = true;
                if (law.requires_premium) o["premium"] = true;
                arr.Add(o);
            }
            return new JObject { ["laws"] = arr };
        }

        static JToken SetLaw(string id, bool enabled)
        {
            WorldLaws laws = Laws();
            WorldLawAsset law = AssetManager.world_laws_library.dict.ContainsKey(id) ? AssetManager.world_laws_library.get(id) : null;
            PlayerOptionData data;
            if (law == null || !laws.dict.TryGetValue(id, out data)) throw new ArgumentException("unknown world law: " + id + " (see list_world_laws)");
            if (law.requires_premium && !Config.hasPremium) throw new InvalidOperationException("law " + id + " needs the premium version of the game");
            bool before = data.boolVal;
            if (!enabled && !law.can_turn_off) throw new InvalidOperationException("the game does not allow turning " + id + " off");
            if (before != enabled)
            {
                data.boolVal = enabled;
                if (enabled && law.on_state_enabled != null) law.on_state_enabled(data);
                laws.updateCaches();
                if (data.on_switch != null) data.on_switch(data);
            }
            return new JObject { ["id"] = id, ["before"] = before, ["enabled"] = data.boolVal, ["game_errors_logged"] = CoreTools.GameErrors() };
        }

        // ---------- ages ----------

        static WorldAgeManager Ages()
        {
            var m = Bind.EraManager.Get(MapBox.instance) as WorldAgeManager;
            if (m == null) throw new InvalidOperationException("world ages are not ready");
            return m;
        }

        static JToken GetAge()
        {
            WorldAgeManager m = Ages();
            var stats = Bind.MapStats.Get(MapBox.instance) as MapStats;
            var slots = new JArray();
            if (stats != null && stats.world_ages_slots != null) foreach (string s in stats.world_ages_slots) slots.Add(s);
            WorldAgeAsset cur = m.getCurrentAge();
            return new JObject
            {
                ["age"] = cur != null ? cur.id : null, ["slot"] = m.getCurrentSlotIndex(), ["slots"] = slots,
                ["playing"] = !m.isPaused(), ["speed"] = stats != null ? stats.world_ages_speed_multiplier : 1f,
                ["moons_left"] = m.calculateMoonsLeft(),
            };
        }

        static JToken SetAge(JObject a)
        {
            WorldAgeManager m = Ages();
            if (Args.Has(a, "age"))
            {
                string id = Args.Str(a, "age");
                if (!AssetManager.era_library.dict.ContainsKey(id)) throw new ArgumentException("unknown age: " + id + " (list_assets library='era_library')");
                m.setAgeToSlot(AssetManager.era_library.get(id), m.getCurrentSlotIndex());
            }
            if (Args.Bool(a, "randomize", false)) m.setDefaultAges();
            if (Args.Bool(a, "next", false)) m.startNextAge(0f);
            if (Args.Has(a, "playing")) m.togglePlay(Args.Bool(a, "playing", true));
            if (Args.Has(a, "speed")) m.setAgesSpeedMultiplier(Mathf.Max(0.01f, Args.Num(a, "speed", 1f)));
            return GetAge();
        }
    }
}
