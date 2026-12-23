"""Writes the URDF of a RobotWin world robot / vehicle (root link = base_link).

    ros2 run robotwin_bridge export_urdf --example car --out car.urdf
"""

import argparse
import os
import sys

from .bridge_node import _import_robotwin


def urdf_for(example=None, world=None, base=None, base_frame="base_link", out=None):
    """The robot's URDF. With ``out`` it is written there, the parts' shapes in meshes/ beside it."""
    _, launch, BridgeConfig, SimBridge = _import_robotwin()
    with launch(world=world or None, example=None if world else (example or "car")) as server:
        client = server.client()
        try:
            bridge = SimBridge(client, BridgeConfig(base=base, base_frame=base_frame, scan=None, imu=False, gps=False, realtime=False))
            if out and bridge.kind != "vehicle":
                client.export_urdf(path=os.path.abspath(out), object=bridge.base, root_link=base_frame)
                with open(out, encoding="utf-8") as f:
                    return f.read()
            text = bridge.urdf()
            if out:
                with open(out, "w", encoding="utf-8") as f:
                    f.write(text)
            return text
        finally:
            client.close()


def main(argv=None):
    ap = argparse.ArgumentParser()
    ap.add_argument("--example", default="car")
    ap.add_argument("--world")
    ap.add_argument("--base")
    ap.add_argument("--base-frame", default="base_link")
    ap.add_argument("--out", default="-")
    args = ap.parse_args(argv)
    text = urdf_for(args.example, args.world, args.base, args.base_frame, out=None if args.out == "-" else args.out)
    if args.out == "-":
        sys.stdout.write(text)


if __name__ == "__main__":
    main()
