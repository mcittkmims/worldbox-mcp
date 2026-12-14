using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace WorldBoxMcp
{
    // Deterministic replay support: pins RNG seeds, disables parallel job nondeterminism,
    // locks Unity's captureFramerate delta, and freezes RNG/session time while paused.
    public static class DeterminismTools
    {
        public static bool Enabled { get; private set; }
        public static long BaseSeed { get; private set; } = 42L;
        public static int Fps { get; private set; } = 60;
        public static long SimFrames { get; private set; }
        public static int GetDetFrameCount() => Enabled ? (int)(SimFrames + 1) : Time.frameCount;

        static long _frozenSeed = 42L;
        static double _frozenGameTime = 0.0;
        static float _frozenAnimSim = 0f;
        static float _frozenAnimSession = 0f;
        static double _lastObservedWorldTime = -1.0;
        static readonly List<KeyValuePair<object, int>> _frozenJobSkips = new List<KeyValuePair<object, int>>();
        static readonly List<KeyValuePair<object, int>> _frozenJobCounters = new List<KeyValuePair<object, int>>();
        static readonly List<KeyValuePair<object, object>> _frozenBatchRnds = new List<KeyValuePair<object, object>>();
        static readonly List<KeyValuePair<object, float>> _frozenBatchElapsed = new List<KeyValuePair<object, float>>();
        static readonly List<KeyValuePair<object, float[]>> _frozenBuildingBatchTimers = new List<KeyValuePair<object, float[]>>();
        static readonly List<KeyValuePair<object, float>> _frozenWbTimers = new List<KeyValuePair<object, float>>();
        static int _frozenTileNextCheck;
        static float _frozenSimZonesTimer;
        static float _frozenSubspeciesTimer;
        static float _frozenIslandsTimer;
        static float _frozenChunkTimer;
        static float _frozenDiplomacyTick;
        static float _frozenEraTimer;
        static int _lastPoolsCleared;
        static int _lastHashResetCount;
        static bool _hadSnapshot;
        static bool _origParallelJobs = true;
        static bool _origParallelChunks = true;
        static int _origCaptureFramerate = 0;
        static int _origMaxParallelism = -1;
        static bool _savedMaxParallelism;

        public static void Register()
        {
            Registry.Add(
                "set_deterministic",
                "Enable or disable deterministic replay mode. Disables parallel job threads, locks Time.captureFramerate, resets Randy/UnityEngine.Random seeds before & after load_world, and freezes RNG/session timers while paused so reloading the same save replays identically from any camera angle.",
                false,
                a => SetDeterministic(a),
                P.Bool("enabled", "true to enable deterministic replay mode, false to restore normal mode.", true),
                P.Int("seed", "Base RNG seed (default 42). Applied immediately if reset_now=true and automatically on every load_world."),
                P.Int("fps", "Fixed Time.captureFramerate (default 60; 0 disables captureFramerate lock)."),
                P.Bool("reset_now", "Reset RNG seed and transient map timers immediately (default true)."));

            Registry.Add(
                "step_frames",
                "Advance the simulation by an exact number of frames (deterministic frame stepping), then pause.",
                true,
                a => StepFrames(Args.Int(a, "frames", 60), Args.Str(a, "speed"), Args.Bool(a, "pause_after", true), Args.Num(a, "timeout", 300f)),
                P.Int("frames", "Exact number of simulation frames to run (1..100000).", true),
                P.Str("speed", "Optional speed id to set first (e.g. x1, x2, x5)."),
                P.Bool("pause_after", "Pause on the exact target frame (default true)."),
                P.Num("timeout", "Real-second timeout (default 300)."));
        }

        static GameStatsData GetGameStatsData()
        {
            if (MapBox.instance == null) return null;
            try
            {
                object gs = Bind.GameStats.Get(MapBox.instance);
                if (gs == null) return null;
                return Bind.GameStatsData.Get(gs) as GameStatsData;
            }
            catch { return null; }
        }

        static double GetGameTime()
        {
            GameStatsData d = GetGameStatsData();
            return d != null ? d.gameTime : 0.0;
        }

        static void SetGameTime(double value)
        {
            GameStatsData d = GetGameStatsData();
            if (d != null) d.gameTime = value;
        }

        public static JObject State()
        {
            long curSeed = ReadSeed();
            double gt = Game.WorldReady() ? GetGameTime() : 0.0;
            var res = new JObject
            {
                ["enabled"] = Enabled,
                ["seed"] = BaseSeed,
                ["current_seed"] = curSeed,
                ["fps"] = Fps,
                ["capture_framerate"] = Time.captureFramerate,
                ["sim_frames"] = SimFrames,
                ["parallel_jobs"] = DebugConfig.isOn(DebugOption.ParallelJobsUpdater),
                ["parallel_chunks"] = DebugConfig.isOn(DebugOption.ParallelChunks),
                ["session_game_time"] = Math.Round(gt, 4),
                ["frozen_jobs"] = _frozenJobSkips.Count,
                ["pools_cleared_on_load"] = _lastPoolsCleared,
                ["hash_resets"] = _lastHashResetCount,
                ["harmony_patched"] = DeterminismPatcher.PatchedCount,
                ["harmony_error"] = DeterminismPatcher.LastError,
                ["rand_state"] = DeterminismPatcher.ReadRandyState(),
            };
            return res;
        }

        static long ReadSeed()
        {
            try
            {
                object v = Bind.RandySeed.Get();
                return v != null ? Convert.ToInt64(v) : 0L;
            }
            catch { return 0L; }
        }

        static void WriteSeed(long seed)
        {
            try
            {
                // Set private static Randy._seed cleanly regardless of whether it is int or long
                FieldInfo f = typeof(Randy).GetField("_seed", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                if (f != null)
                {
                    if (f.FieldType == typeof(long)) f.SetValue(null, seed);
                    else if (f.FieldType == typeof(int)) f.SetValue(null, (int)seed);
                    else f.SetValue(null, Convert.ChangeType(seed, f.FieldType));
                }
            }
            catch { }
            Randy.resetSeed(seed);
        }

        static void ApplySeedAndTimers(long seed, bool resetGameTime)
        {
            _frozenSeed = seed;
            WriteSeed(seed);
            if (resetGameTime)
            {
                _frozenGameTime = 0.0;
                _frozenAnimSim = 0f;
                _frozenAnimSession = 0f;
                SimFrames = 0;
                if (Game.WorldReady())
                {
                    _lastObservedWorldTime = MapBox.instance.getCurWorldTime();
                    SetGameTime(0.0);
                    ResetAnimationHelper(0f, 0f);
                    ResetWorldSimulationState(seed);
                    // Re-pin exact BaseSeed after deterministic cooldown initialization
                    WriteSeed(seed);
                    CaptureFrozenState();
                }
                else
                {
                    _lastObservedWorldTime = -1.0;
                    ClearFrozenSnapshots();
                }
            }
        }

        static void ClearFrozenSnapshots()
        {
            _frozenJobSkips.Clear();
            _frozenJobCounters.Clear();
            _frozenBatchRnds.Clear();
            _frozenBatchElapsed.Clear();
            _frozenBuildingBatchTimers.Clear();
            _frozenWbTimers.Clear();
            _frozenTileNextCheck = 0;
            _frozenSimZonesTimer = 0f;
            _frozenSubspeciesTimer = 0f;
            _frozenIslandsTimer = 0f;
            _frozenChunkTimer = 0f;
            _frozenDiplomacyTick = 0f;
            _frozenEraTimer = 0f;
        }

        static void ResetAnimationHelper(float simTime, float sessionTime)
        {
            try
            {
                Type ah = typeof(AnimationHelper);
                FieldInfo fSim = ah.GetField("_time_simulation", AnyField);
                FieldInfo fSes = ah.GetField("_time_session", AnyField);
                if (fSim != null) fSim.SetValue(null, simTime);
                if (fSes != null) fSes.SetValue(null, sessionTime);
            }
            catch { }
        }

        static void ReadAnimationHelper(out float simTime, out float sessionTime)
        {
            simTime = 0f;
            sessionTime = 0f;
            try
            {
                Type ah = typeof(AnimationHelper);
                FieldInfo fSim = ah.GetField("_time_simulation", AnyField);
                FieldInfo fSes = ah.GetField("_time_session", AnyField);
                if (fSim != null) simTime = Convert.ToSingle(fSim.GetValue(null));
                if (fSes != null) sessionTime = Convert.ToSingle(fSes.GetValue(null));
            }
            catch { }
        }

        static void CaptureJobManagerSnapshot(object jobManager, bool isBuildings)
        {
            if (jobManager == null) return;
            foreach (string listField in new[] { "_batches_active", "_batches_free" })
            {
                var col = GetFieldIfFound(jobManager, listField) as IEnumerable;
                if (col == null) continue;
                foreach (object batch in col)
                {
                    if (batch == null) continue;
                    object rnd = GetFieldIfFound(batch, "rnd");
                    if (rnd != null) _frozenBatchRnds.Add(new KeyValuePair<object, object>(batch, rnd));
                    object el = GetFieldIfFound(batch, "_elapsed");
                    if (el != null) _frozenBatchElapsed.Add(new KeyValuePair<object, float>(batch, Convert.ToSingle(el)));
                    if (isBuildings)
                    {
                        float t1 = Convert.ToSingle(GetFieldIfFound(batch, "_timer_spread_trees") ?? 0f);
                        float t2 = Convert.ToSingle(GetFieldIfFound(batch, "_timer_spread_plants") ?? 0f);
                        float t3 = Convert.ToSingle(GetFieldIfFound(batch, "_timer_poop_flora") ?? 0f);
                        float t4 = Convert.ToSingle(GetFieldIfFound(batch, "_timer_spread_fungi") ?? 0f);
                        _frozenBuildingBatchTimers.Add(new KeyValuePair<object, float[]>(batch, new[] { t1, t2, t3, t4 }));
                    }
                    foreach (string jobListName in new[] { "jobs_pre", "jobs_post", "jobs_parallel" })
                    {
                        var jobs = GetFieldIfFound(batch, jobListName) as IEnumerable;
                        if (jobs == null) continue;
                        foreach (object job in jobs)
                        {
                            if (job == null) continue;
                            object sk = GetFieldIfFound(job, "current_skips");
                            if (sk != null) _frozenJobSkips.Add(new KeyValuePair<object, int>(job, Convert.ToInt32(sk)));
                            object ct = GetFieldIfFound(job, "counter");
                            if (ct != null) _frozenJobCounters.Add(new KeyValuePair<object, int>(job, Convert.ToInt32(ct)));
                        }
                    }
                }
            }
        }

        static void CaptureFrozenState()
        {
            _frozenSeed = ReadSeed();
            _frozenGameTime = GetGameTime();
            ReadAnimationHelper(out _frozenAnimSim, out _frozenAnimSession);
            ClearFrozenSnapshots();
            try
            {
                FieldInfo fNext = typeof(WorldBehaviourTilesRunner).GetField("_tile_next_check", AnyField);
                if (fNext != null) _frozenTileNextCheck = Convert.ToInt32(fNext.GetValue(null));
            }
            catch { }
            MapBox w = MapBox.instance;
            if (w == null) return;
            try { _frozenSimZonesTimer = Convert.ToSingle(GetFieldIfFound(GetFieldIfFound(w, "sim_object_zones"), "_timer") ?? 0f); } catch { }
            try { _frozenSubspeciesTimer = Convert.ToSingle(GetFieldIfFound(w.subspecies, "_timer_unstable_genome") ?? 0f); } catch { }
            try { _frozenIslandsTimer = Convert.ToSingle(GetFieldIfFound(GetFieldIfFound(w, "islands_calculator"), "_timer_update_actors") ?? 0f); } catch { }
            try { _frozenChunkTimer = Convert.ToSingle(GetFieldIfFound(GetFieldIfFound(w, "map_chunk_manager"), "_timer") ?? 0f); } catch { }
            try { _frozenDiplomacyTick = Convert.ToSingle(GetFieldIfFound(w.diplomacy, "diplomacyTick") ?? 0f); } catch { }
            try { _frozenEraTimer = Convert.ToSingle(GetFieldIfFound(Bind.EraManager.Get(w), "_timer_special_action") ?? 0f); } catch { }
            try { CaptureJobManagerSnapshot(w.units.getJobManager(), false); } catch { }
            try { CaptureJobManagerSnapshot(w.buildings.getJobManager(), true); } catch { }
            try
            {
                if (AssetManager.world_behaviours != null && AssetManager.world_behaviours.list != null)
                {
                    foreach (WorldBehaviourAsset wba in AssetManager.world_behaviours.list)
                    {
                        if (wba == null || wba.manager == null) continue;
                        object tm = GetFieldIfFound(wba.manager, "_timer");
                        if (tm != null) _frozenWbTimers.Add(new KeyValuePair<object, float>(wba.manager, Convert.ToSingle(tm)));
                    }
                }
            }
            catch { }
        }

        static void RestoreFrozenState()
        {
            WriteSeed(_frozenSeed);
            SetGameTime(_frozenGameTime);
            ResetAnimationHelper(_frozenAnimSim, _frozenAnimSession);
            for (int i = 0; i < _frozenBatchRnds.Count; i++)
                SetFieldIfFound(_frozenBatchRnds[i].Key, "rnd", _frozenBatchRnds[i].Value);
            for (int i = 0; i < _frozenBatchElapsed.Count; i++)
                SetFieldIfFound(_frozenBatchElapsed[i].Key, "_elapsed", _frozenBatchElapsed[i].Value);
            for (int i = 0; i < _frozenBuildingBatchTimers.Count; i++)
            {
                object batch = _frozenBuildingBatchTimers[i].Key;
                float[] ts = _frozenBuildingBatchTimers[i].Value;
                SetFieldIfFound(batch, "_timer_spread_trees", ts[0]);
                SetFieldIfFound(batch, "_timer_spread_plants", ts[1]);
                SetFieldIfFound(batch, "_timer_poop_flora", ts[2]);
                SetFieldIfFound(batch, "_timer_spread_fungi", ts[3]);
            }
            for (int i = 0; i < _frozenJobSkips.Count; i++)
                SetFieldIfFound(_frozenJobSkips[i].Key, "current_skips", _frozenJobSkips[i].Value);
            for (int i = 0; i < _frozenJobCounters.Count; i++)
                SetFieldIfFound(_frozenJobCounters[i].Key, "counter", _frozenJobCounters[i].Value);
            for (int i = 0; i < _frozenWbTimers.Count; i++)
                SetFieldIfFound(_frozenWbTimers[i].Key, "_timer", _frozenWbTimers[i].Value);
            try
            {
                FieldInfo fNext = typeof(WorldBehaviourTilesRunner).GetField("_tile_next_check", AnyField);
                if (fNext != null) fNext.SetValue(null, _frozenTileNextCheck);
            }
            catch { }
            MapBox w = MapBox.instance;
            if (w != null)
            {
                try { SetFieldIfFound(GetFieldIfFound(w, "sim_object_zones"), "_timer", _frozenSimZonesTimer); } catch { }
                try { SetFieldIfFound(w.subspecies, "_timer_unstable_genome", _frozenSubspeciesTimer); } catch { }
                try { SetFieldIfFound(GetFieldIfFound(w, "islands_calculator"), "_timer_update_actors", _frozenIslandsTimer); } catch { }
                try { SetFieldIfFound(GetFieldIfFound(w, "map_chunk_manager"), "_timer", _frozenChunkTimer); } catch { }
                try { SetFieldIfFound(w.diplomacy, "diplomacyTick", _frozenDiplomacyTick); } catch { }
                try { SetFieldIfFound(Bind.EraManager.Get(w), "_timer_special_action", _frozenEraTimer); } catch { }
            }
        }

        const BindingFlags AnyField = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        static void SetFieldIfFound(object target, string fieldName, object value)
        {
            if (target == null) return;
            for (Type t = target.GetType(); t != null; t = t.BaseType)
            {
                FieldInfo f = t.GetField(fieldName, AnyField | BindingFlags.DeclaredOnly);
                if (f != null) { f.SetValue(target, value); return; }
            }
        }

        static object GetFieldIfFound(object target, string fieldName)
        {
            if (target == null) return null;
            for (Type t = target.GetType(); t != null; t = t.BaseType)
            {
                FieldInfo f = t.GetField(fieldName, AnyField | BindingFlags.DeclaredOnly);
                if (f != null) return f.GetValue(target);
            }
            return null;
        }

        static void SetUnityMathRandom(object target, Type staticType, string fieldName, uint seedVal)
        {
            if (seedVal == 0u) seedVal = 1u;
            Type t = target != null ? target.GetType() : staticType;
            FieldInfo f = null;
            for (Type cur = t; cur != null && f == null; cur = cur.BaseType)
                f = cur.GetField(fieldName, AnyField | BindingFlags.DeclaredOnly);
            if (f == null) return;
            object rnd = Activator.CreateInstance(f.FieldType, new object[] { seedVal });
            f.SetValue(target, rnd);
        }

        static void ResetJobManager(object jobManager, uint seedBase, bool isBuildings)
        {
            if (jobManager == null) return;
            uint idx = 0u;
            foreach (string listField in new[] { "_batches_active", "_batches_free" })
            {
                var col = GetFieldIfFound(jobManager, listField) as IEnumerable;
                if (col == null) continue;
                foreach (object batch in col)
                {
                    if (batch == null) continue;
                    idx++;
                    SetFieldIfFound(batch, "_elapsed", 0f);
                    SetUnityMathRandom(batch, null, "rnd", seedBase + idx);
                    if (isBuildings)
                    {
                        SetFieldIfFound(batch, "_timer_spread_trees", 0f);
                        SetFieldIfFound(batch, "_timer_spread_plants", 0f);
                        SetFieldIfFound(batch, "_timer_poop_flora", 0f);
                        SetFieldIfFound(batch, "_timer_spread_fungi", 0f);
                    }
                    foreach (string jobListName in new[] { "jobs_pre", "jobs_post", "jobs_parallel" })
                    {
                        var jobs = GetFieldIfFound(batch, jobListName) as IEnumerable;
                        if (jobs == null) continue;
                        foreach (object job in jobs)
                        {
                            if (job == null) continue;
                            SetFieldIfFound(job, "current_skips", 0);
                            SetFieldIfFound(job, "counter", 0);
                        }
                    }
                }
            }
        }

        static void ResetWorldSimulationState(long seed)
        {
            MapBox w = MapBox.instance;
            if (w == null) return;

            uint uSeed = (uint)((seed & 0x7FFFFFFFL) == 0 ? 1 : (seed & 0x7FFFFFFFL));

            try { Bind.TimerNutritionDecay.Set(w, 0f); } catch { }
            try { SetFieldIfFound(w, "_redraw_timer", 0f); } catch { }
            try { ClearDelayedActions(); } catch { }

            // Seed OnomasticsLibrary static Unity.Mathematics.Random
            try { SetUnityMathRandom(null, typeof(OnomasticsLibrary), "_rand", uSeed + 3000u); } catch { }

            // Reset pooled JobManager batches (their rnd and Job.current_skips survive across load_world!)
            try { ResetJobManager(w.units.getJobManager(), uSeed + 1000u, false); } catch { }
            try { ResetJobManager(w.buildings.getJobManager(), uSeed + 2000u, true); } catch { }

            // Restore canonical ordering of static AssetLibrary lists that get shuffled in-place during gameplay
            // (ItemCrafting.getItemAssetToCraft shuffles AssetManager.items.equipment_by_subtypes;
            //  CommunicationTopicLibrary.getTopicSprite shuffles AssetManager.communication_topic_library.list!)
            try
            {
                if (AssetManager.communication_topic_library != null && AssetManager.communication_topic_library.list != null)
                    AssetManager.communication_topic_library.list.Sort((x, y) => string.CompareOrdinal(x?.id, y?.id));
            }
            catch { }
            try
            {
                if (AssetManager.items != null)
                {
                    var eqBySub = GetFieldIfFound(AssetManager.items, "equipment_by_subtypes") as IDictionary;
                    if (eqBySub != null)
                    {
                        foreach (DictionaryEntry de in eqBySub)
                        {
                            var list = de.Value as List<EquipmentAsset>;
                            if (list != null) list.Sort((x, y) => string.CompareOrdinal(x?.id, y?.id));
                        }
                    }
                    var potAll = GetFieldIfFound(AssetManager.items, "pot_weapon_assets_all") as List<EquipmentAsset>;
                    if (potAll != null) potAll.Sort((x, y) => string.CompareOrdinal(x?.id, y?.id));
                    var potUnl = GetFieldIfFound(AssetManager.items, "pot_weapon_assets_unlocked") as List<EquipmentAsset>;
                    if (potUnl != null) potUnl.Sort((x, y) => string.CompareOrdinal(x?.id, y?.id));
                }
            }
            catch { }

            // Reset WorldBehaviour timers, static tile runner, stack effects, resource throws, and effect cooldowns
            try { WorldBehaviourTilesRunner.clearTilesToCheck(); } catch { }
            try { WorldBehaviourActions.clearGrinReaper(); } catch { }
            try { WorldBehaviourActions.clearFarmDecay(); } catch { }
            try
            {
                object se = GetFieldIfFound(w, "stack_effects");
                if (se != null)
                {
                    MethodInfo seClear = se.GetType().GetMethod("clear", AnyField);
                    if (seClear != null && seClear.GetParameters().Length == 0) seClear.Invoke(se, null);
                    var seList = GetFieldIfFound(se, "list") as IEnumerable;
                    if (seList != null)
                    {
                        foreach (object bec in seList)
                            if (bec != null) SetFieldIfFound(bec, "_timer", 0f);
                    }
                }
            }
            catch { }
            try
            {
                object dm = GetFieldIfFound(w, "drop_manager");
                if (dm != null)
                {
                    MethodInfo dmClear = dm.GetType().GetMethod("clear", AnyField);
                    if (dmClear != null && dmClear.GetParameters().Length == 0) dmClear.Invoke(dm, null);
                }
            }
            catch { }
            try
            {
                object rtm = GetFieldIfFound(w, "resource_throw_manager");
                if (rtm != null)
                {
                    MethodInfo rtmClear = rtm.GetType().GetMethod("clear", AnyField);
                    if (rtmClear != null && rtmClear.GetParameters().Length == 0) rtmClear.Invoke(rtm, null);
                }
            }
            catch { }
            try
            {
                FieldInfo fWId = typeof(WorldBehaviourActions).GetField("_last_used_world_id", AnyField);
                if (fWId != null) fWId.SetValue(null, -1);
                FieldInfo fFrz = typeof(WorldBehaviourTilesTemperatureFreeze).GetField("timer_freeze_summits", AnyField);
                if (fFrz != null) fFrz.SetValue(null, 0f);
                FieldInfo fWav = typeof(WorldBehaviourTilesTemperatureFreezeWaves).GetField("_waveNumber", AnyField);
                if (fWav != null) fWav.SetValue(null, 0);
            }
            catch { }
            try
            {
                if (AssetManager.effects_library != null && AssetManager.effects_library.list != null)
                {
                    foreach (EffectAsset ea in AssetManager.effects_library.list)
                        if (ea != null) SetFieldIfFound(ea, "_cooldown", 0.0);
                }
            }
            catch { }
            try
            {
                if (AssetManager.world_behaviours != null && AssetManager.world_behaviours.list != null)
                {
                    foreach (WorldBehaviourAsset wba in AssetManager.world_behaviours.list)
                    {
                        if (wba != null && wba.manager != null)
                        {
                            wba.manager.timerClear();
                            SetFieldIfFound(wba.manager, "_timer", 0f);
                        }
                    }
                }
            }
            catch { }

            // Reset manager-level timers & spatial caches (SimObjectsZones._timer drives EnemiesFinder!)
            try { EnemiesFinder.clear(); } catch { }
            try
            {
                object soz = GetFieldIfFound(w, "sim_object_zones");
                if (soz != null)
                {
                    SetFieldIfFound(soz, "_timer", 0f);
                    MethodInfo recalc = soz.GetType().GetMethod("recalc", AnyField);
                    if (recalc != null && recalc.GetParameters().Length == 0) recalc.Invoke(soz, null);
                    SetFieldIfFound(soz, "_timer", 0f);
                }
            }
            catch { }
            try { SetFieldIfFound(w.subspecies, "_timer_unstable_genome", 0f); } catch { }
            try { SetFieldIfFound(GetFieldIfFound(w, "islands_calculator"), "_timer_update_actors", 0f); } catch { }
            try { SetFieldIfFound(GetFieldIfFound(w, "drop_manager"), "_timeout_timer", 0f); } catch { }
            try { SetFieldIfFound(GetFieldIfFound(w, "heat"), "tickTimer", 0f); } catch { }
            try { SetFieldIfFound(GetFieldIfFound(w, "map_stats"), "_timer_stats", 0f); } catch { }
            try { SetFieldIfFound(GetFieldIfFound(w, "grey_goo_layer"), "timer", 0f); } catch { }
            try { SetFieldIfFound(GetFieldIfFound(w, "fire_layer"), "timer", 0f); } catch { }
            try { SetFieldIfFound(GetFieldIfFound(w, "_lava_layer"), "timer", 0f); } catch { }
            try { SetFieldIfFound(GetFieldIfFound(w, "burned_layer"), "timer", 0f); } catch { }
            try { SetFieldIfFound(GetFieldIfFound(w, "conway_layer"), "nextTickTimer", 0f); } catch { }
            try { SetFieldIfFound(GetFieldIfFound(w, "explosion_layer"), "timerExplosionQueue", 0f); } catch { }
            try { SetFieldIfFound(GetFieldIfFound(w, "earthquake_manager"), "_timer", 0f); } catch { }
            try { SetFieldIfFound(w.diplomacy, "diplomacyTick", 0f); } catch { }
            try { SetFieldIfFound(Bind.EraManager.Get(w), "_timer_special_action", 0f); } catch { }
            try { SetFieldIfFound(GetFieldIfFound(w, "map_chunk_manager"), "_timer", 0f); } catch { }
            try { SetFieldIfFound(w.units, "_timestamp_sleeping_units", 0.0); } catch { }

            // Reset City and Kingdom transient timers
            try
            {
                foreach (City c in w.cities)
                {
                    if (c == null) continue;
                    c.timer_action = 0f;
                    SetFieldIfFound(c, "timer_build", 0f);
                    SetFieldIfFound(c, "timer_build_boat", 0f);
                    SetFieldIfFound(c, "_timer_capture", 0f);
                    SetFieldIfFound(c, "_timer_warrior", 0f);
                    SetFieldIfFound(c, "_last_checked_job_id", 0);
                    SetFieldIfFound(c, "_loyalty_last_time", 0.0);
                    SetFieldIfFound(c, "timestamp_shrink", 0.0);
                }
            }
            catch { }

            try
            {
                foreach (Kingdom k in w.kingdoms)
                {
                    if (k == null) continue;
                    k.timer_action = 0f;
                }
            }
            catch { }

            // Reset Building and BaseBuildingComponent transient timers
            try
            {
                foreach (Building b in w.buildings)
                {
                    if (b == null) continue;
                    SetFieldIfFound(b, "_shake_timer", 0f);
                    SetFieldIfFound(b, "_timer_shake_resource", 0f);
                    SetFieldIfFound(b, "_auto_remove_timer", 0f);
                    var comps = GetFieldIfFound(b, "components_list") as IEnumerable;
                    if (comps == null) continue;
                    foreach (object comp in comps)
                    {
                        if (comp == null) continue;
                        SetFieldIfFound(comp, "smokeTimer", 0f);
                        SetFieldIfFound(comp, "timer", 0f);
                        SetFieldIfFound(comp, "_timer", 0f);
                        SetFieldIfFound(comp, "_resource_reset_time", 0f);
                        SetFieldIfFound(comp, "_action_timer", 0f);
                        SetFieldIfFound(comp, "_spread_timer", 0f);
                        SetFieldIfFound(comp, "_check_targets_timeout", 0f);
                        SetFieldIfFound(comp, "_spawn_timer", 0f);
                    }
                }
            }
            catch { }

            // Deterministically re-initialize all actors' decision cooldowns & transient session timers
            // (SaveManager.randomDecisionCooldowns ran during SmoothLoader across variable wall-clock frames.)
            try
            {
                WriteSeed(seed);
                var actors = new List<Actor>();
                foreach (Actor a in w.units)
                    if (a != null && a.isAlive()) actors.Add(a);
                actors.Sort((x, y) => x.getID().CompareTo(y.getID()));
                foreach (Actor a in actors)
                {
                    a.setupRandomDecisionCooldowns();
                    SetFieldIfFound(a, "timer_action", 0f);
                    SetFieldIfFound(a, "attack_timer", 0f);
                    SetFieldIfFound(a, "last_attack_timestamp", 0.0);
                    SetFieldIfFound(a, "timestamp_session_ate_food", 0.0);
                    SetFieldIfFound(a, "timestamp_tween_session_social", 0.0);
                    SetFieldIfFound(a, "is_forced_socialize_timestamp", 0.0);
                    SetFieldIfFound(a, "_last_color_effect_timestamp", 0.0);
                    SetFieldIfFound(a, "_last_stamina_reduce_timestamp", 0.0);
                    SetFieldIfFound(a, "timestamp_profession_set", 0.0);
                    SetFieldIfFound(a, "_timestamp_augmentation_effects", 0.0);
                    SetFieldIfFound(a, "_timeout_targets", 0f);
                    SetFieldIfFound(a, "_action_wait_after_land_timer", 0f);
                    SetFieldIfFound(a, "rotation_cooldown", 0f);
                }
            }
            catch { }
        }

        static void ForceSingleThreadParallelOptions()
        {
            try
            {
                if (MapBox.instance == null) return;
                var po = GetFieldIfFound(MapBox.instance, "parallel_options") as System.Threading.Tasks.ParallelOptions;
                if (po == null) return;
                if (!_savedMaxParallelism)
                {
                    _origMaxParallelism = po.MaxDegreeOfParallelism;
                    _savedMaxParallelism = true;
                }
                po.MaxDegreeOfParallelism = 1;
            }
            catch { }
        }

        static void RestoreParallelOptions()
        {
            try
            {
                if (!_savedMaxParallelism || MapBox.instance == null) return;
                var po = GetFieldIfFound(MapBox.instance, "parallel_options") as System.Threading.Tasks.ParallelOptions;
                if (po != null) po.MaxDegreeOfParallelism = _origMaxParallelism;
                _savedMaxParallelism = false;
            }
            catch { }
        }

        static void ClearDelayedActions()
        {
            object dam = MapBox.instance.delayed_actions_manager;
            if (dam == null) return;
            MethodInfo clear = dam.GetType().GetMethod("clear", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (clear != null && clear.GetParameters().Length == 0) clear.Invoke(dam, null);
        }

        static JObject SetDeterministic(JObject a)
        {
            bool enable = Args.Bool(a, "enabled", true);
            if (enable)
            {
                if (!_hadSnapshot)
                {
                    _origParallelJobs = DebugConfig.isOn(DebugOption.ParallelJobsUpdater);
                    _origParallelChunks = DebugConfig.isOn(DebugOption.ParallelChunks);
                    _origCaptureFramerate = Time.captureFramerate;
                    _hadSnapshot = true;
                }
                BaseSeed = Args.Has(a, "seed") ? Args.Int(a, "seed", 42) : BaseSeed;
                Fps = Args.Has(a, "fps") ? Math.Max(0, Args.Int(a, "fps", 60)) : Fps;
                Enabled = true;

                DeterminismPatcher.Apply();

                DebugConfig.setOption(DebugOption.ParallelJobsUpdater, false);
                DebugConfig.setOption(DebugOption.ParallelChunks, false);
                Config.parallel_jobs_updater = false;
                Config.parallel_chunk_manager = false;
                ForceSingleThreadParallelOptions();
                Time.captureFramerate = Fps;

                if (Args.Bool(a, "reset_now", true))
                {
                    Config.paused = true;
                    ApplySeedAndTimers(BaseSeed, true);
                }
                else
                {
                    if (Game.WorldReady())
                    {
                        _lastObservedWorldTime = MapBox.instance.getCurWorldTime();
                        CaptureFrozenState();
                    }
                }
            }
            else
            {
                Disable();
            }
            return State();
        }

        public static void Disable()
        {
            if (!Enabled && !_hadSnapshot && !DeterminismPatcher.IsApplied) return;
            Enabled = false;
            DeterminismPatcher.Remove();
            if (_hadSnapshot)
            {
                DebugConfig.setOption(DebugOption.ParallelJobsUpdater, _origParallelJobs);
                DebugConfig.setOption(DebugOption.ParallelChunks, _origParallelChunks);
                Config.parallel_jobs_updater = _origParallelJobs;
                Config.parallel_chunk_manager = _origParallelChunks;
                RestoreParallelOptions();
                Time.captureFramerate = _origCaptureFramerate;
                _hadSnapshot = false;
            }
        }

        // Called right before SaveManager.loadWorld starts so randomDecisionCooldowns() is seeded identically.
        public static void OnBeforeLoadWorld()
        {
            if (!Enabled) return;
            Config.paused = true;
            DebugConfig.setOption(DebugOption.ParallelJobsUpdater, false);
            DebugConfig.setOption(DebugOption.ParallelChunks, false);
            Config.parallel_jobs_updater = false;
            Config.parallel_chunk_manager = false;
            ForceSingleThreadParallelOptions();
            Time.captureFramerate = Fps;
            ApplySeedAndTimers(BaseSeed, true);
        }

        // Called right after SaveManager.loadWorld queues SmoothLoader steps.
        // Injects a deterministic pool & hash reset right after Clearing World and before Loading Tiles/Subspecies/Actors,
        // so SystemManager._dead_objects LIFO recycling and BaseSystemManager._latest_hash never scramble HashSet order.
        public static void OnLoadQueued()
        {
            if (!Enabled) return;
            try
            {
                FieldInfo fActions = typeof(SmoothLoader).GetField("_actions", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                var actions = fActions != null ? fActions.GetValue(null) as IList : null;
                if (actions == null || actions.Count == 0) return;

                int insertAt = -1;
                for (int i = 0; i < actions.Count; i++)
                {
                    object item = actions[i];
                    string id = GetFieldIfFound(item, "id") as string ?? "";
                    if (id == "Loading Tiles" || id == "Loading Subspecies" || id == "LOADING ANCIENT TILES")
                    {
                        insertAt = i;
                        break;
                    }
                }
                if (insertAt < 0)
                {
                    for (int i = 0; i < actions.Count; i++)
                    {
                        string id = GetFieldIfFound(actions[i], "id") as string ?? "";
                        if (id.IndexOf("Clear", StringComparison.OrdinalIgnoreCase) >= 0 || id.IndexOf("Clean old Tiles", StringComparison.OrdinalIgnoreCase) >= 0)
                            insertAt = i + 1;
                    }
                }
                if (insertAt < 0) insertAt = 0;

                Type mlcType = typeof(MapBox).Assembly.GetType("MapLoaderContainer");
                if (mlcType == null) return;
                object step = Activator.CreateInstance(
                    mlcType,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null,
                    new object[] { new MapLoaderAction(ResetPoolsAfterClear), "Deterministic Pool Reset", false, 0f },
                    null);
                actions.Insert(insertAt, step);

                FieldInfo fAdded = typeof(SmoothLoader).GetField("_added", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                if (fAdded != null)
                {
                    int added = Convert.ToInt32(fAdded.GetValue(null));
                    fAdded.SetValue(null, added + 1);
                }
            }
            catch { }
        }

        static void ClearStackField(object target, string fieldName, ref int cleared)
        {
            object stack = GetFieldIfFound(target, fieldName);
            if (stack == null) return;
            MethodInfo clearMethod = stack.GetType().GetMethod("Clear", BindingFlags.Instance | BindingFlags.Public);
            if (clearMethod != null) { clearMethod.Invoke(stack, null); cleared++; }
        }

        static void ResetPoolsAfterClear()
        {
            int cleared = 0;
            MapBox w = MapBox.instance;
            if (w != null)
            {
                var seen = new HashSet<object>();
                foreach (string listName in new[] { "_list_systems", "list_all_sim_managers", "_list_meta_main_managers", "_list_meta_other_managers", "_list_sim_objects_managers" })
                {
                    var col = GetFieldIfFound(w, listName) as IEnumerable;
                    if (col == null) continue;
                    foreach (object sys in col)
                    {
                        if (sys == null || !seen.Add(sys)) continue;
                        ClearStackField(sys, "_dead_objects", ref cleared);
                    }
                }
                // Clear pooled JobManager free batches so fresh batches start with identical IDs and state
                try { ClearStackField(w.units.getJobManager(), "_batches_free", ref cleared); } catch { }
                try { ClearStackField(w.buildings.getJobManager(), "_batches_free", ref cleared); } catch { }
            }

            // Reset static NanoObject hash counter & pathfinder/island pools so HashSet<T> buckets are 100% identical across reloads!
            try
            {
                if (w != null)
                {
                    object ic = GetFieldIfFound(w, "islands_calculator");
                    if (ic != null) ClearStackField(ic, "_island_pool", ref cleared);
                }
                Type rlh = typeof(MapBox).Assembly.GetType("RegionLinkHashes");
                if (rlh != null)
                {
                    FieldInfo fPool = rlh.GetField("_pool", AnyField);
                    object pool = fPool?.GetValue(null);
                    MethodInfo mClr = pool?.GetType().GetMethod("clear", AnyField) ?? pool?.GetType().GetMethod("Clear", AnyField);
                    if (mClr != null && mClr.GetParameters().Length == 0) { mClr.Invoke(pool, null); cleared++; }
                }
                Type asf = typeof(MapBox).Assembly.GetType("EpPathFinding.cs.AStarFinder");
                if (asf != null)
                {
                    FieldInfo fLast = asf.GetField("_last_global_region_id", AnyField);
                    if (fLast != null) fLast.SetValue(null, 0);
                }
            }
            catch { }
            try
            {
                FieldInfo fHash = typeof(BaseSystemManager).GetField("_latest_hash", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                if (fHash != null)
                {
                    fHash.SetValue(null, 1);
                    _lastHashResetCount++;
                }
            }
            catch { }

            _lastPoolsCleared = cleared;
            WriteSeed(BaseSeed);
        }

        // Called right when load_world finishes (WorldReady becomes true), keeping world paused & pinned.
        public static void OnAfterLoadWorld()
        {
            if (!Enabled) return;
            Config.paused = true;
            ForceSingleThreadParallelOptions();
            DeterminismPatcher.ResetVisualRng();
            ApplySeedAndTimers(BaseSeed, true);
        }

        // Called every frame from WorldBoxMod.Update & LateUpdate.
        public static void OnFrameUpdate(bool isLate)
        {
            if (!Enabled || !Game.WorldReady()) return;
            double curWorldTime = MapBox.instance.getCurWorldTime();
            bool pausedNow = Config.paused || ScrollWindow.isWindowActive();
            if (!isLate)
            {
                if (pausedNow)
                {
                    // MapBox.Update ticks Randy.nextSeed(), GameStats.updateStats(),
                    // Batch Job.current_skips, and WorldBehaviour._timer even while paused!
                    // Re-pinning all of them eliminates paused idle drift completely.
                    RestoreFrozenState();
                }
                return;
            }

            // LateUpdate: check whether an actual MapBox simulation tick occurred on this frame.
            if (curWorldTime != _lastObservedWorldTime)
            {
                _lastObservedWorldTime = curWorldTime;
                SimFrames++;
                CaptureFrozenState();
            }
            else
            {
                // No simulation tick ran on this frame (paused, or MapBox.Update ran before unpause).
                // Keep seed, batch skips, batch RNGs, and session timers strictly pinned for the next sim tick.
                RestoreFrozenState();
            }
        }

        static object StepFrames(int frames, string speedId, bool pauseAfter, float timeout)
        {
            if (frames < 1 || frames > 100000)
                throw new ArgumentException("frames must be between 1 and 100000");
            if (!string.IsNullOrEmpty(speedId))
                CoreTools.SetSpeedPublic(speedId);
            ScrollWindow.hideAllEvent(false);
            MapBox w = MapBox.instance;
            double startWorld = w.getCurWorldTime();
            double lastWorld = startWorld;
            int world = Convert.ToInt32(Bind.WorldSeedId.Get());
            int remaining = frames;
            bool done = false;

            if (Enabled)
            {
                // Ensure exact pinned seed, skips, batch RNGs, and timers right before the first unpaused tick
                _lastObservedWorldTime = startWorld;
                RestoreFrozenState();
            }

            Config.paused = false;
            WorldBoxMod.Instance.AddFrameJob(() =>
            {
                if (Convert.ToInt32(Bind.WorldSeedId.Get()) != world) { done = true; return true; }
                double nowWorld = w.getCurWorldTime();
                if (nowWorld == lastWorld) return false;
                lastWorld = nowWorld;
                remaining--;
                if (remaining > 0) return false;
                if (pauseAfter) Config.paused = true;
                done = true;
                return true;
            });

            return new Pending
            {
                TimeoutSeconds = timeout,
                What = "stepping " + frames + " frames",
                Poll = () =>
                {
                    if (!done) return null;
                    if (Convert.ToInt32(Bind.WorldSeedId.Get()) != world)
                        throw new InvalidOperationException("the world was replaced while stepping");
                    JObject s = CoreTools.StatusPublic();
                    s["frames_stepped"] = frames;
                    s["sim_frames"] = SimFrames;
                    s["months_elapsed"] = Math.Round((w.getCurWorldTime() - startWorld) / 5.0, 4);
                    return s;
                },
            };
        }
    }
}
