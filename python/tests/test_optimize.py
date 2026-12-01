"""Design optimization through the API: a box's drop height searched for a landing time.

    python -m unittest discover -s python/tests -v
"""

import math
import os
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))

from robotwin import find_server, launch  # noqa: E402

try:
    find_server()
    HAVE_SERVER = True
except FileNotFoundError:
    HAVE_SERVER = False


@unittest.skipUnless(HAVE_SERVER, "RobotWin.Headless not built")
class OptimizeTests(unittest.TestCase):
    def test_the_height_for_a_landing_time(self):
        with tempfile.TemporaryDirectory() as work:
            with launch(example="empty", firmware=False, extra_args=["--workdir", work]) as server:
                sim = server.client()
                sim.edit([{"op": "add_body", "shape": "box", "size": [0.05, 0.05, 0.05], "position": [0, 0, 0.5], "name": "Kutu"}])
                r = sim.optimize({"duration": 0.6, "sample_interval": 0.002, "firmware": False,
                                  "variables": [{"target": "Kutu.z", "min": 0.3, "max": 2.0}],
                                  "metrics": [{"name": "landing", "source": "Kutu.z", "reduce": "time <= 0.03"}],
                                  "objective": {"metric": "landing", "goal": "target", "target": 0.4}, "budget": 30},
                                 out="opt")
                z = r["best"]["levels"]["Kutu.z"]
                self.assertAlmostEqual(0.03 + 0.5 * 9.81 * 0.4 ** 2, z, delta=0.03)   # free fall
                self.assertLess(abs(r["best"]["values"]["landing"] - 0.4), 0.01)
                self.assertTrue(all(os.path.isfile(f) for f in r["files"]))
                self.assertFalse(math.isnan(r["history"][-1]))
                sim.close()


if __name__ == "__main__":
    unittest.main()
