#!/bin/bash
# Builds the mod, the recorder/input helpers and the MCP server, and installs the mod into WorldBox.
set -euo pipefail
cd "$(dirname "$0")/.."

GAME_DATA="${WORLDBOX_DATA:-$HOME/Library/Application Support/Steam/steamapps/common/worldbox/worldbox.app/Contents/Resources/Data}"
if [ ! -d "$GAME_DATA/Managed" ]; then
  echo "Error: WorldBox Managed folder not found at:" >&2
  echo "  $GAME_DATA/Managed" >&2
  echo "Set WORLDBOX_DATA to your WorldBox Contents/Resources/Data directory if Steam installed it elsewhere." >&2
  exit 1
fi

export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
if [ -z "${DOTNET:-}" ]; then
  if command -v dotnet >/dev/null 2>&1; then
    DOTNET="$(command -v dotnet)"
  elif [ -x "$HOME/.dotnet/dotnet" ]; then
    DOTNET="$HOME/.dotnet/dotnet"
  elif [ -x "/usr/local/share/dotnet/dotnet" ]; then
    DOTNET="/usr/local/share/dotnet/dotnet"
  else
    echo "Error: .NET SDK not found. Install it (e.g. brew install --cask dotnet-sdk) or set DOTNET=/path/to/dotnet." >&2
    exit 1
  fi
fi

command -v swiftc >/dev/null 2>&1 || { echo "Error: swiftc not found. Install Xcode Command Line Tools (xcode-select --install)." >&2; exit 1; }
command -v npm >/dev/null 2>&1 || { echo "Error: npm not found. Install Node.js 20+." >&2; exit 1; }

"$DOTNET" build mod/WorldBoxMcp.csproj -c Release -p:GameManaged="$GAME_DATA/Managed" -v quiet
mkdir -p "$GAME_DATA/StreamingAssets/mods"
cp mod/bin/Release/netstandard2.1/WorldBoxMcp.dll "$GAME_DATA/StreamingAssets/mods/WorldBoxMcp.dll"
echo "mod installed (restart WorldBox to load it)"

swiftc -O -swift-version 5 -o recorder/wbrec recorder/main.swift 2>/dev/null
swiftc -O -swift-version 5 -o recorder/wbinput recorder/input.swift 2>/dev/null
echo "recorder and input helpers built"

(cd server && npm install --silent && npm run --silent build)
echo "MCP server built"
