"""A native prefab's shape, offline: python -I tools/assets/prefab_shapes.py <prefab> [...]

Prints one row a prefab: its footprint box in its own frame (x0 y0 x1 y1), lowest and highest vertex, triangles at top
detail, mesh parts. Read from the game's Prefabs/*.xml (the entity, its meta mesh components, its children and the prefabs
they name, each with its transform) and the asset packs (tools/assets/flora/patch_data.Packs). No game run: the numbers
land_growth_build.FOOT took from an in-game mesh dump before (the 'meshdump').

As a module: Prefabs().parts(name) -> [(meta mesh, 4x4)], .geometry(name, packs) -> [(positions, uv, triangles, material)]
in the prefab's frame, .foot(name, packs) -> ((x0, y0, x1, y1), zmin, zmax, triangles).
"""
import glob
import math
import os
import re
import struct
import sys
import xml.etree.ElementTree as ET

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, 'flora'))
sys.path.insert(0, os.path.join(HERE, '..', 'world'))
sys.path.insert(0, os.path.join(HERE, '..', 'baker'))
import native_geom  # noqa: E402
import patch_data as pd  # noqa: E402

MODULES = ('Native', 'SandBoxCore', 'SandBox')


def _vec(s, n, default):
    try:
        v = [float(x) for x in s.split(',')]
        return v if len(v) == n else default
    except (AttributeError, ValueError):
        return default


def _frame(e):
    """An entity's own transform as a 4x4 (rotation_euler as the builder reads it: Rz Rx Ry)."""
    tr = e.find('transform')
    M = np.eye(4)
    if tr is None:
        return M
    px, py, pz = _vec(tr.get('position'), 3, [0.0, 0.0, 0.0])
    rx, ry, rz = _vec(tr.get('rotation_euler'), 3, [0.0, 0.0, 0.0])
    sx, sy, sz = _vec(tr.get('scale'), 3, [1.0, 1.0, 1.0])
    cx, sx_, cy, sy_, cz, sz_ = math.cos(rx), math.sin(rx), math.cos(ry), math.sin(ry), math.cos(rz), math.sin(rz)
    Rx = np.array([[1, 0, 0], [0, cx, -sx_], [0, sx_, cx]])
    Ry = np.array([[cy, 0, sy_], [0, 1, 0], [-sy_, 0, cy]])
    Rz = np.array([[cz, -sz_, 0], [sz_, cz, 0], [0, 0, 1]])
    M[:3, :3] = (Rz @ Rx @ Ry) @ np.diag([sx, sy, sz])
    M[:3, 3] = (px, py, pz)
    return M


PB = os.path.join(HERE, '..', '..', 'companion', 'CalradiaWorldEnginePB', 'Prefabs')   # R-139's Persistent Bannerlord pieces
CWE = os.path.join(HERE, '..', '..', 'CalradiaWorldEngine', 'Prefabs')                  # our module's own (cwe_pb_farm.xml, cwe_rocks_prefabs ...)


class Prefabs:
    def __init__(self, game=pd.GAME, extra=()):
        """extra: more Prefabs folders read after the game's (e.g. PB): a name the game already has keeps the game's.
        .source[name]: 'native' or the folder's index in extra."""
        self.defs, self.source = {}, {}
        for m, d in [('native', os.path.join(game, m_, 'Prefabs')) for m_ in MODULES] + [(i, d_) for i, d_ in enumerate(extra)]:
            for f in sorted(glob.glob(os.path.join(d, '*.xml'))):
                try:
                    root = ET.parse(f).getroot()
                except ET.ParseError:
                    continue
                for e in root.iter('game_entity'):
                    if e.get('name') and e.get('name') not in self.defs and root.find('.') is not None:
                        self.defs.setdefault(e.get('name'), e)
                        self.source.setdefault(e.get('name'), m)

    def parts(self, name, M=None, depth=0):
        """[(meta mesh name, 4x4 in the prefab's frame)]; the prefab's own transform is left out (a placement gives its own)."""
        e = self.defs.get(name)
        if e is None or depth > 6:
            return []
        return self._walk(e, np.eye(4) if M is None else M, depth)

    def _walk(self, e, M, depth):
        out = []
        comps = e.find('components')
        for c in (comps if comps is not None else ()):
            if c.tag == 'meta_mesh_component' and c.get('name'):
                out.append((c.get('name'), M))
        kids = e.find('children')
        for k in (kids if kids is not None else ()):
            if k.tag != 'game_entity':
                continue
            Mk = M @ _frame(k)
            if k.get('prefab'):
                out += self.parts(k.get('prefab'), Mk, depth + 1)
            out += self._walk(k, Mk, depth + 1)
        return out

    def geometry(self, name, packs):
        out = []
        for meta, M in self.parts(name):
            for pos, uv, tri, mat in sub_meshes(packs, meta):
                p = pos @ M[:3, :3].T + M[:3, 3]
                out.append((p.astype(np.float32), uv, tri, mat))
        return out

    def foot(self, name, packs):
        g = self.geometry(name, packs)
        if not g:
            return None
        p = np.concatenate([x[0] for x in g])
        return ((float(p[:, 0].min()), float(p[:, 1].min()), float(p[:, 0].max()), float(p[:, 1].max())),
                float(p[:, 2].min()), float(p[:, 2].max()), int(sum(len(x[2]) for x in g)))


