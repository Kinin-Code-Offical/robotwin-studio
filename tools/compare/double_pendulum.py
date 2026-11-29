"""The double pendulum's two normal modes in MuJoCo and PyBullet (EngineComparisonTests.DoublePendulumModes...).

Two equal rods 0.3 x 0.01 x 0.01 m, 0.2 kg, hinged in a chain; each mode is started alone at 1 degree (theta2/theta1 from
the eigenvector) and its period timed over ten periods by theta1's down-crossings. 1 ms step.
Run: python -I double_pendulum.py > double_pendulum.json (with mujoco and pybullet installed)
"""
import json
import math
import sys

import numpy as np

G, L, T, M = 9.81, 0.3, 0.01, 0.2


def modes():
    ic = M * (L * L + T * T) / 12
    mm = np.array([[ic + M * L * L / 4 + M * L * L, M * L * L / 2], [M * L * L / 2, ic + M * L * L / 4]])
    kk = np.diag([1.5 * M * G * L, 0.5 * M * G * L])
    lam, vec = np.linalg.eig(np.linalg.solve(mm, kk))
    lam, vec = lam.real, vec.real
    out = []
    for i in np.argsort(lam):
        v = vec[:, i] / vec[0, i]
        out.append((2 * math.pi / math.sqrt(lam[i]), float(v[1])))
    return out


def timed(theta1, step, seconds):
    crossings, first, last, t = 0, -1.0, -1.0, 0.0
    prev = theta1()
    for _ in range(int(round(seconds / 1e-3))):
        step()
        t += 1e-3
        a = theta1()
        if prev > 0 >= a:
            if first < 0:
                first = t
            last = t
            crossings += 1
        prev = a
    return (last - first) / (crossings - 1)


def mujoco_mode(period, ratio):
    import mujoco
    xml = f"""<mujoco><option timestep="0.001" integrator="implicitfast" gravity="0 0 -9.81"/><worldbody>
      <body pos="0 0 1"><joint name="a" type="hinge" axis="0 1 0"/>
        <geom type="box" size="{T / 2} {T / 2} {L / 2}" pos="0 0 {-L / 2}" mass="{M}" contype="0" conaffinity="0"/>
        <body pos="0 0 {-L}"><joint name="b" type="hinge" axis="0 1 0"/>
          <geom type="box" size="{T / 2} {T / 2} {L / 2}" pos="0 0 {-L / 2}" mass="{M}" contype="0" conaffinity="0"/>
        </body></body></worldbody></mujoco>"""
    m = mujoco.MjModel.from_xml_string(xml)
    d = mujoco.MjData(m)
    amp = math.radians(1)
    d.qpos[0] = amp                    # joint angles: the second is relative to the first
    d.qpos[1] = amp * ratio - amp
    mujoco.mj_forward(m, d)
    return timed(lambda: d.qpos[0], lambda: mujoco.mj_step(m, d), 10.5 * period)


def pybullet_mode(period, ratio):
    import pybullet as p
    if not p.isConnected():
        p.connect(p.DIRECT)
    p.resetSimulation()
    p.setGravity(0, 0, -G)
    p.setTimeStep(1e-3)
    rod = p.createCollisionShape(p.GEOM_BOX, halfExtents=[T / 2, T / 2, L / 2], collisionFramePosition=[0, 0, -L / 2])
    # link frames sit at the joints, inertial frames at the rods' middles; a link's position is from its parent's link
    # frame, so the elbow is L below the shoulder (checked below)
    body = p.createMultiBody(0, -1, -1, [0, 0, 1], [0, 0, 0, 1],
                             linkMasses=[M, M], linkCollisionShapeIndices=[rod, rod], linkVisualShapeIndices=[-1, -1],
                             linkPositions=[[0, 0, 0], [0, 0, -L]], linkOrientations=[[0, 0, 0, 1], [0, 0, 0, 1]],
                             linkInertialFramePositions=[[0, 0, -L / 2], [0, 0, -L / 2]],
                             linkInertialFrameOrientations=[[0, 0, 0, 1], [0, 0, 0, 1]],
                             linkParentIndices=[0, 1], linkJointTypes=[p.JOINT_REVOLUTE, p.JOINT_REVOLUTE],
                             linkJointAxis=[[0, 1, 0], [0, 1, 0]])
    for j in range(2):
        p.changeDynamics(body, j, linearDamping=0, angularDamping=0, jointDamping=0)
        p.setJointMotorControl2(body, j, p.VELOCITY_CONTROL, force=0)
    p.setCollisionFilterPair(body, body, 0, 1, 0)
    amp = math.radians(1)
    p.resetJointState(body, 0, amp)
    p.resetJointState(body, 1, amp * ratio - amp)
    elbow = p.getLinkState(body, 1, computeForwardKinematics=True)[4]
    assert abs(elbow[2] - (1 - L * math.cos(amp))) < 1e-6, elbow   # the chain is built as meant
    return timed(lambda: p.getJointState(body, 0)[0], p.stepSimulation, 10.5 * period)


if __name__ == '__main__':
    out = {}
    for k, (period, ratio) in enumerate(modes()):
        out[f"mode{k + 1}"] = {"analytic": period, "ratio": ratio, "mujoco": mujoco_mode(period, ratio), "pybullet": pybullet_mode(period, ratio)}
    json.dump(out, sys.stdout, indent=1)
