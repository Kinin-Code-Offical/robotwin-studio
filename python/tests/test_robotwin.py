"""End-to-end tests: start a headless RobotWin server and drive it through the Python package.

Run from the repository root (after building the headless tool):

    dotnet build tools/RobotWin.Headless -c Debug
    python -m unittest discover -s python/tests -v

Skipped when no server binary is found (set ROBOTWIN_SERVER to point at one).
"""

import itertools
import json
import math
import os
import socket
import sys
import tempfile
import threading
import unittest
import warnings
import xml.etree.ElementTree as ET

sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))

from robotwin import RobotWinClient, RobotWinEnv, RobotWinError, RobotWinWarning, VectorEnv, decode_image, find_server, launch  # noqa: E402
from robotwin.imitation import DemoRecorder, fit_linear_policy, load_demos  # noqa: E402
from robotwin.tasks import hover, line_follow, line_position, obstacle_stop  # noqa: E402
from robotwin.urdf import world_to_urdf  # noqa: E402

try:
    find_server()
    HAVE_SERVER = True
except FileNotFoundError:
    HAVE_SERVER = False


class ClientTests(unittest.TestCase):
    """The client on its own, against a socket that answers like a server."""

    @staticmethod
    def _client(lines):
        ours, theirs = socket.socketpair()
        c = RobotWinClient.__new__(RobotWinClient)
        c.host, c.port, c.timeout = "pair", 0, 5.0
        c._ids = itertools.count(1)
        c._lock = threading.Lock()
        c._sock = ours
        c._buffer = b""
        theirs.sendall("".join(json.dumps(x) + "\n" for x in lines).encode("utf-8"))
        return c, theirs

    def test_a_late_answer_is_not_taken_for_the_next_call(self):
        c, theirs = self._client([{"jsonrpc": "2.0", "id": 99, "result": "late"},
                                  {"jsonrpc": "2.0", "id": 1, "result": "pong"}])
        try:
            self.assertEqual(c.call("ping"), "pong")
        finally:
            c.close()
            theirs.close()

    def test_a_parameter_the_method_does_not_take_is_warned_where_the_script_runs(self):
        c, theirs = self._client([{"jsonrpc": "2.0", "id": 1, "result": {"time": 0.01, "warnings": [
            "'speed' is not a parameter of sim.step; it was not used", "the joint J3 is near its limit"]}}])
        try:
            with warnings.catch_warnings(record=True) as seen:
                warnings.simplefilter("always")
                self.assertEqual(c.call("sim.step", speed=1.0)["time"], 0.01)
            self.assertEqual([str(w.message) for w in seen if issubclass(w.category, RobotWinWarning)],
                             ["'speed' is not a parameter of sim.step; it was not used"])   # the world's own warnings stay in the reply
        finally:
            c.close()
            theirs.close()

    def test_an_error_carries_its_reason(self):
        c, theirs = self._client([{"jsonrpc": "2.0", "id": 1, "error": {
            "code": -32602, "message": "'steps': expected a whole number", "data": {"reason": "invalid_param", "param": "steps"}}}])
        try:
            with self.assertRaises(RobotWinError) as ctx:
                c.call("sim.step", steps=2.5)
            self.assertEqual((ctx.exception.reason, ctx.exception.param), ("invalid_param", "steps"))
        finally:
            c.close()
            theirs.close()


