"""A flora patch for the offline preview (R-127): one ground role's flora, scattered by the engine's count rule over a square
of ground, with the game's own meshes and diffuse textures, as files a Blender script draws (patch_render.py).

    python -I tools/assets/flora/patch_data.py <out dir> --role meadow_grass [--mix] [--size 40] [--seed 7]
    python -I tools/assets/flora/patch_data.py <out dir> --scene <scene.xscene> --layer ng_meadow_grass

--role builds the role's layer as the builder does with vc11's switches (native_ground.role_opt; --mix adds --meadow-mix);
--scene reads a built world's (or a native scene's) own layer. Writes <out>/patch.json (instances: mesh, x, y, yaw, scale,
albedo; meshes; textures), <out>/mesh_<name>.npz (positions, uv, triangles) and <out>/tex_<name>.png (RGBA).

What it is: the kinds, their share, sizes, tones and count -- PLACE_C x density^2 instances a km2 (native_ground.PLACE_C,
measured), uniform over the square, a variation picked by its multiplier, one uniform size between size_min and size_max.
What it is not: the engine's own placement pattern, its grass shader, wind, light or fog. A composition proof, not a look proof.
"""
import argparse
import json
import math
import os
import re
import struct
import sys
import xml.etree.ElementTree as ET

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..', '..', 'world'))
sys.path.insert(0, os.path.join(HERE, '..', '..', 'baker'))
import native_geom  # noqa: E402
import tpac  # noqa: E402

GAME = r'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\Modules'
MODULES = ('Native', 'SandBoxCore', 'SandBox', 'NavalDLC')
PLACE_C = 150.0
RAW = b'R8G8B8A8_UNORM'
SHARED = ('grass', 'flora_grass_noise', 'plain_blue', 'white', 'black', 'none')   # the flora shader's own maps
VC11 = ('MEADOW_NATIVE', 'NO_DESERT_ROCK', 'NO_NORD_ROCK', 'FLORA_COUNT')


def kinds():
    """{flora kind: {season: [(parts [(mesh name, material)], multiplier)]}} from every module's flora_kinds.xml. A variation's
    parts are its meshes of its top detail: a tree's 'x.0.lod0' (bark) and 'x.1.lod0' (leaves); grass's one mesh."""
    out = {}
    for m in MODULES:
        p = os.path.join(GAME, m, 'ModuleData', 'flora_kinds.xml')
        if not os.path.exists(p):
            continue
        for k in ET.parse(p).getroot().iter('flora_kind'):
            ss = {}
            for sk in k.iter('seasonal_kind'):
                vs = []
                for v in sk.iter('flora_variation'):
                    ms = [(x.get('name'), x.get('material')) for x in v.iter('mesh')]
                    if ms:
                        lod = lambda n: int((re.search(r'\.lod(\d+)$', n) or [0, 0])[1])   # noqa: E731
                        top = lod(ms[0][0])
                        vs.append(([x for x in ms if lod(x[0]) == top], float(v.get('density_multiplier', 1))))
                ss[sk.get('season')] = vs
            out.setdefault(k.get('name'), ss)
    return out


def layer_entries(xml, season):
    body = re.search(r'<%s\b.*?</%s>' % (season, season), xml, re.S)
    out = []
    for t in re.findall(r'<mesh ([^>]*)/>', body.group(0) if body else ''):
        a = dict(re.findall(r'(\w+)="([^"]*)"', t))
        f = lambda k: [float(v) for v in a[k].split(',')]   # noqa: E731
        out.append(dict(name=a['name'], density=float(a['density']), seed=int(a.get('seed_index', 0)), size_min=f('size_min'),
                        size_max=f('size_max'), albedo=f('albedo_multiplier')))
    tex = re.search(r'<texture type="diffusemap" name="([^"]*)"', body.group(0) if body else '')
    return out, tex.group(1) if tex else None


def role_layer(role, mix):
    import native_ground as ng
    for k in VC11:
        getattr(ng, k)[0] = True
    ng.MEADOW_MIX[0] = bool(mix)
    _, sid, lname, opt = next(r for r in ng.ROLES if r[0] == role)
    return ng.transform_layer(ng.source_layer(GAME, sid, lname)['xml'], role, ng.role_opt(role, opt), GAME, flat=False)


def scene_layer(path, layer):
    text = open(path, encoding='utf-8', errors='replace').read()
    a = text.find('<layers'); b = text.find('</layers>', a)
    m = re.search(r'<layer name="%s"\s*>.*?</layer>' % re.escape(layer), text[a:b], re.S)
    if not m:
        raise SystemExit(f'no layer {layer} in {path}')
    return m.group(0)


# ------------------------------------------------------------------------------------------------------- packs

def raw_read(e, level):
    """A mip of an uncompressed RGBA texture (h, w, 4); a level above the package's first stored one is served from that one."""
    off, size, stored = e['segs'][0]
    with open(e['file'], 'rb') as fh:
        fh.seek(off)
        raw = fh.read(stored)
    chain = tpac.lz4_block(raw, size) if stored != size else raw
    dims = [(max(1, e['w'] >> k), max(1, e['h'] >> k)) for k in range(e['mips'])]
    sizes = [w * h * 4 for w, h in dims]
    first = 0
    while first < e['mips'] - 1 and sum(sizes[first:]) > size:
        first += 1
    level = max(level, first)
    o = sum(sizes[first:level])
    w, h = dims[level]
    return np.frombuffer(chain, np.uint8, w * h * 4, o).reshape(h, w, 4)


