using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace WorldBoxMcp
{
    // Runtime Harmony patches that achieve 100% bit-exact multi-angle deterministic replay
    // without suppressing sword slashes, particles, clouds, or animations on screen.
    // All patches are only active while DeterminismTools.Enabled == true and cleanly unpatched on Disable().
    public static class DeterminismPatcher
    {
        const string HarmonyId = "WorldBoxMcp.Determinism";
        const BindingFlags AnyMember = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        static Harmony _harmony;
        static bool _applied;
        static int _patchedCount;
        static string _lastError;

        static readonly FieldInfo _fRandyRand = typeof(Randy).GetField("rand", AnyMember);
        static readonly FieldInfo _fRandyRnd = typeof(Randy).GetField("rnd", AnyMember);
        static readonly FieldInfo _fOnomRand = typeof(OnomasticsLibrary).GetField("_rand", AnyMember);
        static readonly FieldInfo _fWbAsset = typeof(WorldBehaviour).GetField("_asset", AnyMember);
        static readonly FieldInfo _fCurTransformPos = typeof(BaseSimObject).GetField("cur_transform_position", AnyMember);
        static readonly FieldInfo _fEffectCtrl = typeof(BaseEffect).GetField("controller", AnyMember);
        static readonly FieldInfo _fActorDrowning = typeof(Actor).GetField("_has_status_drowning", AnyMember);
        static readonly FieldInfo _fActorTargetAngle = typeof(Actor).GetField("target_angle", AnyMember);
        static readonly FieldInfo _fActorInLiquid = typeof(Actor).GetField("_is_in_liquid", AnyMember);
        static readonly FieldInfo _fActorIsVisible = typeof(Actor).GetField("is_visible", AnyMember);
        static readonly FieldInfo _fActorLastColorTs = typeof(Actor).GetField("_last_color_effect_timestamp", AnyMember);
        static readonly FieldInfo _fPosHeight = typeof(BaseSimObject).GetField("position_height", AnyMember);
        static readonly FieldInfo _fParticlesFire = typeof(MapBox).GetField("particles_fire", AnyMember);
        static readonly FieldInfo _fCompBuilding = typeof(BaseBuildingComponent).GetField("building", AnyMember);
        static readonly FieldInfo _fBldData = typeof(Building).GetField("data", AnyMember);
        static readonly FieldInfo _fCloudAlive = typeof(Cloud).GetField("alive_time", AnyMember);
        static readonly FieldInfo _fCloudLifespan = typeof(Cloud).GetField("_lifespan", AnyMember);
        static readonly FieldInfo _fCloudFadeMul = typeof(Cloud).GetField("_fade_multiplier", AnyMember);
        static readonly FieldInfo _fCloudSpeed = typeof(Cloud).GetField("speed", AnyMember);
        static readonly FieldInfo _fCloudTimer1 = typeof(Cloud).GetField("_timer_action_1", AnyMember);
        static readonly FieldInfo _fCloudTimer2 = typeof(Cloud).GetField("_timer_action_2", AnyMember);
        static readonly FieldInfo _fEffState = typeof(BaseEffect).GetField("state", AnyMember);
        static readonly FieldInfo _fEffAlpha = typeof(BaseEffect).GetField("alpha", AnyMember);

        static readonly MethodInfo _mActorChangeJump = typeof(Actor).GetMethod("changeMoveJumpOffset", AnyMember);
        static readonly MethodInfo _mActorDeadBlack = typeof(Actor).GetMethod("updateDeadBlackAnimation", AnyMember);
        static readonly MethodInfo _mActorIsHovering = typeof(Actor).GetMethod("isHovering", AnyMember);
        static readonly MethodInfo _mActorUnderDmgCd = typeof(Actor).GetMethod("isUnderDamageCooldown", AnyMember);
        static readonly MethodInfo _mActorIsAttackReady = typeof(Actor).GetMethod("isAttackReady", AnyMember);
        static readonly MethodInfo _mActorPunchAnim = typeof(Actor).GetMethod("punchTargetAnimation", AnyMember);
        static readonly MethodInfo _mBaseGetHit = typeof(BaseSimObject).GetMethod("getHit", AnyMember);
        static readonly MethodInfo _mBldIsRuin = typeof(Building).GetMethod("isRuin", AnyMember);
        static readonly MethodInfo _mBldDestroy = typeof(Building).GetMethod("startDestroyBuilding", AnyMember);
        static readonly MethodInfo _mEffStartToDie = typeof(BaseEffect).GetMethod("startToDie", AnyMember);
        static readonly MethodInfo _mEffSetAlpha = typeof(BaseEffect).GetMethod("setAlpha", AnyMember);
        static readonly MethodInfo _mCtrlKillObj = typeof(BaseEffectController).GetMethod("killObject", AnyMember);

        // Re-entrant depth-0 RNG swap state (zero heap allocation during steady state)
        static int _isoDepth;
        static Unity.Mathematics.Random _savedGameplayRand;
        static System.Random _savedGameplayRnd;
        static Unity.Mathematics.Random _savedGameplayOnom;
        static UnityEngine.Random.State _savedGameplayUnity;

        static Unity.Mathematics.Random _visualRand = new Unity.Mathematics.Random(987654321u);
        static System.Random _visualRnd = new System.Random(987654321);
        static Unity.Mathematics.Random _visualOnom = new Unity.Mathematics.Random(987654321u);
        static UnityEngine.Random.State _visualUnity;
        static bool _visualUnityInit;

        public static bool IsApplied => _applied;
        public static int PatchedCount => _patchedCount;
        public static string LastError => _lastError;

        public static uint ReadRandyState()
        {
            if (_fRandyRand == null) return 0u;
            var r = (Unity.Mathematics.Random)_fRandyRand.GetValue(null);
            return r.state;
        }

        public static void ResetVisualRng()
        {
            _isoDepth = 0;
            _visualRand = new Unity.Mathematics.Random(987654321u);
            _visualRnd = new System.Random(987654321);
            _visualOnom = new Unity.Mathematics.Random(987654321u);
            _visualUnityInit = false;
        }

        public static void Apply()
        {
            if (_applied) return;
            _lastError = null;
            _patchedCount = 0;
            try
            {
                if (_harmony == null) _harmony = new Harmony(HarmonyId);
                ResetVisualRng();

                var hIsoPre = new HarmonyMethod(typeof(DeterminismPatcher).GetMethod(nameof(IsoPrefix), BindingFlags.Static | BindingFlags.NonPublic));
                var hIsoFin = new HarmonyMethod(typeof(DeterminismPatcher).GetMethod(nameof(IsoFinalizer), BindingFlags.Static | BindingFlags.NonPublic));

                // 1. Visual/Effect/Audio/UI methods that call Randy/Onomastics conditionally on camera visibility or zoom.
                // True gameplay effects (Cloud, Meteorite, Tornado, Boulder, Santa, Spores, etc.) stay on gameplay Randy!
                var hEffIdPre = new HarmonyMethod(typeof(DeterminismPatcher).GetMethod(nameof(EffectIdPrefix), BindingFlags.Static | BindingFlags.NonPublic));
                var hEffIdFin = new HarmonyMethod(typeof(DeterminismPatcher).GetMethod(nameof(ConditionalIsoFinalizer), BindingFlags.Static | BindingFlags.NonPublic));
                var hEffObjPre = new HarmonyMethod(typeof(DeterminismPatcher).GetMethod(nameof(EffectObjPrefix), BindingFlags.Static | BindingFlags.NonPublic));
                var hEffCtrlPre = new HarmonyMethod(typeof(DeterminismPatcher).GetMethod(nameof(EffectCtrlPrefix), BindingFlags.Static | BindingFlags.NonPublic));

                PatchAllOverloads(typeof(BaseEffect), "prepare", hEffObjPre, hEffIdFin);
                PatchAllOverloads(typeof(EffectsLibrary), "spawn", hEffIdPre, hEffIdFin);
                PatchAllOverloads(typeof(EffectsLibrary), "spawnAt", hEffIdPre, hEffIdFin);
                PatchAllOverloads(typeof(EffectsLibrary), "spawnAtTile", hEffIdPre, hEffIdFin);
                PatchAllOverloads(typeof(EffectsLibrary), "spawnAtTileRandomScale", hEffIdPre, hEffIdFin);
                PatchAllOverloads(typeof(BaseEffectController), "update", hEffCtrlPre, hEffIdFin);

                PatchAllOverloads(typeof(EffectsLibrary), "spawnSlash", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(EffectsLibrary), "spawnExplosionWave", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(EffectsLibrary), "showMoneyEffect", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(EffectsLibrary), "showMetaEventEffect", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(EffectsLibrary), "showMetaEventEffectConversion", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(Actor), "spawnParticle", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(Actor), "spawnSlash", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(Actor), "spawnSlashYell", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(Actor), "doCastAnimation", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(Actor), "updateShake", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(Actor), "getSocializeTopic", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(Actor), "getTopicSpriteTrait", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(Building), "updateShake", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(Building), "initAnimationData", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(BuildingSmokeEffect), "update", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(MusicBox), "playSound", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(MusicBox), "update", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(MusicBoxDebug), "add", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(SoundController), "play", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(GlowParticles), "spawn", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(EffectHearts), "spawnOnTile", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(EffectParticlesCursor), "launch", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(ExplosionsEffects), "UpdateDirty", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(SpriteAnimation), "setRandomFrame", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(QuantumSpriteManager), "updateSystems", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(MapBox), "renderStuff", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(MapBox), "calculateVisibleObjects", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(MapBox), "updateDynamicSprites", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(MapBox), "updateShake", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(MapBox), "startShake", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(ResourceThrowManager), "update", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(WorldTilemap), "update", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(WorldTilemap), "redrawTiles", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(NameplateManager), "update", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(ZoneCalculator), "updateAnimationsAndSelections", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(BattleKeeperManager), "update", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(CursorTooltipHelper), "update", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(Tooltip), "checkClearAll", hIsoPre, hIsoFin);
                PatchAllOverloads(typeof(PlayerControl), "updateControls", hIsoPre, hIsoFin);
                PatchByName("CommunicationTopicLibrary", "getTopicSprite", hIsoPre, hIsoFin);
                PatchByName("UnitTextManager", "Update", hIsoPre, hIsoFin);
                PatchByName("CombatActionLibrary", "showMeleeSlashAttack", hIsoPre, hIsoFin);
                PatchByName("WorldAgesParticles", "updateParticles", hIsoPre, hIsoFin);
                PatchByName("WorldBehaviourActions", "buildingSparks", hIsoPre, hIsoFin);
                PatchByName("ai.behaviours.BehBoatFishing", "spawnFishnet", hIsoPre, hIsoFin);
                PatchByName("ai.behaviours.BehThrowResources", "execute", hIsoPre, hIsoFin);
                PatchByName("ai.behaviours.BehThrowResourceAnimation", "execute", hIsoPre, hIsoFin);
                PatchByName("BehSpawnPlotProgressEffect", "execute", hIsoPre, hIsoFin);
                PatchByName("StatusParticle", "spawnParticle", hIsoPre, hIsoFin);
                PatchByName("ActionLibrary", "shiny", hIsoPre, hIsoFin);
                PatchByName("ActionLibrary", "flamingWeapon", hIsoPre, hIsoFin);
                PatchByName("WorldAgeLibrary", "trySpawnThunder", hIsoPre, hIsoFin);
                PatchByName("WorldAgeManager", "updateEffects", hIsoPre, hIsoFin);

                // 2. Non-minimap WorldBehaviours (waves, sparks, biome sparkles): isolate RNG while keeping waves animated.
                MethodInfo wbUpdate = typeof(WorldBehaviour).GetMethod("update", AnyMember);
                if (wbUpdate != null)
                {
                    var wbPre = new HarmonyMethod(typeof(DeterminismPatcher).GetMethod(nameof(WbPrefix), BindingFlags.Static | BindingFlags.NonPublic));
                    var wbFin = new HarmonyMethod(typeof(DeterminismPatcher).GetMethod(nameof(ConditionalIsoFinalizer), BindingFlags.Static | BindingFlags.NonPublic));
                    _harmony.Patch(wbUpdate, prefix: wbPre, finalizer: wbFin);
                    _patchedCount++;
                }

                // 3. Simulation determinism fixes for camera/wall-clock couplings in vanilla WorldBox:
                // 3a. Poop.update: replace wall-clock Time.frameCount % 30 with deterministic SimFrames % 30.
                PatchSinglePrefix(typeof(Poop), "update", new HarmonyMethod(typeof(DeterminismPatcher).GetMethod(nameof(PoopUpdatePrefix), BindingFlags.Static | BindingFlags.NonPublic)));

                // 3b. Actor.updateDeadAnimation: remove isFullLowRes instant-die & is_visible/move_jump_offset delays.
                PatchSinglePrefix(typeof(Actor), "updateDeadAnimation", new HarmonyMethod(typeof(DeterminismPatcher).GetMethod(nameof(ActorUpdateDeadAnimationPrefix), BindingFlags.Static | BindingFlags.NonPublic)));

                // 3c. Actor.checkIsInLiquid: ignore camera-only walk-hop move_jump_offset.y for non-hovering actors.
                PatchSinglePrefix(typeof(Actor), "checkIsInLiquid", new HarmonyMethod(typeof(DeterminismPatcher).GetMethod(nameof(ActorCheckIsInLiquidPrefix), BindingFlags.Static | BindingFlags.NonPublic)));

                // 3d. StatusLibrary.burningEffect: keep gameplay burn injury/damage on gameplay RNG; isolate only visual fire spark.
                PatchSinglePrefix(typeof(StatusLibrary), "burningEffect", new HarmonyMethod(typeof(DeterminismPatcher).GetMethod(nameof(BurningEffectPrefix), BindingFlags.Static | BindingFlags.NonPublic)));

                // 3e. Actor.startColorEffect: update _last_color_effect_timestamp (used by isUnderDamageCooldown) regardless of is_visible.
                PatchSinglePrefix(typeof(Actor), "startColorEffect", new HarmonyMethod(typeof(DeterminismPatcher).GetMethod(nameof(ActorStartColorEffectPrefix), BindingFlags.Static | BindingFlags.NonPublic)));

                // 3f. Cloud.update: decouple cloud lifespan/killObject from Camera.orthographicSize while preserving zoom visual alpha.
                PatchSinglePrefix(typeof(Cloud), "update", new HarmonyMethod(typeof(DeterminismPatcher).GetMethod(nameof(CloudUpdatePrefix), BindingFlags.Static | BindingFlags.NonPublic)));

                // 3g. ai.ActorTool.applyForceToUnit & CombatActionLibrary.doDodgeAction: substitute deterministic current_position
                //     for render-only cur_transform_position (which only updates on-screen and includes shake/walk-hop offsets).
                Type actorToolType = typeof(MapBox).Assembly.GetType("ai.ActorTool");
                MethodInfo applyForce = actorToolType?.GetMethod("applyForceToUnit", AnyMember);
                if (applyForce != null)
                {
                    var pre = new HarmonyMethod(typeof(DeterminismPatcher).GetMethod(nameof(ApplyForcePrefix), BindingFlags.Static | BindingFlags.NonPublic));
                    var fin = new HarmonyMethod(typeof(DeterminismPatcher).GetMethod(nameof(ApplyForceFinalizer), BindingFlags.Static | BindingFlags.NonPublic));
                    _harmony.Patch(applyForce, prefix: pre, finalizer: fin);
                    _patchedCount++;
                }
                MethodInfo doDodge = typeof(CombatActionLibrary).GetMethod("doDodgeAction", AnyMember);
                if (doDodge != null)
                {
                    var pre = new HarmonyMethod(typeof(DeterminismPatcher).GetMethod(nameof(DoDodgePrefix), BindingFlags.Static | BindingFlags.NonPublic));
                    var fin = new HarmonyMethod(typeof(DeterminismPatcher).GetMethod(nameof(DoDodgeFinalizer), BindingFlags.Static | BindingFlags.NonPublic));
                    _harmony.Patch(doDodge, prefix: pre, finalizer: fin);
                    _patchedCount++;
                }

                // 3h. Actor.isAttackPossible & CombatActionLibrary.doBlockAction: check simulation target_angle.z instead of
                //     render-only current_rotation.z (which freezes non-zero if camera pans away mid-swing).
                PatchSinglePrefix(typeof(Actor), "isAttackPossible", new HarmonyMethod(typeof(DeterminismPatcher).GetMethod(nameof(ActorIsAttackPossiblePrefix), BindingFlags.Static | BindingFlags.NonPublic)));
                MethodInfo doBlock = typeof(CombatActionLibrary).GetMethod("doBlockAction", AnyMember);
                if (doBlock != null)
                {
                    var post = new HarmonyMethod(typeof(DeterminismPatcher).GetMethod(nameof(DoBlockPostfix), BindingFlags.Static | BindingFlags.NonPublic));
                    _harmony.Patch(doBlock, postfix: post);
                    _patchedCount++;
                }

                // 4. Hard pause guards & AutoSave suppression while deterministic replay is active.
                // Camera (MoveCamera), UI (PlayerControl), and rendering (renderStuff) remain 100% live!
                var pauseGuard = new HarmonyMethod(typeof(DeterminismPatcher).GetMethod(nameof(PauseGuardPrefix), BindingFlags.Static | BindingFlags.NonPublic));
                PatchSinglePrefix(typeof(MapBox), "updateSimulation", pauseGuard);
                PatchSinglePrefix(typeof(Randy), "nextSeed", pauseGuard);
                PatchSinglePrefix(typeof(GameStats), "updateStats", pauseGuard);
                PatchSinglePrefix(typeof(DelayedActionsManager), "update", pauseGuard);
                PatchSinglePrefix(typeof(AutoSaveManager), "update", new HarmonyMethod(typeof(DeterminismPatcher).GetMethod(nameof(DeterministicSkipPrefix), BindingFlags.Static | BindingFlags.NonPublic)));

                _applied = true;
            }
            catch (Exception e)
            {
                _lastError = e.GetType().Name + ": " + e.Message;
                Debug.Log("[WorldBoxMcp] DeterminismPatcher.Apply failed: " + e);
            }
        }

        public static void Remove()
        {
            if (!_applied && _harmony == null) return;
            try { _harmony?.UnpatchAll(HarmonyId); } catch (Exception e) { Debug.Log("[WorldBoxMcp] DeterminismPatcher.Remove error: " + e); }
            _applied = false;
            _patchedCount = 0;
            _isoDepth = 0;
        }

        static void PatchByName(string typeName, string methodName, HarmonyMethod pre, HarmonyMethod fin)
        {
            Type t = typeof(MapBox).Assembly.GetType(typeName);
            if (t != null) PatchAllOverloads(t, methodName, pre, fin);
        }

        static void PatchAllOverloads(Type t, string methodName, HarmonyMethod pre, HarmonyMethod fin)
        {
            if (t == null) return;
            foreach (MethodInfo m in t.GetMethods(AnyMember | BindingFlags.DeclaredOnly))
            {
                if (m.Name != methodName || m.IsAbstract || m.ContainsGenericParameters) continue;
                try
                {
                    _harmony.Patch(m, prefix: pre, finalizer: fin);
                    _patchedCount++;
                }
                catch (Exception e)
                {
                    Debug.Log("[WorldBoxMcp] Skip patch " + t.Name + "." + methodName + ": " + e.Message);
                }
            }
        }

        static void PatchSinglePrefix(Type t, string methodName, HarmonyMethod pre)
        {
            MethodInfo m = t?.GetMethod(methodName, AnyMember);
            if (m == null) return;
            _harmony.Patch(m, prefix: pre);
            _patchedCount++;
        }

        static bool PauseGuardPrefix()
        {
            if (DeterminismTools.Enabled && (Config.paused || ScrollWindow.isWindowActive()))
                return false;
            return true;
        }

        static bool DeterministicSkipPrefix()
        {
            return !DeterminismTools.Enabled;
        }

        static bool PoopUpdatePrefix(Poop __instance)
        {
            if (!DeterminismTools.Enabled) return true;
            if ((DeterminismTools.SimFrames % 30L) != 0L) return false;
            var b = _fCompBuilding?.GetValue(__instance) as Building;
            if (b != null)
            {
                var data = _fBldData?.GetValue(b) as BuildingData;
                if (data != null && Date.getYearsSince(data.created_time) >= 1)
                {
                    BuildingActions.tryGrowVegetationRandom(b.current_tile, VegetationType.Plants, false, false, false);
                    _mBldDestroy?.Invoke(b, null);
                }
            }
            return false;
        }

        static bool ActorUpdateDeadAnimationPrefix(Actor __instance, float pElapsed)
        {
            if (!DeterminismTools.Enabled) return true;
            var asset = __instance.asset;
            if (asset != null && asset.special_dead_animation && asset.action_dead_animation != null && asset.action_dead_animation(__instance, __instance.current_tile, pElapsed))
                return false;

            bool drowning = _fActorDrowning != null && (bool)_fActorDrowning.GetValue(__instance);
            if (asset != null && asset.death_animation_angle && !drowning && _fActorTargetAngle != null)
            {
                Vector3 ta = (Vector3)_fActorTargetAngle.GetValue(__instance);
                if (ta.z < 90f)
                {
                    ta.z = Mathf.Lerp(ta.z, 90f, pElapsed * 4f);
                    if (ta.z > 88f) ta.z = 90f;
                    _fActorTargetAngle.SetValue(__instance, ta);
                }
            }

            _mActorChangeJump?.Invoke(__instance, new object[] { -0.05f });
            float posH = _fPosHeight != null ? (float)_fPosHeight.GetValue(__instance) : 0f;
            if (posH > 0f) return false;

            _mActorDeadBlack?.Invoke(__instance, new object[] { pElapsed });
            return false;
        }

        static bool ActorCheckIsInLiquidPrefix(Actor __instance)
        {
            if (!DeterminismTools.Enabled) return true;
            if (_mActorIsHovering != null && (bool)_mActorIsHovering.Invoke(__instance, null))
                return true;
            float posH = _fPosHeight != null ? (float)_fPosHeight.GetValue(__instance) : 0f;
            bool inLiq = __instance.current_tile != null && __instance.current_tile.is_liquid && posH == 0f && __instance.isAlive();
            _fActorInLiquid?.SetValue(__instance, inLiq);
            return false;
        }

        static bool BurningEffectPrefix(BaseSimObject pTarget, WorldTile pTile, ref bool __result)
        {
            if (!DeterminismTools.Enabled) return true;
            var actor = pTarget as Actor;
            if (actor != null && actor.asset.has_skin && Randy.randomBool())
                actor.addInjuryTrait("skin_burns");

            float tDamage = pTarget.getMaxHealthPercent(0.1f);
            var bld = pTarget as Building;
            if (bld != null && _mBldIsRuin != null && (bool)_mBldIsRuin.Invoke(bld, null))
                tDamage = Mathf.Max(tDamage * 0.25f, 1f);
            _mBaseGetHit?.Invoke(pTarget, new object[] { tDamage, true, (AttackType)1, null, true, false, true });

            if (MapBox.isRenderGameplay())
            {
                EnterIsolation();
                try
                {
                    if (Randy.randomChance(0.1f))
                    {
                        var pf = _fParticlesFire?.GetValue(World.world) as GlowParticles;
                        pf?.spawn(pTarget.current_position.x, pTarget.current_position.y, true);
                    }
                }
                finally
                {
                    ExitIsolation();
                }
            }
            __result = true;
            return false;
        }

        static bool ActorStartColorEffectPrefix(Actor __instance)
        {
            if (!DeterminismTools.Enabled || __instance == null) return true;
            if (!__instance.asset.effect_damage) return false;
            bool isVis = _fActorIsVisible != null && (bool)_fActorIsVisible.GetValue(__instance);
            if (!isVis)
            {
                bool underCd = _mActorUnderDmgCd != null && (bool)_mActorUnderDmgCd.Invoke(__instance, null);
                if (!underCd && _fActorLastColorTs != null && World.world != null)
                    _fActorLastColorTs.SetValue(__instance, World.world.getCurSessionTime());
                return false;
            }
            return true;
        }

        static bool CloudUpdatePrefix(Cloud __instance, float pElapsed)
        {
            if (!DeterminismTools.Enabled || __instance == null || __instance.asset == null) return true;
            float alive = (float)_fCloudAlive.GetValue(__instance) + pElapsed;
            _fCloudAlive.SetValue(__instance, alive);
            float fadeMul = Config.time_scale_asset.sonic ? 0.05f : 0.2f;
            _fCloudFadeMul.SetValue(__instance, fadeMul);

            if (!Config.paused && !ScrollWindow.isWindowActive())
            {
                float speed = (float)_fCloudSpeed.GetValue(__instance);
                __instance.transform.Translate(speed * pElapsed, 0f, 0f);

                if (__instance.asset.cloud_action_1 != null)
                {
                    float t1 = (float)_fCloudTimer1.GetValue(__instance);
                    if (t1 > 0f)
                        _fCloudTimer1.SetValue(__instance, t1 - pElapsed);
                    else
                    {
                        _fCloudTimer1.SetValue(__instance, __instance.asset.interval_action_1);
                        __instance.asset.cloud_action_1(__instance);
                    }
                }
                if (__instance.asset.cloud_action_2 != null)
                {
                    float t2 = (float)_fCloudTimer2.GetValue(__instance);
                    if (t2 > 0f)
                        _fCloudTimer2.SetValue(__instance, t2 - pElapsed);
                    else
                    {
                        _fCloudTimer2.SetValue(__instance, __instance.asset.interval_action_2);
                        __instance.asset.cloud_action_2(__instance);
                    }
                }
            }

            float lifespan = (float)_fCloudLifespan.GetValue(__instance);
            if (__instance.transform.localPosition.x > (float)MapBox.width || (lifespan > 0f && alive > lifespan))
                _mEffStartToDie?.Invoke(__instance, null);

            float maxAlpha = __instance.asset.max_alpha;
            int state = (int)_fEffState.GetValue(__instance);
            float alpha = (float)_fEffAlpha.GetValue(__instance);
            if (state == 1)
            {
                if (alpha < maxAlpha)
                {
                    alpha += pElapsed * fadeMul;
                    if (alpha >= maxAlpha) alpha = maxAlpha;
                }
                else if (alpha > maxAlpha)
                {
                    alpha -= pElapsed * fadeMul;
                    if (alpha <= maxAlpha) alpha = maxAlpha;
                }
                _fEffAlpha.SetValue(__instance, alpha);
            }
            else if (state == 2 && alpha > 0f)
            {
                alpha -= pElapsed * fadeMul;
                if (alpha <= 0f)
                {
                    _fEffAlpha.SetValue(__instance, 0f);
                    var ctrl = _fEffectCtrl?.GetValue(__instance) as BaseEffectController;
                    _mCtrlKillObj?.Invoke(ctrl, new object[] { __instance });
                    return false;
                }
                _fEffAlpha.SetValue(__instance, alpha);
            }

            float visScale = 1f;
            Camera cam = Camera.main;
            if (cam != null)
            {
                float ortho = cam.orthographicSize;
                if (ortho > 0f && ortho < 100f)
                    visScale = Mathf.Clamp01(ortho / 100f);
            }
            _mEffSetAlpha?.Invoke(__instance, new object[] { alpha * visScale });
            return false;
        }

        static void ApplyForcePrefix(BaseSimObject pTargetToCheck, out Vector3 __state)
        {
            __state = Vector3.zero;
            if (!DeterminismTools.Enabled || pTargetToCheck == null || _fCurTransformPos == null) return;
            __state = (Vector3)_fCurTransformPos.GetValue(pTargetToCheck);
            Vector2 cp = pTargetToCheck.current_position;
            _fCurTransformPos.SetValue(pTargetToCheck, new Vector3(cp.x, cp.y, 0f));
        }

        static Exception ApplyForceFinalizer(BaseSimObject pTargetToCheck, Vector3 __state, Exception __exception)
        {
            if (DeterminismTools.Enabled && pTargetToCheck != null && _fCurTransformPos != null)
                _fCurTransformPos.SetValue(pTargetToCheck, __state);
            return __exception;
        }

        static void DoDodgePrefix(Actor pActor, out Vector3 __state)
        {
            __state = Vector3.zero;
            if (!DeterminismTools.Enabled || pActor == null || _fCurTransformPos == null) return;
            __state = (Vector3)_fCurTransformPos.GetValue(pActor);
            Vector2 cp = pActor.current_position;
            _fCurTransformPos.SetValue(pActor, new Vector3(cp.x, cp.y, 0f));
        }

        static Exception DoDodgeFinalizer(Actor pActor, Vector3 __state, Exception __exception)
        {
            if (DeterminismTools.Enabled && pActor != null && _fCurTransformPos != null)
                _fCurTransformPos.SetValue(pActor, __state);
            return __exception;
        }

        static bool ActorIsAttackPossiblePrefix(Actor __instance, ref bool __result)
        {
            if (!DeterminismTools.Enabled || __instance == null) return true;
            bool ready = _mActorIsAttackReady != null && (bool)_mActorIsAttackReady.Invoke(__instance, null);
            if (!ready)
            {
                __result = false;
                return false;
            }
            Vector3 ta = _fActorTargetAngle != null ? (Vector3)_fActorTargetAngle.GetValue(__instance) : Vector3.zero;
            __result = ta.z == 0f;
            return false;
        }

        static void DoBlockPostfix(Actor pActor, AttackData pData)
        {
            if (!DeterminismTools.Enabled || pActor == null || _mActorPunchAnim == null) return;
            bool isVis = _fActorIsVisible != null && (bool)_fActorIsVisible.GetValue(pActor);
            if (!isVis)
            {
                Vector3 hit = pData.hit_position;
                _mActorPunchAnim.Invoke(pActor, new object[] { hit, false, false, -40f });
            }
        }

        static bool IsGameplayEffectId(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            return id == "fx_cloud"
                || id == "fx_meteorite"
                || id == "fx_tornado"
                || id == "fx_boulder"
                || id == "fx_boulder_charge"
                || id == "fx_santa"
                || id == "fx_antimatter_effect"
                || id == "fx_infinity_coin"
                || id == "fx_spores";
        }

        static bool IsVisualOnlyEffect(EffectAsset asset)
        {
            return asset == null || !IsGameplayEffectId(asset.id);
        }

        static void EffectIdPrefix(string __0, out bool __state)
        {
            __state = false;
            if (!DeterminismTools.Enabled) return;
            EffectAsset asset = !string.IsNullOrEmpty(__0) ? AssetManager.effects_library?.get(__0) : null;
            if (IsVisualOnlyEffect(asset))
            {
                EnterIsolation();
                __state = true;
            }
        }

        static void EffectObjPrefix(BaseEffect __instance, out bool __state)
        {
            __state = false;
            if (!DeterminismTools.Enabled || __instance == null) return;
            var ctrl = _fEffectCtrl?.GetValue(__instance) as BaseEffectController;
            if (IsVisualOnlyEffect(ctrl?.asset))
            {
                EnterIsolation();
                __state = true;
            }
        }

        static void EffectCtrlPrefix(BaseEffectController __instance, out bool __state)
        {
            __state = false;
            if (!DeterminismTools.Enabled || __instance == null) return;
            if (IsVisualOnlyEffect(__instance.asset))
            {
                EnterIsolation();
                __state = true;
            }
        }

        static void WbPrefix(WorldBehaviour __instance, out bool __state)
        {
            __state = false;
            if (!DeterminismTools.Enabled || _fWbAsset == null) return;
            var asset = _fWbAsset.GetValue(__instance) as WorldBehaviourAsset;
            if (asset != null && !asset.enabled_on_minimap)
            {
                EnterIsolation();
                __state = true;
            }
        }

        static Exception ConditionalIsoFinalizer(bool __state, Exception __exception)
        {
            if (__state) ExitIsolation();
            return __exception;
        }

        static void EnterIsolation()
        {
            if (_isoDepth == 0)
            {
                _savedGameplayRand = (Unity.Mathematics.Random)_fRandyRand.GetValue(null);
                _savedGameplayRnd = (System.Random)_fRandyRnd.GetValue(null);
                if (_fOnomRand != null) _savedGameplayOnom = (Unity.Mathematics.Random)_fOnomRand.GetValue(null);
                _savedGameplayUnity = UnityEngine.Random.state;

                _fRandyRand.SetValue(null, _visualRand);
                _fRandyRnd.SetValue(null, _visualRnd);
                if (_fOnomRand != null) _fOnomRand.SetValue(null, _visualOnom);
                if (!_visualUnityInit)
                {
                    UnityEngine.Random.InitState(987654321);
                    _visualUnity = UnityEngine.Random.state;
                    _visualUnityInit = true;
                }
                else
                {
                    UnityEngine.Random.state = _visualUnity;
                }
            }
            _isoDepth++;
        }

        static void ExitIsolation()
        {
            if (_isoDepth <= 0) return;
            _isoDepth--;
            if (_isoDepth == 0)
            {
                _visualRand = (Unity.Mathematics.Random)_fRandyRand.GetValue(null);
                if (_fOnomRand != null) _visualOnom = (Unity.Mathematics.Random)_fOnomRand.GetValue(null);
                _visualUnity = UnityEngine.Random.state;

                _fRandyRand.SetValue(null, _savedGameplayRand);
                _fRandyRnd.SetValue(null, _savedGameplayRnd);
                if (_fOnomRand != null) _fOnomRand.SetValue(null, _savedGameplayOnom);
                UnityEngine.Random.state = _savedGameplayUnity;
            }
        }

        static void IsoPrefix()
        {
            if (!DeterminismTools.Enabled) return;
            EnterIsolation();
        }

        static Exception IsoFinalizer(Exception __exception)
        {
            if (DeterminismTools.Enabled) ExitIsolation();
            return __exception;
        }
    }
}
