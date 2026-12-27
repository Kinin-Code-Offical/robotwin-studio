"""What the interface checks (contrast_check, layout_check, keyboard_check) share: the studio started once for each page
or window state, a few side by side, each adding its findings to a report of its own; the reports joined in the states'
order. A state that ends in an error or never ends is no pass: it is told, and the check fails. A leading NAME=value in a
state goes to the studio's environment.

WINDOWS are the states that open a window of its own beside the main one: the layout and the keyboard checks look at that
window. A new window gets a state here.
"""
import concurrent.futures
import io
import os
import subprocess
import tempfile

WORLD, SHEET = ['--page', 'world', '--fault'], ['--page', 'schematic', '--example', 'motor-driver', '--fault']
WINDOWS = {
    'new project': ['--page', 'home', '--fault', 'new-project'],
    'example info': ['--page', 'home', '--fault', 'example-info:line-follower'],
    'project check': ['--page', 'schematic', '--fault', 'check-demo', '--wait', '20'],
    'versions': ['--page', 'schematic', '--example', 'obstacle-avoider', '--fault', 'versions-demo', '--wait', '3'],
    'version compare': ['--page', 'schematic', '--example', 'obstacle-avoider', '--fault', 'versions-compare', '--wait', '3'],
    'variants': SHEET + ['variants-window', '--wait', '12'],
    'bill of materials': SHEET + ['bom', '--wait', '3'],
    'footprint': ['--page', 'pcb', '--example', 'motor-driver', '--fault', 'fpeditor'],
    'sketch': ['--page', 'model', '--fault', 'sketch-fillet'],
    'part creator': ['--page', 'library', '--fault', 'creator'],
    'library manager': ['--page', 'library', '--fault', 'manager'],
    'materials': WORLD + ['material-editor', '--wait', '3'],
    'drawing sheet': ['--page', 'model', '--fault', 'drawing', '--wait', '2'],
    'tolerance chain': WORLD + ['tolerance', '--wait', '2'],
    'experiment': ['ROBOTWIN_EXPERIMENT=1'] + WORLD + ['sarkac'],
    'measure graph': ['ROBOTWIN_EXPERIMENT=graph'] + WORLD + ['sarkac'],
    'pid': WORLD + ['car', '--pid', 'TT Redüktörlü Motor 1:48', '--wait', '8'],
    'hmi': WORLD + ['empty:plc:hmi-designer'],
    'plc': WORLD + ['empty:plc'],
    'fbd': WORLD + ['empty:plc:fbd:fbd-window:net2'],
    'ladder': WORLD + ['empty:plc:ld:ladder-window'],
    'render': WORLD + ['sarkac', '--analysis', '--render-seconds', '0.2', '--wait', '20'],
}

JOBS = max(1, min(4, (os.cpu_count() or 2) // 2))


def run(exe, flag, states, out, timeout=300):
    """states: argument lists for the studio. Returns the report's rows (split at tabs) and the states that did not end well."""
    if os.path.isdir(out):   # (found out after the last state, it would cost the whole round)
        raise SystemExit(f'--out names a file: {out} is a folder')
    failed, lines = [], []
    with tempfile.TemporaryDirectory(prefix='robotwin-ui-') as folder:
        def one(i):
            report = os.path.join(folder, f'{i}.rows')   # not .txt: some states write a log of their own there
            given = [a for a in states[i] if a.split('=')[0].isupper() and '=' in a]
            own = os.path.join(folder, f't{i}')   # a temporary folder of its own: some states write a sketch and its libraries there
            os.makedirs(own)
            limit = timeout * (2 if '--render-seconds' in states[i] else 1)   # these run the world for some seconds first
            cmd = [os.path.abspath(exe), '--snapshot', os.path.join(folder, f'{i}.png'), flag, report] + [a for a in states[i] if a not in given]
            try:
                r = subprocess.run(cmd, timeout=limit, stdout=subprocess.DEVNULL, stderr=subprocess.PIPE,
                                   env=dict(os.environ, TEMP=own, TMP=own, **dict(a.split('=', 1) for a in given)))
                why = None if r.returncode == 0 else f'exit {r.returncode} {r.stderr.decode("utf-8", "replace").strip()[:300]}'
            except subprocess.TimeoutExpired:
                why = f'no end in {limit} s'
            return report, why

        with concurrent.futures.ThreadPoolExecutor(JOBS) as pool:
            for i, (report, why) in enumerate(pool.map(one, range(len(states)))):
                if why:
                    failed.append(' '.join(states[i]) + ': ' + why)
                    print('FAILED', failed[-1], flush=True)
                if os.path.exists(report):
                    lines += io.open(report, encoding='utf-8').read().splitlines()
    if os.path.exists(out):
        os.remove(out)
    if lines:
        io.open(out, 'w', encoding='utf-8', newline='\n').write('\n'.join(lines) + '\n')
    print(f'{len(states)} states looked at, {len(failed)} failed', flush=True)
    return [l.split('\t') for l in lines], failed
