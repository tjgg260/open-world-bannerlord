"""How much of each settlement scene's own (flora-free) ground lands on countryside roles under native_ground.py's
texture_role(allow_settlement=True), now and with the proposed town rule. Reads the builder's texarea cache."""
import json, glob, re, sys, os

CACHE = sys.argv[1]
TOWN_GROUND = re.compile(r'soil_b|earth|manure|straw|dirt|mud', re.I)
TOWN_PAVING = re.compile(r'road_floor|paving|paved|cobble|stone_floor|street', re.I)
# Proposed: inside a settlement, the generic ground textures that would otherwise become the countryside's grassy soil
# or base soil (grass, forest floor, leaves, plain soil, 'ground2', fields) are town ground too.
TOWN_GENERIC = re.compile(r'grass|forest|leaf|soil|ground2|ground_a|plowed|field|^ground$', re.I)


def role(t, proposed):
    t = t.lower().replace('vtstt_', '')
    if TOWN_PAVING.search(t):
        return 'road_paved'
    if TOWN_GROUND.search(t):
        return 'settlement'
    if 'ground_roads_c' in t or 'roman' in t:
        return 'road_paved'
    if 'nord' in t and ('rock' in t or 'stone' in t):
        return 'rock'
    if 'road' in t or t in ('yol', 'ground_path') or 'path' in t:
        return 'road'
    if 'pebble' in t or 'gravel' in t or 'rubble' in t or 'stone_desert' in t:
        return 'pebbles'
    if 'rock' in t or 'cliff' in t or 'mountain' in t or ('stone' in t and 'grass' not in t):
        return 'rock'
    if 'desert' in t or 'sand' in t:
        return 'sand'
    if proposed and TOWN_GENERIC.search(t):
        return 'settlement'
    if 'drygrass' in t or 'dry_grass' in t:
        return 'earth_steppe'
    if 'grass' in t:
        return 'grass_flat'
    return 'base_soil'


rows = []
for f in sorted(glob.glob(os.path.join(CACHE, '*.json'))):
    a = json.load(open(f)).get('areas', {})
    tot = sum(a.values())
    if not tot:
        continue
    name = os.path.basename(f)[:-5]
    share = {}
    for proposed in (False, True):
        c = sum(v for k, v in a.items() if role(k, proposed) in ('grass_flat', 'base_soil', 'earth_steppe'))
        share[proposed] = c / tot
    rows.append((name, share[False], share[True]))

kinds = {}
for name, now, new in rows:
    k = 'town' if '_town_' in name else 'castle' if 'castle' in name else 'village' if 'village' in name else 'other'
    kinds.setdefault(k, []).append((now, new))
for k, v in sorted(kinds.items()):
    print(f'{k:8s} {len(v):3d} scenes: countryside share now {sum(x for x, _ in v) / len(v):.0%}, proposed {sum(y for _, y in v) / len(v):.0%}')
for name, now, new in rows:
    if '_town_' in name and now > 0.4:
        print(f'  {name}: {now:.0%} -> {new:.0%}')
