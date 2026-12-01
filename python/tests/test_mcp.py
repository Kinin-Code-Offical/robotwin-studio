"""The MCP server: its protocol against a stand-in simulator, then end to end over stdio with a headless server.

    python -m unittest discover -s python/tests -v

The end-to-end test is skipped when no server binary is found (set ROBOTWIN_SERVER to point at one).
"""

import base64
import io
import json
import os
import struct
import subprocess
import sys
import threading
import unittest
import urllib.error
import urllib.request

sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))

from robotwin import RobotWinError, find_server  # noqa: E402
from robotwin.mcp import PROTOCOLS, TOOLS, McpServer, http_server  # noqa: E402

try:
    find_server()
    HAVE_SERVER = True
except FileNotFoundError:
    HAVE_SERVER = False


class FakeSim:
    """Answers like the API and remembers the calls."""

    def __init__(self):
        self.calls = []
        self.closed = False

    def call(self, method, **params):
        self.calls.append((method, params))
        if method == "sensor.read":
            rgb = bytes([255, 0, 0, 0, 255, 0])
            return {"cam": {"width": 2, "height": 1, "encoding": "rgb8", "data": base64.b64encode(rgb).decode()},
                    "imu": {"yaw": 0.5}}
        if method == "analysis.channel":
            return {"time": [0, 0.1, 0.2], "every": 1, "channels": [
                {"name": "body/O1/pz", "label": "Kutu z", "unit": "m", "values": [0.5, 0.45, 0.3], "min": 0.3, "max": 0.5, "mean": 0.42, "last": 0.3}]}
        if method == "object.get_pose" and params.get("id") == "NOPE":
            raise RobotWinError(-32004, "No object 'NOPE'", method, {"reason": "unknown_object"})
        return {"method": method, "params": params}

    def close(self):
        self.closed = True


def request(server, method, params=None, id_=1):
    msg = {"jsonrpc": "2.0", "id": id_, "method": method}
    if params is not None:
        msg["params"] = params
    return server.handle(msg)


