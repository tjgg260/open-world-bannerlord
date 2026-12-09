"""Reads each rock's mesh names off a published pack into flora_rocks.tsv's "meshes" column (S5's flora kinds name the
meshes per LOD, as native's: rock_001.19, rock_001.lod2.19 ...).

    python -I mesh_names.py <pack0.tpac> [flora_rocks.tsv]

The editor names a one-material mesh <meta_mesh> and its LODs <meta_mesh>.lod1-3; with several materials, each part
<name>.<k> and <name>.lod<n>.<k>. Every name written is found in the pack as a whole word; a variation whose LOD0 mesh
is missing stops the script, nothing written.
"""
import os
import re
import sys

pack = sys.argv[1]
tsv = sys.argv[2] if len(sys.argv) > 2 else os.path.join(os.path.dirname(os.path.abspath(__file__)), 'flora_rocks.tsv')
data = open(pack, 'rb').read()
names = set(m.decode('ascii') for m in re.findall(rb'[A-Za-z0-9_]+(?:\.lod[0-9])?(?:\.[0-9]+)?(?![A-Za-z0-9_.])', data))

with open(tsv, encoding='utf-8', newline='') as f:
    rows = [line.rstrip('\n').split('\t') for line in f if line.strip()]
head = rows[0]
if 'meshes' not in head:
    head.append('meshes')
    for r in rows[1:]:
        r.append('')
col, mm = head.index('meshes'), head.index('meta_mesh')
missing = []
for r in rows[1:]:
    base = r[mm]
    lod0 = sorted(n for n in names if n == base or re.fullmatch(re.escape(base) + r'\.[0-9]+', n))
    lods = sorted(n for n in names if re.fullmatch(re.escape(base) + r'\.lod[0-9](\.[0-9]+)?', n))
    if not lod0:
        missing.append(base)
    r[col] = ' '.join(lod0 + lods)
if missing:
    sys.exit('not in the pack: ' + ', '.join(missing) + ' (nothing written)')
with open(tsv, 'w', encoding='utf-8', newline='') as f:
    f.write(''.join('\t'.join(r) + '\n' for r in rows))
for r in rows[1:]:
    print(f'{r[mm]}: {r[col]}')
