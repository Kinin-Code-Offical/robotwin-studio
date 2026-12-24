"""ROS-shaped messages from RobotWin readings, and the simulation side of the ROS bridges.

Everything here is plain Python (no ROS needed): messages are dicts whose field names match the
ROS 2 message definitions, so the rclpy node (``ros2/robotwin_bridge``) copies them into real
messages and the rosbridge-compatible WebSocket server (:mod:`robotwin.rosbridge`) sends them as JSON.

Türkçe: RobotWin okumalarından ROS biçimli mesajlar ve ROS köprülerinin simülasyon tarafı.
"""

from __future__ import annotations

import json
import math
import re
import time
from dataclasses import dataclass, field
from typing import Any, Dict, List, Optional, Tuple

from .client import RobotWinClient, RobotWinError, lidar_points

TOPIC_TYPES: Dict[str, str] = {
    "/clock": "rosgraph_msgs/msg/Clock",
    "/tf": "tf2_msgs/msg/TFMessage",
    "/tf_static": "tf2_msgs/msg/TFMessage",
    "/odom": "nav_msgs/msg/Odometry",
    "/scan": "sensor_msgs/msg/LaserScan",
    "/points": "sensor_msgs/msg/PointCloud2",
    "/imu": "sensor_msgs/msg/Imu",
    "/fix": "sensor_msgs/msg/NavSatFix",
    "/camera/image_raw": "sensor_msgs/msg/Image",
    "/camera/camera_info": "sensor_msgs/msg/CameraInfo",
    "/joint_states": "sensor_msgs/msg/JointState",
    "/robotwin/events": "std_msgs/msg/String",
    "/robotwin/serial": "std_msgs/msg/String",
    "/robotwin/flight": "std_msgs/msg/String",
}
RANGE_TYPE = "sensor_msgs/msg/Range"
CONTACTS_TYPE = "gazebo_msgs/msg/ContactsState"


# ====================================================================== message builders

def stamp(t: float) -> Dict[str, int]:
    sec = int(math.floor(t))
    return {"sec": sec, "nanosec": int(round((t - sec) * 1e9)) % 1_000_000_000}


def header(t: float, frame: str) -> dict:
    return {"stamp": stamp(t), "frame_id": frame}


def clock(t: float) -> dict:
    return {"clock": stamp(t)}


def _v3(v) -> dict:
    return {"x": float(v[0]), "y": float(v[1]), "z": float(v[2])}


def _q(q) -> dict:
    return {"x": float(q[0]), "y": float(q[1]), "z": float(q[2]), "w": float(q[3])}


def transform(t: float, parent: str, child: str, position, orientation) -> dict:
    return {"header": header(t, parent), "child_frame_id": child,
            "transform": {"translation": _v3(position), "rotation": _q(orientation)}}


def quat_from_rpy(roll: float, pitch: float, yaw: float) -> Tuple[float, float, float, float]:
    cr, sr = math.cos(roll / 2), math.sin(roll / 2)
    cp, sp = math.cos(pitch / 2), math.sin(pitch / 2)
    cy, sy = math.cos(yaw / 2), math.sin(yaw / 2)
    return (sr * cp * cy - cr * sp * sy, cr * sp * cy + sr * cp * sy, cr * cp * sy - sr * sp * cy, cr * cp * cy + sr * sp * sy)


def odometry(r: dict, t: float, odom_frame: str = "odom", base_frame: str = "base_link") -> dict:
    cov = [0.0] * 36
    return {
        "header": header(t, odom_frame), "child_frame_id": base_frame,
        "pose": {"pose": {"position": _v3(r["position"]), "orientation": _q(r["orientation"])}, "covariance": cov},
        "twist": {"twist": {"linear": _v3(r["linear_velocity"]), "angular": _v3(r["angular_velocity"])}, "covariance": list(cov)},
    }


