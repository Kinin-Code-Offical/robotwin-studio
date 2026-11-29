"""KiCad's DRC on the boards RobotWin exports (EngineComparisonTests.BoardDefectsAgainstKiCadsDrc with RW_COMPARE_OUT set).

Run: python -I kicad_drc.py <path to kicad-cli.exe> <boards dir> > kicad.json
KiCad's own settings are kept out of the way: KICAD_CONFIG_HOME, KICAD_CACHE_HOME and KICAD_DOCUMENTS_HOME point into a
folder beside the boards, so an installed KiCad and its user settings are only read, never written.
"""
import collections
import json
import os
import subprocess
import sys


def main(cli, boards):
    home = os.path.join(boards, '_kicad_home')
    env = dict(os.environ)
    for key in ('KICAD_CONFIG_HOME', 'KICAD_CACHE_HOME', 'KICAD_DOCUMENTS_HOME'):
        env[key] = os.path.join(home, key.lower())
        os.makedirs(env[key], exist_ok=True)
    version = subprocess.run([cli, 'version'], capture_output=True, text=True, env=env).stdout.strip()
    result = {'engine': 'KiCad ' + version}
    for name in sorted(f[:-len('.kicad_pcb')] for f in os.listdir(boards) if f.endswith('.kicad_pcb')):
        out = os.path.join(home, name + '.json')
        subprocess.run([cli, 'pcb', 'drc', '--format', 'json', '--severity-all', '-o', out, name + '.kicad_pcb'],
                       capture_output=True, text=True, cwd=boards, env=env, timeout=600)
        with open(out, encoding='utf-8') as f:
            d = json.load(f)
        counts = collections.Counter(f"{v['severity']}: {v['type']}" for v in d.get('violations', []))
        if d.get('unconnected_items'):
            counts['error: unconnected_items'] = len(d['unconnected_items'])
        robotwin_file = os.path.join(boards, name + '.robotwin.txt')
        robotwin = open(robotwin_file, encoding='utf-8').read().split('\n') if os.path.exists(robotwin_file) else []
        result[name] = {'kicad': dict(sorted(counts.items())), 'robotwin': [r for r in robotwin if r]}
    sys.stdout.reconfigure(encoding='utf-8')
    json.dump(result, sys.stdout, indent=1, ensure_ascii=False)


if __name__ == '__main__':
    main(sys.argv[1], os.path.abspath(sys.argv[2]))
