"""Writes python/robotwin/mcp_schemas.json: the input schema and help of every API method the MCP server offers as a tool
of its own, read from the API's own api.schema (mcp-yuksek-seviye). Run after an API method's parameters change:

    python tools/scripts/gen_mcp_schemas.py

It starts the headless server (builds/RobotWin.Headless, or $ROBOTWIN_SERVER) and stops it when done.
"""

import json
import os
import sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
sys.path.insert(0, os.path.join(ROOT, "python"))

from robotwin import launch  # noqa: E402
from robotwin.mcp import API_TOOLS  # noqa: E402


def main() -> int:
    out = {}
    with launch(example="empty") as server:
        sim = server.client()
        for _, method, _, _ in API_TOOLS:
            got = sim.call("api.schema", method=method)
            out[method] = {"params": got.get("params") or {"type": "object"}, "help": got.get("help") or ""}
    path = os.path.join(ROOT, "python", "robotwin", "mcp_schemas.json")
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(out, f, ensure_ascii=False, indent=1, sort_keys=True)
        f.write("\n")
    print("%d methods -> %s" % (len(out), path))
    return 0


if __name__ == "__main__":
    sys.exit(main())
