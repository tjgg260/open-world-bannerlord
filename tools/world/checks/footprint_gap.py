"""Oddity check (audit 11-27, D050): the largest gap under any footprint -- everything the builder places stands on the
ground the game draws, or on water, or on something else that does.

  python -I footprint_gap.py <module dir> <scene> [--max-gap M] [--known known_red.tsv] [--tsv out.tsv]

What is judged: every ROOT the builder places -- the direct children of the stream packs' pieces (settlements, ports,
hideouts, battle tiles) and of the scene's own cwe_* groups (land growth, roadside, countryside sites, bridges, falls).
Not judged: the far stand-ins (cwe_far_*, seen from kilometres), and kinds that hang or float by design (bake_entities'
HANGING words by whole name part, emitters, sounds, cameras, markers, sp_ points, barriers, decals) -- the FLOAT_SKIP
list of oddity_gate's B2 plus the INERT kinds (rocks and cliffs half buried by design are judged by a deeper sink, not
for floating).

The surface under a root: max(the fine ground, the water the game draws there: the water field's level, the sea) at its
origin and at four points FOOT m round it (a building on a slope touches its high side). gap = the root's z - that
surface. A root with a gap is still SUPPORTED when another judged root of a structural kind stands under it: within
6 m sideways, its z between 12 m below and 0.5 m above (a granary on a platform, an upper storey, a roof).

Verdict: "footprint gap: largest G m (<kind> in <source> at (x,y) map), N roots over M m unsupported (of R judged)";
exit 1 if any unsupported root stands more than --max-gap m (default 1.0) up and is not on the known-red list
(--known: tsv rows source<TAB>kind<TAB>x<TAB>y<TAB>owner<TAB>date, matched within 3 m)."""
import math
import os
import re
import sys
import xml.etree.ElementTree as ET

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, '..'))
from fine_util import FineHeights, sea_level  # noqa: E402

FOOT = {'building': 3.0, 'other': 1.0}
# Kinds native itself places above their terrain by design: the gap is measured from that lift (S5 12-03, B11 on vc18: 672 of 801
# roots were vineyard rows at a median 1.0 m; native empire_village_r sets its 1,006 vineyard_a/b origins +0.68..+1.01 m over its own
# terrain, empire_village_a +0.15..+0.67 -- the trellis' origin, not its feet)
DESIGN_LIFT = ((re.compile(r'^vineyard_', re.I), 1.0),)
BUILDING = re.compile(r'(?<![a-z])(house|houses|barn|hut|shed|mill|tent|building|cottage|stable|storehouse|storage|granary|'
                      r'tavern|smithy|chapel|church|shrine|tower|keep|castle|wall|gate|ruin|ruinous)(?![a-z])', re.I)
SKIP = re.compile(r'(emitter|light|_fire|torch|smoke|bird|cloud|flag|banner|_rope|rope_|vfx|particle|sound|decal|_fog|fog_|'
                  r'water_|camera|^sp_|(^|_)sp_|spawn|_barrier|barrier_|navigation|icon|editor_|volume_box|_point$|'
                  r'strategic|tactical|landing|leveler|_set$|area|ambient|flow_|lamp|lantern|chain|cloth|curtain|web)', re.I)
SKIP_MORE = re.compile(r'road_part|crow|ivy|grape_branch|merchandise|ladder|tapestry|_branch|vine_|^grape|hanging|shelf|'
                       r'^bd_rope|net_|_net|sign|carpet|rug|sack_|bucket|basket|cup|plate|jug|tool_|weapon|shield|armor|'
                       r'banner|scarecrow_hat|_moss|moss_', re.I)
# Native settlement pieces: whole buildings are judged (bake_entities' NATIVE_BUILDING less its NATIVE_PART, as the float
# pass), plus farm dressing that stands on the ground (vineyard rows, fences). Stacked parts -- walls, keeps, roofs,
# corners, platforms, interiors -- rest on pieces whose origins are far off and are left to the float pass's own census.
NATIVE_WHOLE = re.compile(r'(?<![a-z])(house|houses|barn|hut|shed|mill|tent|building|cottage|stable|storehouse|storage|granary)'
                          r'(?![a-z])|vineyard|fence', re.I)
