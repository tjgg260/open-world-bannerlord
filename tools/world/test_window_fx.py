"""Offline tests of the window effects (tools/world/window_fx.py, R-121 light step), no game and no built world:
    python -I tools/world/test_window_fx.py
The rules on a synthetic window: a flat dry plain at 12 m over a sea at 5 m, one straight road along y = 0, one settlement with a gate,
a bowl (a hollow 3.5 m deep, dry) and a steep rise (over 6 degrees). Each placement is dry, on ground under 6 degrees, 30 m (dust 40 m)
from the road, outside the settlement core and 40 m from its gate; smoke sits 60-300 m from the centre, mist in the hollow; spacing holds;
the choice is deterministic; the bake drops wet, unknown and outside pieces and groups per countryside cell. The game's prefab names (when the
game is installed) carry the particle component each kind uses."""
import math
import os
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import hero_spots as hs      # noqa: E402
import window_fx as wf      # noqa: E402

SEA = 5.0
ROADS = {'1': (2, [(-600.0, 0.0), (0.0, 0.0), (1500.0, 0.0)])}
TOWN = wf.Town('town_T', 'town', 500.0, 500.0, 60.0, 500.0, 420.0)     # 80 m from the gate's end of the core
BOX = (-400.0, -200.0, 1400.0, 1100.0)


def ground(x, y):
    """A dry plain at 12 m, a bowl 3.5 m deep centred at (900, 600) (sigma 60 m), a rise over 6 degrees east of x = 1250."""
    z = 12.0 - 3.5 * math.exp(-((x - 900.0) ** 2 + (y - 600.0) ** 2) / (2 * 60.0 ** 2))
    if x > 1250.0:
        z += 0.5 * (x - 1250.0)
    if x < -300.0:
        z = 3.0       # under the sea: wet
    return z


def slope(x, y):
    gx = (ground(x + 4.0, y) - ground(x - 4.0, y)) / 8.0
    gy = (ground(x, y + 4.0) - ground(x, y - 4.0)) / 8.0
    return math.degrees(math.atan(math.hypot(gx, gy)))


def roads():
    return wf.Roads(ROADS)


def all_kinds():
    return wf.place(['smoke', 'dust', 'mist'], BOX, ground, SEA, roads(), [TOWN])


def test_every_placement_is_dry_and_flat():
    ps = all_kinds()
    assert ps, 'the synthetic window must place something'
    for p in ps:
        assert ground(p.x, p.y) >= SEA + wf.DRY, (p, ground(p.x, p.y))
        assert slope(p.x, p.y) <= wf.MAX_SLOPE, (p, slope(p.x, p.y))


def test_away_from_roads_and_doors():
    rd = roads()
    for p in all_kinds():
        off = wf.DUST_ROAD_OFF if p.kind == 'dust' else wf.ROAD_OFF
        assert rd.dist(p.x, p.y) >= off, (p, rd.dist(p.x, p.y))
        assert math.hypot(p.x - TOWN.x, p.y - TOWN.y) >= TOWN.radius + wf.CORE_OFF, p
        assert math.hypot(p.x - TOWN.gx, p.y - TOWN.gy) >= wf.CORE_OFF, p


def test_the_roads_distance_is_exact_below_40_m():
    rd = roads()
    for x, y, want in [(200.0, 25.0, 25.0), (200.0, 0.0, 0.0), (200.0, 60.0, 40.0), (-550.0, 39.0, 39.0)]:
        got = rd.dist(x, y)
        assert abs(min(got, 40.0) - min(want, 40.0)) < 1e-6, (x, y, got)


def test_kind_rules():
    by = {k: [p for p in all_kinds() if p.kind == k] for k in wf.KINDS}
    assert by['smoke'], 'smoke should place near the settlement'
    for p in by['smoke']:
        d = math.hypot(p.x - TOWN.x, p.y - TOWN.y)
        assert wf.SMOKE_RING[0] <= d <= wf.SMOKE_RING[1], (p, d)
    assert by['mist'], 'mist should place in the bowl'
    for p in by['mist']:
        ring = [ground(p.x + wf.HOLLOW_R * math.cos(a), p.y + wf.HOLLOW_R * math.sin(a)) for a in [k * math.pi / 4 for k in range(8)]]
        assert ground(p.x, p.y) - sum(ring) / 8.0 <= -wf.HOLLOW_DROP, p
    assert by['dust'], 'dust should place on open ground'
    for p in by['dust']:
        assert math.hypot(p.x - TOWN.x, p.y - TOWN.y) >= TOWN.radius + wf.CORE_OFF, p


