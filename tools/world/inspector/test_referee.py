"""Unit tests for the referee's compare (R-132 WP7, referee.py). python -I test_referee.py"""
import math
import os
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from fixtures import World, check, done  # noqa: E402
import referee  # noqa: E402

c, s = math.cos(math.radians(30)), math.sin(math.radians(30))
Rz = np.array([[c, -s, 0], [s, c, 0], [0, 0, 1.0]])
W = World([('town_X.pack', 'n/0/0', 'town_X', 'mesh', 'house_a', 'house_a', 10, 0, 5, Rz),
           ('town_X.pack', 'n/1/0', 'town_X', 'mesh', 'well_a', 'well_a', 20, 0, 5, 1),
           ('town_X.pack', 'n/2/0', 'town_X', 'mesh', 'cart_a', 'cart_a', 30, 0, 5, 1)])     # the game did not load it
C = [dict(name='house', parent='', metas=['house_a'], visible=True, o=np.array([10.02, 0, 5]), R=Rz.T),   # rows s, f, u
     dict(name='well', parent='', metas=['well_a'], visible=True, o=np.array([20.0, 0, 5]), R=np.eye(3) @ np.array(
         [[math.cos(0.05), -math.sin(0.05), 0], [math.sin(0.05), math.cos(0.05), 0], [0, 0, 1]]).T),            # turned 2.9 deg
     dict(name='ghost', parent='', metas=['rock_a'], visible=True, o=np.array([40.0, 0, 5]), R=np.eye(3)),
     dict(name='hidden', parent='', metas=['rock_a'], visible=False, o=np.array([50.0, 0, 5]), R=np.eye(3))]
g_ok, g_n, i_ok, i_n, mg, mi = referee.census_match(C, W, np.arange(3), np.array([0.0, 0, 0]))
check('census: the house (2 cm, turned 30 deg both sides) matches; the well turned 2.9 deg and the ghost rock do not; hidden not counted',
      (g_ok, g_n) == (1, 3) and (i_ok, i_n) == (1, 3) and any('ghost' in m for m in mg) and any('cart_a' in m for m in mi), (g_ok, g_n, i_ok, i_n, mg, mi))
both, ok, go, io = referee.ray_agree([10.0, 100.0, 100.0, -1, 5.0], [10.2, 101.5, 97.0, 50.0, np.inf])
check('rays: 10.0/10.2 agree (0.25 m), 100/101.5 differ (1 m bar), 100/97 differ; one only the tracer hits, one only the game',
      (both, ok, go, io) == (3, 1, 1, 1), (both, ok, go, io))
import grounds  # noqa: E402
Gt = grounds.Grid(np.array([[0.0, 0.0], [0.0, 4.0]]), 0, 0, 1.0, 't')       # one quad, only its (1,1) corner raised
h = Gt.at(np.array([0.75, 0.25, 0.5]), np.array([0.25, 0.75, 0.5]))
check('the ground is the engine\'s two triangles split along (0,0)-(1,1): (0.75,0.25) 1.0, (0.25,0.75) 1.0, the centre 2.0 (bilinear: 0.75, 0.75, 1.0)',
      np.allclose(h, [1.0, 1.0, 2.0]), h)
C2 = C + [dict(name='chisel', parent='cwe_in_vlandia_dungeon', metas=['bd_chisel'], visible=True, o=np.array([15.0, 0, 5]), R=np.eye(3))]
p = referee.census_match(C2, W, np.arange(3), np.array([0.0, 0, 0]), deg=None, skip_parent=referee.INTERIOR)
check('census, position only: the well turned 2.9 deg now matches, the ghost still does not; an interior pocket entity left out',
      (p[0], p[1], p[2], p[3]) == (2, 3, 2, 3), p[:4])