class Packs:
    """Asset names and ids from the packs' header tables: a material's diffuse texture, a mesh with its uv."""

    def __init__(self, cache):
        self.geom = native_geom.index(os.path.join(cache, 'geom_index.pkl'))
        self.by_id, self.meta_of = {}, {}
        roots = [os.path.join(GAME, m, 'AssetPackages') for m in ('Native', 'SandBoxCore', 'SandBox', 'CustomBattle', 'NavalDLC')]
        self.tex = {}
        base = tpac.FORMATS
        tpac.FORMATS = base + (RAW,)   # (the optimised grass atlas is uncompressed: tpac.textures skips a format it does not list)
        for r in roots:
            for f in sorted(os.listdir(r)) if os.path.isdir(r) else []:
                if not f.endswith('.tpac'):
                    continue
                path = os.path.join(r, f)
                with open(path, 'rb') as fh:
                    h = fh.read(0x24)
                    n, size = struct.unpack_from('<II', h, 24)
                    t = fh.read(size)
                p = 0
                for _ in range(n):
                    guid = t[p + 16:p + 32]; p += 36
                    L = struct.unpack_from('<I', t, p)[0]; p += 4
                    name = t[p:p + L].decode('latin1'); p += L
                    M = struct.unpack_from('<Q', t, p)[0]; p += 8
                    self.by_id.setdefault(guid, name)
                    self.meta_of.setdefault(name, []).append(t[p:p + M])
                    p += M + 8
                    S = struct.unpack_from('<i', t, p)[0]; p += 4 + S * 69
                    D = struct.unpack_from('<i', t, p)[0]; p += 4 + D * 48
                for k, v in tpac.textures(path).items():
                    self.tex.setdefault(k, v)
        tpac.FORMATS = base

    def material_textures(self, material):
        """Texture names a material's record refers to, in record order."""
        out = []
        for md in self.meta_of.get(material, ()):
            for i in range(0, max(0, len(md) - 15)):
                n = self.by_id.get(md[i:i + 16])
                if n is not None and n in self.tex and n not in out and n != material:
                    out.append(n)
        return out

    def diffuse(self, material):
        ts = self.material_textures(material)
        for t in ts:
            if re.search(r'(_d|_diffuse)$', t):
                return t
        # (no _d name: the optimised grass atlas 'flora_grass_a_big_opt'. Not the shader's shared maps or a distance field.)
        plain = [t for t in ts if t not in SHARED and not re.search(r'_(n|s|h|nm|normal|spec|specular|vector|sdf|detail\w*)$', t)]
        if not plain and material in self.tex:
            return material          # (the ferns' material 'grass' draws the texture of its own name)
        return (plain or [None])[0]

    def mesh(self, name):
        """(positions (n, 3), uv (n, 2), triangles (m, 3)) of one mesh by its own name ('x' or 'x.lod4': the meta mesh x)."""
        meta = name.split('.')[0]   # ('x.lod4', and the shrubs' and rocks' 'x.0.lod0', 'x.4': meshes of the meta mesh x)
        e = self.geom.get(meta)
        if e is None or e[1] != 'meta':
            return None
        best = None
        for s in e[3]:
            if s[4] != native_geom.STREAM:
                continue
            at = e[2].find(s[3])
            L = struct.unpack_from('<I', e[2], at + 16)[0] if at >= 0 else 0
            mname = e[2][at + 20:at + 20 + L].decode('latin1') if at >= 0 else meta
            if mname != name and best is not None:
                continue
            d = native_geom._seg(e[0], s)
            n = struct.unpack_from('<i', d, 0)[0]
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
                    if mname == name:
                        return got
                    best = best or got
                break
        return best

    def texture_png(self, name, path, max_px=1024):
        e = self.tex[name]
        lvl = 0
        while lvl < e['mips'] - 1 and max(e['w'], e['h']) >> lvl > max_px:
            lvl += 1
        a = raw_read(e, lvl) if e['fmt'] == RAW.decode() else tpac.read(e, lvl)
        if a.ndim == 2:
            a = np.stack([a, a, a, np.full_like(a, 255)], -1)
        if a.shape[2] == 3:
            a = np.concatenate([a, np.full(a.shape[:2] + (1,), 255, a.dtype)], -1)
        Image.fromarray(a[..., :4].astype(np.uint8), 'RGBA').save(path)
        al = a[..., 3].astype(np.float32) / 255
        w = np.maximum(al.sum(), 1e-6)
        return [float((a[..., c].astype(np.float32) * al).sum() / w) for c in range(3)], float(al.mean())


# ------------------------------------------------------------------------------------------------------- the patch

