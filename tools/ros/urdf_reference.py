"""[d10-11] URDF as ROS 2 itself reads it, for RobotWin's RealUrdfTests: every .urdf and .urdf.xacro in a folder is expanded
by ROS's own xacro, parsed by urdfdom's Python parser (urdf_parser_py) and written as JSON (links with their mass and
geometry, joints with their type, parent, child, origin, axis and limits), next to the URDF xacro produced.

    python3 urdf_reference.py FIXTURES OUT
"""
import json
import os
import subprocess
import sys

from urdf_parser_py.urdf import URDF


def vec(v, default):
    return list(v) if v is not None else default


def geometry(g):
    if g is None:
        return None
    kind = type(g).__name__.lower()
    out = {'kind': kind}
    for attr in ('size', 'radius', 'length', 'filename', 'scale'):
        if hasattr(g, attr) and getattr(g, attr) is not None:
            v = getattr(g, attr)
            out[attr] = list(v) if isinstance(v, (list, tuple)) else v
    return out


def main(src, dst):
    os.makedirs(dst, exist_ok=True)
    for name in sorted(os.listdir(src)):
        if not (name.endswith('.urdf') or name.endswith('.urdf.xacro')):
            continue
        path = os.path.join(src, name)
        xml = subprocess.check_output(['xacro', path]).decode('utf-8') if name.endswith('.xacro') else open(path, encoding='utf-8').read()
        robot = URDF.from_xml_string(xml)
        links = []
        for l in robot.links:
            mass = l.inertial.mass if l.inertial is not None else 0.0
            links.append({'name': l.name, 'mass': mass,
                          'visuals': [geometry(v.geometry) for v in l.visuals],
                          'collisions': [geometry(c.geometry) for c in l.collisions]})
        joints = []
        for j in robot.joints:
            o = j.origin
            joints.append({'name': j.name, 'type': j.type, 'parent': j.parent, 'child': j.child,
                           'xyz': vec(o.xyz if o is not None else None, [0, 0, 0]), 'rpy': vec(o.rpy if o is not None else None, [0, 0, 0]),
                           'axis': vec(j.axis, [1, 0, 0]),
                           'lower': j.limit.lower if j.limit is not None else None, 'upper': j.limit.upper if j.limit is not None else None,
                           'mimic': j.mimic.joint if j.mimic is not None else None})
        base = name.replace('.urdf.xacro', '').replace('.urdf', '')
        json.dump({'file': name, 'robot': robot.name, 'links': links, 'joints': joints}, open(os.path.join(dst, base + '.json'), 'w'), indent=1)
        open(os.path.join(dst, base + '.expanded.urdf'), 'w', encoding='utf-8').write(xml)
        print('%s: %d links, %d joints' % (name, len(links), len(joints)))


if __name__ == '__main__':
    main(sys.argv[1], sys.argv[2])
