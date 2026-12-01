"""The paper-drop experiment, start to finish without the app: an A4 sheet let go 1.5 m up at three tips, each run judged by
when it lands, how far its air rocks it and whether it lies still and flat after; then its fall recorded and written as one
HTML page with the experiment's verdict, the replay as a moving picture and the sheet's air (lift, drag, tilt).

Kâğıt düşürme deneyi, uygulama açılmadan baştan sona: 1,5 m'den üç ayrı eğimle bırakılan A4 kâğıt; her koşu inişine,
havanın onu ne kadar salladığına ve sonunda düz ve durgun yatıp yatmadığına göre değerlendirilir; sonra düşüşü kaydedilir
ve deneyin kararı, oynatmanın videosu ve kâğıdın havasıyla (kaldırma, sürükleme, eğim) tek bir HTML sayfası yazılır.

    python examples/paper_drop.py [out-folder]
"""

import os
import sys

sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))

from robotwin import launch  # noqa: E402

SHEET = "A4 kâğıt (80 g/m²)"   # the template's sheet, by its name in the world

# A flat sheet at its terminal speed (about 1.06 m/s) takes 1.43 s for 1.5 m: rocking in its own air it takes longer.
SPEC = {
    "name": "A4 paper drop",
    "duration": 5.0,   # a sheet landing as it drifts skates on its air for a while before it lies still
    "sample_interval": 0.005,
    "repeats": 1,
    "firmware": False,
    "factors": [{"target": SHEET + ".pitch", "values": [8, 9, 10]}],
    "metrics": [
        {"name": "landing (s)", "source": SHEET + ".z", "reduce": "time <= 0.01", "accept": "1.43 .. 3"},
        {"name": "largest tilt (°)", "source": SHEET + ".tilt", "reduce": "max", "accept": "> 12"},
        {"name": "speed at the end (m/s)", "source": SHEET + ".speed", "reduce": "final", "accept": "<= 0.01"},
        {"name": "tilt at the end (°)", "source": SHEET + ".tilt", "reduce": "final", "accept": "<= 1"},
    ],
}


def main(out: str) -> int:
    out = os.path.abspath(out)
    os.makedirs(out, exist_ok=True)
    # the server reads and writes files only in its workspace: the output folder
    with launch(example="kagit-dusurme", firmware=False, extra_args=["--workdir", out]) as server, server.client() as sim:
        result = sim.experiment(SPEC, out=os.path.join(out, "experiment"))
        for run in result["runs"]:
            values = ", ".join(f"{k} {v:.3g}" if v is not None else f"{k} –" for k, v in run["values"].items())
            print(run["levels"], values, "passed" if run["accepted"] else "missed: " + (run["missed"] or run["error"] or ""))

        # the template's tip (8°), every channel recorded as the render does, until it lies still after skating on its air;
        # "fast" steps the physics as the experiment's runs do (1 ms), so the recording is the run the table judged
        sim.analysis(seconds=SPEC["duration"], accuracy="fast", rate=100)
        page = sim.export(os.path.join(out, "paper-drop.html"), video={"fps": 20, "width": 480, "height": 360})
        print("report:", page["path"])
        print("passed" if result["passed"] else "not passed", f"({result['runs_accepted']} of {result['runs_total']} runs)")
    return 0 if result["passed"] else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1] if len(sys.argv) > 1 else "paper-drop"))
