"""The rigid-body comparison scenarios in MuJoCo, with the parameters RobotWin's tests use (EngineComparisonTests).

Run: python -m venv v; v/Scripts/pip install mujoco numpy; v/Scripts/python -I mujoco_cases.py > mujoco.json

Each case prints its measured value; analytic references are computed the same way as in RobotWin's tests.
MuJoCo settings: timestep 1 ms, implicitfast integrator, elliptic friction cones, default soft contacts.
"""
import json
import math
import sys
import time

import mujoco
import numpy as np

G = 9.81
OPT = '<option timestep="0.001" integrator="implicitfast" cone="elliptic" gravity="0 0 -9.81"/>'


def model(body, extra_opt=OPT, floor='<geom name="floor" type="plane" size="5 5 0.1" friction="{mu} 0.005 0.0001"/>', mu=1.0, floor_euler=None):
    tilt = '' if floor_euler is None else f' euler="{floor_euler}"'
    fl = floor.format(mu=mu).replace('/>', tilt + '/>')
    xml = f'<mujoco>{extra_opt}<worldbody>{fl}{body}</worldbody></mujoco>'
    m = mujoco.MjModel.from_xml_string(xml)
    return m, mujoco.MjData(m)


def run(m, d, seconds, each=None):
    n = int(round(seconds / m.opt.timestep))
    for _ in range(n):
        mujoco.mj_step(m, d)
        if each:
            each()


def incline():
    th = math.radians(30)
    mu = 0.30
    # floor tilted about y by -30 deg (down-slope along +x); box resting on it
    c, s = math.cos(th), math.sin(th)
    pos = np.array([0, 0, 0.0249])
    rot = np.array([[c, 0, -s], [0, 1, 0], [s, 0, c]])
    p = rot @ pos
    body = f'<body pos="{p[0]} {p[1]} {p[2]}" euler="0 {-30} 0"><freejoint/><geom type="box" size="0.05 0.05 0.025" mass="0.3" friction="{mu} 0.005 0.0001"/></body>'
    m, d = model(body, mu=mu, floor_euler=f"0 {-30} 0")
    run(m, d, 0.2)
    v0 = np.linalg.norm(d.qvel[:3])
    run(m, d, 0.5)
    a = (np.linalg.norm(d.qvel[:3]) - v0) / 0.5
    return {"measured": a, "analytic": G * (s - mu * c), "unit": "m/s²"}


def coulomb_stop():
    mu = 0.45
    body = f'<body pos="0 0 0.0198"><freejoint/><geom type="box" size="0.05 0.05 0.02" mass="0.5" friction="{mu} 0.005 0.0001"/></body>'
    m, d = model(body, mu=mu)
    run(m, d, 0.1)
    d.qvel[0] = 1.5
    x0 = d.qpos[0]
    run(m, d, 1.5)
    return {"measured": d.qpos[0] - x0, "analytic": 1.5 ** 2 / (2 * mu * G), "unit": "m", "final_speed": float(np.linalg.norm(d.qvel[:3]))}


def bounce():
    e, r, h0 = 0.65, 0.02, 0.5
    # MuJoCo has no restitution coefficient: a negative solref (-stiffness, -damping) is a mass-spring contact; the
    # damping giving the rebound ratio e is b = -2 ln(e) / t_c with the contact time t_c = pi / sqrt(k) (unit mass)
    k = 2e5
    tc = math.pi / math.sqrt(k)
    b = -2 * math.log(e) / tc
    body = f'<body pos="0 0 {h0 + r}"><freejoint/><geom type="sphere" size="{r}" mass="0.033" solref="{-k} {-b}"/></body>'
    m, d = model(body, extra_opt=OPT.replace('0.001', '0.00025'), mu=0.57)
    state = {"bounced": False, "apex": 0.0}

    def each():
        if d.qvel[2] > 0.1:
            state["bounced"] = True
        if state["bounced"]:
            state["apex"] = max(state["apex"], d.qpos[2] - r)

    run(m, d, 1.2, each)
    return {"measured": state["apex"], "analytic": e * e * h0, "unit": "m", "note": "solref -k -b tuned for e"}


def slide_to_roll():
    r, mu = 0.03, 1.0
    body = f'<body pos="0 0 {r - 0.0002}"><freejoint/><geom type="sphere" size="{r}" mass="0.1" friction="{mu} 0.005 0.0001"/></body>'
    m, d = model(body, mu=mu)
    run(m, d, 0.05)
    d.qvel[:] = 0
    d.qvel[0] = 2
    run(m, d, 0.4)
    return {"measured": d.qvel[0], "analytic": 2 * 5 / 7, "unit": "m/s", "omega_r": float(d.qvel[4] * r)}


