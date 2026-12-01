"""Runs RobotWin Studio's open benchmarks headless and checks them against their expected results.

Each ``*.json`` here is a world (a template by name, with edits) and an experiment whose metrics carry what theory gives
(``theory``) and the range a run must fall in (``accept``). The runner starts a headless server, runs every benchmark through
the API (``world.load``, ``world.edit``, ``experiment.run``) and writes, under ``--out``:

    <benchmark>/          the experiment's own tables (runs.csv, summary.csv, report.md, experiment.json, junit.xml)
    junit.xml             every benchmark's runs as test cases, for CI
    summary.md            every metric: measured, theory, difference, accepted at, passed

    python benchmarks/run.py [--out results] [--only free-fall,pendulum]

Exit code 0 when every run of every benchmark met its criteria, 1 otherwise.

Türkçe: RobotWin Studio'nun açık kıyaslama dünyalarını başsız çalıştırır ve beklenen sonuçlarla karşılaştırır.
"""

from __future__ import annotations

import argparse
import glob
import json
import os
import sys
import xml.etree.ElementTree as ET

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, "..", "python"))

from robotwin import launch  # noqa: E402


def load(names=None):
    """The benchmarks in this folder (by file stem), sorted by name."""
    out = []
    for path in sorted(glob.glob(os.path.join(HERE, "*.json"))):
        stem = os.path.splitext(os.path.basename(path))[0]
        if names and stem not in names:
            continue
        with open(path, encoding="utf-8") as f:
            out.append((stem, json.load(f)))
    return out


def run(out: str, names=None, quiet: bool = False) -> dict:
    """Runs the benchmarks into ``out``; returns {passed, benchmarks: [{name, passed, metrics, took_s}]}."""
    out = os.path.abspath(out)
    os.makedirs(out, exist_ok=True)
    results = []
    suites = ET.Element("testsuites", name="RobotWin Studio benchmarks")
    # the server reads and writes only in its workspace: the output folder
    with launch(firmware=False, extra_args=["--workdir", out]) as server:
        sim = server.client()
        for stem, bench in load(names):
            sim.call("world.load", example=bench["example"], firmware=False)
            if bench.get("edit"):
                sim.call("world.edit", ops=bench["edit"])
            folder = os.path.join(out, stem)
            r = sim.experiment(bench["experiment"], out=folder)
            metrics = []
            for combo in r["combinations"]:
                for m in combo["metrics"]:
                    metrics.append({"levels": combo["levels"], **m})
            results.append({"name": bench["name"], "file": stem, "passed": bool(r["passed"]), "runs": r["runs_total"],
                            "accepted": r["runs_accepted"], "took_s": r["took_s"], "metrics": metrics})
            junit = ET.parse(os.path.join(folder, "junit.xml")).getroot()
            for suite in junit.iter("testsuite"):
                suite.set("name", bench["name"])
                suites.append(suite)
            if not quiet:
                print(("PASS " if r["passed"] else "FAIL ") + bench["name"] + " (%d of %d runs, %.1f s)" % (r["runs_accepted"], r["runs_total"], r["took_s"]))
        sim.close()
    for key in ("tests", "failures", "errors"):
        suites.set(key, str(sum(int(s.get(key, "0")) for s in suites)))
    ET.ElementTree(suites).write(os.path.join(out, "junit.xml"), encoding="utf-8", xml_declaration=True)
    with open(os.path.join(out, "summary.md"), "w", encoding="utf-8") as f:
        f.write(summary(results))
    return {"passed": all(b["passed"] for b in results), "benchmarks": results}


def _n(v) -> str:
    return "–" if v is None else ("%.6g" % v)


def summary(results) -> str:
    """Every benchmark's metrics as a Markdown table: measured mean, theory, difference, criterion, runs passed."""
    lines = ["# RobotWin Studio benchmarks", "", "| Benchmark | Metric | Levels | Measured | Theory | Difference | Accepted at | Passed |",
             "|---|---|---|---|---|---|---|---|"]
    for b in results:
        for m in b["metrics"]:
            levels = ", ".join("%s = %s" % kv for kv in m["levels"].items()) or "–"
            diff = "–" if m.get("difference") is None else "%+.3f %%" % (100 * m["difference"])
            passed = "–" if m.get("passed") is None else "%d/%d" % (m["passed"], m["n"])
            lines.append("| %s | %s | %s | %s | %s | %s | %s | %s |" % (b["name"], m["name"], levels, _n(m.get("mean")), _n(m.get("theory")),
                                                                    diff, m.get("accept") or "–", passed))
    lines += ["", "**%s:** %d of %d benchmarks passed." % ("Passed" if all(b["passed"] for b in results) else "Not passed",
                                                         sum(b["passed"] for b in results), len(results)), ""]
    return "\n".join(lines)


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description="RobotWin Studio benchmarks")
    ap.add_argument("--out", default="benchmark-results")
    ap.add_argument("--only", default="", help="comma-separated file stems (free-fall,pendulum …)")
    a = ap.parse_args(argv)
    r = run(a.out, [s for s in a.only.split(",") if s] or None)
    print(("All benchmarks passed" if r["passed"] else "Some benchmarks failed") + " — " + os.path.join(os.path.abspath(a.out), "summary.md"))
    return 0 if r["passed"] else 1


if __name__ == "__main__":
    sys.exit(main())
