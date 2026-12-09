import sys, os, pickle, math, json
sys.path.insert(0, r'C:\Users\tjgg2\Openworldbannerlord\tools\world')
sys.path.insert(0, r'C:\Users\tjgg2\Openworldbannerlord\tools\navmesh')
sys.path.insert(0, r'C:\Users\tjgg2\Openworldbannerlord\tools')
import numpy as np
import xml.etree.ElementTree as ET
import settlements as S
G = r'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\Modules'
CACHE = r'C:\Users\tjgg2\cwe_world_cache'
base = ET.parse(os.path.join(G, 'SandBox', 'ModuleData', 'settlements.xml')).getroot()
nav_root = ET.parse(os.path.join(G, 'NavalDLC', 'ModuleData', 'settlements.xml')).getroot()
to_base = S.naval_to_base(base, nav_root)
bpos = {s.get('id'): S._xy(s, 'pos') for s in base.iter('Settlement') if s.get('posX')}
rows = []
for s in nav_root.iter('Settlement'):
    k = S._kind(s)
    if k is None or not s.get('posX'): continue
    pos = bpos.get(s.get('id')) or to_base(*S._xy(s, 'pos'))
    scene = S._location_scene(s, ('center', 'village_center'))
    rows.append(dict(id=s.get('id'), name=s.get('name'), kind=k, culture=s.get('culture'), x=pos[0]*50, y=pos[1]*50, scene=scene))
json.dump(rows, open(sys.argv[1] if len(sys.argv) > 1 else 'settl.json', 'w'))
print(len(rows), {k: sum(1 for r in rows if r['kind']==k) for k in ('town','castle','village')})
