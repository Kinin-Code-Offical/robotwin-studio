"""Wings in AVL 3.52 (Drela and Youngren's vortex-lattice program) for EngineComparisonTests.WingsMatchAvl.

Each wing is flat (no twist), NACA 0012 with the section lift slope RobotWin's NACA 0012 uses (0.11 per degree, so
CLAF = 0.11 * 180 / pi / 2 pi), at Mach 0. AVL solves the span loading of the real planform; RobotWin's strip model
takes the lift slope and the induced drag from one span efficiency. Printed per wing and angle: CL, CDi and e.
Run: python -I avl_cases.py <avl.exe> > avl.json   (AVL from web.mit.edu/drela/Public/web/avl, GPL)
"""
import json
import math
import os
import re
import subprocess
import sys
import tempfile

CLAF = 0.11 * 180 / math.pi / (2 * math.pi)

# name: (span m, root chord m, tip chord m, leading-edge sweep deg)
WINGS = {
    'rect-ar6': (0.9, 0.15, 0.15, 0.0),
    'rect-ar10': (1.5, 0.15, 0.15, 0.0),
    'taper-0.5-ar8': (1.2, 0.20, 0.10, 0.0),
    'rect-ar4': (0.6, 0.15, 0.15, 0.0),
}
ALPHAS = [4.0, 6.0]


def geometry(span, root, tip, sweep):
    area = span * (root + tip) / 2
    mac = 2 / 3 * root * (1 + tip / root + (tip / root) ** 2) / (1 + tip / root)
    xtip = span / 2 * math.tan(math.radians(sweep))
    lines = [
        'wing', '0.0', '0 0 0.0',
        f'{area:.6f} {mac:.6f} {span:.6f}',
        f'{root / 4:.6f} 0.0 0.0', '0.0',
        'SURFACE', 'Wing', '12 1.0 40 -2.0', 'YDUPLICATE', '0.0',
        'SECTION', f'0.0 0.0 0.0 {root:.6f} 0.0', 'NACA', '0012', 'CLAF', f'{CLAF:.6f}',
        'SECTION', f'{xtip:.6f} {span / 2:.6f} 0.0 {tip:.6f} 0.0', 'NACA', '0012', 'CLAF', f'{CLAF:.6f}',
    ]
    return '\n'.join(lines) + '\n'


def run(avl, name, wing):
    d = tempfile.mkdtemp(prefix='avl_')
    with open(os.path.join(d, 'wing.avl'), 'w') as f:
        f.write(geometry(*wing))
    cmds = ['LOAD wing.avl', 'OPER']
    for i, a in enumerate(ALPHAS):
        cmds += [f'A A {a}', 'X', 'FT', f'ft{i}.txt']
    cmds += ['', 'QUIT', '']
    subprocess.run([avl], input='\n'.join(cmds), cwd=d, capture_output=True, text=True, timeout=60)
    out = []
    for i, a in enumerate(ALPHAS):
        s = open(os.path.join(d, f'ft{i}.txt')).read()

        def val(key):
            return float(re.search(re.escape(key) + r'\s*=\s*(-?[\d.Ee+-]+)', s).group(1))

        out.append({'alpha': a, 'CL': val('CLtot'), 'CDi': val('CDind'), 'e': val('e')})
    return out


def main(avl):
    print(json.dumps({name: run(avl, name, wing) for name, wing in WINGS.items()}, indent=1))


if __name__ == '__main__':
    main(sys.argv[1])
