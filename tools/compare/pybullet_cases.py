"""The rigid-body comparison scenarios in PyBullet, with the parameters RobotWin's tests use (EngineComparisonTests).

Run: python -m venv v; v/Scripts/pip install pybullet numpy; v/Scripts/python -I pybullet_cases.py > pybullet.json
Settings: 1 ms step, Bullet's default 50 solver iterations (at 0.25 ms, the bounce's step in the other engines, Bullet's
ball does not bounce at all: 1 mm). Bullet multiplies the two
surfaces' friction and restitution, so the ground carries 1 and the body the coefficient; its default linear and
angular damping (0.04) is set to 0, as nothing in the scenarios has air drag.
"""
import json
import math
import sys
import time

import numpy as np
import pybullet as p

G = 9.81


def world(dt=1e-3, gravity=True, plane_tilt_deg=0.0):
    p.resetSimulation()
    p.setGravity(0, 0, -G if gravity else 0)
    p.setTimeStep(dt)
    p.setPhysicsEngineParameter(restitutionVelocityThreshold=0.01)
    plane = None
    if plane_tilt_deg is not None:
        shape = p.createCollisionShape(p.GEOM_PLANE)
        orn = p.getQuaternionFromEuler([0, math.radians(plane_tilt_deg), 0])
        plane = p.createMultiBody(0, shape, -1, [0, 0, 0], orn)
        p.changeDynamics(plane, -1, lateralFriction=1.0, restitution=1.0, rollingFriction=0, spinningFriction=0)
    return plane


def body(shape, mass, pos, orn=(0, 0, 0, 1), mu=1.0, e=0.0):
    b = p.createMultiBody(mass, shape, -1, pos, orn)
    p.changeDynamics(b, -1, lateralFriction=mu, restitution=e, linearDamping=0, angularDamping=0, rollingFriction=0, spinningFriction=0)
    return b


def step(seconds, dt, each=None):
    for _ in range(int(round(seconds / dt))):
        p.stepSimulation()
        if each:
            each()


def speed(b):
    return np.linalg.norm(p.getBaseVelocity(b)[0])


def tilt(deg, v):
    t = math.radians(deg)
    c, s = math.cos(t), math.sin(t)
    rot = np.array([[c, 0, s], [0, 1, 0], [-s, 0, c]])   # rotation about +y by deg
    return rot @ np.array(v)


def incline():
    mu, th = 0.30, -30
    world(plane_tilt_deg=th)
    box = p.createCollisionShape(p.GEOM_BOX, halfExtents=[0.05, 0.05, 0.025])
    b = body(box, 0.3, tilt(th, [0, 0, 0.0249]), p.getQuaternionFromEuler([0, math.radians(th), 0]), mu)
    step(0.2, 1e-3)
    v0 = speed(b)
    step(0.5, 1e-3)
    a = (speed(b) - v0) / 0.5
    return {"measured": a, "analytic": G * (math.sin(math.radians(30)) - mu * math.cos(math.radians(30))), "unit": "m/s²"}


def coulomb_stop():
    mu = 0.45
    world()
    box = p.createCollisionShape(p.GEOM_BOX, halfExtents=[0.05, 0.05, 0.02])
    b = body(box, 0.5, [0, 0, 0.0198], mu=mu)
    step(0.1, 1e-3)
    p.resetBaseVelocity(b, [1.5, 0, 0], [0, 0, 0])
    x0 = p.getBasePositionAndOrientation(b)[0][0]
    step(1.5, 1e-3)
    return {"measured": p.getBasePositionAndOrientation(b)[0][0] - x0, "analytic": 1.5 ** 2 / (2 * mu * G), "unit": "m"}


def bounce():
    e, r, h0 = 0.65, 0.02, 0.5
    world(dt=1e-3)
    ball = p.createCollisionShape(p.GEOM_SPHERE, radius=r)
    b = body(ball, 0.033, [0, 0, h0 + r], mu=0.57, e=e)
    state = {"up": False, "apex": 0.0}

    def each():
        if p.getBaseVelocity(b)[0][2] > 0.1:
            state["up"] = True
        if state["up"]:
            state["apex"] = max(state["apex"], p.getBasePositionAndOrientation(b)[0][2] - r)

    step(1.2, 1e-3, each)
    return {"measured": state["apex"], "analytic": e * e * h0, "unit": "m"}


def slide_to_roll():
    r = 0.03
    world(dt=2.5e-4)
    ball = p.createCollisionShape(p.GEOM_SPHERE, radius=r)
    b = body(ball, 0.1, [0, 0, r - 0.0002], mu=1.0)
    step(0.05, 2.5e-4)
    p.resetBaseVelocity(b, [2, 0, 0], [0, 0, 0])
    step(0.4, 2.5e-4)
    return {"measured": p.getBaseVelocity(b)[0][0], "analytic": 2 * 5 / 7, "unit": "m/s"}