def build(out, xml, season, size, seed, cache, label, drifts=None, more=(), base_where=None, props=(), flat_props=(), road=None, views=None, water=None, kind_inst=(), prefab_inst=(), asset_inst=()):
    """drifts: (layer xml, share, wavelength m): a second layer's entries, placed only where a slow noise is in its top share
    (native_ground's own value noise, as land_growth_build.paint lays --meadow-mix's flower drifts)."""
    os.makedirs(out, exist_ok=True)
    entries, ground = layer_entries(xml, season)
    for e in entries:
        e['where'] = base_where
    for xml_, where_ in more:   # (further layers, each where its own rule says)
        for e in layer_entries(xml_, season)[0]:
            e['where'] = where_
            entries.append(e)
    if drifts:
        import native_ground as ng
        thr = ng.noise_quantile(1.0 - drifts[1], octaves=1)
        where = lambda x, y: ng.vnoise(np.asarray(x) + 5000.0, np.asarray(y) + 5000.0, drifts[2], 4127) > thr   # noqa: E731
        for e in layer_entries(drifts[0], season)[0]:
            e['where'] = where
            entries.append(e)
    fk, packs = kinds(), Packs(cache)
    rng = np.random.default_rng(seed)
    meshes, textures, inst, table = {}, {}, [], []

    def tex_of(material):
        t = packs.diffuse(material)
        if t and t not in textures:
            mean, cover = packs.texture_png(t, os.path.join(out, f'tex_{t}.png'))
            textures[t] = dict(file=f'tex_{t}.png', mean=mean, alpha_cover=cover)
        return t

    for e in entries:
        var = (fk.get(e['name']) or {}).get(season) or []
        usable = []
        for parts, mult in var:
            for mname, material in parts:
                if mname not in meshes:
                    g = packs.mesh(mname)
                    if g is None:
                        meshes[mname] = None
                    else:
                        np.savez(os.path.join(out, f'mesh_{mname}.npz'), pos=g[0], uv=g[1], tri=g[2])
                        meshes[mname] = dict(file=f'mesh_{mname}.npz', texture=tex_of(material), material=material, tris=int(len(g[2])),
                                             height=float(g[0][:, 2].max()), radius=float(np.abs(g[0][:, :2]).max()))
            got = [m for m, _ in parts if meshes[m] is not None]
            if got:
                usable.append((got, mult))
        dm = sum(m for _, m in usable) / len(usable) if usable else 0.0
        n = int(round(PLACE_C * e['density'] ** 2 * dm * size * size / 1e6))
        table.append(dict(kind=e['name'], density=e['density'], instances=n, albedo=e['albedo'], size=[e['size_min'][0], e['size_max'][0]],
                          meshes=[m for g, _ in usable for m in g], missing=[m for ps, _ in var for m, _ in ps if meshes.get(m) is None]))
        if not usable:
            continue
        w = np.array([m for _, m in usable]); w = w / w.sum()
        placed = 0
        for _ in range(n):
            group = usable[int(rng.choice(len(usable), p=w))][0]
            t = float(rng.random())
            x_, y_ = float(rng.random() * size), float(rng.random() * size)
            if e['where'] is not None and not bool(e['where'](x_, y_)):
                continue
            placed += 1
            s = [e['size_min'][k] + t * (e['size_max'][k] - e['size_min'][k]) for k in range(3)]
            yaw = float(rng.random() * 6.2832)
            for mname in group:
                inst.append([mname, x_, y_, yaw, s[0], s[1], s[2], *e['albedo']])
        table[-1]['instances'] = placed
        table[-1]['drift'] = e['where'] is not None
    # kind_inst: [(flora kind, variation, x, y, yaw, scale)]: single plants at their own places (hedge_kit's bushes), every part of the variation
    for kname, kv, x_, y_, yaw, sc in kind_inst:
        var = (fk.get(kname) or {}).get(season) or []
        if not var:
            continue
        parts, _ = var[kv % len(var)]
        for mname, material in parts:
            if mname not in meshes:
                g = packs.mesh(mname)
                if g is None:
                    meshes[mname] = None
                else:
                    np.savez(os.path.join(out, f'mesh_{mname}.npz'), pos=g[0], uv=g[1], tri=g[2])
                    meshes[mname] = dict(file=f'mesh_{mname}.npz', texture=tex_of(material), material=material, tris=int(len(g[2])),
                                         height=float(g[0][:, 2].max()), radius=float(np.abs(g[0][:, :2]).max()))
            if meshes[mname] is not None:
                inst.append([mname, x_, y_, yaw, sc, sc, sc, 1.0, 1.0, 1.0])
    # prefab_inst: [(native prefab, x, y, z, yaw, scale)]: every top-detail mesh of the prefab and its children, each with its
    # material's diffuse texture (tools/assets/prefab_shapes.py)
    if prefab_inst:
        sys.path.insert(0, os.path.join(HERE, '..'))
        import prefab_shapes
        pfs = prefab_shapes.Prefabs(GAME)
        geo = {}
        for name, x_, y_, z_, yaw, sc in prefab_inst:
            if name not in geo:
                geo[name] = []
                for k_, (pos, uv, tri, mat) in enumerate(pfs.geometry(name, packs)):
                    key = f'{name}#{k_}'
                    np.savez(os.path.join(out, f'mesh_{name}_{k_}.npz'), pos=pos, uv=uv, tri=tri)
                    meshes[key] = dict(file=f'mesh_{name}_{k_}.npz', texture=tex_of(mat) if mat else None, material=mat or '', tris=int(len(tri)),
                                       height=float(pos[:, 2].max()), radius=float(np.abs(pos[:, :2]).max()), opaque=True)
                    geo[name].append(key)
            for key in geo[name]:
                inst.append([key, x_, y_, yaw, sc, sc, sc, 1.0, 1.0, 1.0, z_])
    # asset_inst: [(run-time asset json, x, y, z, yaw)]: a CustomAssets model (tools/assets/models), each part with its native
    # material's diffuse texture, flat-shaded as its own normals are
    for path, x_, y_, z_, yaw in asset_inst:
        aj = json.load(open(path, encoding='utf-8'))
        for k_, part in enumerate(aj['parts']):
            key = f"{aj['name']}#{k_}"
            if key not in meshes:
                pos = np.asarray(part['v'], np.float32).reshape(-1, 3)
                uv = np.asarray(part['uv'], np.float32).reshape(-1, 2)
                tri = np.asarray(part['i'], np.int32).reshape(-1, 3)
                np.savez(os.path.join(out, f"mesh_{aj['name']}_{k_}.npz"), pos=pos, uv=uv, tri=tri)
                mat = next((m for m in [part['material']] + list(part.get('fallbacks') or []) if packs.diffuse(m)), None)
                meshes[key] = dict(file=f"mesh_{aj['name']}_{k_}.npz", texture=tex_of(mat) if mat else None, material=mat or '', tris=int(len(tri)),
                                   height=float(pos[:, 2].max()), radius=float(np.abs(pos[:, :2]).max()), opaque=True, flat=True)
            inst.append([key, x_, y_, yaw, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, z_])
    # props: [(rock prefab, x, y, yaw, scale, z of its pivot over the patch's flat ground)], drawn with the texture rock_shapes.tsv names
    rock_tex = {}
    with open(os.path.join(HERE, '..', '..', 'world', 'rock_shapes.tsv'), encoding='utf-8') as fh:
        for line in fh:
            if line.strip() and not line.startswith('#'):
                c = line.rstrip(chr(10)).split(chr(9))
                rock_tex[c[0]] = c[5] if len(c) > 5 else ''
    for name, x_, y_, yaw, sc, z_ in props:
        if name not in meshes:
            g = packs.mesh(name)
            t = rock_tex.get(name) or None
            if t and t not in textures:
                mean, cover = packs.texture_png(t, os.path.join(out, f'tex_{t}.png'))
                textures[t] = dict(file=f'tex_{t}.png', mean=mean, alpha_cover=cover)
            np.savez(os.path.join(out, f'mesh_{name}.npz'), pos=g[0], uv=g[1], tri=g[2])
            meshes[name] = dict(file=f'mesh_{name}.npz', texture=t, material='', tris=int(len(g[2])), height=float(g[0][:, 2].max()),
                                radius=float(np.abs(g[0][:, :2]).max()), opaque=True)
        inst.append([name, x_, y_, yaw, sc, sc, sc, 1.0, 1.0, 1.0, z_])
    # flat_props: [(mesh, texture, x, y, yaw, scale x, scale y, z)]: flat alpha meshes that lie on the ground (native's puddles), drawn wet
    for name, t, x_, y_, yaw, sx_, sy_, z_ in flat_props:
        if name not in meshes:
            g = packs.mesh(name)
            if t not in textures:
                mean, cover = packs.texture_png(t, os.path.join(out, f'tex_{t}.png'))
                textures[t] = dict(file=f'tex_{t}.png', mean=mean, alpha_cover=cover, wet=True)
            np.savez(os.path.join(out, f'mesh_{name}.npz'), pos=g[0], uv=g[1], tri=g[2])
            meshes[name] = dict(file=f'mesh_{name}.npz', texture=t, material='', tris=int(len(g[2])), height=0.0, radius=float(np.abs(g[0][:, :2]).max()))
        inst.append([name, x_, y_, yaw, sx_, sy_, 1.0, 1.0, 1.0, 1.0, z_])
    baked = None
    if road:
        # road: (road texture, cover(X, Y) -> 0..1): the patch's ground painted as the builder blends a way's cover over the
        # land's texture, one image over the patch at 4 cm a pixel (both textures tiled every 4 m, as the plain ground is)
        rt, cover_fn = road
        n = int(size / 0.04)
        g_ = (np.arange(n) + 0.5) * size / n
        X_, Y_ = np.meshgrid(g_, g_)
        c_ = np.clip(cover_fn(X_, Y_), 0.0, 1.0)[..., None]
        tiles = []
        for t in (ground, rt):
            packs.texture_png(t, os.path.join(out, f'tex_{t}.png'))
            im = np.asarray(Image.open(os.path.join(out, f'tex_{t}.png')).convert('RGB'), np.float32)
            u = ((X_ / 4.0) % 1.0 * im.shape[1]).astype(int) % im.shape[1]
            v = ((1.0 - (Y_ / 4.0) % 1.0) * im.shape[0]).astype(int) % im.shape[0]
            tiles.append(im[v, u])
        img = tiles[0] * (1 - c_) + tiles[1] * c_
        Image.fromarray(img[::-1].astype(np.uint8)).save(os.path.join(out, 'ground_baked.png'))
        baked = 'ground_baked.png'
    gtex = None
    if ground and ground in packs.tex:
        mean, _ = packs.texture_png(ground, os.path.join(out, f'tex_{ground}.png'))
        textures[ground] = dict(file=f'tex_{ground}.png', mean=mean, alpha_cover=1.0)
        gtex = ground
    json.dump(dict(label=label, season=season, size=size, seed=seed, ground=gtex, ground_baked=baked, views=views, water=water, meshes=meshes, textures=textures, instances=inst, table=table),
              open(os.path.join(out, 'patch.json'), 'w', encoding='utf-8'))
    tris = sum(meshes[i[0]]['tris'] for i in inst)
    if props:
        print(f'  and {len(props)} rocks')
    print(f'{label}: {sum(r["instances"] for r in table)} plants ({len(inst)} mesh parts) on {size:.0f} x {size:.0f} m ({len(inst) / size / size:.2f} a m2), {tris} triangles at top detail; ground {gtex}')
    for r in table:
        print(f"  {r['kind']:34s} d {r['density']:6.2f}  {r['instances']:5d}  size {r['size'][0]:.2f}-{r['size'][1]:.2f}  albedo "
              + ', '.join(f'{v:.2f}' for v in r['albedo']) + ('  (in drifts)' if r.get('drift') else '') + (f"  MISSING {r['missing']}" if r['missing'] else ''))


