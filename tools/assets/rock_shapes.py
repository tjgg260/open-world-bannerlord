"""The shapes of native rock prefabs, for the builder's --tile-rock-rule (bake_entities.tile_rock_fate): each rock's lowest and
highest vertex and its reach from its pivot at scale 1, from the game's own packs.

    python -I tools/assets/rock_shapes.py tools/world/rock_shapes.tsv [a rock_query table ...]

Names: ROCKS below, plus every tile-pack name of the given rock_query tables (the world inspector's rock_query.py), so a
world's own census can widen the list. Columns: name, zmin, zmax, radius, material, diffuse texture. The prefab of a rock
holds the meta mesh of its own name; a name with no such mesh is listed in the output and left out of the table."""
import csv
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, 'flora'))
import patch_data as pd  # noqa: E402

ROCKS = ['terrain_rock_small_a', 'terrain_rock_small_b', 'terrain_rock_small_c', 'terrain_green_rock_a', 'terrain_green_rock_b',
         'rock_new_a', 'rock_new_b', 'rock_new_c', 'rock_new_green_a', 'rock_new_green_b', 'rock_new_green_c',
         'nord_mossy_rock_a', 'nord_mossy_rock_b'] + [f'nord_mossy_forest_rock_{c}' for c in 'abcdef']


def main():
    out, tables = sys.argv[1], sys.argv[2:]
    names = list(ROCKS)
    for t in tables:
        for r in csv.DictReader(open(t, encoding='utf-8'), delimiter='\t'):
            if r['source'] == 'tile pack' and r['name'] not in names and not r['name'].startswith('bd_'):   # (a millstone is no rock)
                names.append(r['name'])
    packs = pd.Packs(r'C:\Users\tjgg2\cwe_fb2\r127\flora_cache')
    rows, missing = [], []
    for n in sorted(names):
        g = packs.mesh(n)
        if g is None:
            missing.append(n)
            continue
        e = packs.geom[n]
        mats = [packs.by_id[e[2][i:i + 16]] for i in range(len(e[2]) - 15) if e[2][i:i + 16] in packs.by_id]
        mat = next((m for m in mats if packs.material_textures(m)), '')
        z = g[0][:, 2]
        rows.append((n, float(z.min()), float(z.max()), float(((g[0][:, 0] ** 2 + g[0][:, 1] ** 2) ** 0.5).max()), mat, packs.diffuse(mat) or ''))
    with open(out, 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('# native rock prefabs at scale 1 (tools/assets/rock_shapes.py): name, zmin, zmax, radius, material, diffuse texture\n')
        for r in rows:
            fh.write(f'{r[0]}\t{r[1]:.3f}\t{r[2]:.3f}\t{r[3]:.3f}\t{r[4]}\t{r[5]}\n')
    print(f'{len(rows)} rocks written to {out}; no meta mesh of its own name: {missing}')


if __name__ == '__main__':
    main()
