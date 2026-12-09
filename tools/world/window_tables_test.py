"""Offline tests for window_tables (2026-11-22): a table the game would read 11-16 km off is a fault, the whole-map copies are put in the
frame the game reads, and a table already in it, a whole map and the road tables (map metres by their reader) are left as they are.
    python -I tools/world/window_tables_test.py"""
import os
import sys
import tempfile

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import window_tables as wt  # noqa: E402

CX0, CY0, SIZE, SC = 11396.0, 16280.0, 9768.0, 'sc'
ok = True


def check(name, cond, detail=''):
    global ok
    ok &= bool(cond)
    print(f'{"PASS" if cond else "FAIL"}  {name}' + (f': {detail}' if detail else ''))


def w(td, name, rows, head='# header'):
    with open(os.path.join(td, f'{name}_{SC}.tsv'), 'w', encoding='utf-8', newline='\n') as fh:
        fh.write(head + '\n' + ''.join('\t'.join(str(v) for v in r) + '\n' for r in rows))


def world(td, ox=0.0, oy=0.0):
    """A window's tables as they should be; ox, oy added to the ones the game reads in scene metres."""
    w(td, 'native_settlements', [('town_V1', 'town', 4382.55 + 0, 4425.80, 4286.7, 4523.9, 208.2, 267.7), ('village_A', 'village', 900.0, 800.0, 0, 0, 60.0, 90.0)])
    w(td, 'native_worksites', [('field', 4000 + k, 4100 + k, 10.0) for k in range(10)])
    w(td, 'native_gates', [('town_V1', '1', 4380.0, 4420.0, 1.0)])
    w(td, 'native_road_graph', [('0', 'T1', 'e', 'r', '', 0, 1, f'{CX0 + 100:.1f},{CY0 + 100:.1f} {CX0 + 900:.1f},{CY0 + 900:.1f}')])
    w(td, 'native_road_nodes', [(0, 'junction', CX0 + 100, CY0 + 100)])
    w(td, 'wilderness_sites', [(f's{k}', 'inn' if k else 'mill', 'vlandia', 'town_V1', CX0 + 2000 + k * 900, CY0 + 2500, 5.0, 0.0, 12, '', 'coaching_inn') for k in range(4)]
      + [('far', 'inn', 'vlandia', 'town_V1', 40000.0, 40000.0, 5.0, 0.0, 12, '', 'coaching_inn')], '# id\tkind')
    w(td, 'interiors_in_buildings', [('town_V1', 'tavern', CX0 + 4336.3, CY0 + 4377.7, 90.6, 4.5, 1.0, 'vlandia_tavern'), ('town_Z', 'tavern', 40000.0, 40000.0, 90.6, 4.5, 1.0, 'x')])
    w(td, 'river_flood_planes', [(CX0 + 500 + k, CY0 + 600, 5.0, 10.0, 10.0, 'b') for k in range(4)], '# c')