class ProtocolTests(unittest.TestCase):
    def setUp(self):
        self.sim = FakeSim()
        self.made = 0

        def connect():
            self.made += 1
            return self.sim

        self.server = McpServer(connect, log=lambda m: None)

    def test_initialize_agrees_a_version_and_offers_tools(self):
        r = request(self.server, "initialize", {"protocolVersion": "2025-03-26", "capabilities": {}, "clientInfo": {"name": "t"}})["result"]
        self.assertEqual("2025-03-26", r["protocolVersion"])
        self.assertIn("tools", r["capabilities"])
        self.assertEqual("robotwin", r["serverInfo"]["name"])
        newer = request(self.server, "initialize", {"protocolVersion": "2099-01-01"})["result"]
        self.assertEqual(PROTOCOLS[0], newer["protocolVersion"])
        self.assertEqual(0, self.made, "the simulator starts on the first tool call, not at initialize")

    def test_resources_hold_the_api_and_the_guides(self):
        caps = request(self.server, "initialize", {"protocolVersion": PROTOCOLS[0]})["result"]["capabilities"]
        self.assertIn("resources", caps)
        self.assertIn("prompts", caps)
        listed = {r["uri"]: r for r in request(self.server, "resources/list")["result"]["resources"]}
        self.assertIn("robotwin://api/methods", listed)
        self.assertIn("robotwin://docs/ai-agents", listed)   # a source checkout has the guides
        self.assertEqual(0, self.made, "listing starts no simulator")
        text = request(self.server, "resources/read", {"uri": "robotwin://docs/ai-agents"})["result"]["contents"][0]["text"]
        self.assertIn("AI agents", text)
        live = request(self.server, "resources/read", {"uri": "robotwin://api/methods"})["result"]["contents"][0]
        self.assertEqual("text/plain", live["mimeType"])
        self.assertEqual(("methods", {}), self.sim.calls[-1])
        schema = request(self.server, "resources/read", {"uri": "robotwin://api/schema"})["result"]["contents"][0]
        self.assertEqual("application/schema+json", schema["mimeType"])
        self.assertEqual(("api.schema", {}), self.sim.calls[-1])
        self.assertEqual(-32002, request(self.server, "resources/read", {"uri": "robotwin://nothing"})["error"]["code"])

    def test_prompts_give_a_whole_experiment_and_a_diagnosis(self):
        names = [p["name"] for p in request(self.server, "prompts/list")["result"]["prompts"]]
        self.assertEqual(["experiment", "diagnose"], names)
        got = request(self.server, "prompts/get", {"name": "experiment", "arguments": {"world": "sarkac", "question": "What is its period?"}})["result"]
        text = got["messages"][0]["content"]["text"]
        self.assertIn("sarkac", text)
        self.assertIn("What is its period?", text)
        self.assertIn("run_experiment", text)
        self.assertIn("world", request(self.server, "prompts/get", {"name": "experiment", "arguments": {"question": "?"}})["error"]["message"])

    def test_notifications_get_no_answer(self):
        self.assertIsNone(self.server.handle({"jsonrpc": "2.0", "method": "notifications/initialized"}))
        self.assertIsNone(self.server.handle({"jsonrpc": "2.0", "method": "notifications/cancelled", "params": {"requestId": 3}}))

    def test_tools_are_listed_with_schemas(self):
        tools = request(self.server, "tools/list")["result"]["tools"]
        names = [t["name"] for t in tools]
        self.assertEqual([t.name for t in TOOLS], names)
        for t in tools:
            self.assertEqual("object", t["inputSchema"]["type"], t["name"])
            self.assertTrue(t["description"])
        for wanted in ("load_world", "step", "read_sensors", "set_actuator", "events", "call"):
            self.assertIn(wanted, names)

    def test_a_tool_calls_the_api(self):
        r = request(self.server, "tools/call", {"name": "load_world", "arguments": {"example": "factory-cell", "seed": 3}})["result"]
        self.assertFalse(r["isError"])
        self.assertEqual(("world.load", {"example": "factory-cell", "seed": 3}), self.sim.calls[-1])
        self.assertEqual("world.load", json.loads(r["content"][0]["text"])["method"])
        request(self.server, "tools/call", {"name": "step", "arguments": {"seconds": 0.5, "dt": 0.01, "observe": ["pose:O1"]}})
        self.assertEqual(("sim.step", {"dt": 0.01, "steps": 50, "observe": ["pose:O1"]}), self.sim.calls[-1])
        request(self.server, "tools/call", {"name": "call", "arguments": {"method": "machine.get", "params": {"id": "O3"}}})
        self.assertEqual(("machine.get", {"id": "O3"}), self.sim.calls[-1])
        self.assertEqual(1, self.made, "one simulator for the session")

    def test_a_circuit_is_built_and_run(self):
        ops = [{"op": "add_part", "part": "resistor"}, {"op": "connect", "a": "R1.A", "b": "R1.B"}]
        request(self.server, "tools/call", {"name": "build_circuit", "arguments": {"title": "Test", "ops": ops}})
        self.assertEqual([("circuit.new", {"title": "Test"}), ("circuit.edit", {"ops": ops})], self.sim.calls[-2:])
        request(self.server, "tools/call", {"name": "build_circuit", "arguments": {"keep": True}})
        self.assertEqual(("circuit.netlist", {}), self.sim.calls[-1])
        request(self.server, "tools/call", {"name": "run_circuit", "arguments": {"save": "a.rwproj", "seed": 2}})
        self.assertEqual([("circuit.save", {"path": "a.rwproj"}), ("circuit.run", {"seed": 2})], self.sim.calls[-2:])
        request(self.server, "tools/call", {"name": "compare_versions", "arguments": {"a": "a.rwproj", "b": "b.rwproj"}})
        self.assertEqual(("project.diff", {"a": "a.rwproj", "b": "b.rwproj"}), self.sim.calls[-1])

    def test_a_design_is_optimized_and_a_run_summarised(self):
        spec = {"variables": [{"target": "Kutu.z", "min": 0.3, "max": 2}], "objective": {"metric": "landing", "goal": "min"}}
        request(self.server, "tools/call", {"name": "optimize_design", "arguments": {"spec": spec, "out": "opt"}})
        self.assertEqual(("experiment.optimize", {"spec": spec, "out": "opt"}), self.sim.calls[-1])
        request(self.server, "tools/call", {"name": "run_summary", "arguments": {"language": "tr"}})
        self.assertEqual(("analysis.summary", {"language": "tr"}), self.sim.calls[-1])

    def test_a_camera_frame_comes_back_as_a_picture(self):
        r = request(self.server, "tools/call", {"name": "read_sensors", "arguments": {"names": ["cam", "imu"]}})["result"]
        text, picture = r["content"][0], r["content"][1]
        reading = json.loads(text["text"])
        self.assertNotIn("data", reading["cam"])
        self.assertEqual(1, reading["cam"]["picture"])
        self.assertEqual(0.5, reading["imu"]["yaw"])
        self.assertEqual("image/png", picture["mimeType"])
        png = base64.b64decode(picture["data"])
        self.assertEqual(b"\x89PNG\r\n\x1a\n", png[:8])
        self.assertEqual((2, 1), struct.unpack(">II", png[16:24]))

    def test_a_plot_is_a_picture_with_its_legend_in_text(self):
        r = request(self.server, "tools/call", {"name": "plot_channels", "arguments": {"names": ["body/O1/pz"], "to": 0.2}})["result"]
        self.assertFalse(r["isError"])
        self.assertEqual(("analysis.channel", {"names": ["body/O1/pz"], "max": 600, "to": 0.2}), self.sim.calls[-1])
        text, picture = r["content"]
        self.assertIn("blue: Kutu z (body/O1/pz) [m]", text["text"])
        self.assertEqual("image/png", picture["mimeType"])
        self.assertEqual(b"\x89PNG", base64.b64decode(picture["data"])[:4])

    def test_errors_say_why(self):
        r = request(self.server, "tools/call", {"name": "get_pose", "arguments": {"id": "NOPE"}})["result"]
        self.assertTrue(r["isError"])
        self.assertIn("unknown_object", r["content"][0]["text"])
        bad_step = request(self.server, "tools/call", {"name": "step", "arguments": {"seconds": float("inf")}})["result"]
        self.assertTrue(bad_step["isError"])
        self.assertEqual(-32602, request(self.server, "tools/call", {"name": "fly_to_the_moon", "arguments": {}})["error"]["code"])
        self.assertEqual(-32602, request(self.server, "tools/call", {"name": "get_pose", "arguments": {}})["error"]["code"])
        self.assertEqual(-32601, request(self.server, "completion/complete")["error"]["code"])

    def test_a_simulator_that_does_not_start_is_an_error_not_a_crash(self):
        def broken():
            raise RuntimeError("RobotWin server did not start")

        server = McpServer(broken, log=lambda m: None)
        r = request(server, "tools/call", {"name": "status", "arguments": {}})["result"]
        self.assertTrue(r["isError"])
        self.assertIn("not reachable", r["content"][0]["text"])

    def test_stdio_lines_in_lines_out_and_the_simulator_closes_at_the_end(self):
        lines = [
            {"jsonrpc": "2.0", "id": 1, "method": "initialize", "params": {"protocolVersion": "2025-06-18"}},
            {"jsonrpc": "2.0", "method": "notifications/initialized"},
            {"jsonrpc": "2.0", "id": 2, "method": "tools/call", "params": {"name": "status", "arguments": {}}},
        ]
        stdin = io.BytesIO(b"".join(json.dumps(x).encode() + b"\n" for x in lines) + b"not json\n")
        stdout = io.BytesIO()
        self.server.serve(stdin, stdout)
        answers = [json.loads(x) for x in stdout.getvalue().splitlines()]
        self.assertEqual([1, 2, None], [a.get("id") for a in answers])
        self.assertEqual(-32700, answers[2]["error"]["code"])
        self.assertTrue(self.sim.closed)


