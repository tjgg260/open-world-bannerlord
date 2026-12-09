"""The native baseline (R-132 M2; plan 8.1): S1 run on TaleWorlds' own settlement scenes as authored, so a native piece in our
world is judged against itself in its own scene (a torch on a wall, a house on a house, a shed on stilts: as authored).

  python -I baseline.py build <module> <world> [--only town_V1,castle_B1] [--threads 4]   (a no-game slot: about 15-25 min)

For each settlement of the world (native_settlements: id, ..., col 8 its native scene) it resolves the native scene (kit.World on
the module that holds SceneObj/<scene>, at the settlement's own wall level, civilian mode), reads the scene's own terrain
(terrain.bin, node order settled from the data: build_native_scene.node_order) and water level, and measures every whole
building's base ring there (rules.underside, the same probe as the world's S1). One table per (scene, level):
C:\\Users\\tjgg2\\cwe_inspect\\baseline\\<scene>__<level>.tsv (name, x, y, z in the native scene; share, gap_med, gap_p75, under).

In the world, rules.s1 maps each native building to its native frame (the inverse of its pack's root frame, from
StreamPacks/<world>/<id>.pack) and finds its row by name within BASE_XY m. A piece that is as bad natively and not worse by
BASE_WORSE m (75th percentile) is explained ('as authored'), not a finding; worse by BASE_WORSE is a finding, by S1_FAIL a fail."""
import os
import re
import sys
import time
import xml.etree.ElementTree as ET

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, '..'))
import grounds  # noqa: E402
import kit  # noqa: E402

NL, TAB = chr(10), chr(9)
NLB = bytes([10])
DIR = os.path.join(kit.CACHE, 'baseline')
MODULES = ('SandBox', 'SandBoxCore', 'Native', 'CustomBattle', 'NavalDLC', 'StoryMode', 'BirthAndDeath')
BASE_XY, BASE_WORSE = 0.10, 0.3


def scene_dir(scene):
    for m in MODULES:
        d = os.path.join(kit.GAME, m, 'SceneObj', scene)
        if os.path.isdir(d):
            return os.path.join(kit.GAME, m), d
    return None, None


mpath = grounds.mpath   # (D147: the plan's own settlement files where it wrote them)


def settlements(M, world):
    """[(id, native scene)] from native_settlements (col 8)."""
    out = []
    p = mpath(M, f'native_settlements_{world}.tsv')
    for l in (open(p, encoding='utf-8') if os.path.exists(p) else ()):
        f = l.rstrip(NL).split(TAB)
        if len(f) > 8 and f[8]:
            out.append((f[0], f[8]))
    return out


def wall_levels(M, world):
    out = {}
    p = mpath(M, f'native_wall_levels_{world}.tsv')
    for l in (open(p, encoding='utf-8') if os.path.exists(p) else ()):
        f = l.rstrip(NL).split(TAB)
        if len(f) >= 2:
            out[f[0]] = f[1]
    return out


def native_ground(sd):
    """A native scene's own terrain as a grounds.Grid in its scene frame (vertex (0, 0) at the origin)."""
    import build_native_scene as bns
    import terrain_bin as tb
    xs = open(os.path.join(sd, 'scene.xscene'), encoding='utf-8').read()
    t = re.search(r'<terrain [^>]*>', xs)
    if t is None:
        return None
    t = t.group(0)
    g = lambda k: re.search(k + r'="([-\d.]+)"', t).group(1)
    nx, ny, ns = int(g('node_dimension_x')), int(g('node_dimension_y')), float(g('node_size'))
    hmin, hmax = float(g('min_height')), float(g('max_height'))
    d = tb.read(os.path.join(sd, 'terrain.bin'), nx * ny)
    _, order, transposed = bns.node_order(d, nx, ny)
    index = (lambda x, y: y * nx + x) if order == 'row-major' else (lambda x, y: x * ny + y)
    nodes = {}
    for y in range(ny):
        for x in range(nx):
            h = np.array(tb.node_pngs(d['chunks']['HGHT']['nodes'][index(x, y)]), np.float32) / 65535 * (hmax - hmin) + hmin
            nodes[(x, y)] = h.T if transposed else h
    v = max(h.shape[0] for h in nodes.values())
    from PIL import Image
    per = v - 1
    H = np.zeros((ny * per + 1, nx * per + 1), np.float32)
    for (x, y), h in nodes.items():
        if h.shape[0] != v:
            h = np.array(Image.fromarray(h).resize((v, v), Image.BILINEAR))
        H[y * per:y * per + v, x * per:x * per + v] = h
    return grounds.Grid(H, 0.0, 0.0, ns / per, 'native')


