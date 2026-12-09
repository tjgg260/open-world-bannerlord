import re, os, sys, collections
G = r'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\Modules'
files = [('Native', f) for f in os.listdir(os.path.join(G, 'Native', 'Prefabs'))] + [('NavalDLC', f) for f in os.listdir(os.path.join(G, 'NavalDLC', 'Prefabs'))] + [('SandBox', f) for f in os.listdir(os.path.join(G, 'SandBox', 'Prefabs'))]
out = {}
for m, f in files:
    txt = open(os.path.join(G, m, 'Prefabs', f), encoding='utf-8', errors='replace').read()
    # top-level prefabs: lines with exactly one tab indentation before <game_entity
    names = re.findall(r'^\t<game_entity name="([^"]+)"', txt, re.M)
    out[f'{m}/{f}'] = names
import json; json.dump(out, open('prefabs.json', 'w'))
for k, v in out.items():
    print(k, len(v))
