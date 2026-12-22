"""What the interface checks (contrast_check, layout_check, keyboard_check) share: the studio started once for each page
or window state, a few side by side, each adding its findings to a report of its own; the reports joined in the states'
order. A state that ends in an error or never ends is no pass: it is told, and the check fails.
"""
import concurrent.futures
import io
import os
import subprocess
import tempfile

JOBS = max(1, min(4, (os.cpu_count() or 2) // 2))


def run(exe, flag, states, out, timeout=300):
    """states: argument lists for the studio. Returns the report's rows (split at tabs) and the states that did not end well."""
    failed, lines = [], []
    with tempfile.TemporaryDirectory(prefix='robotwin-ui-') as folder:
        def one(i):
            report = os.path.join(folder, f'{i}.txt')
            cmd = [os.path.abspath(exe), '--snapshot', os.path.join(folder, f'{i}.png'), flag, report] + states[i]
            try:
                r = subprocess.run(cmd, timeout=timeout, stdout=subprocess.DEVNULL, stderr=subprocess.PIPE)
                why = None if r.returncode == 0 else f'exit {r.returncode} {r.stderr.decode("utf-8", "replace").strip()[:300]}'
            except subprocess.TimeoutExpired:
                why = f'no end in {timeout} s'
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
