"""Distant stand-ins for the baked settlements: the campaign map's own model of each settlement (Main_map's
"<settlement id>" entity: houses, walls, keep at map scale), scaled up to the open world (x scale) and placed where the
settlement stands. The loader shows a stand-in while its settlement is switched off (beyond the draw distance) and
hides it when the settlement itself is drawn, so towns stay on the horizon instead of popping in.
"""
import math
import os
import pickle
import re
import xml.etree.ElementTree as ET

CACHE_DIR = os.path.join(os.path.dirname(os.path.abspath(__file__)), '.cache')


def _frame(e):
    tr = e.find('transform')
    if tr is None:
        return 0.0, 0.0, 0.0, 0.0, 1.0
    p = [float(v) for v in tr.get('position', '0,0,0').split(',')]
    rz = float(tr.get('rotation_euler', '0,0,0').split(',')[2])
    sc = float(tr.get('scale', '1,1,1').split(',')[0])
    return p[0], p[1], p[2], rz, sc


def map_models(modules, naval=False):
    """{settlement id: (global map x, y, rotation z, scale, children xml text)} from Main_map, cached. naval: the War
    Sails DLC's Main_map and settlement list (it has the Nord settlements' models)."""
    src = 'NavalDLC' if naval else 'SandBox'
    xp = os.path.join(modules, src, 'SceneObj', 'Main_map', 'scene.xscene')
    stamp = (os.path.getsize(xp), os.path.getmtime(xp))
    cp = os.path.join(CACHE_DIR, ('NavalDLC_' if naval else '') + 'Main_map.models.pkl')
    if os.path.exists(cp):
        with open(cp, 'rb') as fh:
            c = pickle.load(fh)
        if c['stamp'] == stamp:
            return c['models']
    sx = os.path.join(modules, src, 'ModuleData', 'settlements.xml')
    ids = {s.get('id') for s in ET.parse(sx).getroot().iter('Settlement')}
    models = {}

    def visit(c, gx, gy, grz, gs):
        # A settlement's entity (in a group on the base map, at the top level on the DLC's), else a group to search.
        if c.tag != 'game_entity':
            return
        x, y, _, rz, sc = _frame(c)
        cx = gx + gs * (math.cos(grz) * x - math.sin(grz) * y)
        cy = gy + gs * (math.sin(grz) * x + math.cos(grz) * y)
        if c.get('name') in ids:
            kids = c.find('children')
            text = ''.join(ET.tostring(k, encoding='unicode') for k in (kids if kids is not None else [])
                           if k.tag == 'game_entity' and 'decal' not in (k.get('name') or '') + (k.get('prefab') or ''))
            models[c.get('name')] = (cx, cy, grz + rz, gs * sc, text)
        else:
            for k in (c.find('children') if c.find('children') is not None else []):
                visit(k, cx, cy, grz + rz, gs * sc)

    for e in ET.parse(xp).getroot().find('entities'):
        visit(e, 0.0, 0.0, 0.0, 1.0)
    os.makedirs(CACHE_DIR, exist_ok=True)
    with open(cp, 'wb') as fh:
        pickle.dump(dict(stamp=stamp, models=models), fh, protocol=pickle.HIGHEST_PROTOCOL)
    return models


UPGRADES = ('level_1', 'level_2', 'level_3')
STATES = ('civilian', 'siege', 'looted', 'base')


def peaceful(children, level=None):
    """The map model as the campaign shows it in peace: its pieces carry scene levels in two kinds, the upgrade tier
    (level_1..3: each tier's own walls, towers and keep) and the state (civilian / siege / looted). A piece shows when
    it has no level of a kind or one matching the settlement's (tier, state). All of them at once stacked three tiers
    of walls and kept the siege camp (map_icon_siege: tents, barrels, stakes ~100 m around a town at 28x scale, at
    the map terrain's heights, so floating over ours: snap_020, playtest 2) and the looted ruins. The settlement's own
    tier when given (its baked wall level: settlements.WALL_LEVELS) and the model has it, else the highest; state civilian."""
    wrap = ET.fromstring('<c>' + children + '</c>')
    levels = [{lv.get('name') for lv in ch.findall('levels/level')} for ch in wrap]
    tiers = [t for t in UPGRADES if any(t in lv for lv in levels)]
    tier = level if level in tiers else (tiers[-1] if tiers else None)
    keep = []
    for ch, lv in zip(wrap, levels):
        up, state = lv & set(UPGRADES), lv & set(STATES)
        if up and tier not in up:
            continue
        if state and not state & {'civilian', 'base'}:
            continue
        keep.append(ET.tostring(ch, encoding='unicode'))
    return ''.join(keep)


