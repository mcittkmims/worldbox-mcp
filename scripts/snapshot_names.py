#!/usr/bin/env python3
"""Records the names the running game exposes (ids only, no game code or data): every asset library with its ids,
windows, settings, debug options, the mod's bindings and tools.
  snapshot_names.py save   -> writes docs/coverage/names-<game version>.json
  snapshot_names.py diff   -> compares the running game with the newest saved snapshot of another (or the same) version
Run 'diff' after a game update to see what was added, removed or renamed."""
import glob, json, os, sys
sys.path.insert(0, os.path.dirname(__file__))
from wb import call, request

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DIR = os.path.join(ROOT, "docs", "coverage")

def snapshot():
    comp = call("compatibility")
    s = {"game_version": comp["game_version"], "libraries": {}, "windows": sorted(call("list_windows")["windows"]),
         "settings": sorted(x["id"] for x in call("list_settings")["settings"]), "debug_options": sorted(call("debug_list")),
         "bindings_resolved": sorted(comp["resolved"]), "bindings_missing": sorted(comp["missing"]),
         "tools": sorted(t["name"] for t in request({"cmd": "manifest"})["result"]["tools"])}
    for lib in call("list_libraries"):
        try: s["libraries"][lib["library"]] = sorted(call("list_assets", library=lib["library"], limit=100000)["ids"])
        except RuntimeError as e: s["libraries"][lib["library"]] = ["<error: %s>" % e]
    return s

def diff(old, new):
    out = {}
    for key in ("windows", "settings", "debug_options", "bindings_resolved", "bindings_missing", "tools"):
        a, r = sorted(set(new[key]) - set(old[key])), sorted(set(old[key]) - set(new[key]))
        if a or r: out[key] = {"added": a, "removed": r}
    libs = {}
    for name in sorted(set(old["libraries"]) | set(new["libraries"])):
        o, n = set(old["libraries"].get(name, [])), set(new["libraries"].get(name, []))
        if name not in old["libraries"]: libs[name] = {"new_library": True, "entries": len(n)}
        elif name not in new["libraries"]: libs[name] = {"library_removed": True}
        elif o != n: libs[name] = {"added": sorted(n - o), "removed": sorted(o - n)}
    if libs: out["libraries"] = libs
    return out

mode = sys.argv[1] if len(sys.argv) > 1 else "diff"
now = snapshot()
if mode == "save":
    path = os.path.join(DIR, "names-%s.json" % now["game_version"])
    json.dump(now, open(path, "w"), indent=0, sort_keys=True)
    print("saved", path, "-", len(now["libraries"]), "libraries,", sum(len(v) for v in now["libraries"].values()), "ids")
else:
    files = sorted(glob.glob(os.path.join(DIR, "names-*.json")), key=os.path.getmtime)
    if not files: sys.exit("no saved snapshot; run: snapshot_names.py save")
    old = json.load(open(files[-1]))
    d = diff(old, now)
    print("saved snapshot: game %s; running game: %s" % (old["game_version"], now["game_version"]))
    print(json.dumps(d, indent=1) if d else "no differences")
