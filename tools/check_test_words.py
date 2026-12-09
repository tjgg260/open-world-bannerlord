"""Refuse a test run that sets a lever a defect says never to set (R-132, 11-30; CLAUDE.md section 1: every escaped bug leaves a check).

    python -I tools/check_test_words.py --mode "<the run's words>" [--file run_file ...] [--profile] [--defects DEFECTS.md]

Reads tools/never_set.tsv (key, forbidden value, defect, why) and, with --defects, every "never set: key=value" in a defect table.
Checks each set:key=value word of --mode, each set:key=value or key=value line of a --file, and with --profile the shipping profile
(CalradiaWorldEngine/battle_settings.shipping.txt). Exit 1 and one line per hit naming the defect; 0 when clean.
D079: road_ruts=1 drew wooden planks and black squares on every road (vc10), and new_switches.py's all-on list carried it into
vc12's run words (relay review 11-30)."""
import argparse
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
TABLE = ROOT / 'tools' / 'never_set.tsv'
PROFILE = ROOT / 'CalradiaWorldEngine' / 'battle_settings.shipping.txt'
NEVER_RX = re.compile(r'never set:?\s*`?([a-z][a-z0-9_]*)\s*=\s*([^\s`|,;)]+)', re.I)
SET_RX = re.compile(r'(?:^|\s)set:([A-Za-z][\w]*)=(\S*)')
LINE_RX = re.compile(r'^\s*(?:set:)?([A-Za-z][\w]*)\s*=\s*(\S*)')


def norm(v):
    v = v.strip().strip('"').lower()
    return {'true': '1', 'on': '1', 'yes': '1', 'false': '0', 'off': '0', 'no': '0'}.get(v, v)


def load(table=TABLE, defects=None):
    """{key: [(value, defect, why)]} from the table (and a defect file's 'never set: key=value' phrases)."""
    out = {}
    for line in Path(table).read_text(encoding='utf-8').splitlines():
        if not line.strip() or line.startswith('#'):
            continue
        f = line.split('\t')
        out.setdefault(f[0].strip(), []).append((norm(f[1]), f[2].strip() if len(f) > 2 else '', f[3].strip() if len(f) > 3 else ''))
    for p in defects or ():
        for line in Path(p).read_text(encoding='utf-8').splitlines():
            ident = re.match(r'\|\s*(D\d+)', line)
            for k, v in NEVER_RX.findall(line):
                out.setdefault(k, []).append((norm(v), ident.group(1) if ident else 'a defect row', 'the defect row says never set'))
    return out


def hits(pairs, never, where):
    """[message] for each (key, value) a never-set row forbids."""
    out = []
    for k, v in pairs:
        for bad, defect, why in never.get(k, ()):
            if norm(v) == bad:
                out.append(f'{where}: {k}={v} is never set ({defect}: {why})')
    return out


def mode_pairs(mode):
    return SET_RX.findall(mode or '')


def file_pairs(path):
    out = []
    for line in Path(path).read_text(encoding='utf-8', errors='replace').splitlines():
        s = line.split('#', 1)[0]
        out += SET_RX.findall(s) or ([m.groups()] if (m := LINE_RX.match(s)) else [])
    return out


def check(mode='', files=(), profile=False, never=None):
    never = load() if never is None else never
    out = hits(mode_pairs(mode), never, 'the run words')
    for f in files:
        out += hits(file_pairs(f), never, f'run file {f}')
    if profile:
        out += hits(file_pairs(PROFILE), never, 'the shipping profile')
    return out


def main(argv=None):
    ap = argparse.ArgumentParser()
    ap.add_argument('--mode', default='')
    ap.add_argument('--file', action='append', default=[])
    ap.add_argument('--profile', action='store_true')
    ap.add_argument('--defects', action='append', default=[])
    a = ap.parse_args(argv)
    bad = check(a.mode, a.file, a.profile, load(defects=[d for d in a.defects if Path(d).exists()]))
    for b in bad:
        print('never-set lever: ' + b)
    if bad:
        print('check_test_words: REFUSED (tools/never_set.tsv); not starting')
        return 1
    return 0


if __name__ == '__main__':
    sys.exit(main())