NATIVE_PART = re.compile(r'wall|keep|tower|roof|corner|part|interior|door|window|stair|platform|grandstand|gate|arena', re.I)
# Builder sources: the scene's own groups (land growth, roadside, countryside sites, falls) and the battle tiles' props.
BUILDER = re.compile(r'^(cwe_|tile_)', re.I)
BRIDGES = re.compile(r'^cwe_bridges', re.I)     # spans: judged by the bridge gate, not here
SINKS = re.compile(r'^rock|rock_|^cliff|cliff_|boulder|^stone_|stone_pile|crag|outcrop', re.I)
STRUCTURAL = re.compile(r'wall|tower|keep|gate|house|castle|building|rock|cliff|stone|platform|stair|bridge|floor|roof|pier|dock|'
                        r'scaffold|palisade|fence|hill|ground|mound|base|foundation|ruin|arch|column|pillar|deck|ship|boat|'
                        r'tent|hut|shed|barn|mill|well|market|stall|cart|table|plank|beam|crate|barrel|heap|pile|log', re.I)
UNDER_REACH, UNDER_DOWN, UNDER_UP = 6.0, 12.0, 0.5
NL, TAB = chr(10), chr(9)


def num(s):
    return [float(v) for v in s.replace(',', ' ').split()]


def _frame(t):
    pos = num(t.get('position')) if t is not None and t.get('position') else [0.0, 0.0, 0.0]
    rz = num(t.get('rotation_euler'))[2] if t is not None and t.get('rotation_euler') else 0.0
    return pos, rz


def label(e):
    return e.get('old_prefab_name') or e.get('prefab') or e.get('name') or '?'


def roots_of(group, source, out):
    """The group's direct children in world metres (the group's own frame: position and a turn about up)."""
    (px, py, pz), rz = _frame(group.find('transform'))
    c, s = math.cos(rz), math.sin(rz)
    kids = group.find('children')
    for e in (kids.findall('game_entity') if kids is not None else ()):
        (x, y, z), yz = _frame(e.find('transform'))
        wx, wy, wz = px + c * x - s * y, py + s * x + c * y, pz + z
        out.append((source, label(e), wx, wy, wz, rz + yz))
        _nested(e, source, wx, wy, wz, rz + yz)


NESTED = []   # every root's nested parts (world metres): support too -- a keep's walls and roofs are its children (audit 11-28:
              # town_B5's tent on battania_keep_a, 6.5 m over its gatehouse door, was counted floating 34.8 m up)


def _nested(e, source, ox, oy, oz, rz):
    ch = e.find('children')
    c, s = math.cos(rz), math.sin(rz)
    for k in (ch.findall('game_entity') if ch is not None else ()):
        (x, y, z), yz = _frame(k.find('transform'))
        wx, wy, wz = ox + c * x - s * y, oy + s * x + c * y, oz + z
        NESTED.append((source, label(k), wx, wy, wz, rz + yz))
        _nested(k, source, wx, wy, wz, rz + yz)


def pack_pieces(path):
    data = open(path, 'rb').read()
    i = 0
    while i < len(data):
        j = data.index(b'\n', i); i = j + 1
        j = data.index(b'\n', i); n = int(data[i:j]); i = j + 1
        yield data[i:i + n]
        i += n


def collect(M, scene):
    """[(source, kind, x, y, z)] scene metres: the stream packs' piece roots and the scene's cwe_* group roots."""
    out = []
    NESTED.clear()
    packs = os.path.join(M, 'StreamPacks', scene)
    for fn in sorted(os.listdir(packs)) if os.path.isdir(packs) else ():
        if not fn.endswith('.pack'):
            continue
        for xml in pack_pieces(os.path.join(packs, fn)):
            try:
                r = ET.fromstring(xml)
            except ET.ParseError:
                continue
            es = r.find('entities')
            for piece in (es.findall('game_entity') if es is not None else ()):
                if (piece.get('name') or '').startswith('cwe_piece_'):
                    roots_of(piece, fn[:-5], out)
    xs = os.path.join(M, 'SceneObj', scene, 'scene.xscene')
    if os.path.exists(xs):
        root = ET.parse(xs).getroot()
        es = root.find('entities')
        for g in (es.findall('game_entity') if es is not None else ()):
            nm = g.get('name') or ''
            if nm.startswith('cwe_') and not nm.startswith('cwe_far_') and g.find('children') is not None:
                roots_of(g, re.sub(r'_\d+$', '', nm), out)
    return out


