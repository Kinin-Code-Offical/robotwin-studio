"""The circuit comparison cases in ngspice, from the same subcircuits RobotWin reads (EngineComparisonTests).

Run: python -I ngspice_cases.py <path to ngspice_con.exe> [compare.lib] > ngspice.json
Each case instantiates one subcircuit of compare.lib, runs a transient at a fixed maximum step and measures with .meas.
"""
import json
import os
import re
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
LIB = os.path.join(HERE, '..', '..', 'CoreSim', 'tests', 'RobotTwin.CoreSim.Tests', 'Fixtures', 'Libs', 'compare.lib')

CASES = {
    'RC': ('.tran 1u 2m 0 1u', ['.meas tran v1ms FIND v(out) AT=1m', '.meas tran v2ms FIND v(out) AT=2m']),
    'RLC': ('.tran 0.1u 1m 0 0.1u', ['.meas tran vpeak MAX v(out) FROM=0 TO=0.3m']),   # prints its time too (at=)
    'RECT': ('.tran 10u 100m 0 10u', ['.meas tran vavg AVG v(out) FROM=80m TO=100m', '.meas tran vmax MAX v(out) FROM=80m TO=100m',
                                       '.meas tran vmin MIN v(out) FROM=80m TO=100m']),
    'CEAMP': ('.tran 1u 1m 0 1u', ['.meas tran vc FIND v(out) AT=1m']),
    'NMOSSW': ('.tran 1u 1m 0 1u', ['.meas tran vd FIND v(out) AT=1m']),
}

LINE = re.compile(r'^\s*(\w+)\s*=\s*([-+0-9.eE]+)(?:\s+at=\s*([-+0-9.eE]+))?', re.M)


def run(ngspice, lib, name, tran, meas):
    deck = '\n'.join([f'* {name}', '.options numdgt=9', f'.include "{lib}"', f'X1 out {name}', tran, *meas, '.end', ''])
    with tempfile.TemporaryDirectory() as d:
        path = os.path.join(d, 'deck.cir')
        with open(path, 'w') as f:
            f.write(deck)
        out = subprocess.run([ngspice, '-b', path], capture_output=True, text=True, cwd=d, timeout=300).stdout
    names = {q.split()[2].lower() for q in meas}
    values = {}
    for m in LINE.finditer(out):
        key = m.group(1).lower()
        if key in names:
            values[key] = float(m.group(2))
            if m.group(3):
                values[key + '_at'] = float(m.group(3))
    return values


if __name__ == '__main__':
    exe = sys.argv[1]
    lib = os.path.abspath(sys.argv[2] if len(sys.argv) > 2 else LIB)
    version = subprocess.run([exe, '-v'], capture_output=True, text=True).stdout.strip().splitlines()
    result = {'engine': next((l.strip(' *') for l in version if 'ngspice' in l.lower()), 'ngspice')}
    for name, (tran, meas) in CASES.items():
        result[name] = run(exe, lib, name, tran, meas)
    json.dump(result, sys.stdout, indent=1)
