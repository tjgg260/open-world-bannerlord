"""Every native terrain layer's summer flora list: python -I layer_flora.py <out.tsv>
Columns: module/scene, layer, diffuse texture, mesh name, density, the mesh tag's other attributes. Vanilla + War Sails."""
import glob
import os
import re
import sys

GAME = r'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\Modules'
MODULES = ['Native', 'SandBoxCore', 'SandBox', 'StoryMode', 'CustomBattle', 'Multiplayer', 'NavalDLC']
LAYER = re.compile(r'<layer name="([^"]*)"\s*>\s*(<summer\b.*?</summer>)', re.S)
DIFF = re.compile(r'<texture type="diffusemap" name="([^"]*)"')
MESH = re.compile(r'<mesh ([^>]*)/>')
ATTR = re.compile(r'(\w+)="([^"]*)"')

n = 0
with open(sys.argv[1], 'w', encoding='utf-8') as out:
    for m in MODULES:
        for p in glob.glob(os.path.join(GAME, m, 'SceneObj', '*', 'scene.xscene')):
            scene = os.path.basename(os.path.dirname(p))
            try:
                text = open(p, encoding='utf-8', errors='replace').read()
            except OSError:
                continue
            a = text.find('<layers')
            b = text.find('</layers>', a)
            if a < 0 or b < 0:
                continue
            for lm in LAYER.finditer(text[a:b]):
                d = DIFF.search(lm.group(2))
                ms = re.search(r'<meshes>(.*?)</meshes>', lm.group(2), re.S)
                if not ms:
                    continue
                for mm in MESH.finditer(ms.group(1)):
                    at = dict(ATTR.findall(mm.group(1)))
                    rest = ' '.join(f'{k}={v}' for k, v in at.items() if k not in ('name', 'density', 'index'))
                    out.write(f'{m}/{scene}\t{lm.group(1)}\t{d.group(1) if d else "?"}\t{at.get("name", "?")}\t{at.get("density", "?")}\t{rest}\n')
                    n += 1
print(n, 'flora rows')
