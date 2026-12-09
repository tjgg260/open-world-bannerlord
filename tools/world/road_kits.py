"""R-154 region road kits (user 12-02: "You can create new road assets as well as use existing ones from the game - just keep
it region appropriate"). One table, road_kits.tsv (S5's list, roadmap/r154/road_kits_s5.tsv): one row per piece. The builder
places from it (S5) and the inspector's P8 judges the placed pieces against the same rows (R-132 lane).

Columns: culture, rank (comma list of main / lane / track / footpath), role, piece ("need new" until it is built), src
(native / own / new), native_analogue (a new piece's size reference), spacing, where.

Spacing is one of: "<n> m"; "every junction"; "1 in <n> junctions"; "1 in <n> milestones"; "1 per region"; "continuous";
"spot" (placed only where its ground calls for it: a spot row that places nothing is not a fault); "each <thing>" (a
rule of the place, e.g. each field gate: judged like spot).

python -I road_kits.py check [game_root]   the table's own rules, then every native piece and analogue against the
                                           installed game's prefabs and every own piece against RuntimeAssets.
"""
import glob
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
TABLE = os.path.join(HERE, 'road_kits.tsv')
RUNTIME = os.path.join(HERE, '..', '..', 'CalradiaWorldEngine', 'RuntimeAssets')
GAME = r'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord'

COLS = ('culture', 'rank', 'role', 'piece', 'src', 'native_analogue', 'spacing', 'where')
CULTURES = ('empire', 'vlandia', 'battania', 'sturgia', 'nord', 'aserai', 'khuzait', 'all')
RANKS = ('main', 'lane', 'track', 'footpath')
SRCS = ('native', 'own', 'new', 'kit')   # kit: a builder kit module of native pieces (tools/world/<piece>.py), e.g. hedge_kit
NEED_NEW = 'need new'
SIZE_RANGE = (0.6, 1.6)       # a new piece's footprint and height against its native analogue

_SPACING = (
    ('metres', re.compile(r'^(\d+(?:\.\d+)?) m$')),
    ('every_junction', re.compile(r'^every junction\b')),
    ('one_in_junctions', re.compile(r'^1 in (\d+) junctions$')),
    ('one_in_milestones', re.compile(r'^1 in (\d+) milestones$')),
    ('per_region', re.compile(r'^1 per region$')),
    ('continuous', re.compile(r'^continuous$')),
    ('spot', re.compile(r'^spot$')),
    ('each', re.compile(r'^each \w')),
)
# Kinds whose rows are placed only where the ground or a place calls for them: placing none is not a silent kit.
ON_CALL = ('spot', 'each')


def spacing(text):
    """(kind, number or None) of a spacing cell; ValueError when it is none of the forms."""
    t = text.strip()
    for kind, rx in _SPACING:
        m = rx.match(t)
        if m:
            return kind, (float(m.group(1)) if m.groups() else None)
    raise ValueError('spacing %r is none of the forms' % text)


def load(path=TABLE):
    """The rows as dicts (ranks a tuple, spacing parsed to kind/n). Raises ValueError on a malformed row."""
    rows = []
    with open(path, encoding='utf-8') as f:
        head = f.readline().rstrip('\n').split('\t')
        if tuple(head) != COLS:
            raise ValueError('%s: header %r, not %r' % (path, head, COLS))
        for k, line in enumerate(f, 2):
            line = line.rstrip('\n')
            if not line.strip():
                continue
            c = line.split('\t')
            c += [''] * (len(COLS) - len(c))
            r = dict(zip(COLS, (x.strip() for x in c)))
            r['line'] = k
            r['ranks'] = tuple(x.strip() for x in r['rank'].split(',') if x.strip())
            r['spacing_kind'], r['spacing_n'] = spacing(r['spacing'])
            rows.append(r)
    return rows


def rule_faults(rows):
    """The table's own rules: known culture, ranks, src; a new piece names a native analogue; native first (no new piece
    in a (culture, role) a native row of that culture already fills; our shipped pieces may alternate with native ones)."""
    out = []
    native_roles = {(r['culture'], r['role']) for r in rows if r['src'] == 'native'}
    for r in rows:
        at = 'line %d (%s %s %s)' % (r['line'], r['culture'], r['role'], r['piece'])
        if r['culture'] not in CULTURES:
            out.append('%s: culture %r unknown' % (at, r['culture']))
        bad = [x for x in r['ranks'] if x not in RANKS]
        if bad or not r['ranks']:
            out.append('%s: rank %r' % (at, r['rank']))
        if r['src'] not in SRCS:
            out.append('%s: src %r' % (at, r['src']))
        if r['src'] == 'new' and not r['native_analogue']:
            out.append('%s: a new piece names no native analogue' % at)
        if r['src'] != 'new' and r['piece'] == NEED_NEW:
            out.append('%s: "need new" with src %s' % (at, r['src']))
        if r['src'] == 'new' and (r['culture'], r['role']) in native_roles:
            out.append('%s: native first: a native %s row of %s exists' % (at, r['role'], r['culture']))
    return out


_NAME = re.compile(r'<game_entity\b[^>]*?\bname="([^"]+)"')


