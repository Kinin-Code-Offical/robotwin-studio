"""[d19-10] Performance from release to release.

    python tools/scripts/perf_history.py add <run.json> --version 0.12.0 [--date 2026-12-02] [--calibration 48.5]
        adds a --perf-check --perf-json run to tools/perf/history.json (a version already there is replaced);
        --calibration scores a run timed with the old, engine-made workload by the new one's time on the same computer
    python tools/scripts/perf_history.py render
        writes docs/images/perf-history.svg and docs/images/en/perf-history.svg (each template's score, version by version,
        in a small chart of its own) and the table in docs/gelistirici/PERFORMANS.md and docs/PERFORMANCE.md between their markers
    python tools/scripts/perf_history.py check [--tolerance 25]
        the newest version against the one before it: a template more than the tolerance slower is named; exit 1 then

The score is a template's milliseconds of computing per simulated second divided by a fixed CPU workload timed in the
same run, so runs on different computers compare (tools/perf/baseline.json holds the same numbers for one computer).
"""
import io
import json
import os
import sys

here = os.path.dirname(os.path.abspath(__file__))
repo = os.path.normpath(os.path.join(here, '..', '..'))
HISTORY = os.path.join(repo, 'tools', 'perf', 'history.json')
# each language: its chart, its page, the table's first header, the axis note, the decimal mark
LANGS = [
    (os.path.join(repo, 'docs', 'images', 'perf-history.svg'), os.path.join(repo, 'docs', 'gelistirici', 'PERFORMANS.md'),
     'Şablon', 'puan (ms / benzetim saniyesi ÷ kalibrasyon), her şablon kendi ölçeğinde; kırmızı: ilk sürümden %25''ten çok yavaş', ','),
    (os.path.join(repo, 'docs', 'images', 'en', 'perf-history.svg'), os.path.join(repo, 'docs', 'PERFORMANCE.md'),
     'Template', 'score (ms per simulated second ÷ calibration), each template on its own scale; red: over 25 % slower than the first release', '.'),
]
BEGIN, END = '<!-- perf-history:begin -->', '<!-- perf-history:end -->'



def load():
    if not os.path.exists(HISTORY):
        return {'runs': []}
    return json.load(io.open(HISTORY, encoding='utf-8'))


def save(h):
    io.open(HISTORY, 'w', encoding='utf-8', newline='\n').write(json.dumps(h, ensure_ascii=False, indent=2) + '\n')


def vkey(v):
    parts = []
    for p in v.split('.'):
        try:
            parts.append(int(p))
        except ValueError:
            parts.append(-1)
    return parts


def add(path, version, date, calibration=None):
    run = json.load(io.open(path, encoding='utf-8-sig'))
    if run.get('calibration') != 'cpu-1':
        if calibration is None:
            sys.exit(f"{path}: timed with the old calibration (the engine's own physics); give --calibration <ms> of cpu-1 on the same computer")
        for v in run['templates'].values():
            v['score'] = v['ms_per_s'] / calibration
        run['calibration_ms'] = calibration
    h = load()
    entry = {'version': version, 'date': date or run.get('created', '')[:10], 'commit': run.get('commit', '')[:12], 'machine': run.get('machine', ''),
             'calibration_ms': run.get('calibration_ms'),
             'scores': {k: v['score'] for k, v in sorted(run['templates'].items())}}
    h['runs'] = [r for r in h['runs'] if r['version'] != version] + [entry]
    h['runs'].sort(key=lambda r: vkey(r['version']))
    save(h)
    print('added', version, len(entry['scores']), 'templates')


def templates(h):
    names = []
    for r in h['runs']:
        for k in r['scores']:
            if k not in names:
                names.append(k)
    return sorted(names)


def render():
    for svg, page, head, note, mark in LANGS:
        render_one(svg, page, head, note, mark)