def water_reader(M, scene):
    p = os.path.join(M, f'water_field_{scene}.bin')
    if not os.path.exists(p):
        return None
    import water_field as wf
    try:
        return wf.Reader(open(p, 'rb').read())
    except Exception:
        return None


def window_origin(M, scene):
    o = {}
    p = os.path.join(M, f'native_scene_map_{scene}.txt')
    for line in (open(p, encoding='utf-8') if os.path.exists(p) else ()):
        k, _, v = line.strip().partition('=')
        if k in ('cx0', 'cy0'):
            o[k] = float(v)
    return o.get('cx0', 0.0), o.get('cy0', 0.0)


def known_feet():
    """{kind: (x0, y0, x1, y1)} m from land_growth_build.FOOT (measured native pieces, origin frame), {} without it."""
    try:
        import land_growth_build as lgb
        return {k: tuple(box) for k, (box, _z) in lgb.FOOT.items()}
    except Exception:
        return {}


def load_known(path):
    rows = []
    for line in (open(path, encoding='utf-8') if path and os.path.exists(path) else ()):
        f = line.rstrip(NL).split(TAB)
        if len(f) >= 4 and not line.startswith('#'):
            try:
                rows.append((f[0], f[1], float(f[2]), float(f[3]), f[4] if len(f) > 4 else '', f[5] if len(f) > 5 else ''))
            except ValueError:
                pass
    return rows


