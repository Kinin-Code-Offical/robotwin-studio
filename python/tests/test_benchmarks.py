"""The open benchmarks (benchmarks/*.json): every world run headless and checked against its expected results.

    python -m unittest discover -s python/tests -v
"""

import os
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET

ROOT = os.path.join(os.path.dirname(__file__), "..", "..")
sys.path.insert(0, os.path.join(ROOT, "python"))
sys.path.insert(0, os.path.join(ROOT, "benchmarks"))

from robotwin import find_server  # noqa: E402

try:
    find_server()
    HAVE_SERVER = True
except FileNotFoundError:
    HAVE_SERVER = False


@unittest.skipUnless(HAVE_SERVER, "RobotWin.Headless not built")
class BenchmarkTests(unittest.TestCase):
    def test_every_benchmark_meets_its_expected_results(self):
        import run as benchmarks   # benchmarks/run.py
        with tempfile.TemporaryDirectory() as out:
            r = benchmarks.run(out, quiet=True)
            failed = [b["name"] for b in r["benchmarks"] if not b["passed"]]
            self.assertFalse(failed, "failed: %s; see %s" % (failed, os.path.join(out, "summary.md")))
            self.assertGreaterEqual(len(r["benchmarks"]), 4)
            # one JUnit file for CI, with every run of every benchmark
            suites = ET.parse(os.path.join(out, "junit.xml")).getroot()
            self.assertEqual(sum(b["runs"] for b in r["benchmarks"]), int(suites.get("tests")))
            self.assertEqual("0", suites.get("failures"))
            with open(os.path.join(out, "summary.md"), encoding="utf-8") as f:
                self.assertIn("Passed:", f.read())
            # where theory gives a number, the measurement is within half a percent of it
            for b in r["benchmarks"]:
                for m in b["metrics"]:
                    if m.get("difference") is not None:
                        self.assertLess(abs(m["difference"]), 0.005, (b["name"], m["name"], m["difference"]))


if __name__ == "__main__":
    unittest.main()
