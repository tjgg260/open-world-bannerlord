"""Poly Haven set 2 (polyhaven_set2.tsv, fetched by fetch_polyhaven.ps1 -List polyhaven_set2.tsv) to editor-ready
sources, outside the repo:

    python -I process_set2.py [<sources root> [<out root>]] [--only asset,asset]

<sources root> (C:/Users/tjgg2/cwe_asset_sources/polyhaven) holds one folder per asset; <out root>
(C:/Users/tjgg2/cwe_asset_sources/processed_set2) gets one folder per our asset from make_scan.py (FBX with LODs and
body, textures, json, previews), then set2_manifest.tsv. Sizes are Poly Haven's listed dimensions
(polyhaven_set2_info.json). The scans are only ever read by path; nothing runs from their folders.
"""
import json
import os
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
args = [a for a in sys.argv[1:] if not a.startswith('--')]
ONLY = sys.argv[sys.argv.index('--only') + 1].split(',') if '--only' in sys.argv else None
if ONLY:
    args = [a for a in args if a != ','.join(ONLY)]
SRC = os.path.abspath(args[0]) if args else 'C:/Users/tjgg2/cwe_asset_sources/polyhaven'
OUT = os.path.abspath(args[1]) if len(args) > 1 else 'C:/Users/tjgg2/cwe_asset_sources/processed_set2'
BLENDER = 'C:/Program Files/Blender Foundation/Blender 4.4/blender.exe'
INFO = json.load(open(os.path.join(HERE, 'polyhaven_set2_info.json'), encoding='utf-8'))

# Poly Haven asset -> (our name, group, options for make_scan.py). split objects = the scan's variants or set pieces as
# separate assets (<name>_1..n, largest first); body: hull (compact props, boulders), mesh (trunks, rock faces, the
# pier), none (plants, small things you walk through or pick up).
O, P = ['--split', 'objects'], ['--plant']
ASSETS = {
    # forest floor
    'dead_tree_trunk': ('cwe_log_dead_a', 'forest_floor', ['--body', 'mesh']),
    'dead_tree_trunk_02': ('cwe_log_dead_b', 'forest_floor', ['--body', 'mesh']),
    'tree_stump_01': ('cwe_stump_a', 'forest_floor', ['--body', 'hull']),
    'tree_stump_02': ('cwe_stump_b', 'forest_floor', ['--body', 'hull']),
    'root_cluster_01': ('cwe_roots_big', 'forest_floor', ['--body', 'mesh']),
    'root_cluster_02': ('cwe_root', 'forest_floor', O + ['--body', 'none']),
    'single_root': ('cwe_root_single', 'forest_floor', ['--body', 'none']),
    'dry_branches_medium_01': ('cwe_branches_dry', 'forest_floor', O + ['--body', 'none']),
    'pine_roots': ('cwe_pine_roots', 'forest_floor', O + ['--body', 'none']),
    'fern_02': ('cwe_fern', 'forest_floor', O + P),
    'nettle_plant': ('cwe_nettle', 'forest_floor', O + P + ['--min-part', '0.05']),
    'shrub_01': ('cwe_shrub_a', 'forest_floor', O + P + ['--min-part', '0.05']),
    'shrub_02': ('cwe_shrub_b', 'forest_floor', O + P),
    'shrub_03': ('cwe_shrub_c', 'forest_floor', O + P + ['--min-part', '0.05']),
    'shrub_04': ('cwe_shrub_d', 'forest_floor', O + P + ['--min-part', '0.05']),
    # rocks and quarries
    'rock_09': ('cwe_rock_pebble', 'rocks_quarry', ['--body', 'none']),
    'stone_01': ('cwe_rock_stone_b', 'rocks_quarry', ['--body', 'none']),
    'rock_moss_set_01': ('cwe_rock_moss_b', 'rocks_quarry', O + ['--body', 'hull']),
    'namaqualand_boulder_03': ('cwe_rock_dry_boulder_c', 'rocks_quarry', ['--body', 'hull']),
    'namaqualand_boulder_04': ('cwe_rock_dry_boulder_d', 'rocks_quarry', ['--body', 'hull']),
    'namaqualand_boulder_06': ('cwe_rock_dry_boulder_e', 'rocks_quarry', ['--body', 'hull']),
    'rock_face_01': ('cwe_rock_face_a', 'rocks_quarry', ['--body', 'mesh']),
    'rock_face_02': ('cwe_rock_face_b', 'rocks_quarry', ['--body', 'mesh']),
    'mountainside': ('cwe_cliff_mountainside', 'rocks_quarry', ['--body', 'mesh']),
    # village props
    'wooden_barrels_01': ('cwe_barrel_set', 'village_props', O + ['--body', 'mesh', '--join-by-material']),   # the staves lie spread over 4 m: no hull
    'wine_barrel_01': ('cwe_barrel_wine', 'village_props', ['--body', 'hull']),
    'wooden_bucket_01': ('cwe_bucket_a', 'village_props', ['--body', 'hull']),
    'wooden_bucket_02': ('cwe_bucket_b', 'village_props', ['--body', 'hull']),
    'wooden_crate_01': ('cwe_crate_a', 'village_props', ['--body', 'hull']),
    'wooden_crate_02': ('cwe_crate_b', 'village_props', ['--body', 'hull']),
    'wicker_basket_01': ('cwe_basket_wicker', 'village_props', ['--body', 'none']),
    'wooden_stool_01': ('cwe_stool_a', 'village_props', ['--body', 'hull']),
    'wooden_stool_02': ('cwe_stool_b', 'village_props', ['--body', 'none']),
    'wooden_table_02': ('cwe_table_plank', 'village_props', ['--body', 'mesh']),
    'wooden_bowl_01': ('cwe_bowl_wood', 'village_props', ['--body', 'none']),
    'ceramic_pot': ('cwe_pot_clay', 'village_props', ['--body', 'hull']),
    'wooden_lantern_01': ('cwe_lantern_wood', 'village_props', ['--body', 'none']),
    'wooden_candlestick': ('cwe_candlestick_wood', 'village_props', ['--body', 'none']),
    'treasure_chest': ('cwe_chest_iron_bound', 'village_props', ['--body', 'hull']),
    'stone_fire_pit': ('cwe_fire_pit_stone', 'village_props', ['--body', 'mesh']),
    'spinning_wheel_01': ('cwe_spinning_wheel', 'village_props', ['--body', 'hull']),
    # tools
    'cross_pein_hammer': ('cwe_tool_hammer', 'tools', ['--body', 'none']),
    'picke_dirty_01': ('cwe_tool_pickaxe', 'tools', ['--body', 'none']),
    'rusted_spade_01': ('cwe_tool_spade', 'tools', ['--body', 'none']),
    'hatchet': ('cwe_tool_hatchet', 'tools', ['--body', 'none']),
    'wooden_axe_03': ('cwe_tool_axe', 'tools', ['--body', 'none']),
    'wooden_broom': ('cwe_tool_broom', 'tools', ['--body', 'none']),
    # food and animals
    'food_apple_01': ('cwe_food_apple', 'food_animals', ['--body', 'none']),
    'sweet_potato': ('cwe_food_root_veg', 'food_animals', ['--body', 'none']),
    'street_rat': ('cwe_rat', 'food_animals', ['--body', 'none']),
    # port
    'modular_wooden_pier': ('cwe_pier_wood', 'port', O + ['--body', 'mesh']),
}

