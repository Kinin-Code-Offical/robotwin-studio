"""[d21-1b] The validation page's numbers from the tests' own output.

A test records a row with ValidationRecord.Row / .Cells (CoreSim tests); with ROBOTWIN_VALIDATION_DIR set each record is
<dir>/<id>.json. A row of the validation page (both languages) whose first cell holds <!--v:id--> gets its cells from the
second column on from that record, formatted for its language (decimal comma in Turkish, a true minus sign, "≈0 %" for a
relative error that rounds to nothing).

    python tools/scripts/validation_tables.py --write DIR   # put the tests' numbers into the pages
    python tools/scripts/validation_tables.py --check DIR   # CI: fail when a page says something else, or a marked row has no record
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


def rows(lines):
    """Each marked row and its records: a row may take its cells from several (each from its own column on)."""
    for i, line in enumerate(lines):
        if line.startswith('|') and line.count('|') > 1:
            ids = MARK.findall(line.split('|')[1])
            if ids:
                yield i, ids


def apply(line, record, lang):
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
    problems, used, changed = [], set(), 0
    for lang, page in PAGES.items():
        path = os.path.join(ROOT, page)
        raw = io.open(path, encoding='utf-8', newline='').read()
        nl = '\r\n' if '\r\n' in raw else '\n'
        lines = raw.replace('\r\n', '\n').split('\n')
        for i, rids in list(rows(lines)):
            new = lines[i]
            for rid in rids:
                if rid not in records:
                    problems.append('%s:%d: no test recorded %s' % (page, i + 1, rid))
                    continue
                used.add(rid)
                try:
                    new = apply(new, records[rid], lang)
                except ValueError as e:
                    problems.append('%s:%d: %s: %s' % (page, i + 1, rid, e))
            if new != lines[i]:
                if write:
                    lines[i] = new
                    changed += 1
                else:
                    problems.append('%s:%d: %s says\n    %s\n  the test measured\n    %s' % (page, i + 1, ' '.join(rids), lines[i].strip(), new.strip()))
        if write:
            io.open(path, 'w', encoding='utf-8', newline='').write('\n'.join(lines).replace('\n', nl))
    for rid in sorted(set(records) - used):
        print('note: %s is recorded but no row shows it' % rid)
    for p in problems:
        print(p)
    if write:
        print('%d rows written from %d records' % (changed, len(records)))
        return 1 if any('no test recorded' in p or 'fewer cells' in p for p in problems) else 0
    print('%d marked rows match the tests' % len(used) if not problems else '%d problem(s)' % len(problems))
    return 1 if problems else 0


if __name__ == '__main__':
    sys.exit(main())