def road_scene(a):
    """A road (native_ground.WAYS['road']: carriageway, worn margin, short verge) through meadow, with a hollow 16 m ahead: as
    rm89vc11 lays it (off), or with --road-kit (on): the fringe by road_kit.fringe, the puddles by road_kit.puddles themselves."""
    import native_ground as ng
    import road_kit as rk
    on = a.road_scene == 'on'
    for k in VC11:
        getattr(ng, k)[0] = True
    S = a.size
    cx = S / 2
    ch, cw, mh, mw, vh, _, keep = ng.WAYS['road']

    def cover(X, Y):
        d = np.abs(np.asarray(X, np.float64) - cx)
        edge = (ng.noise_cdf(ng.vnoise(np.asarray(X) + 900.0, np.asarray(Y) + 900.0, 4.0, 97), 1) - 0.5) * 0.9   # (a soft, uneven edge, as the 1.59 m texels blend it)
        c = np.clip((ch + 0.4 + edge - d) / 0.8, 0.0, 1.0) * cw
        return np.maximum(c, np.clip((mh + 0.5 + edge - d) / 1.0, 0.0, 1.0) * mw)

    g = np.arange(0.25, S, 0.5)
    X, Y = np.meshgrid(g, g)
    d = np.abs(X - cx)
    tot = cover(X, Y)
    thin = ng.noise_cdf(ng.vnoise(X + 300.0, Y + 300.0, 1.2, 55), 1) < keep
    masks = {'short_grass': (d < vh) & (tot < 0.5) & thin, 'meadow_grass': d >= vh}
    if on:
        masks[ng.ROAD_VERGE] = rk.fringe((d < vh + rk.FRINGE_OUT).astype(np.float32), tot, np.ones(X.shape, bool),
                                         ng.noise_cdf(ng.vnoise(X, Y, rk.FRINGE_RUN, 4131), 1))

    def where(role):
        m = masks[role]
        return lambda x, y: bool(m[min(int(y * 2), m.shape[0] - 1), min(int(x * 2), m.shape[1] - 1)])

    def xml_of(role):
        if role in ng.EXTRA_FLORA:
            d_ = ng.EXTRA_FLORA[role]
            return ng.transform_layer(ng.source_layer(GAME, *d_['src'])['xml'], role, d_['opt'], GAME, flat=False)
        _, sid, lname, opt = next(r for r in ng.ROLES if r[0] == role)
        return ng.transform_layer(ng.source_layer(GAME, sid, lname)['xml'], role, ng.role_opt(role, opt), GAME, flat=False)

    flat_props = []
    if on:
        ground = lambda x, y: 50.0 - 0.35 * max(0.0, 1.0 - ((y - 16.0) / 24.0) ** 2)   # noqa: E731  (the hollow)
        seg = dict(id=a.seed, tier=2, flags=[], pts=[(cx, float(y)) for y in range(-40, int(S) + 41, 10)])
        for n, x_, y_, z_, roll, pitch, yaw, sx_, sy_ in rk.puddles([seg], ground):
            if 0.0 < y_ < S:
                flat_props.append((n, 'puddles_d', x_, y_, yaw, sx_, sy_, rk.LIFT))
    more = [(xml_of(r), where(r)) for r in masks if r != 'meadow_grass']
    _, sid, lname, _ = next(r for r in ng.ROLES if r[0] == 'road')
    rtex = a.road_tex or layer_entries(ng.source_layer(GAME, sid, lname)['xml'], a.season)[1]
    print(f"road scene ({a.road_scene}): road texture {rtex}" + (f", fringe {int(masks[ng.ROAD_VERGE].sum() / 4)} m2 of {int(((d < vh + rk.FRINGE_OUT) & (tot < rk.FRINGE_COVER)).sum() / 4)}, {len(flat_props)} puddles" if on else ''))
    build(a.out, xml_of('meadow_grass'), a.season, S, a.seed, a.cache, 'a road ' + ('with --road-kit' if on else '(vc11)'), more=more,
          base_where=where('meadow_grass'), flat_props=flat_props, road=(rtex, cover),
          views=[('eye', (cx - 0.6, 1.5, 1.7), 84.0, 0.0), ('hollow', (cx - 3.2, 6.0, 1.7), 72.0, -14.0)])