import tempfile  # noqa: E402
import types  # noqa: E402
with tempfile.TemporaryDirectory() as d:
    cp = os.path.join(d, 'x_census.tsv')
    row = '\t'.join(['flower', 'cwe_flora_n_1_2_n_0', 'flora_green_a', '1'] + ['0.5'] * 18 + ['mesh', 'local', '3', '1'])
    open(cp, 'w', encoding='utf-8').write('# head\n' + row + '\n')
    e = referee.read_census(cp)[0]
    check('census reader: the run-3 columns (mesh, local, meshes, same) read; the frame still the 18 numbers',
          e['per_mesh'] and e['local'] and e['metas'] == ['flora_green_a'] and np.allclose(e['o'], 0.5), e)
    sp = os.path.join(d, 'x_stream.tsv')
    open(sp, 'w', encoding='utf-8').write('# player\tx\ty\tz\nplayer\t100.00\t0.00\t5.00\n# unit\n'
                                           'unit\ttile_fn_0_0\tflora\t120.0\t0.0\t0\t1\t1\t0\t1\t0\t2\n'
                                           'unit\ttile_fn_1_0\tflora\t300.0\t0.0\t0\t0\t0\t0\t1\t0\t1\n'
                                           'unit\ttile_fn_2_0\tflora\t200.0\t0.0\t0\t0\t0\t0\t1\t0\t0\n'
                                           'unit\ttile_ff_9_9\tflora\t950.0\t0.0\t0\t0\t0\t0\t1\t0\t0\n'
                                           'unit\ttown_X\ttown\t0.0\t0.0\t1\t1\t0\t0\t1\t0\t0\n')
    player, units = referee.read_stream(sp)
    check('stream reader: the player and five units, their states in / part / out',
          np.allclose(player, [100, 0, 5]) and [referee.unit_state(u) for u in units] == ['in', 'part', 'out', 'out', 'out'], (player, units))
    Ws = types.SimpleNamespace(rows=[['0', 'town_X', 'n/0', 'town_X', 'town_X', 'house_a'],
                                     ['1', 'flora:r_0_0', 'tile_fn_0_0/n/0', '', 'flora', 'rock_a'],
                                     ['2', 'flora:r_0_0', 'tile_fn_1_0/n/0', '', 'flora', 'rock_a'],
                                     ['3', 'flora:r_0_0', 'tile_fn_7_7/n/0', '', 'flora', 'rock_a'],
                                     ['4', 'flora:r_0_0', 'tile_fn_0_0/t/0', '', 'flora_tree', 'tree_a'],
                                     ['5', 'castle_Y', 'n/0', 'castle_Y', 'castle_Y', 'wall_a']])
    keep, why = referee.stream_split(Ws, [0, 1, 2, 3, 4, 5], units)
    check('stream split: a streamed-in cell\'s piece kept, part / not-held cells and a tree left out by cause, an out unit\'s house'
          ' left out, a piece of a unit the loader does not hold kept', list(keep) == [1, 5] and why['flora cell part'] == 1
          and why['flora cell not held'] == 1 and why['settlement unit out'] == 1 and sum(why.values()) == 4, (keep, why))
    check('late cells: near cells 200 m (part in) and 100 m (out) from the player are late (within 250 m); the far cell 850 m off'
          ' is past its 800 m and not late', referee.late_cells(units, player) == ['tile_fn_1_0', 'tile_fn_2_0'],
          referee.late_cells(units, player))
Ch = [dict(name='crop', parent='', metas=['well_a'], visible=False, o=np.array([20.0, 0, 5]), R=np.eye(3)),
      dict(name='crop2', parent='', metas=['cart_a'], visible=True, o=np.array([30.0, 0, 5]), R=np.eye(3))]
check('held hidden: the well the game holds hidden at its spot is named; the cart (shown) and the house (not held) are not',
      referee.held_hidden(Ch, W, np.arange(3)) == [1], referee.held_hidden(Ch, W, np.arange(3)))
Cc = [dict(name='cwe_flora_f_27_16_n_0', parent='cwe_piece_tile_ff_27_16_n'), dict(name='x', parent='cwe_piece_tile_fn_31_38_n'),
      dict(name='house', parent='town_X')]
check('census cells: the far and near cells read from entity and parent names', referee.census_cells(Cc) == {'tile_ff_27_16', 'tile_fn_31_38'},
      referee.census_cells(Cc))
keep2, why2 = referee.stream_split(Ws, [1, 2, 3], units, {'tile_fn_7_7'})
check('stream split: a cell the census holds is in though the loader does not list it', list(keep2) == [1, 3] and why2['flora cell part'] == 1,
      (keep2, why2))
