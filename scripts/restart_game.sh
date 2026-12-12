#!/bin/bash
# Quits WorldBox, relaunches it through Steam and waits for the mod and a loaded world.
cd "$(dirname "$0")/.."
python3 scripts/wb.py quit_game >/dev/null 2>&1; sleep 4
pkill -KILL -f "worldbox.app/Contents/MacOS/WorldBox" 2>/dev/null; sleep 1
open "steam://rungameid/1206560"
for i in $(seq 1 90); do python3 scripts/wb.py manifest >/dev/null 2>&1 && break; sleep 2; done
python3 scripts/wb.py wait_ready >/dev/null && python3 scripts/wb.py close_windows >/dev/null && echo "game ready"
