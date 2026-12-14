using System;
using System.Collections.Generic;
using System.Reflection;
using Newtonsoft.Json.Linq;

namespace WorldBoxMcp
{
    public class GameBindingException : Exception
    {
        public GameBindingException(string message) : base(message) { }
    }

    // One named reference to a non-public game member, looked up by name at runtime.
    public sealed class Member
    {
        const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy;
        public readonly string TypeName;
        public readonly string Name;
        bool _tried;
        Type _type;
        FieldInfo _field;
        PropertyInfo _property;
        MethodInfo[] _methods;

        public Member(string typeName, string name) { TypeName = typeName; Name = name; }

        public bool SimulateMissing;

        public bool Resolve()
        {
            if (SimulateMissing) return false;
            if (_tried) return _field != null || _property != null || (_methods != null && _methods.Length > 0);
            _tried = true;
            _type = typeof(MapBox).Assembly.GetType(TypeName);
            if (_type == null) return false;
            for (Type t = _type; t != null && _field == null; t = t.BaseType)
                _field = t.GetField(Name, Flags | BindingFlags.DeclaredOnly);
            if (_field == null)
                for (Type t = _type; t != null && _property == null; t = t.BaseType)
                    _property = t.GetProperty(Name, Flags | BindingFlags.DeclaredOnly);
            var found = new List<MethodInfo>();
            foreach (MethodInfo m in _type.GetMethods(Flags))
                if (m.Name == Name) found.Add(m);
            _methods = found.ToArray();
            return _field != null || _property != null || _methods.Length > 0;
        }

        void Require()
        {
            if (!Resolve())
                throw new GameBindingException("not available on this game version: " + TypeName + "." + Name + " is missing");
        }

        public object Get(object target = null)
        {
            Require();
            if (_field != null) return _field.GetValue(target);
            if (_property != null) return _property.GetValue(target, null);
            throw new GameBindingException(TypeName + "." + Name + " is not a field or property");
        }

        public void Set(object target, object value)
        {
            Require();
            if (_field != null) { _field.SetValue(target, value); return; }
            if (_property != null) { _property.SetValue(target, value, null); return; }
            throw new GameBindingException(TypeName + "." + Name + " is not a field or property");
        }

        public object Call(object target, params object[] args)
        {
            Require();
            foreach (MethodInfo m in _methods)
            {
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length < args.Length) continue;
                bool ok = true;
                for (int i = 0; i < ps.Length && ok; i++)
                {
                    if (i >= args.Length) ok = ps[i].IsOptional;
                    else if (args[i] != null && !ps[i].ParameterType.IsInstanceOfType(args[i])) ok = false;
                }
                if (!ok) continue;
                object[] full = new object[ps.Length];
                for (int i = 0; i < ps.Length; i++) full[i] = i < args.Length ? args[i] : ps[i].DefaultValue;
                try { return m.Invoke(target, full); }
                catch (TargetInvocationException e) { throw e.InnerException ?? e; }
            }
            throw new GameBindingException("not available on this game version: " + TypeName + "." + Name + " has no overload taking " + args.Length + " argument(s)");
        }
    }

    // The single table of game internals the mod depends on.
    // After a game update, this is the file to fix. Public game API is used directly elsewhere.
    public static class Bind
    {
        public const string SupportedGameVersion = "0.51.2";
        static readonly List<Member> All = new List<Member>();
        public static string SimulatedVersion;
        public static string GameVersion { get { return SimulatedVersion ?? UnityEngine.Application.version; } }
        public static bool VersionMatches { get { return GameVersion == SupportedGameVersion; } }
        public static bool Simulating { get { if (SimulatedVersion != null) return true; foreach (Member m in All) if (m.SimulateMissing) return true; return false; } }

        // Testing aid: pretend one internal is gone (null clears all).
        public static void SimulateMissing(string fullName)
        {
            bool found = fullName == null;
            foreach (Member m in All)
            {
                if (fullName == null) m.SimulateMissing = false;
                else if (m.TypeName + "." + m.Name == fullName) { m.SimulateMissing = true; found = true; }
            }
            if (!found) throw new ArgumentException("no binding named " + fullName + " (see 'resolved' in compatibility)");
        }

        static Member M(string type, string name)
        {
            var m = new Member(type, name);
            All.Add(m);
            return m;
        }

        public static readonly Member ClickedFinal = M("PlayerControl", "clickedFinal");
        public static readonly Member MoveCameraInstance = M("MoveCamera", "instance");
        public static readonly Member CameraMaxZoom = M("MoveCamera", "orthographic_size_max");
        public static readonly Member MapStats = M("MapBox", "map_stats");
        public static readonly Member IsPaused = M("MapBox", "isPaused");
        public static readonly Member QualityChanger = M("MapBox", "quality_changer");
        public static readonly Member ZoomBoundLow = M("QualityChanger", "getZoomRateBoundLow");
        public static readonly Member WorldSeedId = M("MapBox", "current_world_seed_id");
        public static readonly Member FirstClick = M("PlayerControl", "first_click");
        public static readonly Member FirstPressedTile = M("PlayerControl", "first_pressed_tile");
        public static readonly Member FirstPressedType = M("PlayerControl", "first_pressed_type");
        public static readonly Member FirstPressedTopType = M("PlayerControl", "first_pressed_top_type");
        public static readonly Member PowersOnToolbar = M("GodPower", "god_powers_on_canvas");
        public static readonly Member SelectorInstance = M("PowerButtonSelector", "instance");
        public static readonly Member CheckToggleIcons = M("PowerButtonSelector", "checkToggleIcons");
        public static readonly Member ActorData = M("Actor", "data");
        public static readonly Member ZoneCalculator = M("MapBox", "zone_calculator");
        public static readonly Member CityKingdom = M("City", "kingdom");
        public static readonly Member BuildingAsset = M("Building", "asset");
        public static readonly Member DropsActive = M("DropManager", "_activeIndex");
        public static readonly Member StackEffects = M("MapBox", "stack_effects");
        public static readonly Member EffectsActive = M("StackEffects", "countActive");
        public static readonly Member Console = M("MapBox", "console");
        public static readonly Member WorldLaws = M("MapBox", "world_laws");
        public static readonly Member EraManager = M("MapBox", "era_manager");
        public static readonly Member AddStatus = M("BaseSimObject", "addStatusEffect");
        public static readonly Member SaveManagerInstance = M("MapBox", "save_manager");
        public static readonly Member LoadWorld = M("SaveManager", "loadWorld");
        public static readonly Member ErrorNum = M("LogHandler", "errorNum");
        public static readonly Member RandySeed = M("Randy", "_seed");
        public static readonly Member TimerNutritionDecay = M("MapBox", "timer_nutrition_decay");
        public static readonly Member GameStats = M("MapBox", "game_stats");
        public static readonly Member GameStatsData = M("GameStats", "data");

        public static JObject Report()
        {
            var ok = new JArray();
            var missing = new JArray();
            foreach (Member m in All)
                (m.Resolve() ? ok : missing).Add(m.TypeName + "." + m.Name);
            return new JObject { ["resolved"] = ok, ["missing"] = missing };
        }
    }
}