def farm_scene(a):
    """A farmstead (land_growth_build.KITS: the house and its two huts) on pasture, its front to the camera: as rm89vc11 builds it
    (off) or with --land-growth-farm-yard (on): YARD_KITS' pieces in the kit's own frame, seated as _seat seats a lying piece."""
    import land_growth_build as lgb
    import native_ground as ng
    on = a.farm_scene == 'on'
    kit_name = a.farm_kit
    for k in VC11:
        getattr(ng, k)[0] = True
    S = a.size
    ox, oy, rot = S / 2, 30.0, math.pi                               # (the kit's +y, its front, towards the camera)
    c_, s_ = math.cos(rot), math.sin(rot)
    rows = [(pf, dx, dy, yw, False) for pf, dx, dy, yw in lgb.KITS[kit_name]] + ([(pf, dx, dy, yw, True) for pf, dx, dy, yw in lgb.YARD_KITS[kit_name]] if on else [])
    prefab_inst, polys, discs = [], [], []
    for pf, dx, dy, yw, yard in rows:
        x_, y_, yaw = ox + c_ * dx - s_ * dy, oy + s_ * dx + c_ * dy, rot + math.radians(yw)
        z_ = -lgb.LIE_SINK * lgb._scale(pf) if lgb._lies(pf) else -0.1   # (_seat on flat ground)
        prefab_inst.append((lgb._base(pf), x_, y_, z_, yaw, lgb._scale(pf)))
        polys.append(lgb._piece_poly(pf, x_, y_, yaw, grow=0.3))
        q_ = lgb._piece_poly(pf, x_, y_, yaw)
        discs.append((float(q_.mean(0)[0]), float(q_.mean(0)[1]), float(np.hypot(*(q_ - q_.mean(0)).T).max()) + (lgb.YARD_RING if yard else lgb.YARD)))
    g = np.arange(0.25, S, 0.5)
    X, Y = np.meshgrid(g, g)
    free = np.ones(X.shape, bool)
    import nav_obstacles as nob
    pts = np.stack([X.ravel(), Y.ravel()], 1)
    for q in polys:
        free &= (nob._dist(pts, q) > 0.0).reshape(X.shape)
    # the painted yard (land_growth_build.paint): inside a piece's disc no flora, trodden earth at 0.6 over the grass
    for dx_, dy_, dr_ in discs:
        free &= np.hypot(X - dx_, Y - dy_) > dr_

    def yard_cover(Xq, Yq):
        d_ = np.min([np.hypot(np.asarray(Xq) - dx_, np.asarray(Yq) - dy_) - dr_ for dx_, dy_, dr_ in discs], axis=0)
        edge = (ng.noise_cdf(ng.vnoise(np.asarray(Xq) + 700.0, np.asarray(Yq) + 700.0, 3.0, 91), 1) - 0.5) * 1.6
        return np.clip((edge - d_) / 1.6, 0.0, 1.0) * 0.6
    _, sid_s, lname_s, _ = next(r for r in ng.ROLES if r[0] == 'base_soil')
    soil = layer_entries(ng.source_layer(GAME, sid_s, lname_s)['xml'], a.season)[1]

    def where(x, y):
        return bool(free[min(int(y * 2), free.shape[0] - 1), min(int(x * 2), free.shape[1] - 1)])
    _, sid, lname, opt = next(r for r in ng.ROLES if r[0] == 'short_grass')
    xml = ng.transform_layer(ng.source_layer(GAME, sid, lname)['xml'], 'short_grass', ng.role_opt('short_grass', opt), GAME, flat=False)
    build(a.out, xml, a.season, S, a.seed, a.cache, f'a {kit_name} ' + ('with --land-growth-farm-yard' if on else '(vc11)'), base_where=where,
          prefab_inst=prefab_inst, road=(soil, yard_cover),
          views=[('front', (ox - 5.0, 4.0, 1.7), 87.0, 4.0), ('yard', (ox - 26.0, oy + 24.0, 1.7), 87.0, -122.0)])