def laser_scan(r: dict, t: float, frame: str = "laser", scan_time: float = 0.0) -> dict:
    rmax = float(r["range_max"])
    ranges = [float(x) if x is not None else math.inf for x in r["ranges"]]
    n = len(ranges) // max(1, int(r.get("layers", 1)))
    return {"header": header(t, frame), "angle_min": float(r["angle_min"]), "angle_max": float(r["angle_max"]),
            "angle_increment": float(r["angle_increment"]), "time_increment": 0.0, "scan_time": scan_time,
            "range_min": float(r["range_min"]), "range_max": rmax, "ranges": ranges[:n], "intensities": []}


def point_cloud2(points, t: float, frame: str = "laser") -> dict:
    """sensor_msgs/PointCloud2 of (x, y, z) points: float32 x, y, z, one row, ``data`` as base64 text (rosbridge convention;
    the rclpy node decodes it)."""
    import base64
    import struct
    data = b"".join(struct.pack("<3f", *p[:3]) for p in points)
    fields = [{"name": name, "offset": 4 * k, "datatype": 7, "count": 1} for k, name in enumerate("xyz")]   # 7: FLOAT32
    return {"header": header(t, frame), "height": 1, "width": len(points), "fields": fields, "is_bigendian": False,
            "point_step": 12, "row_step": 12 * len(points), "data": base64.b64encode(data).decode("ascii"), "is_dense": True}


def imu(r: dict, t: float, frame: str = "imu_link", accel_var: float = 0.0, gyro_var: float = 0.0) -> dict:
    return {"header": header(t, frame), "orientation": _q(r["orientation"]), "orientation_covariance": [0.0] * 9,
            "angular_velocity": _v3(r["angular_velocity"]), "angular_velocity_covariance": [gyro_var, 0, 0, 0, gyro_var, 0, 0, 0, gyro_var],
            "linear_acceleration": _v3(r["linear_acceleration"]),
            "linear_acceleration_covariance": [accel_var, 0, 0, 0, accel_var, 0, 0, 0, accel_var]}


def nav_sat_fix(r: dict, t: float, frame: str = "gps_link") -> dict:
    c = r.get("covariance_diagonal") or [0.0, 0.0, 0.0]
    return {"header": header(t, frame), "status": {"status": 0, "service": 1},
            "latitude": float(r["latitude"]), "longitude": float(r["longitude"]), "altitude": float(r["altitude"]),
            "position_covariance": [c[0], 0, 0, 0, c[1], 0, 0, 0, c[2]], "position_covariance_type": 2 if any(c) else 0}


def image(r: dict, t: float, frame: str = "camera_optical_frame") -> dict:
    """sensor_msgs/Image with ``data`` as base64 text (rosbridge convention); the rclpy node decodes it."""
    return {"header": header(t, frame), "height": int(r["height"]), "width": int(r["width"]),
            "encoding": r["encoding"], "is_bigendian": 0, "step": int(r["step"]), "data": r["data"]}


def camera_info(r: dict, t: float, frame: str = "camera_optical_frame") -> dict:
    fx, fy, cx, cy = float(r["fx"]), float(r["fy"]), float(r["cx"]), float(r["cy"])
    lens = r.get("distortion") or {}
    return {"header": header(t, frame), "height": int(r["height"]), "width": int(r["width"]),
            "distortion_model": "plumb_bob", "d": [float(lens.get(k) or 0.0) for k in ("k1", "k2", "p1", "p2")] + [0.0], "k": [fx, 0, cx, 0, fy, cy, 0, 0, 1],
            "r": [1.0, 0, 0, 0, 1, 0, 0, 0, 1], "p": [fx, 0, cx, 0, 0, fy, cy, 0, 0, 0, 1, 0],
            "binning_x": 0, "binning_y": 0, "roi": {"x_offset": 0, "y_offset": 0, "height": 0, "width": 0, "do_rectify": False}}


