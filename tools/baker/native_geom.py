"""A native scene's geometry for the probe baker's calibration (LIGHTING_OWN_BAKER.md step 3).

    python -I tools/baker/native_geom.py --scene vlandia_town_e --variant "civilian level_2 " --out <dir>

Writes, as raw float32 triangles (n, 3, 3) in scene coordinates:
    terrain.bin     the scene's height grid
    lod0.bin        every placed meta mesh's full-detail meshes (the reference: what native's bake saw)
    lodlast.bin     the same at each meta mesh's coarsest LOD (the cheapest visual proxy)
    body.bin        the physics bodies (<physics shape="bo_...">; the collision proxy)
    occ.bin         the occlusion bodies (occlusion_body_name, where an entity has one, else its physics body)
    box.bin         each mesh's oriented bounding box (what a runtime entity's bounds can give)
    flora.bin       the hand-placed flora (the scene's flora.bin) at each kind's coarsest LOD
and report.txt: counts, what was skipped and why.

tpac layouts as read by the MIT-licensed TpacTool (szszss/TpacTool), checked on the files here: a meta mesh holds one
VertexStreamData segment per mesh, named by its mesh's guid in the metadata. Euler order is Mat3.ApplyEulerAngles's:
R = Rz Rx Ry.
"""
import argparse
import glob
import os
import pickle
import re
import struct
import sys
import xml.etree.ElementTree as ET

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..', 'world'))
sys.path.insert(0, os.path.join(HERE, '..', 'navmesh'))
import terrain_bin as tb  # noqa: E402
import tile_flora  # noqa: E402
import tpac  # noqa: E402

GAME = r"C:/Program Files (x86)/Steam/steamapps/common/Mount & Blade II Bannerlord/Modules"
MODULES = ('Native', 'SandBoxCore', 'SandBox', 'CustomBattle', 'NavalDLC')
META = bytes.fromhex('978b8fa07c19ea4bb95b53846cae834e')     # a08f8b97-197c-4bea-b95b-53846cae834e
SHAPE = bytes.fromhex('0e8e52e8b664614ebae07569c0452aea')    # e8528e0e-64b6-4e61-bae0-7569c0452aea
STREAM = bytes.fromhex('97f81dbb4f587047abf2663fe449f247')   # bb1df897-584f-4770-abf2-663fe449f247
# Not geometry a bake sees: editor markers, gameplay volumes.
SKIP_MESH = re.compile(r'arrow_new_icon|animation_stand_arrow|_icon|editor|^barrier$|nav_|collision_|^bo_|spawn_|_marker|debug|helper|volume|invisible', re.I)


BOX_LIMIT = 80.0
MODULES_EXTRA = None     # a module folder whose own packs count too (proxy_stage.py: our built assets)


def index(cache):
    """{name: (file, kind, table offset of its record)} for meta meshes and physics shapes, headers only."""
    roots = [os.path.join(GAME, m, 'AssetPackages') for m in MODULES]
    if MODULES_EXTRA:
        roots.append(os.path.join(MODULES_EXTRA, 'AssetPackages'))
    files = [f for r in roots for f in glob.glob(os.path.join(r, '*.tpac'))]
    stamp = sorted((f, os.path.getsize(f)) for f in files)
    if os.path.exists(cache):
        c = pickle.load(open(cache, 'rb'))
        if c['stamp'] == stamp:
            return c['index']
    out = {}
    for f in files:
        with open(f, 'rb') as fh:
            h = fh.read(0x24)
            n, size = struct.unpack_from('<II', h, 24)
            t = fh.read(size)
        p = 0
        for _ in range(n):
            ty = t[p:p + 16]; p += 32
            p += 4                                     # asset version (package version 2)
            L = struct.unpack_from('<I', t, p)[0]; p += 4
            name = t[p:p + L].decode('latin1'); p += L
            M = struct.unpack_from('<Q', t, p)[0]; p += 8
            meta = (p, M); p += M + 8
            S = struct.unpack_from('<i', t, p)[0]; p += 4
            segs = []
            for _ in range(S):
                off, act, sto = struct.unpack_from('<QQQ', t, p)
                segs.append((off, act, sto, t[p + 24:p + 40], t[p + 40:p + 56], t[p + 68]))
                p += 69
            D = struct.unpack_from('<i', t, p)[0]; p += 4 + D * 48
            if ty == META or ty == SHAPE:
                out[name] = (f, 'meta' if ty == META else 'shape', t[meta[0]:meta[0] + meta[1]] if ty == META else b'', segs)
    pickle.dump(dict(stamp=stamp, index=out), open(cache, 'wb'), protocol=pickle.HIGHEST_PROTOCOL)
    return out


