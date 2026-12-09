"""Writes polyhaven_pilot.tsv: the Poly Haven pilot's files (CC0, polyhaven.com/license), 2k, with their sizes as
api.polyhaven.com/files/<asset> gave them on 2026-10-25. fetch_polyhaven.ps1 downloads exactly these.

    python -I make_pilot_list.py
"""
import os

ROWS = [
    # asset, kind, culture, map, bytes
    ('boulder_01', 'model', 'battania', 'fbx', 6482860), ('boulder_01', 'model', 'battania', 'diff', 21373302),
    ('boulder_01', 'model', 'battania', 'nor_gl', 22138290), ('boulder_01', 'model', 'battania', 'arm', 13733909),
    ('rock_moss_set_02', 'model', 'battania', 'fbx', 2106892), ('rock_moss_set_02', 'model', 'battania', 'diff', 6058656),
    ('rock_moss_set_02', 'model', 'battania', 'nor_gl', 25590101), ('rock_moss_set_02', 'model', 'battania', 'arm', 2907108),
    ('rock_07', 'model', 'battania', 'fbx', 1160220), ('rock_07', 'model', 'battania', 'diff', 14165138),
    ('rock_07', 'model', 'battania', 'nor_gl', 14247247), ('rock_07', 'model', 'battania', 'arm', 5260207),
    ('namaqualand_boulder_02', 'model', 'empire', 'fbx', 3095484), ('namaqualand_boulder_02', 'model', 'empire', 'diff', 20924181),
    ('namaqualand_boulder_02', 'model', 'empire', 'nor_gl', 20555970), ('namaqualand_boulder_02', 'model', 'empire', 'arm', 14687167),
    ('namaqualand_boulder_05', 'model', 'empire', 'fbx', 3036268), ('namaqualand_boulder_05', 'model', 'empire', 'diff', 17781283),
    ('namaqualand_boulder_05', 'model', 'empire', 'nor_gl', 17900566), ('namaqualand_boulder_05', 'model', 'empire', 'arm', 13744173),
    ('forest_leaves_02', 'texture', 'battania', 'diffuse', 9748582), ('forest_leaves_02', 'texture', 'battania', 'nor_gl', 10708761),
    ('forest_leaves_02', 'texture', 'battania', 'arm', 6912984), ('forest_leaves_02', 'texture', 'battania', 'disp', 6503840),
    ('dry_ground_rocks', 'texture', 'empire', 'diff', 26825845), ('dry_ground_rocks', 'texture', 'empire', 'nor_gl', 26793071),
    ('dry_ground_rocks', 'texture', 'empire', 'arm', 19340896), ('dry_ground_rocks', 'texture', 'empire', 'disp', 8045734),
]


def url(asset, kind, m):
    if kind == 'model':
        if m == 'fbx':
            return f'https://dl.polyhaven.org/file/ph-assets/Models/fbx/2k/{asset}/{asset}_2k.fbx'
        return f'https://dl.polyhaven.org/file/ph-assets/Models/png/2k/{asset}/{asset}_{m}_2k.png'
    return f'https://dl.polyhaven.org/file/ph-assets/Textures/png/2k/{asset}/{asset}_{m}_2k.png'


lines = ['# The Poly Haven pilot (CC0, polyhaven.com/license): 5 rock models and 2 ground textures, 2k, for Battania\'s',
         '# forest floor and the Empire\'s dry hills. fetch_polyhaven.ps1 downloads exactly these into',
         '# C:/Users/tjgg2/cwe_asset_sources/polyhaven/<asset>/ (outside the repo) and checks each size.',
         'asset\tkind\tculture\tmap\tbytes\turl']
totals = {}
for a, k, c, m, b in ROWS:
    lines.append(f'{a}\t{k}\t{c}\t{m}\t{b}\t{url(a, k, m)}')
    totals[a] = totals.get(a, 0) + b
out = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'polyhaven_pilot.tsv')
open(out, 'w', encoding='utf-8', newline='\n').write('\n'.join(lines) + '\n')
for a, b in totals.items():
    print(f'{a:24s} {b / 1e6:6.1f} MB')
print(f'TOTAL {sum(totals.values()) / 1e6:.1f} MB in {len(ROWS)} files')
