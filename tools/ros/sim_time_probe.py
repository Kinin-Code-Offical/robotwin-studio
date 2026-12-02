"""[d18-2] A ROS 2 node on simulated time: with use_sim_time it follows /clock, and every 0.1 s of that time it publishes
what its own clock says (std_msgs/Float64, seconds) on /sim_time_probe. RobotWin's RealRosTests read it back through
rosbridge: a real ROS 2 graph keeping the simulation's time, not the wall clock's.

    python3 sim_time_probe.py --ros-args -p use_sim_time:=true
"""
import rclpy
from rclpy.node import Node
from std_msgs.msg import Float64


class Probe(Node):
    def __init__(self):
        super().__init__('sim_time_probe')
        self.pub = self.create_publisher(Float64, '/sim_time_probe', 10)
        self.create_timer(0.1, self.tick)   # on the node's clock: simulated seconds under use_sim_time

    def tick(self):
        now = self.get_clock().now().nanoseconds * 1e-9
        self.pub.publish(Float64(data=now))


def main():
    rclpy.init()
    rclpy.spin(Probe())


if __name__ == '__main__':
    main()
