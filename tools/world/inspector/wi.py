"""The world inspector's command (R-132, roadmap/WORLD_PREVIEW_PLAN.md). Offline only; reads a built world (a module folder), or a
proposal (--overlay: a folder whose files shadow the module's).

  python -I wi.py kit   <module> <world> [--overlay DIR]        resolve, extend the mesh library, save the instance table + ledger
  python -I wi.py rules <module> <world> [--overlay DIR] [--only C2,S1,...] [--known known.tsv]
  python -I wi.py view  <module> <world> --cam eye|orbit|plan|section ... --out PNG   (views.py)
  python -I wi.py seed  <module> <world> [--n 200]              seeded lifts and sinks: what S1 / S2 catch
  python -I wi.py stages|plan|ab|pass|passcheck ...            M5, inspect before the build (prebuild.py)
  python -I wi.py sameness <module> <world> [--overlay DIR] [--base FILE]   R-138, the sameness score (sameness.py)

The kit's tables go to C:\\Users\\tjgg2\\cwe_inspect\\worlds\\<world>[_<overlay name>-<8 hex of its path>]\\."""
import hashlib
import json
import os
import sys
import time

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import kit  # noqa: E402

NL = chr(10)


def overlay_tag(overlay):
    """'<overlay folder's name>-<8 hex of its full path>': every plan's overlay folder is named after its module
    (CalradiaWorldEngineHybrid), so by the name alone each plan's kit overwrote the last one's tables and two lanes gating plans at
    once judged each other's (R-132 12-01). The path's hash keeps each plan's tables apart."""
    p = os.path.abspath(os.path.normpath(overlay))
    return os.path.basename(p) + '-' + hashlib.sha1(os.path.normcase(p).encode('utf-8')).hexdigest()[:8]


def world_dir(world, overlay=None):
    d = os.path.join(kit.CACHE, 'worlds', world + ('_' + overlay_tag(overlay) if overlay else ''))
    os.makedirs(d, exist_ok=True)
    return d


def save_world(w, d):
    shapes = sorted({(i['shape'][0], i['shape'][1] or ()) for i in w.inst})
    sid = {s: k for k, s in enumerate(shapes)}
    n = len(w.inst)
    np.savez_compressed(os.path.join(d, 'instances.npz'),
                        shape=np.array([sid[(i['shape'][0], i['shape'][1] or ())] for i in w.inst], np.int32),
                        M=np.array([i['M'][:3, :].reshape(12) for i in w.inst], np.float32).reshape(n, 12))
    with open(os.path.join(d, 'instances.tsv'), 'w', encoding='utf-8', newline='') as f:
        f.write('#\tsrc\tkey\towner\tkind\tname' + NL)
        for k, i in enumerate(w.inst):
            f.write(f"{k}\t{i['src']}\t{i['key']}\t{i['owner']}\t{i['kind']}\t{i['name']}{NL}")
    json.dump([[m, list(ms)] for m, ms in shapes], open(os.path.join(d, 'shapes.json'), 'w', encoding='utf-8'))
    with open(os.path.join(d, 'markers.tsv'), 'w', encoding='utf-8', newline='') as f:
        f.write('kind\tname\tx\ty\tz\tsrc\tkey\towner' + NL)
        for m in w.markers:
            f.write(f"{m['kind']}\t{m['name']}\t{m['pos'][0]:.2f}\t{m['pos'][1]:.2f}\t{m['pos'][2]:.2f}\t{m['src']}\t{m['key']}\t{m['owner']}{NL}")
    led = w.ledger
    json.dump(dict(rows=[[f, k, n_] for (f, k), n_ in sorted(led.rows.items())], unresolved=led.unresolved, skipped=led.skipped),
              open(os.path.join(d, 'ledger.json'), 'w', encoding='utf-8'), indent=1)