def rolling_cylinder():
    th = math.radians(10)
    r = 0.04
    c, s = math.cos(th), math.sin(th)
    rot = np.array([[c, 0, -s], [0, 1, 0], [s, 0, c]])
    p = rot @ np.array([0, 0, r - 0.0002])
    # cylinder axis along y: euler x 90, then the slope's tilt
    body = (f'<body pos="{p[0]} {p[1]} {p[2]}" euler="0 {-10} 0"><freejoint/>'
            f'<geom type="cylinder" size="{r} 0.025" euler="90 0 0" mass="0.4" friction="1.0 0 0" condim="3"/></body>')
    m, d = model(body, mu=1.0, floor_euler="0 -10 0")
    run(m, d, 0.2)
    v0 = np.linalg.norm(d.qvel[:3])
    run(m, d, 0.5)
    a = (np.linalg.norm(d.qvel[:3]) - v0) / 0.5
    return {"measured": a, "analytic": G * s / 1.5, "unit": "m/s²", "note": "no rolling resistance"}


def pendulum():
    L, t, mass = 0.3, 0.01, 0.2
    amp = math.radians(5)
    body = (f'<body pos="0 0 1.0"><joint name="h" type="hinge" axis="0 1 0" damping="0"/>'
            f'<geom type="box" size="{L / 2} {t / 2} {t / 2}" pos="{L / 2} 0 0" mass="{mass}"/></body>')
    m, d = model(body, floor='')
    # hanging = rod along -z; hinge angle measured from +x about y: rod along -z is +90 deg; start 5 deg off
    d.qpos[0] = math.pi / 2 - amp
    inertia = mass * (L * L + t * t) / 12 + mass * L * L / 4
    period = 2 * math.pi * math.sqrt(inertia / (mass * G * L / 2)) * (1 + amp * amp / 16)
    mujoco.mj_forward(m, d)
    crossings, first, last = 0, -1.0, -1.0
    prev = d.qpos[0] - math.pi / 2
    n = int(round(10 * period / m.opt.timestep))
    for _ in range(n):
        mujoco.mj_step(m, d)
        a = d.qpos[0] - math.pi / 2
        if prev < 0 <= a:
            if first < 0:
                first = d.time
            last = d.time
            crossings += 1
        prev = a
    measured = (last - first) / (crossings - 1)
    return {"measured": measured, "analytic": period, "unit": "s"}


def free_body():
    xml_opt = OPT.replace('gravity="0 0 -9.81"', 'gravity="0 0 0"')
    body = '<body pos="0 0 1"><freejoint/><geom type="box" size="0.15 0.075 0.025" mass="2.0"/></body>'
    m, d = model(body, extra_opt=xml_opt, floor='')
    d.qvel[3:6] = [0.3, 0.2, 12]
    mujoco.mj_forward(m, d)

    def momentum():
        # world angular momentum: R I R^T w (body-frame inertia diagonal)
        R = d.xmat[1].reshape(3, 3)
        I = np.diag(m.body_inertia[1])
        # free joint angular velocity in MuJoCo is in the body (local) frame
        Lb = I @ d.qvel[3:6]
        return R @ Lb

    l0 = momentum()
    e0 = 0.5 * d.qvel[3:6] @ (np.diag(m.body_inertia[1]) @ d.qvel[3:6])
    run(m, d, 5.0)
    l1 = momentum()
    e1 = 0.5 * d.qvel[3:6] @ (np.diag(m.body_inertia[1]) @ d.qvel[3:6])
    return {"dL_over_L": float(np.linalg.norm(l1 - l0) / np.linalg.norm(l0)), "dE_over_E": float(abs(e1 - e0) / e0)}


def stack():
    mu = 0.5
    bodies = ''.join(
        f'<body pos="{0.002 * (i % 2)} 0 {0.05 + 0.1 * i + 0.0005 * i}"><freejoint/><geom type="box" size="0.05 0.05 0.05" mass="0.2" friction="{mu} 0.005 0.0001"/></body>'
        for i in range(6))
    m, d = model(bodies, mu=mu)
    run(m, d, 3.0)
    top = d.xpos[6]
    vmax = max(np.linalg.norm(d.qvel[6 * i:6 * i + 3]) for i in range(6))
    return {"top_z": float(top[2]), "top_x": float(top[0]), "top_y": float(top[1]), "vmax": float(vmax), "analytic_top_z": 0.55}


def pile_cost():
    bodies = ''.join(
        f'<body pos="{0.012 * (i % 8)} {0.012 * (i // 8 % 8)} {0.05 + 0.06 * (i // 8)}"><freejoint/><geom type="box" size="0.025 0.025 0.025" mass="0.1"/></body>'
        for i in range(64))
    best = float('inf')
    for _ in range(3):
        m, d = model(bodies, mu=0.5)
        t0 = time.perf_counter()
        run(m, d, 1.0)
        best = min(best, (time.perf_counter() - t0) * 1000)
    return {"ms_per_simulated_s": best}


CASES = [incline, coulomb_stop, bounce, slide_to_roll, rolling_cylinder, pendulum, free_body, stack, pile_cost]

if __name__ == '__main__':
    out = {"engine": "MuJoCo " + mujoco.__version__, "settings": "timestep 1 ms (bounce 0.25 ms), implicitfast, elliptic cones"}
    for case in CASES:
        try:
            out[case.__name__] = case()
        except Exception as ex:  # report and go on
            out[case.__name__] = {"error": repr(ex)}
    json.dump(out, sys.stdout, indent=1, default=float)