with tempfile.TemporaryDirectory() as td:
    world(td)
    f = dict(wt.check(td, SC, CX0, CY0, SIZE, log=lambda *_: None))
    check('the three faults a window had are found, and only those', set(f) == {'wilderness_sites', 'interiors_in_buildings', 'river_flood_planes'}, str(sorted(f)))
    check('the road tables are map metres by contract, not a fault', 'native_road_graph' not in f and 'native_road_nodes' not in f)
    sites = open(os.path.join(td, f'wilderness_sites_{SC}.tsv'), encoding='utf-8').read()
    did = wt.finish(td, SC, CX0, CY0, SIZE, log=lambda *_: None)
    check('finish converts the two copied tables', did == {'wilderness_sites': 4, 'interiors_in_buildings': 1}, str(did))
    f2 = dict(wt.check(td, SC, CX0, CY0, SIZE, log=lambda *_: None))
    check('what is left is the flood planes, written by their own writer', set(f2) == {'river_flood_planes'}, str(sorted(f2)))
    rows = [l.split('\t') for l in open(os.path.join(td, f'interiors_in_buildings_{SC}.tsv'), encoding='utf-8') if not l.startswith('#')]
    check('the tavern stands in its town, the other town (not in this window) is left out', len(rows) == 1 and abs(float(rows[0][2]) - 4336.3) < 0.01, str(rows))
    snap = open(os.path.join(td, f'wilderness_sites_{SC}.tsv'), encoding='utf-8').read()
    again = wt.finish(td, SC, CX0, CY0, SIZE, log=lambda *_: None)
    check('finished twice: nothing more, nothing changed', again == {} and snap == open(os.path.join(td, f'wilderness_sites_{SC}.tsv'), encoding='utf-8').read())
    check('a whole map (corner 0, 0) is not a window', wt.to_scene(5.0, 6.0, 0.0, 0.0) == (5.0, 6.0))
    # only the sites the land run has a reason for
    world(td)
    wt.finish(td, SC, CX0, CY0, SIZE, keep={'s1', 's3'}, log=lambda *_: None)
    ids = [l.split('\t')[0] for l in open(os.path.join(td, f'wilderness_sites_{SC}.tsv'), encoding='utf-8') if not l.startswith('#')]
    check('only the kept sites are written', ids == ['s1', 's3'], str(ids))
    # a settlement's point far from its settlement
    world(td)
    wt.finish(td, SC, CX0, CY0, SIZE, log=lambda *_: None)
    w(td, 'native_gates', [('town_V1', '1', 4380.0 + 900, 4420.0, 1.0)])
    f3 = dict(wt.check(td, SC, CX0, CY0, SIZE, log=lambda *_: None))
    check('a point 900 m from its settlement is a fault', 'native_gates' in f3 and 'town_V1' in f3['native_gates'], f3.get('native_gates', ''))
    # the check, not only the conversion: a good world has none
    w(td, 'native_gates', [('town_V1', '1', 4380.0, 4420.0, 1.0)])
    w(td, 'river_flood_planes', [(500 + k, 600, 5.0, 10.0, 10.0, 'b') for k in range(4)], '# c')
    check('a window with every table right: no faults', wt.check(td, SC, CX0, CY0, SIZE, log=lambda *_: None) == [])
    # the road tier raster: the game asks it in map metres
    from PIL import Image
    png = os.path.join(td, f'road_tier_{SC}.png')
    Image.new('L', (392, 392), 0).save(png)
    f4 = dict(wt.check(td, SC, CX0, CY0, SIZE, log=lambda *_: None))
    check('a tier raster of the size of the window, with no road on it, is a fault', list(f4) == ['road_tier'], str(f4))
    im = Image.new('L', (848, 1042), 0)
    for k in range(0, 801, 5):
        im.putpixel((int((CX0 + 100 + k) / 25), int((CY0 + 100 + k) / 25)), 2)
    im.save(png)
    check('one that reaches from the corner of the map is not', wt.check(td, SC, CX0, CY0, SIZE, log=lambda *_: None) == [])
    os.remove(png)
    # a table a later step rewrites: a copy of the whole map's is not judged inside the build, and is by the check after it
    w(td, 'native_interiors4', [('L', 'town_V1', 'a', 'b', 'c', 'd', 'e', CX0 + 4400.0, CY0 + 4400.0) for _ in range(5)])
    check('the interiors copied before their step stop no build', wt.check(td, SC, CX0, CY0, SIZE, log=lambda *_: None, skip=wt.LATER) == [])
    check('the check after the last step does judge them', list(dict(wt.check(td, SC, CX0, CY0, SIZE, log=lambda *_: None))) == ['native_interiors4'])
    os.remove(os.path.join(td, f'native_interiors4_{SC}.tsv'))
    # the flood writer itself
    import flood_table
    src = open(flood_table.__file__, encoding='utf-8').read()
    check('flood_table writes scene metres (no origin added)', 'p[0] + cx0' not in src and "{cx + cx0" not in src)
    # out: a check run leaves the module alone
    world(td)
    before = open(os.path.join(td, f'wilderness_sites_{SC}.tsv'), encoding='utf-8').read()
    od = os.path.join(td, 'out')
    os.mkdir(od)
    wt.finish(td, SC, CX0, CY0, SIZE, out=od, log=lambda *_: None)
    check('--out leaves the module as it was', before == open(os.path.join(td, f'wilderness_sites_{SC}.tsv'), encoding='utf-8').read()
          and os.path.exists(os.path.join(od, f'wilderness_sites_{SC}.tsv')))

# (D166) the extra rooms table: Sargot's tavern from rooms_extra_map.tsv, written by finish, missed by check
with tempfile.TemporaryDirectory() as td:
    world(td)
    w(td, 'interiors_in_buildings', [('town_V1', 'arena', CX0 + 4466.9, CY0 + 4319.3, 86.6, 2.0, 1.0, '-')])    # vc16's: no tavern row
    f5 = dict(wt.check(td, SC, CX0, CY0, SIZE, log=lambda *_: None))
    check('a window whose rooms lack the extra tavern is a fault', 'interiors_in_buildings_extra' in f5 and 'town_V1 tavern' in f5['interiors_in_buildings_extra'],
          f5.get('interiors_in_buildings_extra', ''))
    did5 = wt.finish(td, SC, CX0, CY0, SIZE, log=lambda *_: None)
    check('finish writes the extra table with the tavern row', did5.get('interiors_in_buildings_extra') == 1, str(did5))
    ex = [l.rstrip('\n').split('\t') for l in open(os.path.join(td, f'interiors_in_buildings_extra_{SC}.tsv'), encoding='utf-8') if not l.startswith('#')]
    check('the row is the D021 refit in scene metres (vc8-vc11\'s hand-placed file)', ex == [['town_V1', 'tavern', '4341.824', '4370.604', '87.837', '1.43406', '1.00', 'vlandia_tavern_interior_a']], str(ex))
    check('the extra table says its frame', wt.is_scene_file(os.path.join(td, f'interiors_in_buildings_extra_{SC}.tsv')))
    f6 = dict(wt.check(td, SC, CX0, CY0, SIZE, log=lambda *_: None))
    check('then the rooms are complete', 'interiors_in_buildings_extra' not in f6, str(f6))
    check('finished twice: the extra table is not written again', 'interiors_in_buildings_extra' not in wt.finish(td, SC, CX0, CY0, SIZE, log=lambda *_: None))
    world(td)    # the own table has a tavern row: it wins, no extra table
    check('the world\'s own row wins: nothing due', wt.extra_rooms_due(td, SC, CX0, CY0) == [])
    em = os.path.join(td, 'em.tsv')
    with open(em, 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('# x\ntown_Z\ttavern\t40000\t40000\t1\t0\t1\tx\nvillage_A\tmill\t1.0\t2.0\t1\t0\t1\tx\n')
    check('a room of a settlement outside the window, or far from its own, is not due', wt.extra_rooms_due(td, SC, CX0, CY0, em) == [])
    check('the shipped source file has the tavern row', [c[:2] for c in wt._room_rows(wt.EXTRA_MAP)] == [['town_V1', 'tavern']])
print('ALL PASS' if ok else 'FAILED')
sys.exit(0 if ok else 1)
