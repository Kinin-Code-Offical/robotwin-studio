"""Makes the demo video from the app's own frames: a few worlds running, each after a short title card.

    python tools/scripts/demo_video.py <RobotWinStudio.exe> [--lang en] [--out docs/assets/demo/robotwin-demo-en.mp4]

Each scene is the app's --snapshot <dir>.frames (the moving-picture capture, frames written as PNGs, the world stepped
on between them: see docs/TOOLS.md); stills are one --snapshot repeated. The title cards are drawn here in the
interface's colours (flat, no gradients), and ffmpeg from the imageio-ffmpeg package joins everything into an H.264
MP4 (yuv420p, +faststart) that browsers play inline. Frames go to a temporary folder that is removed afterwards.
"""
import os
import shutil
import subprocess
import sys
import tempfile

from PIL import Image, ImageDraw, ImageFont

FPS = 25
W, H = 1280, 800                     # the frames are the window at 1600 x 1000 scaled to this
BG, FG, MUTED = (18, 19, 22), (236, 237, 240), (150, 154, 163)

# (args, seconds, still, title EN, subtitle EN, title TR, subtitle TR)
SCENES = [
    (['--page', 'world', '--fault', 'servo-arm:clean', '--simulate', '0.3'], 5, False,
     'Real firmware, real physics', 'An Arduino Uno runs its sketch; two servos turn the arm',
     'Gerçek yazılım, gerçek fizik', 'Arduino Uno kodunu çalıştırıyor; iki servo kolu döndürüyor'),
    (['--page', 'schematic', '--example', 'motor-driver'], 3, True,
     'Draw the circuit', 'Live analog simulation, scope, multimeter, ERC',
     'Devreyi çizin', 'Canlı analog simülasyon, osiloskop, multimetre, ERC'),
    (['--page', 'pcb', '--example', 'motor-driver'], 3, True,
     'Lay out the board', 'Routing, copper pours, DRC, Gerber and KiCad export',
     'Kartı çıkarın', 'Yol çizimi, bakır alanlar, DRC, Gerber ve KiCad çıktısı'),
    (['--page', 'world', '--fault', 'su-bardagi:clean', '--simulate', '3.0'], 4, False,
     'Liquids that pour', '40 000 particles with water\'s density, viscosity and surface tension',
     'Dökülen sıvılar', 'Suyun yoğunluğu, akmazlığı ve yüzey gerilimiyle 40 000 parçacık'),
    (['--page', 'world', '--fault', 'ps5-plane:fly:studio:game:chase', '--simulate', '4'], 5, False,
     'Fly what you built', 'A PS5 pad and an ESP32 flight board take the plane off the runway',
     'Yaptığınızı uçurun', 'PS5 kumandası ve ESP32 uçuş kartı uçağı pistten kaldırıyor'),
    (['--page', 'world', '--fault', 'solid-rocket:clean:follow', '--simulate', '1.7', '--frame', 'Fırlatma rampası', '--distance', '3'], 4, False,
     'Gas, heat and rockets', 'A solid-fuel motor ignites through its real chain and lifts off',
     'Gaz, ısı ve roketler', 'Katı yakıtlı motor gerçek zinciriyle ateşleniyor ve kalkıyor'),
]

CLOSING = ('RobotWin Studio', 'Circuit · PCB · Code · Part · Assembly · World', 'kinin-code-offical.github.io/robotwin-studio')
CLOSING_TR = ('RobotWin Studio', 'Devre · PCB · Kod · Parça · Montaj · Dünya', 'kinin-code-offical.github.io/robotwin-studio')


def font(size, bold=False):
    for name in (['segoeuib.ttf', 'arialbd.ttf'] if bold else ['segoeui.ttf', 'arial.ttf']):
        p = os.path.join(os.environ.get('WINDIR', 'C:/Windows'), 'Fonts', name)
        if os.path.exists(p):
            return ImageFont.truetype(p, size)
    return ImageFont.load_default()


def card(lines):
    im = Image.new('RGB', (W, H), BG)
    d = ImageDraw.Draw(im)
    sizes = [(56, True, FG), (28, False, MUTED), (24, False, MUTED)]
    total = sum(s[0] * 1.6 for s in sizes[:len(lines)])
    y = (H - total) / 2
    for text, (size, bold, colour) in zip(lines, sizes):
        f = font(size, bold)
        w = d.textlength(text, font=f)
        d.text(((W - w) / 2, y), text, font=f, fill=colour)
        y += size * 1.6
    return im


def run(exe, args, out, lang, frames=None):
    cmd = [exe, '--snapshot', out] + args + ['--size', '1600x1000']
    if frames:
        cmd += ['--frames', str(frames), '--frame-interval', str(1000 // FPS), '--frame-scale', '0.64']
    if lang:
        cmd += ['--lang', lang]
    subprocess.run(cmd, timeout=1800, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)


def main(argv):
    if not argv:
        print(__doc__)
        return 2
    exe = argv[0]
    lang = argv[argv.index('--lang') + 1] if '--lang' in argv else None
    en = lang == 'en'
    here = os.path.dirname(os.path.abspath(__file__))
    repo = os.path.normpath(os.path.join(here, '..', '..'))
    out = argv[argv.index('--out') + 1] if '--out' in argv else os.path.join(repo, 'docs', 'assets', 'demo', 'robotwin-demo-%s.mp4' % ('en' if en else 'tr'))
    work = tempfile.mkdtemp(prefix='rwdemo_')
    seq = os.path.join(work, 'seq')
    os.makedirs(seq)
    n = 0

    def add(im, count):
        nonlocal n
        im = im.convert('RGB')
        if im.size != (W, H):
            im = im.resize((W, H), Image.LANCZOS)
        for _ in range(count):
            im.save(os.path.join(seq, '%05d.png' % n))
            n += 1

    try:
        for k, (args, seconds, still, t_en, s_en, t_tr, s_tr) in enumerate(SCENES):
            add(card([t_en, s_en] if en else [t_tr, s_tr]), int(FPS * 1.6))
            if still:
                p = os.path.join(work, 'still%d.png' % k)
                run(exe, args, p, lang)
                if os.path.exists(p):
                    add(Image.open(p), FPS * seconds)
                else:
                    print('missing still', k)
                continue
            d = os.path.join(work, 'scene%d.frames' % k)
            run(exe, args, d, lang, FPS * seconds)
            got = sorted(f for f in os.listdir(d)) if os.path.isdir(d) else []
            if not got:
                print('missing scene', k)
            for f in got:
                add(Image.open(os.path.join(d, f)), 1)
            print('scene', k, len(got), 'frames', flush=True)
        add(card(list(CLOSING if en else CLOSING_TR)), FPS * 3)
        import imageio_ffmpeg
        ff = imageio_ffmpeg.get_ffmpeg_exe()
        os.makedirs(os.path.dirname(os.path.abspath(out)), exist_ok=True)
        subprocess.run([ff, '-y', '-loglevel', 'error', '-framerate', str(FPS), '-i', os.path.join(seq, '%05d.png'),
                        '-c:v', 'libx264', '-preset', 'slow', '-crf', '24', '-pix_fmt', 'yuv420p', '-movflags', '+faststart', out], check=True)
        print('wrote', out, os.path.getsize(out) // 1024, 'KB,', n, 'frames')
    finally:
        shutil.rmtree(work, ignore_errors=True)
    return 0


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
