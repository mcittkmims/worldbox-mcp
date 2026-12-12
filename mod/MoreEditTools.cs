using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace WorldBoxMcp
{
    // The rest of the editing a player can do: items, banners and colours, name styles, the world itself,
    // equipment rain, going to objects, and raw data fields.
    public static class MoreEditTools
    {
        public static void Register()
        {
            Registry.Add("edit_item", "Change one item: rename, favorite, or the item page's actions (reforge, divine_reforge, transmute, toggle cursed, toggle eternal). Item ids come from edit_items or list_meta kind='item'.", true, a => EditItem(a),
                P.Str("id", "Item id.", true), P.Str("name", "New name."), P.Bool("favorite", "Mark or unmark as favorite."),
                P.Str("action", "reforge, divine_reforge, transmute, cursed or eternal."));
            Registry.Add("set_equipment_rain", "Choose which items the equipment rain power gives or takes away. Then use the power equipment_rain on units.", false, a => SetEquipmentRain(a),
                P.List("items", "Item ids (list_assets library='items'). Omit to only read the current choice."), P.Str("mode", "add or remove."));

            Registry.Add("customize", "Change the banner and colour of a kingdom, city, clan, culture, religion, language, family, subspecies, alliance or army, as its customize window does.", true, a => Customize(a),
                P.Str("kind", "Kind from list_meta.", true), P.Str("id", "Id from list_meta.", true),
                P.Int("banner_background", "Banner background number (wraps around)."), P.Int("banner_icon", "Banner icon number (wraps around)."),
                P.Int("color", "Colour number (wraps around)."), P.Bool("randomize", "Roll a new random banner and colour."));

            Registry.Add("name_style", "A culture's name style (how it makes names for units, cities, kingdoms ...): read it, load a template, switch name set, scramble it, and see sample names.", true, a => NameStyle(a),
                P.Str("culture_id", "Culture id from list_meta kind='culture'.", true),
                P.Str("type", "What the names are for: unit, city, kingdom, clan, culture, family, language (default unit)."),
                P.Str("template", "A name-style template string to load (as copied from the game's editor)."),
                P.Str("name_set", "Switch the culture to this name set (list_assets library='name_sets') and reset its styles."),
                P.Bool("scramble", "Mutate the style randomly, as the game does when a culture evolves."),
                P.Bool("reset", "Reset this style to the name set's default."),
                P.Int("samples", "How many sample names to generate (default 5)."));

            Registry.Add("edit_world", "Read or change the world's name and description.", true, a => EditWorld(a),
                P.Str("name", "New world name."), P.Str("description", "New description."));

            Registry.Add("camera_goto", "Move the camera to a unit, a unit's home, a building, a city, or a kingdom's capital.", true, a => Goto(a),
                P.Str("kind", "unit, unit_home, building, city or kingdom.", true), P.Str("id", "Its id.", true),
                P.Num("zoom", "Zoom to set (default: keep)."), P.Num("duration", "Seconds for a smooth move (default 0 = jump)."));

            Registry.Add("get_fields", "Show the raw saved data fields (text, numbers, flags) of a unit or of anything from list_meta. For fields no other tool covers.", true,
                a => new JObject { ["fields"] = CoreTools.DescribeProperties(Data(Args.Need(a, "kind"), Args.Need(a, "id"))) },
                P.Str("kind", "unit, or a kind from list_meta.", true), P.Str("id", "Its id.", true));
            Registry.Add("set_field", "Set one raw saved data field of a unit or of anything from list_meta. A last resort: it skips the game's own checks, so prefer the specific tools.", true, a => SetField(a),
                P.Str("kind", "unit, or a kind from list_meta.", true), P.Str("id", "Its id.", true),
                P.Str("field", "Field name from get_fields.", true), P.Str("value", "New value, as text.", true));
        }

        // ---------- items ----------

        static JObject ItemBrief(Item it)
        {
            var mods = new JArray();
            foreach (string m in it.data.modifiers) mods.Add(m);
            var o = new JObject { ["id"] = it.id.ToString(), ["item"] = it.asset.id, ["name"] = it.getName(), ["modifiers"] = mods };
            if (it.isFavorite()) o["favorite"] = true;
            return o;
        }

        static JToken EditItem(JObject a)
        {
            var it = (Item)EditTools.Meta("item", Args.Need(a, "id"));
            int errors = CoreTools.GameErrors();
            JObject before = ItemBrief(it);
            if (Args.Has(a, "action"))
            {
                // The same calls the item page's buttons make.
                string act = Args.Str(a, "action");
                if (act == "reforge") it.reforge(1);
                else if (act == "divine_reforge") it.reforge(30);
                else if (act == "transmute") it.transmute();
                else if (act == "cursed") { if (it.hasMod("cursed")) it.removeMod("cursed"); else it.addMod("cursed"); }
                else if (act == "eternal") { if (it.hasMod("eternal")) it.removeMod("eternal"); else it.addMod("eternal"); }
                else throw new ArgumentException("action must be reforge, divine_reforge, transmute, cursed or eternal");
                it.addMod("divine_rune");
            }
            if (Args.Has(a, "name")) it.setName(Args.Str(a, "name"));
            if (Args.Has(a, "favorite")) it.setFavorite(Args.Bool(a, "favorite", true));
            return new JObject { ["before"] = before, ["after"] = ItemBrief(it), ["game_errors"] = CoreTools.GameErrors() - errors };
        }

        static JToken SetEquipmentRain(JObject a)
        {
            object data = EditTools.Field(PlayerConfig.instance, "data");
            var list = EditTools.Field(data, "equipment_editor") as List<string>;
            FieldInfo stateField = data.GetType().GetField("equipment_editor_state");
            if (list == null || stateField == null) throw new GameBindingException("not available on this game version: the equipment rain editor data is missing");
            var before = new JArray();
            foreach (string t in list) before.Add(t);
            if (a["items"] != null && a["items"].Type != JTokenType.Null)
            {
                List<string> items = Args.List(a, "items");
                foreach (string id in items)
                    if (!AssetManager.items.dict.ContainsKey(id)) throw new ArgumentException("unknown item: " + id + " (list_assets library='items')");
                list.Clear();
                list.AddRange(items);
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
                EquipmentAsset e = AssetManager.items.get(t);
                if (e != null && !e.isAvailable()) locked.Add(t);
            }
            return new JObject { ["power"] = "equipment_rain", ["before"] = before, ["items"] = now, ["not_unlocked_will_be_skipped"] = locked, ["mode"] = stateField.GetValue(data).ToString().ToLowerInvariant(),
                ["note"] = "the rain only gives items the player has unlocked and that the unit's species can use" };
        }

        // ---------- banners and colours ----------

        static int Wrap(int v, int count) { return count <= 0 ? 0 : ((v % count) + count) % count; }

        static JToken Customize(JObject a)
        {
            string kind = Args.Need(a, "kind");
            NanoObject o = EditTools.Meta(kind, Args.Need(a, "id"));
            MetaTypeAsset meta = o.getMetaTypeAsset();
            MetaCustomizationAsset c = null;
            foreach (MetaCustomizationAsset x in AssetManager.meta_customization_library.list)
                if (x.meta_type == o.getMetaType()) c = x;
            if (c == null || meta == null || meta.set_selected == null || !c.editable) throw new ArgumentException(kind + " cannot be customized");
            int errors = CoreTools.GameErrors();
            meta.set_selected(o);   // the game's getters and setters act on the selected object
            Func<JObject> read = () =>
            {
                var j = new JObject();
                if (c.option_1_editable && c.option_1_get != null && c.option_1_count != null) { j["banner_background"] = c.option_1_get(); j["banner_background_count"] = c.option_1_count(); }
                if (c.option_2_editable && c.option_2_get != null && c.option_2_count != null) { j["banner_icon"] = c.option_2_get(); j["banner_icon_count"] = c.option_2_count(); }
                if (c.color_editable && c.color_get != null && c.color_count != null) { j["color"] = c.color_get(); j["color_count"] = c.color_count(); }
                return j;
            };
            JObject before = read();
            int color = -1;
            if (Args.Bool(a, "randomize", false))
            {
                EditTools.Invoke(o, "generateBanner");
                if (c.color_editable && c.color_set != null) color = UnityEngine.Random.Range(0, c.color_count());
            }
            if (Args.Has(a, "banner_background"))
            {
                if (!c.option_1_editable || c.option_1_set == null) throw new ArgumentException(kind + " has no editable banner background");
                c.option_1_set(Wrap(Args.Int(a, "banner_background", 0), c.option_1_count()));
            }
            if (Args.Has(a, "banner_icon"))
            {
                if (!c.option_2_editable || c.option_2_set == null) throw new ArgumentException(kind + " has no editable banner icon");
                c.option_2_set(Wrap(Args.Int(a, "banner_icon", 0), c.option_2_count()));
            }
            if (Args.Has(a, "color"))
            {
                if (!c.color_editable || c.color_set == null) throw new ArgumentException(kind + " has no editable colour");
                color = Wrap(Args.Int(a, "color", 0), c.color_count());
            }
            if (color >= 0)
            {
                c.color_set(color);
                ColorAsset asset = c.color_library().list[color];
                if (o.updateColorAny(asset) && c.on_new_color != null) c.on_new_color();
            }
            return new JObject { ["kind"] = kind, ["name"] = o.name, ["before"] = before, ["after"] = read(), ["game_errors"] = CoreTools.GameErrors() - errors };
        }

        static bool updateColorAny(this NanoObject o, ColorAsset asset)
        {
            object r = EditTools.Invoke(o, "updateColor", asset);
            return r is bool && (bool)r;
        }

        // ---------- name styles ----------

        static JToken NameStyle(JObject a)
        {
            var culture = (Culture)EditTools.Meta("culture", Args.Need(a, "culture_id"));
            string typeName = Args.Str(a, "type", "unit");
            MetaType type;
            try { type = (MetaType)Enum.Parse(typeof(MetaType), typeName, true); }
            catch { throw new ArgumentException("unknown type: " + typeName); }
            bool known = false;
            var types = new JArray();
            foreach (MetaType t in NameSetAsset.getTypes()) { types.Add(t.ToString().ToLowerInvariant()); if (t == type) known = true; }
            if (!known) throw new ArgumentException("names of type " + typeName + " have no style; use one of: " + types.ToString(Newtonsoft.Json.Formatting.None));
            int errors = CoreTools.GameErrors();
            var done = new JArray();
            if (Args.Has(a, "name_set"))
            {
                string set = Args.Str(a, "name_set");
                if (!AssetManager.name_sets.dict.ContainsKey(set)) throw new ArgumentException("unknown name set: " + set + " (list_assets library='name_sets')");
                culture.data.name_template_set = set;
                foreach (MetaType t in NameSetAsset.getTypes()) culture.getOnomasticData(t, true);
                done.Add("name set switched to " + set);
            }
            OnomasticsData data = culture.getOnomasticData(type, Args.Bool(a, "reset", false));
            string before = data.getShortTemplate();
            if (Args.Bool(a, "reset", false)) done.Add("reset to the name set's default");
            if (Args.Has(a, "template"))
            {
                string tpl = Args.Str(a, "template").Trim('\n', '\r', ' ', '"', '`');
                if (!data.templateIsValid(tpl)) throw new ArgumentException("that is not a valid name-style template");
                data.loadFromShortTemplate(tpl);
                done.Add("template loaded");
            }
            if (Args.Bool(a, "scramble", false)) { OnomasticsEvolver.scramble(data); done.Add("scrambled"); }
            var samples = new JArray();
            int n = Mathf.Clamp(Args.Int(a, "samples", 5), 0, 50);
            for (int i = 0; i < n; i++) samples.Add(data.generateName());
            return new JObject
            {
                ["culture"] = culture.name, ["type"] = typeName.ToLowerInvariant(), ["name_set"] = culture.data.name_template_set, ["types"] = types,
                ["done"] = done, ["template_before"] = before, ["template"] = data.getShortTemplate(), ["sample_names"] = samples,
                ["game_errors"] = CoreTools.GameErrors() - errors,
            };
        }

        // ---------- world ----------

        static JToken EditWorld(JObject a)
        {
            var stats = Bind.MapStats.Get(MapBox.instance) as MapStats;
            if (stats == null) throw new InvalidOperationException("the world is not ready");
            if (Args.Has(a, "name")) stats.name = Args.Str(a, "name");
            if (Args.Has(a, "description")) stats.description = Args.Str(a, "description");
            return new JObject { ["name"] = stats.name, ["description"] = stats.description, ["creator"] = stats.player_name,
                ["width"] = MapBox.width, ["height"] = MapBox.height, ["year"] = Date.getCurrentYear() };
        }

        // ---------- camera ----------

        static object Goto(JObject a)
        {
            string kind = Args.Need(a, "kind"), id = Args.Need(a, "id");
            WorldTile tile;
            string what;
            if (kind == "unit" || kind == "unit_home")
            {
                Actor u = UnitTools.Unit(id);
                if (kind == "unit") { tile = u.current_tile; what = u.getName(); }
                else
                {
                    if (u.home_building == null) throw new InvalidOperationException(u.getName() + " has no home");
                    tile = u.home_building.current_tile; what = "home of " + u.getName();
                }
            }
            else if (kind == "building")
            {
                long n;
                if (!long.TryParse(id, out n)) throw new ArgumentException("building ids are numbers");
                Building b = MapBox.instance.buildings.get(n);
                if (b == null || !b.isAlive()) throw new ArgumentException("no building with id " + id);
                tile = b.current_tile; what = "building " + id;
            }
            else if (kind == "city") { var c = (City)EditTools.Meta("city", id); tile = c.getTile(); what = c.name; }
            else if (kind == "kingdom")
            {
                var k = (Kingdom)EditTools.Meta("kingdom", id);
                if (k.capital == null) throw new InvalidOperationException(k.name + " has no capital");
                tile = k.capital.getTile(); what = "capital of " + k.name;
            }
            else throw new ArgumentException("kind must be unit, unit_home, building, city or kingdom");
            if (tile == null) throw new InvalidOperationException("could not find where " + what + " is");
            var args = new JObject { ["x"] = tile.pos.x, ["y"] = tile.pos.y };
            if (Args.Has(a, "zoom")) args["zoom"] = a["zoom"];
            if (Args.Has(a, "duration")) args["duration"] = a["duration"];
            object r = CoreTools.CameraSet(args);
            var j = r as JObject;
            if (j != null) j["went_to"] = what;
            return r;
        }

        // ---------- raw data fields ----------

        static object Data(string kind, string id)
        {
            if (kind == "unit") return Bind.ActorData.Get(UnitTools.Unit(id));
            return EditTools.Field(EditTools.Meta(kind, id), "data");
        }

        static JToken SetField(JObject a)
        {
            string kind = Args.Need(a, "kind"), id = Args.Need(a, "id"), field = Args.Need(a, "field"), value = Args.Need(a, "value");
            object data = Data(kind, id);
            const BindingFlags f = BindingFlags.Instance | BindingFlags.Public;
            PropertyInfo p = null; FieldInfo fi = null;
            for (Type t = data.GetType(); t != null && p == null && fi == null; t = t.BaseType)
            {
                p = t.GetProperty(field, f | BindingFlags.DeclaredOnly);
                if (p == null) fi = t.GetField(field, f | BindingFlags.DeclaredOnly);
            }
            if (p == null && fi == null) throw new ArgumentException("no field named " + field + " (see get_fields)");
            if (p != null && !p.CanWrite) throw new ArgumentException(field + " is read-only");
            Type type = p != null ? p.PropertyType : fi.FieldType;
            object parsed;
            try
            {
                if (type == typeof(string)) parsed = value;
                else if (type == typeof(bool)) parsed = bool.Parse(value);
                else if (type.IsEnum) parsed = Enum.Parse(type, value, true);
                else if (type.IsPrimitive) parsed = Convert.ChangeType(value, type, System.Globalization.CultureInfo.InvariantCulture);
                else throw new ArgumentException("field " + field + " is a " + type.Name + ", which cannot be set from text");
            }
            catch (FormatException) { throw new ArgumentException("'" + value + "' is not a valid " + type.Name); }
            object before = p != null ? p.GetValue(data, null) : fi.GetValue(data);
            if (p != null) p.SetValue(data, parsed, null); else fi.SetValue(data, parsed);
            if (kind == "unit") UnitTools.Unit(id).setStatsDirty();
            return new JObject { ["field"] = field, ["before"] = before != null ? before.ToString() : null, ["after"] = parsed.ToString(), ["game_errors_logged"] = CoreTools.GameErrors() };
        }
    }
}
