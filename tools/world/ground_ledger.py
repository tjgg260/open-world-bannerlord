"""--ground-ledger (D130, relay 11-30; default off): for every whole native building the bake keeps (any depth of its scene's tree, in
or past its settlement's own ground; fake backdrop houses flagged), the ground under its body at each step of the build that can
change a settlement's ground, so a burial or a float is put on the step that makes it instead of patched after it:
  loaded   - the settlement's own height grid as read (its scene's ground),
  hybrid   - after hybrid_build.prepare (cores cut, core edits),
  supports - after settlements.apply_supports (outer-mesh crags laid in),
  footings - after settlements.apply_footings (--float-native's raised pads),
  fine     - the final fine heights (terrain_fine_<world>, what the game draws near),
  coarse   - the final coarse heights (what it draws far).
The scene steps are in the scene's frame and get the settlement's level offset (dz) at the end. Each step: the body's samples
(centre and 8 at BODY m) as min / median / max. Rows go to ground_ledger_<world>.tsv (window metres, like the inspector's).
Nothing in the build reads it."""
import math
import os
import re
import xml.etree.ElementTree as ET

import numpy as np

BODY = 5.0
STEPS = ('loaded', 'hybrid', 'supports', 'footings')
WHOLE = re.compile(r'(?<![a-z])(house|houses|hut|barn|shed|mill|tent|tents|building|cottage|stable|storehouse|storage|granary)(?![a-z])', re.I)
NOT_WHOLE = re.compile(r'wall|keep|tower|roof|corner|part|interior|door|window|stair|platform|grandstand|gate|arena|fence|sack|'
                       r'bridge|^sp_|spawn|icon', re.I)


def is_whole(key):
    return bool(WHOLE.search(key)) and not NOT_WHOLE.search(key)


def _walk(e, ox, oy, oz, rz, out):
    tr = e.find('transform')
    p = [float(v) for v in tr.get('position', '0,0,0').split(',')] if tr is not None else [0.0, 0.0, 0.0]
    r = float(tr.get('rotation_euler', '0,0,0').split(',')[2]) if tr is not None else 0.0
    c, s = math.cos(rz), math.sin(rz)
    x, y, z = ox + c * p[0] - s * p[1], oy + s * p[0] + c * p[1], oz + p[2]
    k = e.get('prefab') or e.get('old_prefab_name') or e.get('name') or ''
    out.append((k, x, y, z))
    ch = e.find('children')
    for kk in (ch.findall('game_entity') if ch is not None else ()):
        _walk(kk, x, y, z, rz + r, out)


class Ledger:
    def __init__(self, towns, scene_obj_dirs, log=print):
        import bake_entities as be
        import settlements as stl
        self.items = []          # [settlement, key, inside, sx, sy, z, pts (9, 2) scene frame, {step: (9,) heights}]
        self.towns = towns
        for st in towns:
            try:
                bits, roots = be.scene_roots(st.scene, scene_obj_dirs)
            except Exception as e_:
                log(f'ground ledger: {st.id}: {type(e_).__name__}: {e_}')
                continue
            civ = stl.variant_filter(bits, stl.variant_for(st.id, 'civilian')) if bits else (lambda m: True)
            for text in roots:
                e = ET.fromstring(text)
                if not civ(be._mask(e, bits)) or be._drop(e) or e.find('transform') is None:
                    continue
                x, y, _z, _ = be._pos(e)
                leaf = bool(e.get('prefab') or e.find('children') is None)
                inside = be._inside(st, x, y)
                if not inside and (leaf or not be._meshes(e) or be.group_root_outside(st, e, x, y)):
                    continue
                allp = []
                _walk(e, 0.0, 0.0, 0.0, 0.0, allp)
                for n, (k, px, py, pz) in enumerate(allp):
                    if n and not be._inside(st, px, py):
                        continue
                    if not is_whole(k):
                        continue
                    ang = np.linspace(0, 2 * math.pi, 9)[:-1]
                    pts = np.array([(px, py)] + [(px + BODY * math.cos(a_), py + BODY * math.sin(a_)) for a_ in ang])
                    self.items.append([st, k, bool(be._inside(st, px, py)), px, py, pz, pts, {}])
        log(f'ground ledger: {len(self.items)} whole native buildings in {len({id(i[0]) for i in self.items})} settlements')

    def snap(self, step):
        for it in self.items:
            st, pts = it[0], it[6]
            try:
                it[7][step] = np.asarray(st.scene_height(pts[:, 0], pts[:, 1]), dtype=np.float64).reshape(-1)
            except Exception:
                it[7][step] = np.full(len(pts), np.nan)

    def write(self, M, scene, H, sp, cx0, cy0, log=print):
        import fine_heights
        try:
            fg = fine_heights.FineGrid(M, scene)
        except Exception:
            fg = None
        p = os.path.join(M, f'ground_ledger_{scene}.tsv')
        cols = ['settlement', 'piece', 'fake', 'inside', 'x', 'y', 'z', 'dz']
        for s_ in STEPS + ('fine', 'coarse'):
            cols += [f'{s_}_min', f'{s_}_med', f'{s_}_max']
        n = 0
        with open(p, 'w', encoding='utf-8', newline='') as fh:
            fh.write('\t'.join(cols) + '\n')
            for st, k, inside, px, py, pz, pts, hs in self.items:
                dz = float(getattr(st, 'dz', 0.0) or 0.0)
                W = np.array([[float(v) for v in st.to_world(a_, b_)] for a_, b_ in pts])
                fine = np.array([(fg.height(wx, wy) if fg is not None else None) for wx, wy in W], dtype=object)
                fine = np.array([np.nan if v is None else float(v) for v in fine])
                jj, ii = (W[:, 0] - cx0) / sp, (W[:, 1] - cy0) / sp
                ok = (ii >= 0) & (jj >= 0) & (ii < H.shape[0] - 1) & (jj < H.shape[1] - 1)
                co = np.full(len(W), np.nan)
                if ok.any():
                    i0, j0 = ii[ok].astype(int), jj[ok].astype(int)
                    ti, tj = ii[ok] - i0, jj[ok] - j0
                    co[ok] = ((H[i0, j0] * (1 - tj) + H[i0, j0 + 1] * tj) * (1 - ti) + (H[i0 + 1, j0] * (1 - tj) + H[i0 + 1, j0 + 1] * tj) * ti)
                row = [st.id, k.split(' ')[0][:80], 'fake' if 'fake' in k.lower() else '-', 'in' if inside else 'past',
                       f'{W[0, 0] - cx0:.1f}', f'{W[0, 1] - cy0:.1f}', f'{pz + dz:.2f}', f'{dz:.2f}']
                for s_ in STEPS:
                    v = hs.get(s_)
                    v = (v + dz) if v is not None else np.full(len(pts), np.nan)
                    row += _three(v)
                row += _three(fine) + _three(co)
                fh.write('\t'.join(row) + '\n')
                n += 1
        log(f'ground ledger: {n} buildings, the ground under each at {len(STEPS) + 2} steps -> {p}')
        return p


def _three(v):
    v = np.asarray(v, dtype=np.float64)
    v = v[np.isfinite(v)]
    if not len(v):
        return ['nan', 'nan', 'nan']
    return [f'{v.min():.2f}', f'{np.median(v):.2f}', f'{v.max():.2f}']