class NativeWorld:
    """wi.Loaded's shape for a native scene resolved by kit (rows, M, shape, shapes, markers, ledger, n_base)."""
    def __init__(self, w):
        shapes = sorted({(i['shape'][0], i['shape'][1] or ()) for i in w.inst})
        sid = {s: k for k, s in enumerate(shapes)}
        self.shapes = [(m, tuple(ms) or None) for m, ms in shapes]
        self.shape = np.array([sid[(i['shape'][0], i['shape'][1] or ())] for i in w.inst], np.int32)
        self.M = np.array([i['M'][:3, :] for i in w.inst], np.float64).reshape(-1, 3, 4)
        self.rows = [(str(k), i['src'], i['key'], i['owner'], i['kind'], i['name']) for k, i in enumerate(w.inst)]
        self.markers = []
        self.ledger = dict(rows=[], unresolved={}, skipped={})
        self.n_base = len(self.rows)


def table_path(scene, level, siege=False):
    return os.path.join(DIR, f'{scene}__{level}' + ('__siege' if siege else '') + '.tsv')


def build_one(scene, level, lib, threads=4, log=print, siege=False):
    """Measure one native scene at one wall level; write its table. Returns (rows, seconds) or None when the scene is missing."""
    import rules
    t0 = time.time()
    M, sd = scene_dir(scene)
    if sd is None:
        return None
    w = kit.World(M, scene)
    w.levels[''] = level
    if siege:
        w.mode = 'siege'      # the scene as besieged: its siege-mode entities in, its civilian-only ones out
    w.resolve(log=None, scene_xscene=True, siege=False)
    added, missing = lib.extract(w.metas(), log=None)
    W = NativeWorld(w)
    G = native_ground(sd)
    if G is None:
        return None
    rules.GROUND_FN['native'] = lambda box, G=G: G.crop(*box)
    J = [(k, 'native_building') for k, row in enumerate(W.rows) if siege or rules.whole_building(row[5])]   # siege: every piece
    U = rules.underside(M, scene, W, lib, [k for k, _ in J], ('native',), threads, None)['native']
    os.makedirs(DIR, exist_ok=True)
    rows = []
    with open(table_path(scene, level, siege), 'w', encoding='utf-8', newline='') as f:
        f.write('# name\tx\ty\tz\tshare\tgap_med\tgap_p75\tunder\tgap_p25' + NL)   # (gap_p25: S2's wall foot, R-132 11-29)
        for k, _ in J:
            u = U.get(k)
            if u is None or not u['under']:
                continue
            x, y, z = W.M[k][:, 3]
            rows.append((W.rows[k][5], x, y, z, u['share'], u['gap_med'], u['gap_p75'], u['under']))
            f.write(f"{W.rows[k][5]}\t{x:.3f}\t{y:.3f}\t{z:.3f}\t{u['share']:.3f}\t{u['gap_med']:.3f}\t{u['gap_p75']:.3f}\t{u['under']}"
                    f"\t{u['gap_p25']:.3f}{NL}")
    if log:
        log(f'baseline {scene} ({level}{", siege" if siege else ""}): {len(J)} pieces, {len(rows)} measured, {sum(1 for r in rows if r[4] > rules.S1_SHARE)} '
            f'not seated as authored; {time.time() - t0:.0f} s')
    return rows, time.time() - t0


def load(scene, level, siege=False):
    p = table_path(scene, level, siege)
    out = []
    for l in (open(p, encoding='utf-8') if os.path.exists(p) else ()):
        if l.startswith('#'):
            continue
        f = l.rstrip(NL).split(TAB)
        out.append(dict(name=f[0], x=float(f[1]), y=float(f[2]), z=float(f[3]), share=float(f[4]), gap_med=float(f[5]),
                        gap_p75=float(f[6]), under=int(f[7]), gap_p25=float(f[8]) if len(f) > 8 else None))
    return out


def root_frame(M, world, sid):
    """The pack's root frame for settlement sid (4 x 4: native scene -> world), from its first piece's root entity."""
    p = mpath(M, os.path.join('StreamPacks', world, sid + '.pack'))
    if not os.path.exists(p):
        return None
    data = open(p, 'rb').read(1 << 20)
    i = data.index(NLB) + 1
    j = data.index(NLB, i)
    nb = int(data[i:j])
    r = ET.fromstring(data[j + 1:j + 1 + nb])
    e = r.find('entities').find('game_entity')
    return kit.frame(e.find('transform'))