def pixel_rays(r: dict) -> List[Tuple[float, float]]:
    """Where each pixel of a picture looks, row by row: x / z and y / z in the optical frame, the lens's distortion undone."""
    fx, fy, cx, cy = float(r["fx"]), float(r["fy"]), float(r["cx"]), float(r["cy"])
    lens = r.get("distortion") or {}
    k1, k2, p1, p2 = (float(lens.get(k) or 0.0) for k in ("k1", "k2", "p1", "p2"))
    bent = any((k1, k2, p1, p2))
    rays = []
    for v in range(int(r["height"])):
        yd = (v - cy) / fy
        for u in range(int(r["width"])):
            xd = (u - cx) / fx
            x, y = xd, yd
            if bent:
                for _ in range(40):
                    q = x * x + y * y
                    f = 1 + k1 * q + k2 * q * q
                    if f <= 1e-6:   # past where the lens still bends one way: such a pixel shows nothing
                        break
                    nx = (xd - 2 * p1 * x * y - p2 * (q + 2 * x * x)) / f
                    ny = (yd - p1 * (q + 2 * y * y) - 2 * p2 * x * y) / f
                    done = abs(nx - x) + abs(ny - y) < 1e-12
                    x, y = nx, ny
                    if done:
                        break
            rays.append((x, y))
    return rays


def depth_cloud(r: dict, t: float, frame: str, rays: Optional[List[Tuple[float, float]]] = None) -> dict:
    """sensor_msgs/PointCloud2 of a depth picture in its optical frame (x right, y down, z forward), a point a pixel in the
    picture's rows, NaN where nothing is seen. ``rays``: :func:`pixel_rays` of the camera, when kept from an earlier picture."""
    import base64
    import struct
    w, h = int(r["width"]), int(r["height"])
    depth = struct.unpack("<%df" % (w * h), base64.b64decode(r["data"]))
    out: List[float] = []
    for z, (x, y) in zip(depth, rays or pixel_rays(r)):
        out += (x * z, y * z, z) if math.isfinite(z) else (math.nan, math.nan, math.nan)
    cloud = point_cloud2((), t, frame)
    cloud.update(height=h, width=w, row_step=12 * w, is_dense=False, data=base64.b64encode(struct.pack("<%df" % len(out), *out)).decode("ascii"))
    return cloud


def contacts_state(r: dict, t: float, part: str, frame: str = "map") -> dict:
    """gazebo_msgs/ContactsState of a contact sensor's reading: a state for each surface that presses on the part, the forces on
    the part, in the world's axes."""
    def wrench(f) -> dict:
        return {"force": _v3(f), "torque": _v3((0, 0, 0))}

    return {"header": header(t, frame), "states": [
        {"info": "", "collision1_name": part, "collision2_name": c["name"], "wrenches": [wrench(c["force"])], "total_wrench": wrench(c["force"]),
         "contact_positions": [_v3(c["position"])], "contact_normals": [_v3(c["normal"])], "depths": [float(c["depth"])]}
        for c in r.get("contacts") or []]}


def range_msg(r: dict, t: float, frame: str, fov: float = 0.26, ultrasound: bool = True) -> dict:
    value = r.get("range")
    return {"header": header(t, frame), "radiation_type": 0 if ultrasound else 1, "field_of_view": fov,
            "min_range": float(r.get("range_min", 0.02)), "max_range": float(r.get("range_max", 4.0)),
            "range": float(value) if value is not None else math.inf}


def joint_state(encoders: Dict[str, dict], t: float) -> dict:
    names = sorted(encoders)
    return {"header": header(t, ""), "name": names,
            "position": [float(encoders[n].get("angle") or 0.0) for n in names],
            "velocity": [float(encoders[n].get("velocity") or 0.0) for n in names], "effort": []}


def string(text: str) -> dict:
    return {"data": text}


# ====================================================================== bridge core

@dataclass
class BridgeConfig:
    """Topics and sensors of a bridge (defaults suit the built-in car / quadcopter examples)."""

    base: Optional[str] = None            # object id of the robot body (auto: vehicle / the most connected object)
    odom_frame: str = "odom"
    base_frame: str = "base_link"
    world_frame: str = "map"
    dt: float = 0.005                      # simulation step (s)
    rate: float = 50.0                     # publish rate (Hz of simulated time)
    realtime: bool = True                  # pace the simulation to the wall clock
    scan: Optional[dict] = field(default_factory=lambda: {"samples": 360, "range_max": 8.0, "offset": [0.0, 0.0, 0.06]})
    imu: bool = True
    gps: bool = True
    camera: Optional[dict] = None          # e.g. {"width": 160, "height": 120, "fov_deg": 70, "offset": [0.08, 0, 0.06], "every": 5}
    robot_sensors: bool = True             # the sensors a robot description declares, on the topics it gives them
    camera_share: float = 0.25             # the most of the wall clock the declared cameras' pictures take (realtime only)
    object_tf: bool = True                 # map → every world object
    cmd_vel_timeout: float = 0.5           # stop when no /cmd_vel for this long (simulated s)
    max_speed: float = 0.5                 # m/s mapped to full stick (UAV) / driver duty (vehicle)


