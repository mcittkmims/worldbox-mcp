# Deterministic Multi-Angle Replay (`WorldBox 0.51.2`)

This document describes the runtime determinism architecture implemented in `mod/DeterminismPatcher.cs` and `mod/DeterminismTools.cs`, exposed via the MCP tools `set_deterministic` and `step_frames` (see [`TOOLS.md`](TOOLS.md)).

## Design Goals

- **100% bit-exact simulation replay** across independent `load_world` reloads, arbitrary wall-clock pause durations, and completely different camera angles/zooms (from true minimap `zoom=90` to close-up `zoom=11` with mid-combat pans).
- **Non-destructive binary policy:** Steam's original `Assembly-CSharp.dll` is never modified. All runtime hooks are applied in-memory via **`Lib.Harmony 2.2.2`** embedded inside `WorldBoxMcp.dll` and cleanly unpatched (`harmony_patched: 0`) when `set_deterministic(enabled=False)` is called.
- **Full visual fidelity:** Sword slashes, blood/hit particles, fire flames, floating clouds, water ripples/waves, and death fade-to-black animations continue rendering visibly on screen.

---

## Architecture Overview

### 1. Fixed Timestep, Single-Threaded Execution & Pause Guards (`DeterminismTools.cs` + `DeterminismPatcher.cs`)

When `set_deterministic(enabled=True, seed=..., fps=60)` is active:
- **Fixed frame step:** Pins `Time.captureFramerate = fps` so Unity advances `Time.deltaTime` by an exact `1 / fps` per rendered frame regardless of host CPU/GPU speed or screen recording overhead.
- **Single-threaded simulation:** Sets `MapBox.parallel_options.MaxDegreeOfParallelism = 1` and disables `DebugOption.ParallelJobsUpdater` and `DebugOption.ParallelChunks` (plus `AutoSaveManager`) so `Parallel.For` execution order never varies across CPU cores.
- **Pause isolation:** Hard-guards `MapBox.updateSimulation`, `Randy.nextSeed`, `GameStats.updateStats`, and `DelayedActionsManager.update` while paused so lingering on a paused checkpoint for 1 second vs. 10 seconds advances zero simulation state or RNG calls.
- **Exact stepping (`step_frames`):** Unpauses for an exact integer count of `Update()` ticks (`DeterminismTools.SimFrames`), increments deterministic frame counters, and re-pauses cleanly on the exact target frame.

### 2. Reload & Static-State Hygiene (`SmoothLoader` Hook)

Reloading the same save file inside a live Unity process normally leaks pooled objects, hash counters, and in-place-shuffled static lists from the prior run. Before every `load_world` finishes, `DeterminismPatcher`:
- Resets `BaseSystemManager._latest_hash = 1` (ensuring identical `HashSet<T>` / `Dictionary<K,V>` iteration order across reloads).
- Clears `_dead_objects`, `_batches_free`, `islands_calculator._island_pool`, `RegionLinkHashes._pool`, `AStarFinder._last_global_region_id`, `StackEffects`, `DropManager`, `ResourceThrowManager`, and `WorldBehaviourActions` (`clearGrinReaper` / `clearFarmDecay`).
- Canonically sorts static `AssetManager` lists that vanilla code shuffles in place (`items.equipment_by_subtypes`, `communication_topic_library.list`).
- Reseeds `Randy`, `OnomasticsLibrary._rand`, and `UnityEngine.Random` deterministically from the configured `seed`.

### 3. Visual, Audio & UI RNG Isolation (`_visualRand`)

Vanilla WorldBox shares global RNG streams (`Randy.rand`, `Randy.rnd`, `OnomasticsLibrary._rand`, `UnityEngine.Random`) between gameplay logic and camera-culled visuals/audio/UI. Moving or zooming the camera changes how many sprites/particles are visible, shifting every subsequent gameplay roll.

While deterministic mode is active, `DeterminismPatcher` routes camera/visibility/UI/audio callers onto a dedicated isolated visual RNG stream (`_visualRand`):
- Camera/visibility-gated visual effects, sound effects, `WorldTilemap`, `NameplateManager`, `Tooltip`, `PlayerControl`, `BehThrowResources`, `BehThrowResourceAnimation`, `BehBoatFishing`, and `CommunicationTopicLibrary.getTopicSprite`.
- `CursorTooltipHelper` (which lazily calls `NameGenerator.generateName` on hover).
- Non-minimap `WorldBehaviour`s (`!enabled_on_minimap`).
- **Gameplay Effect Whitelist:** True gameplay `BaseEffect`s (`fx_cloud`, `fx_meteorite`, `fx_tornado`, `fx_boulder`, `fx_boulder_charge`, `fx_santa`, `fx_antimatter_effect`, `fx_infinity_coin`, `fx_spores`) are explicitly kept on gameplay RNG so weather/disasters/spores stay 100% deterministic.

