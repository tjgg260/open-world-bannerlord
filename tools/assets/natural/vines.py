"""Our vine bays (D063, R-127): the native vineyard_a1-b3 prefabs with their leaves tinted from lime to the native
leaves' dusty green, written to CalradiaWorldEngine/Prefabs/cwe_vines.xml as cwe_vineyard_a1-b3.

    python -I tools/assets/natural/vines.py            write the prefab file and print the material table
    python -I tools/assets/natural/vines.py --check    regenerate in memory: fail unless the file matches and every rule holds
    python -I tools/assets/natural/vines.py --table T  also write the before/after table as TSV

Everything is read from the installed game: the textures (tools/world/tpac.py), the meta meshes' sub-mesh names and
their materials (tools/baker/native_geom.py), and the native prefabs (Native/Prefabs/natural_plants.xml).

Why (tools/design/VALLEY_VINES.md):
- The leaf texels of vineyard_a_d are brighter, more saturated and yellower than any native leaf (luminance 0.121
  against flora_shrub_summer_d 0.083, saturation 0.37 against 0.26, hue 90 against 82).
- pbr_shading multiplies the albedo by the mesh's factor colour (Shaders/Sources/standart.rsh, `albedo_color.rgb *=
  g_mesh_factor_color.rgb`).
- Native prefab XML sets that factor per sub-mesh and LOD (`<mesh name="bd_sack_c.lod2.3" factor="..."/>`).

So each bay keeps its native meshes, physics and posts, and only the sub-meshes drawn with the vine texture
(materials vineyard_a and vineyard_a_animated: the leaves, trunk and grapes) get one factor. The posts (.2, .3) keep
theirs. The factor is the per-channel linear ratio that brings the vine leaves' mean to TARGET x DARKEN, written as an
sRGB colour (the XML factor is sRGB, as MetaMesh.SetFactor1; SetFactor1Linear is the linear one).
"""
import argparse
import colorsys
import os
import pickle
import re
import struct
import sys
import tempfile
import xml.etree.ElementTree as ET

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
TREE = os.path.normpath(os.path.join(HERE, '..', '..', '..'))
sys.path.insert(0, os.path.join(TREE, 'tools', 'world'))
sys.path.insert(0, os.path.join(TREE, 'tools', 'baker'))
import tpac  # noqa: E402
import native_geom as ng  # noqa: E402

GAME = ng.GAME
OUT = os.path.join(TREE, 'CalradiaWorldEngine', 'Prefabs', 'cwe_vines.xml')
CACHE = os.path.join(tempfile.gettempdir(), 'cwe_vines_cache')
BAYS = ('vineyard_a1', 'vineyard_a2', 'vineyard_a3', 'vineyard_b1', 'vineyard_b2', 'vineyard_b3')
PREFIX = 'cwe_'
VINE_TEX = 'vineyard_a_d'
VINE_MATS = ('vineyard_a', 'vineyard_a_animated')   # the two materials drawn with the vine texture
TARGET = 'flora_shrub_summer_d'   # the native shrubs that stand beside the vines (the D063 shots)
DARKEN = 0.95                     # a shade under the shrub: the vines are props, without the flora shader's translucency
REFERENCES = ('flora_shrub_summer_d', 'tree_beech_b_d', 'olive_tree_branch_a_summer_d', 'new_tree_a_d')


def srgb_to_lin(c):
    c = np.asarray(c, np.float64)
    return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)


def lin_to_srgb(c):
    c = np.asarray(c, np.float64)
    return np.where(c <= 0.0031308, c * 12.92, 1.055 * np.power(np.maximum(c, 0), 1 / 2.4) - 0.055)


def leaf_texels(a):
    """Linear RGB of the opaque, green-dominant texels (the leaves; bark and grapes are left out)."""
    rgb = a[..., :3].astype(np.float64) / 255
    m = (a[..., 3] > 128) & (rgb[..., 1] > rgb[..., 0]) & (rgb[..., 1] > rgb[..., 2])
    return srgb_to_lin(rgb[m])


def describe(lin):
    """(mean linear RGB, luminance Y, HSV saturation and hue of the mean sRGB colour)."""
    mean = lin.mean(0)
    y = float((lin @ np.array([0.2126, 0.7152, 0.0722])).mean())
    h, s, _ = colorsys.rgb_to_hsv(*lin_to_srgb(mean))
    return mean, y, s, h * 360


def textures():
    os.makedirs(CACHE, exist_ok=True)
    p = os.path.join(CACHE, 'textures.pkl')
    if os.path.exists(p):
        return pickle.load(open(p, 'rb'))
    tex = {}
    for m in ng.MODULES:
        r = os.path.join(GAME, m, 'AssetPackages')
        for f in sorted(os.listdir(r)) if os.path.isdir(r) else []:
            if f.endswith('.tpac'):
                for k, v in tpac.textures(os.path.join(r, f)).items():
                    tex.setdefault(k, v)
    pickle.dump(tex, open(p, 'wb'))
    return tex