def sub_meshes(packs, meta):
    """Every top-detail mesh of a meta mesh: [(positions, uv, triangles, material name or None)]."""
    e = packs.geom.get(meta)
    if e is None or e[1] != 'meta':
        return []
    blob = bytes(e[2])
    found = []
    for s in e[3]:
        if s[4] != native_geom.STREAM:
            continue
        at = blob.find(s[3])
        if at < 0:
            continue
        L = struct.unpack_from('<I', blob, at + 16)[0]
        mname = blob[at + 20:at + 20 + L].decode('latin1')
        found.append((at, mname, s))
    found.sort()
    out = []
    for k, (at, mname, s) in enumerate(found):
        lod = re.search(r'\.lod(\d+)$', mname)
        if lod and lod.group(1) != '0':
            continue
        if re.search(r'(^|[._])(collision|physics|bo_|occluder)', mname):
            continue
        d = native_geom._seg(e[0], s)
        n = struct.unpack_from('<i', d, 0)[0]
        got = None
        for es, count in ((2, 26), (4, 26), (2, 28), (4, 28)):
            p = 4 + n * es
            if p + count * 8 > len(d):
                continue
            t = struct.unpack_from(f'<{count}Q', d, p)
            if t[0] != count * 8 or any(t[i + 2] != t[i] + t[i + 1] for i in range(0, count - 2, 2)) or not t[9] or not t[5]:
                continue
            nv = t[9] // 12
            pos = np.frombuffer(d, '<f4', nv * 3, p + t[8]).reshape(nv, 3)
            uv = np.frombuffer(d, '<f4', nv * 2, p + t[4]).reshape(nv, 2)
            idx = np.frombuffer(d, '<u2' if es == 2 else '<u4', n, 4).astype(np.int32)
            idx = idx[:len(idx) // 3 * 3].reshape(-1, 3)
            if len(idx) and idx.max() < nv:
                got = (pos.copy(), uv.copy(), idx)
            break
        if got is None:
            continue
        end = found[k + 1][0] if k + 1 < len(found) else len(blob)
        mat = None
        for i in range(at + 16, max(at + 16, end - 15)):
            nm = packs.by_id.get(blob[i:i + 16])
            if nm and nm != mname and nm != meta and packs.diffuse(nm):
                mat = nm
                break
        out.append(got + (mat,))
    return out


if __name__ == '__main__':
    pf, packs = Prefabs(), pd.Packs(r'C:\Users\tjgg2\cwe_fb2\r127\flora_cache')
    print('# prefab\tx0\ty0\tx1\ty1\tzmin\tzmax\ttriangles\tparts')
    for name in sys.argv[1:]:
        if name not in pf.defs:
            print(f'{name}\tNOT A PREFAB')
            continue
        ft = pf.foot(name, packs)
        if ft is None:
            print(f'{name}\tNO MESH ({len(pf.parts(name))} parts)')
            continue
        (x0, y0, x1, y1), z0, z1, tris = ft
        print(f'{name}\t{x0:.2f}\t{y0:.2f}\t{x1:.2f}\t{y1:.2f}\t{z0:.2f}\t{z1:.2f}\t{tris}\t{len(pf.parts(name))}')
