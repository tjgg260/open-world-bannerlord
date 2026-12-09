"""The world inspector's checks, M1 (R-132, roadmap/WORLD_PREVIEW_PLAN.md 8.1; thresholds in RULES.md): C2, C3, C6, C7, S1 (against the
ground), S2, S3, W1, W2, W8 (pieces), and the seeded smoke test.

Every rule returns a Result: its findings (id, severity finding|fail, object, place, numbers) and its coverage (eligible, judged,
exempt, could not judge), which C6 reads: a rule that could not judge something fails C6.

  python -I wi.py rules <module> <world> [--only S1,W1] [--out findings.tsv] [--ground fine|coarse|both]
  python -I wi.py seed  <module> <world> [--n 200] [--seed 7]"""
import json
import math
import os
import re
import sys
import time

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import grounds  # noqa: E402
import kit  # noqa: E402

NL, TAB = chr(10), chr(9)
# Kinds, as data (C6: no name fragments buried in the rules). A whole building of a settlement; a door; a spawn spot.
import kinds  # noqa: E402  (the name lists are data: kinds.tsv)
BUILDING, NOT_BUILDING, WATER_KIND = kinds.rx('building'), kinds.rx('not_building'), kinds.rx('water_kind')
S1_GAP, S1_SHARE, S1_FAIL = 0.3, 0.25, 1.0
S1_EMBED = 0.5          # a support surface up to this far over a base point holds it (the foot sunk into a platform or a step)      # ours: over 0.3 m under more than 25 % of the footprint; native: 1 m fails (M2: baseline)
S2_OURS, S2_DOOR = 0.5, 0.3
# S2 by depth as well as share (R-132, the relay 11-29: S2's share line let through a house and a tent at castle_village_EW4_2,
# each about 11 m buried on the uphill side, their downhill walls in the air). From the base ring (S1's underside), against the
# piece's own scene where a native baseline matches (as authored, a house on a slope has its uphill foundation in the ground):
# a whole building fails when its base's median point is over S2_BASE_DEEP m deeper than as authored, or its deepest quarter
# (25th percentile gap) over S2_FOOT_DEEP m deeper, whatever the share; a piece of ours (not a building) is a finding over
# S2_PROP_DEEP m (its base median), beside the share line.
S2_BASE_DEEP, S2_FOOT_DEEP, S2_PROP_DEEP = 0.5, 1.0, 1.0
# D137 E2 (things-todo-wild 11-30): the share line counts vertices 5 cm under, so a fire ring 9 cm into the ground (0.3 m tall) and
# carrots 6 cm in read as half buried. A piece of ours is on the share line only when its deepest quarter (75th percentile) is
# S2_SHARE_FLOOR m or more under.
S2_SHARE_FLOOR = 0.1
# D137 C (coordinator-3 11-30, released with conditions): the land growth's rubble lies bedded by design -- its origin LIE_SINK (x its
# scale; SINK_OF per prefab) under its footprint's mean ground, "grassed in" (land_growth_build._seat) -- so S2's share line reads a
# 0.4-0.6 m stone pile as 52-87 % under. Such a piece passes the share line only when its sink matches that design within
# S2_BED_TOL m; deeper, it is found as before. S2_PROP_DEEP still applies.
S2_BEDDED = ('stone_pile_', 'ruinous_battania_castle_stone_heap_')
S2_BED_TOL = 0.05
# D150 (coordinator-3 12-01): TaleWorlds' rock piles (nord_rock_pile_*, R-142's spoil heaps) set their small rocks with the origin at
# the pile's ground and the mesh about its origin, so 31-65 % of each rock lies under the pile's own ground as authored
# (nord_rock_pile_03's nord_small_rock_06 51 %; cwe_fb2/r140/d150/rocks.py). Such a rock passes the share line while its origin is
# no more than S2_SET_IN_TOL m under the ground there; deeper, it is found as before.
S2_SET_IN = ('nord_small_rock_',)
S2_SET_IN_TOL = 0.1


def s2_set_in(name, Mk, G):
    """How far a set-in rock's (S2_SET_IN) origin lies under the ground G (negative: over it), or None for any other piece or no
    ground."""
    if not name.split('@')[0].startswith(S2_SET_IN):
        return None
    g = float(G.at(np.array([Mk[0, 3]]), np.array([Mk[1, 3]]))[0])
    return None if g != g else g - float(Mk[2, 3])


def s2_bedded(name, Mk, G, V):
    """(designed sink, its sink now) of a bedded rubble piece (S2_BEDDED) named name with frame Mk (3 x 4) and world vertices V on
    the ground G: its origin under the mean ground of a 5 x 5 grid over its plan box (land_growth_build's footprint mean); None for
    any other piece or no ground."""
    base = name.split('@')[0]
    if not base.startswith(S2_BEDDED):
        return None
    if os.path.dirname(HERE) not in sys.path:
        sys.path.insert(0, os.path.dirname(HERE))          # (tools/world: the builder's own constants)
    import land_growth_build as lgb
    scale = float(np.linalg.norm(np.asarray(Mk)[:3, 0]))
    u = np.linspace(0.1, 0.9, 5)
    x0, x1, y0, y1 = float(V[:, 0].min()), float(V[:, 0].max()), float(V[:, 1].min()), float(V[:, 1].max())
    FX, FY = np.meshgrid(x0 + (x1 - x0) * u, y0 + (y1 - y0) * u)
    gs = G.at(FX.ravel(), FY.ravel())
    gs = gs[gs == gs]
    if not len(gs):
        return None
    return lgb.SINK_OF.get(base, lgb.LIE_SINK) * scale, float(gs.mean()) - float(np.asarray(Mk)[2, 3])
# Spawn and use points under the ground (R-132, the relay 11-29): every marker a person or a horse is put at or walks to -- spawn
# spots (sp_*), use points (*_use_point, use_*), sitting spots, animation points, archer and ram points, and doors -- is judged,
# not doors and sp_ alone (13,044 animation points and 5,000 chair spots went unjudged). Over S2_DOOR m under the ground a
# finding, over S2_MARK_FAIL m on the drawn (fine) ground a fail (a man spawned or sat inside the ground); on the coarse ground a
# finding (vc11 11-29: 869 of 1,125 such fails were on the coarse grid alone, under the fine ground people stand on).
USE_POINT = re.compile(r'door|^sp_|^use_|_use_point|animation_point|sit_position|^chair_sit|strategic_.*(point|position)|_rest_point'
                       r'|^spawnpoint|^spawn_point', re.I)
S2_MARK_FAIL = 1.0
S3_FIND, S3_FAIL, S3_PIT = 45.0, 60.0, 3.0
W1_FIND, W1_FAIL = 0.05, 0.5
W2_RISE, W2_STEP, W2_FALL = 0.02, 0.5, 1.0
W8_UNDER = 0.2
# D134 (2026-11-30): water counts only where it stands over the ground a player sees: W8_WET_DEPTH m over it on at least W8_WET of
# the piece's footprint (a W8_GRID x W8_GRID grid over its plan box). vc11: hut_b (castle_village_V7_1) and the town_B5 barn stood
# 1.6-1.7 m over a settlement water square that ran on under the ground (2-10 % shows within 10 m); pict_houses_e (village_B4_2)
# over a level carried 3 m under the bank. Their 'lowest point' was their foundation: not in water.
W8_WET_DEPTH = 0.05
W8_WET = 0.25
W8_GRID = 5
# D134 B2 (relay 11-30, 'the native look wins'): a native building that stands in water as its own scene has it is explained
# ('as authored'): our wet share at most W8_NATIVE_SHARE over the scene's, and our deepest water over its footprint no deeper
# than the scene's there (W8_NATIVE_DEPTH: the grids' noise, the native terrain at 1 m against our fine ground). vc11's burned
# houses in village_B2_1 / B4_2 (battania_village_j: a mound at a marsh edge, about 28 % wet natively). Anything over blocks.
W8_NATIVE_SHARE = 0.05
W8_NATIVE_DEPTH = 0.05
# D140 (coordinator-3 11-30): with One Water Field V1 on (water_dry_draw=1, which registers only with shader_hooks_shared=1:
# WaterDryDraw.cs), the sea is not drawn, and has no water, over the field's DRY cells. A piece on a DRY cell is then not in the
# sea (hideout_mountain_3 / _8). With either switch off the sea is drawn there, as before. The batch's switches: wi --settings.
W8_DRY_DRAW = ('water_dry_draw', 'shader_hooks_shared')


def w8_dry_draw(S=None):
    """True when the game the plan runs with draws no sea over the field's DRY cells (both W8_DRY_DRAW switches on)."""
    import spawned
    S = spawned.settings() if S is None else S
    return all(spawned.on(S, k) for k in W8_DRY_DRAW)


def w8_sea(g, sea, cls, dry_draw):
    """The sea's level over a point with ground g and water field class cls: the sea where the ground is lower, except on a DRY
    cell when the dry draw is on (D140); -1e9 where there is no sea."""
    import water_field as wf
    if g >= sea or (dry_draw and cls == wf.DRY):
        return -1e9
    return sea
_W8_NATIVE = {}
PROBE = 0.5


class Result:
    def __init__(self, rule, title):
        self.rule, self.title = rule, title
        self.findings = []
        self.cov = dict(eligible=0, judged=0, exempt=0, unjudged=0)
        self.notes = []
        self.unjudged = []          # could not judge: per row, the reason
        self.explained = []         # judged and passed, but a simpler measure would flag it: the reason, per row
        self.exempt_by = {}         # exempt, by the table row that exempts it (kinds.tsv label, claims.tsv status, ...)

    def cant(self, obj, place, why, key=None):
        """Could not judge it: counted, and named with the reason (C6 fails the rule; nothing is skipped silently)."""
        self.cov['unjudged'] += 1
        self.unjudged.append(dict(rule=self.rule, sev='unjudged', obj=obj, place=place, text=why, id=f'{self.rule}:{key or obj}'))

    def explain(self, obj, place, text, key=None):
        self.explained.append(dict(rule=self.rule, sev='explained', obj=obj, place=place, text=text, id=f'{self.rule}:{key or obj}'))

    def add(self, sev, obj, place, text, key=None, **size):
        """size (S1, S2): k, the instance; m, the metres it floats or is buried by (the gate's visible size, findings.visible)."""
        self.findings.append(dict(rule=self.rule, sev=sev, obj=obj, place=place, text=text, id=f'{self.rule}:{key or obj}', **size))

    def exempt(self, by, n=1):
        """n things exempt by the table row `by` (counted per row: C6 prints them)."""
        self.cov['exempt'] += n
        self.exempt_by[by] = self.exempt_by.get(by, 0) + n

    @property
    def fails(self):
        return [f for f in self.findings if f['sev'] == 'fail']

    def line(self):
        c = self.cov
        return (f"{self.rule:3s} {self.title}: {len(self.findings)} findings ({len(self.fails)} fail); eligible {c['eligible']}, judged "
                f"{c['judged']}, exempt {c['exempt']}, could not judge {c['unjudged']}" + (f"; {len(self.explained)} passed with a reason" if self.explained else '')
                + (' (exempt by: ' + ', '.join(f'{k} {v}' for k, v in sorted(self.exempt_by.items(), key=lambda kv: -kv[1])) + ')' if self.exempt_by else ''))


def owner_of(row):
    return row[3] or row[1]


def is_copy(row):
    """A far shell's piece (a copy of a settlement piece, drawn only from afar), placed flora, or the siege layer (judged on its own,
    rules --siege): not judged by the peace world's piece rules."""
    return row[1].startswith(('farshell:', 'flora:', 'siege:'))


def whole_building(name):
    return bool(BUILDING.search(name)) and not NOT_BUILDING.search(name)


# ---------------------------------------------------------------------------------------------------------------- C2 C7 C3

