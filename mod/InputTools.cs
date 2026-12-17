using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace WorldBoxMcp
{
    // Support for the powers that only react to the real mouse and keyboard
    // (magnet, bowling ball, finger flick, Crabzilla, possession).
    // The MCP server sends the real input; these tools prepare the game for it.
    public static class InputTools
    {
        public static void Register()
        {
            Registry.Add("select_power", "Select a power on the toolbar as a player would, so that real mouse input (real_input) uses it. Needed for magnet, bowling_ball and finger_flick. Call with no id to unselect.", true, a => SelectPower(a),
                P.Str("id", "Power id. Omit to unselect the current power."));
            Registry.Add("screen_point", "Where a map position is on the screen right now, in pixels from the top-left of the game picture.", true, a => ScreenPoint(Args.Num(a, "x", 0), Args.Num(a, "y", 0)),
                P.Num("x", "Map x (decimals allowed).", true), P.Num("y", "Map y.", true));
            Registry.Add("units_screen_state", "Batch live stats and exact float screen pixel coordinates for a list of unit ids in one call.", true, a => UnitsScreenState(a),
                P.List("unit_ids", "Unit ids to inspect.", true));
            Registry.Add("get_trait_icon", "Return a trait's real in-game sprite icon as a base64 PNG.", true, a => GetTraitIcon(Args.Need(a, "id")),
                P.Str("id", "Trait id from AssetManager.traits.", true));
            Registry.Add("get_unit_sprite", "Return a living unit's real in-game rendered sprite as a base64 PNG.", true, a => GetUnitSprite(Args.Need(a, "unit_id")),
                P.Str("unit_id", "Unit id from find_units.", true));
            Registry.Add("possess", "Take control of one or more units (possession), as the player does from a unit's page. The game unpauses and sets speed x1. Then steer with real_input: keys w a s d move, the mouse aims, left button attacks, right button kicks, space jumps, shift dashes, control steps back, f swears, q steals, t talks. End with possess_stop.", true, a => Possess(a),
                P.List("unit_ids", "Unit ids from find_units.", true));
            Registry.Add("possess_stop", "Stop controlling units (also ends Crabzilla, which then dies as in the game).", true, a => { ControllableUnit.clear(); return PossessState(); });
            Registry.Add("possess_status", "Which units are being controlled now.", true, a => PossessState());
        }

        static object SelectPower(JObject a)
        {
            var selector = (PowerButtonSelector)Bind.SelectorInstance.Get();
            string id = Args.Str(a, "id");
            if (string.IsNullOrEmpty(id)) { selector.unselectAll(); return new JObject { ["selected"] = null }; }
            PowerButton b = PowerButton.get(id);
            if (b == null) throw new ArgumentException("no toolbar button for power '" + id + "'");
            if (Selected(selector) != b)
            {
                if (!b.canSelect()) throw new InvalidOperationException("the game does not allow selecting '" + id + "' now (locked or not available)");
                selector.clickPowerButton(b);
            }
            PowerButton now = Selected(selector);
            GodPower p = now != null ? EditTools.Field(now, "godPower") as GodPower : null;
            return new JObject { ["selected"] = p != null ? p.id : null, ["brush"] = Config.current_brush };
        }

        static PowerButton Selected(PowerButtonSelector selector) { return EditTools.Field(selector, "selectedButton") as PowerButton; }

        public static JObject ScreenPoint(float x, float y)
        {
            Camera cam = Camera.main;
            Vector3 s = cam.WorldToScreenPoint(new Vector3(x + 0.5f, y + 0.5f, 0f));
            bool on = s.x >= 0 && s.y >= 0 && s.x < Screen.width && s.y < Screen.height;
            return new JObject
            {
                ["px"] = Math.Round(s.x, 1), ["py"] = Math.Round(Screen.height - s.y, 1),
                ["screen_width"] = Screen.width, ["screen_height"] = Screen.height,
                ["on_screen"] = on, ["focused"] = Application.isFocused,
            };
        }

        static JObject UnitsScreenState(JObject a)
        {
            var ids = Args.List(a, "unit_ids");
            Camera cam = Camera.main;
            int sw = Screen.width;
            int sh = Screen.height;
            var units = new JArray();

            foreach (string id in ids)
            {
                long n;
                if (!long.TryParse(id, out n))
                {
                    units.Add(new JObject { ["id"] = id, ["alive"] = false });
                    continue;
                }
                Actor u = MapBox.instance.units.get(n);
                if (u == null || !u.isAlive())
                {
                    units.Add(new JObject { ["id"] = id, ["alive"] = false });
                    continue;
                }

                Vector2 pos = u.current_position;
                Vector3 s = cam.WorldToScreenPoint(new Vector3(pos.x, pos.y, 0f));
                bool on = s.x >= 0 && s.y >= 0 && s.x < sw && s.y < sh;
                var data = Bind.ActorData.Get(u) as ActorData;

                var o = new JObject
                {
                    ["id"] = id,
                    ["alive"] = true,
                    ["x"] = Math.Round(pos.x, 2),
                    ["y"] = Math.Round(pos.y, 2),
                    ["px"] = Math.Round(s.x, 1),
                    ["py"] = Math.Round(sh - s.y, 1),
                    ["on_screen"] = on,
                    ["age"] = u.getAge(),
                    ["level"] = u.level,
                    ["health"] = data != null ? data.health : 0,
                    ["health_max"] = u.getMaxHealth(),
                    ["kills"] = data != null ? data.kills : 0,
                    ["king"] = u.isKing(),
                };
                if (u.kingdom != null) o["kingdom"] = u.kingdom.name;
                units.Add(o);
            }

            return new JObject
            {
                ["screen_width"] = sw,
                ["screen_height"] = sh,
                ["focused"] = Application.isFocused,
                ["units"] = units,
            };
        }

        static string SpriteToPngBase64(Sprite sp)
        {
            if (sp == null || sp.texture == null) return null;
            Texture2D src = sp.texture;
            Rect r = sp.textureRect;
            int rw = Mathf.Max(1, Mathf.RoundToInt(r.width));
            int rh = Mathf.Max(1, Mathf.RoundToInt(r.height));
            int rx = Mathf.Clamp(Mathf.RoundToInt(r.x), 0, Math.Max(0, src.width - rw));
            int ry = Mathf.Clamp(Mathf.RoundToInt(src.height - r.y - r.height), 0, Math.Max(0, src.height - rh));

            RenderTexture rt = RenderTexture.GetTemporary(src.width, src.height, 0, RenderTextureFormat.ARGB32);
            Graphics.Blit(src, rt);
            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = rt;

            Texture2D crop = new Texture2D(rw, rh, TextureFormat.RGBA32, false);
            crop.ReadPixels(new Rect(rx, ry, rw, rh), 0, 0);
            crop.Apply();

            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);

            byte[] png = crop.EncodeToPNG();
            UnityEngine.Object.Destroy(crop);
            return Convert.ToBase64String(png);
        }

        static JObject GetTraitIcon(string id)
        {
            ActorTrait tr = AssetManager.traits.get(id);
            if (tr == null) throw new ArgumentException("unknown trait: " + id);
            Sprite sp = tr.getSprite();
            string b64 = SpriteToPngBase64(sp);
            if (b64 == null) throw new InvalidOperationException("no sprite for trait: " + id);
            return new JObject { ["id"] = id, ["png_base64"] = b64 };
        }

        static JObject GetUnitSprite(string unitId)
        {
            Actor u = UnitTools.Unit(unitId);
            Sprite sp = null;
            if (u.asset != null)
            {
                var m2 = u.asset.GetType().GetMethod("getSpriteIcon", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                if (m2 != null && m2.GetParameters().Length == 0) sp = m2.Invoke(u.asset, null) as Sprite;
            }
            string b64 = SpriteToPngBase64(sp);
            if (b64 == null) throw new InvalidOperationException("no sprite for unit: " + unitId);
            return new JObject { ["unit_id"] = unitId, ["png_base64"] = b64 };
        }

        static object Possess(JObject a)
        {
            var ids = Args.List(a, "unit_ids");
            if (ids.Count == 0) throw new ArgumentException("unit_ids is empty");
            var refused = new JArray();
            foreach (string id in ids)
            {
                Actor u = UnitTools.Unit(id);
                if (!u.canBePossessed()) { refused.Add(new JObject { ["id"] = id, ["reason"] = "the game does not allow possessing this creature (" + u.asset.id + ")" }); continue; }
                ControllableUnit.setControllableCreature(u);
            }
            JObject o = PossessState();
            if (refused.Count > 0) o["refused"] = refused;
            return o;
        }

        static JObject PossessState()
        {
            var units = new JArray();
            foreach (Actor u in ControllableUnit.getCotrolledUnits())
                if (u != null && u.isAlive()) units.Add(UnitTools.Brief(u));
            return new JObject { ["controlling"] = ControllableUnit.isControllingUnit(), ["crabzilla"] = ControllableUnit.isControllingCrabzilla(), ["units"] = units };
        }
    }
}