def test_spacing_per_kind():
    by = {k: [p for p in all_kinds() if p.kind == k] for k in wf.KINDS}
    for k, ps in by.items():
        for i, a in enumerate(ps):
            for b in ps[i + 1:]:
                assert math.hypot(a.x - b.x, a.y - b.y) >= wf.KINDS[k]['spacing'], (k, a, b)


def test_deterministic_and_inside_the_box():
    a, b = all_kinds(), all_kinds()
    assert a == b
    for p in a:
        assert BOX[0] <= p.x < BOX[2] and BOX[1] <= p.y < BOX[3], p


def test_prefab_per_kind():
    assert wf.KINDS['smoke']['prefab'] == 'prt_outdoor_smoke_medium'
    assert wf.KINDS['dust']['prefab'] == 'dust_spawner_a'
    assert wf.KINDS['mist']['prefab'] == 'prt_wm_exponential_dust'
    assert set(wf.FLAG) == set(wf.KINDS)
    assert all(v == '--window-' + k for k, v in wf.FLAG.items())


def test_bake_drops_wet_unknown_and_outside_and_groups_by_cell():
    cx0, cy0 = 100.0, 50.0
    scene_ground = lambda x, y: 3.0 if x < 200.0 else 12.0      # scene metres: x under 200 is under the sea
    ps = [wf.Placed('smoke', 'prt_outdoor_smoke_medium', 700.0, 600.0, 0.0),        # scene (600, 550): dry, kept
          wf.Placed('smoke', 'not_a_prefab', 700.0, 650.0, 0.0),                     # unknown prefab: dropped
          wf.Placed('dust', 'dust_spawner_a', 200.0, 350.0, 0.0),                    # scene (100, 300): wet, dropped
          wf.Placed('mist', 'prt_wm_exponential_dust', 5000.0, 5000.0, 0.0)]         # outside the extent: dropped
    groups, counts = wf.xml(ps, scene_ground, cx0, cy0, SEA, known={'prt_outdoor_smoke_medium', 'dust_spawner_a',
                                                                    'prt_wm_exponential_dust'}, extent=(2000.0, 2000.0))
    assert counts.get('smoke') == 1, counts
    assert counts.get('unknown prefab not_a_prefab') == 1, counts
    assert counts.get('wet, left out') == 1, counts
    assert counts.get('outside the window') == 1, counts
    assert list(groups) == [(int(600.0 // hs.CELL), int(550.0 // hs.CELL))], list(groups)      # scene (600, 550) in its 512 m cell
    text = ''.join(sum(groups.values(), []))
    assert 'prefab="prt_outdoor_smoke_medium"' in text and 'tag name="cwe_fx"' in text, text
    assert 'position="600.000, 550.000' in text, text      # map (700, 600) less the origin (100, 50)


def test_settlements_file_reads_map_metres():
    with tempfile.NamedTemporaryFile('w', suffix='.tsv', delete=False, encoding='utf-8') as fh:
        fh.write('town_X\ttown\t100.00\t200.00\t110.00\t210.00\t55.0\t60.0\n')
        path = fh.name
    try:
        (t,) = wf.read_settlements(path, 1000.0, 2000.0)
        assert (t.x, t.y, t.gx, t.gy, t.radius) == (1100.0, 2200.0, 1110.0, 2210.0, 55.0), t
    finally:
        os.unlink(path)


def test_game_prefabs_carry_the_particle_component():
    """When the game is installed: each kind's prefab is a library game_entity with a particle component (no level gate)."""
    import xml.etree.ElementTree as ET
    import glob
    prefabs = os.path.join(r'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\Modules\Native', 'Prefabs')
    if not os.path.isdir(prefabs):
        print('  (game not installed: prefab test skipped)')
        return
    want = {wf.KINDS[k]['prefab'] for k in wf.KINDS}
    seen = {}
    for f in glob.glob(os.path.join(prefabs, '*.xml')):
        for ge in ET.parse(f).getroot().iter('game_entity'):
            if ge.attrib.get('name') in want and ge.attrib['name'] not in seen:
                tags = {c.tag for c in ge.iter()}
                seen[ge.attrib['name']] = (any('particle' in t for t in tags), any(t.lower().startswith('level') for t in tags))
    for name in want:
        assert name in seen, f'{name} is not a game prefab'
        has_particles, gated = seen[name]
        assert has_particles, f'{name} has no particle component'
        assert not gated, f'{name} is gated by a level'


if __name__ == '__main__':
    fails = 0
    for name, fn in list(globals().items()):
        if name.startswith('test_') and callable(fn):
            try:
                fn()
                print('ok  ', name)
            except AssertionError as e:
                fails += 1
                print('FAIL', name, e)
    print('window_fx tests:', 'all passed' if not fails else f'{fails} failed')
    sys.exit(1 if fails else 0)
