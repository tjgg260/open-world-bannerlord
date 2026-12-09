"""Stable finding ids, the known-red list and run against run (R-132 M2; plan 8.1 "Findings").

A finding's stable id is its rule, the thing (its object text with the world's name taken out) and its place snapped to a 5 m
grid: "S1:house_a (town_V1)@4385,4425". It does not hold the builder's entity indices or the world's name, so the same
fault in the next build (or the same world read twice) has the same id; a thing moved by over 2.5 m is a new finding.

known_red.tsv (beside this file) lists findings that are red on purpose for now, each with an owner and an end date:
  rule	match	owner	since	until	what it needs
'match' is a regex searched in the stable id. A finding it matches is 'known' until its until date, then new again.

compare(base, now): new (in now, not in base, not known), fixed (in base, not in now), known, kept (in both).
Exit policy (wi rules --base): any new finding or fail exits non-zero; known ones do not."""
import datetime
import os
import re

HERE = os.path.dirname(os.path.abspath(__file__))
NL, TAB = chr(10), chr(9)
KNOWN = os.path.join(HERE, 'known_red.tsv')
SNAP = 5.0
NUM = re.compile(r'-?\d+(?:\.\d+)?')


def place_xy(place):
    """The first two numbers of a place text ('(x,y)', '(x,y,z)', 'e.g. (x,y)', '(x,y) scene'), or None."""
    m = NUM.findall(place or '')
    return (float(m[0]), float(m[1])) if len(m) >= 2 else None


def stable_id(f, world=None):
    obj = f['obj']
    if world:
        obj = obj.replace(world, '{w}')
    if (f.get('place') or '').startswith('e.g.') and f.get('id'):
        # A count over an owner (C3, C3s: "73 prefab roots pack only ... e.g. (x,y)") is one thing per rule key; its example point moves
        # when the count does (D137: vc11's 75 town_B1 walls read as new in vc13 at 73, their example 680 m away).
        return f['id'].replace(world, '{w}') if world else f['id']
    xy = place_xy(f.get('place', ''))
    at = f'@{round(xy[0] / SNAP) * SNAP:.0f},{round(xy[1] / SNAP) * SNAP:.0f}' if xy else ''
    return f"{f['rule']}:{obj}{at}"


def with_ids(findings, world=None):
    """Each finding gets 'sid'; ids made unique within the run by a #n suffix in order (two identical things at one place)."""
    seen = {}
    for f in findings:
        s = stable_id(f, world)
        n = seen.get(s, 0)
        seen[s] = n + 1
        f['sid'] = s if n == 0 else f'{s}#{n}'
    return findings


def known_files(path=KNOWN):
    """The known-red list, and with the default one its generated siblings known_red_<defect>.tsv (one row per accepted finding,
    e.g. known_red_d130.tsv: relay 11-30, vc13's accepted native seats)."""
    import glob
    extra = sorted(glob.glob(os.path.join(os.path.dirname(path), 'known_red_*.tsv'))) if path == KNOWN else []
    return [path] + extra


def load_known(path=KNOWN, today=None):
    """[dict(rule, rx, owner, since, until, what, expired)] from known_files(path)."""
    today = today or datetime.date.today()
    out = []
    lines = []
    for p in known_files(path):
        lines += open(p, encoding='utf-8').read().splitlines() if os.path.exists(p) else []
    for l in lines:
        if not l.strip() or l.startswith('#'):
            continue
        f = (l.split(TAB) + [''] * 6)[:6]
        until = datetime.date.fromisoformat(f[4]) if f[4] else None
        d = DEFECT_ID.search(f[5])
        out.append(dict(rule=f[0], rx=re.compile(f[1]), owner=f[2], since=f[3], until=f[4], what=f[5],
                        expired=bool(until and until < today), defect=d.group(0) if d else ''))
    return out


def known_row(f, known):
    """The known-red row (not expired) that matches finding f, or None; an expired row's match is reported by mark()."""
    for k in known:
        if (k['rule'] in ('', '*', f['rule'])) and k['rx'].search(f['sid']):
            return k
    return None


def mark(findings, known):
    """Sets f['known'] to the matching row's owner and until for each finding a live known-red row matches; returns the
    expired rows that still match something (they fail again)."""
    expired = []
    for f in findings:
        k = known_row(f, known)
        if k is None:
            continue
        if k['expired']:
            if k not in expired:
                expired.append(k)
            continue
        if not k.get('defect', 'D'):
            f['nodefect'] = f"{k['owner']}: {k['what'][:60]}"     # (an accept row with no defect id accepts nothing: the gate fails it)
            continue
        f['known'] = f"{k['owner']} until {k['until']}"
    return expired


