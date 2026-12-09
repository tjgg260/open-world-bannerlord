"""The native pieces a countryside rule could place, measured offline (R-138 step 1, roadmap/BRIEF_VARIETY.md).

  python -I tools/world/variety_catalogue.py [--kit <instances.tsv of a world's kit>] [--out tools/world/variety_catalogue.tsv]
  python -I tools/world/variety_catalogue.py --add cwe_pb_     measure our module's prefabs of that prefix and merge them in

source: 'native' (the game's Prefabs) or 'ours' (CalradiaWorldEngine/Prefabs: cwe_pb_* are Persistent Bannerlord's farm pieces,
tools/world/pb_pieces.py).

One row a native prefab of a countryside family (house, barn, hut, fence, cart, goods, well, rock, log, marker): its culture by its
name, its footprint box, lowest and highest vertex, triangles at top detail and mesh parts (tools/assets/prefab_shapes.py: the
game's own Prefabs/*.xml and packs, the same numbers as the in-game mesh dump), whether it has a body, and its hazards:
  no_shape   a mesh entity with <physics> and no shape (D056: shrub_d crashed rm89v5's load as a baked piece);
  script:X   a script on it or on a child (a sound emitter is harmless; a door, a machine or a spawner is not);
  light, particle   a light or a particle system inside;
  no_mesh    no mesh found in the packs.
With --kit: how many of it the world places outside its settlements (placed) and inside them (in_settlements), so the rows with
placed = 0 are the pieces the builder never places. No game run."""
import argparse
import collections
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..', 'assets'))

NL, TAB = chr(10), chr(9)
OUT = os.path.join(HERE, 'variety_catalogue.tsv')
NOT = re.compile(r'interior|stair|_door|fake|gatehouse|castle|_bridge|detail|bay_window|basement|passage|floor|map_icon|_l[123](_|$)|tavern|barrier|'
                 r'arabian|town|city|module_|_part(_|$)|burning|burned|sp_npc|spawn|_sound|_flame|decal|^_|editor|siege|ladder|arena|hippodrome|grandbazaar')
FAMILIES = (                      # family, regex on the prefab's name; the first that matches
    ('barn', r'^cwe_pb_(cattle_shed|hen_run)'),     # R-138: PB's farm pieces (pb_pieces.py)
    ('fence', r'^cwe_pb_(stone_fold|paddock)'),
    ('cart', r'^cwe_pb_handcart'),
    ('goods', r'^cwe_pb_'),
    ('house', r'village_house|^(battania|khuzait|sturgia|empire)_house_[a-z]\d?$|^pict_houses_|^roman_houses?_'),
    ('barn', r'barn_[a-z]\d?$|storage|_shed_|^wood_storage'),
    ('hut', r'^hut_[a-z]'),
    ('mill', r'windmill|watermill'),
    ('fence', r'^fence_|^barn_fence_|^stonewall_|garden_wall'),
    ('cart', r'^bd_cart_[a-c]$|^bd_cartbroken|^bd_hay_cart|^olive_cart|^bd_wheelbarrow'),
    ('well', r'waterwell|quad_well'),
    ('goods', r'^bd_(straw|wood_heap|wood_[a-z]$|manure|heap|sack|barrel|basket|bucket|trough|plough|log_and_axe|crate|urn)|^stand_straw|^crate_[a-z]$'),
    ('log', r'^log_(beech|pine|tree_high)|^brushwood_|^forest_ruinous_'),
    ('rock', r'^stone_pile_|^terrain_(green_)?rock|^rock_new|^nord_(small|mossy)_|^rock_\d|stone_heap'),
    ('marker', r'landmark|^bd_.*statue|statue_plinth|statue_bust_[a-z]$|house_shrine|river_crossing'),
)
CULTURES = (('aserai', r'aserai|arabian|adobe'), ('battania', r'battania|pict_'), ('empire', r'empire|roman'), ('vlandia', r'european|vlandia'),
            ('khuzait', r'khuzait'), ('sturgia', r'sturgia|nord_'))


def family(name):
    if NOT.search(name):
        return None
    return next((f for f, rx in FAMILIES if re.search(rx, name)), None)


def culture(name):
    return next((c for c, rx in CULTURES if re.search(rx, name)), '')


def hazards(e):
    """The hazards of a prefab's entity tree, and whether any mesh entity has a body."""
    out, body = [], False
    for g in [e] + list(e.iter('game_entity'))[1:]:
        comps = g.find('components')
        mesh = comps is not None and any(c.tag == 'meta_mesh_component' for c in comps)
        ph = g.find('physics')
        if mesh and ph is not None and not ph.get('shape'):
            out.append('no_shape')
        if ph is not None and ph.get('shape'):
            body = True
        for c in (comps if comps is not None else ()):
            if c.tag == 'light_component':
                out.append('light')
            if c.tag in ('particle_system_instanced', 'particle_system_component'):
                out.append('particle')
        sc = g.find('scripts')
        for s in (sc if sc is not None else ()):
            out.append('script:' + (s.get('name') or '?'))
    return sorted(set(out)), body


