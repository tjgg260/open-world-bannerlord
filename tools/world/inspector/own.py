"""Our own models (R-132 M2): the runtime assets the game builds at mission start (CustomAssets.cs) and places from the world's table
custom_assets_<world>.tsv (asset, x, y, z, yaw degrees; scene metres). Each asset is RuntimeAssets/<name>.json: parts (triangles per
native material: v flat x y z, i indices) at full detail, 'lods' (each its own parts, with a switch distance), a footprint, anchors,
moving parts (the windmill's sails) and effect anchors. Where our pack holds a meta mesh of the same name the game places that
instead (assets_editor_meshes); the library then has it under its own name.

As drawn (CustomAssets.Place): z "auto" is the lowest drawn ground under the footprint's corners (turned by the yaw) and the origin,
"auto+<dz>" raised by dz, else the number; the frame is turned about up by the yaw. The JSON triangles go in the mesh library as
meta "rt:<name>" (lod 0 the parts, lod k the k-th entry of 'lods'). Instances: src 'custom_assets', kind 'ours_asset', judged by S1,
S2 and W8 as ours. Moving parts are placed at rest (angle 0) on their anchor; effect anchors become markers ('effect')."""
import json
import math
import os

import numpy as np

NL = chr(10)


REPO_ASSETS = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', '..', 'CalradiaWorldEngine',
                                            'RuntimeAssets'))


def asset_json(M, name, _cache={}):
    """The asset's JSON from the module (a build), else from the repo's RuntimeAssets: a plan's overlay has no RuntimeAssets
    folder (the builder copies them only on a build), and the repo holds what that build would copy."""
    p = os.path.join(M, 'RuntimeAssets', name + '.json')
    if p not in _cache:
        q = p if os.path.exists(p) else os.path.join(REPO_ASSETS, name + '.json')
        _cache[p] = json.load(open(q, encoding='utf-8')) if os.path.exists(q) else None
    return _cache[p]


