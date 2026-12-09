"""The tile store's geometry (Gameplay/World/ProbeTiles.cs, LIGHTING_OWN_BAKER.md step 3): a built world's placed props as
coarsest-LOD proxies, the calibration's choice.

    python -I tools/baker/proxy_stage.py <module dir> <scene>

Writes <module dir>/prt_proxies_<scene>.bin, little-endian:
- 'CWEP', i32 version 1, i32 meshes, i32 placements, i32 tiles, f32 tile size.
- Per mesh: i32 soft (1 = a tree, let through by the canopy chance), i32 name bytes, name, i32 triangles, f32 (t, 3, 3), local.
- Per placement, 13 f32 and an i32 as 14 x 4 bytes: origin[3], side[3], forward[3], up[3], radius, mesh.
- Per tile: i32 x, i32 y, i32 first placement, i32 count; placements sorted by tile.
Rows come from native_props_<scene>.tsv, peace variants only: a prefab is its meshes and children flattened, a mesh row is
that meta mesh. Props under MIN_SIZE are left out: they don't move probes 4 m apart. Soft meshes are the native trees the world's forests draw on.
PLACED_IN_PLAY's prefabs get a mesh with or without a row, for ProbeTiles.Place. --out writes elsewhere than the module.
"""
import argparse
import os
import re
import struct
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import native_geom as ng  # noqa: E402
import tile_flora  # noqa: E402

TILE = 64.0
MIN_SIZE = 1.5
TREE_KINDS = ('tree_high__mix_pine',)
# What ConstructionSites, PlayerCamp, AiCamps and SiegeCampVisible instantiate that is large enough to shade.
PLACED_IN_PLAY = ('castle_scaffold_a_00', 'castle_scaffold_a_01', 'castle_scaffold_a_02', 'castle_scaffold_a_03',
                  'tent_vlandia_a', 'tent_vlandia_b', 'tent_vlandia_c', 'tent_aserai_a', 'tent_aserai_b', 'tent_aserai_c', 'tent_aserai_d',
                  'khuzait_tent_a', 'khuzait_tent_b', 'tents_pict_a', 'tents_pict_b', 'tents_pict_c', 'sturgia_village_tent_b',
                  'village_tent_c', 'village_tent_d', 'village_tent_e',
                  'siege_barricade_a', 'siege_barricade_c', 'siege_barricade_d', 'siege_barricade_e')
NOT_GEOMETRY = re.compile(r'negative_light|river_plane|water_plane|mountain_border', re.I)


def flatten(e, prefabs, idx, cache, depth=0):
    """A prefab entity's coarsest-LOD triangles in its own frame."""
    out = []
    if depth > 6 or e.get('visible') == 'false':
        return out
    src = e
    if e.get('prefab'):
        src = prefabs.get(e.get('prefab'))
        if src is None:
            return out
    comps = src.find('components')
    for c in (comps if comps is not None else []):
        if c.tag != 'meta_mesh_component' or not c.get('name') or ng.SKIP_MESH.search(c.get('name')) or NOT_GEOMETRY.search(c.get('name')):
            continue
        mm = ng.meta_mesh(idx, c.get('name'), cache)
        if mm:
            out.append(mm[max(mm)])
    kids = src.find('children')
    for k in (kids if kids is not None else []):
        if k.tag != 'game_entity':
            continue
        tr = k.find('transform')
        if tr is None and k.get('prefab') and prefabs.get(k.get('prefab')) is not None:
            tr = prefabs[k.get('prefab')].find('transform')
        M = ng.matrix(tr)
        for t in flatten(k, prefabs, idx, cache, depth + 1):
            out.append((t.reshape(-1, 3) @ M[:3, :3].T + M[:3, 3]).reshape(-1, 3, 3).astype(np.float32))
    return out


def proxy(kind, name, prefabs, idx, cache):
    """A row's coarsest-LOD triangles in its own frame, None if there are none."""
    if kind == 'mesh':
        if ng.SKIP_MESH.search(name) or NOT_GEOMETRY.search(name):
            return None
        mm = ng.meta_mesh(idx, name, cache)
        return mm[max(mm)] if mm else None
    e = prefabs.get(name)
    parts = flatten(e, prefabs, idx, cache) if e is not None else []
    return np.concatenate(parts) if parts else None


