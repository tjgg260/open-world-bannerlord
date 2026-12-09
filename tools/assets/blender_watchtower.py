"""A wilderness watchtower, modelled procedurally in Blender (headless) and written as a runtime asset for the world
(tools/design/NEW_ASSETS_PIPELINE.md): no editor, no new art -- native materials by name.

    blender --background --factory-startup --python blender_watchtower.py -- <out.json> [<out.fbx>]

out.json (the runtime asset, read by CalradiaWorldEngine/src/Gameplay/World/CustomAssets.cs and the world builder):
  name, parts: [{material, fallbacks, v: [x,y,z,...], n: [...], uv: [u,v,...], i: [...]}] (one part per native material,
  flat-shaded triangles, local metres, z up, origin on the ground at the tower's centre), collision: {v, i} (a coarse
  hull: body and platform), footprint: [[x, y], ...] (the ground the tower stands on, for the navmesh cut), height.
out.fbx: the same model for the editor's import path (AssetSources), materials named as the native ones.
"""
import json
import math
import os
import sys

import bmesh
import bpy
from mathutils import Matrix, Vector

NAME = 'cwe_watchtower_a'
# Native materials by part, with fallbacks (CustomAssets tries them in order; the last resort is the default material).
MATERIALS = {
    'stone': ('stone_wall_2a_noparallax', ['stone_wall_2a', 'natural_stone_wall_noparallax', 'empire_wall_b']),
    'plank': ('plank_b2', ['plank_b', 'interior_wood_a']),
    'thatch': ('thatched_roof_b', ['plank_b2']),
}
TILE = {'stone': 3.0, 'plank': 1.5, 'thatch': 3.0}   # metres per texture repeat (box projection)


def box(bm, x0, y0, z0, x1, y1, z1, top_inset=0.0):
    """An axis-aligned box (top face shrunk by top_inset on each side: a tapered tower body)."""
    v = [bm.verts.new((x, y, z0)) for x, y in ((x0, y0), (x1, y0), (x1, y1), (x0, y1))]
    t = [bm.verts.new((x, y, z1)) for x, y in ((x0 + top_inset, y0 + top_inset), (x1 - top_inset, y0 + top_inset),
                                                (x1 - top_inset, y1 - top_inset), (x0 + top_inset, y1 - top_inset))]
    bm.faces.new(v[::-1])
    bm.faces.new(t)
    for k in range(4):
        bm.faces.new((v[k], v[(k + 1) % 4], t[(k + 1) % 4], t[k]))


def pyramid(bm, half, z0, z1, overhang=0.0):
    h = half + overhang
    b = [bm.verts.new((x, y, z0)) for x, y in ((-h, -h), (h, -h), (h, h), (-h, h))]
    apex = bm.verts.new((0.0, 0.0, z1))
    bm.faces.new(b[::-1])
    for k in range(4):
        bm.faces.new((b[k], b[(k + 1) % 4], apex))


def build():
    parts = {k: bmesh.new() for k in MATERIALS}
    coll = bmesh.new()
    s = parts['stone']
    # Body: a tapered stone tower, sunk a metre into the ground (slopes), and a plinth.
    box(s, -2.5, -2.5, -1.0, 2.5, 2.5, 8.5, top_inset=0.3)
    box(s, -2.8, -2.8, -1.0, 2.8, 2.8, 0.4)
    box(coll, -2.8, -2.8, -1.0, 2.8, 2.8, 8.5)
    p = parts['plank']
    # Door on the front (-y) face and two shutters on the sides.
    box(p, -0.7, -2.62, 0.4, 0.7, -2.42, 2.6)
    box(p, -2.58, -0.5, 5.0, -2.38, 0.5, 6.2)
    box(p, 2.38, -0.5, 5.0, 2.58, 0.5, 6.2)
    # Platform, corner posts, a railing, beams under the platform.
    box(p, -3.2, -3.2, 8.5, 3.2, 3.2, 8.8)
    box(coll, -3.2, -3.2, 8.5, 3.2, 3.2, 8.8)
    for sx in (-1, 1):
        for sy in (-1, 1):
            box(p, sx * 2.95 - 0.15, sy * 2.95 - 0.15, 8.8, sx * 2.95 + 0.15, sy * 2.95 + 0.15, 11.3)
            box(p, sx * 2.4 - 0.12, sy * 2.4 - 0.12, 7.6, sx * 2.4 + 0.12, sy * 2.4 + 0.12, 8.5)
    for z in (9.4, 10.1):
        box(p, -2.95, -3.02, z, 2.95, -2.88, z + 0.14)
        box(p, -2.95, 2.88, z, 2.95, 3.02, z + 0.14)
        box(p, -3.02, -2.95, z, -2.88, 2.95, z + 0.14)
        box(p, 2.88, -2.95, z, 3.02, 2.95, z + 0.14)
    # Roof.
    pyramid(parts['thatch'], 3.1, 11.3, 13.9, overhang=0.5)
    return parts, coll


