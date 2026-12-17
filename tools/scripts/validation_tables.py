"""[d21-1b] The validation page's numbers from the tests' own output.

A test records a row with ValidationRecord.Row / .Cells (CoreSim tests); with ROBOTWIN_VALIDATION_DIR set each record is
<dir>/<id>.json. A row of the validation page (both languages) whose first cell holds <!--v:id--> gets its cells from the
second column on from that record, formatted for its language (decimal comma in Turkish, a true minus sign, "≈0 %" for a
relative error that rounds to nothing).

README's validation digest follows the same records: a row whose measurement cell (its second) holds <!--d:id--> takes the
record's theory, simulation and relative deviation (its deviation when it has no relative one); <!--d:id#k--> takes the
k-th value (from 0) of a record that lists several ("a / b / c", "a … b", "a → b").

    python tools/scripts/validation_tables.py --write DIR   # put the tests' numbers into the pages and the digest
    python tools/scripts/validation_tables.py --check DIR   # CI: fail when a page says something else, or a marked row has no record

A row whose test carries Trait("Speed", "Slow") may have no record: the Windows job leaves the slow tests to a Linux job of
their own, and a chaotic run's numbers on Linux are not the page's (they are written from a Windows run of every test).
"""
import io
import json
import os
import re
import sys

sys.stdout.reconfigure(encoding='utf-8')

ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..'))
PAGES = {'tr': 'docs/kullanim/12-dogrulama.md', 'en': 'docs/en/guide/12-validation.md'}
MARK = re.compile(r'<!--v:([A-Za-z0-9_.\-]+)-->')
TESTS = ('CoreSim/tests', 'Studio/RobotWin.Studio.Tests')
SLOW = 'Trait("Speed", "Slow")'
DIGEST = 'README.md'   # English first, Turkish from its '# Türkçe' heading on
DMARK = re.compile(r'<!--d:([A-Za-z0-9_.\-]+)(?:#(\d+))?-->')
MINUS = '−'


def number(v, fmt, lang):
    signed = fmt.startswith('+')
    body = fmt.lstrip('+')
    decimals = len(body.split('.')[1]) if '.' in body else 0
    r = round(v, decimals)
    if r == 0:
        r = 0.0
    text = ('{:.' + str(decimals) + 'f}').format(abs(r))
    if lang == 'tr':
        text = text.replace('.', ',')
    if r < 0:
        text = MINUS + text
    elif signed and r > 0:
        text = '+' + text
    return text, r == 0


def cell(c, lang):
    if 'text' in c:
        return c['en'] if lang == 'en' and c.get('en') else c['text']
    if c.get('v') is None:
        return '—'
    text, zero = number(c['v'], c['f'], lang)
    if c.get('pct') == 'prefix' and lang == 'tr':
        # Turkish writes the per cent sign before the number: −%0,155
        sign = text[0] if text[:1] in ('+', MINUS) else ''
        return sign + '%' + text[len(sign):]
    if c.get('pct'):
        return '≈0 %' if zero and c['f'].startswith('+') else text + ' %'
    unit = c.get('u') or ''
    if zero and c['f'].startswith('+'):
        text = '0'
    if not unit:
        return text
    return text + unit if unit in ('°', '′', '″') else text + ' ' + unit


_sources = []


def slow_test(rid):
    """Whether the test that records rid is one of the slow ones: its id quoted in a test whose attributes, or whose
    class's, carry SLOW."""
    if not _sources:
        for folder in TESTS:
            for base, dirs, names in os.walk(os.path.join(ROOT, folder)):
                dirs[:] = [d for d in dirs if d not in ('bin', 'obj')]
                _sources.extend(io.open(os.path.join(base, n), encoding='utf-8', errors='replace').read().replace('\r\n', '\n')
                                for n in names if n.endswith('.cs'))
    quoted = '"%s"' % rid
    for text in _sources:
        at = text.find(quoted)
        while at >= 0:
            # the attributes of the test it sits in: from the member before it to the test's opening brace
            fact = max(text.rfind('[Fact', 0, at), text.rfind('[Theory', 0, at))
            if fact >= 0:
                start = max(text.rfind('\n\n', 0, fact), text.rfind('}', 0, fact))
                if SLOW in text[start:text.find('{', fact)]:
                    return True
            owner = text.rfind(' class ', 0, at)
            if owner >= 0 and SLOW in text[max(text.rfind('\n\n', 0, owner), text.rfind('}', 0, owner), 0):owner]:
                return True
            at = text.find(quoted, at + 1)
    return False


def rows(lines):
    """Each marked row and its records: a row may take its cells from several (each from its own column on)."""
    for i, line in enumerate(lines):
        if line.startswith('|') and line.count('|') > 1:
            ids = MARK.findall(line.split('|')[1])
            if ids:
                yield i, [(rid, None) for rid in ids]


