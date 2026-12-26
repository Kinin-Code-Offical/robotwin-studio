"""Keeps the documentation true to the code it describes.

  1. Code paths: every `path/with/a/slash.ext` written in backticks names a file that exists (a shortened path matches
     its end, `CoreSim/.../File.cs` any folder in between).
  2. The .NET version: `.NET N` and `netN.0` say the version the projects target.
  3. Menu paths: each step of a **A → B → C** path in the user guide is a text the app shows (the Turkish guide against
     the app's sources, the English guide against the English language pack as well).
  5. [d21-1] Test classes: every `NameTests` written in backticks is a test class of the repository (a renamed or
     removed test cannot stay cited as the evidence of a validation).
  4. [d1] Buttons, tabs, menus, boxes and settings: a name in bold followed by "düğmesi", "sekmesi", "menüsü" … ("button",
     "tab", "menu" … in the English guide) is a text the app shows too.
  7. Pictures and links: every picture and every link to a file of the repository finds one (a guide went out with a picture
     that had not been taken yet).
  8. The changelog: the newest release's part is what its tag holds (a rebase over a release sets a new line down in it).
  9. The API page in both languages: a method has its row in each, and the row names the same parameters, fields and words.
  The app's texts are its string literals and XAML values, comments left out (a name kept only in a comment, such as the
  old "Özellik ekle", is not on screen), and for the English guide the language pack's translations of those texts.

Exit code 1 with --check when anything is off (CI). Intentional exceptions are listed in IGNORE below, with why.

    python tools/scripts/doc_check.py [--check]
"""
import json
import pathlib
import re
import subprocess
import sys
import urllib.parse

ROOT = pathlib.Path(__file__).resolve().parents[2]

# Not files of this repository, on purpose.
IGNORE_PATHS = {
    # entries inside a .rwproj / .rwworld container (described in the architecture docs)
    "designs/index.json", "firmware/index.json", "library/parts.json", "library/footprints.json", "mechanics/assembly.json", "pcb/board.json",
    # ESP-IDF's own headers, which the hardware-compatible mode's firmware includes
    "driver/mcpwm.h", "driver/ledc.h", "driver/gpio.h", "driver/uart.h", "driver/i2c.h", "driver/rmt.h", "driver/pcnt.h",
}

# Menu steps that are not RobotWin's (Windows' own settings, keys) or are written around a step.
IGNORE_STEPS = {
    "Uygulamalar", "RobotWin Studio", "Değiştir", "Apps", "Modify", "COMx", "Ek bilgi", "More info", "Yine de çalıştır", "Run anyway",
    # a status line the app writes with numbers in it ("NET → osiloskop CH1")
    "osiloskop CH1", "oscilloscope CH1",
    # the English interface's names in the Turkish guide, for a first start in English ("General → Language")
    "General", "Language",
}

# [d1] The guide's history chapter names the interface as it was then.
SKIP_UI = {"11-yenilikler.md", "11-whats-new.md"}
# [d1] A bold name and the word after it that makes it a control ("**Kaydet** düğmesi", "the **Save** button").
CONTROL_TR = re.compile(r"\*\*([^*\n]{2,60}?)\*\*(?:['’][a-zçğıöşü]+)? (?:düğme(?:si|sine|siyle|sinden|leri|lerine)|sekme(?:si|sinde|sine|sinden|leri)|menü(?:sü|sünde|süne|sünden)|kutu(?:su|suna|sunu|sunda)|seçene(?:ği|ğini|ğiyle|ğinde)|ayar(?:ı|ını|ıyla|ında)|anahtar(?:ı|ını|ıyla))\b")
CONTROL_EN = re.compile(r"\*\*([^*\n]{2,60}?)\*\* (?:button|tab|menu|box|check box|checkbox|toggle|option|setting|switch)\b")
LITERAL = re.compile(r'@"((?:[^"]|"")*)"|"((?:[^"\\\n]|\\.)*)"')
XAML_VALUE = re.compile(r'="([^"]*)"')