@unittest.skipUnless(HAVE_SERVER, "RobotWin.Headless not built (dotnet build tools/RobotWin.Headless)")
class ApiTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.server = launch()
        cls.sim: RobotWinClient = cls.server.client()

    @classmethod
    def tearDownClass(cls):
        cls.sim.close()
        cls.server.close()

    def test_hello_and_methods(self):
        info = self.sim.call("hello")
        self.assertEqual(info["api_version"], "1.0")
        methods = self.sim.call("methods")
        for m in ("world.load", "sim.step", "sensor.read", "actuator.set", "flight.set", "serial.read", "circuit.part"):
            self.assertIn(m, methods)

    def test_snapshot_restore_and_pushed_events(self):
        # [api-anlik] a run kept and brought back to the bit; a box's impact pushed while the step runs
        self.sim.load(example="empty", seed=2)
        self.sim.call("world.edit", ops=[{"op": "add_body", "shape": "box", "size": [0.05, 0.05, 0.05],
                                           "position": [0, 0, 0.5], "name": "Box"}])
        batches = []
        self.sim.subscribe(callback=batches.append)
        self.sim.step(dt=0.01, steps=20)
        self.sim.snapshot("before")
        at = self.sim.call("object.get_pose", id="Box")
        self.sim.step(dt=0.01, steps=40)
        self.assertTrue(any(e["code"] == "impact" for b in batches for e in b["events"]), batches)
        later = self.sim.call("object.get_pose", id="Box")
        back = self.sim.restore("before")
        self.assertAlmostEqual(back["time"], 0.2, places=9)
        self.assertEqual(self.sim.call("object.get_pose", id="Box"), at)
        self.sim.step(dt=0.01, steps=40)
        self.assertEqual(self.sim.call("object.get_pose", id="Box"), later)
        self.assertTrue(self.sim.unsubscribe())

    def test_deterministic_with_same_seed(self):
        def run(seed):
            self.sim.load(example="car", seed=seed, sensors=[{"type": "imu", "name": "imu", "object": "O1", "accel_noise": 0.05}])
            self.sim.drive(0.15, 0.5)
            r = self.sim.step(dt=0.01, steps=50, observe=["imu", "pose:O1"])
            return r["observation"]

        a, b, c = run(4), run(4), run(5)
        self.assertEqual(a["pose:O1"]["position"], b["pose:O1"]["position"])
        self.assertEqual(a["imu"], b["imu"])
        self.assertNotEqual(a["imu"]["linear_acceleration"], c["imu"]["linear_acceleration"])

    def test_reset_and_exact_time(self):
        self.sim.load(example="car", seed=1)
        p0 = self.sim.get_pose("O1")["position"]
        r = self.sim.step(dt=0.013, steps=7)
        self.assertAlmostEqual(r["time"], 0.091, places=9)
        first = self.sim.step(dt=0.01, steps=20, observe=["pose:O1"])["observation"]["pose:O1"]["position"]
        reset = self.sim.reset()
        self.assertEqual(reset["time"], 0)
        self.assertEqual(self.sim.get_pose("O1")["position"], p0)
        self.sim.step(dt=0.013, steps=7)
        again = self.sim.step(dt=0.01, steps=20, observe=["pose:O1"])["observation"]["pose:O1"]["position"]
        self.assertEqual(first, again)

    def test_set_pose_moves_the_assembly(self):
        self.sim.load(example="car")
        pose = self.sim.set_pose("O1", position=[0.5, -0.2, 0.05], rpy_deg=[0, 0, 45])
        self.assertAlmostEqual(pose["rpy"][2], math.radians(45), places=6)
        wheel = self.sim.get_pose("O4")["position"]
        self.assertLess(math.dist(wheel[:2], [0.5, -0.2]), 0.1)

    def test_lidar_camera_and_obstacles(self):
        self.sim.load(example="car", environment={"obstacles": [{"x": 0.6, "y": 0, "size_x": 0.1, "size_y": 1.0, "height": 0.3}]})
        self.sim.add_sensor("lidar", name="scan", object="O1", offset=[0, 0, 0.05], samples=8)
        self.sim.add_sensor("camera", name="cam", object="O1", offset=[0.08, 0, 0.05], width=20, height=10)
        self.sim.add_sensor("depth", name="depth", object="O1", offset=[0.08, 0, 0.05], width=8, height=4)
        scan = self.sim.read_sensor("scan")
        self.assertEqual(len(scan["ranges"]), 8)
        self.assertGreater(scan["ranges"][4], 0.4)
        self.assertLess(scan["ranges"][4], 0.6)
        img = decode_image(self.sim.read_sensor("cam"))
        self.assertEqual(len(img), 10)
        depth = decode_image(self.sim.read_sensor("depth"))
        self.assertEqual(len(depth[0]), 8)
        self.assertTrue(any(0.3 < float(v) < 0.7 for v in depth[2]))

    def test_quadcopter_arm_and_hold(self):
        self.sim.load(example="quadcopter")
        st = self.sim.flight(mode="altitude", target_altitude=0.6, armed=True)
        self.assertTrue(st["armed"])
        self.sim.step(dt=0.02, steps=200)
        self.assertAlmostEqual(self.sim.flight_status()["altitude"], 0.6, delta=0.15)
        fix = self.sim.read_sensor("gps")
        self.assertAlmostEqual(fix["latitude"], 41.0151, delta=1e-3)

    def test_firmware_serial_and_pins(self):
        self.sim.load(example="obstacle-avoider")
        self.sim.step(dt=0.01, steps=40)
        text = "".join(self.sim.serial_read().values())
        self.assertIn("hazir", text)
        self.sim.enable_firmware(False)
        pin = self.sim.pin_write("D5", "pwm", duty=0.5)
        self.assertTrue(pin["overridden"])
        self.assertAlmostEqual(pin["pwm_duty"], 0.5)
        part = self.sim.part("U3")
        self.assertTrue(part["devices"])

    def test_errors(self):
        with self.assertRaises(RobotWinError) as ctx:
            self.sim.call("no.such.method")
        self.assertEqual(ctx.exception.code, -32601)
        self.sim.load(example="car")
        with self.assertRaises(RobotWinError) as ctx:
            self.sim.read_sensor("nope")
        self.assertEqual(ctx.exception.code, -32002)
        self.assertEqual(ctx.exception.reason, "unknown_sensor")
        with self.assertRaises(RobotWinError) as ctx:
            self.sim.step(dt=0.01, steps=2.5)   # a whole number, not rounded
        self.assertEqual(ctx.exception.code, -32602)
        self.assertEqual(ctx.exception.param, "steps")
        with self.assertRaises(RobotWinError):
            self.sim.flight(armed=True)   # not a quadcopter

    def test_batch(self):
        self.sim.load(example="quadcopter")
        res = self.sim.batch([("flight.arm", {}), ("sim.step", {"dt": 0.01, "steps": 3}), ("sim.status", {})])
        self.assertTrue(res[0]["armed"])
        self.assertAlmostEqual(res[2]["time"], 0.03, places=9)

    def test_urdf_export(self):
        self.sim.load(example="car")
        urdf = world_to_urdf(self.sim.describe(), root="O1")
        root = ET.fromstring(urdf)
        links = {l.get("name") for l in root.findall("link")}
        self.assertIn("O1", links)
        self.assertIn("O2_shaft", links)
        self.assertEqual(len(root.findall("joint")), len(links) - 1)   # a tree

    def test_urdf_joints_stand_where_they_do(self):
        # a door turned in the world, hung on its frame by its edge, 0 to 60 degrees; written both ways
        self.sim.load(example="empty")
        self.sim.edit([{"op": "add_body", "shape": "box", "name": "frame", "size": [0.02, 0.02, 0.2], "position": [0.3, 0.1, 0.1], "fixed": True},
                       {"op": "add_body", "shape": "box", "name": "door", "size": [0.2, 0.02, 0.2], "position": [0.42, 0.1, 0.1], "rpy_deg": [0, 0, 180]},
                       {"op": "join", "a": "door", "b": "frame", "kind": "hinge", "anchor": [0.315, 0.1, 0.2], "axis": [0, 0, 1]}])
        described = self.sim.describe()
        hinge = next(j for j in described["joints"] if j["kind"] == "hinge")
        hinge["lower"], hinge["upper"] = 0.0, 60.0
        door = hinge["child"]
        for text, offset in ((world_to_urdf(described, root=hinge["parent"]), (0.015, 0.0)), (self.sim.export_urdf()["urdf"], (0.015, 0.0))):
            root = ET.fromstring(text)
            joint = next(j for j in root.findall("joint") if j.get("type") in ("revolute", "continuous"))
            x, y, z = (float(v) for v in joint.find("origin").get("xyz").split())
            self.assertAlmostEqual(x, offset[0], places=6)   # on the frame's edge, not at the door's middle
            self.assertAlmostEqual(y, offset[1], places=6)
            link = next(ln for ln in root.findall("link") if ln.get("name") == joint.find("child").get("link"))
            shift = [float(v) for v in link.find("visual/origin").get("xyz").split()]
            self.assertAlmostEqual(shift[0], -0.105, places=6)   # the door's middle from its hinge, in the door's own turned frame
        limit = next(j for j in ET.fromstring(world_to_urdf(described, root=hinge["parent"])).findall("joint") if j.get("name") == hinge["id"]).find("limit")
        self.assertAlmostEqual(float(limit.get("lower")), 0)
        self.assertAlmostEqual(float(limit.get("upper")), 1.0472, places=4)
        self.assertEqual(door, next(o["id"] for o in described["objects"] if o["name"] == "door"))

    def test_a_joint_is_set_driven_and_read(self):
        self.sim.load(example="empty")
        self.sim.edit([{"op": "add_body", "shape": "box", "name": "frame", "size": [0.02, 0.02, 0.2], "position": [0.3, 0.1, 0.1], "fixed": True},
                       {"op": "add_body", "shape": "box", "name": "door", "size": [0.2, 0.02, 0.2], "position": [0.42, 0.1, 0.1]},
                       {"op": "join", "a": "door", "b": "frame", "name": "Hinge", "kind": "hinge", "anchor": [0.315, 0.1, 0.2], "axis": [0, 0, 1]}])
        self.sim.edit([{"op": "joint", "joint": "Hinge", "lower": 0, "upper": 60, "motor": {"target": 20, "max_force": 5}}])
        told = next(j for j in self.sim.describe()["joints"] if j.get("name") == "Hinge")
        self.assertEqual((told["lower"], told["upper"], told["motor"]), (0, 60, {"mode": "position", "target": 20, "max_force": 5}))
        self.sim.step(0.005, steps=200)
        self.assertAlmostEqual(self.sim.joints("Hinge")[0]["angle_deg"], 20, delta=0.1)
        self.assertEqual(self.sim.joint_target("Hinge", 45)["target"], 45)
        self.sim.step(0.005, steps=200)
        self.assertAlmostEqual(self.sim.joints()[0]["angle_deg"], 45, delta=0.1)

    def test_parts_worked_by_hand(self):
        self.sim.load(example="empty", world=True)
        self.sim.edit([{"op": "add_part", "part": "button", "name": "Start", "position": [0, 0, 0]},
                       {"op": "add_part", "part": "potentiometer", "name": "Speed", "position": [0.1, 0, 0]}])
        self.assertEqual({c["name"]: (c["kind"], c["value"]) for c in self.sim.controls()}, {"Start": ("button", False), "Speed": ("knob", 0.5)})
        self.assertTrue(self.sim.control("Start", True)["value"])
        self.assertAlmostEqual(self.sim.control("Speed", 0.2)["value"], 0.2)
        self.assertTrue(self.sim.call("switch.get", id="Start")["closed"])


