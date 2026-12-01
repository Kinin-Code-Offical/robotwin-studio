"""Point clouds: a LiDAR scan as points, PCD files, and ROS PointCloud2 messages.

    python -m unittest discover -s python/tests -v
"""

import base64
import math
import os
import struct
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))

from robotwin import cloud_points, find_server, launch, lidar_points, save_pcd  # noqa: E402
from robotwin.ros import point_cloud2  # noqa: E402

try:
    find_server()
    HAVE_SERVER = True
except FileNotFoundError:
    HAVE_SERVER = False

# two layers 20° apart, four beams a quarter turn apart; a beam that hit nothing (null) is no point
SCAN = {"angle_min": -math.pi, "angle_increment": math.pi / 2, "layers": 2, "vfov": math.radians(20),
        "ranges": [1.0, None, 2.0, 3.0, 1.0, 1.0, 1.0, None]}


class CloudTests(unittest.TestCase):
    def test_a_scan_is_points_at_its_bearings_and_elevations(self):
        p = lidar_points(SCAN)
        self.assertEqual(6, len(p))
        lower = math.radians(-10)
        # the first beam of the lower layer points backwards (−180°) and 10° down, 1 m away
        self.assertAlmostEqual(-math.cos(lower), p[0][0], places=9)
        self.assertAlmostEqual(math.sin(lower), p[0][2], places=9)
        # every point lies at its range from the sensor
        ranges = [r for r in SCAN["ranges"] if r is not None]
        for q, r in zip(p, ranges):
            self.assertAlmostEqual(r, math.sqrt(sum(v * v for v in q)), places=9)

    def test_pcd_ascii_and_binary_hold_the_same_points(self):
        p = lidar_points(SCAN)
        with tempfile.TemporaryDirectory() as d:
            self.assertEqual(6, save_pcd(SCAN, os.path.join(d, "a.pcd")))
            self.assertEqual(6, save_pcd(p, os.path.join(d, "b.pcd"), binary=True))
            with open(os.path.join(d, "a.pcd"), encoding="ascii") as f:
                text = f.read()
            self.assertIn("FIELDS x y z\n", text)
            self.assertIn("POINTS 6\nDATA ascii\n", text)
            with open(os.path.join(d, "b.pcd"), "rb") as f:
                raw = f.read()
            body = raw[raw.index(b"DATA binary\n") + len(b"DATA binary\n"):]
            self.assertEqual(6 * 12, len(body))
            self.assertAlmostEqual(p[1][0], struct.unpack("<3f", body[12:24])[0], places=5)

    def test_a_reading_in_xyz32_reads_back(self):
        data = struct.pack("<6f", 1, 2, 3, 4, 5, 6)
        self.assertEqual([(1.0, 2.0, 3.0), (4.0, 5.0, 6.0)], cloud_points({"data": base64.b64encode(data).decode()}))

    def test_point_cloud2_is_x_y_z_float32(self):
        p = lidar_points(SCAN)
        m = point_cloud2(p, 1.25, "laser")
        self.assertEqual(("laser", 1, 6, 12, 72, True), (m["header"]["frame_id"], m["height"], m["width"], m["point_step"], m["row_step"], m["is_dense"]))
        self.assertEqual([("x", 0), ("y", 4), ("z", 8)], [(f["name"], f["offset"]) for f in m["fields"]])
        self.assertTrue(all(f["datatype"] == 7 and f["count"] == 1 for f in m["fields"]))   # FLOAT32
        self.assertEqual(72, len(base64.b64decode(m["data"])))


@unittest.skipUnless(HAVE_SERVER, "RobotWin.Headless not built")
class LidarCloudTests(unittest.TestCase):
    def test_a_layered_lidar_sees_a_wall_as_points_on_it(self):
        with launch(example="empty", firmware=False) as server:
            sim = server.client()
            sim.edit([{"op": "add_body", "shape": "box", "size": [0.1, 2.0, 1.0], "position": [1.05, 0, 0], "fixed": True, "name": "Wall"}])   # standing on the floor, 1 m high
            sim.add_sensor("lidar", name="lidar3d", offset=[0, 0, 0.5], samples=90, layers=4, vfov_deg=20, range_max=5,
                           angle_min=-0.5, angle_max=0.5)
            reading = sim.read_sensor("lidar3d")
            pts = lidar_points(reading)
            self.assertEqual(reading["hits"], len(pts))
            self.assertGreater(len(pts), 300)
            for x, y, z in pts:   # the wall's face is 1 m ahead of the sensor
                self.assertAlmostEqual(1.0, x, delta=0.02)
            with tempfile.TemporaryDirectory() as d:
                self.assertEqual(len(pts), save_pcd(reading, os.path.join(d, "wall.pcd"), binary=True))
            sim.close()


if __name__ == "__main__":
    unittest.main()
