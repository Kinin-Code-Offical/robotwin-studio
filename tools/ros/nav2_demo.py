"""[d18-5] Nav2 itself driving RobotWin's rover: robot_state_publisher with rw_rover.urdf (the fixture), Nav2's own
navigation_launch.py (planner, controller, behaviours, BT navigator, velocity smoother, collision monitor) with its stock
parameters set for a map-less run (every frame odom, both costmaps rolling windows over the rover's /scan), on the
world's /clock. A client sends NavigateToPose to a point ahead; how it ended goes to /nav2_client_result (std_msgs/String,
JSON: the goal's status, the error code and the time it took).

    nav2_demo.py FIXTURES_DIR
"""
import json
import os
import subprocess
import sys
import tempfile
import time

import rclpy
import yaml
from geometry_msgs.msg import PoseStamped
from nav2_msgs.action import NavigateToPose
from rclpy.action import ActionClient
from rclpy.node import Node
from std_msgs.msg import String

GOAL = (1.2, 0.4)


def params():
    stock = '/opt/ros/jazzy/share/nav2_bringup/params/nav2_params.yaml'
    with open(stock) as f:
        p = yaml.safe_load(f)

    def node(name):
        return p.setdefault(name, {}).setdefault('ros__parameters', {})

    for name in p:
        if isinstance(p[name], dict) and 'ros__parameters' in p[name]:
            p[name]['ros__parameters']['use_sim_time'] = True
    node('bt_navigator')['global_frame'] = 'odom'
    node('behavior_server')['global_frame'] = 'odom'
    g = p['global_costmap']['global_costmap']['ros__parameters']
    g['global_frame'] = 'odom'
    g['rolling_window'] = True
    g['width'] = 8
    g['height'] = 8
    g['plugins'] = [x for x in g.get('plugins', []) if x != 'static_layer']
    g.pop('static_layer', None)
    g['use_sim_time'] = True
    p['local_costmap']['local_costmap']['ros__parameters']['use_sim_time'] = True
    return p


def main():
    fixtures = sys.argv[1]
    folder = tempfile.mkdtemp()
    with open(os.path.join(fixtures, 'rw_rover.urdf')) as f:
        urdf = f.read()
    rsp = os.path.join(folder, 'rsp.yaml')
    with open(rsp, 'w') as f:
        yaml.safe_dump({'robot_state_publisher': {'ros__parameters': {'robot_description': urdf, 'use_sim_time': True}}}, f)
    nav = os.path.join(folder, 'nav2.yaml')
    with open(nav, 'w') as f:
        yaml.safe_dump(params(), f)
    procs = [subprocess.Popen(['ros2', 'run', 'robot_state_publisher', 'robot_state_publisher', '--ros-args', '--params-file', rsp]),
             subprocess.Popen(['ros2', 'launch', 'nav2_bringup', 'navigation_launch.py', 'use_sim_time:=True', 'autostart:=True', 'params_file:=' + nav])]

    rclpy.init()
    node = Node('nav2_client')
    out = node.create_publisher(String, '/nav2_client_result', 10)
    client = ActionClient(node, NavigateToPose, '/navigate_to_pose')
    report = {}
    try:
        while True:
            while not client.wait_for_server(timeout_sec=5.0):
                node.get_logger().info('waiting for bt_navigator')
            goal = NavigateToPose.Goal()
            goal.pose = PoseStamped()
            goal.pose.header.frame_id = 'odom'
            goal.pose.pose.position.x, goal.pose.pose.position.y = GOAL
            goal.pose.pose.orientation.w = 1.0
            started = time.time()
            sent = client.send_goal_async(goal)
            rclpy.spin_until_future_complete(node, sent, timeout_sec=30)
            handle = sent.result()
            report = {'accepted': bool(handle is not None and handle.accepted)}
            if handle is not None and handle.accepted:
                done = handle.get_result_async()
                rclpy.spin_until_future_complete(node, done, timeout_sec=240)
                if done.result() is not None:
                    report.update(status=done.result().status, error_code=done.result().result.error_code, wall=round(time.time() - started, 1))
            node.get_logger().info('attempt ' + json.dumps(report))
            if report.get('status') == 4:   # SUCCEEDED
                break
            time.sleep(3)   # Nav2 still coming up (lifecycle, TF), or no rover yet: again
        node.get_logger().info('result ' + json.dumps(report))
        for _ in range(100):
            out.publish(String(data=json.dumps(report)))
            rclpy.spin_once(node, timeout_sec=0.2)
    finally:
        rclpy.shutdown()
        for p in procs:
            p.terminate()


if __name__ == '__main__':
    main()