DOCS = [p for p in ROOT.glob("docs/**/*.md") if "archive" not in p.parts] + [ROOT / n for n in ("README.md", "CONTRIBUTING.md", "SECURITY.md")]
SKIP_VERSION = {"CHANGELOG.md", "11-yenilikler.md", "11-whats-new.md", "YOL_HARITASI.md", "ROADMAP.md"}   # history may name older versions


def repo_files():
    out = []
    for p in ROOT.rglob("*"):
        if not p.is_file():
            continue
        parts = set(p.relative_to(ROOT).parts)
        if parts & {"builds", ".git", "node_modules", "bin", "obj", ".o"}:
            continue
        out.append(str(p.relative_to(ROOT)).replace("\\", "/"))
    return out


def exists(path, files):
    if "..." in path:
        head, tail = path.split("...", 1)
        head, tail = head.rstrip("/"), tail.lstrip("/")
        return any(f.startswith(head) and f.endswith(tail) for f in files)
    return any(f == path or f.endswith("/" + path) for f in files)


def target_major():
    text = (ROOT / "Studio" / "RobotWin.Studio" / "RobotWin.Studio.csproj").read_text(encoding="utf-8")
    m = re.search(r"<TargetFramework>net(\d+)\.0", text)
    return int(m.group(1)) if m else 0


def strip_comments(text):
    """A C# file without its // comments (a // inside a string stays)."""
    out = []
    for line in text.split("\n"):
        quotes, cut = 0, len(line)
        for i in range(len(line) - 1):
            c = line[i]
            if c == '"' and (i == 0 or line[i - 1] != "\\"):
                quotes += 1
            elif c == "/" and line[i + 1] == "/" and quotes % 2 == 0:
                cut = i
                break
        out.append(line[:cut])
    return "\n".join(out)


def corpus(paths):
    """[d1] The texts the app can show: string literals of its C# (comments left out) and the values in its XAML."""
    text = []
    for base in paths:
        for p in (ROOT / base).rglob("*"):
            if "builds" in p.parts or "obj" in p.parts or "bin" in p.parts:
                continue
            if p.suffix == ".cs":
                for m in LITERAL.finditer(strip_comments(p.read_text(encoding="utf-8", errors="replace"))):
                    text.append(m.group(1) if m.group(1) is not None else m.group(2))
            elif p.suffix == ".xaml":
                text.extend(XAML_VALUE.findall(p.read_text(encoding="utf-8", errors="replace")))
    return "\n".join(text)


ROADMAP_STATES = {"bitti", "kismen", "yapilacak"}   # what the site's roadmap page counts and filters (docs/yol-haritasi/index.html)
ROADMAP_PRIORITIES = {"P0", "P1", "P2", "P3"}   # the page's priority filter (P0: safety, security, data loss)


