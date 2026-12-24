"""ROS bridge tests that need no ROS: message shapes, the bridge core and the rosbridge WebSocket server."""

import base64
import json
import math
import os
import socket
import struct
import sys
import tempfile
import time
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))

from robotwin import find_server, launch  # noqa: E402
from robotwin import ros  # noqa: E402
from robotwin.rosbridge import RosbridgeServer, _full_text  # noqa: E402

try:
    find_server()
    HAVE_SERVER = True
except FileNotFoundError:
    HAVE_SERVER = False


class MessageShapeTests(unittest.TestCase):
    def test_stamp_and_scan(self):
        self.assertEqual(ros.stamp(12.25), {"sec": 12, "nanosec": 250000000})
        scan = ros.laser_scan({"angle_min": -1.0, "angle_max": 1.0, "angle_increment": 0.5, "range_min": 0.05,
                               "range_max": 8.0, "ranges": [1.0, None, 2.0, 3.0, None]}, 1.0)
        self.assertTrue(math.isinf(scan["ranges"][1]))
        self.assertEqual(scan["header"]["frame_id"], "laser")

    def test_quaternion_from_rpy(self):
        q = ros.quat_from_rpy(0, 0, math.pi / 2)
        self.assertAlmostEqual(q[2], math.sqrt(0.5), places=9)
        self.assertAlmostEqual(q[3], math.sqrt(0.5), places=9)

    def test_message_definitions(self):
        text = _full_text("sensor_msgs/msg/LaserScan")
        self.assertIn("float32[] ranges", text)
        self.assertIn("MSG: std_msgs/Header", text)
        self.assertIn("MSG: builtin_interfaces/Time", text)


class _WsClient:
    """Tiny RFC 6455 client (text frames, masked) for the test."""

    def __init__(self, port):
        self.sock = socket.create_connection(("127.0.0.1", port), timeout=20)
        key = base64.b64encode(os.urandom(16)).decode()
        self.sock.sendall((f"GET / HTTP/1.1\r\nHost: localhost\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n"
                           f"Sec-WebSocket-Key: {key}\r\nSec-WebSocket-Version: 13\r\n\r\n").encode())
        resp = b""
        while b"\r\n\r\n" not in resp:
            resp += self.sock.recv(4096)
        assert b"101" in resp.split(b"\r\n")[0], resp
        self.buf = resp.split(b"\r\n\r\n", 1)[1]

    def send(self, obj):
        self.text(json.dumps(obj))

    def text(self, text, end=True, first=True):
        self.frame((0x80 if end else 0) | (0x1 if first else 0x0), text.encode())

    def frame(self, first_byte, data):
        mask = os.urandom(4)
        n = len(data)
        head = struct.pack("!BB", first_byte | (0x80 if first_byte > 7 else 0), 0x80 | n) if n < 126 else struct.pack("!BBH", first_byte, 0x80 | 126, n)
        self.sock.sendall(head + mask + bytes(b ^ mask[i % 4] for i, b in enumerate(data)))

    def _exact(self, n):
        while len(self.buf) < n:
            chunk = self.sock.recv(65536)
            if not chunk:
                raise ConnectionError
            self.buf += chunk
        out, self.buf = self.buf[:n], self.buf[n:]
        return out

    def recv(self):
        b1, b2 = self._exact(2)
        n = b2 & 0x7F
        if n == 126:
            n = struct.unpack("!H", self._exact(2))[0]
        elif n == 127:
            n = struct.unpack("!Q", self._exact(8))[0]
        data = self._exact(n)
        return self.recv() if b1 & 0x0F == 0xA else json.loads(data.decode())   # (a pong is no message)

    def close(self):
        self.sock.close()


def _link(name, size, mass):
    box = f"<geometry><box size='{size}'/></geometry>"
    return (f"<link name='{name}'><inertial><mass value='{mass}'/><inertia ixx='0.01' iyy='0.01' izz='0.01' ixy='0' ixz='0' iyz='0'/></inertial>"
            f"<visual>{box}</visual><collision>{box}</collision></link>")


