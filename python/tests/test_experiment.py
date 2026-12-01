"""Experiment specs and results (no server needed: the result folder is written by hand)."""

import json
import math
import os
import sys
import tempfile
from pathlib import Path

# the package beside the tests, as the other test files do (the documented command runs from the repository's root)
sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))

from robotwin.experiment import Experiment, ExperimentResult, Factor, Metric  # noqa: E402


def test_spec_is_what_robotwin_reads():
    exp = Experiment(world="car.rwworld", name="Yük", duration=2, repeats=4, seed=9,
                     factors=[Factor("Plaka.mass", [0.1, 0.4]), Factor("environment.AmbientC", start=0, stop=40, steps=3)],
                     metrics=[Metric("Plaka.distance", "final", "yol")])
    spec = exp.spec()
    assert spec["name"] == "Yük" and spec["repeats"] == 4 and spec["seed"] == 9
    assert spec["factors"][0] == {"target": "Plaka.mass", "values": ["0.1", "0.4"]}
    assert spec["factors"][1] == {"target": "environment.AmbientC", "from": 0.0, "to": 40.0, "steps": 3}
    assert spec["metrics"] == [{"name": "yol", "source": "Plaka.distance", "reduce": "final"}]
    assert spec["worldFile"].endswith("car.rwworld")


def test_a_metric_is_needed():
    try:
        Experiment(world="w.rwworld").spec()
    except ValueError:
        return
    raise AssertionError("no metric should be refused")


def test_result_folder_reads_back():
    folder = Path(tempfile.mkdtemp())
    (folder / "runs.csv").write_text("combination,seed,Plaka.mass,yol,error\n1,3,0.1,1.02,\n1,4,0.1,1.01,\n2,3,0.4,,boom\n", encoding="utf-8")
    (folder / "summary.csv").write_text("combination,Plaka.mass,yol n,yol mean,yol sd,yol ci95_low,yol ci95_high\n1,0.1,2,1.015,0.007,0.95,1.08\n2,0.4,0,,,,\n", encoding="utf-8")
    (folder / "experiment.json").write_text(json.dumps({"factors": [{"target": "Plaka.mass", "values": ["0.1", "0.4"]}]}), encoding="utf-8")
    (folder / "report.md").write_text("# Yük\n", encoding="utf-8")
    r = ExperimentResult.load(folder)
    assert len(r.runs) == 3 and len(r.summary) == 2
    assert r.runs[0]["yol"] == 1.02 and r.runs[0]["seed"] == 3
    assert [x["error"] for x in r.failed] == ["boom"]
    rows = r.metric("yol")
    assert rows[0] == ((0.1,), 1.015, 0.95, 1.08)
    assert math.isnan(rows[1][1])
    assert r.report.startswith("# Yük")


# ---------------------------------------------------------------- run by unittest too (CI runs "unittest discover")

import unittest  # noqa: E402

from robotwin import find_server  # noqa: E402

try:
    find_server()
    HAVE_SERVER = True
except FileNotFoundError:
    HAVE_SERVER = False


@unittest.skipUnless(HAVE_SERVER, "RobotWin.Headless not built")
class ExampleExperimentTests(unittest.TestCase):
    def test_an_example_by_name_with_edits_runs_through_the_api(self):
        exp = Experiment(example="empty", name="Drop", duration=0.4, sample_interval=0.001, repeats=1, firmware=False,
                         edit=[{"op": "add_body", "shape": "box", "size": [0.05, 0.05, 0.05], "position": [0, 0, 1.0], "name": "Cube"}],
                         factors=[Factor("environment.AirDensity", [0])],
                         metrics=[Metric("Cube.z", "time <= 0.5", "half", accept="0.318 .. 0.321", theory=0.31928)])
        self.assertNotIn("worldFile", exp.spec())
        with tempfile.TemporaryDirectory() as out:
            r = exp.run(out)
            self.assertTrue(r.passed, r.runs)
            self.assertEqual(1, len(r.runs))
            self.assertTrue(os.path.isfile(os.path.join(out, "junit.xml")))


def load_tests(loader, tests, pattern):
    """The plain test functions above (pytest's style) as unittest cases too: CI runs unittest discover, which skipped them."""
    suite = unittest.TestSuite()
    for name, fn in sorted(globals().items()):
        if name.startswith("test_") and callable(fn):
            suite.addTest(unittest.FunctionTestCase(fn, description=name))
    suite.addTests(loader.loadTestsFromTestCase(ExampleExperimentTests))
    return suite