def roadmap_problems():
    """6. The roadmap (docs/_data/yol_haritasi.yml): every item's status is one the site counts (an item marked "tamam" was
    shown as neither done nor open), its priority P0–P3, its id used once (a link to it finds one item), every item has a
    title, no key twice in an item. Read line by line: the file is the site's data, kept to one shape."""
    path = ROOT / "docs" / "_data" / "yol_haritasi.yml"
    if not path.exists():
        return []
    out, seen = [], {}
    item_id, has_title, keys = None, False, {}
    lines = path.read_text(encoding="utf-8").splitlines()

    def close(no):
        if item_id is not None and not has_title:
            out.append(f"docs/_data/yol_haritasi.yml:{no}: item `{item_id}` has no baslik")

    for no, line in enumerate(lines, 1):
        # a value in single quotes writes its own apostrophe twice: a lone one ends the value and the site loses the file
        m = re.match(r"^\s*(?:- )?\w+: '(.*)'\s*$", line)
        if m and re.search(r"(?<!')'(?!')", m.group(1).replace("''", "")):
            out.append(f"docs/_data/yol_haritasi.yml:{no}: a lone ' inside a single-quoted value (write it '')")
        m = re.match(r"^  - id: (\S+)\s*$", line)
        if m:
            close(no)
            item_id, has_title, keys = m.group(1), False, {}
            if item_id in seen:
                out.append(f"docs/_data/yol_haritasi.yml:{no}: item id `{item_id}` again (first at line {seen[item_id]})")
            else:
                seen[item_id] = no
            continue
        if re.match(r"^- id: ", line):   # a phase: the items before it are closed
            close(no)
            item_id = None
            continue
        if item_id is None:
            continue
        # a key twice in one item: the site keeps the last one and drops the first without a word
        m = re.match(r"^    (\w+):", line)
        if m:
            if m.group(1) in keys:
                out.append(f"docs/_data/yol_haritasi.yml:{no}: item `{item_id}` has `{m.group(1)}` twice (first at line {keys[m.group(1)]})")
            else:
                keys[m.group(1)] = no
        if re.match(r"^    baslik: \S", line):
            has_title = True
        m = re.match(r"^    durum: (\S+)\s*$", line)
        if m and m.group(1) not in ROADMAP_STATES:
            out.append(f"docs/_data/yol_haritasi.yml:{no}: item `{item_id}` durum '{m.group(1)}' is none of {', '.join(sorted(ROADMAP_STATES))}")
        m = re.match(r"^    oncelik: (\S+)\s*$", line)
        if m and m.group(1) not in ROADMAP_PRIORITIES:
            out.append(f"docs/_data/yol_haritasi.yml:{no}: item `{item_id}` oncelik '{m.group(1)}' is none of P0, P1, P2, P3")
    close(len(lines))
    return out


def changelog_problems():
    """
    [surum-bolumu] The newest release's part of the changelog is what its tag holds. A rebase over a release sets a new line down under
    the same heading of the released part, and nothing complains. Without the tag here (a shallow clone, a release
    not tagged yet) there is nothing to compare.
    """
    def part(text, version):
        lines = text.replace("\r\n", "\n").split("\n")
        begin = next((i for i, l in enumerate(lines) if l.startswith(f"## [{version}]")), None)
        if begin is None:
            return []
        end = next((i for i in range(begin + 1, len(lines)) if lines[i].startswith("## [")), len(lines))
        return [(i + 1, l) for i, l in enumerate(lines) if begin <= i < end and l.strip()]

    text = (ROOT / "CHANGELOG.md").read_text(encoding="utf-8")
    newest = re.search(r"^## \[(\d[^\]]*)\]", text, re.M)
    if not newest:
        return []
    version = newest.group(1)
    tagged = subprocess.run(["git", "show", f"v{version}:CHANGELOG.md"], cwd=ROOT, capture_output=True)
    if tagged.returncode:
        return []
    now, then = part(text, version), part(tagged.stdout.decode("utf-8"), version)
    had, has = {l for _, l in then}, {l for _, l in now}
    return ([f"CHANGELOG.md:{no}: not in {version} as it was released, belongs under [Unreleased]: {l[:80]}" for no, l in now if l not in had]
            + [f"CHANGELOG.md: gone from {version} as it was released: {l[:80]}" for _, l in then if l not in has])


def changelog_headings():
    """Each kind of change stands once in a version: a rebase that finds no conflict can leave a second "Changed", or new lines under the wrong one."""
    problems, version, seen = [], "", set()
    for no, line in enumerate((ROOT / "CHANGELOG.md").read_text(encoding="utf-8").split("\n"), 1):
        line = line.rstrip()
        if line.startswith("## ["):
            version, seen = line[4:line.index("]")], set()
        elif line.startswith("### "):
            if line in seen:
                problems.append(f"CHANGELOG.md:{no}: a second \"{line[4:]}\" in {version}")
            seen.add(line)
    return problems


