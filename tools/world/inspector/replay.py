"""The defect log replayed (R-132 M3, plan 8.3 step 2): each replay.tsv row (a DEFECTS.md row or audit finding, its world, the
rule expected, a regex, a place) against that world's findings.tsv. A row is caught when a finding of that rule (or one of the
rules separated by |) matches the regex in its stable id or text and, when the row gives a place, lies within its radius.

  python -I replay.py <findings.tsv> [--world cwe_naval_rm89vc11] [--out REPLAY.md]"""
import math
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import findings as fz  # noqa: E402

NL, TAB = chr(10), chr(9)


def load(path=os.path.join(HERE, 'replay.tsv')):
    out = []
    for l in open(path, encoding='utf-8').read().splitlines():
        if not l.strip() or l.startswith('#'):
            continue
        f = (l.split(TAB) + [''] * 9)[:9]
        num = lambda v: float(v) if v not in ('', '-') else None  # noqa: E731
        out.append(dict(row=f[0], world=f[1], rules=f[2].split('|'), rx=re.compile(f[3], re.I) if f[3] not in ('', '-') else None,
                        x=num(f[4]), y=num(f[5]), radius=float(f[6] or 0), status=f[7], what=f[8]))
    return out


def judge(rec, F):
    """The findings that catch rec (a list, empty when missed)."""
    hits = []
    for f in F:
        if f['rule'] not in rec['rules'] or f['sev'] not in ('finding', 'fail'):
            continue
        if rec['rx'] is not None and not (rec['rx'].search(f.get('sid', '') or '') or rec['rx'].search(f['text']) or rec['rx'].search(f['obj'])):
            continue
        if rec['x'] is not None and rec['radius'] > 0:
            xy = fz.place_xy(f['place'])
            if xy is None or math.hypot(xy[0] - rec['x'], xy[1] - rec['y']) > rec['radius']:
                continue
        hits.append(f)
    return hits


def main():
    import argparse
    ap = argparse.ArgumentParser()
    ap.add_argument('findings', nargs='+')
    ap.add_argument('--world', default='cwe_naval_rm89vc11')
    ap.add_argument('--out', default=None)
    a = ap.parse_args()
    F = []
    for p in a.findings:
        F += fz.read_tsv(p)
    fz.with_ids([f for f in F if not f.get('sid')], a.world)
    lines = ['| Row | Rule | Status | Verdict | Caught by (first) | What |', '|---|---|---|---|---|---|']
    n = dict(caught=0, missed=0, pending=0, gap=0, outside=0)
    for rec in load():
        if rec['world'] != a.world and rec['status'] == 'replay':
            continue
        if rec['status'] != 'replay':
            n[rec['status']] = n.get(rec['status'], 0) + 1
            lines.append(f"| {rec['row']} | {'/'.join(rec['rules'])} | {rec['status']} | - | - | {rec['what']} |")
            continue
        h = judge(rec, F)
        n['caught' if h else 'missed'] += 1
        first = f"{h[0]['rule']} {h[0]['sev']}: {h[0]['obj'][:40]} {h[0]['place'][:24]}" if h else '-'
        lines.append(f"| {rec['row']} | {'/'.join(rec['rules'])} | replay | {'**caught**' if h else '**MISSED**'} ({len(h)}) | {first} | {rec['what']} |")
    head = (f"# The defect log replayed (R-132 M3; findings of {a.world})" + NL + NL + f"{n['caught']} caught, {n['missed']} missed; "
            f"{n['pending']} pending (their world on disk, not yet inspected), {n['gap']} gaps (a rule filed), {n['outside']} outside "
            f"(with the reason). Findings: {', '.join(os.path.basename(p) for p in a.findings)}." + NL + NL)
    txt = head + NL.join(lines) + NL
    print(txt)
    if a.out:
        open(a.out, 'w', encoding='utf-8', newline='').write(txt)
    return 1 if n['missed'] else 0


if __name__ == '__main__':
    sys.exit(main())