def _fixed(parent, child, xyz):
    return f"<joint name='{child}_joint' type='fixed'><parent link='{parent}'/><child link='{child}'/><origin xyz='{xyz}'/></joint>"


# A box of a robot (3 kg) with a depth camera 30 cm up in a housing, a sonar, a scanner of three layers, an IMU and a bumper.
ROBOT = ("<robot name='bot'><link name='base_footprint'/>" + _link("base_link", "0.4 0.3 0.1", 3) + _fixed("base_footprint", "base_link", "0 0 0.05")
         + _link("camera_link", "0.02 0.06 0.03", 0.05) + _fixed("base_link", "camera_link", "0.21 0 0.25")
         + "<link name='sonar_link'/>" + _fixed("base_link", "sonar_link", "0.2 0 0.05") + "<link name='lidar_link'/>" + _fixed("base_link", "lidar_link", "0 0 0.35") + """
  <gazebo reference='camera_link'><sensor type='depth' name='eye'><update_rate>10</update_rate>
    <camera><horizontal_fov>1.0471975512</horizontal_fov><image><width>160</width><height>120</height></image><clip><near>0.1</near><far>8</far></clip></camera>
    <plugin name='p' filename='libgazebo_ros_openni_kinect.so'><cameraName>eye</cameraName><imageTopicName>rgb/image_raw</imageTopicName>
      <cameraInfoTopicName>rgb/camera_info</cameraInfoTopicName><depthImageTopicName>depth/image_raw</depthImageTopicName>
      <pointCloudTopicName>depth/points</pointCloudTopicName><frameName>eye_optical_frame</frameName></plugin></sensor></gazebo>
  <gazebo reference='base_link'><sensor type='contact' name='bumper'><update_rate>50</update_rate>
      <plugin name='p' filename='libgazebo_ros_bumper.so'><bumperTopicName>bumper</bumperTopicName><frameName>world</frameName></plugin></sensor>
    <sensor type='imu' name='imu'/></gazebo>
  <gazebo reference='sonar_link'><sensor type='ray' name='sonar'><update_rate>10</update_rate>
    <ray><scan><horizontal><samples>5</samples><min_angle>-0.24</min_angle><max_angle>0.24</max_angle></horizontal></scan><range><min>0.02</min><max>4</max></range></ray>
    <plugin name='p' filename='libgazebo_ros_range.so'><topicName>sonar</topicName><frameName>sonar_link</frameName><radiation>ultrasound</radiation></plugin></sensor></gazebo>
  <gazebo reference='lidar_link'><sensor type='ray' name='top'><update_rate>10</update_rate>
    <ray><scan><horizontal><samples>5</samples><min_angle>-1</min_angle><max_angle>1</max_angle></horizontal>
      <vertical><samples>3</samples><min_angle>-0.3</min_angle><max_angle>0.1</max_angle></vertical></scan><range><min>0.1</min><max>10</max></range></ray>
    <plugin name='p' filename='libgazebo_ros_laser.so'><topicName>scan</topicName></plugin></sensor></gazebo>
</robot>""")