def parts_tris(parts):
    out = []
    for q in parts or ():
        v = np.asarray(q.get('v', ()), np.float32).reshape(-1, 3)
        i = np.asarray(q.get('i', ()), np.int64)
        i = i[:len(i) // 3 * 3]
        if len(v) and len(i) and i.max() < len(v):
            out.append(v[i].reshape(-1, 9))
    return np.concatenate(out) if out else np.zeros((0, 9), np.float32)


def register(lib, M, names, log=print):
    """Add each asset's JSON triangles to the library as 'rt:<name>' (lod 0 its parts, lod k its k-th lods entry). Returns added."""
    added = 0
    for n in names:
        key = 'rt:' + n
        if lib.has(key):
            continue
        j = asset_json(M, n)
        if j is None:
            lib.meta[key] = {'missing': True}
            continue
        levels = [parts_tris(j.get('parts'))] + [parts_tris(L.get('parts')) for L in j.get('lods', ())]
        meshes, at = {}, os.path.getsize(lib.tp) // 36 if os.path.exists(lib.tp) else 0
        with open(lib.tp, 'ab') as fh:
            for k, T in enumerate(levels):
                if not len(T):
                    continue
                fh.write(T.astype('<f4').tobytes())
                meshes[f'{n}.lod{k}'] = [k, at, len(T)]
                at += len(T)
        lib.meta[key] = {'meshes': meshes, 'lods': sorted(v[0] for v in meshes.values())}
        added += 1
    json.dump(lib.meta, open(lib.jp, 'w', encoding='utf-8'))
    lib._mm = None
    if log:
        log(f'own models: {added} runtime assets added to the library')
    return added


def anchor_frame(a):
    """An anchor's 4 x 4 in its asset's frame: x, y, z and a yaw (radians) about up."""
    c, s = math.cos(float(a.get('yaw', 0.0))), math.sin(float(a.get('yaw', 0.0)))
    A = np.eye(4)
    A[:3, :3] = [[c, -s, 0.0], [s, c, 0.0], [0.0, 0.0, 1.0]]
    A[:3, 3] = (float(a.get('x', 0.0)), float(a.get('y', 0.0)), float(a.get('z', 0.0)))
    return A


def engine_ground(M, scene, fallback=None):
    """The ground CustomAssets.Spawn reads for an 'auto' height (Scene.GetTerrainHeight): the world's coarse terrain; a plan's
    own coarse heights (terrain_coarse_plan_<scene>.npy) first: only plan_stop writes that file, into the plan's own folder, and
    a plan's overlay is completed with the last build's terrain.bin (copied after the plan, so newer), which has none of the
    plan's raised yards; else the fallback."""
    import grounds
    pp = os.path.join(M, f'terrain_coarse_plan_{scene}.npy')
    if os.path.exists(pp):
        A = np.load(pp)                  # a plan's coarse heights (build_native_scene.plan_stop: [H, its step])
        return grounds.Grid(A[0], 0.0, 0.0, float(A[1, 0, 0]), 'coarse')
    try:
        return grounds.coarse(M, scene)
    except (OSError, KeyError):
        if fallback is None:
            raise
        return fallback


def place(M, scene, ground_at, log=print):
    """[(inst dict)], [(marker dict)], notes: the table's placements as drawn. ground_at(xs, ys) -> drawn ground heights."""
    tp = os.path.join(M, f'custom_assets_{scene}.tsv')
    inst, markers, notes = [], [], dict(rows=0, no_json=0, moving=0, effects=0)
    if not os.path.exists(tp):
        return inst, markers, notes
    for li, l in enumerate(open(tp, encoding='utf-8').read().splitlines()):
        f = l.split('\t')
        if len(f) < 5 or l.startswith('#'):
            continue
        notes['rows'] += 1
        name, x, y, zs, yaw = f[0], float(f[1]), float(f[2]), f[3], math.radians(float(f[4]))
        j = asset_json(M, name)
        if j is None:
            notes['no_json'] += 1
            continue
        c, s = math.cos(yaw), math.sin(yaw)
        R = np.array([[c, -s, 0.0], [s, c, 0.0], [0.0, 0.0, 1.0]])
        if zs.startswith('auto'):
            fp = np.asarray(j.get('footprint') or [], np.float64).reshape(-1, 2)
            pts = np.vstack([fp @ R[:2, :2].T + [x, y], [[x, y]]])
            z = float(np.nanmin(ground_at(pts[:, 0], pts[:, 1]))) + (float(zs[5:]) if len(zs) > 5 else 0.0)
        else:
            z = float(zs)
        Mk = np.eye(4)
        Mk[:3, :3] = R
        Mk[:3, 3] = (x, y, z)
        key = f'custom_assets/{li}'
        inst.append(dict(shape=('rt:' + name, None), M=Mk, src='custom_assets', key=key, owner='', kind='ours_asset', name=name))
        anchors = {a.get('name'): a for a in j.get('anchors', ())}
        for mv in j.get('moving', ()):
            a = anchors.get(mv.get('anchor'))
            if a is None or not mv.get('asset'):
                continue
            inst.append(dict(shape=('rt:' + mv['asset'], None), M=Mk @ anchor_frame(a), src='custom_assets', key=key + '/moving',
                             owner='', kind='ours_asset_part', name=mv['asset']))
            notes['moving'] += 1
        for a in j.get('anchors', ()):
            nm = str(a.get('name', ''))
            p = (Mk @ anchor_frame(a))[:3, 3]
            fx = nm.startswith('fx_')
            markers.append(dict(kind='effect' if fx else 'marker', name=nm, pos=p, src='custom_assets', key=key + '/' + nm, owner=''))
            notes['effects' if fx else 'anchors'] = notes.get('effects' if fx else 'anchors', 0) + 1
        notes['assets'] = notes.get('assets', 0) + 1
    if log:
        log(f'own models: {notes}')
    return inst, markers, notes
