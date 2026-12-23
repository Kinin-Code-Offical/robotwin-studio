"""Renders the guide's pictures from docs/images/shots.json.

    python tools/scripts/doc_images.py <RobotWinStudio.exe> [--lang en] [--all] [--jobs N] [name ...]

Turkish pictures go to docs/images/<name>.png, others to docs/images/<lang>/<name>.png. With names, only those.
Each picture is the app's own --snapshot of a page (see docs/TOOLS.md); "crop" and "resize" are applied after.
A shot with "gif": true is a moving picture (<name>.gif): the app writes it itself from its args (--frames,
--frame-interval, --frame-step, --frame-crop, --frame-scale). "{images}" in an argument is docs/images: the worlds some
pictures show are in its worlds folder.

A picture that looks as it did is left as it is (a repository keeps every version of a picture): only what changed on the
page is written, with 256 colours where the eye does not miss the rest (a third of the size). --all writes them all. docs/images/made.json records the version each one was last looked at with;
doc_check.py says which were not since the version in Directory.Build.props.

The app runs with a fresh profile of its own on a drive letter mapped for the run (subst): a picture that shows a folder
shows R:\\Documents\\..., not a path of the computer it was made on.
"""
import contextlib, io, json, os, re, shutil, subprocess, sys, tempfile, threading
from concurrent.futures import ThreadPoolExecutor

here = os.path.dirname(os.path.abspath(__file__))
repo = os.path.normpath(os.path.join(here, '..', '..'))
images = os.path.join(repo, 'docs', 'images')
record = os.path.join(images, 'made.json')


def version():
    return re.search(r'<RobotWinVersion>([^<]+)<', io.open(os.path.join(repo, 'Directory.Build.props'), encoding='utf-8-sig').read()).group(1)


@contextlib.contextmanager
def neutral_profile():
    """An empty profile under a free drive letter: the environment the app is started with, and a folder for its raw pictures."""
    kept = tempfile.mkdtemp(prefix='rw-pictures-')
    letter = next(c for c in 'RWPQSTUVXYZ' if not os.path.exists(c + ':\\')) + ':'
    subprocess.run(['subst', letter, kept], check=True)
    try:
        for d in ('Temp', 'Raw'):
            os.makedirs(os.path.join(kept, d))
        yield dict(os.environ, ROBOTWIN_PROFILE=letter + '\\', TEMP=letter + '\\Temp', TMP=letter + '\\Temp'), os.path.join(kept, 'Raw')
    finally:
        subprocess.run(['subst', letter, '/d'])
        shutil.rmtree(kept, ignore_errors=True)


def looks_same(a, b):
    """True when no part of the two pictures (a 24-pixel square, averaged) differs by more than a barely seen step."""
    from PIL import Image, ImageChops
    one, two = Image.open(a), Image.open(b)
    if one.size != two.size or getattr(one, 'n_frames', 1) != getattr(two, 'n_frames', 1):
        return False
    small = (max(1, one.width // 24), max(1, one.height // 24))
    diff = ImageChops.difference(one.convert('RGB').resize(small, Image.BOX), two.convert('RGB').resize(small, Image.BOX))
    return max(high for _, high in diff.getextrema()) <= 6


def fewer_colours(im):
    """The picture with 256 dithered colours, or itself where that is seen (many small coloured letters) or saves nothing much."""
    from PIL import Image, ImageChops
    full = im.convert('RGB')
    palette = full.quantize(256, method=Image.Quantize.FASTOCTREE)
    small = full.quantize(palette=palette, dither=Image.Dither.FLOYDSTEINBERG)
    counts = ImageChops.difference(full, small.convert('RGB')).histogram()
    mean_square = sum(n * (i % 256) ** 2 for i, n in enumerate(counts)) / (full.width * full.height * 3)
    if mean_square > 255 ** 2 / 10 ** 3.5:   # under 35 dB
        return im
    sizes = []
    for one in (full, small):
        out = io.BytesIO()
        one.save(out, 'PNG', optimize=True)
        sizes.append(out.tell())
    return small if sizes[1] < 0.75 * sizes[0] else im


def picture(exe, name, spec, lang, target, base, raws):
    """One picture into target's place; 'same', 'new', or None when the app made none."""
    from PIL import Image
    args = [a.replace('{images}', images) for a in (spec if isinstance(spec, list) else spec['args'])]
    first = [os.path.normpath(spec['open'].replace('{images}', images))] if isinstance(spec, dict) and 'open' in spec else []
    moving = isinstance(spec, dict) and spec.get('gif', False)
    raw = os.path.join(raws, (lang or 'tr') + '-' + name + ('.gif' if moving else '.png'))   # beside the docs a build took them for docs
    env = dict(base, **spec.get('env', {})) if isinstance(spec, dict) else base   # a window the app opens on a variable
    try:
        subprocess.run([exe] + first + ['--snapshot', raw] + args + (['--lang', lang] if lang else []), timeout=900,
                       stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, env=env)
    except subprocess.TimeoutExpired:
        return None
    report = os.path.splitext(raw)[0] + '.txt'   # an end-to-end check's report beside its picture: not a doc file
    if os.path.exists(report):
        os.remove(report)
    if not os.path.exists(raw):
        return None
    if not moving:
        im = Image.open(raw)
        if 'crop' in spec:
            im = im.crop(tuple(spec['crop']))
        if 'resize' in spec:
            im = im.resize(tuple(spec['resize']), Image.LANCZOS)
        im.load()
        fewer_colours(im).save(raw, optimize=True)
    if os.path.exists(target) and '--all' not in sys.argv and looks_same(raw, target):
        os.remove(raw)
        return 'same'
    shutil.move(raw, target)
    return 'new'


def main(argv):
    if not argv:
        print(__doc__)
        return 2
    exe = os.path.abspath(argv[0])   # the app is started from its own profile's folder
    lang, jobs, names = None, 1, []
    rest = iter(argv[1:])
    for a in rest:
        if a == '--lang':
            lang = next(rest)
        elif a == '--jobs':
            jobs = max(1, int(next(rest)))
        elif a != '--all':
            names.append(a)
    shots = json.load(io.open(os.path.join(images, 'shots.json'), encoding='utf-8'))['shots']
    folder = '' if lang in (None, 'tr') else lang + '/'
    os.makedirs(os.path.join(images, folder), exist_ok=True)
    now, failed, lock = version(), [], threading.Lock()

    def one(name, base, raws):
        moving = isinstance(shots[name], dict) and shots[name].get('gif', False)
        file = folder + name + ('.gif' if moving else '.png')
        how = picture(exe, name, shots[name], lang, os.path.join(images, *file.split('/')), base, raws)
        with lock:
            print(how or 'FAILED', name, flush=True)
            if how is None:
                failed.append(name)
                return
            made = json.load(io.open(record, encoding='utf-8')) if os.path.exists(record) else {}
            made[file] = now
            with io.open(record, 'w', encoding='utf-8', newline='\n') as f:
                f.write(json.dumps(dict(sorted(made.items())), indent=1) + '\n')

    with neutral_profile() as (base, raws), ThreadPoolExecutor(jobs) as pool:
        list(pool.map(lambda n: one(n, base, raws), [n for n in shots if not names or n in names]))
    return 1 if failed else 0


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