def rolling_cylinder():
    th, r = -10, 0.04
    world(plane_tilt_deg=th)
    cyl = p.createCollisionShape(p.GEOM_CYLINDER, radius=r, height=0.05)
    orn = p.multiplyTransforms([0, 0, 0], p.getQuaternionFromEuler([0, math.radians(th), 0]), [0, 0, 0], p.getQuaternionFromEuler([math.pi / 2, 0, 0]))[1]
    b = body(cyl, 0.4, tilt(th, [0, 0, r - 0.0002]), orn, mu=1.0)
    step(0.2, 1e-3)
    v0 = speed(b)
    step(0.5, 1e-3)
    return {"measured": (speed(b) - v0) / 0.5, "analytic": G * math.sin(math.radians(10)) / 1.5, "unit": "m/s²"}


def pendulum():
    L, t, mass = 0.3, 0.01, 0.2
    amp = math.radians(5)
    world(plane_tilt_deg=None)
    rod = p.createCollisionShape(p.GEOM_BOX, halfExtents=[L / 2, t / 2, t / 2])
    pend = p.createMultiBody(0, -1, -1, [0, 0, 1.0], [0, 0, 0, 1],
                             linkMasses=[mass], linkCollisionShapeIndices=[rod], linkVisualShapeIndices=[-1],
                             linkPositions=[[0, 0, 0]], linkOrientations=[[0, 0, 0, 1]],
                             linkInertialFramePositions=[[L / 2, 0, 0]], linkInertialFrameOrientations=[[0, 0, 0, 1]],
                             linkParentIndices=[0], linkJointTypes=[p.JOINT_REVOLUTE], linkJointAxis=[[0, 1, 0]])
    p.changeDynamics(pend, 0, linearDamping=0, angularDamping=0, jointDamping=0)
    p.setJointMotorControl2(pend, 0, p.VELOCITY_CONTROL, force=0)
    p.resetJointState(pend, 0, math.pi / 2 - amp)
    inertia = mass * (L * L + t * t) / 12 + mass * L * L / 4
    period = 2 * math.pi * math.sqrt(inertia / (mass * G * L / 2)) * (1 + amp * amp / 16)
    crossings, first, last, prev, tm = 0, -1.0, -1.0, -amp, 0.0
    for _ in range(int(round(10 * period / 1e-3))):
        p.stepSimulation()
        tm += 1e-3
        a = p.getJointState(pend, 0)[0] - math.pi / 2
        if prev < 0 <= a:
            if first < 0:
                first = tm
            last = tm
            crossings += 1
        prev = a
    return {"measured": (last - first) / (crossings - 1), "analytic": period, "unit": "s"}


def free_body():
    world(gravity=False, plane_tilt_deg=None)
    box = p.createCollisionShape(p.GEOM_BOX, halfExtents=[0.15, 0.075, 0.025])
    b = body(box, 2.0, [0, 0, 1])
    p.resetBaseVelocity(b, [0, 0, 0], [0.3, 0.2, 12])
    I = np.diag(p.getDynamicsInfo(b, -1)[2])

    def state():
        q = p.getBasePositionAndOrientation(b)[1]
        R = np.array(p.getMatrixFromQuaternion(q)).reshape(3, 3)
        w = np.array(p.getBaseVelocity(b)[1])   # world frame
        Iw = R @ I @ R.T
        return Iw @ w, 0.5 * w @ Iw @ w

    l0, e0 = state()
    step(5.0, 1e-3)
    l1, e1 = state()
    return {"dL_over_L": float(np.linalg.norm(l1 - l0) / np.linalg.norm(l0)), "dE_over_E": float(abs(e1 - e0) / e0)}


def stack():
    world()
    box = p.createCollisionShape(p.GEOM_BOX, halfExtents=[0.05, 0.05, 0.05])
    boxes = [body(box, 0.2, [0.002 * (i % 2), 0, 0.05 + 0.1 * i + 0.0005 * i], mu=0.5) for i in range(6)]
    step(3.0, 1e-3)
    top = p.getBasePositionAndOrientation(boxes[-1])[0]
    vmax = max(speed(b) for b in boxes)
    return {"top_z": top[2], "top_x": top[0], "top_y": top[1], "vmax": float(vmax)}


def pile_cost():
    best = float('inf')
    for _ in range(3):
        world()
        box = p.createCollisionShape(p.GEOM_BOX, halfExtents=[0.025, 0.025, 0.025])
        for i in range(64):
            body(box, 0.1, [0.012 * (i % 8), 0.012 * (i // 8 % 8), 0.05 + 0.06 * (i // 8)], mu=0.5)
        t0 = time.perf_counter()
        step(1.0, 1e-3)
        best = min(best, (time.perf_counter() - t0) * 1000)
    return {"ms_per_simulated_s": best}


CASES = [incline, coulomb_stop, bounce, slide_to_roll, rolling_cylinder, pendulum, free_body, stack, pile_cost]

if __name__ == '__main__':
    p.connect(p.DIRECT)
    out = {"engine": "PyBullet (Bullet " + str(p.getAPIVersion()) + ")", "settings": "1 ms step, 50 solver iterations, no damping"}
    for case in CASES:
        try:
            out[case.__name__] = case()
        except Exception as ex:
            out[case.__name__] = {"error": repr(ex)}
    json.dump(out, sys.stdout, indent=1, default=float)