def lane_scene(a):
    """A land-growth lane (painted as a track: carriageway, worn margin, short verge) through pasture and meadow: as rm89vc11
    lays it (off) or with --lane-hedges (on): the bushes hedge_kit.rows itself plants along it."""
    import hedge_kit as hk
    import native_ground as ng
    on = a.lane_scene == 'on'
    for k in VC11:
        getattr(ng, k)[0] = True
    S = a.size
    cx = S / 2
    ch, cw, mh, mw, vh, _, keep = ng.WAYS['track']

    def cover(X, Y):
        d = np.abs(np.asarray(X, np.float64) - cx)
        edge = (ng.noise_cdf(ng.vnoise(np.asarray(X) + 900.0, np.asarray(Y) + 900.0, 4.0, 97), 1) - 0.5) * 0.7
        c = np.clip((ch + 0.4 + edge - d) / 0.8, 0.0, 1.0) * cw
        return np.maximum(c, np.clip((mh + 0.5 + edge - d) / 1.0, 0.0, 1.0) * mw)

    g = np.arange(0.25, S, 0.5)
    X, Y = np.meshgrid(g, g)
    d = np.abs(X - cx)
    tot = cover(X, Y)
    thin = ng.noise_cdf(ng.vnoise(X + 300.0, Y + 300.0, 1.2, 55), 1) < keep
    masks = {'short_grass': ((d < vh) & (tot < 0.5) & thin) | ((X < cx) & (d >= vh)), 'meadow_grass': (X >= cx) & (d >= vh)}

    def where(role):
        m = masks[role]
        return lambda x, y: bool(m[min(int(y * 2), m.shape[0] - 1), min(int(x * 2), m.shape[1] - 1)])

    def xml_of(role):
        _, sid, lname, opt = next(r for r in ng.ROLES if r[0] == role)
        return ng.transform_layer(ng.source_layer(GAME, sid, lname)['xml'], role, ng.role_opt(role, opt), GAME, flat=False)

    kind_inst = []
    if on:
        seg = dict(id=f'lg_{a.seed}', tier=3, flags=['land_growth', 'lane'], pts=[(cx, float(y)) for y in range(-60, int(S) + 61, 10)])
        # (the pasture on the left ends 34 m ahead: a gateway there, by the rule's own land_class test)
        for kname, kv, f in hk.rows([seg], lambda x, y: 0.0, lambda s_: ng.WAYS[ng.way_kind(s_)][4],
                                    land_class=lambda x, y: 1 if (x < cx and y > 34.0) else 0):
            if -20.0 < f[13] < S + 60.0:
                kind_inst.append((kname, kv, f[12], f[13], math.atan2(f[1], f[0]), f[10]))
    _, sid, lname, _ = next(r for r in ng.ROLES if r[0] == 'road')
    rtex = a.road_tex or layer_entries(ng.source_layer(GAME, sid, lname)['xml'], a.season)[1]
    build(a.out, xml_of('meadow_grass'), a.season, S, a.seed, a.cache, 'a lane ' + ('with --lane-hedges' if on else '(vc11)'),
          more=[(xml_of('short_grass'), where('short_grass'))], base_where=where('meadow_grass'), road=(rtex, cover), kind_inst=kind_inst,
          views=[('eye', (cx, 1.5, 1.7), 86.0, 0.0), ('field', (cx - 16.0, 6.0, 1.7), 87.0, -32.0)])


