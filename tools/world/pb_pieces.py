"""Persistent Bannerlord's farm pieces as our own prefabs (R-138 with R-139's rows; builder flag --land-growth-pb-pieces, off).

  python -I tools/world/pb_pieces.py            writes CalradiaWorldEngine/Prefabs/cwe_pb_farm.xml from R-139's copy of PB

The PB team's prefabs (companion/CalradiaWorldEnginePB/Prefabs, "take as much as you want", the user 11-29) are native meshes put
together: a hut with its cattle pen, a hut with a hen run, a handcart, and single produce props
(wool, grain sacks, hides, baskets of apples, cabbages, leeks, melons, olives, grapes, a log pile, a board stack). Copied into our
own module under new names (cwe_pb_*), the way R-136 copied its siege works, so a world that places them needs nothing from the
PB module and nothing it holds can shadow a native name. In the copy:
  - the top entity is renamed and its transform zeroed (PB left 15 m offsets on two of them);
  - PB's editor-only VolumeBox children (their farm trigger, visible_only_when_editing) are removed, and the invisible barrier
    boxes in the pens' gates (the gate stands shut: PB's door script is not here);
  - dynamic flags go: mobility="1" and the 'moveable' body flag (PB's door and handcart scripts are not here), so each piece is
    a static, solid prop;
  - PB's own tags (pb_*) go: no code of ours reads them.
Everything else (meshes, bodies) is PB's as it is. No .tpac: every mesh is native.

ROLES: what farm_variety may draw from, by role, when the role is named in --land-growth-pb-pieces (each role is its own switch).
"""
import copy
import os
import sys
import xml.etree.ElementTree as ET

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.normpath(os.path.join(HERE, '..', '..'))
PB = os.path.join(ROOT, 'companion', 'CalradiaWorldEnginePB', 'Prefabs')
OUT = os.path.join(ROOT, 'CalradiaWorldEngine', 'Prefabs', 'cwe_pb_farm.xml')

# our name: (PB file, PB prefab)
PIECES = {
    'cwe_pb_cattle_shed': ('pb_farm_prefabs.xml', 'pb_barn_1'),            # hut_c, its pen of fence_old_c, straw, dung
    'cwe_pb_cattle_shed_long': ('pb_farm_prefabs.xml', 'pb_barn_1_large'),  # the same with a pen twice as deep
    'cwe_pb_hen_run': ('pb_farm_prefabs.xml', 'pb_egg_coop_1'),             # hut_a, a run of fence_old_b, straw, a crate
    # (cut 11-29: PB's paddock, 35 x 38 m of fence_f, and drystone fold, 16 x 21 m of tilted walls: rigid, they float on any slope;
    #  a fence that follows the ground is a run of native pieces, the countryside's work)
    'cwe_pb_handcart': ('pb_handcart.xml', 'pb_handcart'),                  # winery_wine_cart_small_empty
    'cwe_pb_wool': ('pb_markets.xml', 'pb_wool_market'),
    'cwe_pb_wool_bales': ('pb_markets.xml', 'pb_cloth_market'),
    'cwe_pb_grain_sacks': ('pb_markets.xml', 'pb_grain_market'),
    'cwe_pb_flour_sacks': ('pb_markets.xml', 'pb_flour_market'),
    'cwe_pb_hides': ('pb_markets.xml', 'pb_hide_market'),
    'cwe_pb_log_pile': ('pb_markets.xml', 'pb_log_market'),
    'cwe_pb_boards': ('pb_markets.xml', 'pb_board_market'),
    'cwe_pb_apples': ('pb_markets.xml', 'pb_apple_market'),
    'cwe_pb_cabbages': ('pb_markets.xml', 'pb_cabbage_market'),
    'cwe_pb_leeks': ('pb_markets.xml', 'pb_leek_market'),
    'cwe_pb_melons': ('pb_markets.xml', 'pb_melon_market'),
    'cwe_pb_olives': ('pb_markets.xml', 'pb_olives_market'),
    'cwe_pb_grapes': ('pb_markets.xml', 'pb_grape_market'),
}
NORTH = ('vlandia', 'battania', 'sturgia', 'empire')
ROLES = {   # role: {culture: (pieces...)}; a culture not named takes none
    'sheds': {c: ('cwe_pb_cattle_shed', 'cwe_pb_cattle_shed_long') for c in NORTH},     # an old holder's, behind the yard
    'hens': {c: ('cwe_pb_hen_run',) for c in NORTH + ('khuzait',)},                    # beyond a gable end, farmstead or cottage
    'handcart': {c: ('cwe_pb_handcart',) for c in NORTH + ('aserai', 'khuzait')},      # instead of the barrow, half the time
    'goods': dict({c: ('cwe_pb_wool', 'cwe_pb_grain_sacks', 'cwe_pb_hides', 'cwe_pb_apples', 'cwe_pb_cabbages', 'cwe_pb_leeks', 'cwe_pb_log_pile',
                       'cwe_pb_boards', 'cwe_pb_wool_bales', 'cwe_pb_flour_sacks') for c in ('vlandia', 'battania', 'sturgia')},
                  empire=('cwe_pb_grain_sacks', 'cwe_pb_olives', 'cwe_pb_grapes', 'cwe_pb_melons', 'cwe_pb_apples', 'cwe_pb_cabbages', 'cwe_pb_boards', 'cwe_pb_wool'),
                  aserai=('cwe_pb_olives', 'cwe_pb_melons', 'cwe_pb_grain_sacks', 'cwe_pb_hides'),
                  khuzait=('cwe_pb_wool', 'cwe_pb_wool_bales', 'cwe_pb_hides', 'cwe_pb_grain_sacks')),
}
ON = [frozenset()]       # the roles --land-growth-pb-pieces names (farm_variety reads it)