# The gate (relay 11-30: the D050 stilt hut floated in vc12 through a pass, an old fail): an old fail blocks too when it is
# visible -- S1 / S2 (and their coarse twins) over VISIBLE_M floating or buried past what its own scene has, on a whole building
# or a piece over VISIBLE_H tall -- or when an accept row with no defect id would have passed it.
DEFECT_ID = re.compile(r'(?<![A-Za-z0-9])D\d{3}[a-z]?(?![0-9])')
VISIBLE_RULES = ('S1', 'S1c', 'S2', 'S2c')
VISIBLE_M = 0.5
VISIBLE_H = 2.0
# D134 (relay 11-30): a native whole building standing in water a player sees (W8 with its footprint's wet share w) blocks too,
# old or new: vc11's burned houses in village_B2_1 / B4_2 stood in a settlement water square, an old fail no gate saw.
W8_VISIBLE_W = 0.25


def size_of(f):
    out = {}
    for kv in (f.get('size') or '').split():
        k, _, v = kv.partition('=')
        try:
            out[k] = float(v)
        except ValueError:
            pass
    return out


def visible(f):
    """A float or burial a player sees: S1 / S1c / S2 / S2c, over VISIBLE_M, on a building or a piece over VISIBLE_H tall."""
    if f.get('sev') not in ('finding', 'fail'):
        return False
    z = size_of(f)
    if f.get('rule') == 'W8':
        return z.get('b', 0.0) >= 1 and z.get('w', 0.0) >= W8_VISIBLE_W and z.get('m', 0.0) > 0.0
    if f.get('rule') not in VISIBLE_RULES:
        return False
    return z.get('m', 0.0) > VISIBLE_M and (z.get('b', 0.0) >= 1 or z.get('h', 0.0) > VISIBLE_H)


def old_blocking(kept):
    """The old findings that fail the gate: visible ones, and those an accept row with no defect id let through."""
    return [f for f in kept if visible(f) or f.get('nodefect')]


def kind_of(f):
    return f"{f['rule']} {re.sub(r' [(].*', '', f.get('obj', ''))}"


def print_old(kept, old, new, n=12):
    """The old fails by kind beside the new ones, and the old ones that block."""
    import collections
    ko = collections.Counter(kind_of(f) for f in kept if f['sev'] == 'fail')
    kn = collections.Counter(kind_of(f) for f in new if f['sev'] == 'fail')
    kb = collections.Counter(kind_of(f) for f in old)
    print(f"new findings {len(new)} (blocking), new fails {sum(kn.values())}, old fails {sum(ko.values())}; old findings that block the gate {len(old)} "
          f"({sum(1 for f in old if visible(f))} visible floats or burials, {sum(1 for f in old if f.get('nodefect'))} accepted with no defect id)")
    for kd in sorted(set(ko) | set(kn) | set(kb), key=lambda t: (-kb[t], -ko[t] - kn[t], t))[:n]:
        print(f"  {kd:50s} old fails {ko[kd]:5d}  new fails {kn[kd]:4d}  blocking {kb[kd]:5d}")
    for f in old[:8]:
        print(f"  BLOCK {f['sev']:7s} {f['sid']} [{f.get('size') or f.get('nodefect')}]: {f['text'][:120]}")


def gate(new, old, expired, nf=None, settings=None, buckets=None):
    """The gate's verdict with every cause named: (code, lines). new: the new findings against the base, every severity (each must
    be named by an accept row with a D-number or fixed: vc13's noown gate printed "new fails 0, old blocks 0" and was red on 120
    new findings, coordinator-3 11-30); old: old_blocking's; expired: the known-red rows past their date that still match; nf:
    with no base, the fails not known (None with a base); settings: the settings the spawners judged with, named in the first and
    last lines (D137: vc13's gate judged a game-on batch with the shipping profile only)."""
    nfl = sum(1 for f in new if f['sev'] == 'fail')
    head = (f"gate: new findings {len(new)} (blocking), new fails {nfl}; old blocks {len(old)}; expired rows {len(expired)}"
            + (f"; fails not known {nf} (no base)" if nf is not None else '') + (f"; settings: {settings}" if settings else ''))
    lines = [head]
    if buckets:
        # D137 F: the findings a player does not see, by (rule, kind, owner) count: a rise blocks, churn under a held count not
        bl = [x for x in buckets if x['blocks']]
        lines.append(f"  buckets with new ids (not visible, by count): {len(buckets)} buckets, {len(bl)} rising (block), "
                     f"{len(buckets) - len(bl)} held or fewer (churn, {sum(x['new'] for x in buckets if not x['blocks'])} findings)")
        for x in sorted(buckets, key=lambda x: (not x['blocks'], -(x['now'] - x['base']), x['key']))[:40]:
            r_, k_, o_ = x['key']
            lines.append(f"  BUCKET {'RISE ' if x['blocks'] else 'held '} {r_} {k_} ({o_}): base {x['base']}, now {x['now']} "
                         f"({x['new']} new ids)")
        if len(buckets) > 40:
            lines.append(f"  ... {len(buckets) - 40} more buckets")
    for f in new[:20]:
        lines.append(f"  NEW   {f['sev']:7s} {f['sid']} [{f.get('size', '')}]: {f.get('text', '')[:100]}")
    if len(new) > 20:
        lines.append(f"  ... {len(new) - 20} more new findings")
    for k in expired:
        lines.append(f"  EXPIRED {k['until']} ({k['owner']}): {k['rule']} {k['rx'].pattern}: {k['what'][:80]}")
    causes = []
    if new:
        causes.append(f"{len(new)} new findings ({nfl} fails, {len(new) - nfl} findings): fix them or file accept rows with a D-number")
    if nf:
        causes.append(f"{nf} fails not known")
    if old:
        causes.append(f"{len(old)} old findings block ({sum(1 for f in old if visible(f))} visible floats or burials, "
                      f"{sum(1 for f in old if f.get('nodefect'))} accepted with no defect id)")
    if expired:
        causes.append(f"{len(expired)} known-red rows expired")
    lines.append((('GATE: RED -- ' + '; '.join(causes)) if causes else 'GATE: PASS (no new findings, no blocking old ones, no expired rows)')
                 + (f' [settings: {settings}]' if settings else ''))
    return (1 if causes else 0), lines

