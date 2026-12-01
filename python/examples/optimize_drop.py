"""A design found by optimization, without the app: the height a box must be let go from to land in 0.4 s, searched by
CMA-ES and by Bayesian optimization and set beside free fall's answer (z₀ = 0.03 + ½·g·t², the box's bottom 2.5 cm below
its centre); then the highest drop that still lands within 0.35 s, the criterion as a constraint.

Optimizasyonla bulunan tasarım, uygulama açılmadan: bir kutunun 0,4 s'de inmesi için bırakılması gereken yükseklik, CMA-ES
ve Bayes optimizasyonuyla aranır ve serbest düşüşün yanıtının yanına konur; sonra 0,35 s içinde inen en yüksek bırakma,
ölçüt kısıt olarak.

    python examples/optimize_drop.py [out-folder]
"""

import os
import sys

sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))

from robotwin import launch  # noqa: E402

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(errors="replace")   # a console that cannot show the API's arrows shows "?"

LANDING = {"name": "landing", "source": "Kutu.z", "reduce": "time <= 0.03"}


def spec(method, budget, **more):
    s = {"name": "Drop to 0.4 s (%s)" % method, "duration": 0.6, "sample_interval": 0.002, "firmware": False, "method": method,
         "variables": [{"target": "Kutu.z", "min": 0.3, "max": 2.0}], "metrics": [dict(LANDING)],
         "objective": {"metric": "landing", "goal": "target", "target": 0.4}, "budget": budget}
    s.update(more)
    return s


def main(out: str) -> int:
    out = os.path.abspath(out)
    os.makedirs(out, exist_ok=True)
    theory = 0.03 + 0.5 * 9.81 * 0.4 ** 2
    with launch(example="empty", firmware=False, extra_args=["--workdir", out]) as server:
        sim = server.client()
        sim.edit([{"op": "add_body", "shape": "box", "size": [0.05, 0.05, 0.05], "position": [0, 0, 0.5], "name": "Kutu"}])
        for method, budget in (("cmaes", 36), ("bayes", 12)):
            r = sim.optimize(spec(method, budget), out=os.path.join(out, method))
            best = r["best"]
            print("%-5s %2d trials: z %.4f m, landing %.4f s (free fall: %.4f m)"
                  % (method, r["trials_total"], best["levels"]["Kutu.z"], best["values"]["landing"], theory))

        edge = 0.03 + 0.5 * 9.81 * 0.35 ** 2
        constrained = spec("cmaes", 40, objective={"metric": "height", "goal": "max"},
                           metrics=[dict(LANDING, accept="<= 0.35"), {"name": "height", "source": "Kutu.z", "reduce": "max"}])
        constrained["variables"][0]["start"] = 0.5
        best = sim.optimize(constrained)["best"]
        print("highest drop landing within 0.35 s: %.4f m (the edge: %.4f m)" % (best["levels"]["Kutu.z"], edge))
        sim.close()
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1] if len(sys.argv) > 1 else "out-optimize"))