def role(name, culture):
    """The pieces of a role for a culture, or () when the role is off."""
    return ROLES[name].get(culture, ()) if name in ON[0] else ()


def parse_roles(s):
    want = frozenset(r for r in (s or '').replace(' ', '').split(',') if r)
    if 'all' in want:
        want = frozenset(ROLES)
    bad = want - set(ROLES)
    if bad:
        raise SystemExit(f'--land-growth-pb-pieces: unknown role(s) {sorted(bad)}; known: {sorted(ROLES)}, all')
    return want


def _clean(e, top):
    if not top:
        e.attrib.pop('mobility', None)
    else:
        e.attrib.pop('mobility', None)
        e.attrib.pop('old_prefab_name', None)
    tags = e.find('tags')
    if tags is not None:
        for t in list(tags):
            if (t.get('name') or '').startswith('pb_'):
                tags.remove(t)
        if not len(tags):
            e.remove(tags)
    for ph in e.iter('physics'):
        bf = ph.find('body_flags')
        if bf is not None:
            for f in list(bf):
                if f.get('name') == 'moveable':
                    bf.remove(f)
            if not len(bf):
                ph.remove(bf)
    ch = e.find('children')
    if ch is not None:
        for c in list(ch):
            comps = c.find('components')
            scripts = c.find('scripts')
            vb = (scripts is not None and any(s.get('name') == 'VolumeBox' for s in scripts)) or \
                 (comps is not None and any(m.get('name') in ('volume_box', 'barrier') for m in comps))
            if vb:
                ch.remove(c)
            else:
                _clean(c, False)


def build(pb=PB):
    """{our name: the cleaned game_entity}."""
    roots = {}
    out = {}
    for ours, (f, name) in PIECES.items():
        if f not in roots:
            roots[f] = ET.parse(os.path.join(pb, f)).getroot()
        src = next((e for e in roots[f].findall('game_entity') if e.get('name') == name), None)
        if src is None:
            raise SystemExit(f'{name} not in {f}')
        e = copy.deepcopy(src)
        e.set('name', ours)
        _clean(e, True)
        tr = e.find('transform')
        if tr is not None:
            tr.set('position', '0.000, 0.000, 0.000')
            tr.set('rotation_euler', '0.000, 0.000, 0.000')
            tr.attrib.pop('scale', None)
        out[ours] = e
    return out


def write(path=OUT, pb=PB):
    es = build(pb)
    root = ET.Element('prefabs')
    for n in PIECES:
        root.append(es[n])
    ET.indent(root, '\t')
    head = ('<?xml version="1.0" encoding="utf-8"?>\n'
            '<!-- Persistent Bannerlord\'s farm pieces, copied under our own names (R-138 with R-139; the Persistent Bannerlord team\'s\n'
            '     permission, 2026-11-29: "take as much as you want"; credit them in releases). Native meshes only, no .tpac, no script.\n'
            '     Generated by tools/world/pb_pieces.py from companion/CalradiaWorldEnginePB/Prefabs: do not edit by hand.\n'
            '     Placed by the builder\'s farm variety under its flag land-growth-pb-pieces (off). Source: Persistent Bannerlord 1.8.0,\n'
            '     ' + ', '.join(f'{v[1]} -> {k}' for k, v in PIECES.items()) + '. -->\n')
    with open(path, 'w', encoding='utf-8', newline='\n') as fh:
        fh.write(head + ET.tostring(root, encoding='unicode') + '\n')
    return path


if __name__ == '__main__':
    print(write(*sys.argv[1:2]))