class HttpTests(unittest.TestCase):
    """[ai-mcp-uzak] The same server over streamable HTTP: a token, a session per client, browsers from elsewhere refused."""

    def setUp(self):
        self.sims = []

        def make():
            sim = FakeSim()
            self.sims.append(sim)
            return McpServer(lambda: sim, log=lambda m: None)

        self.httpd = http_server(make, "127.0.0.1", 0, token="s3cret", max_sessions=2, log=lambda m: None)
        self.url = "http://127.0.0.1:%d/mcp" % self.httpd.server_address[1]
        self.thread = threading.Thread(target=self.httpd.serve_forever, daemon=True)
        self.thread.start()

    def tearDown(self):
        self.httpd.shutdown()
        self.httpd.server_close()
        self.httpd.close_sessions()

    def post(self, body, session=None, token="s3cret", headers=None, method="POST", url=None):
        data = None if body is None else json.dumps(body).encode()
        req = urllib.request.Request(url or self.url, data=data, method=method)
        req.add_header("Content-Type", "application/json")
        req.add_header("Accept", "application/json, text/event-stream")
        if token:
            req.add_header("Authorization", "Bearer " + token)
        if session:
            req.add_header("Mcp-Session-Id", session)
        for k, v in (headers or {}).items():
            req.add_header(k, v)
        try:
            with urllib.request.urlopen(req, timeout=10) as r:
                raw = r.read()
                return r.status, dict(r.headers), json.loads(raw) if raw else None
        except urllib.error.HTTPError as e:
            raw = e.read()
            return e.code, dict(e.headers), json.loads(raw) if raw else None

    def test_a_client_opens_a_session_and_calls_a_tool(self):
        init = {"jsonrpc": "2.0", "id": 1, "method": "initialize", "params": {"protocolVersion": "2025-06-18", "capabilities": {}}}
        self.assertEqual(401, self.post(init, token=None)[0])
        self.assertEqual(401, self.post(init, token="wrong")[0])
        code, headers, answer = self.post(init)
        self.assertEqual(200, code)
        sid = headers["Mcp-Session-Id"]
        self.assertEqual("2025-06-18", answer["result"]["protocolVersion"])

        self.assertEqual(202, self.post({"jsonrpc": "2.0", "method": "notifications/initialized"}, sid)[0])
        call = {"jsonrpc": "2.0", "id": 2, "method": "tools/call", "params": {"name": "status", "arguments": {}}}
        code, _, answer = self.post(call, sid)
        self.assertEqual(200, code)
        self.assertFalse(answer["result"]["isError"])
        self.assertEqual(("sim.status", {}), self.sims[0].calls[-1])

        self.assertEqual(400, self.post(call)[0], "no session id")
        self.assertEqual(404, self.post(call, "nope")[0])
        self.assertEqual(405, self.post(None, sid, method="GET")[0])
        self.assertEqual(404, self.post(call, sid, url=self.url.replace("/mcp", "/other"))[0])
        self.assertEqual(403, self.post(call, sid, headers={"Origin": "https://evil.example"})[0])
        self.assertEqual(200, self.post(call, sid, headers={"Origin": "http://localhost:3000"})[0])
        self.assertEqual(400, self.post(call, sid, headers={"MCP-Protocol-Version": "1999-01-01"})[0])

        # a second client gets its own simulator; a third is one too many
        sid2 = self.post(init)[1]["Mcp-Session-Id"]
        self.assertNotEqual(sid, sid2)
        self.assertEqual(503, self.post(init)[0])

        # closing a session closes its simulator, and the session is gone
        self.assertEqual(200, self.post(None, sid, method="DELETE")[0])
        self.assertTrue(self.sims[0].closed)
        self.assertEqual(404, self.post(call, sid)[0])
        self.assertEqual(200, self.post(init)[0], "a place came free")

    def test_off_this_computer_it_needs_a_token(self):
        from robotwin.mcp import main
        self.assertEqual(2, main(["--http", "0.0.0.0:0"]))


