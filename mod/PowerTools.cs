using System;
using System.Collections;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace WorldBoxMcp
{
    // Phase 2 tools: every god power, by point, line or area, plus toggles and map modes.
    public static class PowerTools
    {
        // Powers whose game code reads the real mouse; calling them by tile does nothing useful.
        static readonly HashSet<string> MouseOnly = new HashSet<string> { "magnet", "bowling_ball", "finger_flick" };

        public static void Register()
        {
            Registry.Add("list_powers", "List god powers with how each is used: 'tile' powers are applied with use_power, 'toggle' powers with toggle_power.", false,
                a => ListPowers(Args.Str(a, "contains"), Args.Str(a, "kind"), Args.Str(a, "type"), Args.Bool(a, "toolbar_only", false)),
                P.Str("contains", "Only ids containing this text."), P.Str("kind", "tile, toggle or button."),
                P.Str("type", "PowerSpecial, PowerSpawnActor, PowerDrawTile, PowerSpawnDrops, PowerSpawnSeeds or PowerSpawnBuilding."),
                P.Bool("toolbar_only", "Only powers that have a button in the game's toolbar."));
            Registry.Add("use_power", "Apply a god power through the game's own click handler: at one tile, along a line (x2,y2), or over a filled circle (radius). Ids come from list_powers.", true, a => UsePower(a),
                P.Str("id", "Power id, e.g. lightning.", true), P.Int("x", "Tile x (0 is the left edge).", true), P.Int("y", "Tile y (0 is the BOTTOM edge; y grows upward).", true),
                P.Int("x2", "Line end x (with y2)."), P.Int("y2", "Line end y."), P.Int("radius", "Apply over a filled circle of this radius in tiles."),
                P.Int("spacing", "Tiles between applications on a line or area (default: brush size + 1)."),
                P.Str("brush", "Brush id from list_assets library='brush_library' (default: the current brush)."),
                P.Int("frames", "Hold the power on the single tile for this many frames, like holding the mouse button (default 1)."),
                P.Num("duration", "Spread a line or area over this many seconds so it draws visibly (default 0 = all at once)."));
            Registry.Add("toggle_power", "Switch an on/off power (toolbar toggles such as overlays and marks). Omit 'on' to flip it.", true,
                a => TogglePower(Args.Need(a, "id"), Args.Has(a, "on") ? (bool?)Args.Bool(a, "on", true) : null),
                P.Str("id", "Toggle power id (list_powers kind='toggle').", true), P.Bool("on", "Desired state."));
            Registry.Add("set_map_mode", "Choose the map overlay: none, or a zone type such as kingdom, city, culture, religion, clan, alliance, language, family, subspecies, army.", true,
                a => SetMapMode(Args.Need(a, "mode"), Args.Int(a, "state", 0)),
                P.Str("mode", "none, or a zone type.", true), P.Int("state", "Sub-mode (0 = borders; other values differ per type)."));
            Registry.Add("set_brush", "Set the current brush (shape and size used by drawing and drop powers).", false,
                a => { Brush(Args.Need(a, "id")); Config.current_brush = Args.Need(a, "id"); return new JObject { ["brush"] = Config.current_brush }; },
                P.Str("id", "Brush id from list_assets library='brush_library'.", true));
        }

        static string Kind(GodPower p)
        {
            if (p.toggle_action != null) return "toggle";
            if (p.click_action != null || p.click_brush_action != null || p.click_power_action != null || p.click_power_brush_action != null || p.click_special_action != null) return "tile";
            return "button";
        }

        static JToken ListPowers(string contains, string kind, string type, bool toolbarOnly)
        {
            var onToolbar = Bind.PowersOnToolbar.Get() as IDictionary;
            var a = new JArray();
            foreach (GodPower p in AssetManager.powers.list)
            {
                if (contains != null && p.id.IndexOf(contains, StringComparison.OrdinalIgnoreCase) < 0) continue;
                string k = Kind(p);
                if (kind != null && k != kind) continue;
                if (type != null && !string.Equals(p.type.ToString(), type, StringComparison.OrdinalIgnoreCase)) continue;
                bool toolbar = onToolbar != null && onToolbar.Contains(p.id);
                if (toolbarOnly && !toolbar) continue;
                var o = new JObject { ["id"] = p.id, ["kind"] = k, ["type"] = p.type.ToString(), ["toolbar"] = toolbar };
                if (p.requires_premium) o["premium"] = true;
                if (p.hold_action) o["holdable"] = true;
                if (p.draw_lines) o["draws_lines"] = true;
                if (MouseOnly.Contains(p.id)) o["needs_real_mouse"] = true;
                if (k == "toggle" && !string.IsNullOrEmpty(p.toggle_name)) o["on"] = PlayerConfig.optionBoolEnabled(p.toggle_name);
                a.Add(o);
            }
            return new JObject { ["count"] = a.Count, ["powers"] = a };
        }

        static BrushData Brush(string id)
        {
            BrushData b = AssetManager.brush_library.get(id);
            if (b == null) throw new ArgumentException("unknown brush: " + id + " (see list_assets library='brush_library')");
            return b;
        }

        // Makes the next click behave like a fresh mouse press (the game tracks stroke state between frames).
        static void BeginStroke()
        {
            PlayerControl pc = MapBox.instance.player_control;
            pc.click_started_at = Time.time;   // a real press records when it began; some powers spare units made after it
            Bind.FirstClick.Set(pc, true);
            Bind.FirstPressedTile.Set(pc, null);
            Bind.FirstPressedType.Set(pc, null);
            Bind.FirstPressedTopType.Set(pc, null);
        }

        // One plain click of a power on a tile, as a fresh mouse press.
        public static void Click(string powerId, Vector2Int tile)
        {
            GodPower power = AssetManager.powers.get(powerId);
            if (power == null) throw new GameBindingException("not available on this game version: power " + powerId + " is missing");
            BeginStroke();
            Bind.ClickedFinal.Call(MapBox.instance.player_control, tile, power, false);
        }

        static object UsePower(JObject a)
        {
            string id = Args.Need(a, "id");
            GodPower power = AssetManager.powers.get(id);
            if (power == null) throw new ArgumentException("unknown power: " + id + " (see list_powers)");
            string kind = Kind(power);
            if (kind == "toggle") throw new ArgumentException("'" + id + "' is an on/off power; use toggle_power");
            if (kind == "button") throw new ArgumentException("'" + id + "' is a toolbar button with no map action");
            if (MouseOnly.Contains(id)) throw new InvalidOperationException("'" + id + "' reads the real mouse and cannot be applied by tile; use real_input with power='" + id + "'");
            if (power.requires_premium && !Config.hasPremium) throw new InvalidOperationException("power '" + id + "' requires premium, which is off");
            int x = Args.Int(a, "x", -1), y = Args.Int(a, "y", -1);
            Game.Tile(x, y);
            string brushId = Args.Str(a, "brush");
            BrushData brush = Brush(brushId ?? (string.IsNullOrEmpty(power.force_brush) ? Config.current_brush : power.force_brush));
            int spacing = Math.Max(1, Args.Int(a, "spacing", brush.size + 1));
            bool isLine = Args.Has(a, "x2") || Args.Has(a, "y2");
            bool isArea = Args.Has(a, "radius");
            if (isLine && isArea) throw new ArgumentException("give either a line (x2,y2) or a radius, not both");

            var points = new List<Vector2Int>();
            if (isLine)
            {
                int x2 = Args.Int(a, "x2", x), y2 = Args.Int(a, "y2", y);
                Game.Tile(x2, y2);
                float dist = Mathf.Sqrt((x2 - x) * (x2 - x) + (y2 - y) * (y2 - y));
                int n = Math.Max(1, Mathf.CeilToInt(dist / spacing));
                for (int i = 0; i <= n; i++)
                    points.Add(new Vector2Int(Mathf.RoundToInt(Mathf.Lerp(x, x2, i / (float)n)), Mathf.RoundToInt(Mathf.Lerp(y, y2, i / (float)n))));
            }
            else if (isArea)
            {
                int r = Math.Max(0, Args.Int(a, "radius", 0));
                for (int dy = -r; dy <= r; dy += spacing)
                    for (int dx = -r; dx <= r; dx += spacing)
                    {
                        int px = x + dx, py = y + dy;
                        if (dx * dx + dy * dy > r * r || px < 0 || py < 0 || px >= MapBox.width || py >= MapBox.height) continue;
                        points.Add(new Vector2Int(px, py));
                    }
            }
            else points.Add(new Vector2Int(x, y));
            if (points.Count > 20000) throw new ArgumentException("that is " + points.Count + " applications; use a larger spacing or brush");

            // Picking such a power in the toolbar forces its map overlay on, and its click reads the map through it.
            string overlay = null;
            if (!power.force_map_mode.isNone())
            {
                MetaTypeAsset meta = AssetManager.meta_type_library.getAsset(power.force_map_mode);
                if (meta != null && !string.IsNullOrEmpty(meta.option_id) && PlayerConfig.dict.ContainsKey(meta.option_id)
                    && !(PlayerConfig.dict[meta.option_id].boolVal && PlayerConfig.dict[meta.option_id].intVal == 0))
                {
                    overlay = power.force_map_mode.ToString().ToLowerInvariant();
                    SetMapMode(overlay, 0);
                }
            }

            int frames = Math.Max(1, Args.Int(a, "frames", 1));
            float duration = Args.Num(a, "duration", 0f);
            int errorsBefore = Convert.ToInt32(Bind.ErrorNum.Get());
            int applied = 0;
            // A drawn line keeps one stroke (so 'finger'-style powers keep their first tile); separate points are separate clicks.
            bool oneStroke = isLine && power.draw_lines;
            Action<Vector2Int> click = p =>
            {
                string previous = Config.current_brush;
                if (brushId != null) Config.current_brush = brushId;
                try
                {
                    if (applied == 0 || !isLine) BeginStroke();
                    // Along a line the first pressed tile stays (as when dragging), but drop powers need a fresh click each step.
                    else if (!oneStroke) Bind.FirstClick.Set(MapBox.instance.player_control, true);
                    Bind.ClickedFinal.Call(MapBox.instance.player_control, p, power, false);
                    applied++;
                }
                finally { if (brushId != null) Config.current_brush = previous; }
            };
            Func<JObject> report = () =>
            {
                var o = new JObject
                {
                    ["power"] = id, ["applications"] = applied, ["brush"] = brush.id,
                    ["game_errors"] = Convert.ToInt32(Bind.ErrorNum.Get()) - errorsBefore,
                };
                if (overlay != null) o["map_mode_switched_to"] = overlay;
                return o;
            };

            if (points.Count == 1 && frames > 1)
            {
                // Held like a mouse button: one press, then the game's own per-frame behaviour.
                BeginStroke();
                int left = frames;
                Vector2Int p = points[0];
                WorldBoxMod.Instance.AddFrameJob(() =>
                {
                    string previous = Config.current_brush;
                    if (brushId != null) Config.current_brush = brushId;
                    try { Bind.ClickedFinal.Call(MapBox.instance.player_control, p, power, false); applied++; }
                    finally { if (brushId != null) Config.current_brush = previous; }
                    return --left <= 0;
                });
                return new Pending { TimeoutSeconds = 30f + frames / 20f, What = "the held power", Poll = () => left <= 0 ? report() : null };
            }
            if (duration <= 0f || points.Count == 1)
            {
                foreach (Vector2Int p in points) click(p);
                return report();
            }
            float t = 0f;
            int next = 0;
            WorldBoxMod.Instance.AddFrameJob(() =>
            {
                t += Time.unscaledDeltaTime;
                int upTo = Mathf.Min(points.Count, Mathf.CeilToInt(points.Count * Mathf.Clamp01(t / duration)));
                while (next < upTo) click(points[next++]);
                return next >= points.Count;
            });
            return new Pending { TimeoutSeconds = duration + 30f, What = "the power stroke", Poll = () => next >= points.Count ? report() : null };
        }

        static JToken TogglePower(string id, bool? on)
        {
            GodPower power = AssetManager.powers.get(id);
            if (power == null) throw new ArgumentException("unknown power: " + id + " (see list_powers)");
            if (power.toggle_action == null) throw new ArgumentException("'" + id + "' is not an on/off power; use use_power");
            if (power.map_modes_switch) throw new ArgumentException("'" + id + "' is a map overlay; use set_map_mode");
            bool hasOption = !string.IsNullOrEmpty(power.toggle_name);
            bool before = hasOption && PlayerConfig.optionBoolEnabled(power.toggle_name);
            if (on == null || !hasOption || before != on.Value) power.toggle_action(power.id);
            var o = new JObject { ["power"] = id };
            if (hasOption) o["on"] = PlayerConfig.optionBoolEnabled(power.toggle_name);
            return o;
        }

        static JToken SetMapMode(string mode, int state)
        {
            MetaTypeAsset asset = null;
            if (!string.Equals(mode, "none", StringComparison.OrdinalIgnoreCase))
            {
                MetaType type;
                try { type = (MetaType)Enum.Parse(typeof(MetaType), mode, true); }
                catch { throw new ArgumentException("unknown map mode: " + mode); }
                asset = AssetManager.meta_type_library.getAsset(type);
                if (asset == null || string.IsNullOrEmpty(asset.option_id) || !PlayerConfig.dict.ContainsKey(asset.option_id))
                    throw new ArgumentException("'" + mode + "' has no map overlay");
            }
            // Same state the toolbar buttons write: every overlay off, then the chosen one on.
            foreach (GodPower g in AssetManager.powers.list)
                if (g.map_modes_switch && !string.IsNullOrEmpty(g.toggle_name) && PlayerConfig.dict.ContainsKey(g.toggle_name))
                    PlayerConfig.dict[g.toggle_name].boolVal = false;
            if (asset != null)
            {
                PlayerOptionData d = PlayerConfig.dict[asset.option_id];
                d.boolVal = true;
                d.intVal = state;
            }
            object selector = Bind.SelectorInstance.Get();
            if (selector != null) Bind.CheckToggleIcons.Call(selector);
            return new JObject { ["mode"] = asset != null ? mode.ToLowerInvariant() : "none", ["state"] = asset != null ? state : 0 };
        }
    }
}