def far_group(st, models, scale, cx0, cy0, ground):
    """XML of the stand-in for one placed settlement (or '' if the map has no model for it). The map model is
    centred on its map entity; it is placed at the same map point scaled to the world, standing on `ground(x, y)`."""
    m = models.get(st.id)
    if not m or not m[4]:
        return ''
    mx, my, rz, sc, children = m
    # Where the settlement itself stands (its map point scaled, plus any spacing nudge from settlements.relax).
    x, y = float(st.world[0]) - cx0, float(st.world[1]) - cy0
    z = ground(x, y)
    s = scale * sc
    # Each piece stood on the campaign map's terrain; stand it on ours: its local height is reset so it sits on the
    # world's ground under it (pieces keep their own height above that ground, e.g. a tower on a wall: none on a map
    # icon, so 0).
    import settlements as stl
    wrap = ET.fromstring('<c>' + peaceful(children, stl.variant_for(st.id)[0]) + '</c>')
    c_, s_ = math.cos(rz), math.sin(rz)
    for ch in wrap:
        tr = ch.find('transform')
        if tr is None:
            continue
        p = [float(v) for v in tr.get('position', '0,0,0').split(',')]
        wxp, wyp = x + s * (c_ * p[0] - s_ * p[1]), y + s * (s_ * p[0] + c_ * p[1])
        p[2] = (ground(wxp, wyp) - z) / s
        tr.set('position', f'{p[0]:.4f}, {p[1]:.4f}, {p[2]:.4f}')
    children = ''.join(ET.tostring(ch, encoding='unicode') for ch in wrap)
    return trim(f'<game_entity name="cwe_far_{st.id}" mobility="0"><tags><tag name="cwe_far"/></tags>'
            f'<transform position="{x:.3f}, {y:.3f}, {z:.3f}" rotation_euler="0.000, 0.000, {rz:.6f}" scale="{s:.4f}, {s:.4f}, {s:.4f}"/>'
            f'<children>{children}</children></game_entity>')[0]


# Far stand-ins (World Architecture v2, part 1 step 4 / part 3): seen only beyond the settlement's 2.5 km load radius,
# so nothing walks into them -- no physics; and the map's collision-only bodies (bo_*) and small market clutter, specks
# at that distance, go (fewer entities walked and drawn every frame).
# (Khuzait and Battanian tents are those settlements' buildings: kept.)
CLUTTER = re.compile(r'market_tent|market_stall|(^|_)(barrel|sack|crate|cart|basket|bench)', re.I)


def trim(group_xml):
    """A cwe_far_<id> group's xml without bodies, collision-only bo_* entities or market clutter (count dropped)."""
    g = ET.fromstring(group_xml)
    dropped = 0
    for parent in list(g.iter()):
        for ch in list(parent):
            if ch.tag != 'game_entity':
                continue
            # Its own meshes only: a town's main group holds the whole model, tents included.
            own = ([m.get('name', '') for m in ch.findall('components/meta_mesh_component/mesh')] +
                   [c.get('name', '') for c in ch.findall('components/meta_mesh_component')])
            key = (ch.get('prefab') or '') + ' ' + (ch.get('name') or '') + ' ' + ' '.join(own)
            if (ch.get('prefab') or ch.get('name') or '').startswith('bo_') or CLUTTER.search(key):
                parent.remove(ch)
                dropped += sum(1 for _ in ch.iter('game_entity'))
    for e in g.iter('game_entity'):
        if e.get('name', '').startswith('cwe_far_'):
            continue
        for ph in e.findall('physics'):
            e.remove(ph)
        if e.get('prefab'):
            # A prefab instance gets its prefab's body unless the instance overrides it with an empty shape.
            ph = ET.Element('physics', {'shape': ''})
            ET.SubElement(ph, 'body_flags')
            tr = e.find('transform')
            e.insert(list(e).index(tr) + 1 if tr is not None else 0, ph)
    return ET.tostring(g, encoding='unicode'), dropped