class LensTests(unittest.TestCase):
    def test_a_bent_lens_is_undone_in_the_cloud(self):
        """Each pixel's ray bent by the lens again (OpenCV's equations) lands on the pixel it came from."""
        cam = {"width": 64, "height": 48, "fx": 55.0, "fy": 55.0, "cx": 31.5, "cy": 23.5, "distortion": {"k1": -0.2, "k2": 0.04, "p1": 0.003, "p2": -0.002}}
        k1, k2, p1, p2 = (cam["distortion"][k] for k in ("k1", "k2", "p1", "p2"))
        for i, (x, y) in enumerate(ros.pixel_rays(cam)):
            q = x * x + y * y
            f = 1 + k1 * q + k2 * q * q
            u = 55 * (x * f + 2 * p1 * x * y + p2 * (q + 2 * x * x)) + 31.5
            v = 55 * (y * f + p1 * (q + 2 * y * y) + 2 * p2 * x * y) + 23.5
            self.assertAlmostEqual(u, i % 64, places=6)
            self.assertAlmostEqual(v, i // 64, places=6)


@unittest.skipUnless(HAVE_SERVER, "RobotWin.Headless not built")
class RobotSensorTests(unittest.TestCase):
    """[robot-algilayici] The sensors a robot description declares are published on its topics, with what is there to measure."""

    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        with open(os.path.join(folder.name, "bot.urdf"), "w", encoding="utf-8") as f:
            f.write(ROBOT)
        server = launch(example="empty", firmware=False, extra_args=("--workdir", folder.name))
        self.addCleanup(server.close)
        self.sim = server.client()
        self.addCleanup(self.sim.close)
        self.sim.edit([{"op": "add_urdf", "path": "bot.urdf", "position": [0, 0, 0], "fixed_base": False},
                       {"op": "add_body", "shape": "box", "size": [0.2, 0.2, 0.6], "position": [1.31, 0.3, 0], "fixed": True, "name": "pillar"},
                       {"op": "add_body", "shape": "box", "size": [0.04, 0.04, 0.2], "position": [0.92, 0, 0], "fixed": True, "name": "rod"}])

    def test_every_sensor_on_its_topic(self):
        bridge = ros.SimBridge(self.sim, ros.BridgeConfig(realtime=False, gps=False))
        self.assertNotIn("ros_scan", {s["name"] for s in self.sim.sensors()})   # the robot has a scanner of its own
        first, last, count = {}, {}, {}
        for _ in range(100):   # two seconds
            for topic, rtype, msg in bridge.tick():
                first.setdefault(topic, (rtype, msg))
                last[topic] = msg
                count[topic] = count.get(topic, 0) + 1
        for topic, kind in {"/eye/rgb/image_raw": "Image", "/eye/rgb/camera_info": "CameraInfo", "/eye/depth/image_raw": "Image", "/eye/depth/points": "PointCloud2",
                            "/scan": "LaserScan", "/imu": "Imu", "/sonar": "Range"}.items():
            self.assertEqual(first[topic][0], "sensor_msgs/msg/" + kind, topic)
            self.assertEqual(bridge.topic_types()[topic], "sensor_msgs/msg/" + kind, topic)
        self.assertEqual(first["/bumper"][0], "gazebo_msgs/msg/ContactsState")
        for topic, hz in {"/eye/rgb/image_raw": 10, "/eye/depth/points": 10, "/sonar": 10, "/scan": 10, "/bumper": 50}.items():
            self.assertAlmostEqual(count[topic], 2 * hz, delta=1, msg=topic)

        # the floor holds 3.05 kg up
        up = sum(s["total_wrench"]["force"]["z"] for s in last["/bumper"]["states"])
        self.assertAlmostEqual(up, 3.05 * 9.80665, delta=0.3)
        self.assertEqual(last["/bumper"]["states"][0]["collision2_name"], "floor")
        self.assertAlmostEqual(last["/imu"]["linear_acceleration"]["z"], 9.80665, delta=0.05)
        self.assertAlmostEqual(last["/sonar"]["range"], 0.70, delta=0.005)   # the rod's face
        self.assertEqual(last["/sonar"]["radiation_type"], 0)
        self.assertEqual(len(last["/scan"]["ranges"]), 5)   # of the layers at -0.3, -0.1 and 0.1 rad one
        self.assertEqual(last["/scan"]["header"]["frame_id"], "lidar_link")

        # the pillar's face, a metre before the camera, 20 to 40 cm to its left
        cloud = last["/eye/depth/points"]
        self.assertEqual((cloud["width"], cloud["height"], cloud["header"]["frame_id"]), (160, 120, "eye_optical_frame"))
        xyz = struct.unpack("<%df" % (160 * 120 * 3), base64.b64decode(cloud["data"]))
        face = [p for p in zip(xyz[::3], xyz[1::3], xyz[2::3]) if abs(p[2] - 1.0) < 0.003 and p[1] < 0.2]
        pixel = 1 / (80 / math.tan(math.radians(30)))
        self.assertAlmostEqual(min(p[0] for p in face), -0.4, delta=pixel)
        self.assertAlmostEqual(max(p[0] for p in face), -0.2, delta=pixel)
        self.assertAlmostEqual(min(p[1] for p in face), -0.3, delta=pixel)   # its top, 60 cm up; y looks down

    def test_the_frames_are_where_the_sensors_are(self):
        bridge = ros.SimBridge(self.sim, ros.BridgeConfig(realtime=False, gps=False))
        placed = {t["child_frame_id"]: t for t in bridge.static_tf}
        links = bridge.urdf()
        for name in ("eye_optical_frame", "sonar_link", "lidar_link"):
            self.assertEqual(name in placed, f'name="{name}"' not in links, name)   # one parent, never two
        optical = placed["eye_optical_frame"]["transform"]["rotation"]
        for axis, value in {"x": -0.5, "y": 0.5, "z": -0.5, "w": 0.5}.items():   # z ahead, x right, y down
            self.assertAlmostEqual(optical[axis], value, places=6)

    def test_pictures_take_only_their_share_of_the_clock(self):
        bridge = ros.SimBridge(self.sim, ros.BridgeConfig(gps=False, camera_share=0.2))
        read, spent = self.sim.read_sensor, [0.0]

        def timed(name):
            began = time.monotonic()
            r = read(name)
            time.sleep(0.05)
            spent[0] += time.monotonic() - began
            return r

        self.sim.read_sensor = timed
        began = time.monotonic()
        for _ in range(100):
            bridge.tick()
        share = spent[0] / (time.monotonic() - began)
        self.assertGreater(share, 0.08)
        self.assertLess(share, 0.27)   # two cameras at 10 Hz would take all of it

    def test_without_them_the_bridge_has_its_own(self):
        bridge = ros.SimBridge(self.sim, ros.BridgeConfig(realtime=False, gps=False, robot_sensors=False))
        topics = {topic for _ in range(20) for topic, _, _ in bridge.tick()}
        self.assertIn("/scan", topics)
        self.assertIn("/imu", topics)
        self.assertNotIn("/bumper", topics)


class _StillBridge:
    """A bridge without a simulation: a clock and a picture of 1 MB each tick; it notes what it is told."""

    def __init__(self, picture=1_000_000):
        self.told, self.ticks, self.picture = [], 0, "x" * picture

    def topic_types(self):
        return {"/clock": "rosgraph_msgs/msg/Clock", "/picture": "sensor_msgs/msg/Image"}

    def tick(self):
        time.sleep(0.005)
        self.ticks += 1
        return [("/clock", "rosgraph_msgs/msg/Clock", {"n": self.ticks}), ("/picture", "sensor_msgs/msg/Image", {"n": self.ticks, "data": self.picture})]

    def cmd_vel(self, linear, angular):
        if not all(math.isfinite(v) for v in (*linear, *angular)):
            return False
        self.told.append((linear[0], angular[2]))
        return True

    def arm(self, armed):
        self.told.append(armed)

    def actuator(self, name, value):
        self.told.append((name, value))
        return True

    def call(self, request):
        return json.dumps({"got": request})

    def reset(self, seed=None):
        self.told.append(("reset", seed))


class ServerRobustnessTests(unittest.TestCase):
    """[ros-dayanikli] What one client sends, or does not read, is that client's affair alone."""

    def setUp(self):
        self.bridge = _StillBridge()
        self.server = RosbridgeServer(self.bridge, port=0).start()
        self.addCleanup(self.server.stop)

    def client(self):
        ws = _WsClient(self.server.port)
        self.addCleanup(ws.close)
        return ws

    def until(self, done, seconds=10):
        end = time.monotonic() + seconds
        while not done() and time.monotonic() < end:
            time.sleep(0.01)
        self.assertTrue(done())

    def drive(self, ws, speed):
        ws.send({"op": "publish", "topic": "/cmd_vel", "msg": {"linear": {"x": speed}}})
        self.until(lambda: (speed, 0.0) in self.bridge.told)

    def test_a_message_of_another_shape_is_answered_and_passed_over(self):
        ws = self.client()
        strange = ["hello", "7", "[1]", '{"op":5}', '{"op":"subscribe"}', '{"op":"subscribe","topic":5}', '{"op":"subscribe","topic":"/clock","throttle_rate":"x"}',
                   '{"op":"publish","topic":"/cmd_vel","msg":5}', '{"op":"publish","topic":"/cmd_vel","msg":{"linear":5}}',
                   '{"op":"publish","topic":"/cmd_vel","msg":{"linear":{"x":null}}}', '{"op":"publish","topic":"/cmd_vel","msg":{"linear":{"x":NaN}}}',
                   '{"op":"publish","topic":"/cmd_vel","msg":{"linear":{"x":1e999}}}', '{"op":"publish","topic":"/cmd_vel","msg":{"linear":{"x":"fast"}}}',
                   '{"op":"publish","topic":5,"msg":{}}', '{"op":"publish","topic":"/robotwin/actuator/m","msg":{"data":{}}}', '{"op":"advertise"}']
        for i, text in enumerate(strange):
            with self.subTest(text):
                ws.text(text)
                answer = ws.recv()
                self.assertEqual((answer["op"], answer["level"]), ("status", "error"))
                self.drive(ws, 0.5 + i)   # and the next one is read
        self.assertEqual(len(self.bridge.told), len(strange))
        for args in ("5", '{"seed":{}}'):
            ws.text('{"op":"call_service","service":"/robotwin/reset","id":"a","args":' + args + "}")
            answer = ws.recv()
            self.assertEqual((answer["op"], answer["id"]), ("service_response", "a"))
            self.assertEqual(answer["result"], args != "5")

    def test_a_message_in_parts_is_one_message(self):
        ws = self.client()
        text = json.dumps({"op": "publish", "topic": "/cmd_vel", "msg": {"linear": {"x": 0.25}}})
        ws.text(text[:20], end=False)
        ws.frame(0x9, b"still there?")   # a ping may come between the parts
        ws.text(text[20:30], end=False, first=False)
        ws.text(text[30:], first=False)
        self.until(lambda: (0.25, 0.0) in self.bridge.told)

    def test_a_client_that_does_not_read_holds_up_nobody(self):
        stopped, ws = self.client(), self.client()
        for topic in ("/clock", "/picture"):
            stopped.send({"op": "subscribe", "topic": topic})
        time.sleep(1)
        ws.send({"op": "subscribe", "topic": "/clock"})
        numbers = [ws.recv()["msg"]["n"] for _ in range(100)]
        self.assertEqual(numbers, sorted(numbers))
        ticks = self.bridge.ticks
        time.sleep(0.5)
        self.assertGreater(self.bridge.ticks, ticks + 20)   # the simulation goes on
        waiting = max(c.waiting_bytes for c in self.server.clients)
        self.assertGreater(waiting, 1_000_000)
        self.assertLess(waiting, 10_000_000)

    def test_a_size_nobody_sends_is_refused(self):
        ws, other = self.client(), self.client()
        for size in (2 ** 62, 2 ** 31, 40_000_000):
            bad = self.client()
            bad.sock.sendall(struct.pack("!BBQ", 0x81, 0x80 | 127, size) + b"\0\0\0\0")
            with self.assertRaises((ConnectionError, UnicodeDecodeError, ValueError)):   # closed, whatever its last frame says
                for _ in range(3):
                    bad.recv()
        self.drive(ws, 0.1)
        self.drive(other, 0.2)

    def test_stopping_lets_the_clients_go(self):
        ws = self.client()
        self.drive(ws, 0.1)
        self.server.stop()
        with self.assertRaises((ConnectionError, ValueError, UnicodeDecodeError)):
            for _ in range(3):
                ws.recv()


@unittest.skipUnless(HAVE_SERVER, "RobotWin.Headless not built")
class BridgeTests(unittest.TestCase):
    def test_a_speed_that_is_no_number_is_left_out(self):
        with launch(example="car") as server:
            client = server.client()
            bridge = ros.SimBridge(client, ros.BridgeConfig(realtime=False, scan=None))
            self.assertTrue(bridge.cmd_vel((0.2, 0, 0), (0, 0, 0)))
            for bad in (math.nan, math.inf):
                self.assertFalse(bridge.cmd_vel((bad, 0, 0), (0, 0, 0)))
                self.assertFalse(bridge.cmd_vel((0.2, 0, 0), (0, 0, bad)))
                self.assertFalse(bridge.actuator("left", bad))
            before = [m for t, _, m in bridge.tick() if t == "/clock"][0]
            after = [m for t, _, m in bridge.tick() if t == "/clock"][0]
            self.assertNotEqual(before, after)
            client.close()

    def test_bridge_tick_produces_topics(self):
        with launch(example="car") as server:
            client = server.client()
            bridge = ros.SimBridge(client, ros.BridgeConfig(realtime=False, camera={"width": 16, "height": 12, "every": 1, "k1": -0.2, "k2": 0.05}))
            bridge.cmd_vel((0.2, 0, 0), (0, 0, 0))
            topics = {}
            for _ in range(5):
                for topic, rtype, msg in bridge.tick():
                    topics[topic] = (rtype, msg)
            for t in ("/clock", "/tf", "/tf_static", "/odom", "/scan", "/imu", "/fix", "/camera/image_raw", "/camera/camera_info", "/joint_states"):
                self.assertIn(t, topics)
            self.assertEqual(topics["/odom"][0], "nav_msgs/msg/Odometry")
            self.assertEqual(len(topics["/scan"][1]["ranges"]), 360)
            self.assertEqual(topics["/camera/image_raw"][1]["encoding"], "rgb8")
            info = topics["/camera/camera_info"][1]
            self.assertEqual(info["k"][2], info["width"] / 2 - 0.5)
            self.assertEqual(info["d"], [-0.2, 0.05, 0.0, 0.0, 0.0])
            client.close()

    def test_uav_cmd_vel_maps_to_flight_sticks(self):
        with launch(example="quadcopter") as server:
            client = server.client()
            bridge = ros.SimBridge(client, ros.BridgeConfig(realtime=False, scan=None))
            bridge.arm(True)
            bridge.cmd_vel((0.25, 0, 0.0), (0, 0, 0))
            for _ in range(3):
                bridge.tick()
            st = client.flight_status()
            self.assertTrue(st["armed"])
            self.assertGreater(st["pitch_input"], 0.0)
            client.close()

    def test_rosbridge_websocket(self):
        with launch(example="car") as server:
            client = server.client()
            rb = RosbridgeServer(ros.SimBridge(client, ros.BridgeConfig(realtime=False)), port=0).start()
            ws = _WsClient(rb.port)
            try:
                ws.send({"op": "call_service", "service": "/rosapi/topics", "id": "t1"})
                ws.send({"op": "subscribe", "topic": "/odom"})
                ws.send({"op": "advertise", "topic": "/cmd_vel", "type": "geometry_msgs/msg/Twist"})
                ws.send({"op": "publish", "topic": "/cmd_vel", "msg": {"linear": {"x": 0.2}, "angular": {"z": 0.0}}})
                got_topics, odom = None, None
                for _ in range(200):
                    m = ws.recv()
                    if m.get("op") == "service_response":
                        got_topics = m["values"]["topics"]
                    elif m.get("op") == "publish" and m["topic"] == "/odom":
                        odom = m["msg"]
                    if got_topics and odom:
                        break
                self.assertIn("/scan", got_topics)
                self.assertEqual(odom["child_frame_id"], "base_link")
            finally:
                ws.close()
                rb.stop()
                client.close()


if __name__ == "__main__":
    unittest.main()
