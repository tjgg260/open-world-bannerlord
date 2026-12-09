"""A land table (land_places_<scene>.tsv, S5's) against the game's events and the campaign, without a game run (tools/design/LIVING_LAND.md section 6).

    python -I tools/check_land_points.py <land_places.tsv> [--anchors land_anchors.tsv] [--causes land_causes.tsv] [--trips land_trips.tsv]

PROBLEM (exit 1): a row the game leaves out (no id, kind, x, y or z; a number that isn't one; an id twice), a settlement or culture the game doesn't have,
a link or a grudge to nothing, an anchor of no place, a cause code without a sentence (when land_causes is given), two rows of a kind within 30 m
(a duplicate, not a spacing rule), no run_year.
REPORT: what the events make of it: rows of each kind that stand, those no event can be about, causes and kinds without an event, events that no row
can satisfy (a state the run doesn't have: a cause to ask for, never a place to add), crosses within memory, and what isn't built yet.
Conditions are read as Logic/PlaceCondition reads them; what is only known in play (robbed) counts as possible.
"""
import collections
import math
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
EVENTS = ROOT / 'CalradiaWorldEngine' / 'ModuleData' / 'cwe_land_events.xml'
TABLE_CS = ROOT / 'CalradiaWorldEngine' / 'src' / 'Gameplay' / 'Logic' / 'LandPlaceTable.cs'
GAME = Path(r'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\Modules')
NEEDED = ('id', 'kind', 'x', 'y', 'z')
NUMERIC = ('x', 'y', 'z', 'facing', 'use_x', 'use_y', 'radius', 'built', 'founded', 'changed', 'households', 'harvest', 'stock', 'flow', 'road')
NATURAL = {'lurk'}                  # natural ground: nothing is built there
LIVE = {'robbed', 'woods', 'water'}   # known only in play (robberies; the world's woods and water)
CULTURES = {'empire', 'sturgia', 'aserai', 'vlandia', 'khuzait', 'battania', 'nord'}


def read(path):
    """Rows as dicts by column name, and the run's year; the first '#' line with tabs is the header."""
    head, rows, year = None, [], None
    for line in Path(path).read_text(encoding='utf-8').splitlines():
        line = line.rstrip('\r\n')
        if not line:
            continue
        if line.startswith('#'):
            m = re.search(r'run_year=(-?\d+)', line)
            if m:
                year = int(m.group(1))
            elif head is None and '\t' in line:
                head = [c.strip().lower() for c in line.lstrip('# ').split('\t')]
            continue
        if head is None:
            raise SystemExit(f'{path}: no header row')
        cells = line.split('\t')
        rows.append({c: cells[i].strip() if i < len(cells) else '' for i, c in enumerate(head)})
    return rows, year


def number(s):
    try:
        v = float(s)
    except ValueError:
        return None
    return v if math.isfinite(v) else None


def names():
    """The columns a condition may ask for, out of the C# so the two can't drift."""
    src = TABLE_CS.read_text(encoding='utf-8')
    out = []
    for n in ('Numbers', 'Words'):
        out.append(set(re.findall(r'"(\w+)"', re.search(r'HashSet<string> ' + n + r' = new HashSet<string> \{([^}]*)\}', src).group(1))))
    return out


def holds(cond, row, year):
    """True, False, or None where only play knows (robbed)."""
    numbers, _ = names()
    maybe = False
    for part in filter(None, (x.strip() for x in (cond or '').split(';'))):
        name, op, value = re.fullmatch(r'(\w+?)\s*(!=|<=|>=|=|<|>|~)\s*(.+)', part).groups()
        if name in LIVE:
            maybe = True
            continue
        if name in numbers:
            if name == 'age':
                f = number(row.get('founded', ''))
                v = None if f is None or year is None else year - f
            else:
                v = number(row.get(name, ''))
                if name in ('built', 'road') and v is not None and v < 0:
                    v = None
            if v is None:
                return False
            w = float(value)
            if not {'=': abs(v - w) < 1e-4, '!=': abs(v - w) >= 1e-4, '<': v < w, '<=': v <= w, '>': v > w, '>=': v >= w}[op]:
                return False
            continue
        s = row.get('cause_code' if name == 'cause' else name, '').lower()
        value = value.lower()
        if op == '!=':
            if s and s == value:
                return False
        elif not s or (value not in s if op == '~' else s != value):
            return False
    return None if maybe else True


