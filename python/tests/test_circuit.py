"""A circuit built through the API: parts joined pin to pin, its netlist, run, saved as a project.

    python -m unittest discover -s python/tests -v
"""

import os
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))

from robotwin import RobotWinError, find_server, launch  # noqa: E402

try:
    find_server()
    HAVE_SERVER = True
except FileNotFoundError:
    HAVE_SERVER = False

LED = [{"op": "add_part", "part": "bat-9v"},
       {"op": "add_part", "part": "resistor", "params": {"resistance": "470"}},
       {"op": "add_part", "part": "led5-red"},
       {"op": "connect", "a": "BT1.+", "b": "R1.A"},
       {"op": "connect", "a": "R1.B", "b": "D1.A", "net": "LED_A"},
       {"op": "net", "pins": ["D1.K", "BT1.-"], "name": "GND"}]


@unittest.skipUnless(HAVE_SERVER, "RobotWin.Headless not built")
class CircuitTests(unittest.TestCase):
    def test_a_makers_subcircuit_is_placed_and_goes_with_the_project(self):
        with tempfile.TemporaryDirectory() as work:
            with open(os.path.join(work, "divider.lib"), "w", encoding="utf-8") as f:
                f.write("* a divider\n.subckt DIV IN OUT COM\nR1 IN OUT 3k\nR2 OUT COM 1k\n.ends\n")
            circuit = [{"op": "add_part", "part": "bat-9v", "params": {"internal": "0"}}, {"op": "add_part", "part": "spice-div", "ref": "U1"},
                       {"op": "connect", "a": "BT1.+", "b": "U1.IN", "net": "VIN"}, {"op": "net", "pins": ["U1.COM", "BT1.-"], "name": "GND"},
                       {"op": "net", "pins": ["U1.OUT"], "name": "VOUT"}]
            for run in range(2):   # the second server never saw the library
                with launch(firmware=False, extra_args=["--workdir", work]) as server:
                    sim = server.client()
                    if run == 0:
                        self.assertEqual("added", sim.import_parts("divider.lib", dry_run=True)["parts"][0]["state"])
                        got = sim.import_parts(["divider.lib"])
                        self.assertEqual([("spice-div", "added", ["IN", "OUT", "COM"])], [(p["id"], p["state"], p["pins"]) for p in got["parts"]])
                        self.assertEqual("same", sim.import_parts("divider.lib")["parts"][0]["state"])
                        sim.new_circuit("Divider")
                        sim.circuit_edit(circuit)
                        sim.save_circuit("divider.rwproj")
                    sim.load(path=os.path.join(work, "divider.rwproj"), firmware=False)
                    sim.step(dt=0.01)
                    self.assertAlmostEqual(0.25, sim.voltage("VOUT") / sim.voltage("VIN"), places=4)
                    sim.close()

    def test_a_battery_lights_an_led_built_pin_to_pin(self):
        with tempfile.TemporaryDirectory() as work:
            with launch(firmware=False, extra_args=["--workdir", work]) as server:
                sim = server.client()
                sim.new_circuit("LED")
                draft = sim.circuit_edit(LED)
                self.assertEqual(["BT1", "R1", "D1", "N1", "LED_A", "GND"], draft["results"])
                nets = {n["name"]: sorted(n["pins"]) for n in draft["nets"]}
                self.assertEqual(["BT1.-", "D1.K"], nets["GND"])
                self.assertEqual([], draft["unconnected"])

                sim.run_circuit(firmware=False)
                sim.step(dt=0.01, steps=5)
                supply, anode = sim.voltage("N1"), sim.voltage("LED_A")
                self.assertGreater(supply, 8.0)
                self.assertAlmostEqual(0.015, (supply - anode) / 470, delta=0.003)   # about 15 mA through the LED

                # a short between two named nets is refused, and the draft stays as it was
                sim.circuit_edit([{"op": "net", "pin": "BT1.+", "name": "VBAT"}])
                with self.assertRaises(RobotWinError) as e:
                    sim.circuit_edit([{"op": "add_part", "part": "resistor"}, {"op": "connect", "a": "BT1.+", "b": "D1.K"}])
                self.assertEqual("net_conflict", e.exception.reason)
                self.assertEqual(3, len(sim.circuit_netlist()["parts"]))

                path = sim.save_circuit("led.rwproj")
                self.assertTrue(os.path.isfile(path))
                sim.load(path=path, firmware=False)
                self.assertEqual("circuit", sim.status()["kind"])
                sim.close()


if __name__ == "__main__":
    unittest.main()
