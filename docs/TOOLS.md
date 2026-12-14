# Tool reference

Every tool the server offers, generated from the running game by `scripts/gen_tool_docs.mjs` (game version 0.51.2, 99 tools). The same names, descriptions and options reach an AI client through MCP by themselves; this page is for reading. Start with [AI_GUIDE.md](AI_GUIDE.md).

[`launch_game`](#launch_game) · [`record`](#record) · [`record_start`](#record_start) · [`record_stop`](#record_stop) · [`focus_game`](#focus_game) · [`real_input`](#real_input) · [`run_shot`](#run_shot) · [`status`](#status) · [`compatibility`](#compatibility) · [`wait_ready`](#wait_ready) · [`list_libraries`](#list_libraries) · [`list_assets`](#list_assets) · [`get_asset`](#get_asset) · [`pause`](#pause) · [`set_speed`](#set_speed) · [`run`](#run) · [`camera_get`](#camera_get) · [`camera_set`](#camera_set) · [`ui_set`](#ui_set) · [`close_windows`](#close_windows) · [`screenshot`](#screenshot) · [`list_powers`](#list_powers) · [`use_power`](#use_power) · [`toggle_power`](#toggle_power) · [`set_map_mode`](#set_map_mode) · [`set_brush`](#set_brush) · [`find_units`](#find_units) · [`spawn_unit`](#spawn_unit) · [`camera_follow`](#camera_follow) · [`world_summary`](#world_summary) · [`map_grid`](#map_grid) · [`tile_info`](#tile_info) · [`minimap`](#minimap) · [`list_kingdoms`](#list_kingdoms) · [`list_cities`](#list_cities) · [`list_wars`](#list_wars) · [`get_unit`](#get_unit) · [`recent_events`](#recent_events) · [`find_action`](#find_action) · [`area_snapshot`](#area_snapshot) · [`statistics`](#statistics) · [`list_world_options`](#list_world_options) · [`generate_world`](#generate_world) · [`list_tiles`](#list_tiles) · [`paint_terrain`](#paint_terrain) · [`edit_unit`](#edit_unit) · [`list_meta`](#list_meta) · [`edit_meta`](#edit_meta) · [`get_dna`](#get_dna) · [`set_gene`](#set_gene) · [`set_trait_rain`](#set_trait_rain) · [`list_world_laws`](#list_world_laws) · [`set_world_law`](#set_world_law) · [`get_age`](#get_age) · [`set_age`](#set_age) · [`list_saves`](#list_saves) · [`save_world`](#save_world) · [`load_world`](#load_world) · [`delete_save`](#delete_save) · [`list_settings`](#list_settings) · [`set_setting`](#set_setting) · [`list_windows`](#list_windows) · [`open_window`](#open_window) · [`window_nav`](#window_nav) · [`diplomacy`](#diplomacy) · [`inspect`](#inspect) · [`list_disasters`](#list_disasters) · [`trigger_disaster`](#trigger_disaster) · [`start_plot`](#start_plot) · [`cancel_plot`](#cancel_plot) · [`edit_items`](#edit_items) · [`find_buildings`](#find_buildings) · [`edit_building`](#edit_building) · [`edit_item`](#edit_item) · [`set_equipment_rain`](#set_equipment_rain) · [`customize`](#customize) · [`name_style`](#name_style) · [`edit_world`](#edit_world) · [`camera_goto`](#camera_goto) · [`get_fields`](#get_fields) · [`set_field`](#set_field) · [`run_timeline`](#run_timeline) · [`frame_stats`](#frame_stats) · [`get_window`](#get_window) · [`set_window`](#set_window) · [`select_power`](#select_power) · [`screen_point`](#screen_point) · [`possess`](#possess) · [`possess_stop`](#possess_stop) · [`possess_status`](#possess_status) · [`session_changes`](#session_changes) · [`set_autosave`](#set_autosave) · [`restore_settings`](#restore_settings) · [`ui_elements`](#ui_elements) · [`set_deterministic`](#set_deterministic) · [`step_frames`](#step_frames) · [`debug_list`](#debug_list) · [`debug_set`](#debug_set) · [`quit_game`](#quit_game)

## launch_game

Start WorldBox through Steam and wait until the mod answers and a world is loaded. Does nothing if it is already running.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `timeout` | number |  | Seconds to wait (default 180). |

## record

Record the game window with its sound to an MP4 for a fixed number of seconds. For smooth video the game must be the frontmost app.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `seconds` | number | yes | Length of the recording. |
| `name` | string |  | File name without extension (default: a timestamp). |

## record_start

Start recording the game window with its sound. Returns once recording has really begun. Stop it with record_stop. For smooth video keep the game frontmost (focus_game).

| Option | Type | Required | Meaning |
|---|---|---|---|
| `name` | string |  | File name without extension (default: a timestamp). |
| `cursor` | boolean |  | Show the mouse cursor in the video (default false). |
| `max_seconds` | number |  | Safety limit; the recording stops by itself after this long (default 600). |

## record_stop

Stop the recording started with record_start and return the finished MP4 file.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `constant_fps` | number |  | Rewrite the video with evenly spaced frames at this rate (for example 60). Needs ffmpeg. |

## focus_game

Bring the WorldBox window to the front. Needed for smooth recording: in the background the game drops to about 18 frames per second.

No options.

## real_input

Send real mouse and keyboard input to the game, for the things that only react to the real mouse: magnet, bowling_ball, finger_flick, Crabzilla and possessed units. The game is brought to the front and the real cursor moves, so nobody should be using the computer meanwhile. Positions are map tiles and must be on screen (set the camera first). Steps run in order. Recipes: magnet = power 'magnet' + [{"drag":[[x1,y1],[x2,y2]],"seconds":2}] (picks units up at the start, carries them, drops them at the end; a fast drag throws them). bowling_ball = power 'bowling_ball' + a drag: press where the ball starts and pull back like a slingshot; it rolls the opposite way. finger_flick = power 'finger_flick' + [{"click":[x,y]}] next to a unit. Crabzilla = use_power id=crabzilla, then keys w a s d walk, the mouse aims the claws, hold the left button for the beam. Possession = possess, then w a s d, mouse to aim, left button attacks, right button kicks. It is also the way to show the hand at work in a video: any ordinary power can be clicked into place (power + a move to the spot + a click there), and power 'inspect' + a click on a unit opens that unit's page (pause first so the unit stays put). In run_shot pass cursor=true so the pointer is in the video.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `steps` | array | yes | Each step is one of: {"move":[x,y],"seconds":0.5} glide the cursor to a tile; {"click":[x,y]} left click (add "button":"right" for right); {"drag":[[x,y],[x,y],...],"seconds":2} press at the first tile, pass through the rest, release; {"press":"left"} / {"release":"left"} hold or let go of a button; {"key":"w","seconds":1} hold a key for a time; {"key_down":"w"} / {"key_up":"w"}; {"wait":0.5}. For the interface instead of the map: {"click_ui":"id"} and {"move_ui":"id"} aim at a button, tab or trait icon by its id from ui_elements (for example a power button on the toolbar, or a trait in an open editor); {"click_px":[px,py]} and {"move_px":[px,py]} aim at a pixel of the game picture. {"scroll":-200} turns the mouse wheel at the cursor (pixels; negative is down, "scroll_x" for sideways) and {"drag_px":[[px,py],[px,py]]} drags across the picture, for lists and toolbars with parts out of view. Keys: letters, digits, space, shift, control, alt, escape, enter, tab, up, down, left, right. |
| `power` | string |  | Toolbar power to select first (for example magnet). It is unselected again afterwards. |
| `brush` | string |  | Brush to use with the power (sets the game's current brush). |

## run_shot

Record one video shot: brings the game to the front, starts recording, runs a timed sequence of tool calls inside the game (camera moves, powers, speed changes, each on its exact second), then stops and returns the MP4 plus what each step did. Set the scene up first (world, camera start, UI, window shape); the shot records only what happens during it.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `steps` | array | yes | Timed steps: {"at": seconds from the start of the video, "tool": tool name, "args": {...}}. Put {"at":0,"tool":"pause","args":{"paused":false}} first if the world should run. |
| `duration` | number | yes | Length of the video in seconds. |
| `name` | string |  | File name without extension (default: a timestamp). |
| `cursor` | boolean |  | Show the mouse cursor in the video (default false). |
| `pause_after` | boolean |  | Pause the world when the shot ends (default true). |
| `constant_fps` | number |  | Rewrite the video with evenly spaced frames at this rate (for example 60). The capture has slightly uneven frame timing, which TikTok and most players accept but some editing software handles badly. Needs ffmpeg. |
| `input` | array |  | Real mouse and keyboard input during the shot: [{"at": seconds, "steps": [...], "power": ..., "brush": ...}], each entry like a real_input call, started at its second. Entries must not overlap in time. |

## status

Game and world state: version, whether a world is ready, pause, speed, date, counts, open window.

No options.

## compatibility

Which game internals the mod found or is missing on this game version. The simulate options are for testing how the mod behaves after a game update.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `simulate_missing` | string |  | Testing: pretend this internal (as written in 'resolved', e.g. PlayerControl.clickedFinal) does not exist. |
| `simulate_version` | string |  | Testing: pretend the game reports this version. |
| `clear_simulation` | boolean |  | Testing: stop pretending. |

## wait_ready

Wait until the world has finished loading or generating.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `timeout` | number |  | Seconds to wait (default 120). |

## list_libraries

List every content library the game has (powers, creatures, traits, laws, ...), discovered at runtime.

No options.

## list_assets

List the ids in one content library, e.g. library='powers'. Use 'contains' to filter.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `library` | string | yes | Library name from list_libraries. |
| `contains` | string |  | Only ids containing this text. |
| `limit` | integer |  | Max ids to return (default 200). |
| `offset` | integer |  | Skip this many ids. |

## get_asset

Show the simple fields (text, numbers, flags) of one entry in a content library.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `library` | string | yes | Library name from list_libraries. |
| `id` | string | yes | Entry id. |

## pause

Pause or resume the simulation.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `paused` | boolean | yes | true to pause, false to resume. |

## set_speed

Set the game speed. Pass a built-in id from list_assets library='time_scales' (slow_mo, x1 ... x40), a custom shorthand like x100 or x500 (up to x2000), or explicit multiplier/ticks values. Raising ticks keeps unit AI clean while fast-forwarding centuries.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `id` | string |  | Built-in speed id (e.g. x5, x40) or custom shorthand like x100, x500 (0.1 to 2000). |
| `multiplier` | number |  | Custom per-tick time multiplier (0.1 to 100; vanilla x40 uses 20). |
| `ticks` | integer |  | Custom simulation ticks per frame (1 to 200; vanilla x40 uses 2). Effective speed is multiplier * ticks. |
| `render_skip` | boolean |  | Skip intermediate render frames while fast-forwarding (default true when effective speed > 40). |

## run

Unpause and let the world run for a number of in-game months or real seconds, then pause again.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `months` | number |  | In-game months to run (12 per year). |
| `seconds` | number |  | Real seconds to run. |
| `speed` | string |  | Optional speed id to set first (e.g. x5, x40, or custom x200). |
| `pause_after` | boolean |  | Pause when done (default true). |
| `timeout` | number |  | Give up after this many real seconds (default 300). |

## camera_get

Camera position (in map tiles), zoom, and zoom limits.

No options.

## camera_set

Move and zoom the camera. With duration > 0 the move is smooth and the call returns when it ends.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `x` | number |  | Target x in map tiles. |
| `y` | number |  | Target y in map tiles. |
| `zoom` | number |  | Target zoom (orthographic size; smaller is closer). |
| `duration` | number |  | Seconds for a smooth move (default 0 = instant). |

## ui_set

Show or hide the game's interface layers.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `visible` | boolean |  | All three layers at once. |
| `main_ui` | boolean |  | Bottom bar and buttons. |
| `nameplates` | boolean |  | Kingdom and city name labels. |
| `tooltips` | boolean |  | Tooltips. |

## close_windows

Close every open game window and the log console (open windows pause the world).

No options.

## screenshot

Capture what the game window shows right now to a JPEG file.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `max_width` | integer |  | Scale the image down to this width (default 1280). |

## list_powers

List god powers with how each is used: 'tile' powers are applied with use_power, 'toggle' powers with toggle_power.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `contains` | string |  | Only ids containing this text. |
| `kind` | string |  | tile, toggle or button. |
| `type` | string |  | PowerSpecial, PowerSpawnActor, PowerDrawTile, PowerSpawnDrops, PowerSpawnSeeds or PowerSpawnBuilding. |
| `toolbar_only` | boolean |  | Only powers that have a button in the game's toolbar. |

## use_power

Apply a god power through the game's own click handler: at one tile, along a line (x2,y2), or over a filled circle (radius). Ids come from list_powers.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `id` | string | yes | Power id, e.g. lightning. |
| `x` | integer | yes | Tile x (0 is the left edge). |
| `y` | integer | yes | Tile y (0 is the BOTTOM edge; y grows upward). |
| `x2` | integer |  | Line end x (with y2). |
| `y2` | integer |  | Line end y. |
| `radius` | integer |  | Apply over a filled circle of this radius in tiles. |
| `spacing` | integer |  | Tiles between applications on a line or area (default: brush size + 1). |
| `brush` | string |  | Brush id from list_assets library='brush_library' (default: the current brush). |
| `frames` | integer |  | Hold the power on the single tile for this many frames, like holding the mouse button (default 1). |
| `duration` | number |  | Spread a line or area over this many seconds so it draws visibly (default 0 = all at once). |

## toggle_power

Switch an on/off power (toolbar toggles such as overlays and marks). Omit 'on' to flip it.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `id` | string | yes | Toggle power id (list_powers kind='toggle'). |
| `on` | boolean |  | Desired state. |

## set_map_mode

Choose the map overlay: none, or a zone type such as kingdom, city, culture, religion, clan, alliance, language, family, subspecies, army.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `mode` | string | yes | none, or a zone type. |
| `state` | integer |  | Sub-mode (0 = borders; other values differ per type). |

## set_brush

Set the current brush (shape and size used by drawing and drop powers).

| Option | Type | Required | Meaning |
|---|---|---|---|
| `id` | string | yes | Brush id from list_assets library='brush_library'. |

## find_units

Find living units, optionally by species, near a tile, or the ones with most kills. Returns ids for other unit tools.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `species` | string |  | Creature id from list_assets library='actor_library', e.g. human, dragon. |
| `x` | number |  | Centre tile x for a nearby search. |
| `y` | number |  | Centre tile y. |
| `radius` | number |  | Search radius in tiles (default 20 when x,y are given). |
| `sort` | string |  | nearest (default with x,y), kills, age or level. |
| `limit` | integer |  | Max units to return (default 20). |

## spawn_unit

Spawn any creature by its id at a tile, including ones that have no toolbar power. Returns the new unit ids.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `species` | string | yes | Creature id from list_assets library='actor_library'. |
| `x` | integer | yes | Tile x. |
| `y` | integer | yes | Tile y. |
| `count` | integer |  | How many (default 1, max 200). |

## camera_follow

Lock the camera onto a unit, or stop following when no id is given.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `unit_id` | string |  | Unit id from find_units. Omit to stop following. |
| `zoom` | number |  | Optional zoom to set. |

## world_summary

Overview of the world: date, age, population by species, kingdoms, and running totals such as deaths and wars.

No options.

## map_grid

The map as rows of characters, one per 8x8-tile zone: terrain, or which kingdom owns each zone. The first row is the TOP of the map.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `layer` | string |  | terrain (default) or owners. |

## tile_info

What is at one map tile: terrain, height, fire, owner, building, units.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `x` | integer | yes | Tile x. |
| `y` | integer | yes | Tile y (0 is the bottom edge). |

## minimap

A picture of the whole world, one pixel per tile, saved as a PNG.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `scale` | integer |  | Enlarge each tile to this many pixels (default 3). |

## list_kingdoms

Every civilized kingdom: king, capital, cities, population, army, wars, alliance.

No options.

## list_cities

Every city: kingdom, position, population, warriors, leader.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `kingdom` | string |  | Only cities of the kingdom with this name or id. |

## list_wars

Wars in progress: attackers, defenders, deaths.

No options.

## get_unit

Full details of one unit: stats, traits, status, what it is doing, and what it belongs to.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `unit_id` | string | yes | Unit id from find_units. |

## recent_events

The world log (kingdoms founded and destroyed, wars, disasters, deaths of kings ...), newest first, with map positions where the game records one.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `after` | integer |  | Only events with a timestamp greater than this (use 'latest_timestamp' from the previous call). |
| `limit` | integer |  | Max events (default 30). |

## find_action

Where things are happening right now: active battles (by deaths), then recent located events. Use it to point the camera.

No options.

## area_snapshot

Counts of everything in a small area (terrain types, fire, buildings, units and their health, traits and statuses) plus world-wide counts. Take one before and after an action to see what it changed.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `x` | integer | yes | Centre tile x. |
| `y` | integer | yes | Centre tile y. |
| `radius` | integer |  | Radius in tiles (default 4). |

## statistics

The game's statistics panel values (deaths, births, wars ...).

| Option | Type | Required | Meaning |
|---|---|---|---|
| `contains` | string |  | Only statistics whose id contains this text. |

## list_world_options

List the world templates, map sizes and generator settings (with allowed ranges) that generate_world accepts.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `template` | string |  | Show generator settings as they apply to this template (default: the current one). |

## generate_world

Create a brand new world, replacing the current one (unsaved progress is lost). Template 'empty' gives a blank map to build on.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `template` | string |  | Template id from list_world_options, e.g. continent, islands, empty. |
| `size` | string |  | Map size id: tiny, small, standard, large, huge, gigantic, titanic, iceberg. |
| `settings` | object |  | Generator settings to change, e.g. {"gen_random_shapes": 10}. Ids and ranges come from list_world_options. |
| `timeout` | number |  | Seconds to wait for generation (default 180). |

## list_tiles

List the terrain tile ids paint_terrain accepts: ground types (main) and surface types (top, e.g. biome grass).

No options.

## paint_terrain

Set terrain directly, without brush powers. Either fill a rectangle with one tile, or draw a picture from rows of characters with a legend. y grows upward; x,y is the bottom-left corner.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `x` | integer | yes | Left tile x. |
| `y` | integer | yes | Bottom tile y. |
| `tile` | string |  | Rectangle mode: tile id, or 'ground+surface' such as soil_low+grass_low. |
| `width` | integer |  | Rectangle mode: width in tiles. |
| `height` | integer |  | Rectangle mode: height in tiles. |
| `rows` | array |  | Picture mode: rows of characters, top row first. Each character is one cell. |
| `legend` | object |  | Picture mode: character -> tile id (or 'ground+surface'). Characters not in the legend are left untouched. |
| `scale` | integer |  | Picture mode: tiles per character cell (default 1). |

## edit_unit

Change one unit: traits, name, status effects, health, favorite, or kill it.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `unit_id` | string | yes | Unit id from find_units. |
| `add_traits` | array |  | Trait ids to add (list_assets library='traits'). |
| `remove_traits` | array |  | Trait ids to remove. |
| `remove_opposites` | boolean |  | When adding, remove conflicting traits first (default true). |
| `name` | string |  | New name. |
| `add_statuses` | array |  | Status effect ids to apply (list_assets library='status'), e.g. burning, frozen. |
| `remove_statuses` | array |  | Status effect ids to end. |
| `status_seconds` | number |  | Override duration for added statuses. |
| `health` | integer |  | Set current health. |
| `full_health` | boolean |  | Restore to full health. |
| `favorite` | boolean |  | Mark or unmark as favorite. |
| `kill` | boolean |  | Kill the unit. |

## list_meta

List the living kingdoms, cities, cultures, religions, clans, languages, subspecies, families or alliances with their ids and traits.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `kind` | string | yes | kingdom, city, culture, religion, clan, language, subspecies, family, alliance, plot, war, army, item, book. |
| `limit` | integer |  | Max entries (default 50). |

## edit_meta

Rename a kingdom, city, culture, religion, clan, language or subspecies, or add/remove its traits.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `kind` | string | yes | kingdom, city, culture, religion, clan, language, subspecies, family, alliance. |
| `id` | string | yes | Id from list_meta. |
| `add_traits` | array |  | Trait ids to add (libraries: kingdoms_traits, culture_traits, religion_traits, clan_traits, language_traits, subspecies_traits). |
| `remove_traits` | array |  | Trait ids to remove. |
| `remove_opposites` | boolean |  | When adding, remove conflicting traits first (default true). |
| `name` | string |  | New name. |
| `favorite` | boolean |  | Mark or unmark as favorite. |
| `motto` | string |  | Kingdoms only: new motto. |

## get_dna

Show the genes of a subspecies: every chromosome and what sits at each position.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `subspecies_id` | string |  | Subspecies id from list_meta kind='subspecies'. |
| `unit_id` | string |  | Or a unit; its subspecies is used. |

## set_gene

Put a gene at one position of a subspecies' chromosome (ids: list_assets library='gene_library'). Affects every unit of that subspecies.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `subspecies_id` | string |  | Subspecies id. |
| `unit_id` | string |  | Or a unit; its subspecies is used. |
| `chromosome` | integer | yes | Chromosome number from get_dna (0-based). |
| `position` | integer | yes | Position in the chromosome (0-based). |
| `gene` | string | yes | Gene id; use 'empty' to clear the position. |

## set_trait_rain

Choose which traits a trait rain power gives or takes away (the rain's editor window). Then use the power traits_gamma_rain, traits_delta_rain or traits_omega_rain on units.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `rain` | string | yes | gamma, delta or omega. |
| `traits` | array |  | Trait ids (list_assets library='traits'). Omit to only read the current choice. |
| `mode` | string |  | add (the rain gives the traits) or remove (it takes them away). |

## list_world_laws

List all world laws and whether each is on.

No options.

## set_world_law

Turn a world law on or off, the same way the laws window does.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `id` | string | yes | Law id from list_world_laws. |
| `enabled` | boolean | yes | true = on, false = off. |

## get_age

Show the current world age, the age wheel slots and whether ages advance.

No options.

## set_age

Change the world age now, pause or resume the age wheel, or change how fast ages pass.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `age` | string |  | Age id (list_assets library='era_library') to switch to right now. |
| `next` | boolean |  | Skip to the next age on the wheel. |
| `randomize` | boolean |  | Re-roll which ages sit on the wheel. |
| `playing` | boolean |  | false freezes the current age, true lets ages advance. |
| `speed` | number |  | Age speed multiplier. |

## list_saves

List saved worlds: the game's own save slots and the saves made through this server.

No options.

## save_world

Save the current world. By default it goes into this server's own folder under a name; give 'slot' to write a game save slot instead.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `name` | string |  | Name for a save in this server's folder (letters, digits, - and _). |
| `slot` | integer |  | Game save slot number to write instead. |
| `overwrite` | boolean |  | Allow replacing an existing save (default false). |

## load_world

Load a saved world, replacing the current one (unsaved progress is lost).

| Option | Type | Required | Meaning |
|---|---|---|---|
| `name` | string |  | Name of a save in this server's folder. |
| `slot` | integer |  | Or a game save slot number. |
| `autosave` | string |  | Or an autosave folder name from list_saves. |
| `timeout` | number |  | Seconds to wait for loading (default 300). |

## delete_save

Delete a saved world permanently.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `name` | string |  | Name of a save in this server's folder. |
| `slot` | integer |  | Or a game save slot number. |

## list_settings

List the game's settings (graphics, sound, interface, autosave, ...) with current values.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `contains` | string |  | Only settings whose id contains this text. |

## set_setting

Change one game setting, the same way the settings window does.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `id` | string | yes | Setting id from list_settings. |
| `on` | boolean |  | For on/off settings. |
| `value` | integer |  | For number settings. |
| `text` | string |  | For text settings. |
| `reset` | boolean |  | true puts the setting back to the game's default. |
| `keep` | boolean |  | Write the change to the game's settings file so it survives a restart (default false). |

## list_windows

List the ids of the game's windows (menus and panels).

| Option | Type | Required | Meaning |
|---|---|---|---|
| `contains` | string |  | Only window ids containing this text. |

## open_window

Open a game window by id. The world is paused while any window is open; use close_windows to resume.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `id` | string | yes | Window id from list_windows. |
| `subject` | string |  | Needed by three windows: trait_rain_editor takes gamma, delta or omega; actor_asset takes a creature id; building_asset takes a building type id. Pages of units, kingdoms etc. are opened with 'inspect' instead. |

## window_nav

Inside an open game window: list its tabs, switch tab, or go back to the previous window.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `action` | string | yes | tabs (list), tab_next, tab_previous, tab (with 'index'), or back. |
| `index` | integer |  | Tab number for action=tab (0-based, from action=tabs). |

## diplomacy

Change relations between kingdoms: start a war or force an alliance (the same as the Whisper of War and Unity powers), end a war, leave or dissolve an alliance.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `action` | string | yes | war, alliance, end_war, leave_alliance, dissolve_alliance. |
| `kingdom` | string | yes | Kingdom id from list_kingdoms (the attacker for war). |
| `other` | string |  | Second kingdom id (war, alliance, end_war). |

## inspect

Select a unit, kingdom, city, culture, religion, clan, language, subspecies, family, alliance, war, army or plot and open its page in the game, as clicking it would. The world is paused while the page is open; close_windows resumes.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `kind` | string | yes | unit, or a kind from list_meta. |
| `id` | string | yes | Id from find_units or list_meta. |
| `open_page` | boolean |  | false selects it (shows its bar on the toolbar) without opening the page (default true). |

## list_disasters

List the natural disasters the game can throw (tornado, meteorite, invasions ...).

No options.

## trigger_disaster

Make one of the game's natural disasters happen now, somewhere the game chooses.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `id` | string | yes | Disaster id from list_disasters. |

## start_plot

Make a unit start a plot (rebellion, new war, alliance, summon ... see list_assets library='plots_library'). Running plots: list_meta kind='plot'.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `unit_id` | string | yes | The plotter, usually a king, leader or clan member. |
| `plot` | string | yes | Plot id. |

## cancel_plot

Cancel a running plot.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `id` | string | yes | Plot id from list_meta kind='plot'. |

## edit_items

Show a unit's equipment, give it an item, or take one away (ids: list_assets library='items').

| Option | Type | Required | Meaning |
|---|---|---|---|
| `unit_id` | string | yes | Unit id. |
| `give` | array |  | Item ids to give. |
| `take` | array |  | Item ids to take away. |

## find_buildings

Find buildings (houses, trees, minerals, ruins ...) near a tile.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `x` | integer | yes | Centre tile x. |
| `y` | integer | yes | Centre tile y. |
| `radius` | integer |  | Radius in tiles (default 10). |
| `contains` | string |  | Only building types whose id contains this text, e.g. house, tree. |
| `city_only` | boolean |  | Only buildings that belong to a city. |
| `limit` | integer |  | Max buildings to list (default 40). |

## edit_building

Turn a building into ruins or remove it.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `id` | string | yes | Building id from find_buildings. |
| `action` | string | yes | ruin or destroy. |

## edit_item

Change one item: rename, favorite, or the item page's actions (reforge, divine_reforge, transmute, toggle cursed, toggle eternal). Item ids come from edit_items or list_meta kind='item'.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `id` | string | yes | Item id. |
| `name` | string |  | New name. |
| `favorite` | boolean |  | Mark or unmark as favorite. |
| `action` | string |  | reforge, divine_reforge, transmute, cursed or eternal. |

## set_equipment_rain

Choose which items the equipment rain power gives or takes away. Then use the power equipment_rain on units.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `items` | array |  | Item ids (list_assets library='items'). Omit to only read the current choice. |
| `mode` | string |  | add or remove. |

## customize

Change the banner and colour of a kingdom, city, clan, culture, religion, language, family, subspecies, alliance or army, as its customize window does.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `kind` | string | yes | Kind from list_meta. |
| `id` | string | yes | Id from list_meta. |
| `banner_background` | integer |  | Banner background number (wraps around). |
| `banner_icon` | integer |  | Banner icon number (wraps around). |
| `color` | integer |  | Colour number (wraps around). |
| `randomize` | boolean |  | Roll a new random banner and colour. |

## name_style

A culture's name style (how it makes names for units, cities, kingdoms ...): read it, load a template, switch name set, scramble it, and see sample names.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `culture_id` | string | yes | Culture id from list_meta kind='culture'. |
| `type` | string |  | What the names are for: unit, city, kingdom, clan, culture, family, language (default unit). |
| `template` | string |  | A name-style template string to load (as copied from the game's editor). |
| `name_set` | string |  | Switch the culture to this name set (list_assets library='name_sets') and reset its styles. |
| `scramble` | boolean |  | Mutate the style randomly, as the game does when a culture evolves. |
| `reset` | boolean |  | Reset this style to the name set's default. |
| `samples` | integer |  | How many sample names to generate (default 5). |

## edit_world

Read or change the world's name and description.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `name` | string |  | New world name. |
| `description` | string |  | New description. |

## camera_goto

Move the camera to a unit, a unit's home, a building, a city, or a kingdom's capital.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `kind` | string | yes | unit, unit_home, building, city or kingdom. |
| `id` | string | yes | Its id. |
| `zoom` | number |  | Zoom to set (default: keep). |
| `duration` | number |  | Seconds for a smooth move (default 0 = jump). |

## get_fields

Show the raw saved data fields (text, numbers, flags) of a unit or of anything from list_meta. For fields no other tool covers.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `kind` | string | yes | unit, or a kind from list_meta. |
| `id` | string | yes | Its id. |

## set_field

Set one raw saved data field of a unit or of anything from list_meta. A last resort: it skips the game's own checks, so prefer the specific tools.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `kind` | string | yes | unit, or a kind from list_meta. |
| `id` | string | yes | Its id. |
| `field` | string | yes | Field name from get_fields. |
| `value` | string | yes | New value, as text. |

## run_timeline

Run a timed sequence inside the game: each step calls another tool at a set second, on the exact frame. Use it for anything that must happen on cue (camera moves, powers, speed changes). The MCP server's run_shot records video around it.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `steps` | array | yes | Steps: {"at": seconds from start, "tool": tool name, "args": {...}}. Example: [{"at":0,"tool":"pause","args":{"paused":false}},{"at":2,"tool":"use_power","args":{"id":"lightning","x":100,"y":90}}] |
| `duration` | number |  | Total seconds (default: the last step's time plus 1). |
| `pause_after` | boolean |  | Pause the world when the sequence ends (default true). |

## frame_stats

How smoothly the game itself has been drawing: frame count, average rate and every slow frame over the last seconds. Use it to tell a stutter in the game from a stutter in the recording.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `seconds` | number |  | How far back to look (default 10, at most about 60). |
| `slow_ms` | number |  | Frames longer than this count as slow (default 27). |

## get_window

Show the game window's size and whether it is fullscreen.

No options.

## set_window

Make the game fullscreen, or a window of a given size. A tall window (for example 9:16) gives vertical video and the game lays its interface out for it.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `fullscreen` | boolean |  | true for fullscreen. |
| `width` | integer |  | Window width in pixels. |
| `height` | integer |  | Window height in pixels. |
| `shape` | string |  | Shortcut instead of width/height: vertical (9:16), square (1:1), wide (16:9). Sized to fit the screen. |

## select_power

Select a power on the toolbar as a player would, so that real mouse input (real_input) uses it. Needed for magnet, bowling_ball and finger_flick. Call with no id to unselect.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `id` | string |  | Power id. Omit to unselect the current power. |

## screen_point

Where a map position is on the screen right now, in pixels from the top-left of the game picture.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `x` | number | yes | Map x (decimals allowed). |
| `y` | number | yes | Map y. |

## possess

Take control of one or more units (possession), as the player does from a unit's page. The game unpauses and sets speed x1. Then steer with real_input: keys w a s d move, the mouse aims, left button attacks, right button kicks, space jumps, shift dashes, control steps back, f swears, q steals, t talks. End with possess_stop.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `unit_ids` | array | yes | Unit ids from find_units. |

## possess_stop

Stop controlling units (also ends Crabzilla, which then dies as in the game).

No options.

## possess_status

Which units are being controlled now.

No options.

## session_changes

What differs now from the player's settings as they were when the game started (settings, rain selections, window).

No options.

## set_autosave

The game's autosave is held off while this server is in use, so test and video worlds do not fill the player's autosave folder (the game keeps 30 and deletes the oldest). Pass on=true to let the game autosave anyway.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `on` | boolean | yes | true to allow autosaves, false to hold them off. |

## restore_settings

Put the player's settings, rain selections and window back to how they were when the game started. quit_game does this by itself.

No options.

## ui_elements

List what can be clicked in the game's interface right now (toolbar buttons, tabs, and the buttons and trait or item icons of the open window), each with a name and its place on screen. Use the 'id' with real_input steps click_ui / move_ui to click it with the real mouse. Things scrolled out of view are listed with clickable=false.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `contains` | string |  | Only elements whose id, name, text or path contains this. |
| `id` | string |  | Only the element with exactly this id. |
| `limit` | integer |  | Max elements (default 80). |
| `only_clickable` | boolean |  | Leave out elements that are covered or off screen (default true). |

## set_deterministic

Enable or disable deterministic replay mode. Disables parallel job threads, locks Time.captureFramerate, resets Randy/UnityEngine.Random seeds before & after load_world, and freezes RNG/session timers while paused so reloading the same save replays identically from any camera angle.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `enabled` | boolean | yes | true to enable deterministic replay mode, false to restore normal mode. |
| `seed` | integer |  | Base RNG seed (default 42). Applied immediately if reset_now=true and automatically on every load_world. |
| `fps` | integer |  | Fixed Time.captureFramerate (default 60; 0 disables captureFramerate lock). |
| `reset_now` | boolean |  | Reset RNG seed and transient map timers immediately (default true). |

## step_frames

Advance the simulation by an exact number of frames (deterministic frame stepping), then pause.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `frames` | integer | yes | Exact number of simulation frames to run (1..100000). |
| `speed` | string |  | Optional speed id to set first (e.g. x1, x2, x5). |
| `pause_after` | boolean |  | Pause on the exact target frame (default true). |
| `timeout` | number |  | Real-second timeout (default 300). |

## debug_list

List the game's hidden debug-menu options and whether each is on.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `contains` | string |  | Only options containing this text. |

## debug_set

Turn a hidden debug-menu option on or off.

| Option | Type | Required | Meaning |
|---|---|---|---|
| `option` | string | yes | Option name from debug_list. |
| `on` | boolean | yes | true or false. |

## quit_game

Quit WorldBox. Unsaved changes to the world are lost. The player's settings are put back first (see restore_settings).

No options.