def settlements():
    if not GAME.exists():
        return None
    ids = set()
    for mod in ('SandBox', 'NavalDLC', 'StoryMode'):
        f = GAME / mod / 'ModuleData' / 'settlements.xml'
        if f.exists():
            ids |= set(re.findall(r'<Settlement\b[^>]*\bid="([^"]+)"', f.read_text(encoding='utf-8', errors='ignore')))
    return ids


def check(rows, year, anchors=None, causes=None, trips=None, known=None):
    """(problems, report lines)."""
    problems, report = [], []
    ids = collections.Counter(r.get('id', '') for r in rows)
    events = [(t.get('id'), set((t.get('find') or '').split(',')), t.get('place')) for t in ET.parse(EVENTS).getroot().findall('tale')]
    if year is None:
        problems.append('no "# run_year=" line: no place has an age')
    good = []
    for i, r in enumerate(rows, 1):
        rid = r.get('id') or f'row {i}'
        missing = [c for c in NEEDED if not r.get(c)]
        if missing:
            problems.append(f'{rid}: no {", ".join(missing)}')
            continue
        bad = [c for c in NUMERIC if r.get(c) and number(r[c]) is None]
        if bad:
            problems.append(f'{rid}: not a number: {", ".join(c + "=" + r[c] for c in bad)}')
            continue
        if ids[r['id']] > 1:
            problems.append(f'{rid}: id used {ids[r["id"]]} times')
        good.append(r)
    for r in good:
        if r.get('culture') and r['culture'].lower() not in CULTURES:
            problems.append(f"{r['id']}: culture {r['culture']}")
        for col in ('owner', 'owner2', 'founder'):
            if known is not None and r.get(col) and r[col] not in known and r[col] not in ids:
                problems.append(f"{r['id']}: {col} {r[col]} is no settlement and no place")
        for link in filter(None, r.get('links', '').split(';')):
            role, _, to = link.partition(':')
            if not to:
                problems.append(f"{r['id']}: link '{link}' is not role:id")
            elif to not in ids and (known is not None and to not in known):
                problems.append(f"{r['id']}: link {link} leads nowhere")
        for role in filter(None, r.get('roles', '').split(';')):
            if not re.fullmatch(r'[^:]+:\d+(\.\d+)?-\d+(\.\d+)?', role.strip()):
                problems.append(f"{r['id']}: role '{role}' is not role:from-to")
        if r.get('grudge') and r['grudge'] not in ids and (known is not None and r['grudge'] not in known):
            problems.append(f"{r['id']}: grudge {r['grudge']} leads nowhere")
        if causes is not None and r.get('cause_code') and r['cause_code'].lower() not in causes:
            problems.append(f"{r['id']}: cause {r['cause_code']} has no sentence")
    grid = collections.defaultdict(list)
    for r in good:
        grid[(r['kind'].lower(), int(float(r['x']) // 30), int(float(r['y']) // 30))].append(r)
    for (kind, cx, cy), cell in list(grid.items()):
        for dx, dy in ((0, 0), (1, 0), (0, 1), (1, 1), (1, -1)):
            for a in cell:
                for b in grid.get((kind, cx + dx, cy + dy), ()):
                    if (a is not b and (dx or dy or a['id'] < b['id'])) and math.hypot(float(a['x']) - float(b['x']), float(a['y']) - float(b['y'])) < 30:
                        problems.append(f"{a['id']} and {b['id']}: two of a kind {math.hypot(float(a['x']) - float(b['x']), float(a['y']) - float(b['y'])):.0f} m apart")
    if anchors is not None:
        for a in anchors:
            if a.get('point_id') not in ids:
                problems.append(f"an anchor of no place: {a.get('point_id')} {a.get('role')}")
    if trips is not None:
        for t in trips:
            if t.get('src') not in ('run', 'campaign'):
                problems.append(f"trip {t.get('from')} to {t.get('to')}: src '{t.get('src')}' (only run or campaign)")

    # ---- what the events make of it
    by_kind = collections.defaultdict(list)
    for r in good:
        by_kind[r['kind'].lower()].append(r)
    kinds_with = set().union(*(f for _, f, _ in events)) - {'robbery'}   # (a real robbery's own place is no row of the land's)
    for kind, rs in sorted(by_kind.items(), key=lambda kv: -len(kv[1])):
        stands = [r for r in rs if kind in NATURAL or (number(r.get('built', '')) or 0) >= 1]
        met = [r for r in rs if any(kind in finds and holds(cond, r, year) is not False for _, finds, cond in events)]
        line = f'{kind}: {len(rs)}, {len(stands)} stand, {len(met)} an event can be about now'
        if kind not in kinds_with:
            line += ' -- NO EVENT FOR THIS KIND'
        report.append(line)
    for tid, finds, cond in events:
        n = sum(1 for k in finds for r in by_kind.get(k, ()) if holds(cond, r, year) is not False)
        built = cond and 'built' in cond
        if n == 0:
            rest = ';'.join(c for c in cond.split(';') if not c.startswith('built'))
            later = sum(1 for k in finds for r in by_kind.get(k, ()) if holds(rest, r, year) is not False) if built else 0
            report.append(f'event {tid}: no row can satisfy "{cond}"' + (f' ({later} will when they are built)' if later else ' -- a state the run does not have'))
        else:
            report.append(f'event {tid}: {n} places')
    codes = collections.Counter((r['kind'].lower(), r.get('cause_code', '').lower()) for r in good)
    for (kind, code), n in sorted(codes.items()):
        if not code or kind not in kinds_with:
            continue
        answered = any(kind in finds and (f'cause={code}' in (cond or '') or 'cause' not in (cond or '')) for _, finds, cond in events)
        if not answered:
            report.append(f'cause {code} at a {kind} ({n}): NO EVENT ANSWERS IT')
    if year is not None:
        ages = sorted(year - float(r['founded']) for r in by_kind.get('cross', ()) if number(r.get('founded', '')) is not None)
        if ages:
            report.append(f'crosses: {len(ages)}, {sum(1 for a in ages if a <= 40)} within 40 years, {sum(1 for a in ages if a <= 90)} within 90; oldest {ages[-1]:.0f}')
    off = [r for r in by_kind.get('lurk', ()) if (number(r.get('road', '')) or 0) > 60]
    if off:
        report.append(f'lurk: {len(off)} of {len(by_kind["lurk"])} over 60 m from a built road (no band waits there)')
    return problems, report


def main(argv):
    if not argv:
        raise SystemExit(__doc__)
    opt = {}
    args = list(argv)
    for name in ('--anchors', '--causes', '--trips'):
        if name in args:
            i = args.index(name)
            opt[name] = args[i + 1]
            del args[i:i + 2]
    rows, year = read(args[0])
    anchors = read(opt['--anchors'])[0] if '--anchors' in opt else None
    causes = {r['code'].lower() for r in read(opt['--causes'])[0] if r.get('code')} if '--causes' in opt else None
    trips = read(opt['--trips'])[0] if '--trips' in opt else None
    problems, report = check(rows, year, anchors, causes, trips, settlements())
    for line in report:
        print(line)
    for p in problems[:60]:
        print('PROBLEM', p)
    if len(problems) > 60:
        print(f'PROBLEM and {len(problems) - 60} more')
    print(f'{len(rows)} rows, {len(problems)} problems')
    return 1 if problems else 0


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