def native_prefabs(game=GAME):
    """Every prefab (game_entity) name in the installed game's modules' Prefabs folders."""
    names = set()
    for p in glob.glob(os.path.join(game, 'Modules', '*', 'Prefabs', '**', '*.xml'), recursive=True):
        try:
            with open(p, encoding='utf-8', errors='replace') as f:
                names.update(_NAME.findall(f.read()))
        except OSError:
            pass
    return names


def own_assets(folder=RUNTIME):
    return {os.path.splitext(os.path.basename(p))[0] for p in glob.glob(os.path.join(folder, '*.json'))}


def name_faults(rows, prefabs, own, parts=None):
    """A native piece or analogue the game has no prefab of; an own piece with no RuntimeAssets file."""
    out = []
    for r in rows:
        at = 'line %d (%s %s)' % (r['line'], r['culture'], r['role'])
        if r['src'] == 'native' and r['piece'] not in prefabs:
            out.append('%s: native %s is no prefab of the game' % (at, r['piece']))
        if r['src'] == 'own' and r['piece'] not in own:
            out.append('%s: own %s has no RuntimeAssets file' % (at, r['piece']))
        if r['src'] == 'kit' and not os.path.isfile(os.path.join(HERE, r['piece'] + '.py')):
            out.append('%s: kit %s has no module tools/world/%s.py' % (at, r['piece'], r['piece']))
        a = r['native_analogue']
        if a and a not in prefabs and a not in own:
            out.append('%s: analogue %s is neither a game prefab nor ours' % (at, a))
        if r['src'] == 'new' and r['piece'] != NEED_NEW and r['piece'] not in own and r['piece'] not in (parts or {}):
            out.append('%s: new %s is not built yet (no parts in road_kit_parts.tsv, no RuntimeAssets file)' % (at, r['piece']))
    return out


PARTS = os.path.join(HERE, 'road_kit_parts.tsv')
PART_COLS = ('piece', 'variant', 'part', 'dx', 'dy', 'dz', 'yaw', 'pitch', 'roll', 'scale', 'note')


def load_parts(path=PARTS):
    """{piece: {variant: [part dicts (part, dx, dy, dz, yaw, pitch, roll, scale)]}}: the new pieces composed of native parts
    (and of our own runtime pieces), in the piece's frame (x along the way, z up, metres, degrees). The builder places each
    part as its own entity named road_kit:<culture>:<role>:<n>/<k>; S1, S2, S4 and S6 judge the parts as placed."""
    out = {}
    if not os.path.exists(path):
        return out
    with open(path, encoding='utf-8') as f:
        head = f.readline().rstrip('\n').split('\t')
        if tuple(head) != PART_COLS:
            raise ValueError('%s: header %r, not %r' % (path, head, PART_COLS))
        for k, line in enumerate(f, 2):
            c = line.rstrip('\n').split('\t')
            if not c[0].strip():
                continue
            c += [''] * (len(PART_COLS) - len(c))
            p = dict(part=c[2].strip(), line=k)
            for j, key in enumerate(('dx', 'dy', 'dz', 'yaw', 'pitch', 'roll', 'scale'), 3):
                p[key] = float(c[j])
            out.setdefault(c[0].strip(), {}).setdefault(c[1].strip() or 'a', []).append(p)
    return out


def part_faults(parts, rows, prefabs, own):
    """Each part a game prefab or a piece of ours, scaled within SIZE_RANGE (uniform: S6's band for ours against native);
    each composed piece is a new row's piece (no orphan compositions)."""
    out = []
    lo, hi = SIZE_RANGE
    named = {r['piece'] for r in rows if r['src'] == 'new'}
    for piece, vs in sorted(parts.items()):
        if piece not in named:
            out.append('parts of %s: no new row of road_kits.tsv names it' % piece)
        for v, ps in sorted(vs.items()):
            for p in ps:
                at = 'parts line %d (%s %s %s)' % (p['line'], piece, v, p['part'])
                if p['part'] not in prefabs and p['part'] not in own:
                    out.append('%s: neither a game prefab nor ours' % at)
                if not lo <= p['scale'] <= hi:
                    out.append('%s: scale %g outside %g-%g' % (at, p['scale'], lo, hi))
    return out


def main(argv):
    if len(argv) < 2 or argv[1] != 'check':
        print(__doc__)
        return 2
    game = argv[2] if len(argv) > 2 else GAME
    rows = load()
    f = rule_faults(rows)
    prefabs = native_prefabs(game)
    own = own_assets()
    parts = load_parts()
    f += name_faults(rows, prefabs, own, parts)
    f += part_faults(parts, rows, prefabs, own)
    todo = [r for r in rows if r['piece'] == NEED_NEW or (r['src'] == 'new' and r['piece'] not in parts and r['piece'] not in own)]
    print('road kits: %d rows, %d cultures, %d native, %d own, %d new (%d to build; %d composed of %d parts); %d game prefabs read'
          % (len(rows), len({r['culture'] for r in rows}), sum(r['src'] == 'native' for r in rows),
             sum(r['src'] == 'own' for r in rows), sum(r['src'] == 'new' for r in rows), len(todo), len(parts),
             sum(len(ps) for vs in parts.values() for ps in vs.values()), len(prefabs)))
    for x in f:
        print('  FAULT ' + x)
    print('road kits check: %s' % ('PASS' if not f else 'FAIL (%d)' % len(f)))
    return 1 if f else 0


if __name__ == '__main__':
    sys.exit(main(sys.argv))