def tris(bm):
    bmesh.ops.triangulate(bm, faces=bm.faces[:])
    bm.normal_update()
    return [([tuple(l.vert.co) for l in f.loops], tuple(f.normal)) for f in bm.faces]


def uv_of(p, n, tile):
    ax = max(range(3), key=lambda k: abs(n[k]))
    if ax == 2:
        return (p[0] / tile, p[1] / tile)
    if ax == 0:
        return (p[1] / tile, -p[2] / tile)
    return (p[0] / tile, -p[2] / tile)


def main():
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    out_json = argv[0] if argv else os.path.join(os.getcwd(), NAME + '.json')
    out_fbx = argv[1] if len(argv) > 1 else None
    parts, coll = build()
    asset = {'name': NAME, 'parts': [], 'height': 13.9,
             'footprint': [[-2.8, -2.8], [2.8, -2.8], [2.8, 2.8], [-2.8, 2.8]]}
    bpy.ops.wm.read_factory_settings(use_empty=True)
    for key, bm in parts.items():
        mat, fallbacks = MATERIALS[key]
        t = tris(bm.copy())
        part = {'material': mat, 'fallbacks': fallbacks, 'v': [], 'n': [], 'uv': [], 'i': []}
        for pts, n in t:
            for p in pts:
                part['i'].append(len(part['v']) // 3)
                part['v'].extend(round(c, 4) for c in p)
                part['n'].extend(round(c, 4) for c in n)
                part['uv'].extend(round(c, 4) for c in uv_of(p, n, TILE[key]))
        asset['parts'].append(part)
        # The same part as a Blender object (for the FBX), its material named as the native one.
        me = bpy.data.meshes.new(f'{NAME}_{key}')
        bm.to_mesh(me)
        uvl = me.uv_layers.new(name='UVMap')
        for poly in me.polygons:
            for li in poly.loop_indices:
                p = me.vertices[me.loops[li].vertex_index].co
                uvl.data[li].uv = uv_of(p, poly.normal, TILE[key])
        m = bpy.data.materials.get(mat) or bpy.data.materials.new(mat)
        me.materials.append(m)
        ob = bpy.data.objects.new(f'{NAME}_{key}', me)
        bpy.context.scene.collection.objects.link(ob)
    ct = tris(coll)
    cv, ci = [], []
    for pts, _ in ct:
        for p in pts:
            ci.append(len(cv) // 3)
            cv.extend(round(c, 4) for c in p)
    asset['collision'] = {'v': cv, 'i': ci}
    with open(out_json, 'w', encoding='utf-8') as fh:
        json.dump(asset, fh, separators=(',', ':'))
    ntri = sum(len(p['i']) // 3 for p in asset['parts'])
    print(f'ASSET {NAME}: {ntri} triangles in {len(asset["parts"])} parts, collision {len(ci) // 3} triangles -> {out_json}')
    if out_fbx:
        # Bannerlord's FBX import: metres, Z up (TaleWorlds' axis settings), one mesh per material.
        bpy.ops.export_scene.fbx(filepath=out_fbx, apply_scale_options='FBX_SCALE_UNITS', axis_forward='Y', axis_up='Z',
                                 bake_space_transform=True, mesh_smooth_type='FACE', use_mesh_modifiers=False)
        print(f'FBX -> {out_fbx}')


main()
