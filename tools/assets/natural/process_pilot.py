"""The Poly Haven pilot from its downloads (fetch_polyhaven.ps1) to editor-ready sources and DDS, outside the repo:

    python -I process_pilot.py [<sources root> [<out root>]]

<sources root> (C:/Users/tjgg2/cwe_asset_sources/polyhaven) holds one folder per asset; <out root>
(C:/Users/tjgg2/cwe_asset_sources/processed) gets, per our asset, <name>/<name>.fbx (make_rock.py, Blender 4.4 headless),
its textures <tex>_d.png / _n.png and the DDS (make_textures.py), and flora_rocks.tsv for S5. The scans are only ever
read by path; nothing runs from their folders.
"""
import os
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
SRC = os.path.abspath(sys.argv[1]) if len(sys.argv) > 1 else 'C:/Users/tjgg2/cwe_asset_sources/polyhaven'
OUT = os.path.abspath(sys.argv[2]) if len(sys.argv) > 2 else 'C:/Users/tjgg2/cwe_asset_sources/processed'
BLENDER = 'C:/Program Files/Blender Foundation/Blender 4.4/blender.exe'
TAB, NL = chr(9), chr(10)

# Poly Haven asset -> our name, the largest side Poly Haven lists (mm), split into single rocks, texture size, culture,
# a body (S5: the 1.8 m and 2.5 m boulders also go out as prefab entities with one; as flora they take none)
ROCKS = [
    ('boulder_01', 'cwe_rock_lichen_boulder', 1831, False, 2048, 'battania', True),
    ('rock_moss_set_02', 'cwe_rock_moss', 8278, True, 2048, 'battania', False),
    ('rock_07', 'cwe_rock_stone', 321, False, 512, 'battania', False),
    ('namaqualand_boulder_02', 'cwe_rock_dry_boulder_a', 2533, False, 2048, 'empire', True),
    ('namaqualand_boulder_05', 'cwe_rock_dry_boulder_b', 1364, False, 1024, 'empire', False),
]
# the flora kinds S5 writes (NATIVE_GROUND_DESIGN 9): one per set, its variations our rocks (the moss set's split rocks)
KINDS = {
    'cwe_rocks_forest_moss': ['cwe_rock_moss'],
    'cwe_rocks_forest_boulder': ['cwe_rock_lichen_boulder'],
    'cwe_rocks_forest_stone': ['cwe_rock_stone'],
    'cwe_rocks_dry_boulders': ['cwe_rock_dry_boulder_a', 'cwe_rock_dry_boulder_b'],
}
GROUNDS = [   # for the looks lane: terrain or plate materials
    ('forest_leaves_02', 'cwe_ground_forest_leaves', 'diffuse', 2048, 'battania'),
    ('dry_ground_rocks', 'cwe_ground_dry_stony', 'diff', 2048, 'empire'),
]


def run(cmd):
    r = subprocess.run(cmd, capture_output=True, text=True)
    for line in (r.stdout + r.stderr).splitlines():
        if line.startswith(('ROCK', 'SCALE', 'TEXTURES', 'Traceback', 'Error')) or 'Error' in line:
            print('  ' + line)
    if r.returncode:
        print(f'  FAILED ({r.returncode}): {" ".join(cmd[:4])}...')
    return r.returncode == 0


for asset, name, mm, split, size, culture, body in ROCKS:
    d = os.path.join(SRC, asset)
    print(f'{asset} -> {name} ({culture})')
    run([sys.executable, '-I', os.path.join(HERE, 'make_textures.py'), os.path.join(d, f'{asset}_diff_2k.png'),
         os.path.join(d, f'{asset}_nor_gl_2k.png'), os.path.join(d, f'{asset}_arm_2k.png'), os.path.join(OUT, '_textures'), name, str(size)])
    cmd = [BLENDER, '-b', '--factory-startup', '-P', os.path.join(HERE, 'make_rock.py'), '--', os.path.join(d, f'{asset}_2k.fbx'),
           OUT, name, '--mm', str(mm), '--mat', name + '_mat', '--preview', '--tex', os.path.join(OUT, '_textures', name + '_d.png')]
    cmd += (['--split'] if split else []) + (['--body'] if body else [])
    run(cmd)
for asset, name, diff, size, culture in GROUNDS:
    d = os.path.join(SRC, asset)
    print(f'{asset} -> {name} ({culture}, ground)')
    run([sys.executable, '-I', os.path.join(HERE, 'make_textures.py'), os.path.join(d, f'{asset}_{diff}_2k.png'),
         os.path.join(d, f'{asset}_nor_gl_2k.png'), os.path.join(d, f'{asset}_arm_2k.png'), os.path.join(OUT, '_ground'), name, str(size),
         '--disp', os.path.join(d, f'{asset}_disp_2k.png'), '--flatten'])   # (S2: the scans' brightness bands tile into stripes)

# flora_rocks.tsv for S5 (the pilot places them as entities: merged physics-free, the two boulders as prefabs): kind,
# variation, meta_mesh, class, bb_radius, body, prefab, material, size, LOD triangles. The mesh names are the
# pack's (<variation>.<k> at LOD0 and <variation>.lod<n>.<k>, the editor's sub-mesh suffix): read off the pack after the
# import and sent with it.
rows = [TAB.join(['kind', 'variation', 'meta_mesh', 'class', 'bb_radius', 'body', 'prefab', 'material', 'size_m', 'lod_triangles'])]
for kind, bases in KINDS.items():
    for d in sorted(os.listdir(OUT)):
        base = next((b for b in bases if d == b or (d.startswith(b + '_') and d[len(b) + 1:].isdigit())), None)
        if base is None:
            continue
        t = open(os.path.join(OUT, d, d + '.txt'), encoding='utf-8').read()
        size = t.split(': ', 1)[1].split(' m;')[0]
        cls = t.split('class ')[1].split(';')[0]
        bb = t.split('bb_radius ')[1].split(';')[0]
        body = t.split('body ')[1].strip()
        lods = t.split('LOD triangles ')[1].split(';')[0]
        # a body is the prefab's (cwe_rocks_prefabs.xml); the flora variation takes none (S5)
        # meta_mesh: the editor names the meta mesh after the FBX (as cwe_church_empire); checked against the pack after the import
        rows.append(TAB.join([kind, d, d, cls, bb, body, d if body != 'none' else '', base + '_mat', size, lods]))
open(os.path.join(OUT, 'flora_rocks.tsv'), 'w', encoding='utf-8', newline=NL).write(NL.join(rows) + NL)
print(f'flora_rocks.tsv: {len(rows) - 1} variations in {len(KINDS)} kinds')