class Rows:
    """The provenance rows (#, src, key, owner, kind, name): the pack and scene rows as read, then the flora's made on demand from
    its arrays (about 0.9 M in a season: no list of lists for them)."""

    def __init__(self, base, F=None, names=None):
        self.base, self.F, self.names = base, F, names or {}
        self.nb = len(base)
        self.n = self.nb + (len(F['shape']) if F is not None else 0)

    def __len__(self):
        return self.n

    def flora_row(self, i):
        F, nm = self.F, self.names
        k = i - self.nb
        reg = nm['regions'][int(F['region'][k])]
        part = ('n', 's', 't')[int(F['part'][k])]
        kind = 'flora_tree' if F['tree'][k] else 'flora'
        return (str(i), 'flora:' + reg, f"{nm['cells'][int(F['cell'][k])]}/{part}/{int(F['j'][k])}", '', kind, nm['meta'][int(F['shape'][k])])

    def __getitem__(self, i):
        if isinstance(i, slice):
            return [self[j] for j in range(*i.indices(self.n))]
        if i < 0:
            i += self.n
        return self.base[i] if i < self.nb else self.flora_row(i)

    def __iter__(self):
        yield from self.base
        for i in range(self.nb, self.n):
            yield self.flora_row(i)


class Loaded:
    """A world's saved tables: instances (shape id, 3 x 4 matrix), the shapes, the provenance rows, markers, ledger; the placed
    flora (flora.npz) after them unless flora=False."""

    def __init__(self, world, overlay=None, flora=True, spawned=''):
        self.dir = world_dir(world, overlay)
        z = np.load(os.path.join(self.dir, 'instances.npz'))
        self.shape, self.M = z['shape'], z['M'].reshape(-1, 3, 4)
        self.shapes = [(m, tuple(ms) or None) for m, ms in json.load(open(os.path.join(self.dir, 'shapes.json'), encoding='utf-8'))]
        base = [l.rstrip(NL).split('\t') for l in open(os.path.join(self.dir, 'instances.tsv'), encoding='utf-8').read().splitlines()[1:]]
        sp = None
        if spawned is not None:       # the props game code makes (spawned.py, R-132 M7): after the pack rows, before the flora
            import spawned as spawned_
            sp = spawned_.load(self.dir, spawned)
        if sp is not None:
            s_shape, s_M, s_shapes, s_rows, s_mk = sp
            off, nb = len(self.shapes), len(base)
            self.shapes += s_shapes
            self.shape = np.concatenate([self.shape, s_shape + off]).astype(np.int32)
            self.M = np.concatenate([self.M, s_M])
            base += [[str(nb + int(r[0]))] + r[1:] for r in s_rows]
        self.spawned = spawned if sp is not None else None
        F = names = None
        self.n_base = len(base)
        if flora and os.path.exists(os.path.join(self.dir, 'flora.npz')):
            f = np.load(os.path.join(self.dir, 'flora.npz'))
            F = {k: f[k] for k in f.files}
            names = json.load(open(os.path.join(self.dir, 'flora.json'), encoding='utf-8'))
            off = len(self.shapes)
            self.shapes += [(m, None) for m in names['meta']]
            self.shape = np.concatenate([self.shape, F['shape'] + off]).astype(np.int32)
            self.M = np.concatenate([self.M, F['M'].reshape(-1, 3, 4)])
        self.rows = Rows(base, F, names)
        self.markers = [l.split('\t') for l in open(os.path.join(self.dir, 'markers.tsv'), encoding='utf-8').read().splitlines()[1:]]
        if sp is not None:
            self.markers += sp[4]
        self.ledger = json.load(open(os.path.join(self.dir, 'ledger.json'), encoding='utf-8'))


