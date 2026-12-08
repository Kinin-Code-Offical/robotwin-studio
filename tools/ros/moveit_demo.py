"""[d18-5] MoveIt itself on RobotWin's arm: move_group (OMPL's RRTConnect, KDL kinematics, the simple controller manager)
runs on rw_arm4's URDF (the fixture, through xacro) and a semantic description written here; its controller is RobotWin's
/joint_trajectory_controller/follow_joint_trajectory through rosbridge, its state the world's /joint_states, its clock
the world's /clock. A client asks move_group (the MoveGroup action) for a joint goal, plan and execute; how it ended goes
to /moveit_client_result (std_msgs/String, JSON: MoveIt's error code, the planned trajectory's points and duration).

    moveit_demo.py FIXTURES_DIR
"""
import json
import os
import subprocess
import sys
import tempfile
import time

import rclpy
import yaml
from moveit_msgs.action import MoveGroup
from moveit_msgs.msg import Constraints, JointConstraint
from rclpy.action import ActionClient
from rclpy.node import Node
from std_msgs.msg import String

JOINTS = ['j1_yaw', 'j2_shoulder', 'j3_elbow', 'j4_wrist']
GOAL = [0.5, 0.3, -0.8, 0.2]
LINKS = ['world', 'base_link', 'turret', 'upper_arm', 'forearm', 'gripper', 'tool0']


def srdf():
    pairs = ''.join(f'  <disable_collisions link1="{a}" link2="{b}" reason="Never"/>\n'
                    for i, a in enumerate(LINKS) for b in LINKS[i + 1:])
    return ('<?xml version="1.0"?>\n<robot name="rw_arm4">\n'
            '  <group name="arm"><chain base_link="base_link" tip_link="tool0"/></group>\n' + pairs + '</robot>\n')


def move_group_params(urdf):
    limits = {j: {'has_velocity_limits': True, 'max_velocity': 1.5, 'has_acceleration_limits': True, 'max_acceleration': 3.0} for j in JOINTS}
    return {'move_group': {'ros__parameters': {
        'use_sim_time': True,
        'robot_description': urdf,
        'robot_description_semantic': srdf(),
        'robot_description_kinematics': {'arm': {'kinematics_solver': 'kdl_kinematics_plugin/KDLKinematicsPlugin', 'kinematics_solver_timeout': 0.05}},
        'robot_description_planning': {'joint_limits': limits},
        'planning_pipelines': {'pipeline_names': ['ompl']},
        'default_planning_pipeline': 'ompl',
        'ompl': {
            'planning_plugins': ['ompl_interface/OMPLPlanner'],
            'request_adapters': ['default_planning_request_adapters/ResolveConstraintFrames',
                                 'default_planning_request_adapters/ValidateWorkspaceBounds',
                                 'default_planning_request_adapters/CheckStartStateBounds',
                                 'default_planning_request_adapters/CheckStartStateCollision'],
            'response_adapters': ['default_planning_response_adapters/AddTimeOptimalParameterization',
                                  'default_planning_response_adapters/ValidateSolution',
                                  'default_planning_response_adapters/DisplayMotionPath'],
            'planner_configs': {'RRTConnectkConfigDefault': {'type': 'geometric::RRTConnect', 'range': 0.0}},
            'arm': {'planner_configs': ['RRTConnectkConfigDefault']},
        },
        'moveit_controller_manager': 'moveit_simple_controller_manager/MoveItSimpleControllerManager',
        'moveit_simple_controller_manager': {
            'controller_names': ['joint_trajectory_controller'],
            'joint_trajectory_controller': {'type': 'FollowJointTrajectory', 'action_ns': 'follow_joint_trajectory', 'default': True, 'joints': JOINTS},
        },
        'trajectory_execution': {'allowed_execution_duration_scaling': 3.0, 'allowed_goal_duration_margin': 5.0, 'allowed_start_tolerance': 0.05},
        'publish_robot_description_semantic': True,
    }}}


def main():
    fixtures = sys.argv[1]
    urdf = subprocess.run(['xacro', os.path.join(fixtures, 'rw_arm4.urdf.xacro')], check=True, capture_output=True, text=True).stdout
    params = os.path.join(tempfile.mkdtemp(), 'move_group.yaml')
    with open(params, 'w') as f:
        yaml.safe_dump(move_group_params(urdf), f)
    # use_sim_time as a global argument too: with it in the params file alone, Jazzy's packages of December 2026 (rclcpp
    # 28.1.23, MoveIt 2.12.4) abort move_group at its start (qos_overrides./clock.subscription.durability could not be
    # set, as in moveit2#2220)
    group = subprocess.Popen(['ros2', 'run', 'moveit_ros_move_group', 'move_group', '--ros-args', '--params-file', params,
                              '-p', 'use_sim_time:=true'])

    rclpy.init()
    node = Node('moveit_client', parameter_overrides=[])
    out = node.create_publisher(String, '/moveit_client_result', 10)
    client = ActionClient(node, MoveGroup, '/move_action')
    report = {}
    try:
        while True:
            while not client.wait_for_server(timeout_sec=5.0):
                node.get_logger().info('waiting for move_group')
            goal = MoveGroup.Goal()
            goal.request.group_name = 'arm'
            goal.request.num_planning_attempts = 3
            goal.request.allowed_planning_time = 5.0
            goal.request.max_velocity_scaling_factor = 0.5
            goal.request.max_acceleration_scaling_factor = 0.5
            goal.request.goal_constraints = [Constraints(joint_constraints=[
                JointConstraint(joint_name=j, position=p, tolerance_above=0.01, tolerance_below=0.01, weight=1.0) for j, p in zip(JOINTS, GOAL)])]
            goal.planning_options.plan_only = False
            sent = client.send_goal_async(goal)
            rclpy.spin_until_future_complete(node, sent, timeout_sec=30)
            handle = sent.result()
            report = {'accepted': bool(handle is not None and handle.accepted)}
            if handle is not None and handle.accepted:
                done = handle.get_result_async()
                rclpy.spin_until_future_complete(node, done, timeout_sec=120)
                if done.result() is not None:
                    r = done.result().result
                    traj = r.planned_trajectory.joint_trajectory
                    last = traj.points[-1].time_from_start if traj.points else None
                    report.update(error_code=r.error_code.val, points=len(traj.points), joints=list(traj.joint_names),
                                  duration=(last.sec + last.nanosec * 1e-9) if last else 0.0, planning_time=r.planning_time)
            node.get_logger().info('attempt ' + json.dumps(report))
            if report.get('error_code') == 1:   # SUCCESS
                break
            time.sleep(3)   # no arm yet (another world holds the controller), or its state not heard yet: again
        node.get_logger().info('result ' + json.dumps(report))
        for _ in range(100):   # a while: the listener may subscribe late
            out.publish(String(data=json.dumps(report)))
            rclpy.spin_once(node, timeout_sec=0.2)
    finally:
        rclpy.shutdown()
        group.terminate()


if __name__ == '__main__':
    main()
