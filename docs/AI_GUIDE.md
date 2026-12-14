# Guide for AI models

How to use the WorldBox MCP tools effectively. Every tool carries its own description and parameter schema over MCP (complete reference in [`worldbox://tools`](TOOLS.md)), and this guide is also served over MCP as the `worldbox://guide` resource. This document covers what individual tool descriptions cannot: workflow order, coordinate systems, filming recipes, real input patterns, and common traps.

## The basics

- **Start** with `launch_game` (starts the game if needed, waits for a loaded world), then `status`.
- **Never guess an id.** Powers, creatures, traits, items, world laws, speeds and windows all come from the running game: `list_powers`, `list_libraries`, `list_assets library=...`, `get_asset`. Game updates and other mods add entries by themselves.
- **Coordinates are map tiles.** `x=0` is the left edge, `y=0` is the BOTTOM edge, y grows upward. `world_summary` gives the map size. Pixel positions (`px`, `py` in `ui_elements`, `screen_point`, `click_px`) count from the top-left of the game picture.
- **Unknown option names are refused** with the list of valid ones. Read the error and retry.
- **Slow calls answer when the work is done** (world generation, loading, smooth camera moves, `run`). Do not poll.
- **The world is usually paused** after a tool finishes a timed job. Unpause with `pause paused=false` or use `run`.

## Look before you film

| To learn | Use |
|---|---|
| What the world holds | `world_summary`, `list_kingdoms`, `list_cities`, `list_wars`, `statistics` |
| Where things are | `map_grid`, `minimap`, `tile_info`, `find_units`, `find_buildings`, `area_snapshot` |
| What just happened | `recent_events`, `find_action` |
| What the screen shows | `screenshot` (a JPEG file; look at it), `camera_get`, `get_window` |
| One unit, in detail | `get_unit`, `get_dna`, `inspect` |

Take a `screenshot` before recording. It is the cheapest way to catch a wrong camera spot, an open window or a hidden interface.

## Changing the world

- New world: `list_world_options`, then `generate_world` (template `empty` is a blank map). `paint_terrain` and `list_tiles` shape the land.
- God powers: `use_power` at a tile, along a line (`x2`, `y2`) or over a circle (`radius`). `duration` spreads a line or area over time so it draws on camera. `toggle_power` is for the on/off ones, `set_brush` for brush size.
- Creatures: `spawn_unit` for any species; `edit_unit` for traits, stats, statuses, names; `set_gene` for DNA; `edit_items` and `edit_item` for equipment.
- Civilisations: `list_meta` and `edit_meta` (kingdoms, cities, cultures, religions, clans, alliances, wars and more), `diplomacy`, `start_plot`, `set_world_law`, `set_age`, `trigger_disaster`.
- Anything without its own tool: `get_fields` and `set_field` read and write the game's own data on an object.
- Time: `set_speed` (built-in ids `slow_mo`..`x40`, custom shorthands like `x100`–`x2000`, or explicit `multiplier` & `ticks`), `pause`, `run months=...` or `run seconds=...`. Use high custom speeds (`x100`–`x500`) to fast-forward centuries during setup; return to `x1`–`x5` before filming.
- Keep work safe: `save_world name=...` writes to this server's own folder; `load_world` brings it back. Player save slots are written only when `slot` is given.

## Filming

1. **Set the scene first.** World, camera start (`camera_set`, `camera_goto`, `camera_follow`), window (`set_window`), interface (`ui_set visible=true|false`), speed. The recording holds only what happens during it.
2. **Pick the picture size with `set_window`.** The video is exactly the size of the game picture. `width=1080 height=1920` gives a 1080x1920 file, `shape=vertical|square|wide` fills the screen height, `fullscreen=true` records the whole display. The window cannot be larger than the screen or smaller than about 720x480; the answer then carries the size it got and a `note`.
3. **Record with `run_shot`.** One call: it brings the game to the front, records, plays a timeline of tool calls on exact seconds, stops, and returns the MP4 path.

```json
{
  "name": "meteor_strike",
  "duration": 8,
  "steps": [
    { "at": 0, "tool": "pause", "args": { "paused": false } },
    { "at": 0, "tool": "camera_set", "args": { "x": 120, "y": 90, "zoom": 40, "duration": 3 } },
    { "at": 3.5, "tool": "use_power", "args": { "id": "meteorite", "x": 120, "y": 90 } }
  ]
}
```

- Put `pause paused=false` at second 0 or the world stands still.
- A step that takes time (a camera move with `duration`) runs alongside the later steps; give later steps their own `at`.
- Camera speed is yours to choose: `duration=0` cuts, a small value whips, a large one drifts.
- `constant_fps=60` rewrites the file with even frame spacing for editing software (needs ffmpeg).
- For free-form recording use `record_start` and `record_stop` and make calls in between. Step timing is then only as exact as your calls.
- Videos land in `out/` (or `WORLDBOX_MCP_OUT`). `screenshot` and `minimap` are returned directly as inline images (and cached in Unity's temporary directory).
- **Multi-angle deterministic replays:** Enable `set_deterministic enabled=true seed=42 fps=60` before `load_world`, scout exact frame windows with `step_frames`, then reload the same checkpoint to film identical action from multiple camera angles (wide map, close-up melee, hero follow). See [`DETERMINISM.md`](DETERMINISM.md) for architecture and details.

## Showing the hand at work

The game reads the real mouse for some things, and a visible cursor makes a video feel played. `real_input` (or the `input` list of `run_shot`) moves the real cursor and presses real buttons and keys.

- **Needed for:** `magnet`, `bowling_ball`, `finger_flick`, Crabzilla and possessed units. These ignore `use_power`.
- **Nice for:** clicking a power onto the map, clicking a unit to open its page, clicking through the interface. Add `cursor=true` to the shot so the pointer is in the video.
- **On the map** steps aim at tiles (`move`, `click`, `drag`), which must be on screen: set the camera first, check with `screen_point`.
- **On the interface** call `ui_elements` to get ids, then use `click_ui` and `move_ui`. Off-view toolbar buttons are scrolled into view by themselves. Entries with `locked=true` are not unlocked for this player; clicking them does nothing.
- Possession: `possess`, then keys `w a s d` move, `space` jumps, `shift` dashes, the left button attacks, the right kicks; `possess_stop` ends it.
- Nobody may use the computer while real input runs. The tool refuses unless the game is in front, and always lets go of held buttons and keys.

Direct tools and real input reach the same result. Use direct tools to prepare and real input when the act itself should be seen.

## Traps

- `use_power` on a mouse-only power returns a message naming `real_input`; follow it.
- A window left open covers the map in the video. `close_windows` before a shot unless the window is the subject.
- Hidden interface stays hidden until `ui_set visible=true`.
- `world_law_cursed_world` cannot be switched back off (a rule of the game).
- Finished wars stay in `list_wars` with `ended=true`.
- Night ages make shots dark; check `get_age`.
- Autosave is held off while the server is in use; `set_autosave on=true` allows it.
- Steam achievements can unlock from what happens in the world.

## Leave things as you found them

`session_changes` shows what differs from the player's own settings; `restore_settings` puts them back (settings, window, rain selections, and turns off deterministic mode if enabled). `quit_game` restores first. Do this at the end of a session.

## Hard limits

- The premium purchase is never touched: store windows are refused and the debug switches `DisablePremium` and `TestAds` are off limits. A tool that meets a premium gate reports it and stops.
- macOS only. Recording needs the Screen & System Audio Recording permission, `real_input` needs Accessibility, both for the app that runs the server.
- After a game update, call `compatibility`. A game internal that moved disables only the tools that depend on it, and the error names it.