def bank_scene(a):
    """A meadow that falls gently (0.12 m a m) into still water 15 m ahead: as rm89vc11 dresses it (off: lawn to the water and
    countryside.py's lone reed every 12 m) or with --bank-kit (on): the reed beds laid by bank_kit.reed_band itself."""
    import bank_kit as bk
    import native_ground as ng
    on = a.bank_scene == 'on'
    for k in VC11:
        getattr(ng, k)[0] = True
    S = a.size
    edge = 15.0
    g = np.arange(0.25, S, 0.5)
    X, Y = np.meshgrid(g, g)
    depth = (Y - edge) * 0.12
    under = depth > -0.1
    masks = {'meadow_grass': ~under}
    lone = [(x_, edge - 2.0) for x_ in np.arange(3.0, S, 12.0)]
    masks['lone'] = np.zeros(X.shape, bool)
    for lx, ly in lone:
        masks['lone'] |= np.hypot(X - lx, Y - ly) < 0.4
    if on:
        masks[ng.BANK_REEDS] = bk.reed_band(under, depth, np.full(X.shape, 6.8), ng.noise_cdf(ng.vnoise(X, Y, bk.BED, 4133 + a.seed), 1), 0.5,
                                            vary=ng.noise_cdf(ng.vnoise(X, Y, bk.VARY, 4135 + a.seed), 1), clump=ng.noise_cdf(ng.vnoise(X, Y, bk.CLUMP, 4137 + a.seed), 1))

    def where(role):
        m = masks[role]
        return lambda x, y: bool(m[min(int(y * 2), m.shape[0] - 1), min(int(x * 2), m.shape[1] - 1)])

    def xml_of(role):
        if role == 'lone':
            return ng.transform_layer(ng.source_layer(GAME, 'battle_terrain_021', 'fora')['xml'], 'lone',
                                      {'only_extra': True, 'meshes_extra': [('flora_reed_a', 180.0, None, 0.80, 1.40)]}, GAME, flat=False)
        if role in ng.EXTRA_FLORA:
            d_ = ng.EXTRA_FLORA[role]
            return ng.transform_layer(ng.source_layer(GAME, *d_['src'])['xml'], role, d_['opt'], GAME, flat=False)
        _, sid, lname, opt = next(r for r in ng.ROLES if r[0] == role)
        return ng.transform_layer(ng.source_layer(GAME, sid, lname)['xml'], role, ng.role_opt(role, opt), GAME, flat=False)

    more = [(xml_of(r), where(r)) for r in masks if r != 'meadow_grass']
    if on:
        m = masks[ng.BANK_REEDS]
        print(f"bank scene (on): reed bed {int(m.sum() / 4)} m2 on {S:.0f} m of bank, {int((m & under).sum() / 4)} m2 of it in the shallows")
    build(a.out, xml_of('meadow_grass'), a.season, S, a.seed, a.cache, 'a bank ' + ('with --bank-kit' if on else '(vc11)'), more=more,
          base_where=where('meadow_grass'), water=dict(y0=edge - 0.8),
          views=[('eye', (S / 2, 1.5, 1.7), 86.0, 0.0), ('along', (3.0, edge - 5.5, 1.7), 86.0, -72.0)])