def c2(W, lib, exceptions=()):
    r = Result('C2', 'every name resolves to a shape, a marker or a named exception')
    led = W.ledger
    for f, k, n in led['rows']:
        r.cov['eligible'] += n
        if k in ('shape', 'marker', 'group', 'hidden', 'level_hidden'):
            r.cov['judged'] += n
        elif k == 'skipped':
            r.cov['exempt'] += n
    for name, n in sorted(led['unresolved'].items(), key=lambda kv: -kv[1]):
        if name in exceptions:
            continue
        r.add('fail', name, '-', f'{n} entities name it and nothing resolves it', key=name)
    nomesh = {}
    for k in range(len(W.shape)):
        meta = W.shapes[int(W.shape[k])][0]
        if not lib.has(meta):
            nomesh[meta] = nomesh.get(meta, 0) + 1
    for meta, n in sorted(nomesh.items(), key=lambda kv: -kv[1]):
        r.add('fail', meta, '-', f'{n} instances of a meta mesh the packs do not hold', key='mesh:' + meta)
    r.notes.append('skipped by the data list (counted, exempt): ' + ', '.join(f'{k} {v}' for k, v in sorted(led['skipped'].items(), key=lambda kv: -kv[1])[:8]))
    return r


def c7(M, scene, W):
    r = Result('C7', 'every expected input is there, in the right frame')
    need = [f'SceneObj/{scene}/scene.xscene', f'StreamPacks/{scene}', f'terrain_fine_{scene}/meta.txt', f'water_field_{scene}.bin',
            f'water_ribbons_{scene}.tsv', f'native_scene_map_{scene}.txt', f'native_wall_levels_{scene}.tsv']
    for n in need:
        r.cov['eligible'] += 1
        if os.path.exists(os.path.join(M, n)):
            r.cov['judged'] += 1
        else:
            r.add('fail', n, '-', 'missing', key=n)
    # the fine nodes over land: a node with land under it that has no file
    fd = os.path.join(M, f'terrain_fine_{scene}')
    meta = dict(l.split(' ', 1) for l in open(os.path.join(fd, 'meta.txt'), encoding='utf-8').read().splitlines() if ' ' in l) \
        if os.path.exists(os.path.join(fd, 'meta.txt')) else {}
    if meta:
        nodes, node = int(meta['nodes']), float(meta['node_size'])
        C = grounds.coarse(M, scene)
        sea = grounds.sea_level(M, scene)
        cx0, cy0 = grounds.window_origin(M, scene)
        fox, foy = (float(v) for v in meta['origin'].split())
        if abs(fox - cx0) > 0.01 or abs(foy - cy0) > 0.01:
            r.add('fail', 'terrain_fine meta origin', '-', f'({fox:.1f},{foy:.1f}) is not the window corner ({cx0:.1f},{cy0:.1f})', key='fine_origin')
        for nx in range(nodes):
            for ny in range(nodes):
                r.cov['eligible'] += 1
                xs = np.linspace(nx * node, (nx + 1) * node, 9); X, Y = np.meshgrid(xs, np.linspace(ny * node, (ny + 1) * node, 9))
                land = np.nanmax(C.at(X, Y)) > sea
                if os.path.exists(os.path.join(fd, f'{nx}_{ny}.u16')):
                    r.cov['judged'] += 1
                elif land:
                    r.add('finding', f'fine node {nx}_{ny}', f'scene ({nx * node:.0f},{ny * node:.0f})',
                          'land under it, no fine node: the coarse ground is drawn there even in the ring', key=f'node{nx}_{ny}')
                else:
                    r.cov['exempt'] += 1
    # scene metres vs map metres: instances outside the window's own ground are drawn off the world
    size = (int(meta.get('nodes', 0)) * float(meta.get('node_size', 0))) if meta else None
    if size:
        p = W.M[:, :2, 3]
        off = (p[:, 0] < 0) | (p[:, 1] < 0) | (p[:, 0] > size) | (p[:, 1] > size)
        fl = {}
        for k in np.nonzero(off)[0]:
            row = W.rows[k]
            if row[1].startswith('flora:'):
                fl.setdefault(row[1], []).append(k)
                continue
            d = max(-p[k, 0], -p[k, 1], p[k, 0] - size, p[k, 1] - size)
            r.add('finding', f'{row[5]} ({owner_of(row)})', f'({p[k, 0]:.1f},{p[k, 1]:.1f})',
                  f'placed {d:.1f} m past the window edge ({size:.0f} m): off the world, no ground under it (S1, S2, W8 do not judge it)',
                  key='off:' + row[2])
        for src, ks in sorted(fl.items(), key=lambda kv: -len(kv[1])):
            d = max(max(-p[k, 0], -p[k, 1], p[k, 0] - size, p[k, 1] - size) for k in ks)
            r.add('finding', src, f'({p[ks[0], 0]:.0f},{p[ks[0], 1]:.0f})',
                  f'{len(ks):,} placed flora past the window edge (up to {d:.0f} m): drawn off the world', key='off:' + src)
        r.cov['eligible'] += len(p); r.cov['judged'] += len(p)
        by = {}
        for k in np.nonzero(off)[0]:
            by[W.rows[k][1]] = by.get(W.rows[k][1], 0) + 1
        r.notes.append(f'{int(off.sum())} instances off the world, by source: ' + ', '.join(f'{a} {n}' for a, n in sorted(by.items(), key=lambda kv: -kv[1])[:8]))
    return r


def c3(M, scene, W, tol=0.05):
    """Packs against native_props: every prefab root a settlement pack places (mesh, marker or group) is a peace-variant row of
    native_props (c, cs) of the same prefab and owner within tol m, and back. Tile packs and scene.xscene are not in the table."""
    r = Result('C3', f'the packs against native_props (prefab roots, {tol * 100:.0f} cm)')
    p = os.path.join(M, f'native_props_{scene}.tsv')
    if not os.path.exists(p):
        r.cant(f'native_props_{scene}.tsv', '-', 'no native_props table')
        r.notes.append('no native_props table')
        return r
    table = {}
    variants = {}
    for l in open(p, encoding='utf-8'):
        f = l.rstrip(NL).split(TAB)
        if len(f) < 17 or f[0] != 'prefab':
            continue
        variants[f[16]] = variants.get(f[16], 0) + 1
        if f[16] not in ('c', 'cs'):
            continue
        table.setdefault((f[15], f[1]), []).append((float(f[2]), float(f[3])))
    packs = {}
    seen = set()
    for k, row in enumerate(W.rows):
        if row[1] == 'scene.xscene' or row[1].startswith('tile_') or is_copy(row) or row[2].count('/') != 2 or row[2] in seen:
            continue
        seen.add(row[2])
        packs.setdefault((owner_of(row), row[5]), []).append((float(W.M[k][0, 3]), float(W.M[k][1, 3])))
    decals = 0
    for m in W.markers:
        if m[5] == 'scene.xscene' or m[5].startswith(('tile_', 'farshell:')) or m[6].count('/') != 2 or m[6] in seen:
            continue
        if m[0] == 'decal':               # road_part and other decals: native_props lists props, not decals (an explained class)
            decals += 1
            seen.add(m[6])
            continue
        seen.add(m[6])
        packs.setdefault((m[7] or m[5], m[1]), []).append((float(m[2]), float(m[3])))
    only_t, only_p = [], []
    for key in sorted(set(table) | set(packs)):
        a = np.array(table.get(key, []), np.float64).reshape(-1, 2)
        b = np.array(packs.get(key, []), np.float64).reshape(-1, 2)
        if len(a) and len(b):
            d = np.hypot(a[:, None, 0] - b[None, :, 0], a[:, None, 1] - b[None, :, 1]) if len(a) * len(b) < 4e6 else None
            if d is None:
                ma = np.ones(len(a), bool); mb = np.ones(len(b), bool)
            else:
                ma = d.min(1) <= tol; mb = d.min(0) <= tol
        else:
            ma = np.zeros(len(a), bool); mb = np.zeros(len(b), bool)
        only_t += [(key, a[i]) for i in np.nonzero(~ma)[0]]
        only_p += [(key, b[i]) for i in np.nonzero(~mb)[0]]
    n_t = sum(len(v) for v in table.values()); n_p = sum(len(v) for v in packs.values())
    r.cov['eligible'] = r.cov['judged'] = n_t + n_p
    by = {}
    for key, pt in only_t:
        by.setdefault(('table only', key[0]), []).append((key[1], pt))
    for key, pt in only_p:
        by.setdefault(('pack only', key[0]), []).append((key[1], pt))
    for (what, sid), ks in sorted(by.items(), key=lambda kv: -len(kv[1])):
        names = {}
        for n_, _ in ks:
            names[n_] = names.get(n_, 0) + 1
        top = ', '.join(f'{k} {v}' for k, v in sorted(names.items(), key=lambda kv: (-kv[1], kv[0]))[:3])
        r.add('finding', sid, f'e.g. ({ks[0][1][0]:.0f},{ks[0][1][1]:.0f})', f'{len(ks)} prefab roots {what}: {top}', key=f'{what}:{sid}')
    r.cov['exempt'] += decals
    r.notes.append(f'native_props peace rows {n_t} (variants in the table: {variants}), pack roots {n_p} (+ {decals} decal roots, an explained '
                   f'class); table only {len(only_t)}, pack only {len(only_p)}')
    return r


# ---------------------------------------------------------------------------------------------------------------- S1 S2 W8

WINDOW = [None]   # the world's size (m): instances past it are C7's (off the world), not judged here
JUDGE_SRC = [None]   # rules --judge-src: S1, S2 and W8 judge only the instances whose src starts with this (M7: 'spawn:')


OWNERS = [None]        # rules --owners (M5's wi pass): S1 / S2 / W8 judge only these owners' pieces (None: every piece)


def judged_instances(W, kinds=('native_building', 'ours')):
    """(index, class) of the instances S1 / S2 / W8 judge: whole native buildings and every piece the builder placed (not far shells),
    inside the world (past its edge they are C7's). kinds=('siege',): every piece of the siege layer instead (class 'ours': the
    builder placed it), judged on its own (rules S1s, S2s, W8s)."""
    out = []
    size = WINDOW[0]
    if kinds == ('siege',):
        for k in range(len(W.rows)):
            if k >= getattr(W, 'n_base', len(W.rows)):
                break                                     # the flora rows come last: none is siege
            row = W.rows[k]
            if row[1].startswith('siege:') and (not size or (0 <= W.M[k][0, 3] <= size and 0 <= W.M[k][1, 3] <= size)):
                out.append((k, 'ours'))
        return out
    owners = OWNERS[0]
    only = JUDGE_SRC[0]
    for k, row in enumerate(W.rows):
        src, kind, name = row[1], row[4], row[5]
        if owners is not None and row[3] not in owners and not (src == 'scene.xscene' and kind in owners):
            continue                                      # (M5, wi pass on a plan: only the settlements, tiles and planned scene groups it changed)
        if only and not src.startswith(only):
            continue                                      # (M7, --judge-src: only that layer)
        if size and not (0 <= W.M[k][0, 3] <= size and 0 <= W.M[k][1, 3] <= size):
            continue                                      # off the world: no ground to judge it on; C7 lists it by name
        if src == 'scene.xscene':
            if 'cwe_far' in kind:
                continue
            out.append((k, 'ours'))
        elif src == 'custom_assets':
            if kind == 'ours_asset':                  # (its moving parts hang on anchors by design: not judged on the ground)
                out.append((k, 'ours'))
        elif src.startswith('spawn:'):                # props game code makes (spawned.py, M7): the mod placed them
            if kind == 'spawned':                     # (a spawned_part is a child of another prop, a post's board: not on the ground)
                out.append((k, 'ours'))
        elif whole_building(name) and not is_copy(row):
            out.append((k, 'native_building'))
    return out