def api_language_problems():
    """
    [api-iki-dil] docs/API.md and docs/gelistirici/API.md describe the same methods: each row (its first cell a name in
    backticks) stands in both, as many times, and its simple names in backticks are the same ones. The words around
    them are each language's own.
    """
    pages = ("docs/API.md", "docs/gelistirici/API.md")
    rows = []
    for page in pages:
        found = {}
        for no, line in enumerate((ROOT / page).read_text(encoding="utf-8").split("\n"), 1):
            name = re.match(r"\|\s*`([^`]+)`", line)
            if name:
                found.setdefault(name.group(1), []).append((no, set(re.findall(r"`([A-Za-z_][A-Za-z0-9_.]*)\??`", line))))
        rows.append(found)
    problems = []
    for name in sorted(set(rows[0]) | set(rows[1])):
        mine, other = rows[0].get(name, []), rows[1].get(name, [])
        if len(mine) != len(other):
            here, there = (0, 1) if len(mine) > len(other) else (1, 0)
            problems.append(f"{pages[here]}:{rows[here][name][-1][0]}: the row `{name}` is not in {pages[there]}")
            continue
        for (a, first), (b, second) in zip(mine, other):
            if first - second:
                problems.append(f"{pages[1]}:{b}: `{name}` does not name {', '.join(sorted(first - second))} ({pages[0]}:{a} does)")
            if second - first:
                problems.append(f"{pages[0]}:{a}: `{name}` does not name {', '.join(sorted(second - first))} ({pages[1]}:{b} does)")
    return problems


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    check = "--check" in sys.argv[1:]
    files = repo_files()
    major = target_major()
    problems = []
    code = re.compile(r"`([A-Za-z0-9_.\-/\\]+\.(?:cs|cpp|h|py|ps1|json|xaml|md|csproj|bat|yml))`")
    dotnet = re.compile(r"\.NET (\d+)(?![\d.])")
    tfm = re.compile(r"\bnet(\d+)\.0(?:-windows)?\b")
    bold = re.compile(r"\*\*(.+?)\*\*")
    target = re.compile(r"!?\[[^\]]*\]\(([^)\s]+)(?:\s+\"[^\"]*\")?\)")
    source = corpus(["Studio/RobotWin.Studio", "CoreSim/src"])
    english = json.loads((ROOT / "Studio" / "RobotWin.Studio" / "Lang" / "en.json").read_text(encoding="utf-8"))
    # [d1] the pack's translations of texts the app still has (a stale entry, "Özellik ekle ▾" → "Add feature ▾", does not count)
    used = [v for k, v in english.get("strings", {}).items() if k in source]
    english_text = source + "\n" + "\n".join(used) + "\n" + "\n".join(english.get("patterns", {}).values())

    # [d21-1] the test classes of the repository
    test_classes = set()
    for p in list((ROOT / "CoreSim" / "tests").rglob("*.cs")) + list((ROOT / "Studio").rglob("*Tests/*.cs")):
        if "builds" in p.parts or "obj" in p.parts:
            continue
        test_classes.update(re.findall(r"\bclass\s+(\w+Tests)\b", p.read_text(encoding="utf-8", errors="replace")))
    test_name = re.compile(r"`(\w+Tests)(?:\.\w+)?`")

    for doc in DOCS:
        rel = str(doc.relative_to(ROOT)).replace("\\", "/")
        text = doc.read_text(encoding="utf-8", errors="replace")
        lines = text.split("\n")
        for no, line in enumerate(lines, 1):
            if doc.name not in SKIP_VERSION and test_classes:
                for m in test_name.finditer(line):
                    if m.group(1) not in test_classes:
                        problems.append(f"{rel}:{no}: test class `{m.group(1)}` is not in the repository")
            for m in target.finditer(line) if not line.lstrip().startswith("```") else ():
                path = m.group(1).split("#")[0].split("?")[0]
                if not path or "://" in path or path.startswith(("mailto:", "/", "{")):
                    continue
                found = doc.parent / urllib.parse.unquote(path)
                if not found.exists() and not found.with_suffix(".html").exists():   # (a page of the site: yol-haritasi/arayuz/)
                    kind = "picture" if m.group(0).startswith("!") else "link"
                    problems.append(f"{rel}:{no}: {kind} '{path}' finds no file")
            for m in code.finditer(line):
                path = m.group(1).replace("\\", "/")
                if "/" in path and path not in IGNORE_PATHS and not exists(path, files):
                    problems.append(f"{rel}:{no}: `{path}` is not a file of the repository")
            if doc.name not in SKIP_VERSION:
                for m in dotnet.finditer(line):
                    if int(m.group(1)) != major and int(m.group(1)) >= 5:
                        problems.append(f"{rel}:{no}: '.NET {m.group(1)}' but the projects target .NET {major}")
                for m in tfm.finditer(line):
                    if int(m.group(1)) != major and int(m.group(1)) >= 5:
                        problems.append(f"{rel}:{no}: 'net{m.group(1)}.0' but the projects target net{major}.0")
            if doc.parent.name in ("kullanim", "guide") and doc.name not in SKIP_UI:
                known = english_text if doc.parent.name == "guide" else source
                # [d1] a control's name: each of "A / B / C", a path is checked below as one
                for m in (CONTROL_EN if doc.parent.name == "guide" else CONTROL_TR).finditer(line):
                    if "→" in m.group(1):
                        continue
                    for name in m.group(1).split(" / "):
                        name = name.strip().strip('"“”').strip("…").strip(".,:;").strip()
                        if len(name) < 2 or name in IGNORE_STEPS or name in known or name + "…" in known:
                            continue
                        problems.append(f"{rel}:{no}: '{name}' is not a text the app shows")
                for m in bold.finditer(line):
                    if "→" not in m.group(1):
                        continue
                    # a step in parentheses stands for a name the app fills in ("Kayış tak → (öteki kasnak)")
                    steps = [s.strip().strip("…").strip(".,:;()").strip() for s in m.group(1).split("→") if not s.strip().startswith("(")]
                    if any(len(s) > 40 or ". " in s for s in steps):
                        continue   # prose with an arrow in it, not a menu path
                    for step in steps:
                        if len(step) < 2 or step in IGNORE_STEPS or step.isdigit() or re.match(r"^\d+\. ", step):
                            continue   # a guide chapter ("11. Yenilikler") is the help page's, from the guide itself
                        if step not in known and step + "…" not in known:
                            problems.append(f"{rel}:{no}: menu step '{step}' is not a text the app shows")

    problems.extend(roadmap_problems())
    problems.extend(changelog_problems())
    problems.extend(changelog_headings())
    problems.extend(api_language_problems())

    # [b18-kilavuz-goruntu] the guide's pictures nobody looked at since the last release (doc_images.py); told, not a fault
    pictures = ROOT / "docs" / "images"
    now = re.search(r"<RobotWinVersion>([^<]+)<", (ROOT / "Directory.Build.props").read_text(encoding="utf-8-sig")).group(1)
    made = json.loads((pictures / "made.json").read_text(encoding="utf-8")) if (pictures / "made.json").exists() else {}
    names = [n + (".gif" if isinstance(s, dict) and s.get("gif") else ".png") for n, s in json.loads((pictures / "shots.json").read_text(encoding="utf-8"))["shots"].items()]
    old = [n for n in names + ["en/" + n for n in names] if made.get(n) != now]
    # every picture a page shows is one doc_images.py makes, or "others" of shots.json tells how it was made
    others = json.loads((pictures / "shots.json").read_text(encoding="utf-8")).get("others", {})
    known_pictures = set(names) | {"en/" + n for n in names} | {n + ".png" for n in others}
    for page in DOCS:
        rel = page.relative_to(ROOT).as_posix()
        for shown in sorted(set(re.findall(r"\]\([^)\s]*?docs/images/([\w./-]+)|\]\((?:\.\./)+images/([\w./-]+)", page.read_text(encoding="utf-8")))):
            picture = shown[0] or shown[1]
            if picture.endswith((".png", ".gif")) and picture not in known_pictures:
                problems.append(f"{rel}: picture '{picture}' is not in docs/images/shots.json (how is it made again?)")
    if old:
        print(("::warning::" if check else "") + f"{len(old)} of the guide's {2 * len(names)} pictures not looked at with {now}: run tools/scripts/doc_images.py")

    for p in problems:
        print(("::error::" if check else "") + p)
    print(f"{len(DOCS)} documents checked, {len(problems)} problem(s)")
    sys.exit(1 if check and problems else 0)


if __name__ == "__main__":
    main()