def digest_rows(lines):
    """README's digest rows: the record's id (and which of its listed values) in the measurement cell."""
    for i, line in enumerate(lines):
        if line.startswith('|') and line.count('|') > 2:
            m = DMARK.search(line.split('|')[2])
            if m:
                yield i, [(m.group(1), int(m.group(2)) if m.group(2) else None)]


def pick(text, k):
    """The k-th of a cell's listed values, with the list's unit when it is written once after the last; a cell that lists
    nothing stands for all of them."""
    if k is None or text == '—':
        return text
    for sep in (' / ', ' … ', ' → '):
        if sep in text:
            items = text.split(sep)
            break
    else:
        return text
    if k >= len(items):
        raise ValueError('#%d of a cell that lists %d values (%s)' % (k, len(items), text))
    unit = re.match(r'\S+\s+(.+)$', items[-1])
    return items[k] + ' ' + unit.group(1) if unit and ' ' not in items[k] else items[k]


def digest_apply(line, record, lang, k=None):
    parts = line.split('|')   # '' | area | measurement | theory | simulation | deviation | tolerance | ''
    c = record['cells']
    if record.get('col', 2) != 2 or len(c) < 4 or len(parts) < 8:
        raise ValueError('a digest row takes theory, simulation and deviation from a record of theory, simulation, '
                         'deviation and relative deviation')
    rel = cell(c[3], lang)
    for col, text in ((3, cell(c[0], lang)), (4, cell(c[1], lang)), (5, rel if rel != '—' else cell(c[2], lang))):
        parts[col] = ' ' + pick(text, k) + ' '
    return '|'.join(parts)


def apply(line, record, lang, k=None):
    parts = line.split('|')   # '' | first | c2 | … | ''
    cells = record['cells']
    col = record.get('col', 2)   # the record's first cell's column (2: the one after the measurement's name)
    if len(parts) - 1 < col + len(cells):
        raise ValueError('the row has fewer cells than the record (%d from column %d)' % (len(cells), col))
    for k, c in enumerate(cells):
        parts[col + k] = ' ' + cell(c, lang) + ' '
    return '|'.join(parts)


def main():
    if len(sys.argv) != 3 or sys.argv[1] not in ('--write', '--check'):
        print(__doc__)
        return 2
    write = sys.argv[1] == '--write'
    folder = sys.argv[2]
    records = {}
    if os.path.isdir(folder):
        for name in os.listdir(folder):
            if name.endswith('.json'):
                r = json.load(io.open(os.path.join(folder, name), encoding='utf-8'))
                records[r['id']] = r
    problems, broken, used, changed, slow = [], [], set(), 0, set()
    files = [(page, lang, rows, apply) for lang, page in PAGES.items()] + [(DIGEST, None, digest_rows, digest_apply)]
    for page, lang, find, put in files:
        path = os.path.join(ROOT, page)
        raw = io.open(path, encoding='utf-8', newline='').read()
        nl = '\r\n' if '\r\n' in raw else '\n'
        lines = raw.replace('\r\n', '\n').split('\n')
        turkish = lines.index('# Türkçe') if '# Türkçe' in lines else len(lines)
        for i, marks in list(find(lines)):
            new = lines[i]
            for rid, k in marks:
                if rid not in records:
                    if slow_test(rid):
                        slow.add(rid)
                    else:
                        broken.append('%s:%d: no test recorded %s' % (page, i + 1, rid))
                    continue
                used.add(rid)
                try:
                    new = put(new, records[rid], lang or ('tr' if i > turkish else 'en'), k)
                except ValueError as e:
                    broken.append('%s:%d: %s: %s' % (page, i + 1, rid, e))
            if new != lines[i]:
                if write:
                    lines[i] = new
                    changed += 1
                else:
                    problems.append('%s:%d: %s says\n    %s\n  the test measured\n    %s' % (page, i + 1, ' '.join(r for r, _ in marks), lines[i].strip(), new.strip()))
        if write:
            io.open(path, 'w', encoding='utf-8', newline='').write('\n'.join(lines).replace('\n', nl))
    if slow:
        print('note: %d rows come from slow tests this run left out: %s' % (len(slow), ', '.join(sorted(slow))))
    for rid in sorted(set(records) - used):
        print('note: %s is recorded but no row shows it' % rid)
    problems = broken + problems
    for p in problems:
        print(p)
    if write:
        print('%d rows written from %d records' % (changed, len(records)))
        return 1 if broken else 0
    print('%d marked rows match the tests' % len(used) if not problems else '%d problem(s)' % len(problems))
    return 1 if problems else 0


if __name__ == '__main__':
    sys.exit(main())
