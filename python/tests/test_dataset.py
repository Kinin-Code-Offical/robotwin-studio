"""The dataset tool: boxes from a mask, and a small dataset written end to end with a headless server.

    python -m unittest discover -s python/tests -v
"""

import base64
import json
import os
import struct
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))

from robotwin import find_server, launch  # noqa: E402
from robotwin.dataset import boxes, collect  # noqa: E402

try:
    find_server()
    HAVE_SERVER = True
except FileNotFoundError:
    HAVE_SERVER = False


def mask(w, h, ids, **extra):
    reading = {"width": w, "height": h, "encoding": "mono16", "data": base64.b64encode(struct.pack("<%dH" % (w * h), *ids)).decode()}
    reading.update(extra)
    return reading


class BoxTests(unittest.TestCase):
    def test_every_object_gets_its_box_count_and_class(self):
        inst = mask(4, 3, [0, 1, 1, 0,
                           0, 1, 1, 2,
                           0, 0, 0, 2], instances=[{"id": 1, "object": "O1", "name": "A"}, {"id": 2, "object": "O2", "name": "B"}])
        cls = mask(4, 3, [1, 4, 4, 1,
                          1, 4, 4, 3,
                          1, 1, 1, 3], classes=[{"id": 1, "name": "floor"}, {"id": 3, "name": "component"}, {"id": 4, "name": "body"}])
        found = boxes(inst, cls)
        self.assertEqual([1, 2], [b["instance"] for b in found])
        a, b = found
        self.assertEqual(("O1", "A", [1, 0, 2, 1], 4, "body"), (a["object"], a["name"], a["box"], a["pixels"], a["class"]))
        self.assertEqual(([3, 1, 3, 2], 2, "component"), (b["box"], b["pixels"], b["class"]))


@unittest.skipUnless(HAVE_SERVER, "RobotWin.Headless not built")
class CollectTests(unittest.TestCase):
    def test_a_small_dataset_of_two_boxes(self):
        with launch(example="empty", firmware=False) as server:
            sim = server.client()
            sim.edit([{"op": "add_body", "shape": "box", "size": [0.2, 0.2, 0.2], "fixed": True, "name": "A"},
                      {"op": "add_body", "shape": "box", "size": [0.2, 0.2, 0.1], "position": [0.4, 0, 0], "fixed": True, "name": "B"}])
            with tempfile.TemporaryDirectory() as out:
                info = collect(sim, out, samples=3, width=48, height=36, seed=2)
                self.assertEqual(3, len(info["samples"]))
                self.assertIn("body", info["classes"].values())
                for s in info["samples"]:
                    for key in ("image", "mask", "classes", "labels"):
                        self.assertTrue(os.path.isfile(os.path.join(out, s[key])), s[key])
                    with open(os.path.join(out, s["labels"]), encoding="utf-8") as f:
                        names = {o["name"] for o in json.load(f)["objects"]}
                    self.assertEqual({"A", "B"}, names)
                with open(os.path.join(out, info["samples"][0]["mask"]), "rb") as f:
                    head = f.read(26)
                self.assertEqual(16, head[24])   # a 16-bit mask
            sim.close()


if __name__ == "__main__":
    unittest.main()