Ch2 = Ch + [dict(name='crop3', parent='', metas=['well_a'], visible=True, o=np.array([20.01, 0, 5]), R=np.eye(3))]
check('held hidden: a shown copy of the well at the same spot wins (a hidden stand-in beside it does not count)',
      referee.held_hidden(Ch2, W, np.arange(3)) == [], referee.held_hidden(Ch2, W, np.arange(3)))
import kinds  # noqa: E402
SK = kinds.rx('skip_mesh')
check('skip_mesh: the editor helpers and character stand-ins the game never shows are skipped; editor_plane_high (shown) and real'
      ' pieces are not', all(SK.search(n) for n in ('animation_stand_cage_blue', 'icon_man', 'icon_sound', 'plane_8x8', 'valid_tile',
                                                     'body_male_a', 'hands_female_b', 'adam2'))
      and not any(SK.search(n) for n in ('editor_plane_high', 'house_a', 'iconic_tower', 'plane_8x8b', 'body_armor')))
Wg = types.SimpleNamespace(rows=[['0', 'scene.xscene', 'scene/120:cwe_lg_farms/+0', '', 'scene:cwe_lg_farms', 'hut_b'],
                                  ['1', 'scene.xscene', 'scene/3', '', 'scene', 'rock_a']])
kg, wg = referee.stream_split(Wg, [0, 1], [])
check('stream split: a world-scene group piece (cwe_lg_farms) is counted apart; a plain scene piece is kept',
      list(kg) == [1] and wg['world-scene group (not listed; rays meet it)'] == 1, (kg, wg))
Wg.rows.append(['2', 'scene.xscene', 'scene/121:cwe_roadside/+7', '', 'scene:cwe_roadside', 'bd_waterwell_a'])
kg2, wg2 = referee.stream_split(Wg, [0, 1, 2], [], listed=referee.census_parents(
    [dict(parent='cwe_roadside'), dict(parent=''), dict(parent='cwe_piece_town_V1_0342')]))
check('stream split: a world-scene group the census names as a holder (cwe_roadside, the road\'s wells) is compared; one it does'
      ' not name stays apart', list(kg2) == [1, 2] and wg2['world-scene group (not listed; rays meet it)'] == 1, (kg2, wg2))


# ---- the referee-run-3 causes (things-todo-town, 2026-11-28)
def E(name, parent, meta, x, y, z, lo=None, hi=None):
    o = np.array([x, y, z], float)
    return dict(name=name, parent=parent, metas=[meta] if meta else [], visible=True, o=o, R=np.eye(3),
                lo=o - 0.5 if lo is None else np.array(lo, float), hi=o + 0.5 if hi is None else np.array(hi, float))


Ca = [E('bd_table_a', 'cwe_in_tavern_a_0001', 'bd_table_a', 100, 0, 50, lo=(95, -5, 48), hi=(105, 5, 54)),   # a room's listed piece
      E('kitchen_bowl_b', 'bd_table_a', 'kitchen_bowl_b', 100, 0.3, 51),                                    # its grandchild: chain
      E('ivy_european_02', 'ivy_02', 'ivy_european_02', 102, 2, 52),           # holder ivy_02 not listed, inside the room's bounds
      E('bd_barrel_a', 'cwe_piece_town_X_0012', 'bd_barrel_a', 101, 1, 51),     # a town piece in the same bounds: never apart
      E('ivy_european_03', 'ivy_03', 'ivy_european_03', 140, 0, 52),           # outside every room: no cause
      E('hull_lead_lvl1', 'hull_group', 'hull_lead_lvl1', 300, 0, 26, lo=(290, -4, 24), hi=(310, 4, 29)),
      E('knot_point_g', 'rope_knot_point', 'knot_point_g', 303, 2, 40),         # rigging 14 m up over the hull
      E('quay_a', 'cwe_piece_town_X_port_0001', 'quay_a', 305, 6, 27)]          # the town's quay beside it: not the ship's