@unittest.skipUnless(HAVE_SERVER, "RobotWin.Headless not built")
class EnvTests(unittest.TestCase):
    def test_env_reset_step_and_spaces(self):
        env = RobotWinEnv(obstacle_stop())
        try:
            obs, info = env.reset(seed=3)
            self.assertEqual(len(obs), env.observation_space.shape[0])
            obs2, reward, term, trunc, info = env.step([0.2, 0.0])
            self.assertEqual(len(obs2), 8)
            self.assertIsInstance(reward, float)
            self.assertAlmostEqual(info["time"], 0.05, places=9)
            # Same seed → same start.
            a, _ = env.reset(seed=3)
            b, _ = env.reset(seed=3)
            self.assertEqual(list(map(float, a)), list(map(float, b)))
        finally:
            env.close()

    def test_line_task_sees_the_line(self):
        env = RobotWinEnv(line_follow())
        try:
            obs, info = env.reset(seed=0)
            self.assertFalse(math.isnan(line_position(info["raw"])), "the car must start on the line")
        finally:
            env.close()

    def test_vector_env(self):
        with VectorEnv(hover(), 2) as venv:
            obs, infos = venv.reset()
            self.assertEqual(len(obs), 2)
            obs, rewards, terms, truncs, infos = venv.step([[0.6, 0, 0, 0], [0.6, 0, 0, 0]])
            self.assertEqual(len(rewards), 2)

    def test_demo_recording_and_cloning(self):
        with tempfile.TemporaryDirectory() as d:
            path = os.path.join(d, "demos.jsonl")
            with DemoRecorder(path, {"task": "unit"}) as rec:
                for ep in range(2):
                    for t in range(20):
                        x = [t / 20.0, ep]
                        rec.record(x, [2 * x[0] - x[1] + 0.5], reward=1.0, truncated=t == 19)
            demos = load_demos(path)
            self.assertEqual(len(demos), 2)
            policy = fit_linear_policy(demos)
            self.assertAlmostEqual(policy([0.5, 1.0])[0], 0.5, places=3)
            with open(path, encoding="utf-8") as f:
                self.assertEqual(json.loads(f.readline())["format"], "robotwin.demos")


if __name__ == "__main__":
    unittest.main()
