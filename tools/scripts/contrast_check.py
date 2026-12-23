"""Finds text that cannot be read, in every theme: the studio's --contrast-report over its pages, the guide's picture
states (dialogs, popups, tuners) and every Help chapter.

    python tools/scripts/contrast_check.py <RobotWinStudio.exe> [--quick] [--part k/n] [--out report.txt]

Every page goes through all 16 themes; the picture states and Help chapters through the four most unlike each other
(graphite, light, black, pink). --quick: the pages only, in those four. --part 2/3: every third state from the second on,
to run the parts side by side, each with an --out of its own. Each finding is a text under WCAG AA's
contrast against what lies behind it: 4.5:1 for small text, 3:1 from 24 px (or 18.66 px bold) (see docs/TOOLS.md,
--contrast-report), or a control with no style of the theme's, drawn by Windows. Exits 1 when there is any, or when a state
ended in an error or never, and prints them grouped.
"""
import collections, io, json, os, sys, tempfile

import ui_runs

here = os.path.dirname(os.path.abspath(__file__))
repo = os.path.normpath(os.path.join(here, '..', '..'))

THEMES = ['koyu', 'siyah', 'gece', 'okyanus', 'orman', 'murdum', 'gul-gece', 'kahve', 'karsitlik',
          'acik', 'kagit', 'pembe', 'seftali', 'lavanta', 'nane', 'gok']
FULL = ['koyu', 'acik', 'siyah', 'pembe']
PAGES = ['home', 'settings', 'library', 'schematic', 'pcb', 'code', 'model', 'assembly']


def states(quick):
    pages = [['--page', p] for p in PAGES]
    # with a design open too: the text the canvases draw themselves (designators, pad names, values) is judged as well
    pages += [['--page', p, '--example', 'motor-driver'] for p in ('schematic', 'pcb')]
    # a world running: the labels, measurements and overlays over the 3D view are judged against the scene itself
    pages += [['--page', 'world', '--fault', t, '--simulate', '1'] for t in ('servo-arm', 'factory-cell')]
    pages.append(['--page', 'world', '--fault', 'explorer'])   # [l11] the project explorer open beside the rail
    if quick:
        return pages, []
    more = []
    shots = json.load(io.open(os.path.join(repo, 'docs', 'images', 'shots.json'), encoding='utf-8'))['shots']
    images = os.path.join(repo, 'docs', 'images')
    for spec in shots.values():
        # ("{images}" is docs/images, as doc_images.py reads it: the worlds some pictures open are kept there. Passed on as
        # written, the app was asked for a file of that name and the state never ended)
        a = [x.replace('{images}', images) for x in (spec if isinstance(spec, list) else spec['args'])]
        if a[a.index('--page') + 1] == 'splash':
            continue
        # colours, not results: short runs
        for key, cap in (('--simulate', 1.0), ('--wait', 2.0)):
            if key in a:
                i = a.index(key)
                a[i + 1] = str(min(float(a[i + 1]), cap))
        more.append(a)
    for chapter in [str(n) for n in range(1, 13)] + ['news']:
        more.append(['--page', 'help', '--fault', chapter, '--wait', '1'])
    return pages, more


def main(argv):
    if not argv:
        print(__doc__)
        return 2
    exe = argv[0]
    quick = '--quick' in argv
    out = argv[argv.index('--out') + 1] if '--out' in argv else os.path.join(tempfile.gettempdir(), 'robotwin-contrast.txt')
    pages, more = states(quick)
    looks = [['--theme', theme] + a + ([] if '--size' in a else ['--size', '1600x1000'])
             for theme in (FULL if quick else THEMES) for a in pages + (more if theme in FULL else [])]
    if '--part' in argv:
        k, n = (int(x) for x in argv[argv.index('--part') + 1].split('/'))
        looks = looks[k - 1::n]
    rows, failed = ui_runs.run(exe, '--contrast-report', looks, out)
    if not rows:
        print('every text readable' if not failed else 'not every state was looked at')
        return 1 if failed else 0
    grouped = collections.defaultdict(list)
    for page, theme, ratio, colours, where, text in (r[:6] for r in rows if len(r) >= 6):
        grouped[(where, text)].append((theme, ratio, colours, page))
    for (where, text), hits in sorted(grouped.items(), key=lambda kv: -len(kv[1])):
        theme, ratio, colours, page = hits[0]
        if colours == 'Windows':
            print(f'drawn by Windows, not by the theme: {text}  ({page})  {where}')
            continue
        print(f'{ratio}:1  {colours}  "{text}"  ({page}; {", ".join(sorted({h[0] for h in hits}))})  {where}')
    print(f'{len(grouped)} findings, report: {out}')
    return 1


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
