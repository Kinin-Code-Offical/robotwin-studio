"""[d18-5] What MoveIt does to a controller, from a real ROS 2 node: a control_msgs/FollowJointTrajectory action client
that waits for /joint_trajectory_controller/follow_joint_trajectory (RobotWin's world through rosbridge), sends one goal
to rw_arm4's shoulder and elbow and reports how it ended on /trajectory_client_result (std_msgs/String, JSON: the goal's
status, its error code and the feedback messages it got). RobotWin's RealRosTests reads it.
"""
import json

import rclpy
from builtin_interfaces.msg import Duration
from control_msgs.action import FollowJointTrajectory
from control_msgs.msg import JointTolerance
from rclpy.action import ActionClient
from rclpy.node import Node
from std_msgs.msg import String
from trajectory_msgs.msg import JointTrajectoryPoint


def main():
    rclpy.init()
    node = Node('trajectory_client')
    out = node.create_publisher(String, '/trajectory_client_result', 10)
    client = ActionClient(node, FollowJointTrajectory, '/joint_trajectory_controller/follow_joint_trajectory')
    goal = FollowJointTrajectory.Goal()
    goal.trajectory.joint_names = ['j2_shoulder', 'j3_elbow']
    goal.trajectory.points = [JointTrajectoryPoint(positions=[0.4, -0.6], time_from_start=Duration(sec=1, nanosec=500000000))]
    goal.goal_tolerance = [JointTolerance(name='j2_shoulder', position=0.02), JointTolerance(name='j3_elbow', position=0.02)]
    goal.goal_time_tolerance = Duration(sec=2)
    while True:
        # another world may hold the controller's name first (one without these joints): try again until the arm answers
        while not client.wait_for_server(timeout_sec=5.0):
            node.get_logger().info('waiting for the controller')
        feedback = {'n': 0}

        def on_feedback(_):
            feedback['n'] += 1

        sent = client.send_goal_async(goal, feedback_callback=on_feedback)
        rclpy.spin_until_future_complete(node, sent, timeout_sec=30)
        handle = sent.result()
        report = {'accepted': bool(handle is not None and handle.accepted)}
        if handle is not None and handle.accepted:
            done = handle.get_result_async()
            rclpy.spin_until_future_complete(node, done, timeout_sec=60)
            if done.result() is not None:
                report.update(status=done.result().status, error_code=done.result().result.error_code, feedback=feedback['n'])
        node.get_logger().info('attempt ' + json.dumps(report))
        if report.get('error_code') == 0:
            break
        rclpy.spin_once(node, timeout_sec=2.0)
    node.get_logger().info('result ' + json.dumps(report))
    for _ in range(50):   # a few times: the listener may subscribe late
        out.publish(String(data=json.dumps(report)))
        rclpy.spin_once(node, timeout_sec=0.2)
    rclpy.shutdown()


if __name__ == '__main__':
    main()