### 4. Vanilla WorldBox `0.51.2` Camera & Wall-Clock Simulation Bugs Patched

Through IL inspection and frame-by-frame trace diffing across multi-angle war replays, **8 vanilla gameplay-vs-camera coupling bugs** were identified and patched purely in-memory while deterministic mode is enabled:

| # | Vanilla Method | Root Cause of Camera/Wall-Clock Drift | Runtime Harmony Fix |
|---|---|---|---|
| 1 | `Poop.update` | Used wall-clock `Time.frameCount % 30` instead of simulation frames. | Replaced with `DeterminismTools.SimFrames % 30`. |
| 2 | `Actor.updateDeadAnimation` | Instant-died on `QualityChanger.isFullLowRes()` (minimap) and delayed death completion based on `is_visible` / `move_jump_offset`. | Standardized death timer independent of zoom/visibility while preserving fall-over and fade-to-black visuals. |
| 3 | `Actor.checkIsInLiquid` | Checked camera-only walk-hop `move_jump_offset.y`, making on-screen units swim faster than off-screen units. | Ignored `move_jump_offset.y` for non-hovering actors during liquid checks. |
| 4 | `StatusLibrary.burningEffect` | Camera-gated fire spark particle shared the same RNG scope as burn damage & `skin_burns` injury rolls. | Kept burn damage & `skin_burns` on gameplay RNG; isolated only the fire spark particle to `_visualRand`. |
| 5 | `Actor.startColorEffect` | Skipped updating `_last_color_effect_timestamp` when `!is_visible`; `Actor.isUnderDamageCooldown()` reads that timestamp, causing off-screen units to drown/take lava damage faster. | Always updates `_last_color_effect_timestamp` regardless of visibility. |
| 6 | `Cloud.update` | Tied cloud lifespan / `killObject()` directly to `Camera.orthographicSize`. | Decoupled cloud lifespan from camera zoom while keeping zoom-based opacity via `setAlpha(...)`. |
| 7 | `ai.ActorTool.applyForceToUnit` & `CombatActionLibrary.doDodgeAction` | Computed knockback/dodge vectors using render-only `cur_transform_position` (which only updates on-screen and includes walk-hop/shake offsets). | Temporarily substitutes simulation `current_position` during calculation. |
| 8 | `Actor.isAttackPossible` & `CombatActionLibrary.doBlockAction` | Checked render-only `current_rotation.z == 0f` (which could freeze non-zero off-screen mid-swing!) and skipped `punchTargetAnimation(-40f)` when off-screen. | Checks simulation `target_angle.z == 0f` and applies block cooldown consistently off-screen. |

---

## Empirical Verification (`WorldBox 0.51.2`)

Tested on a chaotic live bridge war checkpoint (`ep3_cp_war_start`, `x5` speed, `10` elite Immortals vs. `171` short-lived humans, `600` frames = `3,000` simulation ticks, `1,197` total deaths / `55` weapon deaths, `1,797` buildings):

- **5-Angle Multi-Camera Matrix (`600` frames each):**
  - `zoom=90` (true minimap, `isRenderMiniMap() == true`)
  - `zoom=58` (wide tactical view, pauses `1.0s / 0.5s` vs. `2.5s / 1.5s`)
  - `zoom=35` (mid gameplay view)
  - `zoom=11` close-up at `(64, 60)` with a live mid-war pan to `(50, 85, zoom=18)`
  - **Result:** **5/5 passes 100% bit-exact (`600/600` frames, `0` diffs)** across every unit's `(id, x, y, hp, kills, age, level)`, building count, RNG seed, `world_time`, `session_game_time`, and death counters.
- **Production Unpatch Verification:** `set_deterministic(enabled=False)` verified `enabled: false`, `harmony_patched: 0`, `harmony_error: null`, `parallel_jobs: true`, `parallel_chunks: true`, `capture_framerate: 0`.

## Notes for Tool Users

- Enable `set_deterministic(enabled=True, seed=42, fps=60)` **before** calling `load_world` on your checkpoint so reload hooks run cleanly.
- Toggling `DebugConfig` parallel flags on `set_deterministic(enabled=True)` can briefly trigger WorldBox's `"Experimental mode is enabled"` toast (~3s). Wait ~3.5s (or settle deterministic mode once before your recording passes) so the toast clears before `run_shot`.
- Always call `set_deterministic(enabled=False)` when ending a session to unpatch all `81` Harmony hooks and restore normal multithreaded performance.
