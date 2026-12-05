"""[ui-sablon-kadraj] Every circuit example and world template opened in the studio as it opens for a user, its framing
checked: no part under the schematic's tool strip or coordinate readout, no world object past the view's edges, no room
obstacle blocking every view of the scene.

    python tools/scripts/frame_check.py <RobotWinStudio.exe> [--out report.txt]

Exits 1 when a template has a problem, and prints them."""
import os, subprocess, sys, tempfile

def main():
    if len(sys.argv) < 2:
        print(__doc__)
        return 2
    exe = sys.argv[1]
    out = sys.argv[sys.argv.index('--out') + 1] if '--out' in sys.argv else os.path.join(tempfile.gettempdir(), 'rw_frame_check.txt')
    subprocess.run([exe, '--frame-check', out], timeout=1800)
    text = open(out, encoding='utf-8').read()
    bad = [l for l in text.splitlines() if l and 'tamam' not in l and not l.startswith('sonuç')]
    for l in bad:
        print(l)
    print(f"{text.count('tamam')} templates framed, {len(bad)} with problems")
    return 1 if bad else 0

if __name__ == '__main__':
    sys.exit(main())