def render_one(SVG, PAGE, head, note, mark):
    h = load()
    runs = h['runs']
    names = templates(h)
    if not runs:
        print('no runs')
        return
    # small multiples: each template in its own cell (its own scale), its last score and its change from the first
    # version it has; slower in the warning colour, faster in green, so many templates read at a glance
    cols, cw, ch, pad = 4, 225, 74, 10
    rows_n = (len(names) + cols - 1) // cols
    w, hgt = cols * cw, rows_n * ch + 40
    out = [f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {w} {hgt}" font-family="Segoe UI, sans-serif" font-size="12">',
           f'<rect width="{w}" height="{hgt}" fill="#FFFFFF"/>']
    versions = ' · '.join(r['version'] for r in runs)
    out.append(f'<text x="{pad}" y="18" fill="#4A5260">{note} · {versions}</text>')
    for k, n in enumerate(names):
        cx, cy = (k % cols) * cw, 28 + (k // cols) * ch
        pts = [(i2, r['scores'][n]) for i2, r in enumerate(runs) if r['scores'].get(n, 0) > 0]
        out.append(f'<rect x="{cx + 4}" y="{cy + 4}" width="{cw - 8}" height="{ch - 8}" fill="none" stroke="#E3E6EB"/>')
        out.append(f'<text x="{cx + pad}" y="{cy + 20}" fill="#1F2430">{n}</text>')
        if not pts:
            continue
        first, last = pts[0][1], pts[-1][1]
        change = (last / first - 1) * 100 if len(pts) > 1 else 0
        colour = '#C0392B' if change > 25 else '#2E8B57' if change < -25 else '#4A5260'
        label = f'{last:.3g}'.replace('.', mark) + (f' ({"+" if change >= 0 else "−"}{abs(change):.0f} %)' if len(pts) > 1 else '')
        out.append(f'<text x="{cx + cw - pad}" y="{cy + 20}" text-anchor="end" fill="{colour}">{label}</text>')
        lo2, hi2 = min(v for _, v in pts), max(v for _, v in pts)
        if hi2 <= lo2:
            hi2 = lo2 * 1.1 + 1e-12
        x0, x1, y0, y1 = cx + pad, cx + cw - pad, cy + ch - 12, cy + 30

        def px(i2):
            return x0 + (x1 - x0) * (i2 / (len(runs) - 1) if len(runs) > 1 else 0.5)

        def py(v):
            return y0 - (y0 - y1) * (v - lo2) / (hi2 - lo2)

        if len(pts) > 1:
            out.append('<polyline fill="none" stroke="%s" stroke-width="2" points="%s"/>' % (colour, ' '.join(f'{px(a):.1f},{py(b):.1f}' for a, b in pts)))
        for a, b in pts:
            out.append(f'<circle cx="{px(a):.1f}" cy="{py(b):.1f}" r="2.5" fill="{colour}"/>')
    out.append('</svg>')
    os.makedirs(os.path.dirname(SVG), exist_ok=True)
    io.open(SVG, 'w', encoding='utf-8', newline='\n').write('\n'.join(out) + '\n')

    # the table: each version's score, and its change from the version before
    rows = [f'| {head} | ' + ' | '.join(r['version'] for r in runs) + ' |', '| --- |' + ' ---: |' * len(runs)]
    for n in names:
        cells, prev = [], None
        for r in runs:
            v = r['scores'].get(n)
            if v is None:
                cells.append('—')
                continue
            s = f'{v:.3g}'.replace('.', mark)
            if prev:
                ch = (v / prev - 1) * 100
                s += f' ({"+" if ch >= 0 else "−"}{abs(ch):.0f} %)'
            cells.append(s)
            prev = v
        rows.append(f'| {n} | ' + ' | '.join(cells) + ' |')
    page = io.open(PAGE, encoding='utf-8').read()
    i, j = page.index(BEGIN), page.index(END)
    page = page[:i + len(BEGIN)] + '\n\n' + '\n'.join(rows) + '\n\n' + page[j:]
    io.open(PAGE, 'w', encoding='utf-8', newline='\n').write(page)
    print('rendered', len(runs), 'versions,', len(names), 'templates')


def check(tolerance):
    runs = load()['runs']
    if len(runs) < 2:
        print('one version: nothing to compare')
        return 0
    a, b = runs[-2], runs[-1]
    slower = []
    for n, v in sorted(b['scores'].items()):
        p = a['scores'].get(n)
        if p and v > p * (1 + tolerance / 100):
            slower.append(f'{n}: {p:.3g} -> {v:.3g} (+{(v / p - 1) * 100:.0f} %)')
    print(f'{a["version"]} -> {b["version"]}: ' + ('; '.join(slower) if slower else 'no template slower than ' + str(tolerance) + ' %'))
    return 1 if slower else 0


def main(argv):
    if not argv:
        print(__doc__)
        return 2
    cmd = argv[0]
    opt = {argv[i]: argv[i + 1] for i in range(1, len(argv) - 1) if argv[i].startswith('--')}
    if cmd == 'add':
        add(argv[1], opt['--version'], opt.get('--date'), float(opt['--calibration']) if '--calibration' in opt else None)
        return 0
    if cmd == 'render':
        render()
        return 0
    if cmd == 'check':
        return check(float(opt.get('--tolerance', '25')))
    print(__doc__)
    return 2


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