class SimBridge:
    """Turns a RobotWin simulation into ROS topics: ``tick()`` steps and returns [(topic, type, msg)]."""

    def __init__(self, client: RobotWinClient, config: Optional[BridgeConfig] = None):
        self.sim = client
        self.cfg = config or BridgeConfig()
        self._cmd: Optional[Tuple[float, dict]] = None
        self._pending: List[dict] = []
        self._ticks = 0
        self.setup()

    # ------------------------------------------------------------------ setup

    def setup(self) -> None:
        d = self.sim.describe()
        self.kind = d["kind"]
        self.vehicle = d.get("vehicle", {})
        self.uav = self.vehicle.get("type") == "quadcopter"
        self.base = self.cfg.base or ("vehicle" if self.kind == "vehicle" else _most_connected(d))
        listed = self.sim.sensors()
        # The robot's own sensors (RobotSensor): one it declares is not added a second time from the bridge's settings.
        self.declared = [_Declared(s) for s in listed if "topic" in s] if self.cfg.robot_sensors else []
        own = {s.type for s in self.declared}
        existing = {s["name"] for s in listed if "topic" not in s}
        self._draw_again = 0.0
        self.sensors: List[str] = []
        # Odometry is ground truth here, so map and odom coincide.
        self.static_tf: List[dict] = [transform(0, self.cfg.world_frame, self.cfg.odom_frame, (0, 0, 0), (0, 0, 0, 1))]
        if "odom" not in existing:
            self.sim.add_sensor("odometry", name="odom", object=self.base)
        self.sensors.append("odom")
        self.imu = "imu"
        if self.cfg.imu and "imu" not in own:
            if "imu" not in existing:
                self.imu = _free("imu", listed)
                self.sim.add_sensor("imu", name=self.imu, object=self.base)
            self.sensors.append(self.imu)
        if self.cfg.gps:
            if "gps" not in existing:
                self.sim.add_sensor("gps", name="gps", object=self.base)
            self.sensors.append("gps")
        if self.cfg.scan and "lidar" not in own:
            sc = dict(self.cfg.scan)
            off = sc.pop("offset", [0, 0, 0.06])
            self.sim.add_sensor("lidar", name="ros_scan", object=self.base, offset=off, **sc)
            self.sensors.append("ros_scan")
            self.static_tf.append(transform(0, self.cfg.base_frame, "laser", off, (0, 0, 0, 1)))
        self.camera_every = 0
        if self.cfg.camera:
            cam = dict(self.cfg.camera)
            off = cam.pop("offset", [0.08, 0, 0.06])
            rpy = cam.pop("rpy_deg", [0, 0, 0])
            self.camera_every = int(cam.pop("every", 5))
            self.sim.add_sensor("camera", name="ros_camera", object=self.base, offset=off, rpy_deg=rpy, **cam)
            self.static_tf.append(transform(0, self.cfg.base_frame, "camera_link", off, quat_from_rpy(*[math.radians(a) for a in rpy])))
            self.static_tf.append(transform(0, "camera_link", "camera_optical_frame", (0, 0, 0), quat_from_rpy(-math.pi / 2, 0, -math.pi / 2)))
        for s in self.sim.sensors():
            if s["type"] in ("ultrasonic", "encoder", "line", "obstacle") and s["name"] not in self.sensors:
                self.sensors.append(s["name"])
        self._place_declared()
        self.sensor_types = {s["name"]: s["type"] for s in self.sim.sensors()}
        self.objects = [o["id"] for o in d["objects"]]
        # /joint_states uses the URDF joint names of robotwin.urdf (object_port_joint).
        from .urdf import joint_name
        self.joint_names = {o["id"]: joint_name(o["id"], o["geometry"]["port"]["name"])
                            for o in d["objects"] if (o.get("geometry") or {}).get("port")}
        self.describe = d

    def _place_declared(self) -> None:
        """Where the declared sensors' frames are, for those the robot's description on ``/robot_description`` has no link for."""
        if not self.declared or not self.cfg.object_tf:
            return
        try:
            placed = set(re.findall(r'<link name="([^"]+)"', self.urdf()))
        except RobotWinError:
            placed = set()
        for s in self.declared:
            if s.type == "contact" or not s.frame or s.frame in placed:
                continue
            placed.add(s.frame)
            q = s.rotation
            if s.pictures:
                q = _turned(q, quat_from_rpy(-math.pi / 2, 0, -math.pi / 2))   # what a picture shows is in the optical frame
            self.static_tf.append(transform(0, "rw_" + s.object, s.frame, s.offset, q))

    def topic_types(self) -> Dict[str, str]:
        """The topics this bridge publishes, by type: its own and the robot's sensors'."""
        types = dict(TOPIC_TYPES)
        for s in self.declared:
            types.update(s.topics())
        return types

    # ------------------------------------------------------------------ inputs

    def cmd_vel(self, linear: Tuple[float, float, float], angular: Tuple[float, float, float]) -> bool:
        """geometry_msgs/Twist: differential drive for ground robots, stick setpoints for the quadcopter. False: a value is
        NaN or infinite and the command is left out (the robot stops by itself when no other comes in time)."""
        if not all(math.isfinite(v) for v in (*linear, *angular)):
            return False
        if self.uav:
            vmax = max(1e-3, self.cfg.max_speed)
            self._cmd = (self._now(), {"flight": {
                "pitch": _clamp(linear[0] / vmax, 1), "roll": _clamp(-linear[1] / vmax, 1),
                "throttle": _clamp(0.5 + linear[2] / 1.6, 1, 0), "yaw": _clamp(angular[2] / 3.0, 1)}})
        else:
            self._cmd = (self._now(), {"drive": {"v": float(linear[0]), "w": float(angular[2]), "max_speed": self.cfg.max_speed}})
        return True

    def actuator(self, name: str, value: float, mode: Optional[str] = None) -> bool:
        """An actuator's value for the next step. False: it is NaN or infinite, and left out."""
        if not math.isfinite(value):
            return False
        a = {"actuator": name, "value": float(value)}
        if mode:
            a["mode"] = mode
        self._pending.append(a)
        return True

    def arm(self, armed: bool) -> None:
        self._pending.append({"flight": {"armed": bool(armed), **({"mode": "altitude"} if armed else {})}})

    # Methods the command topic may run: reading the simulation and driving its actuators. Loading, saving, writing files,
    # firmware and shutdown are left out: anyone on the DDS domain can publish to the topic.
    # sim.step is left out too: the bridge steps the simulation itself.
    COMMAND_METHODS = frozenset({
        "sim.status", "world.describe", "object.list", "object.get_pose", "object.set_pose",
        "sensor.list", "sensor.read", "sensor.add", "sensor.remove", "actuator.list", "actuator.set", "actuator.release",
        "machine.list", "machine.get", "events.poll", "serial.read", "serial.write", "pin.read", "pin.write",
        "circuit.voltage", "circuit.signals", "circuit.part", "drive.differential", "drive.stop",
        "flight.status", "flight.set", "flight.arm", "flight.motors",
    })

    def call(self, request_json: str) -> str:
        """An allowed API method: '{"method": "...", "params": {...}}' → JSON result (for the String command topic)."""
        try:
            req = json.loads(request_json)
            if not isinstance(req, dict) or not isinstance(req.get("method"), str):
                raise ValueError("a JSON object with a 'method' string")
            params = req.get("params") or {}
            if not isinstance(params, dict):
                raise ValueError("'params' must be an object")
        except (ValueError, TypeError) as exc:
            return json.dumps({"error": {"code": -32600, "message": f"invalid request: {exc}"}})
        if req["method"] not in self.COMMAND_METHODS:
            return json.dumps({"error": {"code": -32004, "message": f"method not allowed on the command topic: {req['method']}"}})
        try:
            return json.dumps({"result": self.sim.call(req["method"], **params)})
        except RobotWinError as exc:
            return json.dumps({"error": {"code": exc.code, "message": exc.message}})

    def urdf(self) -> str:
        """URDF of the bridged robot with its root link named like the base frame."""
        if self.kind == "vehicle":
            from .urdf import vehicle_to_urdf
            return vehicle_to_urdf(self.describe)
        return self.sim.export_urdf(object=self.base, root_link=self.cfg.base_frame)["urdf"]

    def reset(self, seed: Optional[int] = None) -> None:
        self.sim.reset(seed=seed)
        for s in self.declared:
            s.last = -math.inf
        self._time = 0.0
        self._cmd = None
        self._pending.clear()

    def _now(self) -> float:
        return getattr(self, "_time", 0.0)

    # ------------------------------------------------------------------ stepping

    def tick(self) -> List[Tuple[str, str, dict]]:
        actions = list(self._pending)
        self._pending.clear()
        if self._cmd is not None:
            at, act = self._cmd
            if self._now() - at > self.cfg.cmd_vel_timeout:
                act = {"flight": {"pitch": 0, "roll": 0, "yaw": 0, "throttle": 0.5}} if self.uav else {"drive": {"v": 0.0, "w": 0.0, "max_speed": self.cfg.max_speed}}
                self._cmd = None
            actions.append(act)
        period = 1.0 / self.cfg.rate
        steps = max(1, int(round(period / self.cfg.dt)))
        observe = list(self.sensors)
        due = [s for s in self.declared if s.due(self._now() + steps * self.cfg.dt)]
        observe += [s.name for s in due if not s.pictures]
        cam = self.camera_every > 0 and self._ticks % self.camera_every == 0
        if cam:
            observe.append("ros_camera")
        if self.cfg.object_tf and self.kind == "world":
            observe += ["pose:" + o for o in self.objects]
        if self.uav:
            observe.append("flight")
        try:
            r = self.sim.step(dt=self.cfg.dt, steps=steps, actions=actions or None, observe=observe,
                              pace=1.0 if self.cfg.realtime else None, events=True)
        except RobotWinError as exc:
            return [("/robotwin/events", TOPIC_TYPES["/robotwin/events"], string(json.dumps({"error": exc.message})))]
        self._ticks += 1
        t = float(r["time"])
        self._time = t
        obs = r.get("observation", {})
        out: List[Tuple[str, str, dict]] = [("/clock", TOPIC_TYPES["/clock"], clock(t))]
        tfs = []
        odom = obs.get("odom")
        if odom and odom.get("valid", True):
            out.append(("/odom", TOPIC_TYPES["/odom"], odometry(odom, t, self.cfg.odom_frame, self.cfg.base_frame)))
            tfs.append(transform(t, self.cfg.odom_frame, self.cfg.base_frame, odom["position"], odom["orientation"]))
        if self.cfg.object_tf:
            for o in self.objects:
                p = obs.get("pose:" + o)
                if p:
                    tfs.append(transform(t, self.cfg.world_frame, "rw_" + o, p["position"], p["orientation"]))
        if tfs:
            out.append(("/tf", TOPIC_TYPES["/tf"], {"transforms": tfs}))
        if self.static_tf and self._ticks == 1:
            out.append(("/tf_static", TOPIC_TYPES["/tf_static"], {"transforms": [dict(x, header=header(t, x["header"]["frame_id"])) for x in self.static_tf]}))
        if self.imu in self.sensors and obs.get(self.imu, {}).get("valid", True) and "orientation" in obs.get(self.imu, {}):
            out.append(("/imu", TOPIC_TYPES["/imu"], imu(obs[self.imu], t, self.cfg.base_frame)))
        if "gps" in obs and obs["gps"].get("valid", True):
            out.append(("/fix", TOPIC_TYPES["/fix"], nav_sat_fix(obs["gps"], t, self.cfg.base_frame)))
        if "ros_scan" in obs and obs["ros_scan"].get("valid", True):
            out.append(("/scan", TOPIC_TYPES["/scan"], laser_scan(obs["ros_scan"], t, "laser", period)))
            if int(obs["ros_scan"].get("layers") or 1) > 1:   # a 3D LiDAR: its every layer as a cloud too
                out.append(("/points", TOPIC_TYPES["/points"], point_cloud2(lidar_points(obs["ros_scan"]), t, "laser")))
        if cam and obs.get("ros_camera", {}).get("valid", True) and "ros_camera" in obs:
            out.append(("/camera/image_raw", TOPIC_TYPES["/camera/image_raw"], image(obs["ros_camera"], t)))
            out.append(("/camera/camera_info", TOPIC_TYPES["/camera/camera_info"], camera_info(obs["ros_camera"], t)))
        for s in due:
            if not s.pictures and s.name in obs:
                s.last = t
                out += s.messages(obs[s.name], t, self.cfg.world_frame)
        out += self._pictures([s for s in due if s.pictures], t)
        encoders = {}
        for name in self.sensors:
            kind = self.sensor_types.get(name)
            if kind == "ultrasonic" and name in obs:
                out.append(("/range/" + _topic(name), RANGE_TYPE, range_msg(obs[name], t, "rw_" + name.split(".")[0])))
            elif kind == "encoder" and name in obs and obs[name].get("valid"):
                oid = name.split(".")[0]
                encoders[self.joint_names.get(oid, oid)] = obs[name]
        if encoders:
            out.append(("/joint_states", TOPIC_TYPES["/joint_states"], joint_state(encoders, t)))
        if "flight" in obs:
            out.append(("/robotwin/flight", TOPIC_TYPES["/robotwin/flight"], string(json.dumps(obs["flight"]))))
        if r.get("events"):
            out.append(("/robotwin/events", TOPIC_TYPES["/robotwin/events"], string(json.dumps(r["events"], ensure_ascii=False))))
        serial = self.sim.serial_read() if self._ticks % 5 == 0 else {}
        text = "".join(serial.values()) if serial else ""
        if text:
            out.append(("/robotwin/serial", TOPIC_TYPES["/robotwin/serial"], string(text)))
        return out

    def _pictures(self, due: List["_Declared"], t: float) -> List[Tuple[str, str, dict]]:
        """The declared cameras' pictures whose time has come, the one that waited longest first. A run that keeps to the wall
        clock draws them only in their share of it: a picture that took c seconds is followed by c / share - c without one."""
        out: List[Tuple[str, str, dict]] = []
        for s in sorted(due, key=lambda s: s.last):
            began = time.monotonic()
            if self.cfg.realtime and began < self._draw_again:
                break
            s.last = t
            out += s.messages(self.sim.read_sensor(s.name), t, self.cfg.world_frame)
            now = time.monotonic()
            self._draw_again = now + (now - began) * (1 / max(0.01, min(1.0, self.cfg.camera_share)) - 1)
        return out


