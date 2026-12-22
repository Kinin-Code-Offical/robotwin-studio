"""Finds what the keyboard cannot reach: the studio's --keyboard-report over its pages (empty, and with a design open on
the schematic and the PCB) and over the windows opened beside the main one (ui_runs.WINDOWS). Each finding is a control a mouse can use (button, toggle, box, list, slider, tab) that the
window's Tab order never lands on, with why when it is plain; a closing line says where the Tab walk stopped.

    python tools/scripts/keyboard_check.py <RobotWinStudio.exe> [--out report.txt]

Exits 1 when there is any, or when a page ended in an error or never, and prints them grouped by page (see docs/gelistirici/ARACLAR.md).
"""
import os
import sys
import tempfile

import ui_runs

PAGES = ['home', 'settings', 'library', 'schematic', 'pcb', 'code', 'model', 'assembly', 'world']


def main(argv):
    if not argv:
        print(__doc__)
        return 2
    exe = argv[0]
    out = argv[argv.index('--out') + 1] if '--out' in argv else os.path.join(tempfile.gettempdir(), 'robotwin-keyboard.txt')
    states = [['--page', p] for p in PAGES] + [['--page', p, '--example', 'motor-driver'] for p in ('schematic', 'pcb')]
    states.append(['--page', 'world', '--fault', 'explorer'])   # [l11] the project explorer open beside the rail
    looks = [a + ['--size', '1600x1000', '--wait', '2'] for a in states] + [w + ['--size', '1600x1000'] for w in ui_runs.WINDOWS.values()]
    rows, failed = ui_runs.run(exe, '--keyboard-report', looks, out, 180)
    if not rows:
        print('every control in reach of the keyboard' if not failed else 'not every page was looked at')
        return 1 if failed else 0
    groups = {}
    for parts in rows:
        groups.setdefault(parts[0], []).append(parts)
    for page, found in sorted(groups.items()):
        print(page)
        for r in found:
            print('   ', r[1], '|', r[4] if len(r) > 4 else '', '|', r[2], '|', r[3][:120])
    print(len(rows), 'findings')
    return 1


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