def wood_edge_scene(a):
    """The stems raster of a wood whose rim starts 22 m from the camera's edge and closes 50 m further (nature_woods.WOOD_EDGE's
    ramp), painted by nature_woods' own rules (masks, margin, the floor under a closing canopy) on a 1 m grid; meadow in front."""
    import native_ground as ng
    import nature_woods as nw
    on = a.wood_edge_scene != 'off'
    ng.wood_margin_bushes(a.wood_edge_scene == 'bushes')
    for k in VC11:
        getattr(ng, k)[0] = True
    ng.MEADOW_MIX[0] = ng.WOOD_EDGE[0] = on
    S = a.size
    sp = 12.72
    n = int(S / sp) + 3
    ramp = np.clip((np.arange(n) * sp - 22.0) / 50.0, 0, 1) * nw.TARGET
    t = np.repeat(ramp[:, None], n, 1).astype(np.float32)             # (rows are y: the wood lies ahead)
    cfg = dict(t=t, cx0=0.0, cy0=0.0, sp=sp, target=nw.TARGET)
    g = np.arange(0.5, S, 1.0)
    X, Y = np.meshgrid(g, g)
    flat = np.zeros(X.shape, np.float32)
    ok = Y > 20.0
    roles = ('trees_conifer', 'trees_broadleaf', 'forest_floor', 'meadow_grass') + ((ng.WOOD_MARGIN,) if on else ())
    sl = {r: k for k, r in enumerate(roles)}
    cov = np.zeros((len(roles),) + X.shape, np.float32)
    cov[sl['meadow_grass']] = 1.0
    old = nw.CONIFER_MIN, nw.CONIFER_MAX
    nw.CONIFER_MIN = nw.CONIFER_MAX = 0.0                             # (a broadleaf wood: the picture is of the broadleaf role)
    try:
        nw.paint(cov, sl, X, Y, cfg, flat, ok, pm=True, extras=(ng.WOOD_MARGIN,) if on else (),
                 floor_noise=ng.noise_cdf(ng.vnoise(X, Y, 10.0, 82), 1))
    finally:
        nw.CONIFER_MIN, nw.CONIFER_MAX = old

    def where(role):
        m = cov[sl[role]] >= 0.5
        return lambda x, y: bool(m[min(int(y), m.shape[0] - 1), min(int(x), m.shape[1] - 1)])

    def xml_of(role):
        if role in ng.EXTRA_FLORA:
            d = ng.EXTRA_FLORA[role]
            return ng.transform_layer(ng.source_layer(GAME, *d['src'])['xml'], role, d['opt'], GAME, flat=False)
        _, sid, lname, opt = next(r for r in ng.ROLES if r[0] == role)
        return ng.transform_layer(ng.source_layer(GAME, sid, lname)['xml'], role, ng.role_opt(role, opt), GAME, flat=False)

    more = [(xml_of(r), where(r)) for r in roles[1:] if r != 'meadow_grass']
    stems = int((cov[sl['trees_broadleaf']] >= 0.5).sum())
    print(f"wood edge scene ({a.wood_edge_scene}): tree squares {stems} m2, forest floor {int((cov[sl['forest_floor']] >= 0.5).sum())} m2"
          + (f", margin {int((cov[sl[ng.WOOD_MARGIN]] >= 0.5).sum())} m2" if on else ''))
    build(a.out, xml_of('meadow_grass'), a.season, S, a.seed, a.cache, 'a wood edge ' + (('with --wood-edge' + (' --wood-edge-bushes' if a.wood_edge_scene == 'bushes' else '') + ' and --meadow-mix') if on else '(vc11)'),
          more=more, base_where=where('meadow_grass'))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('out')
    ap.add_argument('--role')
    ap.add_argument('--mix', action='store_true')
    ap.add_argument('--drifts', choices=('meadow', 'pasture'), help="with --mix: the flower drifts' layer over the role, at that ground's share and wavelength")
    ap.add_argument('--scene')
    ap.add_argument('--layer')
    ap.add_argument('--season', default='summer')
    ap.add_argument('--bank-scene', choices=('off', 'on'), help='a meadow falling into still water 15 m ahead, as rm89vc11 dresses it (off) or '
                    'with --bank-kit (on): bank_kit.reed_band itself')
    ap.add_argument('--lane-scene', choices=('off', 'on'), help='a land-growth lane between pasture and meadow, as rm89vc11 lays it (off) or with '
                    '--lane-hedges (on): hedge_kit.rows itself')
    ap.add_argument('--farm-scene', choices=('off', 'on'), help='a land-growth farm on pasture as rm89vc11 builds it (off) or with '
                    '--land-growth-farm-yard (on): land_growth_build.YARD_KITS in the kit\'s frame')
    ap.add_argument('--prefab-row', help='comma-separated native prefabs, drawn in a row (a contact view)')
    ap.add_argument('--farm-kit', default='farmstead', choices=('farmstead', 'cottage'))
    ap.add_argument('--road-tex', help='with --road-scene: the carriageway in this native texture instead of the road role\'s own '
                    '(ground_mud_b_d is what S5\'s --road-surface battle_terrain_005:default_2 lays)')
    ap.add_argument('--road-scene', choices=('off', 'on'), help='a road through meadow with a hollow ahead, as rm89vc11 lays it (off) or '
                    'with --road-kit (on): road_kit.fringe and road_kit.puddles themselves')
    ap.add_argument('--rock-scene', choices=('off', 'on'), help='three tile rocks on rough grazed ground as bake_tiles seats them today (off) '
                    'or with --tile-rock-rule (on): bake_entities.tile_rock_fate and rock_companions themselves')
    ap.add_argument('--wood-edge-scene', choices=('off', 'on', 'bushes'), help='a meadow running up to a broadleaf wood along +y, as the builder lays it: '
                    "today's (off) or with --wood-edge and --meadow-mix (on)")
    ap.add_argument('--size', type=float, default=40.0)
    ap.add_argument('--seed', type=int, default=7)
    ap.add_argument('--cache', default=r'C:\Users\tjgg2\cwe_fb2\r127\flora_cache')
    a = ap.parse_args()
    os.makedirs(a.cache, exist_ok=True)
    if a.wood_edge_scene:
        return wood_edge_scene(a)
    if a.road_scene:
        return road_scene(a)
    if a.bank_scene:
        return bank_scene(a)
    if a.lane_scene:
        return lane_scene(a)
    if a.farm_scene:
        return farm_scene(a)
    if a.prefab_row:
        # native prefabs in a row 9 m ahead, 6 m apart, on short grass: a contact view of candidates
        import native_ground as ng
        names = a.prefab_row.split(',')
        S = max(a.size, 6.0 * len(names) + 8.0)
        _, sid, lname, opt = next(r for r in ng.ROLES if r[0] == 'grass_flat')
        xml = ng.transform_layer(ng.source_layer(GAME, sid, lname)['xml'], 'grass_flat', ng.role_opt('grass_flat', opt), GAME, flat=True)
        x0 = S / 2 - 3.0 * (len(names) - 1)
        return build(a.out, xml, a.season, S, a.seed, a.cache, 'prefabs ' + a.prefab_row, base_where=lambda x, y: False,
                     prefab_inst=[(n, x0 + 6.0 * k, 12.0, 0.0, 0.0, 1.0) for k, n in enumerate(names)],
                     views=[('row', (S / 2, 12.0 - 2.6 - 0.62 * 6.0 * len(names), 1.7), 84.0, 0.0), ('side', (x0 - 7.0, 4.0, 1.7), 84.0, -52.0)])
    if a.rock_scene:
        import bake_entities as be
        S = a.size
        flat = lambda x, y: 0.0                                           # noqa: E731
        # (prefab, x, y, yaw, scale, pivot over the ground as the tiles seat them: the inspector's vc11 medians)
        today = [('terrain_green_rock_a', S / 2 - 1.0, 13.0, 0.6, 1.25, 0.0), ('nord_mossy_forest_rock_a', S / 2 + 9.0, 17.0, 2.1, 1.3, 0.0),
                 ('rock_new_a', S / 2 - 9.0, 11.0, 4.0, 1.5, 0.0)]
        props = today
        if a.rock_scene == 'on':
            props, kept = [], []
            for n, x_, y_, yaw, sc, z_ in today:
                n2, z2, h = be.tile_rock_fate(n, x_, y_, z_, sc, flat, False)
                props.append((n2, x_, y_, yaw, sc, z2))
                kept.append((x_, y_, h))
            props += [(n, x_, y_, yaw, sc, z_) for n, x_, y_, z_, yaw, sc in be.rock_companions(kept, flat)]
        xml = role_layer('short_grass', True)
        return build(a.out, xml, a.season, S, a.seed, a.cache, 'tile rocks ' + ('with --tile-rock-rule' if a.rock_scene == 'on' else '(vc11)'), props=props)
    if a.role:
        xml, label = role_layer(a.role, a.mix), a.role + (' + meadow mix' if a.mix else ' (vc11)')
    else:
        xml, label = scene_layer(a.scene, a.layer), f'{os.path.basename(os.path.dirname(a.scene))}:{a.layer}'
    drifts = None
    if a.drifts:
        import native_ground as ng
        d = ng.FLOWER_DRIFTS_DEF
        dx = ng.transform_layer(ng.source_layer(GAME, *d['src'])['xml'], ng.FLOWER_DRIFTS, d['opt'], GAME, flat=False)
        drifts = (dx,) + (ng.DRIFT_MEADOW if a.drifts == 'meadow' else ng.DRIFT_PASTURE)
        label += ' + drifts'
    build(a.out, xml, a.season, a.size, a.seed, a.cache, label, drifts)


if __name__ == '__main__':
    main()
