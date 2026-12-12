#!/usr/bin/env python3
"""Call one tool on the WorldBox MCP mod directly (bypasses the MCP server; for testing).
Usage: wb.py manifest | wb.py <tool> [key=value ...]     e.g.  wb.py use_power id=lightning x=100 y=100"""
import json, socket, sys

def request(body, port=47017, timeout=600):
    with socket.create_connection(("127.0.0.1", port), timeout=timeout) as s:
        s.sendall((json.dumps({"id": 1, **body}) + "\n").encode())
        buf = b""
        while not buf.endswith(b"\n"):
            chunk = s.recv(65536)
            if not chunk:
                break
            buf += chunk
    return json.loads(buf)

def call(tool, **args):
    r = request({"cmd": "call", "tool": tool, "args": args})
    if not r["ok"]:
        raise RuntimeError(r["error"])
    return r["result"]

def parse(v):
    try:
        return json.loads(v)
    except ValueError:
        return v

if __name__ == "__main__":
    a = sys.argv[1:]
    if not a:
        sys.exit(__doc__)
    try:
        if a[0] == "manifest":
            out = request({"cmd": "manifest"})
        else:
            out = request({"cmd": "call", "tool": a[0], "args": {k: parse(v) for k, v in (x.split("=", 1) for x in a[1:])}})
        print(json.dumps(out, indent=2))
    except ConnectionRefusedError:
        sys.exit("Not connected: is WorldBox running with experimental mode on?")