def read_texture(tex, name, edge=512):
    e = tex[name]
    lvl = 0
    while lvl < e['mips'] - 1 and max(e['w'], e['h']) >> lvl > edge:
        lvl += 1
    a = tpac.read(e, lvl)
    if a.shape[-1] == 3:
        a = np.dstack([a, np.full(a.shape[:2], 255, np.uint8)])
    return a


def material_guids(names):
    """{material name: asset guid} from the native tpac tables (headers only)."""
    out = {}
    for m in ng.MODULES:
        r = os.path.join(GAME, m, 'AssetPackages')
        for f in sorted(os.listdir(r)) if os.path.isdir(r) else []:
            if not f.endswith('.tpac'):
                continue
            with open(os.path.join(r, f), 'rb') as fh:
                h = fh.read(0x24)
                if h[:4] != b'TPAC':
                    continue
                size = struct.unpack_from('<I', h, 28)[0]
                t = h + fh.read(size)
            for w in names:
                b = w.encode()
                for mt in re.finditer(re.escape(struct.pack('<I', len(b)) + b), t):   # u32 length + name: whole names only
                    at = mt.start()
                    if at >= 20:
                        out.setdefault(w, set()).add(bytes(t[at - 20:at - 4]))   # the asset's id guid
    return out


def sub_meshes(index, bay, guids):
    """[(sub-mesh name, material name or '')] of a native meta mesh, in its metadata's order."""
    e = index[bay]
    meta = e[2]
    full = re.compile(r'%s(\.lod\d)?(\.\d)?' % re.escape(bay))
    subs = []
    for m in re.finditer(re.escape(bay.encode()), meta):   # names are stored length-prefixed (u32)
        at = m.start()
        if at < 4:
            continue
        n = struct.unpack_from('<I', meta, at - 4)[0]
        s = meta[at:at + n].decode('latin1') if len(bay) <= n <= len(bay) + 8 else ''
        if full.fullmatch(s):
            subs.append((at, s))
    hits = sorted((m.start(), w) for w, gs in guids.items() for g in gs for m in re.finditer(re.escape(g), meta))
    out = []
    for i, (pos, s) in enumerate(subs):
        end = subs[i + 1][0] if i + 1 < len(subs) else len(meta)
        mats = [w for p, w in hits if pos < p < end]
        out.append((s, mats[0] if mats else ''))
    return out


def native_prefabs():
    root = ET.parse(os.path.join(GAME, 'Native', 'Prefabs', 'natural_plants.xml')).getroot()
    return {ge.get('name'): ge for ge in root if ge.tag == 'game_entity'}


def factor_uint(k_lin):
    s = np.clip(lin_to_srgb(np.clip(k_lin, 0, 1)), 0, 1)
    r, g, b = (int(round(float(x) * 255)) for x in s)
    return (0xFF << 24) | (r << 16) | (g << 8) | b, (r, g, b)


def build():
    tex = textures()
    vine = leaf_texels(read_texture(tex, VINE_TEX))
    target = leaf_texels(read_texture(tex, TARGET))
    k_lin = describe(target)[0] * DARKEN / describe(vine)[0]
    factor, rgb8 = factor_uint(k_lin)
    k_used = srgb_to_lin(np.array(rgb8) / 255)        # what the engine will multiply by, after the 8-bit rounding
    def row(name, lin):    # (name, Y, saturation, hue, mean linear RGB)
        d = describe(lin)
        return (name,) + d[1:] + (d[0],)
    rows = [row('vineyard_a_d (native)', vine), row('vineyard_a_d x factor (ours)', vine * k_used)]
    for n in REFERENCES:
        rows.append(row(n, leaf_texels(read_texture(tex, n))))

    index = ng.index(os.path.join(CACHE, 'meta_index.pkl'))
    guids = material_guids(VINE_MATS)
    natives = native_prefabs()
    lines = ['<?xml version="1.0" encoding="utf-8"?>',
             '<!-- Generated by tools/assets/natural/vines.py: do not edit by hand (D063, R-127; tools/design/VALLEY_VINES.md).',
             '     The native vine bays (Native/Prefabs/natural_plants.xml vineyard_a1-b3) with their vine-textured sub-meshes',
             f'     tinted from lime to the native leaves\' dusty green: factor {factor} = sRGB ({rgb8[0]}, {rgb8[1]}, {rgb8[2]}),',
             f'     the linear ratio that brings vineyard_a_d\'s leaves to {TARGET} x {DARKEN}. Posts and physics as native. -->',
             '<prefabs>']
    tinted = {}
    for bay in BAYS:
        ge = natives[bay]
        tr = ge.find('transform')
        ph = ge.find('physics')
        subs = sub_meshes(index, bay, guids)
        mine = [s for s, m in subs if m in VINE_MATS]
        tinted[bay] = (subs, mine)
        lines.append(f'\t<game_entity name="{PREFIX}{bay}" old_prefab_name="">')
        lines.append('\t\t<transform ' + ' '.join(f'{k}="{v}"' for k, v in tr.attrib.items()) + '/>')
        lines.append('\t\t<physics ' + ' '.join(f'{k}="{v}"' for k, v in ph.attrib.items()) + '/>')
        lines.append('\t\t<components>')
        lines.append(f'\t\t\t<meta_mesh_component name="{bay}">')
        for s in mine:
            lines.append(f'\t\t\t\t<mesh name="{s}" factor="{factor}"/>')
        lines.append('\t\t\t</meta_mesh_component>')
        lines.append('\t\t</components>')
        lines.append('\t</game_entity>')
    lines.append('</prefabs>')
    return '\n'.join(lines) + '\n', rows, tinted, k_lin, rgb8