BASE_BAND = 0.5        # the base ring: vertices within 0.5 m of the mesh's own lowest level (its frame's up axis), or a fifth of
BASE_SHARE = 0.2       # its height when that is less (a 0.6 m sack's 0.5 m band was most of it: its upper vertices read as gaps)
BASE_MAX = 300         # base points probed per instance at most
def ours_lying(row):
    """A piece of ours (scene groups, our assets, props game code makes) is judged lying on its side by its lowest points in the world
    (base_points lying): native pieces keep their model's base, as their own scenes' baselines measure it (vc12: native wooden
    platforms stood on edge under tents moved 19 rows when it applied to every piece)."""
    return row[1].startswith(('spawn:', 'scene.xscene', 'custom_assets'))


BASE_TILT = 0.7071     # an up axis further than 45 degrees from the world's: the piece lies on its side (base_points)


def base_points(T, Mk, lying=False):
    """The world points of a mesh's base ring: its vertices within BASE_BAND m (or BASE_SHARE of its height, if less) (world units along the piece's up axis) of its own
    lowest level, one per 0.25 m cell, at most BASE_MAX. A house's wall bottoms and foundation skirt, a stilt's feet, a tent's hem:
    what stands on the ground in the model. (Most buildings have no floor: a probe from below inside the walls meets the roof.)"""
    L = T.reshape(-1, 3).astype(np.float64)
    up = Mk[:, 2]
    sz = float(np.linalg.norm(up)) or 1.0
    if lying and abs(float(up[2])) < BASE_TILT * sz:
        # (lying: a piece of ours, ours_lying) a piece lying on its side (its up axis over 45 degrees from the world's): its model's lowest level is an end standing
        # upright, so the base is its lowest points in the world (coordinator 11-30: a bd_barrel_heap_b's barrels lie on their
        # sides; the top one's end ring hung over the gap between the two under it, '0% of the base on a piece')
        Vw = L @ Mk[:, :3].T + Mk[:, 3]
        wz = Vw[:, 2]
        band = min(BASE_BAND, max(0.02, BASE_SHARE * float(wz.max() - wz.min())))
        V = Vw[wz <= wz.min() + band]
    else:
        lz = L[:, 2] * sz                               # local height, in metres
        band = min(BASE_BAND, max(0.02, BASE_SHARE * float(lz.max() - lz.min())))
        B = L[lz <= lz.min() + band]
        V = B @ Mk[:, :3].T + Mk[:, 3]
    key = np.round(V[:, :2] / 0.25).astype(np.int64)
    _, first = np.unique(key[:, 0] * 1000003 + key[:, 1], return_index=True)
    V = V[np.sort(first)]
    if len(V) > BASE_MAX:
        V = V[np.linspace(0, len(V) - 1, BASE_MAX).astype(int)]
    return V


GROUND_FN = {}      # a ground by name for underside (baseline.py: 'native', a native scene's own terrain): box -> Grid


