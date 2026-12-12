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
