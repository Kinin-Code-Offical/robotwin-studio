"""[akicilik-olcum] How smooth the app's live runs are, against limits.

    python tools/scripts/smooth_check.py <bench.txt.json>

reads what `RobotWinStudio.exe --bench bench.txt` wrote beside its report and prints a line a world; exit 1 when one is
past a limit. An average frame rate hides a frame that stands still and the next that jumps: the limits are on how evenly
the motion advances, on how soon a control shows and on the longest stops. They are set against the run's own frame time
where the computer decides it (a runner without a graphics card draws ten frames a second), so they tell a fault of the
program's from a slow computer.
"""
import io
import json
import sys

# name in the file, what it is, the limit: a number, or the share of a frame and the milliseconds added to it
LIMITS = [
    ('start.jump_ms', 'start: largest jump', (2, 60)),
    ('run.motion.unevenness', 'unevenness of the motion', 1.0),
    ('run.motion.jump_ms', 'largest jump', (3, 40)),
    ('run.motion.control_ms', 'control to picture', (2.5, 25)),
    ('run.motion.control_worst_ms', 'the slowest of them', (6, 100)),
    ('run.gate_wait_ms', 'longest wait for the simulation', 60),
    ('run.gc_longest_ms', 'longest stop of the collector', 80),
]


def value(node, path):
    for key in path.split('.'):
        if not isinstance(node, dict) or node.get(key) is None:
            return None
        node = node[key]
    return node


def main():
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    data = json.load(io.open(sys.argv[1], encoding='utf-8-sig'))
    bad = 0
    for world, d in data['templates'].items():
        frame = value(d, 'run.mean_ms')
        if frame is None:
            print('%-16s not run' % world)
            continue
        print('%-16s %5.1f ms a frame, slowest hundredth %5.1f ms, x%.2f real time' % (world, frame, value(d, 'run.slowest_1_ms') or 0, value(d, 'run.real_time') or 0))
        for path, name, limit in LIMITS:
            v = value(d, path)
            if v is None:
                continue
            most = limit if not isinstance(limit, tuple) else limit[0] * frame + limit[1]
            if v > most:
                bad += 1
                print('  OVER: %s %.4g, at most %.4g' % (name, v, most))
    print('%d world(s), %d past a limit' % (len(data['templates']), bad))
    sys.exit(1 if bad else 0)


if __name__ == '__main__':
    main()