def run(M, scene, max_gap=1.0, known=None, tsv=None, out=print):
    fh = FineHeights(M, scene)
    sea = sea_level(M, scene)
    wr = water_reader(M, scene)
    ox, oy = window_origin(M, scene)
    allr = collect(M, scene)
    def judge(r):
        if SKIP.search(r[1]) or SKIP_MORE.search(r[1]) or BRIDGES.search(r[0]):
            return False
        if BUILDER.search(r[0]):
            return True
        return bool(NATIVE_WHOLE.search(r[1])) and not NATIVE_PART.search(r[1])
    judged = [r for r in allr if judge(r)]
    if not judged:
        out('footprint gap: no roots found')
        return False
    K = np.array([(r[2], r[3], r[4]) for r in judged], dtype=np.float64)
    bld = np.array([bool(BUILDING.search(r[1])) for r in judged])
    rad = np.where(bld, FOOT['building'], FOOT['other'])
    # the footprint: a measured box (land growth's kits, turned with the root) or a circle of rad m; 3 x 3 points over it
    measured = known_feet()
    box = np.stack([-rad, -rad, rad, rad], 1)
    for i, r in enumerate(judged):
        b = r[1].lower()
        if b in measured:
            box[i] = measured[b]
    yaw = np.array([r[5] for r in judged], dtype=np.float64)
    cz, sz = np.cos(yaw), np.sin(yaw)
    surf = np.full(len(judged), -np.inf)
    seen = np.zeros(len(judged), bool)
    for fx in (0.0, 0.5, 1.0):
        for fy in (0.0, 0.5, 1.0):
            lx = box[:, 0] + fx * (box[:, 2] - box[:, 0])
            ly = box[:, 1] + fy * (box[:, 3] - box[:, 1])
            g = fh.at(K[:, 0] + ox + cz * lx - sz * ly, K[:, 1] + oy + sz * lx + cz * ly)
            ok = ~np.isnan(g)
            seen |= ok
            surf = np.where(ok, np.maximum(surf, g), surf)
    lvl = np.full(len(judged), -np.inf)
    if wr is not None:
        for i in range(len(judged)):
            cls, lv = wr.at_scene(K[i, 0], K[i, 1])
            if lv is not None and lv > -1e5:
                lvl[i] = lv
            elif lv is None:
                lvl[i] = sea   # SEA (or past the field): the sea surface
    else:
        lvl[:] = sea
    surf = np.maximum(surf, lvl)
    lift_ = np.array([next((v for rx, v in DESIGN_LIFT if rx.search(r[1])), 0.0) for r in judged])
    gap = np.where(seen, K[:, 2] - surf - lift_, np.nan)
    cand = np.where(seen & (gap > max_gap) & ~np.array([bool(SINKS.search(r[1])) for r in judged]))[0]
    # supported: any structural root (judged or not: a platform, a wall, a deck) under it -- 6 m sideways, its base between
    # 12 m and 0.5 m below this one's
    from collections import defaultdict
    S = np.array([(r[2], r[3], r[4]) for r in allr + NESTED if STRUCTURAL.search(r[1]) and not SKIP.search(r[1])],
                 dtype=np.float64).reshape(-1, 3)
    cell = defaultdict(list)
    for j in range(len(S)):
        cell[(int(S[j, 0] // UNDER_REACH), int(S[j, 1] // UNDER_REACH))].append(j)
    floating = []
    for i in cand:
        cx, cy = int(K[i, 0] // UNDER_REACH), int(K[i, 1] // UNDER_REACH)
        sup = False
        for a in (cx - 1, cx, cx + 1):
            for b in (cy - 1, cy, cy + 1):
                for j in cell.get((a, b), ()):
                    if math.hypot(S[j, 0] - K[i, 0], S[j, 1] - K[i, 1]) <= UNDER_REACH and \
                            K[i, 2] - UNDER_DOWN <= S[j, 2] <= K[i, 2] - UNDER_UP:
                        sup = True
                        break
                if sup:
                    break
            if sup:
                break
        if not sup:
            floating.append(i)
    kn = load_known(known)

    def is_known(i):
        s, k, x, y = judged[i][0], judged[i][1], K[i, 0], K[i, 1]
        return any(s == a and k == b and math.hypot(x - c, y - d) <= 3.0 for a, b, c, d, _, _ in kn)
    floating.sort(key=lambda i: -gap[i])
    new = [i for i in floating if not is_known(i)]
    by_src = defaultdict(int)
    for i in floating:
        by_src[re.sub(r'(_\d+)+$', '', judged[i][0])] += 1
    if tsv:
        with open(tsv, 'w', encoding='utf-8', newline='') as f:
            f.write('source\tkind\tx\ty\tz\tgap_m\tbuilding\tknown\n')
            for i in floating:
                f.write(TAB.join((judged[i][0], judged[i][1], f'{K[i, 0]:.2f}', f'{K[i, 1]:.2f}', f'{K[i, 2]:.2f}', f'{gap[i]:.2f}',
                                  str(int(bld[i])), str(int(is_known(i))))) + NL)
    for i in floating[:25]:
        out(f'  {gap[i]:6.1f} m  {judged[i][1]} in {judged[i][0]} at scene ({K[i, 0]:.0f},{K[i, 1]:.0f}) map ({K[i, 0] + ox:.0f},{K[i, 1] + oy:.0f})'
            f' z {K[i, 2]:.1f}{" BUILDING" if bld[i] else ""}{" (known red)" if is_known(i) else ""}')
    ok_gap = gap[seen & ~np.isnan(gap)]
    worst = floating[0] if floating else None
    nb = sum(1 for i in floating if bld[i])
    out('  by source: ' + ', '.join(f'{k} {v}' for k, v in sorted(by_src.items(), key=lambda kv: -kv[1])[:12]))
    out(f'footprint gap: largest ' + (f'{gap[worst]:.1f} m ({judged[worst][1]} in {judged[worst][0]} at ({K[worst, 0] + ox:.0f},{K[worst, 1] + oy:.0f}) map)'
                                      if worst is not None else f'{float(np.nanmax(ok_gap)) if ok_gap.size else 0:.1f} m (supported)') +
        f', {len(floating)} roots over {max_gap:g} m unsupported ({nb} buildings; {len(floating) - len(new)} on the known-red list) '
        f'of {int(seen.sum())} judged ({len(judged) - int(seen.sum())} off the fine nodes; {len(allr) - len(judged)} roots not judged: hanging, marker, bridge or stacked-part kinds)')
    return bool(new)


if __name__ == '__main__':
    a = sys.argv[1:]
    opt = lambda k, d=None: a[a.index(k) + 1] if k in a else d
    sys.exit(1 if run(a[0], a[1], float(opt('--max-gap', 1.0)), opt('--known'), opt('--tsv')) else 0)