def kit_counts(path):
    """name -> (placed outside settlements, inside them) from a kit's instances.tsv."""
    out = collections.defaultdict(lambda: [0, 0])
    for l in open(path, encoding='utf-8'):
        r = l.rstrip(NL).split(TAB)
        if len(r) < 6 or r[0] == '#' or re.match(r'farshell|siege|scene:cwe_far', r[4]):
            continue
        out[r[5]][1 if re.match(r'town|castle|village|hideout', r[4]) else 0] += 1
    return out


def rows(P, packs, counts=None, log=None):
    out = []
    for name in sorted(P.defs):
        fam = family(name)
        if fam is None:
            continue
        hz, body = hazards(P.defs[name])
        ft = P.foot(name, packs)
        if ft is None:
            box, z0, z1, tris = ('', '', '', ''), '', '', ''
            hz = sorted(set(hz + ['no_mesh']))
        else:
            box, z0, z1, tris = tuple(f'{v:.2f}' for v in ft[0]), f'{ft[1]:.2f}', f'{ft[2]:.2f}', str(ft[3])
        c = counts.get(name, (0, 0)) if counts is not None else ('', '')
        src = getattr(P, 'source', {}).get(name, 'native')
        out.append((fam, culture(name), name) + box + (z0, z1, tris, str(len(P.parts(name))), 'body' if body else '', ','.join(hz), str(c[0]), str(c[1]),
                                                        'native' if src == 'native' else 'ours'))
        if log and len(out) % 100 == 0:
            log(f'{len(out)} prefabs')
    return out


HEAD = 'family\tculture\tprefab\tx0\ty0\tx1\ty1\tz0\tz1\ttriangles\tparts\tbody\thazards\tplaced\tin_settlements\tsource'


def write(rs, path, note=''):
    with open(path, 'w', encoding='utf-8', newline='') as f:
        f.write('# The native pieces a countryside rule could place (tools/world/variety_catalogue.py, R-138). ' + note + NL + HEAD + NL)
        for r in sorted(rs):
            f.write(TAB.join(r) + NL)


def load(path=OUT):
    out = {}
    for l in open(path, encoding='utf-8'):
        if l.startswith('#') or l.startswith('family'):
            continue
        r = l.rstrip(NL).split(TAB)
        out[r[2]] = dict(zip(HEAD.split(TAB), r + ['native'] * (len(HEAD.split(TAB)) - len(r))))
    return out


def add(prefix, P, packs, path=OUT):
    """Measure the prefabs named prefix* and put them in the catalogue at path in place of any rows of theirs (placed 0: no world
    has them yet); the other rows stay as they are. -> the rows added."""
    have = load(path)
    first = open(path, encoding='utf-8').readline().rstrip(NL)
    note = first.split('R-138). ', 1)[1] if 'R-138). ' in first else ''
    names = sorted(n for n in P.defs if n.startswith(prefix))
    sub = type('P_', (), {})()
    sub.defs, sub.source = {n: P.defs[n] for n in names}, {n: P.source.get(n, 'native') for n in names}
    sub.foot, sub.parts = P.foot, P.parts
    new = rows(sub, packs, {n: (0, 0) for n in names})
    keep = [tuple(r[k] for k in HEAD.split(TAB)) for n, r in have.items() if not n.startswith(prefix)]
    write(keep + new, path, note)
    return new


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument('--kit', default=None)
    ap.add_argument('--add', default=None, help='a prefix: measure the prefabs of it and merge them into --out')
    ap.add_argument('--out', default=OUT)
    ap.add_argument('--cache', default=os.path.join('C:' + os.sep, 'Users', 'tjgg2', 'cwe_fb2', 'r127', 'flora_cache'), help='where the packs index is kept')
    a = ap.parse_args()
    import prefab_shapes as ps
    import patch_data as pd
    P = ps.Prefabs(extra=[ps.CWE])
    packs = pd.Packs(a.cache)
    if a.add:
        for r in add(a.add, P, packs, a.out):
            print(TAB.join(r))
        return
    counts = kit_counts(a.kit) if a.kit else None
    rs = rows(P, packs, counts, print)
    write(rs, a.out, f"placed / in_settlements: {os.path.basename(os.path.dirname(a.kit))}'s kit." if a.kit else '')
    by = collections.Counter(r[0] for r in rs)
    never = collections.Counter(r[0] for r in rs if r[13] == '0')
    print('family: prefabs, never placed outside a settlement')
    for f, n in sorted(by.items()):
        print(f'  {f}: {n}, {never[f] if counts is not None else "-"}')
    print(a.out)


if __name__ == '__main__':
    main()