# period check from the previews (2026-11-04): held back from the import, kept processed
HOLD = {
    'cwe_tool_hatchet': 'modern rubber grip',
    'cwe_tool_broom': 'modern push broom with taped handle',
    'cwe_food_root_veg': 'a potato (New World)',
}
FLAG = {   # imported, but worth a look beside native
    'cwe_spinning_wheel': 'flyer wheel: 16th-century type',
    'cwe_crate_b': 'stencilled letters on the side',
    'cwe_lantern_wood': 'glass panes (period lanterns used horn)',
    'cwe_tool_spade': 'D-handle, all-steel blade',
    'cwe_chest_iron_bound': 'domed trunk, later look',
}

os.makedirs(OUT, exist_ok=True)
log = open(os.path.join(OUT, 'process_set2.log'), 'a', encoding='utf-8')
for asset, (name, group, opts) in ASSETS.items():
    if ONLY and asset not in ONLY:
        continue
    mm = max(INFO[asset]['dimensions_mm'])
    cmd = [BLENDER, '-b', '--factory-startup', '-P', os.path.join(HERE, 'make_scan.py'), '--',
           os.path.join(SRC, asset, f'{asset}_2k.fbx'), OUT, name, '--mm', f'{mm:.1f}', '--preview'] + opts
    r = subprocess.run(cmd, capture_output=True, text=True, encoding='utf-8', errors='replace')
    out = r.stdout + r.stderr
    log.write(f'==== {asset} -> {name}\n{out}\n')
    log.flush()
    keep = [l for l in out.splitlines() if l.startswith(('ASSET', 'SCALE', 'TEXTURES', 'SCAN', 'Traceback')) or 'Error' in l]
    print(f'{asset} -> {name} ({group})' + ('' if r.returncode == 0 else f'  FAILED ({r.returncode})'), flush=True)
    for l in keep:
        print('  ' + l, flush=True)

# manifest: one row per our asset (a split scan gives several)
TAB, NL = chr(9), chr(10)
rows = [TAB.join(['asset', 'group', 'scan', 'size_m', 'class', 'bb_radius', 'lod_triangles', 'body', 'plant', 'materials', 'authors', 'review'])]
for asset, (name, group, opts) in ASSETS.items():
    for d in sorted(os.listdir(OUT)):
        if d != name and not (d.startswith(name + '_') and d[len(name) + 1:].isdigit()):
            continue
        j = os.path.join(OUT, d, d + '.json')
        if not os.path.exists(j):
            continue
        m = json.load(open(j, encoding='utf-8'))
        rows.append(TAB.join([d, group, asset, ' x '.join(f'{x:.2f}' for x in m['size_m']), m['class'], str(m['bb_radius']),
                              '/'.join(map(str, m['lod_triangles'])), m['body'] or '', 'yes' if m['plant'] else '',
                              ','.join(x['material'] for x in m['materials']), ','.join(INFO[asset]['authors']),
                              ('hold: ' + HOLD[d]) if d in HOLD else ('check: ' + FLAG[d]) if d in FLAG else '']))
open(os.path.join(OUT, 'set2_manifest.tsv'), 'w', encoding='utf-8', newline=NL).write(NL.join(rows) + NL)
print(f'set2_manifest.tsv: {len(rows) - 1} assets')