referee.mark_apart(Ca)
got = [e['apart'] for e in Ca]
check('mark_apart: a room piece by its ancestry (grandchild too), an unlisted holder inside the room by its bounds, a ship\'s rigging over'
      ' its hull; a town piece in the same bounds, a piece out of every room, the quay beside the ship: no cause',
      got == ['interior room (its ancestry)', 'interior room (its ancestry)', 'interior room (inside its pieces, holder not listed)',
              None, None, 'moored ship (campaign state: NavalPortStreamer)', 'moored ship (campaign state: NavalPortStreamer)', None], got)
Wa = World([('town_X.pack', 'n/0/0', 'town_X', 'mesh', 'bd_barrel_a', 'bd_barrel_a', 101, 1, 51, 1)])
referee.APART_G.clear()
pa = referee.census_match([Ca[1], Ca[3], Ca[4]], Wa, np.arange(1), np.array([100.0, 0, 50]), deg=None)
check('census: a miss with a cause is counted apart by it, not missed; a matched piece stays matched; a miss with no cause is missed',
      pa[:4] == (1, 2, 1, 1) and referee.APART_G == {'interior room (its ancestry)': 1}, (pa[:4], referee.APART_G))
# a spinning torch flame (SPIN): matched 0.54 m from the inspector's point, in any direction; another mesh at 0.54 m is not
Ws = World([('town_X.pack', 'n/0/0', 'town_X', 'mesh', 'torch_flame_base', 'torch_flame_base', 10, 0, 5, 1),
            ('town_X.pack', 'n/1/0', 'town_X', 'mesh', 'bd_barrel_a', 'bd_barrel_a', 20, 0, 5, 1)])
Cs = [E('torch_flame_base', 'orientation_fix', 'torch_flame_base', 10 + 0.39 * math.cos(2.0), 0.39 * math.sin(2.0), 5.377),
      E('bd_barrel_a', '', 'bd_barrel_a', 20.3, 0, 5.45)]
for e in Cs:
    e['apart'] = None
ps = referee.census_match(Cs, Ws, np.arange(2), np.array([0.0, 0, 0]), deg=None)
check('census: a spinning flame 0.54 m off (on its circle) matches; a barrel 0.54 m off does not', ps[:4] == (1, 2, 1, 2), ps[:4])
Ch3 = [dict(E('torch_flame_base', 'orientation_fix', 'torch_flame_base', 10.3, -0.25, 5.377), visible=False)]
check('held hidden: a hidden flame on its circle holds the inspector\'s torch', referee.held_hidden(Ch3, Ws, np.arange(2)) == [0],
      referee.held_hidden(Ch3, Ws, np.arange(2)))
# a spawner's reach (REACH, Signposts 250-350 m): 200 m kept; 300 m kept if the census holds the post there, else apart; 400 m
# apart; a spawner with no reach kept; with no player every one kept
Wr = World([('spawn:Signposts', 'node1', 'node1', 'spawned', 'p', 'bd_pole_3m', 200, 0, 0, 1),
            ('spawn:Signposts', 'node2', 'node2', 'spawned', 'p', 'bd_pole_3m', 300, 0, 0, 1),
            ('spawn:Signposts', 'node3', 'node3', 'spawned', 'p', 'bd_pole_3m', 0, 300, 0, 1),
            ('spawn:Signposts', 'node4', 'node4', 'spawned', 'p', 'bd_pole_3m', 400, 0, 0, 1),
            ('spawn:NoReach', 'x', 'x', 'spawned', 't', 'bd_table_a', 900, 0, 0, 1)])
cen = {'bd_pole_3m': np.array([[300.2, 0, 0.1], [400, 0, 0]])}
kr, wr = referee.stream_split(Wr, [0, 1, 2, 3, 4], [], player=np.array([0.0, 0, 0]), census=cen)
kr0, _ = referee.stream_split(Wr, [0, 1, 2, 3, 4], [])
check('stream split: a signpost within Signposts.ShowRadius kept; in the band kept only where the census holds it; past HideRadius'
      ' apart (though the census has one there); a spawner with no reach kept; with no player every one kept',
      list(kr) == [0, 1, 4] and wr['Signposts prop out of its reach (250-350 m)'] == 2 and list(kr0) == [0, 1, 2, 3, 4], (kr, wr, kr0))