class _Declared:
    """A sensor a robot description declares: its topics, its frame and its rate, as ``sensor.list`` gives them."""

    def __init__(self, s: dict):
        self.name, self.type, self.object = s["name"], s["type"], s["object"]
        self.pictures = self.type in ("camera", "depth")
        self.topic, self.info, self.points = (_rooted(s.get(k)) for k in ("topic", "info_topic", "points_topic"))
        self.frame = s.get("ros_frame") or self.name
        self.offset, self.rotation = s["offset"], s["rotation"]
        params = s.get("params") or {}
        self.period = 1.0 / max(0.1, float(params.get("rate_hz") or 1.0))
        self.sound = bool(params.get("sound"))
        self.fov = float(params.get("angle_max") or 0.0) - float(params.get("angle_min") or 0.0)
        self.noise = float(params.get("noise") or 0.0)
        self.gyro_var, self.accel_var = (float(params.get(k) or 0.0) ** 2 for k in ("gyro_noise", "accel_noise"))
        self.last = -math.inf
        self._rays: Optional[List[Tuple[float, float]]] = None

    def due(self, t: float) -> bool:
        return t - self.last >= self.period - 1e-9

    def topics(self) -> Dict[str, str]:
        main = {"lidar": "sensor_msgs/msg/LaserScan", "imu": "sensor_msgs/msg/Imu", "camera": "sensor_msgs/msg/Image",
                "depth": "sensor_msgs/msg/Image", "range": RANGE_TYPE, "contact": CONTACTS_TYPE}.get(self.type)
        named = {self.topic: main, self.info: "sensor_msgs/msg/CameraInfo", self.points: "sensor_msgs/msg/PointCloud2"}
        return {topic: kind for topic, kind in named.items() if topic and kind}

    def messages(self, r: dict, t: float, world: str) -> List[Tuple[str, str, dict]]:
        if not r.get("valid", True) and self.type != "range":
            return []
        made: Dict[str, dict] = {}
        if self.type == "imu":
            made[self.topic] = imu(r, t, self.frame, self.accel_var, self.gyro_var)
        elif self.type == "contact":
            made[self.topic] = contacts_state(r, t, self.object, world)
        elif self.type == "range":
            made[self.topic] = range_msg(r, t, self.frame, self.fov, self.sound)
            if r.get("status") == "below_min":
                made[self.topic]["range"] = -math.inf   # REP 117: closer than the sensor can tell
        elif self.type == "lidar":
            if self.topic:
                made[self.topic] = laser_scan(_level(r), t, self.frame, self.period)
            if self.points:
                made[self.points] = point_cloud2(lidar_points(r), t, self.frame)
        elif self.pictures:
            made[self.topic] = image(r, t, self.frame)
            if self.info:
                made[self.info] = camera_info(r, t, self.frame)
            if self.points and self.type == "depth":
                self._rays = self._rays or pixel_rays(r)
                made[self.points] = depth_cloud(r, t, self.frame, self._rays)
        types = self.topics()
        return [(topic, types[topic], m) for topic, m in made.items() if topic in types]