def check(text, rows, tinted):
    bad = []
    if not os.path.exists(OUT) or open(OUT, encoding='utf-8', newline='').read() != text:
        bad.append(f'{OUT} differs from what vines.py makes (run it without --check)')
    root = ET.fromstring(text.encode())
    if [ge.get('name') for ge in root] != [PREFIX + b for b in BAYS]:
        bad.append('the prefab names are not cwe_vineyard_a1-b3 in order')
    for bay, (subs, mine) in tinted.items():
        names = {s for s, _ in subs}
        if not mine:
            bad.append(f'{bay}: no sub-mesh found on {VINE_MATS}')
        # every LOD keeps its leaves tinted: LOD0 (.0 and the wind leaves .1) and the main mesh of lod1-4
        lods = {0} | {int(m.group(1)) for s in names for m in [re.search(r'\.lod(\d)', s)] if m}
        have = {int(m.group(1)) if m else 0 for s in mine for m in [re.search(r'\.lod(\d)', s)]}
        if have != lods:
            bad.append(f'{bay}: LODs {sorted(lods)} but tinted {sorted(have)}')
        if any(re.search(r'\.[23]$', s) for s in mine):
            bad.append(f'{bay}: a post sub-mesh (.2/.3) would be tinted')
    before, after = rows[0], rows[1]
    shrub = [r for r in rows if r[0] == TARGET][0]
    if not (abs(after[1] - shrub[1] * DARKEN) < 0.08 * shrub[1]):
        bad.append(f'tinted leaf luminance {after[1]:.3f} is not {TARGET} x {DARKEN} = {shrub[1] * DARKEN:.3f} (+-8 %)')
    if not (after[2] < before[2] and abs(after[3] - shrub[3]) < abs(before[3] - shrub[3])):
        bad.append('the tint does not move saturation down and hue toward the native shrub')
    return bad


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--check', action='store_true')
    ap.add_argument('--table', default='')
    a = ap.parse_args()
    text, rows, tinted, k_lin, rgb8 = build()
    print(f'factor: linear x({k_lin[0]:.3f}, {k_lin[1]:.3f}, {k_lin[2]:.3f}) = sRGB ({rgb8[0]}, {rgb8[1]}, {rgb8[2]})')
    print(f'{"leaf texels":34s} {"Y":>6s} {"sat":>5s} {"hue":>5s}')
    for n, y, s, h, _ in rows:
        print(f'{n:34s} {y:6.3f} {s:5.2f} {h:5.0f}')
    for bay, (subs, mine) in tinted.items():
        print(f'{bay}: {len(subs)} sub-meshes, tinted {", ".join(mine)}')
    if a.table:
        with open(a.table, 'w', encoding='utf-8', newline='\n') as fh:
            fh.write('leaf_texels\tY\tsaturation\thue\tr_lin\tg_lin\tb_lin\n')
            for n, y, s, h, m in rows:
                fh.write(f'{n}\t{y:.4f}\t{s:.3f}\t{h:.1f}\t{m[0]:.4f}\t{m[1]:.4f}\t{m[2]:.4f}\n')
    if a.check:
        bad = check(text, rows, tinted)
        for b in bad:
            print('FAIL: ' + b)
        print('vines check: ' + ('FAIL' if bad else 'PASS'))
        sys.exit(1 if bad else 0)
    with open(OUT, 'w', encoding='utf-8', newline='\n') as fh:
        fh.write(text)
    print('wrote ' + OUT)


if __name__ == '__main__':
    main()