# a cog's hull (mesh_holder/cog_ship) makes a footprint too
Cg = [E('cog_ship', 'mesh_holder', 'cog_ship', 500, 0, 26, lo=(490, -4, 24), hi=(510, 4, 29)),
      E('sail_rope_pile', 'pile_holder', 'sail_rope_pile', 502, 1, 29)]
referee.mark_apart(Cg)
check('mark_apart: a cog (cog_ship under mesh_holder) holds its rigging as a moored ship',
      Cg[1]['apart'] == 'moored ship (campaign state: NavalPortStreamer)', [e['apart'] for e in Cg])
# WorkLife at the run's clock (Summer, day 1, 12:00): the plough and the pitchforking spot idle, apart; the washing line compared
# where the census holds it, else apart (the calendar's lottery); with no clock every one kept, as before
Wk = World([('spawn:WorkLife', 'spot1/prop', 'v', 'spawned', 'bd_plough_a', 'bd_plough_a', 10, 0, 0, 1),
            ('spawn:WorkLife', 'spot2', 'v', 'spawned', 'sp_npc_villager_pitchforking', 'merchandise_ironware_pitchfork', 20, 0, 0, 1),
            ('spawn:WorkLife', 'spot3/prop', 'v', 'spawned', 'bd_cloth_hanging_a', 'bd_cloth_hanging_a', 30, 0, 0, 1),
            ('spawn:WorkLife', 'spot4/prop', 'v', 'spawned', 'bd_cloth_hanging_a', 'bd_cloth_hanging_a', 40, 0, 0, 1)])
cenk = {'bd_cloth_hanging_a': np.array([[30.1, 0, 0]])}
kk, wk = referee.stream_split(Wk, [0, 1, 2, 3], [], player=np.array([0.0, 0, 0]), census=cenk, clock=('Summer', 0, 12.0))
kk0, _ = referee.stream_split(Wk, [0, 1, 2, 3], [], player=np.array([0.0, 0, 0]), census=cenk)
check('stream split: at summer noon the plough and the harvest spot idle; a washing line the game holds compared, one it lacks apart',
      list(kk) == [2] and sum(v for k, v in wk.items() if 'idle' in k) == 2 and sum(v for k, v in wk.items() if 'lottery' in k) == 1
      and list(kk0) == [0, 1, 2, 3], (kk, wk, kk0))
# the room rule against seeded faults (run 20261128_191715 at Sargot): two arena pieces 200 m apart make two boxes, not one over
# the town; a wall's merlon (its prefab's root and mesh child share the name) inside a room's box stays a town piece when the
# wall's name stands outside the rooms too; the dungeon's ivy, whose holder only the room has, is the room's; a flame 0.45 m from
# a room's torch is the room's, one beside a town torch is not
Cr = [E('arena_seat', 'cwe_in_arena_vlandia_a_0003', 'arena_seat', 0, 0, 50, lo=(-5, -5, 45), hi=(5, 5, 55)),
      E('arena_seat', 'cwe_in_arena_vlandia_a_0036', 'arena_seat', 200, 0, 50, lo=(195, -5, 45), hi=(205, 5, 55)),
      E('european_castle_wall_a_l2', 'european_castle_wall_a_l2', 'european_castle_wall_a_l2', 100, 0, 50),   # mid-way: no box
      E('merlon_1', 'european_castle_wall_a_l2', 'merlon_1', 100.5, 0, 52),
      E('european_castle_wall_a_l2', 'european_castle_wall_a_l2', 'european_castle_wall_a_l2', 2, 2, 50),     # inside box 1
      E('merlon_1', 'european_castle_wall_a_l2', 'merlon_1', 2.5, 2, 52),
      E('ivy_european_02', 'ivy_02', 'ivy_european_02', 3, -3, 48),
      E('torch_a_wm', 'cwe_in_arena_vlandia_a_0003', 'torch_g', -3, 3, 50),
      E('torch_flame_base', 'orientation_fix', 'torch_flame_base', -3, 3.45, 50.4),
      E('torch_a_wm', 'cwe_piece_town_V1_0001', 'torch_g', 300, 0, 50),
      E('torch_flame_base', 'orientation_fix', 'torch_flame_base', 300, 0.45, 50.4)]