@unittest.skipUnless(HAVE_SERVER, "RobotWin.Headless not built")
class EndToEndTests(unittest.TestCase):
    def test_an_mcp_client_loads_steps_and_sees_through_a_camera(self):
        env = dict(os.environ, PYTHONPATH=os.path.join(os.path.dirname(__file__), ".."))
        p = subprocess.Popen([sys.executable, "-m", "robotwin.mcp", "--no-firmware"], stdin=subprocess.PIPE,
                             stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, env=env)
        try:
            ids = iter(range(1, 100))

            def ask(method, params):
                i = next(ids)
                p.stdin.write(json.dumps({"jsonrpc": "2.0", "id": i, "method": method, "params": params}).encode() + b"\n")
                p.stdin.flush()
                answer = json.loads(p.stdout.readline())
                self.assertEqual(i, answer["id"])
                return answer["result"]

            def tool(name, **arguments):
                r = ask("tools/call", {"name": name, "arguments": arguments})
                self.assertFalse(r["isError"], r["content"][0]["text"])
                return r

            ask("initialize", {"protocolVersion": "2025-06-18", "capabilities": {}, "clientInfo": {"name": "test"}})
            described = json.loads(tool("load_world", example="car")["content"][0]["text"])
            self.assertTrue(described)
            stepped = json.loads(tool("step", seconds=0.2)["content"][0]["text"])
            self.assertAlmostEqual(0.2, stepped["time"], places=3)
            tool("call", method="sensor.add", params={"type": "camera", "name": "cam", "object": "O1", "width": 16, "height": 12})
            seen = tool("read_sensors", names=["cam"])
            self.assertEqual("image", seen["content"][1]["type"])
        finally:
            p.stdin.close()
            p.wait(timeout=60)
            p.stdout.close()
        self.assertEqual(0, p.returncode)


if __name__ == "__main__":
    unittest.main()
