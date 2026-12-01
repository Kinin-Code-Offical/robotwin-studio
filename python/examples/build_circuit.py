"""A circuit built through the API, pin to pin, without the app: a 9 V battery, a resistor and a red LED. It is checked as
a netlist, run, measured against Ohm's law, saved as a project the app opens, changed, and the change read back in the
project's own words.

Devreyi API'den pinden pine kurmak, uygulama açılmadan: 9 V pil, direnç ve kırmızı LED. Netlist olarak denetlenir,
çalıştırılır, Ohm yasasıyla karşılaştırılır, uygulamanın açtığı bir proje olarak kaydedilir, değiştirilir ve değişiklik
projenin kendi sözleriyle okunur.

    python examples/build_circuit.py [out-folder]
"""

import os
import sys

sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))

from robotwin import launch  # noqa: E402

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(errors="replace")   # a console that cannot show the API's arrows shows "?"

PARTS = [
    {"op": "add_part", "part": "bat-9v"},
    {"op": "add_part", "part": "resistor", "params": {"resistance": "470"}},
    {"op": "add_part", "part": "led5-red"},
    {"op": "connect", "a": "BT1.+", "b": "R1.A"},
    {"op": "connect", "a": "R1.B", "b": "D1.A", "net": "LED_A"},
    {"op": "net", "pins": ["D1.K", "BT1.-"], "name": "GND"},
]


def main(out: str) -> int:
    out = os.path.abspath(out)
    os.makedirs(out, exist_ok=True)
    with launch(firmware=False, extra_args=["--workdir", out]) as server:
        sim = server.client()
        sim.new_circuit("LED")
        draft = sim.circuit_edit(PARTS)
        for net in draft["nets"]:
            print("net %-6s %s" % (net["name"], ", ".join(net["pins"])))
        if draft["unconnected"] or [e for e in draft["erc"] if e["severity"] == "error"]:
            print("not wired through:", draft["unconnected"], draft["erc"])
            return 1

        sim.run_circuit(firmware=False)
        sim.step(dt=0.01, steps=5)
        supply, anode = sim.voltage("N1"), sim.voltage("LED_A")
        current = (supply - anode) / 470
        print("battery %.3f V, LED anode %.3f V: %.1f mA through 470 ohm" % (supply, anode, current * 1000))

        a = sim.save_circuit("led.rwproj")
        sim.circuit_edit([{"op": "set", "ref": "R1", "params": {"resistance": "1k"}}])
        b = sim.save_circuit("led-1k.rwproj")
        for change in sim.call("project.diff", a=a, b=b)["changes"]:
            print("%s %s: %s" % (change["kind"], change["subject"], change["detail"]))
        sim.close()
    print("saved:", a, b)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1] if len(sys.argv) > 1 else "out-circuit"))
