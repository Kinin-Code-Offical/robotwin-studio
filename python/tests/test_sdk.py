"""[python-sdk-2] The high-level SDK against a headless server: a world opened, a box added and weighed, a run read as
arrays, a report written, an experiment asked afterwards for its Monte Carlo reading, its cause and its regression.

    python -m unittest discover -s python/tests -v
"""

import os
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))

from robotwin import find_server  # noqa: E402
from robotwin.sdk import World  # noqa: E402

try:
    find_server()
    HAVE_SERVER = True
except FileNotFoundError:
    HAVE_SERVER = False


@unittest.skipUnless(HAVE_SERVER, "RobotWin.Headless not built")
class SdkTests(unittest.TestCase):
    def test_a_world_its_run_and_its_experiment(self):
        with tempfile.TemporaryDirectory() as tmp, World.open(example="empty", workdir=tmp) as w:
            box = w.add_box("Kutu", size=(0.05, 0.05, 0.05), position=(0, 0, 0.3))
            self.assertIn("Kutu", list(w.objects))
            box.mass = 0.2
            self.assertAlmostEqual(box.mass, 0.2, places=6)

            run = w.run(seconds=0.3)
            z = run.channels[box.channel("pz")]
            self.assertEqual(len(z), len(run.time))
            self.assertLess(z[-1], z[0])   # it fell
            report = run.report(os.path.join(tmp, "fall.md"), purpose="How fast a box falls.")
            self.assertTrue(os.path.exists(report["path"]))

            ex = w.experiment(factors=[{"target": "environment.Gravity", "values": [9.81, 1.62]}],
                              metrics=[{"name": "low", "source": "Kutu.z", "reduce": "min", "accept": "< 0.06"}],
                              duration=0.35)
            self.assertFalse(ex.passed)
            self.assertEqual(ex.uncertainty()["success"]["failed"], 1)
            self.assertEqual(ex.cause()["causes"][0]["factor"], "environment.Gravity")
            files = ex.regression(os.path.join(tmp, "regression"))["files"]
            self.assertTrue(any(f.endswith("test_regression.py") for f in files))


if __name__ == "__main__":
    unittest.main()