def cmd_kit(a):
    t0 = time.time()
    w = kit.World(a.module, a.world, a.overlay).resolve()
    import flora
    import grounds
    import own
    ta = time.time()
    F = flora.resolve(a.module, a.world, a.overlay)
    tb = time.time()
    G = grounds.fine(a.overlay or a.module, a.world)
    tc = time.time()
    # a custom asset's 'auto' height is the engine's terrain query (CustomAssets.Spawn: GetTerrainHeight, the COARSE heights),
    # not the fine ground drawn over it: run 20261128_191715, 12 of 12 census assets within 2.5 cm of coarse, 6 within 5 cm
    # of fine (a wayside cross 25 cm out). S1 still judges each against the ground the player sees.
    oi, om, _n = own.place(a.overlay or a.module, a.world, own.engine_ground(a.overlay or a.module, a.world, G).at)
    print(f'kit: parts: pieces {ta - t0:.1f} s, flora {tb - ta:.1f} s, fine ground {tc - tb:.1f} s, own models {time.time() - tc:.1f} s')
    w.inst += oi
    w.markers += om
    for i in oi:
        w.ledger.add('custom_assets', 'shape')
    t1 = time.time()
    lib = kit.Library()
    own.register(lib, a.overlay or a.module, sorted({i['shape'][0][3:] for i in oi}))
    added, missing = lib.extract(w.metas() + F['meta'])
    t2 = time.time()
    d = world_dir(a.world, a.overlay)
    save_world(w, d)
    flora.save(F, d)
    if a.overlay:
        # M5: the plan's own spawned layer (M7's props game code makes, from the plan's tables), as the build's world has one;
        # without it a plan pass judged none of them (rules load the layer from the world's folder)
        import spawned
        ts = time.time()
        si, sm = spawned.build(a.module, a.world, overlay=a.overlay, variant='')
        print(f"kit: the plan's spawned layer: {len(si):,} instances, {len(sm):,} markers ({time.time() - ts:.1f} s)")
    import census
    census.save(census.census(Loaded(a.world, a.overlay)), os.path.join(d, 'census.tsv'))
    unres = sum(1 for i in w.inst if not lib.has(i['shape'][0]))
    for i in w.inst:
        if not lib.has(i['shape'][0]):
            w.ledger.add(i['kind'], 'no_mesh', i['shape'][0])
    print(f'kit: resolve {t1 - t0:.1f} s, library {t2 - t1:.1f} s ({added} meta meshes added); {len(w.inst):,} instances, '
          f'{unres} with no mesh in the packs ({len(missing)} names); tables in {d}')


def parser():
    """wi's own arguments; the rest go to the command (parse_known_args)."""
    import argparse
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter,
                                 allow_abbrev=False)   # (D140: else a rule's --set was read as wi's --settings)
    ap.add_argument('cmd')
    ap.add_argument('module')
    ap.add_argument('world')
    ap.add_argument('--overlay', default=None)
    ap.add_argument('--settings', default=None, help="a batch's settings file over the shipping profile (e.g. vc13_battle_settings.txt): "
                    "the spawners, rooms and decals judge the batch's switches as the game runs them")
    return ap


def main():
    a, rest = parser().parse_known_args()
    if a.settings:
        import spawned
        spawned.use_overlay(a.settings)
    if a.cmd == 'kit':
        cmd_kit(a)
    elif a.cmd == 'rules':
        import rules
        sys.exit(rules.main(a, rest))
    elif a.cmd == 'view':
        import views
        views.main(a, rest)
    elif a.cmd == 'seed':
        import rules
        sys.exit(rules.seed_main(a, rest))
    elif a.cmd in ('stages', 'plan', 'ab', 'pass', 'passcheck'):
        import prebuild    # M5: inspect before the build (prebuild.py's doc)
        sys.exit(getattr(prebuild, 'cmd_' + a.cmd)(a, rest))
    elif a.cmd == 'sameness':
        import sameness    # R-138: the sameness score (sameness.py's doc)
        sys.exit(sameness.cmd(a, rest))
    else:
        raise SystemExit(f'unknown command {a.cmd}')


if __name__ == '__main__':
    main()
