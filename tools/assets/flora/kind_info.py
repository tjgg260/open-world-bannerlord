"""Flora kinds by name: python -I kind_info.py <name> [...]: view distance, flags, per season the variations (mesh, material, multiplier, bb)."""
import os
import sys
import xml.etree.ElementTree as ET

GAME = r'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\Modules'
want = set(sys.argv[1:])
for m in ('Native', 'SandBoxCore', 'SandBox', 'NavalDLC'):
    p = os.path.join(GAME, m, 'ModuleData', 'flora_kinds.xml')
    if not os.path.exists(p):
        continue
    for k in ET.parse(p).getroot().iter('flora_kind'):
        if k.get('name') not in want:
            continue
        fl = k.find('flags')
        flags = [f.get('name') for f in fl.iter('flag') if f.get('value') == 'true'] if fl is not None else []
        print(f'{m}: {k.get("name")} view {k.get("view_distance")} flags {" ".join(flags)}')
        for sk in k.iter('seasonal_kind'):
            vs = []
            for v in sk.iter('flora_variation'):
                ms = [x for x in v.iter('mesh')]
                vs.append(f'{ms[0].get("name") if ms else "-"}[{ms[0].get("material") if ms else "-"}; {len(ms)} lods] x{v.get("density_multiplier")} bb {float(v.get("bb_radius", 0)):.2f}')
            print(f'   {sk.get("season")}: ' + '; '.join(vs))