referee.mark_apart(Cr)
check('mark_apart (seeded): arena boxes apart; merlons in and out of a box town pieces; the room-only ivy and the room torch\'s flame'
      ' the room\'s; the town torch\'s flame not',
      [e['apart'] for e in Cr][2:] == [None, None, None, None, 'interior room (inside its pieces, holder not listed)', 'interior room (its ancestry)',
                                       'interior room (beside a room piece, holder not listed)', None, None], [e['apart'] for e in Cr])
# a town prefab's holder wholly inside a room box stays the town's when the inspector's pieces carry its name; a dungeon's
# floor tile (InteriorFloor: empty_object, IMono_Mesh) inside a dungeon room is the room's
Ct = [E('dungeon_wall', 'cwe_in_vlandia_dungeon_stealth_0001', 'dungeon_wall', 0, 0, 30, lo=(-20, -20, 20), hi=(20, 20, 60)),
      E('merlon_9', 'european_castle_tower_round_a_l3', 'merlon_9', 5, 5, 40),
      E('ivy_european_02', 'ivy_02', 'ivy_european_02', -5, 5, 40),
      E('empty_object', '', 'IMono_Mesh', 1, 1, 25)]
referee.mark_apart(Ct, frozenset({'european_castle_tower_round_a_l3'}))
check('mark_apart (seeded): a town tower inside a dungeon\'s box stays a town piece; the ivy and the floor tile are the room\'s',
      [e['apart'] for e in Ct][1:] == [None, 'interior room (inside its pieces, holder not listed)', "interior room (a dungeon's floor tiles: InteriorFloor)"],
      [e['apart'] for e in Ct])
Cb = [E('dungeon_wall', 'cwe_in_vlandia_tavern_interior_a_0001', 'dungeon_wall', 0, 0, 30, lo=(-20, -20, 20), hi=(20, 20, 60)),
      E('bd_chair_b_01', 'sp_npc_barber', 'bd_chair_b_01', 5, 5, 40), E('ivy_european_02', 'ivy_02', 'ivy_european_02', -5, 5, 40)]
referee.mark_apart(Cb, frozenset(), {'sp_npc_barber': np.array([[5.3, 5.0, 40.0]])})
check('mark_apart (seeded): a chair under a spawn point the inspector places 0.3 m off stays the town\'s; the room-only ivy is the room\'s',
      [e['apart'] for e in Cb][1:] == [None, 'interior room (inside its pieces, holder not listed)'], [e['apart'] for e in Cb])
# one to one: a stack of the same prop (a market's pitchforks, 2 cm apart) matches each census piece to its own instance
Ws = World([('v.pack', 'p/0/0', 'v', 'mesh', 'fork', 'fork', 5.00, 0, 1, 1), ('v.pack', 'p/0/1', 'v', 'mesh', 'fork', 'fork', 5.02, 0, 1, 1)])
Cs = [dict(name='fork', parent='', metas=['fork'], visible=True, o=np.array([5.0, 0, 1]), R=np.eye(3)),
      dict(name='fork', parent='', metas=['fork'], visible=True, o=np.array([5.021, 0, 1]), R=np.eye(3))]
rs = referee.census_match(Cs, Ws, np.arange(2), np.array([0.0, 0, 0]), deg=None)[:4]
check('census: two stacked forks each meet their own instance, position only (2/2 both ways, not 2/2 and 1/2)', rs == (2, 2, 2, 2), rs)
# Gathering's patches: the seeded spot and its clump (run 20261128_191715: the census's loose baskets at cell 31_36, to 1 mm)
sp = referee.gathering_spots(31, 36)
check('gathering: cell 31_36 seeds its patch at (4042.248, 4693.887) and a clump plant at (4043.669, 4694.455), as the game placed them',
      len(sp) == 5 and math.hypot(sp[0][0] - 4042.248, sp[0][1] - 4693.887) < 0.002 and math.hypot(sp[1][0] - 4043.669, sp[1][1] - 4694.455) < 0.002, sp)