def _seg(file, s, handles={}):
    fh = handles.setdefault(file, open(file, 'rb'))
    off, act, sto = s[:3]
    fh.seek(off)
    raw = fh.read(sto)
    return raw if sto == act else tpac.lz4_block(raw, act)


def _stream(d):
    """(positions, indices) of a VertexStreamData."""
    n = struct.unpack_from('<i', d, 0)[0]
    for es, count in ((2, 26), (4, 26), (2, 28), (4, 28)):
        p = 4 + n * es
        if p + count * 8 > len(d):
            continue
        s = struct.unpack_from(f'<{count}Q', d, p)
        # (offset from this table, size) pairs: colours x 2, uv x 2, positions, positions, normals, tangents, ...
        if s[0] != count * 8 or any(s[i + 2] != s[i] + s[i + 1] for i in range(0, count - 2, 2)):
            continue
        if p + s[count - 2] + s[count - 1] != len(d):
            continue
        base = p
        idx = np.frombuffer(d, '<u2' if es == 2 else '<u4', n, 4).astype(np.int64)
        if s[9]:
            pos = np.frombuffer(d, '<f4', s[9] // 4, base + s[8]).reshape(-1, 3)
        elif s[23]:
            pos = np.frombuffer(d, '<f2', s[23] // 2, base + s[22]).reshape(-1, 4)[:, :3].astype(np.float32)
        else:
            return None
        return pos, idx
    raise ValueError('vertex stream layout not understood')


def meta_mesh(index_, name, cache):
    """{lod: triangles (n, 3, 3)} of a meta mesh, from its meshes' names (.lodN) in the metadata."""
    if name in cache:
        return cache[name]
    e = index_.get(name)
    out = {}
    if e is not None and e[1] == 'meta':
        for s in e[3]:
            if s[4] != STREAM:
                continue
            at = e[2].find(s[3])
            lod = 0
            if at >= 0:
                L = struct.unpack_from('<I', e[2], at + 16)[0]
                m = re.search(r'\.lod(\d)', e[2][at + 20:at + 20 + L].decode('latin1'))
                lod = int(m.group(1)) if m else 0
            r = _stream(_seg(e[0], s))
            if r is None or len(r[1]) < 3:
                continue
            pos, idx = r
            idx = idx[:len(idx) // 3 * 3]
            if idx.max() >= len(pos):
                continue
            out.setdefault(lod, []).append(pos[idx].reshape(-1, 3, 3))
    out = {k: np.concatenate(v) for k, v in out.items()}
    cache[name] = out
    return out


def _sized(d, p):
    L = struct.unpack_from('<I', d, p)[0]
    return d[p + 4:p + 4 + L].decode('latin1'), p + 4 + L


def _strings(d, p):
    n = struct.unpack_from('<i', d, p)[0]; p += 4
    for _ in range(n):
        _, p = _sized(d, p)
    return p


def _box_tris(lo, hi):
    c = np.array([[x, y, z] for z in (lo[2], hi[2]) for y in (lo[1], hi[1]) for x in (lo[0], hi[0])], np.float32)
    q = [(0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)]
    return np.array([t for a, b, d, e in q for t in ([c[a], c[b], c[d]], [c[a], c[d], c[e]])], np.float32)


def physics(index_, name, cache):
    """Triangles of a physics shape's manifolds, capsules and spheres as boxes."""
    if name in cache:
        return cache[name]
    e = index_.get(name)
    tris = []
    if e is not None and e[1] == 'shape' and e[3]:
        for s in e[3]:
            d = _seg(e[0], s)
            try:
                _, p = _sized(d, 0)
                caps = struct.unpack_from('<i', d, p)[0]; p += 4
                if not 0 <= caps < 1000:
                    continue
                for _ in range(caps):
                    r = struct.unpack_from('<f', d, p + 4)[0]
                    c = np.frombuffer(d, '<f4', 3, p + 8); ax = np.frombuffer(d, '<f4', 3, p + 24)
                    tris.append(_box_tris(np.minimum(c, ax) - r, np.maximum(c, ax) + r))
                    p = _strings(d, p + 44); _, p = _sized(d, p)
                sph = struct.unpack_from('<i', d, p)[0]; p += 4
                for _ in range(sph):
                    r = struct.unpack_from('<f', d, p + 4)[0]
                    c = np.frombuffer(d, '<f4', 3, p + 8)
                    tris.append(_box_tris(c - r, c + r))
                    p = _strings(d, p + 28); _, p = _sized(d, p)
                man = struct.unpack_from('<i', d, p)[0]; p += 4
                for _ in range(man):
                    p += 4
                    nv = struct.unpack_from('<i', d, p)[0]; p += 4
                    v = np.frombuffer(d, '<f4', nv * 4, p).reshape(-1, 4)[:, :3]; p += nv * 16
                    p = _strings(d, p)
                    nf = struct.unpack_from('<i', d, p)[0]; p += 4
                    for _ in range(nf):
                        p += 4
                        p = _strings(d, p)
                        i = struct.unpack_from('<4i', d, p); p += 16
                        tris.append(v[[i[0], i[1], i[2]]][None])
                        if i[3] >= 0:
                            tris.append(v[[i[0], i[2], i[3]]][None])
                break
            except (struct.error, ValueError, IndexError):
                tris = []
                continue
    out = np.concatenate(tris).astype(np.float32) if tris else np.zeros((0, 3, 3), np.float32)
    cache[name] = out
    return out


def matrix(tr):
    p = np.zeros(3); e = np.zeros(3); s = np.ones(3)
    R = None
    if tr is not None:
        if tr.get('position'):
            p = np.array([float(x) for x in tr.get('position').split(',')])
        if tr.get('rotation_euler'):
            e = np.array([float(x) for x in tr.get('rotation_euler').split(',')])
        if tr.get('scale'):
            s = np.array([float(x) for x in tr.get('scale').split(',')])
    cz, sz = np.cos(e[2]), np.sin(e[2]); cx, sx = np.cos(e[0]), np.sin(e[0]); cy, sy = np.cos(e[1]), np.sin(e[1])
    Rz = np.array([[cz, -sz, 0], [sz, cz, 0], [0, 0, 1]])
    Rx = np.array([[1, 0, 0], [0, cx, -sx], [0, sx, cx]])
    Ry = np.array([[cy, 0, sy], [0, 1, 0], [-sy, 0, cy]])
    R = Rz @ Rx @ Ry
    M = np.eye(4)
    M[:3, :3] = R * s
    M[:3, 3] = p
    return M


def prefabs():
    out = {}
    for m in MODULES:
        for f in glob.glob(os.path.join(GAME, m, 'Prefabs', '**', '*.xml'), recursive=True):
            try:
                for e in ET.parse(f).getroot().iter('game_entity'):
                    if e.get('name') and e.get('name') not in out:
                        out[e.get('name')] = e
            except ET.ParseError:
                pass
    return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--scene', required=True)
    ap.add_argument('--variant', default='')
    ap.add_argument('--out', required=True)
    ap.add_argument('--all-levels', action='store_true', help='ignore <levels>: a check of what the filter hides')
    a = ap.parse_args()
    os.makedirs(a.out, exist_ok=True)
    idx = index(os.path.join(a.out, 'tpac_index.pkl'))
    print(len(idx), 'meta meshes and shapes indexed', flush=True)
    sd = next(os.path.join(GAME, m, 'SceneObj', a.scene) for m in MODULES if os.path.isdir(os.path.join(GAME, m, 'SceneObj', a.scene)))
    root = ET.parse(os.path.join(sd, 'scene.xscene')).getroot()
    pf = prefabs()
    active = set(a.variant.split()) | {'base'}
    levels = {'base', 'level_1', 'level_2', 'level_3'}
    modes = {n.get('name') for n in root.find('levels')} - levels

    def on(e):
        lv = e.find('levels')
        if a.all_levels or lv is None or not len(lv):
            return True
        names = {x.get('name') for x in lv}
        lv_part, mode_part = names & levels, names & modes
        return (not lv_part or bool(lv_part & active)) and (not mode_part or bool(mode_part & active))

    mesh_cache, shape_cache = {}, {}
    buckets = {k: [] for k in ('lod0', 'lodlast', 'body', 'occ', 'box')}
    stats = dict(entities=0, placed=0, missing_mesh=set(), missing_shape=set(), skipped=set(), hidden=0, no_prefab=set(), too_big=set())

    def place(T, M, key):
        if len(T):
            buckets[key].append((T.reshape(-1, 3) @ M[:3, :3].T + M[:3, 3]).reshape(-1, 3, 3).astype(np.float32))

    def visit(e, parent, depth=0):
        if not on(e):
            return
        if e.get('visible') == 'false':
            stats['hidden'] += 1
            return
        stats['entities'] += 1
        src = e
        name = e.get('prefab')
        if name:
            src = pf.get(name)
            if src is None:
                stats['no_prefab'].add(name)
                return
        tr = e.find('transform')
        if tr is None and src is not e:
            tr = src.find('transform')
        M = parent @ matrix(tr)
        for c in (src.find('components') if src.find('components') is not None else []):
            if c.tag != 'meta_mesh_component' or not c.get('name'):
                continue
            n = c.get('name')
            if SKIP_MESH.search(n):
                stats['skipped'].add(n)
                continue
            mm = meta_mesh(idx, n, mesh_cache)
            if not mm:
                stats['missing_mesh'].add(n)
                continue
            stats['placed'] += 1
            lods = sorted(mm)
            place(mm[lods[0]], M, 'lod0')
            place(mm[lods[-1]], M, 'lodlast')
            t = mm[lods[0]].reshape(-1, 3)
            # A mesh that wraps the scene (a backdrop, a ring) would swallow every probe as a box: left out, and reported.
            if (t.max(0) - t.min(0)).max() < BOX_LIMIT:
                place(_box_tris(t.min(0), t.max(0)), M, 'box')
            else:
                stats['too_big'].add(n)
        ph = src.find('physics')
        bo = ph.get('shape') if ph is not None else None
        oc = src.get('occlusion_body_name') or e.get('occlusion_body_name')
        if bo:
            b = physics(idx, bo, shape_cache)
            if not len(b):
                stats['missing_shape'].add(bo)
            place(b, M, 'body')
        o = physics(idx, oc, shape_cache) if oc else None
        if o is not None and len(o):
            place(o, M, 'occ')
        elif bo:
            place(physics(idx, bo, shape_cache), M, 'occ')
        kids = src.find('children')
        for k in (kids if kids is not None else []):
            if k.tag == 'game_entity':
                visit(k, M, depth + 1)

    for e in root.find('entities'):
        if e.tag == 'game_entity':
            visit(e, np.eye(4))
    flora, missing = [], set()
    names = tile_flora.variation_names(GAME)
    for kind, var, f in tile_flora.read(os.path.join(sd, 'flora.bin')):
        v = names.get(kind)
        mm = meta_mesh(idx, v[var % len(v)], mesh_cache) if v else None
        if not mm:
            missing.add(kind)
            continue
        M = np.eye(4)
        M[:3, :3] = np.array(f[:12]).reshape(3, 4)[:, :3].T       # rows: side, forward, up
        M[:3, 3] = f[12:15]
        T = mm[max(mm)]
        flora.append((T.reshape(-1, 3) @ M[:3, :3].T + M[:3, 3]).reshape(-1, 3, 3).astype(np.float32))
    t = np.concatenate(flora) if flora else np.zeros((0, 3, 3), np.float32)
    t.astype('<f4').tofile(os.path.join(a.out, 'flora.bin'))
    report_flora = f'flora: {len(flora)} instances, {len(t):,} triangles; no mesh for {sorted(missing)[:20]}'
    report = [report_flora, f"scene {a.scene} variant '{a.variant}': {stats['entities']} entities, {stats['placed']} meshes placed, {stats['hidden']} hidden",
              f"no prefab {len(stats['no_prefab'])}: {sorted(stats['no_prefab'])[:30]}",
              f"mesh not found {len(stats['missing_mesh'])}: {sorted(stats['missing_mesh'])[:30]}",
              f"shape empty or not found {len(stats['missing_shape'])}: {sorted(stats['missing_shape'])[:30]}",
              f"skipped by name {len(stats['skipped'])}: {sorted(stats['skipped'])[:60]}",
              f"no box, over {BOX_LIMIT} m {len(stats['too_big'])}: {sorted(stats['too_big'])[:40]}"]
    for k, v in buckets.items():
        t = np.concatenate(v) if v else np.zeros((0, 3, 3), np.float32)
        t.astype('<f4').tofile(os.path.join(a.out, k + '.bin'))
        report.append(f'{k}: {len(t):,} triangles')

    # Terrain: the node order and transpose are settled by the caller against the probes (terrain_check in calibrate.py);
    # the file holds the plain assembly, row-major nodes.
    t = re.search(r'<terrain [^>]*>', open(os.path.join(sd, 'scene.xscene'), encoding='utf-8').read()).group(0)
    g = lambda k_: re.search(k_ + r'="([-\d.]+)"', t).group(1)
    nx, ny, ns = int(g('node_dimension_x')), int(g('node_dimension_y')), float(g('node_size'))
    hmin, hmax = float(g('min_height')), float(g('max_height'))
    tr = tb.read(os.path.join(sd, 'terrain.bin'), nx * ny)
    nodes = [np.array(tb.node_pngs(b), dtype=np.float32) / 65535 * (hmax - hmin) + hmin for b in tr['chunks']['HGHT']['nodes']]
    v = max(n.shape[0] for n in nodes)
    # Old scenes mix node resolutions; a node's edge verts stay on its corners, so linear resampling keeps the seams.
    nodes = [n if n.shape[0] == v else np.array(Image.fromarray(n).resize((v, v), Image.BILINEAR)) for n in nodes]
    np.savez(os.path.join(a.out, 'terrain_nodes.npz'), nodes=np.stack(nodes), nx=nx, ny=ny, node_size=ns, verts=v)
    report.append(f'terrain: {nx} x {ny} nodes of {ns} m, {v} verts each')
    open(os.path.join(a.out, 'report.txt'), 'w', encoding='utf-8').write('\n'.join(report) + '\n')
    print('\n'.join(report))


if __name__ == '__main__':
    main()