def _rooted(topic: Optional[str]) -> str:
    return "/" + topic.lstrip("/") if topic else ""


def _free(name: str, sensors: List[dict]) -> str:
    taken = {s["name"].lower() for s in sensors}
    return name if name not in taken else next(n for n in (f"ros_{name}{k or ''}" for k in range(len(taken) + 1)) if n not in taken)


def _turned(a, b) -> Tuple[float, float, float, float]:
    """The rotation b in a's frame (quaternions x, y, z, w)."""
    ax, ay, az, aw = a
    bx, by, bz, bw = b
    return (aw * bx + ax * bw + ay * bz - az * by, aw * by - ax * bz + ay * bw + az * bx,
            aw * bz + ax * by - ay * bx + az * bw, aw * bw - ax * bx - ay * by - az * bz)


def _level(r: dict) -> dict:
    """Of a scan of several layers the one nearest the horizon, as a scan of its own."""
    layers = max(1, int(r.get("layers") or 1))
    if layers == 1:
        return r
    low, vfov = float(r.get("elevation_min") or 0.0), float(r.get("vfov") or 0.0)
    k = min(range(layers), key=lambda i: abs(low + vfov * i / (layers - 1)))
    n = len(r["ranges"]) // layers
    return dict(r, layers=1, ranges=r["ranges"][k * n:(k + 1) * n])


def _clamp(x: float, hi: float, lo: Optional[float] = None) -> float:
    lo = -hi if lo is None else lo
    return max(lo, min(hi, float(x)))


def _topic(name: str) -> str:
    return "".join(c if c.isalnum() or c == "_" else "_" for c in name)


def _most_connected(d: dict) -> str:
    counts: Dict[str, int] = {o["id"]: 0 for o in d["objects"]}
    for j in d.get("joints", []):
        for k in (j.get("child"), j.get("parent")):
            if k in counts:
                counts[k] += 1
    mass = {o["id"]: (o.get("geometry") or {}).get("mass", 0) for o in d["objects"]}
    return max(counts, key=lambda k: (counts[k], mass[k])) if counts else "vehicle"