Cf = [E('foods_basket_cabbage', '', 'foods_basket_cabbage', 4043.6646, 4693.7016, 49.3),        # a clump piece on its spot
      E('foods_basket_cabbage', '', 'foods_basket_cabbage', 4045.0, 4693.7, 49.3),              # 1.3 m off: a real miss
      E('foods_basket_cabbage', 'cwe_piece_town_V1_0151', 'foods_basket_cabbage', 4043.6646, 4693.7016, 49.3)]   # a town's own
referee.mark_apart(Cf)
check('mark_apart: a loose basket on its seeded spot is a foraging patch; one off the spot or under a town piece is not',
      [bool(e['apart']) and e['apart'].startswith('foraging patch') for e in Cf] == [True, False, False], [e['apart'] for e in Cf])
# kit.prefabs: only a Prefabs file's top-level entries are prefabs; a nested child of the same name in an earlier file does not shadow one
import tempfile  # noqa: E402
import kit  # noqa: E402
with tempfile.TemporaryDirectory() as td:
    os.makedirs(os.path.join(td, 'Native', 'Prefabs'))
    open(os.path.join(td, 'Native', 'Prefabs', 'a.xml'), 'w').write('<prefabs><game_entity name="house"><children><game_entity name="plat">'
                                                                    '<components><meta_mesh_component name="arrow_new_icon"/></components></game_entity></children></game_entity></prefabs>')
    open(os.path.join(td, 'Native', 'Prefabs', 'b.xml'), 'w').write('<prefabs><game_entity name="plat"><components><meta_mesh_component name="plat_mesh"/>'
                                                                    '</components></game_entity></prefabs>')
    g0, e0, p0 = kit.GAME, kit.EXTRA_MODULE[0], dict(kit._PREFABS)
    kit.GAME, kit.EXTRA_MODULE[0], o0 = td, None, list(kit.OWN_PREFABS)
    kit.OWN_PREFABS[:] = []
    kit._PREFABS.clear()
    try:
        P = kit.prefabs(('Native',))
        got = (sorted(P), P['plat'].find('components/meta_mesh_component').get('name'))
    finally:
        kit.GAME, kit.EXTRA_MODULE[0] = g0, e0
        kit.OWN_PREFABS[:] = o0
        kit._PREFABS.clear(); kit._PREFABS.update(p0)
check('kit.prefabs: the top-level prefab wins over an earlier file\'s nested child of the same name (khuzait_platform_wooden_c)',
      got == (['house', 'plat'], 'plat_mesh'), got)
# a fishing pitch: the smoker and its net 2.5 m to the side, neither with a holder, and what hangs on them; a shore's smoker
# (its net 4.5 m off) and a town's own net are compared
Cf = [E('fish_smoker_a', '', 'fish_smoker_a', 100, 100, 5), E('fishnet_a', '', 'fishnet_a', 100 - 2.5 * math.sqrt(0.5), 100 + 2.5 * math.sqrt(0.5), 4.6),
      E('merchandise_fish_b', 'fish_smoker_a', 'merchandise_fish_b', 100.8, 99.2, 5.6), E('bd_roasting_spit_a', 'fish_smoker_a', 'bd_roasting_spit_a', 99.3, 99.3, 5.6),
      E('fish_smoker_a', '', 'fish_smoker_a', 300, 100, 5), E('fishnet_a', '', 'fishnet_a', 304.5, 100, 5),
      E('merchandise_fish_b', 'fish_smoker_a', 'merchandise_fish_b', 300.5, 100, 5.5),
      E('fishnet_a', 'cwe_piece_town_V7_port_0219', 'fishnet_a', 101, 101, 5), E('rock_a', '', 'rock_a', 100.5, 100.5, 5)]
referee.mark_apart(Cf)
PT = 'fishing pitch (ahead of the rider: Fishing.PlacePitch, state)'
check('mark_apart: a fishing pitch (smoker, its net 2.5 m aside, their fish and spits) is rider state; a smoker with its net 4.5 m off,'
      ' a town piece\'s net and a rock beside the pitch are compared', [e['apart'] for e in Cf] == [PT, PT, PT, PT, None, None, None, None, None],
      [e['apart'] for e in Cf])
done()
