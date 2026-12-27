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
import tempfile
import threading
import unittest
import urllib.error
import urllib.request

sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))

from robotwin import RobotWinError, find_server  # noqa: E402
from robotwin.mcp import API_TOOLS, DOMAINS, LARGE_RESULT, PROTOCOLS, TOOLS, McpServer, http_server  # noqa: E402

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
        if method == "parts.list":
            return [{"id": "p%d" % i, "name": "Part"} for i in range(494)]
        if method == "big.result":
            return {"rows": [{"t": i, "v": i * 0.5} for i in range(40000)], "name": "big"}
        if method == "experiment.result":
            mean = 1.0 if params.get("run_id") == "A" else 1.5
            return {"name": params.get("run_id"), "passed": params.get("run_id") == "A", "runs_accepted": 2,
                    "combinations": [{"levels": {"Kutu.z": "0.3"}, "metrics": [{"name": "z", "mean": mean}]}],
                    "provenance": {"world": {"sha256": "abc"}}}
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
        self.assertIn("experiment_run", text)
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
        for wanted in ("world_load", "sim_step", "sensor_read", "sim_actuator", "sim_events", "api_call"):
            self.assertIn(wanted, names)

    def test_tools_are_grouped_by_domain_and_the_old_names_still_answer(self):
        """[mcp-yuksek-seviye] The listing's snapshot: domain by domain, every tool one API method or a stated sequence."""
        names = [t.name for t in TOOLS]
        self.assertEqual(len(names), len(set(names)))
        domains = [n.split("_")[0] for n in names]
        self.assertTrue(set(domains) <= set(DOMAINS), set(domains) - set(DOMAINS))
        self.assertEqual(domains, sorted(domains, key=DOMAINS.index), "grouped by domain in the listing")
        self.assertEqual(["project_compare", "project_map", "project_validate", "circuit_build", "circuit_run", "circuit_open", "circuit_netlist", "circuit_erc", "circuit_diagnose", "circuit_energy", "circuit_supplies", "circuit_bom", "circuit_variants", "circuit_compare_variants", "circuit_vehicle", "circuit_drawings", "circuit_voltage",
                          "circuit_scope", "circuit_scope_read", "circuit_meter", "circuit_meter_read",
                          "circuit_sweep", "circuit_tolerances", "circuit_monte_carlo", "circuit_ac", "circuit_noise", "circuit_export_spice", "circuit_export_fmu", "pcb_layout", "pcb_edit", "pcb_get", "pcb_items", "pcb_settings", "pcb_report", "pcb_impedance", "pcb_drc", "pcb_readiness", "pcb_gerber", "pcb_export_kicad", "pcb_import_kicad", "model_get", "model_edit", "model_export",
                          "assembly_sync", "assembly_add", "assembly_remove", "assembly_open", "assembly_save", "assembly_fit", "assembly_tolerance", "assembly_bolt", "assembly_contact", "world_load", "world_parts", "world_edit", "world_describe", "world_pose",
                          "world_part", "world_graph", "world_joints", "world_mates", "world_features", "world_terrain", "world_terrain_at", "world_behaviors", "world_behavior_types", "world_panel", "world_plc_program", "world_plc_load", "world_plc_blocks", "world_life", "world_phase", "world_vessel", "world_save", "world_export_fmu", "world_export_urdf", "world_undo", "geometry_distance", "geometry_overlap", "geometry_clashes", "geometry_clearance", "geometry_hole_alignment", "geometry_mass",
                          "geometry_raycast", "firmware_build", "sim_step", "sim_status", "sim_reset", "sim_profile", "sim_actuator",
                          "sim_events", "sim_run_until", "sim_joint_target", "sim_controls", "sim_control", "sim_repair", "sim_realtime", "sim_task", "sim_task_status", "sim_task_close", "sim_gamepad", "sim_gamepad_state", "sim_alarms", "sim_alarm_acknowledge", "sim_ir_remote", "sim_radios", "checkpoint_save", "checkpoint_restore", "checkpoint_list", "checkpoint_diff",
                          "sensor_read", "sensor_record", "sensor_slam", "sensor_fusion", "hardware_connect", "hardware_status", "hardware_disconnect",
                          "hardware_ports", "hardware_plc", "hardware_plc_status", "hardware_plc_stop", "hardware_twin", "hardware_twin_status",
                          "analysis_run", "analysis_channels", "analysis_plot", "analysis_summary", "analysis_query",
                          "analysis_findings", "analysis_field", "analysis_provenance", "analysis_data", "analysis_overlay", "analysis_save", "analysis_open", "analysis_calibrate",
                          "analysis_material", "analysis_investigate", "render_view",
                          "render_replay", "render_video", "render_pick", "render_dataset", "render_document", "validation_recording",
                          "validation_reliability", "validation_trust", "validation_cases", "validation_accuracy", "validation_energy", "optimization_run",
                          "diagnosis_experiment", "diagnosis_cause", "experiment_run", "experiment_uncertainty", "experiment_start",
                          "experiment_status", "experiment_estimate", "experiment_diff", "experiment_regression",
                          "experiment_replay", "experiment_result", "experiment_compare",
                          "report_export", "report_analysis", "report_build", "api_call"], names)
        for t in TOOLS:
            self.assertTrue(t.calls, t.name)
            self.assertTrue(all(c == "*" or "." in c for c in t.calls), t.name)
        # the names before 0.13 call the same tools
        request(self.server, "tools/call", {"name": "load_world", "arguments": {"example": "car"}})
        self.assertEqual(("world.load", {"example": "car"}), self.sim.calls[-1])
        request(self.server, "tools/call", {"name": "run_experiment", "arguments": {"spec": {}}})
        self.assertEqual(("experiment.run", {"spec": {}}), self.sim.calls[-1])

    def test_the_part_list_says_how_many_there_are(self):
        """[kesik-liste] 200 of 494 parts came as if they were all."""
        def ask(arguments):
            answer = request(self.server, "tools/call", {"name": "world_parts", "arguments": arguments})
            return json.loads(answer["result"]["content"][0]["text"])
        first = ask({"query": "motor"})
        self.assertEqual(("parts.list", {"query": "motor"}), self.sim.calls[-1])
        self.assertEqual((494, 100), (first["total"], len(first["parts"])))
        self.assertEqual((494, 494), (ask({"max": 5000})["total"], len(ask({"max": 5000})["parts"])))

    def test_the_api_tools_take_the_apis_own_schemas(self):
        """[mcp-yuksek-seviye] A thin tool's schema and description come from api.schema (tools/scripts/gen_mcp_schemas.py)."""
        with open(os.path.join(os.path.dirname(__file__), "..", "robotwin", "mcp_schemas.json"), encoding="utf-8") as f:
            schemas = json.load(f)
        listed = {t["name"]: t for t in request(self.server, "tools/list")["result"]["tools"]}
        for name, method, _, _ in API_TOOLS:
            self.assertIn(method, schemas, method)
            self.assertEqual(schemas[method]["params"].get("properties"), listed[name]["inputSchema"].get("properties"), name)
            self.assertIn("(API: " + method + ")", listed[name]["description"])
        self.assertIn("align", listed["sensor_record"]["inputSchema"]["properties"])
        request(self.server, "tools/call", {"name": "sensor_record", "arguments": {"sensors": ["imu"], "duration_s": 0.5}})
        self.assertEqual(("sensors.record", {"sensors": ["imu"], "duration_s": 0.5}), self.sim.calls[-1])

    def test_a_question_about_a_world_is_one_call(self):
        r = request(self.server, "tools/call", {"name": "analysis_investigate", "arguments": {"world": "sarkac", "seconds": 1.5, "question": "Does it swing?"}})["result"]
        self.assertFalse(r["isError"])
        self.assertEqual(["world.load", "analysis.run", "analysis.findings", "analysis.reliability", "analysis.summary"],
                         [c[0] for c in self.sim.calls[-5:]])
        self.assertEqual({"example": "sarkac"}, self.sim.calls[-5][1])
        self.assertEqual("Does it swing?", json.loads(r["content"][0]["text"])["question"])

    def test_two_experiments_side_by_side(self):
        r = request(self.server, "tools/call", {"name": "experiment_compare", "arguments": {"a": "A", "b": "B"}})["result"]
        out = json.loads(r["content"][0]["text"])
        self.assertTrue(out["same_world"])
        self.assertEqual(0.5, out["metrics"][0]["difference"])
        self.assertEqual({"Kutu.z": "0.3"}, out["metrics"][0]["levels"])

    def test_a_large_result_is_a_file_and_a_link(self):
        folder = tempfile.mkdtemp()
        old = os.environ.get("ROBOTWIN_MCP_RESULTS")
        os.environ["ROBOTWIN_MCP_RESULTS"] = folder
        try:
            r = request(self.server, "tools/call", {"name": "api_call", "arguments": {"method": "big.result"}})["result"]
            self.assertFalse(r["isError"])
            summary = json.loads(r["content"][0]["text"])["large_result"]
            self.assertGreater(summary["characters"], LARGE_RESULT)
            self.assertEqual({"rows": 40000, "name": 3}, summary["outline"])
            link = r["content"][1]
            self.assertEqual("resource_link", link["type"])
            with open(summary["path"], encoding="utf-8") as f:
                self.assertEqual(40000, len(json.load(f)["rows"]))
        finally:
            if old is None:
                os.environ.pop("ROBOTWIN_MCP_RESULTS", None)
            else:
                os.environ["ROBOTWIN_MCP_RESULTS"] = old
            import shutil
            shutil.rmtree(folder, ignore_errors=True)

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

    def test_a_refused_request_does_not_spoil_the_connection(self):
        # a client that keeps its connection: the refused message's body must not be taken for the next request
        import http.client
        init = json.dumps({"jsonrpc": "2.0", "id": 1, "method": "initialize", "params": {"protocolVersion": "2025-06-18", "capabilities": {}}})
        ok = {"Content-Type": "application/json", "Authorization": "Bearer s3cret"}
        for path, headers, code in (("/mcp", {**ok, "Authorization": "Bearer wrong"}, 401), ("/other", ok, 404),
                                    ("/mcp", {**ok, "Origin": "https://evil.example"}, 403), ("/mcp", {**ok, "MCP-Protocol-Version": "1999-01-01"}, 400)):
            c = http.client.HTTPConnection("127.0.0.1", self.httpd.server_address[1], timeout=10)
            try:
                c.request("POST", path, init, headers)
                r = c.getresponse()
                self.assertEqual((code, "2.0"), (r.status, json.loads(r.read())["jsonrpc"]))
                c.request("GET", "/mcp", headers=ok)
                r = c.getresponse()
                self.assertEqual((405, "2.0"), (r.status, json.loads(r.read())["jsonrpc"]), "after a %d" % code)
            finally:
                c.close()

    def test_a_refusal_reaches_a_client_still_sending(self):
        # a long message refused by its headers: the answer has to arrive, not a broken connection
        import socket
        body = b"x" * (2 * 1024 * 1024)
        head = ("POST /mcp HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\nContent-Length: %d\r\n\r\n" % len(body)).encode()
        for _ in range(5):
            with socket.create_connection(("127.0.0.1", self.httpd.server_address[1]), timeout=10) as s:
                s.sendall(head)
                for i in range(0, len(body), 65536):
                    s.sendall(body[i:i + 65536])
                self.assertTrue(s.recv(65536).startswith(b"HTTP/1.1 401 "))

    def test_a_length_that_is_no_number_is_refused(self):
        import socket
        for length in ("abc", "-5", "99999999999"):
            with socket.create_connection(("127.0.0.1", self.httpd.server_address[1]), timeout=10) as s:
                s.sendall(("POST /mcp HTTP/1.1\r\nHost: 127.0.0.1\r\nAuthorization: Bearer s3cret\r\nContent-Length: %s\r\n\r\n" % length).encode())
                code = s.recv(65536).split(b" ")[1:2]
                self.assertEqual([b"413" if length.startswith("9") else b"400"], code, length)
                rest = s.recv(65536)   # and the connection is closed: what follows cannot be told from a message
                while rest:
                    rest = s.recv(65536)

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
            described = json.loads(tool("world_load", example="car")["content"][0]["text"])
            self.assertTrue(described)
            stepped = json.loads(tool("sim_step", seconds=0.2)["content"][0]["text"])
            self.assertAlmostEqual(0.2, stepped["time"], places=3)
            tool("api_call", method="sensor.add", params={"type": "camera", "name": "cam", "object": "O1", "width": 16, "height": 12})
            seen = tool("sensor_read", names=["cam"])
            self.assertEqual("image", seen["content"][1]["type"])
            # [mcp-yuksek-seviye] a question about a world in one call, against the real simulator
            found = json.loads(tool("analysis_investigate", world="sarkac", seconds=0.3, accuracy="fast")["content"][0]["text"])
            self.assertIn("findings", found)
            self.assertIn("reliability", found)
            self.assertTrue(found["run"]["run_id"])
        finally:
            p.stdin.close()
            p.wait(timeout=60)
            p.stdout.close()
        self.assertEqual(0, p.returncode)


if __name__ == "__main__":
    unittest.main()