def build(module, scene, out=None):
    ng.MODULES_EXTRA = module
    idx = ng.index(os.path.join(module, 'prt_proxy_index.pkl'))
    prefabs = ng.prefabs()
    cache = {}
    ids, meshes = {}, []
    rows = open(os.path.join(module, f'native_props_{scene}.tsv'), encoding='utf-8')
    places, skipped, missing, total = [], {}, {}, 0
    for line in rows:
        f = line.rstrip('\n').split('\t')
        total += 1
        if len(f) < 17 or f[0] not in ('prefab', 'mesh') or 'c' not in f[16]:
            skipped['not peace'] = skipped.get('not peace', 0) + 1
            continue
        name, kind = f[1], f[0]
        if (kind, name) not in ids:
            t = proxy(kind, name, prefabs, idx, cache)
            if t is None or len(t) == 0:
                ids[kind, name] = -1
            else:
                size = t.reshape(-1, 3).max(0) - t.reshape(-1, 3).min(0)
                if size.max() < MIN_SIZE:
                    ids[kind, name] = -2
                else:
                    ids[kind, name] = len(meshes)
                    meshes.append((name, 0, t, float(np.linalg.norm(t.reshape(-1, 3), axis=1).max())))
        m = ids[kind, name]
        if m < 0:
            why = 'no proxy' if m == -1 else 'small'
            skipped[why] = skipped.get(why, 0) + 1
            if m == -1:
                missing[name] = missing.get(name, 0) + 1
            continue
        v = [float(x) for x in f[2:14]]
        scale = max(np.linalg.norm(v[3:6]), np.linalg.norm(v[6:9]), np.linalg.norm(v[9:12]))
        places.append((v, meshes[m][3] * scale, m))
    for name in PLACED_IN_PLAY:
        if ('prefab', name) in ids:
            continue
        t = proxy('prefab', name, prefabs, idx, cache)
        if t is None or len(t) == 0:
            print(f'placed in play: {name} has no proxy')
        else:
            ids['prefab', name] = len(meshes)
            meshes.append((name, 0, t, float(np.linalg.norm(t.reshape(-1, 3), axis=1).max())))
    names = tile_flora.variation_names(ng.GAME)
    for kind in TREE_KINDS:
        for n in names.get(kind, []):
            mm = ng.meta_mesh(idx, n, cache)
            if mm:
                t = mm[max(mm)]
                meshes.append((n, 1, t, float(np.linalg.norm(t.reshape(-1, 3), axis=1).max())))
    tile = lambda v: (int(v[0] // TILE), int(v[1] // TILE))
    places.sort(key=lambda p: (tile(p[0])[1], tile(p[0])[0]))
    tiles, first = [], 0
    for i, p in enumerate(places):
        t = tile(p[0])
        if not tiles or tuple(tiles[-1][:2]) != t:
            tiles.append([t[0], t[1], i, 0])
        tiles[-1][3] += 1
    path = out or os.path.join(module, f'prt_proxies_{scene}.bin')
    with open(path, 'wb') as fh:
        fh.write(b'CWEP' + struct.pack('<4if', 1, len(meshes), len(places), len(tiles), TILE))
        for name, soft, t, _ in meshes:
            b = name.encode('utf-8')
            fh.write(struct.pack('<2i', soft, len(b)) + b + struct.pack('<i', len(t)))
            fh.write(t.astype('<f4').tobytes())
        for v, r, m in places:
            fh.write(struct.pack('<13fi', *v, r, m))
        for t in tiles:
            fh.write(struct.pack('<4i', *t))
    tris = sum(len(m[2]) for m in meshes)
    print(f'{path}: {os.path.getsize(path) / 1e6:.1f} MB; {len(meshes)} meshes, {tris:,} triangles; {len(places):,} of {total:,} rows placed in {len(tiles):,} tiles; left out {skipped}')
    print('no proxy, most rows:', sorted(missing.items(), key=lambda kv: -kv[1])[:40])
    print('widest:', [(m[0], round(m[3])) for m in sorted(meshes, key=lambda m: -m[3])[:12]])
    print('most triangles:', [(m[0], len(m[2])) for m in sorted(meshes, key=lambda m: -len(m[2]))[:12]])
    print('tree meshes, triangles:', [(m[0], len(m[2])) for m in meshes if m[1]])


if __name__ == '__main__':
    ap = argparse.ArgumentParser()
    ap.add_argument('module')
    ap.add_argument('scene')
    ap.add_argument('--out')
    a = ap.parse_args()
    build(a.module, a.scene, a.out)