def underside(M, scene, W, lib, idx, ground='fine', threads=4, log=None, passes=6, siege=False):
    """Per instance, its base ring (base_points) against what is under each point: the highest of the ground, the sea drawn over
    lower ground, and any other piece's surface up to the point (a platform, a floor, a wall top: a probe from 60 m under the point
    goes up through every piece, the instance's own included, until it passes the point). Returns per instance: points, the share
    of them over S1_GAP up (share), the gaps (min, median, 75th percentile, max), the lowest gap to the ground or water alone
    (ground_min), the share resting on a piece (rest). ground: 'fine', 'coarse' or a tuple of both (a dict per ground; traced once)."""
    import tracer
    gl = (ground,) if isinstance(ground, str) else tuple(ground)
    out = {g: {} for g in gl}
    if not len(idx):
        return out[gl[0]] if isinstance(ground, str) else out
    sea = grounds.sea_level(M, scene)
    P = W.M[:, :2, 3]
    # a settlement's map model (scene:cwe_far, drawn only past STREAM_IN or its far shell, views.py) never stands with a near piece:
    # it holds only its own kind (R-132 asset kits 11-29: a road puddle 30 m off a village's map model "rested" on its lumberjack icon)
    far = np.array([W.rows[k][4] == 'scene:cwe_far' for k in range(len(W.rows))], bool)
    # one prop's own pieces (a prefab's children share their key up to its last '/': 'site/3/0', 'site/3/1'): a piece resting on
    # them as the prefab places them is held by them (coordinator 11-30, a bd_barrel_heap_b's top barrel in the groove of two)
    par = np.array([hash(W.rows[k][2].rsplit('/', 1)[0]) if '/' in W.rows[k][2] else 0 for k in range(len(W.rows))], np.int64)
    tiles = {}
    for k in idx:
        tiles.setdefault((int(P[k, 0] // 1000), int(P[k, 1] // 1000)), []).append(k)
    for (tx, ty), ks in sorted(tiles.items()):
        box = (tx * 1000 - 80, ty * 1000 - 80, tx * 1000 + 1080, ty * 1000 + 1080)
        sel = np.nonzero((P[:, 0] >= box[0]) & (P[:, 0] <= box[2]) & (P[:, 1] >= box[1]) & (P[:, 1] <= box[3]))[0]
        # canopy let-through: flora (a crown over a hut is no support; a hut never stands on a trunk) and far-shell copies stay out
        sel = sel[[not is_copy(W.rows[k]) or (siege and W.rows[k][1].startswith('siege:')) for k in sel]]
        # (siege=True: the siege layer stands on the peace pieces and on itself: both are in the probe scene)
        pts, own = [], []
        for k in ks:
            meta, meshes = W.shapes[int(W.shape[k])]
            T = lib.shape(meta, list(meshes) if meshes else None)
            if not len(T):
                continue
            V = base_points(T, W.M[k], lying=ours_lying(W.rows[k]))
            pts.append(V); own.append(np.full(len(V), k))
        if not pts:
            continue
        V = np.concatenate(pts); O = np.concatenate(own)
        N = len(V)
        R = np.zeros((N, 6), np.float32)
        R[:, 0], R[:, 1], R[:, 2], R[:, 5] = V[:, 0], V[:, 1], V[:, 2] - 60.0, 1.0
        os.makedirs(tracer.WORK, exist_ok=True)
        sp = os.path.join(tracer.WORK, f'probe_{os.getpid()}.bin')
        tracer.write_scene(sp, lib, W, sel, None, [], None)          # no ground, no sea: the probes start under it
        sup = np.full(N, -np.inf)                 # the highest other piece's surface up to the point
        supid = np.full(N, -1, np.int64)          # and which piece it is (the support chain)
        sib = np.full(N, -np.inf)                 # the highest surface of the same prop's other pieces under the point (any depth)
        sibid = np.full(N, -1, np.int64)
        live = np.arange(N); z = R[:, 2].astype(np.float64).copy()
        lines = []
        sess = tracer.Session(sp, threads)
        for _ in range(passes):
            if not len(live):
                break
            Rp = R[live].copy(); Rp[:, 2] = z[live]
            kind, ident, t, n_, line = sess.trace(Rp, far=80.0)
            lines.append(line)
            hz = z[live] + t
            go = (kind == 3) & (hz <= V[live, 2] + 0.05)                # still under (or at) the point: count it, go on through
            # a piece's surface just over the point (up to S1_EMBED): the foot is sunk into what it stands on (a house's skirt in
            # its platform): that piece holds it too (28 Nov: S1 called such houses floating, measuring past the platform)
            other = ((go | ((kind == 3) & (hz <= V[live, 2] + S1_EMBED))) & (ident != O[live]))
            other &= far[np.clip(ident, 0, len(far) - 1)] == far[O[live]]
            li = live[other]
            better = hz[other] > sup[li]
            sup[li[better]] = hz[other][better]
            supid[li[better]] = ident[other][better]
            ic = np.clip(ident, 0, len(par) - 1)
            sm = go & (ident != O[live]) & (ident >= 0) & (par[ic] == par[O[live]]) & (par[O[live]] != 0)
            ls = live[sm]
            bs = hz[sm] > sib[ls]
            sib[ls[bs]] = hz[sm][bs]
            sibid[ls[bs]] = ident[sm][bs]
            z[live[go]] = hz[go] + 1e-3
            live = live[go]
        sess.close()
        os.remove(sp)
        if log:
            log(f'  S1 base points tile ({tx},{ty}): {len(ks)} instances, {N:,} points, {len(lines)} passes: {lines[0]}')
        for gname in gl:
            G = GROUND_FN[gname](box) if gname in GROUND_FN else (grounds.fine(M, scene, box) if gname == 'fine' else grounds.coarse(M, scene).crop(*box))
            g = G.at(V[:, 0], V[:, 1]) if G is not None else np.full(N, np.nan)
            g = np.where(g < sea, sea, g)                 # the sea drawn over lower ground carries what stands in it
            onp = sup > g - 0.05                          # a piece's surface above the ground under the point
            surf = np.where(onp, sup, g)
            gap_all = V[:, 2] - surf
            gg_all = V[:, 2] - g
            for k in np.unique(O):
                m = O == k
                gap = gap_all[m]; ok = ~np.isnan(gap)
                gg = gg_all[m]; okk = ~np.isnan(gg)
                rest = onp[m] & (gap <= S1_GAP)
                on = {}
                for sk in supid[m][rest]:
                    on[int(sk)] = on.get(int(sk), 0) + 1
                over = ok & (gap > S1_GAP)
                sb = over & (V[m, 2] - sib[m] <= S1_FAIL)          # over the gap, its own prop's piece within 1 m under it
                son = {}
                for sk in sibid[m][sb | (rest & (sibid[m] >= 0))]:
                    son[int(sk)] = son.get(int(sk), 0) + 1
                q = (lambda f: float(f(gap[ok])) if ok.any() else float('nan'))
                out[gname][int(k)] = dict(cells=int(m.sum()), under=int(ok.sum()), held=int((onp[m] & ok).sum()), nog=int((~ok).sum()),
                                          share=float((gap[ok] > S1_GAP).sum() / max(1, ok.sum())),
                                          gap_min=q(np.min), gap_p25=q(lambda a: np.percentile(a, 25)), gap_med=q(np.median),
                                          gap_p75=q(lambda a: np.percentile(a, 75)), gap_max=q(np.max),
                                          low=float(V[m, 2].min()),
                                          ground_min=float(gg[okk].min()) if okk.any() else float('nan'),
                                          rest=float(rest.sum() / max(1, ok.sum())),
                                          ground_rest=int((~onp[m] & ok & (gap <= S1_GAP)).sum()), on=on,
                                          sib=float(sb.sum() / max(1, over.sum())) if over.any() else 0.0, sib_on=son)
    return out[gl[0]] if isinstance(ground, str) else out


def s1_bad(u, cls):
    """(bad, severity) of one base-ring record: more than S1_SHARE of the base over S1_GAP above what is under it (ground, water or a
    piece) is a finding; with its 75th-percentile gap over S1_FAIL m, a fail. The same for native pieces and ours (M2 adds the native
    piece's own scene as its baseline)."""
    bad = u['share'] > S1_SHARE
    return bad, ('fail' if bad and u['gap_p75'] > S1_FAIL else 'finding')


BASELINE_WORSE = 0.3   # a native piece floating as authored: a finding only once 0.3 m worse than in its own scene (75th percentile)
CHAIN_DEPTH = 3     # support pieces measured this many levels down (a house on a platform on a wall on the ground)
S1_HOLD = 1.0 - S1_SHARE


def extend_supports(M, scene, W, lib, UU, grounds_, threads=4, log=None, siege=False, depth=CHAIN_DEPTH):
    """The support chain (plan 8.1 S1): every piece a judged piece rests on gets its own base ring measured, and the pieces those
    rest on, CHAIN_DEPTH levels down. UU: {ground: {instance: record}} from underside(..., grounds_); filled in place."""
    for _ in range(depth):
        need = set()
        for g in grounds_:
            for u in UU[g].values():
                need |= {k for k in u.get('on', {}) if k >= 0 and k not in UU[g]}
        if not need:
            return
        more = underside(M, scene, W, lib, sorted(need), tuple(grounds_), threads, log, siege=siege)
        for g in grounds_:
            UU[g].update(more[g])
            for k in need - set(more[g]):
                UU[g][k] = None                       # no mesh or no base: an unknown support counts as held


def chain_held(U):
    """{instance: held} by the support chain: a piece is held when its base is seated (s1_bad false) and at least S1_HOLD of
    its base rests on the ground, the water, or pieces that are themselves held (an unmeasured support counts as held). Found
    from the ground up, so two pieces holding only each other are not held."""
    held = {}
    meas = {k: u for k, u in U.items() if u is not None and u['under'] and u['nog'] < u['under']}
    seated = {k for k, u in meas.items() if not s1_bad(u, '')[0]}
    for k in U:
        if U[k] is None:
            held[k] = True
    changed = True
    while changed:
        changed = False
        for k in seated:
            if held.get(k):
                continue
            u = meas[k]
            w = u.get('ground_rest', 0) + sum(n for p, n in u.get('on', {}).items() if held.get(p) or p not in U)
            if w >= S1_HOLD * max(1, u['under']):
                held[k] = True
                changed = True
    for k in meas:
        held.setdefault(k, False)
    return held


def s1(M, scene, W, lib, ground='fine', idx=None, threads=4, log=None, U=None, base=None):
    r = Result('S1' + ('c' if ground == 'coarse' else ''), f'floating: the base ring over the {ground} ground, water or a piece under it')
    J = judged_instances(W) if idx is None else idx
    r.cov['eligible'] = len(J)
    if U is None:
        U = underside(M, scene, W, lib, [k for k, _ in J], ground, threads, log)
    G = grounds.fine(M, scene) if ground == 'fine' else grounds.coarse(M, scene)
    sea = grounds.sea_level(M, scene)
    raised = census_instances(M, scene, W)
    held = chain_held(U)
    judged = {k for k, _ in J}
    for k, cls in J:
        if kinds.label('water_kind', W.rows[k][5]) == 'bridge':
            r.exempt('water_kind:bridge')     # a bridge hangs over its river or gorge between its ends by design (W12 judges it)
            continue
        if ground == 'coarse' and kinds.label('coarse_skip', W.rows[k][5]):
            r.exempt('coarse_skip:' + kinds.label('coarse_skip', W.rows[k][5]))   # (gone from view before the coarse ground is drawn)
            continue
        u = U.get(k)
        if (u is not None and u['under'] and u['nog'] == u['under'] and WINDOW[0]
                and min(W.M[k][0, 3], W.M[k][1, 3], WINDOW[0] - W.M[k][0, 3], WINDOW[0] - W.M[k][1, 3]) < 2.0):
            r.exempt('window_edge')           # on the window's very edge: its base is past the grid (C7 lists the world's edge)
            continue
        if u is None or u['under'] == 0 or u['nog'] == u['under']:
            row = W.rows[k]
            r.cant(f"{row[5]} ({owner_of(row)})", f'({W.M[k][0, 3]:.0f},{W.M[k][1, 3]:.0f})',
                   'no mesh in the library' if u is None else ('no base points' if u['under'] == 0 else f'no {ground} ground under its base'), key=row[2])
            continue
        r.cov['judged'] += 1
        row = W.rows[k]
        x, y, z = W.M[k][:, 3]
        bad, sev = s1_bad(u, cls)
        seated, authored = not bad, False
        so = [p for p in u.get('sib_on', {}) if p != k]
        if bad and (1.0 - u['share']) + u['share'] * u.get('sib', 0.0) >= S1_HOLD and so and all(held.get(p, True) and not (U.get(p) and s1_bad(U[p], '')[0]) for p in so):
            # resting on its own prop's other pieces as the prefab places them (a barrel in the groove of two under it: its lowest
            # line is over the gap, its sides on theirs), and those pieces are seated themselves
            r.explain(f"{row[5]} ({owner_of(row)})", f'({x:.0f},{y:.0f},{z:.1f})',
                      f"rests on its own prop's pieces ({', '.join(sorted({W.rows[p][5] for p in so})[:3])}): {u['share']:.0%} of its base over "
                      f"{S1_GAP:g} m, {u['sib']:.0%} of that within {S1_FAIL:g} m over them: {(1.0 - u['share']) + u['share'] * u['sib']:.0%} held", key=row[2])
            bad, authored = False, True
        b = base.match(W, k, owner_of(row)) if (base is not None and (cls == 'native_building' or getattr(base, 'siege', False))) else None
        if b is not None:
            r.cov.setdefault('baseline', 0)
            r.cov['baseline'] += 1
            if bad and b['share'] > S1_SHARE and u['gap_p75'] - b['gap_p75'] <= BASELINE_WORSE:
                r.explain(f"{row[5]} ({owner_of(row)})", f'({x:.0f},{y:.0f},{z:.1f})',
                          f"as authored: {u['share']:.0%} of its base over {S1_GAP:g} m (75th percentile {u['gap_p75']:.1f} m); in its own scene "
                          f"{b['share']:.0%} ({b['gap_p75']:.1f} m)", key=row[2])
                bad, authored = False, True
            elif bad and b['share'] > S1_SHARE:
                sev = 'fail' if u['gap_p75'] - b['gap_p75'] > S1_FAIL else 'finding'
        if not bad and not authored and cls == 'native_building':
            gp = float(G.at(np.array([x]), np.array([y]))[0]) if G is not None else float('nan')
            lift = z - max(gp, sea) if gp == gp else float('nan')
            if lift > S1_FAIL:                  # its pivot stands over 1 m up, yet its base is seated: say why
                if k in raised:
                    r.explain(f"{row[5]} ({owner_of(row)})", f'({x:.0f},{y:.0f},{z:.1f})',
                              f"pivot {lift:.1f} m up; stands on raised ground (float_native_ground: raised {raised[k]:.1f} m); base median {u['gap_med']:.1f} m", key=row[2])
                else:
                    r.explain(f"{row[5]} ({owner_of(row)})", f'({x:.0f},{y:.0f},{z:.1f})',
                              f"pivot {lift:.1f} m up; its foundation reaches the ground: base median {u['gap_med']:.1f} m, "
                              f"{1 - u['share']:.0%} of the base within {S1_GAP:g} m", key=row[2])
        if seated and not held.get(k, True):
            fl = [p for p in u.get('on', {}) if p in U and not held.get(p, True)]
            names = ', '.join(sorted({f"{W.rows[p][5]} ({owner_of(W.rows[p])})" for p in fl})[:3])
            worst = max((U[p]['gap_p75'] for p in fl if U.get(p) and s1_bad(U[p], '')[0]), default=0.0)
            r.add('fail' if worst > S1_FAIL else 'finding', f"{row[5]} ({owner_of(row)})", f'({x:.0f},{y:.0f},{z:.1f})',
                  f"seated on a piece that is not held to the ground: {names}"
                  f"{f'; it floats {worst:.1f} m (75th percentile)' if worst else ''}", key='chain:' + row[2], k=k, m=worst)
        if bad:
            r.add(sev, f"{row[5]} ({owner_of(row)})", f'({x:.0f},{y:.0f},{z:.1f})',
                  f"{u['share']:.0%} of its base over {S1_GAP:g} m up: gaps median {u['gap_med']:.1f}, 75th percentile {u['gap_p75']:.1f}, max {u['gap_max']:.1f} m; "
                  f"lowest {u['ground_min']:.1f} m over the ground or water; {u['rest']:.0%} of the base on a piece; {u['under']} base points", key=row[2],
                  k=k, m=u['gap_p75'] - (b['gap_p75'] if b is not None else 0.0))
    lst = set()
    for k in judged:
        u = U.get(k)
        for p in (u.get('on', {}) if u else {}):
            if p in judged or p in lst or not U.get(p):
                continue
            if s1_bad(U[p], '')[0]:
                lst.add(p)
                row = W.rows[p]
                up = U[p]
                r.add('fail' if up['gap_p75'] > S1_FAIL else 'finding', f"{row[5]} ({owner_of(row)})",
                      f'({W.M[p][0, 3]:.0f},{W.M[p][1, 3]:.0f},{W.M[p][2, 3]:.1f})',
                      f"a support that floats: {up['share']:.0%} of its base over {S1_GAP:g} m up (75th percentile {up['gap_p75']:.1f} m), "
                      f"under {W.rows[k][5]} ({owner_of(W.rows[k])})", key='support:' + row[2], k=p, m=up['gap_p75'])
    if lst:
        r.notes.append(f'{len(lst)} support pieces (not judged themselves) float under a judged piece')
    return r, U


def s2_depth(u, b, building, reach=0.0):
    """(what, metres, as authored, its own reach) a piece's base ring is buried past its limit, or None: S2_BASE_DEEP / S2_FOOT_DEEP
    for a whole building, S2_PROP_DEEP for a piece of ours, beyond what it is made to have in the ground: its own scene's (b, a native
    baseline row) when matched, else its reach (how far its mesh hangs under its own origin: a foundation, a post; the piece stood
    with its origin on the ground has its base that deep). u: its underside record."""
    if u is None or not u.get('under') or u.get('nog', 0) >= u['under'] or u.get('gap_med') != u.get('gap_med'):
        return None
    reach = max(0.0, float(reach))
    base = -u['gap_med']
    if not building:
        return ('its base', base, None, reach) if base - reach > S2_PROP_DEEP else None
    foot = -u.get('gap_p25', u['gap_med'])
    b_base = max(0.0, -b['gap_med']) if b else reach
    b_foot = max(0.0, -(b['gap_p25'] if b.get('gap_p25') is not None else b['gap_med'])) if b else reach
    if base - b_base > S2_BASE_DEEP:
        return ('its base', base, b_base if b else None, reach)
    if foot - b_foot > S2_FOOT_DEEP:
        return ('a wall foot', foot, b_foot if b else None, reach)
    return None


def s2(M, scene, W, lib, ground='fine', idx=None, siege=False, U=None, base=None):
    """S2 buried. U (S1's underside on this ground, {instance: record}): the depth rules too (s2_depth); base: the native baselines."""
    r = Result('S2', f"buried: share of the mesh under the {ground} ground, a building's base or wall foot by depth; doors and spawn spots 0.3 m under")
    J = judged_instances(W) if idx is None else idx
    r.cov['eligible'] = len(J)
    G = grounds.fine(M, scene) if ground == 'fine' else grounds.coarse(M, scene)
    for k, cls in J:
        if ground == 'coarse' and kinds.label('coarse_skip', W.rows[k][5]):
            r.exempt('coarse_skip:' + kinds.label('coarse_skip', W.rows[k][5]))   # (gone from view before the coarse ground is drawn)
            continue
        if U is not None and not siege:
            row = W.rows[k]
            building = whole_building(row[5])
            d = None
            if (building or cls == 'ours') and U.get(k) is not None:
                b = base.match(W, k, owner_of(row)) if (base is not None and cls == 'native_building') else None
                meta_, meshes_ = W.shapes[int(W.shape[k])]
                T_ = lib.shape(meta_, list(meshes_) if meshes_ else None)
                reach = float(W.M[k][2, 3] - (T_.reshape(-1, 3) @ W.M[k][:, :3].T + W.M[k][:, 3])[:, 2].min()) if len(T_) else 0.0
                d = s2_depth(U.get(k), b, building, reach)
            if d is not None:
                x_, y_, z_ = W.M[k][:, 3]
                r.cov['judged'] += 1
                r.cov['depth'] = r.cov.get('depth', 0) + 1
                r.add('fail' if building else 'finding', f"{row[5]} ({owner_of(row)})", f'({x_:.0f},{y_:.0f},{z_:.1f})',
                      f"{d[0]} {d[1]:.1f} m under the ground" + (f' (in its own scene {d[2]:.1f} m)' if d[2] is not None else f' (its own reach under its origin {d[3]:.1f} m)')
                      + f"; base median {-U[k]['gap_med']:.1f} m, deepest quarter {-U[k].get('gap_p25', U[k]['gap_med']):.1f} m under",
                      key='depth:' + row[2], k=k, m=d[1] - (d[2] if d[2] is not None else d[3]))
                continue                              # (one finding a piece: its depth)
        meta, meshes = W.shapes[int(W.shape[k])]
        T = lib.shape(meta, list(meshes) if meshes else None)
        if not len(T):
            r.cant(f"{W.rows[k][5]} ({owner_of(W.rows[k])})", '-', f'{meta}: no mesh in the library', key=W.rows[k][2])
            continue
        V = T.reshape(-1, 3)
        if len(V) > 3000:
            V = V[::len(V) // 3000]
        V = V @ W.M[k][:, :3].T + W.M[k][:, 3]
        g = G.at(V[:, 0], V[:, 1])
        ok = ~np.isnan(g)
        if not ok.any():
            r.cant(f"{W.rows[k][5]} ({owner_of(W.rows[k])})", f'({V[:, 0].mean():.0f},{V[:, 1].mean():.0f})', f'no {ground} ground under any vertex', key=W.rows[k][2])
            continue
        r.cov['judged'] += 1
        share = float((V[ok, 2] < g[ok] - 0.05).mean())
        if cls == 'ours' and share > S2_OURS:
            row = W.rows[k]
            d75 = float(np.percentile((g[ok] - V[ok, 2]).clip(0), 75))
            bed = s2_bedded(row[5], W.M[k], G, V)
            if d75 < S2_SHARE_FLOOR:
                r.explain(f"{row[5]} ({owner_of(row)})", f'({V[:, 0].mean():.0f},{V[:, 1].mean():.0f})', f'{share:.0%} of it under the '
                          f'ground, its deepest quarter only {d75:.2f} m in (under {S2_SHARE_FLOOR:g} m: set into the ground, D137)', key=row[2])
            elif (si := s2_set_in(row[5], W.M[k], G)) is not None and si <= S2_SET_IN_TOL:
                r.explain(f"{row[5]} ({owner_of(row)})", f'({V[:, 0].mean():.0f},{V[:, 1].mean():.0f})', f'{share:.0%} of it under the '
                          f'ground, its origin {si:.2f} m under: a small rock set in as its rock pile sets it (D150)', key=row[2])
            elif bed is not None and bed[1] <= bed[0] + S2_BED_TOL:
                r.explain(f"{row[5]} ({owner_of(row)})", f'({V[:, 0].mean():.0f},{V[:, 1].mean():.0f})', f'{share:.0%} of it under the '
                          f'ground, bedded {bed[1]:.2f} m under its footprint\'s mean ground as designed ({bed[0]:.2f} m, '
                          f'+{S2_BED_TOL:g}: land_growth_build LIE_SINK, D137 C)', key=row[2])
            else:
                r.add('finding', f"{row[5]} ({owner_of(row)})", f'({V[:, 0].mean():.0f},{V[:, 1].mean():.0f})', f'{share:.0%} of it under the ground',
                      key=row[2], k=k, m=d75)
        elif cls == 'native_building' and share > 0.75:
            row = W.rows[k]
            r.add('finding', f"{row[5]} ({owner_of(row)})", f'({V[:, 0].mean():.0f},{V[:, 1].mean():.0f})',
                  f'{share:.0%} of it under the ground (native: M2 compares with its own scene)', key=row[2],
                  k=k, m=float(np.percentile((g[ok] - V[ok, 2]).clip(0), 75)))
    # doors, spawn spots and use points (USE_POINT)
    for m in W.markers:
        name = m[1]
        if not USE_POINT.search(name) or m[5].startswith('farshell:') or m[5].startswith('siege:') != siege:
            continue                                  # (the siege layer's doors and spots are S2s', the peace world's S2's)
        if OWNERS[0] is not None and m[7] not in OWNERS[0]:
            continue                                  # (M5, --owners: only the changed settlements' markers)
        x, y, z = float(m[2]), float(m[3]), float(m[4])
        r.cov['eligible'] += 1
        g = float(G.at(np.array([x]), np.array([y]))[0])
        if g != g:
            r.cant(f'{name} ({m[7] or m[5]})', f'({x:.1f},{y:.1f})', f'no {ground} ground under the marker (off the world?)', key=m[6])
            continue
        r.cov['judged'] += 1
        if z < g - S2_DOOR:
            r.add('fail' if (z < g - S2_MARK_FAIL and ground == 'fine') else 'finding', f'{name} ({m[7] or m[5]})', f'({x:.0f},{y:.0f},{z:.1f})',
                  f'{g - z:.1f} m under the ground', key=m[6])
    return r


_UNDERSIDE = {}


def s1_underside(a, b, W, lib, grounds_):
    """(J, UU, BL): the judged instances, their base rings on grounds_ with the support chain, and the native baselines; made once a
    run for S1 and S2."""
    key = (id(W), tuple(grounds_), bool(b.no_baseline))
    if key not in _UNDERSIDE:
        J = judged_instances(W)
        UU = underside(a.module, a.world, W, lib, [k for k, _ in J], tuple(grounds_), b.threads, print)
        extend_supports(a.module, a.world, W, lib, UU, grounds_, b.threads, print)
        import baseline
        _UNDERSIDE[key] = (J, UU, None if b.no_baseline else baseline.Baselines(a.module, a.world))
    return _UNDERSIDE[key]


def w8_judge(lo, lv, gs):
    """D134: (under, wet) for a piece whose lowest point is lo, the water level lv and the ground gs under its footprint: under, m
    its lowest point lies under the water; wet, the share of the footprint where the water stands W8_WET_DEPTH over the ground.
    The piece is in water when under > W8_UNDER and wet >= W8_WET."""
    gs = np.asarray(gs, dtype=float)
    gs = gs[gs == gs]
    wet = float((gs < lv - W8_WET_DEPTH).mean()) if len(gs) else 0.0
    return lv - lo, wet


def w8_tree_wet(lv, g):
    """D134: a tree's foot is in water only where the water stands over the ground at its foot (W8_WET_DEPTH)."""
    return lv > g + W8_WET_DEPTH


def w8_as_authored(wet, depth, nat_wet, nat_depth):
    """D134 B2: True when a native building's water in our world is its own scene's: wet share within W8_NATIVE_SHARE of the
    scene's, and our deepest water over its footprint no deeper than the scene's (W8_NATIVE_DEPTH). No scene data: False."""
    if nat_wet is None or nat_depth is None:
        return False
    return wet <= nat_wet + W8_NATIVE_SHARE + 1e-9 and depth <= nat_depth + W8_NATIVE_DEPTH


def w8_native(M, world, sid):
    """(world -> native frame, the native scene's ground, its water level) for settlement sid, cached; None when unknown."""
    key = (M, world, sid)
    if key not in _W8_NATIVE:
        out = None
        try:
            import baseline
            if (M, world) not in _W8_NATIVE:
                _W8_NATIVE[(M, world)] = dict(baseline.settlements(M, world))
            sc = _W8_NATIVE[(M, world)].get(sid)
            if sc:
                gm, sd = baseline.scene_dir(sc)
                F = baseline.root_frame(M, world, sid)
                if sd is not None and F is not None:
                    G = baseline.native_ground(sd)
                    if G is not None:
                        out = (np.linalg.inv(F), G, grounds.sea_level(gm, sc, default=None))
        except (OSError, ValueError, AttributeError):
            out = None
        _W8_NATIVE[key] = out
    return _W8_NATIVE[key]


def w8_native_wet(nat, FX, FY, lv):
    """(wet share, deepest water) of the footprint points (world FX, FY) in the building's own scene, or (None, None)."""
    if nat is None or nat[2] is None:
        return None, None
    Fi, G, wl = nat
    P = np.stack([FX, FY, np.full(len(FX), lv), np.ones(len(FX))]) 
    Q = Fi @ P
    gn = G.at(Q[0], Q[1])
    gn = gn[gn == gn]
    if not len(gn):
        return None, None
    return float((gn < wl - W8_WET_DEPTH).mean()), float(max(0.0, wl - gn.min()))


def w8_field(M, scene):
    """The water field's reader: the plan's where it wrote one (grounds._over), else M's; None when there is none."""
    import water_field as wf
    name = f'water_field_{scene}.bin'
    p = os.path.join(grounds._over(M, name), name)
    return wf.Reader(open(p, 'rb').read()) if os.path.exists(p) else None


def w8(M, scene, W, lib, idx=None, S=None, rd=None):
    """Pieces standing in water: a building, door or prop whose lowest point is over 0.2 m under the water drawn there (the sea
    wherever the ground is lower, but not over a DRY cell with the dry draw on (D140), the water field's level). Water kinds are
    exempt by WATER_KIND. S: the settings (None: the profile and wi --settings); rd: the field's reader (None: w8_field)."""
    import water_field as wf
    r = Result('W8', 'pieces standing in water (0.2 m)')
    sea = grounds.sea_level(M, scene)
    rd = w8_field(M, scene) if rd is None else rd
    dry_draw = w8_dry_draw(S)
    r.notes.append(f"sea over the field's DRY cells: {'not drawn (water_dry_draw and shader_hooks_shared on)' if dry_draw else 'drawn'}")
    G = grounds.fine(M, scene)
    C = grounds.coarse(M, scene)
    J = judged_instances(W) if idx is None else idx
    for k, cls in J:
        row = W.rows[k]
        r.cov['eligible'] += 1
        lab = kinds.label('water_kind', row[5])
        if lab:
            r.exempt('water_kind:' + lab)
            continue
        meta, meshes = W.shapes[int(W.shape[k])]
        T = lib.shape(meta, list(meshes) if meshes else None, coarse=True)
        if not len(T):
            r.cant(f"{row[5]} ({owner_of(row)})", '-', f'{meta}: no mesh in the library', key=row[2])
            continue
        V = T.reshape(-1, 3) @ W.M[k][:, :3].T + W.M[k][:, 3]
        lo = float(V[:, 2].min())
        x, y = float(V[:, 0].mean()), float(V[:, 1].mean())
        g = float(G.at(np.array([x]), np.array([y]))[0])
        if g != g:
            g = float(C.at(np.array([x]), np.array([y]))[0])
        if g != g:
            r.cant(f"{row[5]} ({owner_of(row)})", f'({x:.0f},{y:.0f})', 'no ground under it', key=row[2])
            continue
        r.cov['judged'] += 1
        cls_, l_ = rd.at_scene(x, y) if rd is not None else (None, None)
        lv = w8_sea(g, sea, cls_, dry_draw)
        if l_ is not None and l_ > -1e5:
            lv = max(lv, l_)
        if lo >= lv - W8_UNDER:
            if dry_draw and cls_ == wf.DRY and g < sea and lo < sea - W8_UNDER:
                r.explain(f"{row[5]} ({owner_of(row)})", f'({x:.0f},{y:.0f})', f'its lowest point {sea - lo:.1f} m under the sea '
                          f'({sea:.1f} m), on a DRY cell of the water field: the dry draw shows no sea there (D140)', key=row[2])
            continue
        u_ = np.linspace(0.1, 0.9, W8_GRID)
        x0, x1, y0, y1 = float(V[:, 0].min()), float(V[:, 0].max()), float(V[:, 1].min()), float(V[:, 1].max())
        FX, FY = np.meshgrid(x0 + (x1 - x0) * u_, y0 + (y1 - y0) * u_)
        gs = G.at(FX.ravel(), FY.ravel())
        gs = np.where(gs == gs, gs, C.at(FX.ravel(), FY.ravel()))
        under, wet = w8_judge(lo, lv, gs)
        if wet < W8_WET:
            r.explain(f"{row[5]} ({owner_of(row)})", f'({x:.0f},{y:.0f})', f'its lowest point {under:.1f} m under the water '
                      f'({lv:.1f} m), but the water stands over the ground on only {wet:.0%} of its footprint: under the ground (D134)',
                      key=row[2])
            continue
        if cls == 'native_building':
            gw = gs[gs == gs]
            depth = float(max(0.0, lv - gw.min())) if len(gw) else 0.0
            nw, nd = w8_native_wet(w8_native(M, scene, owner_of(row)), FX.ravel(), FY.ravel(), lv)
            if w8_as_authored(wet, depth, nw, nd):
                r.explain(f"{row[5]} ({owner_of(row)})", f'({x:.0f},{y:.0f})', f'in water as its own scene has it (D134): wet '
                          f'{wet:.0%} of its footprint, its scene {nw:.0%}; water {depth:.2f} m deep, its scene {nd:.2f} m', key=row[2])
                continue
        r.add('finding' if lo > lv - 1.0 else 'fail', f"{row[5]} ({owner_of(row)})", f'({x:.0f},{y:.0f})',
              f'its lowest point {under:.1f} m under the water ({lv:.1f} m), water over the ground on {wet:.0%} of its footprint',
              key=row[2], k=k, m=under, w=wet)
    return r


W8_TREE_FAIL = 1.0


def w8_trees(M, scene, W, S=None, rd=None):
    """W8, trees (plan 8: "any placed tree" standing in water): each placed tree record's foot (its frame's origin) against the water
    drawn there: the sea where the ground is lower (not over a DRY cell with the dry draw on: D140), the water field's level. Under
    it at all: a finding; over 1 m under: a fail."""
    r = Result('W8t', 'placed trees standing in water')
    sea = grounds.sea_level(M, scene)
    rd = w8_field(M, scene) if rd is None else rd
    dry_draw = w8_dry_draw(S)
    G = grounds.fine(M, scene)
    ks = [k for k in range(len(W.rows)) if W.rows[k][4] == 'flora_tree']
    if not ks:
        return r
    ks = np.array(ks)
    P = W.M[ks][:, :, 3]
    g = G.at(P[:, 0], P[:, 1])
    lv = np.where(g < sea, sea, -1e9)
    if rd is not None:
        for j, (x, y) in enumerate(P[:, :2]):
            cls_, l_ = rd.at_scene(float(x), float(y))
            lv[j] = w8_sea(float(g[j]), sea, cls_, dry_draw) if g[j] == g[j] else lv[j]
            if l_ is not None and l_ > -1e5:
                lv[j] = max(lv[j], l_)
    r.cov['eligible'] = r.cov['judged'] = len(ks)
    under = lv - P[:, 2]
    under = np.where(np.array([w8_tree_wet(float(a_), float(b_)) for a_, b_ in zip(lv, g)]), under, 0.0)   # D134: water over its ground
    for j in np.nonzero(under > 0)[0]:
        row = W.rows[int(ks[j])]
        r.add('fail' if under[j] > W8_TREE_FAIL else 'finding', f'{row[5]} ({row[1]})', f'({P[j, 0]:.0f},{P[j, 1]:.0f})',
              f'its foot {under[j]:.2f} m under the water ({lv[j]:.1f} m)', key=row[2])
    r.notes.append(f'{len(ks):,} trees: {int((under > 0).sum())} with their foot in water, {int((under > 0.2).sum())} over 0.2 m, '
                   f'{int((under > W8_TREE_FAIL).sum())} over {W8_TREE_FAIL:g} m')
    return r


W9_MAX_WILD = 200          # the oddity gate's B5 (checks/flora_fine_water.py): wild texels placing flora over fine water


def w9_node(h, fine, sea, fm, town, land_sea=None):
    """One node's W9 numbers: texels the painter called land (coarse h >= sea - 1) whose fine ground is drawn under the sea and that
    place flora (small or trees, flora maps over 0.5); split wild / settlement. land_sea: the painter's sea (ground_stats' w['sea'],
    the surface + 0.3), default sea. Returns dict(wet, wild, wild_tree, town, town_tree)."""
    land = h >= (sea if land_sea is None else land_sea) - 1.0
    wetf = land & (fine < sea)
    sm, tr = (fm['small'] > 0.5) & wetf, (fm['tree'] > 0.5) & wetf
    anyf = sm | tr
    return dict(wet=int(wetf.sum()), wild=int((anyf & ~town).sum()), wild_tree=int((tr & ~town).sum()),
                town=int((anyf & town).sum()), town_tree=int((tr & town).sum()), mask=anyf & ~town)


def w9(M, scene):
    """W9, scattered trees in water (plan 8): the engine scatters the paint layers' flora; where the painter's coarse ground called
    a texel land but the fine ground the game draws is under the sea, its flora stands in water. Per fine node with wild texels: a
    finding (where, how many, of them trees); the world's wild total over W9_MAX_WILD: a fail (the oddity gate's B5, the same count)."""
    import ground_stats as gs
    r = Result('W9', 'scattered flora over water the game draws (paint layers vs the fine ground)')
    w = gs.read_world(M, scene)
    sea = grounds.sea_level(M, scene)
    layers = w['layers']
    fk = gs.flora_kinds(w['modules'])
    fl = [L['flora'] for L in layers]
    vecs = [gs.mesh_vector(gs.layer_meshes(L['xml']), fk, gs.DECOR) for L in layers]
    fd = os.path.join(M, f'terrain_fine_{scene}')
    meta = dict(l.split(' ', 1) for l in open(os.path.join(fd, 'meta.txt'), encoding='utf-8').read().splitlines() if ' ' in l)
    FV, FMIN, FMAX = int(meta['V']), float(meta['hmin']), float(meta['hmax'])
    towns = []
    for l in open(grounds.mpath(M, f'native_settlements_{scene}.tsv'), encoding='utf-8'):
        t = l.rstrip(NL).split(TAB)
        try:
            towns.append((float(t[2]), float(t[3]), float(t[6]) if len(t) > 6 else 130.0))
        except (ValueError, IndexError):
            pass
    T = np.array(towns) if towns else np.zeros((0, 3))
    ox, oy = grounds.window_origin(M, scene)
    tot = dict(wild=0, wild_tree=0, town=0, town_tree=0)
    for y in range(w['ny']):
        for x in range(w['nx']):
            r.cov['eligible'] += 1
            fp = os.path.join(fd, f'{x}_{y}.u16')
            if not os.path.exists(fp):
                r.cov['exempt'] += 1                  # no fine node: the coarse ground is drawn, the painter's own
                continue
            r.cov['judged'] += 1
            h, A = gs.world_node(w, x, y)
            res = h.shape[0]
            if not (h >= w['sea'] - 1.0).any():
                continue
            fa = np.memmap(fp, dtype='<u2', mode='r', shape=(FV, FV))
            ix = np.round(np.linspace(0, FV - 1, res)).astype(int)
            fine = FMIN + fa[np.ix_(ix, ix)].T.astype(np.float32) / 65535.0 * (FMAX - FMIN)
            if not ((h >= w['sea'] - 1.0) & (fine < sea)).any():
                continue
            V = gs.visibility(fl, A[:len(layers)])
            fm = gs.flora_maps(vecs, gs.placed(layers, A, V))
            step = w['node_size'] / (res - 1)
            xs = w['cx0'] + x * w['node_size'] + np.arange(res) * step
            ys = w['cy0'] + y * w['node_size'] + np.arange(res) * step
            X, Y = np.meshgrid(xs, ys)
            town = np.zeros((res, res), bool)
            for tx, ty, rr in T:
                if abs(tx - xs.mean()) < w['node_size'] / 2 + rr + 150 and abs(ty - ys.mean()) < w['node_size'] / 2 + rr + 150:
                    town |= np.hypot(X - tx, Y - ty) <= rr + 120.0
            q = w9_node(h, fine, sea, fm, town, w['sea'])
            for k_ in tot:
                tot[k_] += q[k_]
            if q['wild']:
                cx, cy = float(X[q['mask']].mean()) - ox, float(Y[q['mask']].mean()) - oy
                r.add('finding', f'fine node {x}_{y}', f'({cx:.0f},{cy:.0f}) scene',
                      f"{q['wild']} wild texels ({step:.2f} m) place flora over water drawn there, {q['wild_tree']} of them trees", key=f'node{x}_{y}')
    if tot['wild'] > W9_MAX_WILD:
        r.add('fail', 'the world', '-', f"{tot['wild']} wild texels over water ({tot['wild_tree']} trees): over {W9_MAX_WILD} (the oddity gate's B5)", key='total')
    r.notes.append(f"wild {tot['wild']} texels ({tot['wild_tree']} trees), settlement {tot['town']} ({tot['town_tree']} trees)")
    return r


# ---------------------------------------------------------------------------------------------------------------- S3

def census_instances(M, scene, W, census=None):
    """{instance index: lift m} for the raised-ground census (float_native_ground_<world>.tsv): each row's building found among the
    instances by owner and kind, the one nearest the ground (the raised one stands on its pad)."""
    G = grounds.fine(M, scene)
    out = {}
    cpath = census or os.path.join(M, f'float_native_ground_{scene}.tsv')
    if not os.path.exists(cpath):
        return out
    for l in open(cpath, encoding='utf-8').read().splitlines()[1:]:
        f = l.split(TAB)
        sid, piece, lift = f[0], f[1], float(f[2])
        best = None
        for k, row in enumerate(W.rows):
            if owner_of(row) == sid and row[5] == piece and k not in out and not is_copy(row):
                x, y, z = W.M[k][:, 3]
                g = float(G.at(np.array([x]), np.array([y]))[0])
                if g == g and (best is None or abs(z - g) < best[0]):
                    best = (abs(z - g), k)
        if best is not None:
            out[best[1]] = lift
    return out


def s3(M, scene, W, census=None, overlay_fine=None, base_fine=None):
    """Earth cones, walls, pits: where the builder raised or cut the ground by over 1 m (an overlay against its base, or a census of
    raised spots: float_native_ground / native_seat), a cell over 45 deg not covered by a rock piece within 3 m is a finding, over 60
    deg fails; a cut over 3 m is a pit."""
    r = Result('S3', 'raised or cut ground: steep cells not rock, pits')
    G = grounds.fine(M, scene)
    rocks = np.array([W.M[k][:2, 3] for k in range(len(W.rows)) if not is_copy(W.rows[k]) and re.search(r'rock|cliff|crag|boulder|stone', W.shapes[int(W.shape[k])][0], re.I)])
    spots = []
    cpath = census or os.path.join(M, f'float_native_ground_{scene}.tsv')
    if os.path.exists(cpath):
        for l in open(cpath, encoding='utf-8').read().splitlines()[1:]:
            f = l.split(TAB)
            spots.append((f[0], f[1], float(f[2])))
    # the census's rows carry the settlement's scene frame: find each building among the instances by owner and kind
    for sid, piece, lift in spots:
        r.cov['eligible'] += 1
        ks = [k for k, row in enumerate(W.rows) if owner_of(row) == sid and row[5] == piece and not is_copy(row)]
        if not ks:
            r.cant(f'{piece} ({sid})', '-', 'the census row names no instance')
            continue
        # the instance nearest its lift: the one standing on the highest pad (the raised one)
        best = None
        for k in ks:
            x, y, z = W.M[k][:, 3]
            g = float(G.at(np.array([x]), np.array([y]))[0])
            if g == g and (best is None or abs((z - g)) < best[0]):
                best = (abs(z - g), k, x, y)
        if best is None:
            r.cant(f'{piece} ({sid})', '-', 'no fine ground under any of its instances')
            continue
        r.cov['judged'] += 1
        _, k, x, y = best
        R = 9.0 + lift / math.tan(math.radians(32)) + 8.0
        xs = np.arange(x - R, x + R, G.step); X, Y = np.meshgrid(xs, np.arange(y - R, y + R, G.step))
        h = G.at(X, Y)
        gy, gx = np.gradient(h, G.step)
        sl = np.degrees(np.arctan(np.hypot(gx, gy)))
        inside = np.hypot(X - x, Y - y) <= R
        steep = inside & (sl > S3_FIND)
        if len(rocks) and steep.any():
            near = rocks[np.hypot(rocks[:, 0] - x, rocks[:, 1] - y) <= R + 3.0]
            if len(near):
                pts = np.stack([X[steep], Y[steep]], -1)
                d = np.min(np.hypot(pts[:, None, 0] - near[None, :, 0], pts[:, None, 1] - near[None, :, 1]), axis=1)
                cov = np.zeros(steep.shape, bool); cov[steep] = d < 3.0
                steep &= ~cov
        n45, n60 = int(steep.sum()), int((steep & (sl > S3_FAIL)).sum())
        if n45:
            r.add('fail' if n60 else 'finding', f'{piece} ({sid})', f'({x:.0f},{y:.0f})',
                  f'raised {lift:.1f} m: {n45 * G.step ** 2:.0f} m2 over {S3_FIND:g} deg not rock, {n60 * G.step ** 2:.0f} m2 over {S3_FAIL:g}, '
                  f'steepest {np.nanmax(sl[inside]):.0f} deg', key=f'{sid}/{piece}/{x:.0f},{y:.0f}')
    return r


# ---------------------------------------------------------------------------------------------------------------- W1 W2

def ribbons(M, scene):
    out = []
    p = os.path.join(M, f'water_ribbons_{scene}.tsv')
    for l in (open(p, encoding='utf-8') if os.path.exists(p) else ()):
        if l.startswith('#') or not l.strip():
            continue
        f = l.rstrip(NL).split(TAB)
        z = [float(v) for v in f[14:19]] if len(f) >= 19 else None
        out.append(dict(reach=int(f[0]), line=int(f[1]), k=int(f[2]), x=float(f[3]), y=float(f[4]), W=float(f[5]), fall=int(f[10]), z=z))
    return out


def w1(M, scene):
    r = Result('W1', 'creased or tilted river sections (the 5 heights)')
    S = ribbons(M, scene)
    for i, s in enumerate(S):
        r.cov['eligible'] += 1
        if s['z'] is None:
            r.cant(f"reach {s['reach']} section {s['k']}", f"({s['x']:.0f},{s['y']:.0f})", 'the ribbon row has no 5 heights')
            continue
        nxt = S[i + 1] if i + 1 < len(S) and S[i + 1]['reach'] == s['reach'] else None
        prev = S[i - 1] if i and S[i - 1]['reach'] == s['reach'] else None
        if s['fall'] or (prev is not None and prev['fall']):
            r.cov['exempt'] += 1             # a fall's head or foot: W2
            if max(s['z']) - min(s['z']) > W1_FAIL:
                r.notes.append(f"reach {s['reach']} section {s['k']} at a fall: spread {max(s['z']) - min(s['z']):.2f} m (W2's)")
            continue
        r.cov['judged'] += 1
        spread = max(s['z']) - min(s['z'])
        if spread > W1_FIND:
            r.add('fail' if spread > W1_FAIL else 'finding', f"reach {s['reach']} section {s['k']}", f"({s['x']:.0f},{s['y']:.0f})",
                  f"its 5 heights spread {spread * 100:.0f} cm ({' '.join(f'{v:.2f}' for v in s['z'])})", key=f"{s['reach']}/{s['k']}")
    return r


def w2(M, scene):
    r = Result('W2', 'steps, rises, a fall with no drop')
    S = ribbons(M, scene)
    for a, b in zip(S, S[1:]):
        if a['reach'] != b['reach']:
            continue
        r.cov['eligible'] += 1
        r.cov['judged'] += 1
        d = a['W'] - b['W']
        place = f"({b['x']:.0f},{b['y']:.0f})"
        obj = f"reach {a['reach']} sections {a['k']}-{b['k']}"
        if d < -W2_RISE:
            r.add('fail', obj, place, f'the level rises {-d * 100:.0f} cm downstream', key=f"rise/{a['reach']}/{a['k']}")
        if not a['fall'] and d > W2_STEP:
            r.add('fail', obj, place, f'a {d:.2f} m drop with no fall flag', key=f"step/{a['reach']}/{a['k']}")
        if a['fall'] and d < W2_FALL:
            r.add('finding', obj, place, f'a fall flag on a {d:.2f} m drop (under {W2_FALL:g} m)', key=f"fall/{a['reach']}/{a['k']}")
    return r


# ---------------------------------------------------------------------------------------------------------------- C6, run

def set_window(M, scene):
    p = os.path.join(M, f'terrain_fine_{scene}', 'meta.txt')
    if os.path.exists(p):
        meta = dict(l.split(' ', 1) for l in open(p, encoding='utf-8').read().splitlines() if ' ' in l)
        WINDOW[0] = int(meta['nodes']) * float(meta['node_size'])


def c6(results):
    r = Result('C6', 'no rule skips things: could not judge = 0')
    for x in results:
        r.cov['eligible'] += 1
        r.cov['judged'] += 1
        if x.cov['unjudged']:
            r.add('fail', x.rule, '-', f"could not judge {x.cov['unjudged']} of {x.cov['eligible']}", key=x.rule)
    return r


def write(results, path):
    with open(path, 'w', encoding='utf-8', newline='') as f:
        f.write('id\trule\tseverity\tobject\tplace\twhat\tsid\tknown\tsize' + NL)
        for x in results:
            for g in x.findings + x.explained + x.unjudged:
                f.write(TAB.join((g['id'], g['rule'], g['sev'], g['obj'], g['place'], g['text'], g.get('sid', ''), g.get('known', ''),
                                  g.get('size', ''))) + NL)


def sizes(res, W, lib):
    """Each S1 / S2 finding with an instance (k) and metres (m) gets 'size' (m=, h= the mesh's height in the world, b=1 a whole
    building): what findings.visible reads (the gate: old visible floats and burials fail too, relay 11-30, D050)."""
    hcache = {}
    for x in res:
        for g in x.findings:
            k = g.pop('k', None)
            m = g.pop('m', None)
            w = g.pop('w', None)
            if k is None or m is None or m != m:
                continue
            if k not in hcache:
                meta, meshes = W.shapes[int(W.shape[k])]
                T = lib.shape(meta, list(meshes) if meshes else None)
                z = (T.reshape(-1, 3) @ W.M[k][:, :3].T)[:, 2] if len(T) else np.zeros(1)
                hcache[k] = float(z.max() - z.min())
            g['size'] = f"m={float(m):.2f} h={hcache[k]:.1f} b={int(whole_building(W.rows[k][5]))}" + (f' w={float(w):.2f}' if w is not None else '')


def main(a, rest):
    import argparse
    import wi
    ap = argparse.ArgumentParser()
    ap.add_argument('--only', default='C1,C2,C7,C3,C4,C5,W1,W2,W3,W4,W5,W6,W7,W9,W10,W11,W12,R1,R2,R4,S3,S4,S5,S6,S7,S8,S1,S2,S9,W8,O1,C3s,S1s,S2s,W8s,G1,P6,P8')
    ap.add_argument('--ground', default='both')
    ap.add_argument('--out', default=None)
    ap.add_argument('--threads', type=int, default=4)
    ap.add_argument('--ref', default=None, help='the reference world (C4, C5): its census.tsv')
    ap.add_argument('--base', default=None, help='an earlier findings.tsv: new, fixed and kept are printed; any new finding exits 1')
    ap.add_argument('--known', default=None, help='the known-red list (default: known_red.tsv beside this file)')
    ap.add_argument('--no-baseline', action='store_true', help='S1 without the native baseline')
    ap.add_argument('--owners', default=None, help='M5 (wi pass on a plan): S1, S2 and W8 judge only these owners (settlements, tiles), comma-separated')
    ap.add_argument('--spawned', default='', help="M7: the props game code makes (spawned.py layer): '' the base layer, a variant tag "
                    "(e.g. wild_hitch_fence=0), or 'none'")
    ap.add_argument('--set', action='append', default=[], help='M7: a setting over the shipping profile (T2: k=v)')
    ap.add_argument('--rooms', default=None, help='M7: a rooms table in place of the world own (T2; a replay of an older table)')
    ap.add_argument('--judge-src', default=None, help="S1/S2/W8 on the instances whose src starts with this only (e.g. 'spawn:')")
    ap.add_argument('--materials', default=None, help='M6 P1-P4: an as-built terrain_materials.xml (a replay of a world whose module file was rewritten since)')
    b = ap.parse_args(rest)
    OWNERS[0] = set(b.owners.split(',')) if b.owners else None
    want = b.only.split(',')
    W = wi.Loaded(a.world, a.overlay, spawned=None if b.spawned == 'none' else b.spawned)
    JUDGE_SRC[0] = b.judge_src
    import spawned
    lib = kit.Library()
    M = a.overlay or a.module
    set_window(a.module, a.world)
    grounds.OVERLAY[0] = a.overlay            # (a plan's own fine and coarse heights over the module's: grounds._over)
    res, times = [], {}
    grounds_ = ['fine', 'coarse'] if b.ground == 'both' else [b.ground]
    for rule in want:
        t0 = time.time()
        if rule == 'C1':
            import contract
            res.append(contract.c1(a.overlay or a.module, a.world))
        elif rule in ('T1', 'T2'):
            import m7
            if rule == 'T1':
                res.append(m7.t1())
            else:
                S = spawned.settings(overrides=b.set)
                rows = None
                if b.rooms:                           # the older table's rows in place of the world's own for their keys
                    old = m7.room_rows(os.path.dirname(b.rooms), None, S, files=[(b.rooms, False)])
                    keys = {k for k, _r, _s in old}
                    rows = old + [x for x in m7.room_rows(M, a.world, S) if x[0] not in keys]
                res.append(m7.t2_rooms(M, a.world, W, lib, S, rows=rows))
                res.append(m7.t2_pockets(M, a.world, S, rooms=[k for k, _r, _s in rows] if rows is not None else None))
        elif rule == 'C2':
            res.append(c2(W, lib))
        elif rule == 'C7':
            res.append(c7(a.module, a.world, W))
        elif rule == 'C3':
            res.append(c3(a.module, a.world, W))
        elif rule == 'G1':
            import road_gate_rule
            res.append(road_gate_rule.g1(M, a.world))
        elif rule == 'W1':
            res.append(w1(a.module, a.world))
        elif rule == 'W2':
            res.append(w2(a.module, a.world))
        elif rule == 'S3':
            res.append(s3(a.module, a.world, W))
        elif rule == 'S1':
            J, UU, BL = s1_underside(a, b, W, lib, grounds_)
            for g in grounds_:
                x, _ = s1(a.module, a.world, W, lib, g, idx=J, U=UU[g], base=BL)
                if BL is not None:
                    x.notes.append(f"native baseline: {x.cov.get('baseline', 0)} native buildings matched to their own scene"
                                   + (f"; no table for {len(BL.missing)} scenes ({', '.join(sorted(BL.missing)[:5])}): run baseline.py build" if BL.missing else ''))
                res.append(x)
        elif rule == 'S2':
            J, UU, BL = s1_underside(a, b, W, lib, grounds_)      # (the depth rules read S1's base rings: one trace for both)
            for g in grounds_:
                x = s2(a.module, a.world, W, lib, g, idx=J, U=UU[g], base=BL)
                x.rule = 'S2' + ('c' if g == 'coarse' else '')
                for f_ in x.findings:
                    f_['rule'] = x.rule; f_['id'] = x.rule + f_['id'][2:]
                res.append(x)
        elif rule in ('S9', 'S9f'):
            import walls          # (a native wall's outer face on the drawn ground: D129; S9f on the fine heights, the ground the
            #                        terrain ring draws near the player, terrain_ring=1: S5's route A, D130)
            res.append(walls.s9(a.module, a.world, W, lib, ground='coarse' if rule == 'S9' else 'fine'))
        elif rule == 'P6':
            import decals         # (the run-time decal materials: D079)
            res.append(decals.p6(a.module, a.world, os.path.dirname(os.path.dirname(os.path.normpath(a.module))), overrides=b.set))
        elif rule in ('S1s', 'S2s', 'W8s'):
            JS = judged_instances(W, kinds=('siege',))
            if rule == 'S1s':
                US = underside(a.module, a.world, W, lib, [k for k, _ in JS], ('fine',), b.threads, print, siege=True)
                extend_supports(a.module, a.world, W, lib, US, ('fine',), b.threads, print, siege=True)
                import baseline
                BLs = None if b.no_baseline else baseline.Baselines(a.module, a.world, siege=True)
                x, _ = s1(a.module, a.world, W, lib, 'fine', idx=JS, U=US['fine'], base=BLs)
                import siege as siege_
                key_ix = {W.rows[k][2]: k for k, _ in JS}
                gap = siege_.native_ground_gap(a.module, a.world, W, [key_ix[f_['id'].split(':', 1)[1]] for f_ in x.findings if f_['id'].split(':', 1)[1] in key_ix])
                n_g = 0
                for f_ in x.findings:
                    v = gap.get(key_ix.get(f_['id'].split(':', 1)[1], -1))
                    if v is not None and v > 0.5:
                        f_['text'] += f'; the native terrain stands {v:.1f} m over our ground here (its camp was authored on it)'
                        n_g += 1
                x.notes.append(f'{n_g} findings stand where the settlement\'s own terrain is over 0.5 m above ours (the native ground is not carried there)')
                if BLs is not None:
                    x.notes.append(f"siege baseline: {x.cov.get('baseline', 0)} siege pieces matched to their own scene in siege mode"
                                   + (f"; no table for {len(BLs.missing)} scenes: run baseline.py build --siege" if BLs.missing else ''))
            elif rule == 'S2s':
                x = s2(a.module, a.world, W, lib, 'fine', idx=JS, siege=True)
            else:
                x = w8(a.module, a.world, W, lib, idx=JS, S=spawned.settings(overrides=b.set))
            x.rule = rule
            for f_ in x.findings + x.unjudged + x.explained:
                f_['rule'] = rule; f_['id'] = rule + f_['id'][f_['id'].index(':'):]
            x.title = 'siege layer: ' + x.title
            res.append(x)
        elif rule == 'P8':
            import roadkits

            def bbox_(name, lib=lib):
                try:
                    V = lib.shape(name, None, coarse=True).reshape(-1, 3)
                except Exception:
                    return None
                return tuple(V.max(0) - V.min(0)) if len(V) else None
            res.append(roadkits.p8(a.module, a.world, W, bbox=bbox_))
        elif rule in ('S4', 'S5', 'S6', 'S7', 'S8'):
            import geometry
            if rule == 'S4':
                res.append(geometry.s4(W, lib))
            elif rule == 'S5':
                res.append(geometry.s5(a.module, a.world, W))
            elif rule == 'S6':
                res.append(geometry.s6(W, lib))
            elif rule == 'S7':
                res.append(geometry.s7_doubles(W, a.module, a.world))
                res.append(geometry.s7(a.module, a.world))
            else:
                res.append(geometry.s8(a.module, a.world, W))
        elif rule in ('W3', 'W4', 'W5', 'W6', 'W7', 'W10', 'W11', 'W12'):
            import water
            if rule in ('W4', 'W6', 'W7'):
                for g in grounds_:
                    res.append(getattr(water, rule.lower())(a.module, a.world, g))
            elif rule == 'W5':
                res.append(water.w5(a.module, a.world, 'fine'))
            else:
                res.append(getattr(water, rule.lower())(a.module, a.world))
        elif rule in ('R1', 'R2'):
            import road_rules
            res.append(road_rules.r1(a.module, a.world) if rule == 'R1' else road_rules.r2(a.module, a.world, W))
        elif rule == 'C3s':
            import siege
            res.append(siege.c3s(a.module, a.world, W))
        elif rule == 'O1':
            import ours
            res.append(ours.o1(a.overlay or a.module, a.world, W, lib))   # the plan judged on its own fine ground (its yards)
        elif rule == 'W8':
            res.append(w8(a.module, a.world, W, lib, S=spawned.settings(overrides=b.set)))
            res.append(w8_trees(a.module, a.world, W, S=spawned.settings(overrides=b.set)))
        elif rule == 'W9':
            res.append(w9(a.module, a.world))
        elif rule in ('R3', 'R4', 'W9r', 'P1', 'P2', 'P3', 'P4', 'P5'):
            import paint          # M6: paint, cover, materials (one Paint shared by the M6 rules of a run)
            paint.MATERIALS_FILE[0] = b.materials
            res += paint.run(M, a.world, [rule], world=a.world, P=getattr(paint, '_shared', None), W=W)
        elif rule in ('U1', 'U2', 'U3'):
            import sameness       # R-138: the sameness score's pass marks (one measure shared by the three rules of a run)
            if not hasattr(sameness, '_shared'):
                sameness._shared = sameness.judge(sameness.measure(a.module, a.world, a.overlay, W=W))
            res.append(next(x for x in sameness._shared if x.rule == rule))
        elif rule in ('C4', 'C5'):
            import census
            if rule == 'C4':
                res.append(census.c4_shells(W, lib))
            if b.ref:
                now = census.census(W)
                rp = os.path.join(wi.world_dir(b.ref), 'census.tsv')
                ref = census.load(rp) if os.path.exists(rp) else census.census(wi.Loaded(b.ref))
                res.append((census.c4 if rule == 'C4' else census.c5)(now, ref, b.ref))
        times[rule] = time.time() - t0
    res.append(c6(res))
    sizes(res, W, lib)
    for x in res:
        print(x.line())
        for n in x.notes:
            print('     ' + n)
        for g in x.findings[:6]:
            print(f"     {g['sev']:7s} {g['obj']} at {g['place']}: {g['text']}")
    print('times: ' + ', '.join(f'{k} {v:.1f} s' for k, v in times.items()))
    import findings as fz
    allf = [g for x in res for g in x.findings + x.explained + x.unjudged]
    fz.with_ids(allf, a.world)
    known = fz.load_known(b.known) if b.known else fz.load_known()
    expired = fz.mark(allf, known)
    out = b.out or os.path.join(wi.world_dir(a.world, a.overlay), 'findings.tsv')
    write(res, out)
    real = [g for g in allf if g['sev'] in ('finding', 'fail')]
    nf = sum(1 for g in real if g['sev'] == 'fail' and not g.get('known'))
    nk = sum(1 for g in real if g.get('known'))
    print(f'inspector: {len(real)} findings, {sum(1 for g in real if g["sev"] == "fail")} fail ({nk} known red, {nf} fail not known) -> {out}')
    for k in expired:
        print(f"  known-red row EXPIRED {k['until']} ({k['owner']}): {k['rule']} {k['rx'].pattern}: {k['what']}")
    if b.base:
        base_f = fz.read_tsv(b.base)
        fz.with_ids([g for g in base_f if not g.get('sid')], a.world)     # (a file from before stable ids)
        c = fz.compare(base_f, allf)
        print(f"against {b.base}: {len(c['new'])} new, {len(c['fixed'])} fixed, {len(c['kept'])} kept, {len(c['known'])} known")
        for g in c['new'][:20]:
            print(f"  NEW {g['sev']:7s} {g['sid']}: {g['text']}")
        old = fz.old_blocking(c['kept'])
        fz.print_old(c['kept'], old, c['new'])
        code, lines = fz.gate(c['new'], old, expired, buckets=c['buckets'])
    else:
        old = fz.old_blocking([g for g in allf if not g.get('known')])
        fz.print_old([g for g in allf if not g.get('known')], old, [])
        code, lines = fz.gate([], old, expired, nf)
    print('\n'.join(lines))
    return code


def seed_main(a, rest):
    """The seeded smoke test: n judged instances lifted or sunk by 0.25 to 5 m (seeded); S1 must catch every lift of 1 m or more,
    S2 every sink that puts over half of an ours piece (or 75 % of a native one) under; reported per size band."""
    import argparse
    import wi
    ap = argparse.ArgumentParser()
    ap.add_argument('--n', type=int, default=200)
    ap.add_argument('--seed', type=int, default=7)
    ap.add_argument('--threads', type=int, default=4)
    b = ap.parse_args(rest)
    W = wi.Loaded(a.world, a.overlay)
    lib = kit.Library()
    set_window(a.module, a.world)
    rng = np.random.default_rng(b.seed)
    J = judged_instances(W)
    # the clean ones first: S1 on the chosen pieces as built (only seat what is seated now)
    pick = [J[i] for i in rng.choice(len(J), size=min(len(J), b.n * 8), replace=False)]
    U0 = underside(a.module, a.world, W, lib, [k for k, _ in pick], 'fine', b.threads)
    # clean: judged, not flagged, and seated (its base's median within S1_GAP of what is under it: a piece buried 2 m and lifted
    # 1 m still touches, so it is no test of a lift)
    clean = [(k, c) for k, c in pick if k in U0 and U0[k]['under'] and U0[k]['nog'] < U0[k]['under'] and not s1_bad(U0[k], c)[0]
             and abs(U0[k]['gap_med']) <= S1_GAP][:b.n]
    lifts = rng.uniform(0.25, 5.0, len(clean)) * np.where(rng.random(len(clean)) < 0.5, 1, -1)
    M0 = W.M.copy()
    for (k, _), d in zip(clean, lifts):
        W.M[k][2, 3] += d
    U = underside(a.module, a.world, W, lib, [k for k, _ in clean], 'fine', b.threads)
    rows = []
    for (k, c), d in zip(clean, lifts):
        u = U.get(k)
        caught_lift = u is not None and u['under'] > 0 and s1_bad(u, c)[0]
        rows.append((d, c, caught_lift))
        if d >= 1.0 and not caught_lift:
            print(f'  missed: {W.rows[k][5]} ({owner_of(W.rows[k])}) {c} lifted {d:.2f} m: before {U0[k]}, after {u}')
    W.M[:] = M0
    bands = [(0.25, 0.5), (0.5, 1.0), (1.0, 2.0), (2.0, 5.01)]
    ok = True
    print(f'seeded: {len(clean)} clean judged pieces moved (seed {b.seed}); lifts up are S1\'s, sinks are S2\'s (the vertices under the ground)')
    for lo, hi in bands:
        up = [x for x in rows if lo <= x[0] < hi]
        cu = sum(1 for x in up if x[2])
        print(f'  lifted {lo:g}-{hi:g} m: {len(up)} seeded, S1 caught {cu}')
        if lo >= 1.0 and cu < len(up):
            ok = False
    sinks = [(k, c, d) for (k, c), d in zip(clean, lifts) if d < 0]
    for (k, c), d in zip(clean, lifts):
        if d < 0:
            W.M[k][2, 3] += d
    S2r = s2(a.module, a.world, W, lib, 'fine', idx=[(k, c) for k, c, d in sinks])
    W.M[:] = M0
    hit = {g['id'].split(':', 1)[1] for g in S2r.findings}
    for lo, hi in bands:
        sk = [(k, c, d) for k, c, d in sinks if lo <= -d < hi]
        print(f'  sunk {lo:g}-{hi:g} m: {len(sk)} seeded, S2 caught {sum(1 for k, c, d in sk if W.rows[k][2] in hit)} (S2 counts a piece only once over half / 75 % of it is under)')
    print('seeded: PASS (every lift of 1 m or more caught)' if ok else 'seeded: FAIL (a lift of 1 m or more missed)')
    return 0 if ok else 1
