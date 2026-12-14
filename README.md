<div align="center">

# WorldBox MCP

**Control, inspect, and film the real WorldBox game from any AI client over the Model Context Protocol.**

[![Platform: macOS 15+](https://img.shields.io/badge/macOS-15%2B-000000?logo=apple&logoColor=white)](#requirements)
[![WorldBox 0.51.2](https://img.shields.io/badge/WorldBox-0.51.2-2e7d32)](#keeping-up-with-worldbox-updates)
[![MCP Tools: 99](https://img.shields.io/badge/MCP_Tools-99-6366f1)](docs/TOOLS.md)
[![Stack](https://img.shields.io/badge/C%23_%C2%B7_TypeScript_%C2%B7_Swift-334155)](#architecture)
[![License: MIT](https://img.shields.io/badge/License-MIT-0ea5e9)](LICENSE)

[Features](#what-it-can-do) · [Architecture](#architecture) · [Quick Start](#quick-start) · [MCP Clients](#connect-your-mcp-client) · [AI Documentation](#documentation-for-ai-models) · [Game Updates](#keeping-up-with-worldbox-updates)

</div>

---

WorldBox MCP connects AI assistants (Claude, Cursor, and any MCP-compatible client) directly to a live Steam copy of **WorldBox** on macOS. Rather than guessing pixels from screenshots or simulating the game off-screen, it runs an in-game C# mod alongside native macOS screen/audio capture and input helpers — giving an AI near-complete player parity while recording smooth, full-audio MP4 videos at exact resolutions (including 9:16 vertical, 1:1 square, 16:9, or fullscreen).

## What It Can Do

All **99 tools** discover powers, creatures, traits, items, world laws, speeds, and windows directly from the running game's runtime registries — so new game content and third-party mods appear automatically.

| Domain | Capabilities |
|---|---|
| **World & Terrain** | Generate worlds from any template/size, paint terrain tile-by-tile or from ASCII legends, change world laws and ages, trigger natural disasters, save/load isolated worlds |
| **God Powers & Brushes** | Cast any god power at a tile, along a drawn line, or over an area (optionally animated over time), toggle laws/powers, switch brushes and map overlays |
| **Units, DNA & Gear** | Spawn any species, inspect/edit traits, stats, statuses, names, genes/DNA, equipment, trait rain, and equipment rain |
| **Civilizations & Plots** | Inspect and edit kingdoms, cities, cultures, religions, clans, alliances, armies, wars, buildings, diplomacy, and plots — plus generic reflection fallback for raw fields |
| **Camera & Windowing** | Cut, glide, or track individual units; show/hide the game HUD; resize to exact pixel dimensions (`1080×1920`, `1080×1080`, `1920×1080`, `vertical`/`square`/`wide`, or `fullscreen`) |
| **Real Mouse & Keyboard** | Drive features WorldBox reads directly from OS input (`magnet`, `bowling_ball`, `finger_flick`, Crabzilla, unit possession) and click map tiles or live UI elements with a visible cursor |
| **Synchronized Video** | Record MP4 with game audio via ScreenCaptureKit (`run_shot` executes frame-timed tool timelines + real input in one call, with optional `constant_fps` rewrite for editors) |
| **Deterministic Replay** | Bit-exact multi-angle simulation replays across save reloads, variable pauses, and any camera zoom/pan via runtime Harmony patches (`set_deterministic`, `step_frames`; see [docs/DETERMINISM.md](docs/DETERMINISM.md)) |
| **Forward Compatibility** | Runtime reflection health-check (`compatibility`), ID snapshot diffing across game updates, and automatic settings snapshot/restore |

## Architecture

```mermaid
flowchart LR
    AI["AI Client<br/>(Claude, Cursor, etc.)"] <-->|"MCP (stdio)<br/>Tools · Resources · Instructions"| Server["MCP Server<br/>server/ (TypeScript)"]
    Server <-->|"Newline JSON<br/>TCP 127.0.0.1:47017"| Mod["In-Game Mod<br/>mod/ (C# / Unity)"]
    Mod <--> Game["WorldBox<br/>(Steam · macOS)"]
    Server -->|"ScreenCaptureKit<br/>MP4 + Game Audio"| Rec["wbrec<br/>recorder/main.swift"]
    Server -->|"CGEvent<br/>Mouse & Keyboard"| Inp["wbinput<br/>recorder/input.swift"]
    Rec -.-> Game
    Inp -.-> Game
```

- **`mod/` (C#, `netstandard2.1`)** — Loaded by WorldBox's built-in mod loader. Runs requests on Unity's main thread, reflects non-public internals cleanly through `Bind.cs`, embeds `Lib.Harmony 2.2.2` for optional deterministic replay mode (leaving Steam's `Assembly-CSharp.dll` untouched), and serves 92 game tools over loopback TCP (`127.0.0.1:47017`).
- **`server/` (TypeScript / Node.js)** — Standard stdio MCP server. Passes through the mod's tool manifest (with local caching and live `tools/list_changed` refresh on launch), exposes AI documentation as MCP resources, and adds 7 out-of-process tools (`launch_game`, `focus_game`, `record`, `record_start`, `record_stop`, `run_shot`, `real_input`).
- **`recorder/` (Swift)** — Two lightweight native macOS binaries: `wbrec` (ScreenCaptureKit `SCRecordingOutput` window + system audio capture) and `wbinput` (clock-interpolated `CGEvent` mouse/keyboard control).

## Quick Start

### Requirements

- **macOS 15+** (Sequoia or newer — required for ScreenCaptureKit `SCRecordingOutput`)
- **WorldBox** installed via Steam (tested on `0.51.2`)
- **.NET SDK** (`brew install --cask dotnet-sdk` or `~/.dotnet/dotnet`)
- **Xcode Command Line Tools** (`xcode-select --install`, provides `swiftc`)
- **Node.js 20+**
- **ffmpeg** *(optional, only needed for `constant_fps` output)* — `brew install ffmpeg`

### 1. Enable Experimental Mode in WorldBox

Open WorldBox and turn on **Settings → Experimental mode**. This enables WorldBox's built-in mod loader.

> [!NOTE]
> WorldBox resets Experimental mode to **off** after every game update — re-enable it whenever the game updates.

### 2. Clone, Build & Install

```bash
git clone https://github.com/mcittkmims/worldbox-mcp.git
cd worldbox-mcp
./scripts/build.sh
```

`scripts/build.sh` compiles the C# mod and installs `WorldBoxMcp.dll` into WorldBox's `StreamingAssets/mods/` directory, compiles `recorder/wbrec` and `recorder/wbinput`, and builds the TypeScript MCP server (`server/dist/index.js`).

### 3. Restart WorldBox

Quit and relaunch WorldBox so the built-in mod loader loads `WorldBoxMcp.dll` (or run `./scripts/restart_game.sh`).

### 4. Connect Your MCP Client

<details open>
<summary><strong>Claude Desktop / Cursor / Generic MCP JSON</strong></summary>

Add the server to your client's MCP configuration file (`claude_desktop_config.json`, `.cursor/mcp.json`, etc.):

```json
{
  "mcpServers": {
    "worldbox": {
      "command": "node",
      "args": ["/absolute/path/to/worldbox-mcp/server/dist/index.js"]
    }
  }
}
```

</details>

<details>
<summary><strong>Claude Code CLI</strong></summary>

```bash
claude mcp add worldbox -- node /absolute/path/to/worldbox-mcp/server/dist/index.js
```

</details>

### 5. Grant macOS Permissions

Grant these in **System Settings → Privacy & Security** to the **host application that runs the MCP server** (e.g. Claude Desktop, Cursor, VS Code, or your terminal):

| Permission | Required For |
|---|---|
| **Screen & System Audio Recording** | Recording game video and audio (`record`, `record_start`, `run_shot`) |
| **Accessibility** | Sending real mouse and keyboard input (`real_input`: magnet, Crabzilla, possession, clicking UI/map on camera) |

## Documentation for AI Models

Usage guidance for AI models is intentionally kept **separate from this README** and delivered directly through the MCP protocol:

- **Automatic Handshake Instructions** — On connect, the server sends concise operational instructions (`InitializeResult.instructions`) covering startup, dynamic ID discovery, coordinates, filming, real input, and cleanup.
- **MCP Resources** — Clients can read two built-in Markdown resources over MCP at any time (even before the game is launched):
  - `worldbox://guide` — Full workflow guide ([docs/AI_GUIDE.md](docs/AI_GUIDE.md))
  - `worldbox://tools` — Complete 99-tool schema reference ([docs/TOOLS.md](docs/TOOLS.md))
- **Self-Describing Tool Schemas** — Every tool exposes typed JSON schemas and rejects unknown option names with the valid ones listed.

If you are wiring a custom agent framework that does not read MCP resources automatically, pass [docs/AI_GUIDE.md](docs/AI_GUIDE.md) as context.

## Configuration

Optional environment variables can be set in your shell or MCP client `env` block:

| Variable | Default | Purpose |
|---|---|---|
| `WORLDBOX_DATA` | `~/Library/Application Support/Steam/steamapps/common/worldbox/worldbox.app/Contents/Resources/Data` | Custom WorldBox Steam install path (used by `scripts/build.sh`) |
| `WORLDBOX_MCP_PORT` | `47017` | Loopback TCP port for mod ↔ server communication |
| `WORLDBOX_MCP_OUT` | `<repo>/out` | Output directory for recorded `.mp4` videos |
| `WORLDBOX_MCP_RECORDER` | `<repo>/recorder/wbrec` | Custom path to the compiled recorder binary |
| `WORLDBOX_MCP_INPUT` | `<repo>/recorder/wbinput` | Custom path to the compiled real-input helper binary |
| `DOTNET` | Auto-detected (`dotnet`, `~/.dotnet/dotnet`) | Override `.NET` CLI binary during build |

## Safety & Boundaries

- **Respects licensing & DRM:** Premium checks are read-only, store/purchase windows are refused, and the `DisablePremium` / `TestAds` debug toggles are blocked.
- **Protects player saves:** `save_world` writes to a dedicated `mcp_saves/` folder unless a player save slot is explicitly requested. Autosaves are paused while an MCP session is active (`set_autosave on=true` re-enables them).
- **Restores player settings:** The mod snapshots settings, window mode, and rain editors at startup; `restore_settings` (and `quit_game`) puts everything back.
- **Clean repository:** No WorldBox binaries, decompiled game code, or game artwork are included in this repo — `mod/WorldBoxMcp.csproj` references your own local Steam installation at build time.

## Keeping Up With WorldBox Updates

WorldBox MCP is built to survive and diagnose game updates cleanly:

1. Re-enable **Settings → Experimental mode** in WorldBox after the game updates.
2. Call the `compatibility` tool — any changed internal reflection binding disables only the tools depending on it and names the missing symbol so it can be updated in [`mod/Bind.cs`](mod/Bind.cs).
3. Diff live game registries against the saved baseline:
   ```bash
   python3 scripts/snapshot_names.py diff
   ```
4. After updating bindings or tools, refresh the baseline and generated tool docs while the game is running:
   ```bash
   python3 scripts/snapshot_names.py save
   node scripts/gen_tool_docs.mjs
   ```

## Project Structure

```text
worldbox-mcp/
├── mod/                  # In-game C# mod (WorldBoxMcp.csproj + 17 C# source modules)
├── server/               # TypeScript MCP server (stdio transport + local tools & resources)
├── recorder/             # Native macOS Swift helpers (ScreenCaptureKit + CGEvent)
├── scripts/              # build.sh, restart_game.sh, wb.py, snapshot_names.py, gen_tool_docs.mjs
└── docs/
    ├── AI_GUIDE.md       # Model-facing workflow guide (also served as worldbox://guide)
    ├── TOOLS.md          # Generated 99-tool reference (also served as worldbox://tools)
    ├── DETERMINISM.md    # Runtime Harmony deterministic replay architecture & verification
    └── coverage/
        └── names-0.51.2.json  # ID-only baseline snapshot for game-update diffing
```

## License

[MIT](LICENSE)