def read_tsv(path):
    """A findings.tsv written by rules.write (with or without the sid column) as dicts."""
    out = []
    lines = open(path, encoding='utf-8').read().splitlines()
    if not lines:
        return out
    head = lines[0].split(TAB)
    for l in lines[1:]:
        f = l.split(TAB)
        d = dict(zip(head, f))
        out.append(dict(id=d.get('id', ''), rule=d.get('rule', ''), sev=d.get('severity', ''), obj=d.get('object', ''),
                        place=d.get('place', ''), text=d.get('what', ''), sid=d.get('sid', ''), size=d.get('size', '')))
    return out


def bucket_of(f):
    """D137 F: a finding's count bucket (rule, kind, owner): the object's name without its owner, and the owner in its brackets."""
    obj = f.get('obj', '')
    m = re.match(r'^(.*?) [(]([^()]*)[)]$', obj)
    return (f.get('rule', ''), m.group(1), m.group(2)) if m else (f.get('rule', ''), obj, '')


def compare(base, now):
    """{'new': [...], 'fixed': [...], 'kept': [...], 'known': [...], 'churn': [...], 'buckets': [...]} over findings and fails
    (explained and unjudged rows are not findings). base, now: lists of dicts with 'sid' and 'sev'.
    D137 F (coordinator-3 11-30): a finding a player sees (visible()) is compared by its stable id; any other by its bucket's count
    (bucket_of: rule, kind, owner): a cm-scale ground move or a re-laid site gives an old finding a new id, and the class is
    unchanged. A bucket whose count rises blocks: its findings with new ids stay 'new'. In a bucket that holds or falls they are
    'churn' (and kept: old_blocking still sees them). buckets: one dict(key, base, now, new) a bucket with a new id in it."""
    real = lambda fs: {f['sid']: f for f in fs if f['sev'] in ('finding', 'fail')}
    b, n = real(base), real(now)
    out = dict(new=[], fixed=[], kept=[], known=[], churn=[], buckets=[])
    fresh = []
    for s, f in n.items():
        if f.get('known'):
            out['known'].append(f)
        elif s in b:
            out['kept'].append(f)
        elif visible(f):
            out['new'].append(f)
        else:
            fresh.append(f)
    import collections
    cb = collections.Counter(bucket_of(f) for f in b.values() if not visible(f))
    cn = collections.Counter(bucket_of(f) for f in n.values() if not visible(f) and not f.get('known'))
    by = collections.defaultdict(list)
    for f in fresh:
        by[bucket_of(f)].append(f)
    for k in sorted(by):
        rise = cn[k] > cb[k]
        out['buckets'].append(dict(key=k, base=cb[k], now=cn[k], new=len(by[k]), blocks=rise))
        if rise:
            out['new'] += by[k]
        else:
            out['churn'] += by[k]
            out['kept'] += by[k]
    out['fixed'] = [f for s, f in b.items() if s not in n]
    return out


def main():
    """python -I findings.py diff <old findings.tsv> <new findings.tsv> [--world W]: new, fixed, kept, known per rule."""
    import argparse
    ap = argparse.ArgumentParser()
    ap.add_argument('cmd')
    ap.add_argument('old')
    ap.add_argument('new')
    ap.add_argument('--world', default='')
    a = ap.parse_args()
    old, new = read_tsv(a.old), read_tsv(a.new)
    for F in (old, new):
        with_ids([f for f in F if not f.get('sid')], a.world or None)
    mark(new, load_known())
    c = compare(old, new)
    rules_ = sorted({f['rule'] for k in ('new', 'fixed', 'kept', 'known') for f in c[k]})
    print(f"{len(c['new'])} new, {len(c['fixed'])} fixed, {len(c['kept'])} kept, {len(c['known'])} known")
    for r in rules_:
        print(f"  {r:4s} " + ', '.join(f"{k} {sum(1 for f in c[k] if f['rule'] == r)}" for k in ('new', 'fixed', 'kept', 'known')))
    return 1 if c['new'] else 0


if __name__ == '__main__':
    import sys
    sys.exit(main())