class Baselines:
    """The world's settlements' baselines, looked up per instance: match(W, k) -> the native row or None."""
    def __init__(self, M, world, siege=False):
        self.M, self.world, self.siege = M, world, siege
        self.scene = dict(settlements(M, world))
        self.level = wall_levels(M, world)
        self.cache, self.inv = {}, {}
        self.missing = set()

    def rows(self, sid):
        if sid not in self.cache:
            sc = self.scene.get(sid)
            rows = load(sc, self.level.get(sid, 'level_3'), self.siege) if sc else []
            if sc and not rows:
                self.missing.add(sc)
            by = {}
            for b in rows:
                by.setdefault(b['name'], []).append(b)
            self.cache[sid] = by
            F = root_frame(self.M, self.world, sid)
            self.inv[sid] = np.linalg.inv(F) if F is not None else None
        return self.cache[sid]

    def match(self, W, k, sid):
        by = self.rows(sid)
        Fi = self.inv.get(sid)
        if not by or Fi is None:
            return None
        p = Fi @ np.append(W.M[k][:, 3], 1.0)
        best = None
        for b in by.get(W.rows[k][5], ()):
            d = float(np.hypot(b['x'] - p[0], b['y'] - p[1]))
            if d <= BASE_XY and (best is None or d < best[0]):
                best = (d, b)
        return best[1] if best else None


def ground_check(M, world, sid, scene, n=400):
    """The native terrain carried into the world through the pack's root frame, against the world's fine ground, at n points
    within half the settlement's radius: (median |difference|, 90th percentile) in metres. The builder brings each settlement's
    own ground, so a wrong node order or orientation shows as metres, a right one as centimetres to the builder's own seating."""
    _, sd = scene_dir(scene)
    F = root_frame(M, world, sid)
    if sd is None or F is None:
        return None
    G = native_ground(sd)
    c = next(((float(f[2]), float(f[3]), float(f[6])) for f in (l.rstrip(NL).split(TAB) for l in open(mpath(M, f'native_settlements_{world}.tsv'), encoding='utf-8'))
              if f[0] == sid), None)
    if G is None or c is None:
        return None
    rng = np.random.default_rng(1)
    a, r = rng.uniform(0, 2 * np.pi, n), np.sqrt(rng.uniform(0, 1, n)) * c[2] * 0.5
    X, Y = c[0] + r * np.cos(a), c[1] + r * np.sin(a)
    Gw = grounds.fine(M, world, (X.min() - 5, Y.min() - 5, X.max() + 5, Y.max() + 5))
    gw = Gw.at(X, Y)
    Fi = np.linalg.inv(F)
    P = (Fi @ np.stack([X, Y, np.zeros(n), np.ones(n)]))
    gn = G.at(P[0], P[1]) + F[2, 3]
    d = np.abs(gw - gn)
    d = d[~np.isnan(d)]
    return (float(np.median(d)), float(np.percentile(d, 90))) if len(d) else None


def main():
    import argparse
    ap = argparse.ArgumentParser()
    ap.add_argument('cmd')
    ap.add_argument('module')
    ap.add_argument('world')
    ap.add_argument('--only', default='')
    ap.add_argument('--threads', type=int, default=4)
    ap.add_argument('--siege', action='store_true', help='the settlements with a siege layer, their scenes in siege mode (S1s)')
    a = ap.parse_args()
    lib = kit.Library()
    lv = wall_levels(a.module, a.world)
    done = set()
    only = set(a.only.split(',')) if a.only else None
    t0 = time.time()
    for sid, sc in settlements(a.module, a.world):
        if only and sid not in only:
            continue
        if a.siege and not os.path.exists(os.path.join(a.module, 'SiegeLayers', a.world, sid + '.pack')):
            continue
        key = (sc, lv.get(sid, 'level_3'))
        if key in done:
            continue
        done.add(key)
        r = build_one(sc, key[1], lib, a.threads, siege=a.siege)
        if r is None:
            print(f'baseline {sc}: no native scene or no terrain')
            continue
        if a.siege:
            continue
        gc = ground_check(a.module, a.world, sid, sc)
        print(f'  ground check {sid} ({sc}): ' + (f'native terrain against the world fine ground: median {gc[0]:.2f} m, 90th {gc[1]:.2f} m' if gc else 'not possible'))
    print(f'baseline: {len(done)} scene levels in {time.time() - t0:.0f} s -> {DIR}')


if __name__ == '__main__':
    main()
