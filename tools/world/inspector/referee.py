"""The game as referee (R-132 WP7; plan 8.4): a pair: tour run with the word "referee" writes, per stop, what the game loaded
(<stem>_census.tsv) and a ray grid (<stem>_rays.tsv) (CalradiaWorldEngine/src/Gameplay/Tests/Referee.cs). This compares them with
the inspector's reading of the same world:

- census, both ways: each census entity's meta meshes found among the inspector's instances within POS m and DEG degrees
  (game -> inspector), and each inspector instance the draw rules show from that eye within the census radius found in the
  census (inspector -> game). The plan's bar: 99.5 % both ways.
- rays: the same rays traced by the inspector's tracer; of the rays both hit, the share whose distances agree within the larger
  of 0.25 m and 1 % (the plan's bar: 98 %). The game's rays hit physics bodies, the tracer render meshes: a known gap.

  python -I referee.py <module> <world> <screens dir> [--stems a,b] [--out REFEREE.md]   (a no-game slot)"""
import glob
import math
import os
import re
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

NL, TAB = chr(10), chr(9)
POS, DEG, RADIUS = 0.05, 0.5, 600.0
from collections import Counter  # noqa: E402
MISS_G, MISS_I = Counter(), Counter()
RAY_ABS, RAY_REL = 0.25, 0.01
INTERIOR = ('cwe_in_',)      # the interior pockets' entities (run 20261128_145257: bd_chisel 1,361 under cwe_in_vlandia_dungeon)
POSN = []
STREAMED = []
APART_G = Counter()          # game-side misses with a named cause (mark_apart), per stop

# Pieces the game spins: a native WindMill script on the holder (torch_a_wm and its kin: orientation_fix, rotationSpeed 1000)
# turns the flame about the holder's axis, and the flame mesh's own local offset (scaled 14.5 times) traces a circle round the
# inspector's point; the census meets it anywhere on that circle. Run 20261128_191715: 232 torch flames over 3 towns, the census
# row 0.46-0.54 m from the inspector's (median 0.541, p90 0.542 at town_B5 and V7), in every direction. Matched within this.
SPIN = {'torch_flame_base': 0.56}
# A spawner shows its props near the player and takes them away farther out (the C#'s own radii: show, hide). Within show
# they must match; past hide the game holds none, so the inspector's are counted apart, not missed; between the two (a prop
# shown on the way in stays) one is compared if the census holds that mesh within a metre of it, else counted apart.
# (Signposts ShowRadius/HideRadius, Ambushes DressMetres and x 1.6, WorkLife NearMetres/DropMetres, NoticeBoards.Near,
# WildernessLife ShowRadius/HideRadius.)
REACH = {'spawn:Signposts': (250.0, 350.0), 'spawn:Ambushes': (450.0, 720.0), 'spawn:WorkLife': (400.0, 500.0),
         'spawn:NoticeBoards': (400.0, 400.0), 'spawn:WildernessLife': (900.0, 1100.0),
         # TavernLife sets out the nearest inn within 140 m of its centre and clears it past 320 m (a yard: 90 m from the door, 160 m):
         # its props lie up to ~35 m from the centre; LandLookouts raises a summit's cairn within 320 m, down past 380 m
         'spawn:TavernLife': (75.0, 360.0), 'spawn:LandLookouts': (320.0, 380.0)}
# WildernessLife.NightYard: an inn's torches and door fire (props 16-18) only while it is dark: none by day (8:00-17:00 at any season)
NIGHT = re.compile(r'^lp_inn_[^/]+/(16|17|18)(/|$)')


def _point(W, k, meta):
    """The inspector's point for a census compare: the instance's origin."""
    return W.M[k][:, 3]


def ancestry(C, reach=40.0):
    """Each census entity's chain of holders, by name: the census lists only entities with a mesh, with its parent's name, so
    each step goes to the nearest listed entity of that name within reach m, never one already in the chain (a prefab whose
    root and mesh child share a name, european_castle_wall_a_l2, looped on itself and never reached its cwe_piece_); the chain
    ends at a holder the census does not list (a group with no mesh). Sets e['chain'] (parent first)."""
    by = {}
    for e in C:
        by.setdefault(e['name'], []).append(e)
    for e in C:
        out, cur, p, seen = [e['parent']], e['parent'], e['o'], {id(e)}
        for _ in range(12):
            c = [x for x in by.get(cur, ()) if id(x) not in seen]
            if not cur or not c:
                break
            d = [float(np.linalg.norm(x['o'] - p)) for x in c]
            k = int(np.argmin(d))
            if d[k] > reach:
                break
            seen.add(id(c[k]))
            cur, p = c[k]['parent'], c[k]['o']
            out.append(cur)
        e['chain'] = out


def _boxes(C, test):
    """Axis boxes (lo, hi) of the census entities each passing test, one per holder (test's name, its index kept: merging the
    rooms of a name made one box of an arena's pieces 259 x 244 m over the whole town, and it named the town's walls apart)."""
    out = {}
    for e in C:
        g = test(e)
        if g:
            b = out.setdefault(g, [e['lo'].copy(), e['hi'].copy()])
            b[0] = np.minimum(b[0], e['lo'])
            b[1] = np.maximum(b[1], e['hi'])
    return out


def town_points(W):
    """{name: (n, 3) points}: where the inspector's world tables place an entity of each name, as a mesh row or a marker (a
    spawn point, a light, a script holder): mark_apart's guard for an unlisted holder of the town's own (sp_npc_barber's chair
    inside the tavern's box, run 20261128_191715)."""
    out = {}
    for k in range(W.n_base):
        out.setdefault(W.rows[k][5], []).append(W.M[k][:, 3])
    for m in W.markers:
        try:
            out.setdefault(m[1], []).append(np.array([float(m[2]), float(m[3]), float(m[4])]))
        except (ValueError, IndexError):
            pass
    return {k: np.array(v) for k, v in out.items()}


def mark_apart(C, town_labels=frozenset(), town_at=None):
    """Names the cause of the game-side pieces the inspector does not model, counted apart if (and only if) they miss:
    - an interior room's piece: an ancestor named cwe_in_* (InteriorLoader's rooms; the inspector loads no rooms: M7 T2
      judges them). Run 20261128_191715: 808 of 2,912 misses, the tavern's and the keep's props, the dungeon's ivy.
    - an interior room's piece whose holder the census does not list (a prefab group with no mesh, e.g. ivy_02): inside one
      room's listed pieces (+0.5 m), not under a settlement piece (cwe_piece_*), and its holder's name is a room's only (every
      census piece under that unlisted holder name lies inside a room). A holder name also used outside the rooms (a castle
      wall's, the torches' orientation_fix) never names a piece apart by bounds: seeded faults on run 20261128_191715 showed the
      bounds alone hiding 98 real town pieces at Sargot (wall merlons, keep sides, a gang leader's chairs). Nor does a holder
      whose name the inspector's own pieces carry (town_labels: a town prefab, european_castle_tower_round_a_l3 standing wholly
      inside the keep's box), nor a settlement shell (cwe_shell_*), nor one whose name the inspector's tables place within 4 m
      of the piece (town_at: a mesh-less spawn point; sp_npc_barber's chair stands 2.4 m from it).
    - a dungeon's floor: InteriorFloor's code-made tiles (empty_object, mesh IMono_Mesh, no parent) inside a dungeon room.
    - an unlisted holder's piece beside a room's piece: the nearest listed census piece within 0.75 m is a room's (a torch's
      flame, 0.4-0.7 m from its torch_a_wm).
    - a moored ship's piece (NavalPortStreamer: campaign state, T1 state): inside a hull's footprint (+6 m, any height: masts
      and rigging), not under a settlement piece.
    - a foraging patch (Gathering), on its seeded spot.
    - a fishing pitch (Fishing.PlacePitch, T1 state: laid on the bank ahead of the rider, one a 256 m cell): a smoker with no
      holder and its net with no holder PITCH_NET m to its side, and what hangs on them. Run 20261128_191715: one at each of
      three stops, 23 fish, 4 wood heaps, 2 spits a pitch. (ShoreDressing's smokers stand 4.5 m from their nets: compared.)
    Sets e['apart'] to the cause or None."""
    ancestry(C)
    pitch = _pitches(C)
    TOWN = ('cwe_piece_', 'cwe_shell_')
    in_room = lambda e: next((c for c in e['chain'] if c.startswith(INTERIOR)), None)    # noqa: E731
    boxes = _boxes(C, in_room)
    rooms = list(boxes.values())
    dungeons = [b for g, b in boxes.items() if 'dungeon' in g]
    hulls = [(lo - np.array([6.0, 6.0, 1e4]), hi + np.array([6.0, 6.0, 1e4])) for lo, hi in _hull_groups(C)]

    def inside(o):
        return any(np.all(o >= lo - 0.5) and np.all(o <= hi + 0.5) for lo, hi in rooms)
    # unlisted holder names (a chain's end) and whether every piece under each lies inside a room
    ends = {}
    for e in C:
        if not in_room(e) and not any(c.startswith(TOWN) for c in e['chain']):
            ends.setdefault(e['chain'][-1], []).append(e)
    room_only = {h for h, es in ends.items() if h and h not in town_labels and not h.startswith(TOWN) and all(inside(x['o']) for x in es)}
    listed = np.array([x['o'] for x in C]) if C else np.zeros((0, 3))
    for i, e in enumerate(C):
        e['apart'] = None
        town = any(c.startswith(TOWN) for c in e['chain'])
        if in_room(e):
            e['apart'] = 'interior room (its ancestry)'
            continue
        if (not e['parent'] and e['name'] == 'empty_object' and e['metas'] == ['IMono_Mesh']
                and any(np.all(e['o'] >= lo - 0.5) and np.all(e['o'] <= hi + 0.5) for lo, hi in dungeons)):
            e['apart'] = "interior room (a dungeon's floor tiles: InteriorFloor)"
            continue
        h = e['chain'][-1]
        near_town = town_at is not None and h in town_at and np.min(np.linalg.norm(town_at[h] - e['o'], axis=1)) <= 4.0
        if not town and h in room_only and not near_town and inside(e['o']):
            e['apart'] = 'interior room (inside its pieces, holder not listed)'
            continue
        if not town:
            d = np.linalg.norm(listed - e['o'], axis=1)
            d[i] = np.inf
            k = int(np.argmin(d)) if len(d) else -1
            if k >= 0 and d[k] <= 0.75 and in_room(C[k]):
                e['apart'] = 'interior room (beside a room piece, holder not listed)'
                continue
        if not town and any(np.all(e['o'] >= lo) and np.all(e['o'] <= hi) for lo, hi in hulls):
            e['apart'] = 'moored ship (campaign state: NavalPortStreamer)'
        elif not e['parent'] and e['name'] in GATHER and gathering_at(e['o'][0], e['o'][1]):
            e['apart'] = "foraging patch (Gathering: built along the player's path, on its seeded spot)"
        elif not town and any(float(np.linalg.norm(e['o'] - p)) < r for p, r in pitch) and (
                (e['parent'] == '' and e['name'] in PITCH) or (e['chain'][0] in PITCH and e['chain'][-1] == '')):
            e['apart'] = 'fishing pitch (ahead of the rider: Fishing.PlacePitch, state)'


PITCH, PITCH_NET = ('fish_smoker_a', 'fish_smoker_b', 'fishnet_a'), 2.5


def _pitches(C, tol=0.06, reach=4.0):
    """[(origin, reach)] of each fishing pitch's two roots: a smoker and a net, neither with a holder, PITCH_NET m apart on the
    ground plan (PlacePitch: the net at back + side * 2.5). Their pieces lie within reach m of a root."""
    tops = [e for e in C if e['parent'] == '' and e['name'] in PITCH]
    out = []
    for a in tops:
        for b in tops:
            if a is not b and b['name'] == 'fishnet_a' and abs(float(np.hypot(*(a['o'] - b['o'])[:2])) - PITCH_NET) < tol:
                out += [(a['o'], reach), (b['o'], reach)]
    return out


# Survival/Gathering.cs (alive_foraging, alive_foraging_saddle): a patch per 128 m cell or none, seeded by the cell, built only when
# the player passes 80-125 m from it on foot and gone past 170 m, six at most: the player's path decides which stand, so the
# inspector draws none. Its pieces are named apart only where they stand on the seeded spot to 5 cm (run 20261128_191715: 35 loose
# baskets and herbs at 7 cells, every one within 1 mm).
GATHER = {'foods_basket_cabbage', 'plant_cabbage', 'foods_basket_apple', 'shrub_b', 'mushroom_a1', 'mushroom_b2', 'flora_plant_d',
          'flora_plant_a'}
GATHER_CELL = 128.0


def gathering_spots(cx, cy):
    """Gathering.Build's patch at cell (cx, cy) and Clump's four round it, as (x, y) points (whatever the terrain's kind: the rolls
    are drawn in the same order for every kind), or [] for a cell with none."""
    import rng
    r = rng.Random(rng._i32(cx * 73856093 ^ cy * 19349663 ^ 0x5bd1e995))
    if r.next_double() > 0.55:
        return []
    x = (cx + 0.15 + 0.7 * r.next_double()) * GATHER_CELL
    y = (cy + 0.15 + 0.7 * r.next_double()) * GATHER_CELL
    r.next_double(); r.next_double()            # the kind's roll, the patch's turn
    out = [(x, y)]
    for _ in range(4):
        a, d = r.next_double() * math.pi * 2, 0.8 + r.next_double() * 1.6
        out.append((x + math.cos(a) * d, y + math.sin(a) * d))
        r.next_double()                         # its turn
    return out


def gathering_at(x, y, tol=POS):
    """A Gathering piece stands at (x, y): the seeded spot of this cell or a neighbour (a clump reaches 2.4 m over a cell's edge)."""
    for cx in {math.floor((x - 2.5) / GATHER_CELL), math.floor((x + 2.5) / GATHER_CELL)}:
        for cy in {math.floor((y - 2.5) / GATHER_CELL), math.floor((y + 2.5) / GATHER_CELL)}:
            if any(math.hypot(px - x, py - y) <= tol for px, py in gathering_spots(cx, cy)):
                return True
    return False


def _hull_groups(C, gap=40.0):
    """The hulls' footprints: a ship's hull pieces clustered within gap m, a box each. A War Sails hull: hull_* under hull_group
    (the galleys), or under mesh_holder a *ship* piece or its deckwater (the cogs: cog_ship, trade_cog_ship; run 20261128_191715,
    V7's port)."""
    hs = [e for e in C if (e['parent'] == 'hull_group' and e['name'].startswith('hull_'))
          or (e['parent'] == 'mesh_holder' and ('ship' in e['name'] or e['name'] == 'deckwater'))]
    groups = []
    for e in hs:
        for g in groups:
            if np.hypot(*(g[2] - e['o'])[:2]) < gap:
                g[0] = np.minimum(g[0], e['lo']); g[1] = np.maximum(g[1], e['hi'])
                break
        else:
            groups.append([e['lo'].copy(), e['hi'].copy(), e['o'].copy()])
    return [(g[0], g[1]) for g in groups]


def read_census(path):
    out = []
    for l in open(path, encoding='utf-8').read().splitlines():
        if l.startswith('#') or not l.strip():
            continue
        f = l.split(TAB)
        v = [float(x) for x in f[4:22]]
        R = np.array([v[3:6], v[6:9], v[9:12]])          # rows s, f, u
        out.append(dict(name=f[0], parent=f[1], metas=[m for m in f[2].split(',') if m], visible=f[3] == '1',
                        o=np.array(v[0:3]), R=R, lo=np.array(v[12:15]), hi=np.array(v[15:18]),
                        per_mesh=len(f) > 22 and f[22] == 'mesh', local=len(f) > 23 and f[23] == 'local'))
    return out


NEAR_IN, FAR_IN = 250.0, 800.0      # the game's flora cell reach (flora_cells_near_in_m, flora_cells_far_in_m: in the shipping profile)


def read_stream(path):
    """<stem>_stream.tsv (NativeSettlementLoader.RefereeStreamState): (player xyz or None, [units]); a unit: id, kind, cx, cy and
    near, unpacked, complete, removing, shown, shellin as bools, groups an int."""
    player, units = None, []
    for l in open(path, encoding='utf-8').read().splitlines():
        f = l.split(TAB)
        if f[0] == 'player':
            player = np.array([float(x) for x in f[1:4]])
        elif f[0] == 'unit':
            units.append(dict(id=f[1], kind=f[2], cx=float(f[3]), cy=float(f[4]), near=f[5] == '1', unpacked=f[6] == '1',
                              complete=f[7] == '1', removing=f[8] == '1', shown=f[9] == '1', shellin=f[10] == '1', groups=int(f[11])))
    return player, units


def unit_state(u):
    """'in' (every piece in the world), 'part' (some: still streaming in, or going), 'out'."""
    if u['complete'] and not u['removing']:
        return 'in'
    return 'part' if u['groups'] > 0 or u['removing'] else 'out'


CELL_ENT = re.compile(r'(?:cwe_flora_|cwe_piece_tile_f)([nf])_?(\d+)_(\d+)')


def census_cells(C):
    """The flora cells the game held at a stop, from the census itself (an entity cwe_flora_<n|f>_X_Y.. or under
    cwe_piece_tile_f<n|f>_X_Y..): run 20261128_191715 showed the loader's units miss the far cells (tile_ff_*) the scene holds,
    and file the near ones under two kinds."""
    out = set()
    for e in C:
        for t in (e['name'], e['parent']):
            m = CELL_ENT.match(t)
            if m:
                out.add(f'tile_f{m.group(1)}_{m.group(2)}_{m.group(3)}')
    return out


def census_parents(C):
    """The holders' names the census lists (a piece's parent)."""
    return {e['parent'] for e in C if e['parent']}


def stream_split(W, sel, units, held=None, player=None, census=None, clock=None, listed=()):
    """The inspector instances the game had streamed in at a stop, and a Counter of the rest by cause: a placed tree (native flora
    objects, which the census cannot list), a flora piece whose cell was out or part streamed (or not held at all), a settlement
    piece whose unit was out, a spawned prop out of its spawner's reach from the player (REACH; census: {meta: census
    origins}, for the band between show and hide). W.rows: [i, owner, key, .,
    kind, name]; a flora key starts with its cell id (tile_fn_.., tile_ff_..). listed: the holders the census names
    (census_parents): a world-scene group among them is compared, as the game lists its pieces."""
    flora = {u['id']: unit_state(u) for u in units if u['id'].startswith('tile_f')}
    for c in held or ():
        flora[c] = 'in'                 # the census holds it: the scene has the cell's pieces
    sett = {u['id']: unit_state(u) for u in units if not u['id'].startswith('tile_')}
    keep, why = [], Counter()
    for k in sel:
        row = W.rows[k]
        if row[4] == 'flora_tree':
            why['tree (a native flora object: not in the census)'] += 1
        elif row[4] == 'flora':
            st = flora.get(row[2].split('/')[0], 'not held')
            if st == 'in':
                keep.append(k)
            else:
                why[f'flora cell {st}'] += 1
        elif row[1] == 'scene.xscene' and str(row[4]).startswith('scene:') and str(row[4])[6:] in listed:
            # a group whose pieces the census does list (cwe_roadside: the road's wells, run 20261128_191715, 10 rows at their
            # spots to the centimetre, which were game-only misses while the whole class was set apart)
            keep.append(k)
        elif row[1] == 'scene.xscene' and str(row[4]).startswith('scene:'):
            # the world scene's own static groups (cwe_lg_farms, cwe_bridges): Scene.GetEntities does not return them, but the game's
            # rays meet them (run 20261128_191715: farms 121 of 176 rays at the same distance, bridges 45 of 47)
            why['world-scene group (not listed; rays meet it)'] += 1
        elif sett.get(row[1]) == 'out':
            why['settlement unit out'] += 1
        elif clock is not None and row[1] == 'spawn:WorkLife' and _spawned().work_at(row[5], row[2], clock) == 'idle':
            why["WorkLife: idle at the run's hour and season (WorkCalendar)"] += 1
        elif clock is not None and row[1] == 'spawn:WildernessLife' and NIGHT.match(row[2]) and 8.0 <= clock[2] < 17.0:
            why["WildernessLife: an inn's night torches by day (NightYard)"] += 1
        elif row[1] in REACH and player is not None and _out_of_reach(W, k, row[1], player, census):
            why[f'{row[1][6:]} prop out of its reach ({REACH[row[1]][0]:.0f}-{REACH[row[1]][1]:.0f} m)'] += 1
        elif clock is not None and row[1] == 'spawn:WorkLife' and not _held(W, k, census):
            why["WorkLife: not drawn (the calendar's lottery on the campaign day and the thrift)"] += 1
        else:
            keep.append(k)
    return np.array(keep, np.int64), why


def _spawned():
    import spawned
    return spawned


def _held(W, k, census):
    """The census holds instance k's mesh within a metre of it."""
    c = (census or {}).get(W.shapes[int(W.shape[k])][0].replace('rt:', '', 1))
    return c is not None and np.min(np.linalg.norm(c - W.M[k][:, 3], axis=1)) <= 1.0


def _out_of_reach(W, k, src, player, census):
    """REACH's rule for one spawned instance: within show, in reach; past hide, out; between, in only where the census holds
    its mesh within a metre (no census given: out past show)."""
    show, hide = REACH[src]
    d = np.hypot(*(W.M[k][:2, 3] - player[:2]))
    if d <= show:
        return False
    if d > hide or census is None:
        return True
    c = census.get(W.shapes[int(W.shape[k])][0].replace('rt:', '', 1))
    return c is None or np.min(np.linalg.norm(c - W.M[k][:, 3], axis=1)) > 1.0


def census_points(C):
    """{meta: census origins (n, 3)}, shown or hidden."""
    out = {}
    for e in C:
        for m in e['metas']:
            out.setdefault(m, []).append(e['o'])
    return {m: np.array(v) for m, v in out.items()}


def held_hidden(C, W, idx, pos=POS):
    """The inspector instances (of idx) the game holds at the same spot, the same mesh, but hidden at that stop (a crop's other
    seasons, a torch by day) and shows no copy of there: the inspector draws what the game hides. (A shown copy at the same spot
    wins: the game keeps hidden stand-ins beside some shown pieces, run 20261128_191715.)"""
    H, V = {}, {}
    for e in C:
        for m in e['metas']:
            (V if e['visible'] else H).setdefault(m, []).append(e['o'])
    H = {m: np.array(v) for m, v in H.items()}
    V = {m: np.array(v) for m, v in V.items()}
    out = []
    for k in idx:
        m = W.shapes[int(W.shape[k])][0].replace('rt:', '', 1)
        p = _point(W, k, m)[:3]
        r = SPIN.get(m, pos)
        if m in H and np.min(np.linalg.norm(H[m] - p, axis=1)) <= r and not (m in V and np.min(np.linalg.norm(V[m] - p, axis=1)) <= r):
            out.append(int(k))
    return out


def late_cells(units, player):
    """Flora cells the game's own rule wants in (centre within NEAR_IN of the player for a near cell, FAR_IN for a far one) that
    are not: streaming behind."""
    if player is None:
        return []
    return [u['id'] for u in units if u['id'].startswith('tile_f') and unit_state(u) != 'in'
            and np.hypot(u['cx'] - player[0], u['cy'] - player[1]) <= (NEAR_IN if u['id'].startswith('tile_fn') else FAR_IN)]


def read_rays(path):
    a = np.array([[float(x) for x in l.split(TAB)] for l in open(path, encoding='utf-8').read().splitlines()
                  if l.strip() and not l.startswith('#')])
    return a                                              # i j ox oy oz dx dy dz dist terrain


def census_match(C, W, idx, eye, pos=POS, deg=DEG, skip_parent=()):
    """(game -> inspector matched, of; inspector -> game matched, of; examples of misses each way). idx: the inspector instances
    drawn from eye within RADIUS. An instance matches a census meta when its shape's meta is that name and its origin lies within
    pos m of the entity's origin, its rotation within deg (the columns' directions); deg None: position only. skip_parent: census
    entities whose parent starts so are left out (interior pockets the inspector does not load yet: C1 'later', M7 T2). A census
    entity mark_apart named (e['apart']) that misses is counted in APART_G by its cause, not in the game side's total. A spinning
    meta (SPIN) matches within its circle."""
    meta = np.array([W.shapes[int(W.shape[k])][0].replace('rt:', '', 1) for k in idx])   # (our own models: rt:<name> in the library)
    P = np.array([_point(W, k, meta[j])[:3] for j, k in enumerate(idx)]).reshape(-1, 3)
    cell = {}
    for j, p in enumerate(P):
        cell.setdefault((meta[j], int(p[0] // 1), int(p[1] // 1)), []).append(j)
    used = np.zeros(len(idx), bool)
    g_ok = g_n = 0
    miss_g = []
    cosd = math.cos(math.radians(deg)) if deg is not None else -1.0
    for e in C:
        if not e['visible'] or not e['metas'] or np.hypot(*(e['o'][:2] - eye[:2])) > RADIUS or e['parent'].startswith(tuple(skip_parent) or (chr(0),)):
            continue
        for m in e['metas']:
            g_n += 1
            # the nearest instance not yet matched that passes (one to one: a stack of the same prop, 30 pitchforks on a market
            # pile within 5 cm of each other, matched each census piece to the first instance in reach, used or not, and left the
            # rest as false inspector-only misses; R-132, 29 Nov)
            hit, best = None, None
            tol = SPIN.get(m, pos)
            Rg = None
            for dx in (-1, 0, 1):
                for dy in (-1, 0, 1):
                    for j in cell.get((m, int(e['o'][0] // 1) + dx, int(e['o'][1] // 1) + dy), ()):
                        if used[j]:
                            continue
                        d = float(np.linalg.norm(P[j] - e['o']))
                        if d > tol or (best is not None and d >= best):
                            continue
                        if deg is not None:
                            A = W.M[idx[j]][:, :3]
                            An = A / np.maximum(np.linalg.norm(A, axis=0), 1e-9)
                            if Rg is None:
                                Rg = e['R'].T / np.maximum(np.linalg.norm(e['R'].T, axis=0), 1e-9)   # columns s, f, u
                            if not np.all(np.sum(An * Rg, axis=0) >= cosd):
                                continue
                        hit, best = j, d
            if hit is None and e.get('apart'):
                APART_G[e['apart']] += 1
                g_n -= 1
            elif hit is None:
                MISS_G[m] += 1
                if len(miss_g) < 12:
                    miss_g.append(f"{e['name']} ({m}) at ({e['o'][0]:.1f},{e['o'][1]:.1f},{e['o'][2]:.1f})")
            else:
                g_ok += 1
                used[hit] = True
    for j in np.nonzero(~used)[0]:
        MISS_I[meta[j]] += 1
    miss_i = [f'{W.rows[idx[j]][5]} ({meta[j]}, {W.rows[idx[j]][1]}) at ({P[j][0]:.1f},{P[j][1]:.1f},{P[j][2]:.1f})'
              for j in np.nonzero(~used)[0][:12]]
    return g_ok, g_n, int(used.sum()), len(idx), miss_g, miss_i


def ray_agree(game_d, insp_d):
    """(rays both hit, of them agreeing within max(RAY_ABS, RAY_REL x distance), game-only hits, inspector-only hits)."""
    g, t = np.asarray(game_d), np.asarray(insp_d)
    gh, th = g >= 0, np.isfinite(t)
    both = gh & th
    ok = both & (np.abs(g - t) <= np.maximum(RAY_ABS, RAY_REL * g))
    return int(both.sum()), int(ok.sum()), int((gh & ~th).sum()), int((th & ~gh).sum())


def main():
    import argparse
    import kit
    import grounds
    import tracer
    import views
    import wi
    ap = argparse.ArgumentParser()
    ap.add_argument('module'); ap.add_argument('world'); ap.add_argument('screens')
    ap.add_argument('--stems', default='')
    ap.add_argument('--out', default=None)
    ap.add_argument('--spawned', default='', help='the variant of the spawned layer (spawned.py --variant)')
    ap.add_argument('--clock', default='', help='the run\'s work calendar, season,day,hour: the game log\'s '
                    '"alive: work life on -- Summer, day 1, 12.0 h" is Summer,1,12 (default: none, every hour and season)')
    a = ap.parse_args()
    clock = None
    if a.clock:
        cs = a.clock.split(',')
        clock = (cs[0], int(cs[1]) - 1, float(cs[2]))
        lp = _spawned().use_land_plan(a.module, a.world)   # (WorkSites' furlongs: worked at the clock by the land plan, or idle)
        print(f'referee: land plan {"none (the calendar alone)" if lp is None else f"{lp.rows} rows on {len(lp.by)} furlongs"}')
    W = wi.Loaded(a.world, flora=True, spawned=a.spawned)          # (the placed flora too: the game's rays hit the trees; the spawned layer is wi's default)
    lib = kit.Library()
    stems = [os.path.basename(p)[:-len('_census.tsv')] for p in sorted(glob.glob(os.path.join(a.screens, '*_census.tsv')))]
    if a.stems:
        stems = [s for s in stems if any(x in s for x in a.stems.split(','))]
    town_labels = frozenset(r[5] for r in W.rows[:W.n_base])     # the names the inspector's own placed pieces carry
    town_at = town_points(W)
    lines = [f'# The game as referee on {a.world} (R-132 WP7)', '',
             '| Stop | Census game -> inspector | Inspector -> game | Rays both hit | Agree (max 0.25 m, 1 %) | Game only | Inspector only |',
             '|---|---|---|---|---|---|---|']
    notes = []
    for s in stems:
        C = read_census(os.path.join(a.screens, s + '_census.tsv'))
        mark_apart(C, town_labels, town_at)
        Rr = read_rays(os.path.join(a.screens, s + '_rays.tsv'))
        eye = Rr[0, 2:5]
        box = (eye[0] - RADIUS, eye[1] - RADIUS, eye[0] + RADIUS, eye[1] + RADIUS)
        sel = views.select(W, box, eye[:2])
        sel = np.array([k for k in sel if np.hypot(*(W.M[k][:2, 3] - eye[:2])) <= RADIUS], np.int64)
        g_ok, g_n, i_ok, i_n, mg, mi = census_match(C, W, sel, eye)
        sel2 = np.array([k for k in sel if W.rows[k][4] != 'flora_tree'], np.int64)    # the census never lists the placed trees
        mg0, mi0 = MISS_G.copy(), MISS_I.copy()
        p = census_match(C, W, sel2, eye, deg=None, skip_parent=INTERIOR)
        MISS_G.clear(); MISS_G.update(mg0); MISS_I.clear(); MISS_I.update(mi0)
        POSN.append((s, p[0], p[1], p[2], p[3], len(sel) - len(sel2)))
        sp_ = os.path.join(a.screens, s + '_stream.tsv')
        if os.path.exists(sp_):
            player, units = read_stream(sp_)
            sel3, why = stream_split(W, sel, units, census_cells(C), player, census_points(C),
                                     clock=clock, listed=census_parents(C))
            hid = set(held_hidden(C, W, sel3))
            if hid:
                why['the game holds it hidden'] = len(hid)
                sel3 = np.array([k for k in sel3 if int(k) not in hid], np.int64)
            MISS_G.clear(); MISS_I.clear(); APART_G.clear()
            q = census_match(C, W, sel3, eye, deg=None, skip_parent=INTERIOR)
            for k_, v_ in APART_G.items():
                why['game: ' + k_] = v_
            top = (MISS_G.most_common(8), MISS_I.most_common(8))
            qs = census_match(C, W, sel3, eye, skip_parent=INTERIOR)
            MISS_G.clear(); MISS_G.update(mg0); MISS_I.clear(); MISS_I.update(mi0)
            STREAMED.append((s, q, qs, why, late_cells(units, player), top))
        rays = np.concatenate([Rr[:, 2:5], Rr[:, 5:8]], 1).astype(np.float32)
        # the physics view: flora has no collision body the ray meets but a tree's trunk, and the tracer draws crowns (run
        # 20261128_140307 at Sargot east: 1,302 rays only the tracer hit, all tree crowns): no flora and no placed trees here
        rbox = (eye[0] - 3000, eye[1] - 3000, eye[0] + 3000, eye[1] + 3000)   # (the game's rays reach 3,000 m: so does the scene)
        rsel = np.array([k for k in views.select(W, rbox, eye[:2]) if W.rows[k][4] not in ('flora', 'flora_tree')], np.int64)
        # the game's ray (physics) and terrain queries run on the COARSE ground; the fine ground is drawn over it for the eye
        # (run 20261128_140307: game terrain minus our coarse -0.009 m median, minus our fine +0.137 m at a road stop)
        grids = [g_ for g_ in (grounds.coarse(a.module, a.world).crop(*rbox),) if g_ is not None]
        sp = os.path.join(tracer.WORK, f'ref_{os.getpid()}.bin')
        os.makedirs(tracer.WORK, exist_ok=True)
        tracer.write_scene(sp, lib, W, rsel, eye, grids, grounds.sea_level(a.module, a.world))
        kind, ident, t, n_, _ = tracer.trace(sp, rays, far=3000.0, log=None)
        os.remove(sp)
        td = np.where(kind > 0, t, np.inf)
        both, ok, go, io = ray_agree(Rr[:, 8], td)
        lines.append(f'| {s} | {g_ok}/{g_n} ({g_ok / max(1, g_n):.1%}) | {i_ok}/{i_n} ({i_ok / max(1, i_n):.1%}) | {both} | {ok} ({ok / max(1, both):.1%}) | {go} | {io} |')
        if mg:
            notes.append(f'{s}: game entities with no inspector instance (first): ' + '; '.join(mg[:6]))
        if mi:
            notes.append(f'{s}: inspector instances not in the census (first): ' + '; '.join(mi[:6]))
    lines += ['', 'Position only (same mesh within 5 cm, rotation and scale not compared), interior pockets left out of the game side and the'
              ' placed trees (flora_tree) out of the inspector side, as the census does not list them:', '',
              '| Stop | Game -> inspector | Inspector -> game | Placed trees left out |', '|---|---|---|---|']
    lines += [f'| {s} | {a}/{b} ({a / max(1, b):.1%}) | {c}/{d} ({c / max(1, d):.1%}) | {t} |' for s, a, b, c, d, t in POSN]
    if STREAMED:
        lines += ['', 'As streamed (the stop\'s _stream.tsv): the inspector side only what the game had streamed in; interiors out of the game side.'
                  ' Position only, then strict (rotation within 0.5 deg, from the mesh\'s own frame where the census has it):', '',
                  '| Stop | Game -> inspector | Inspector -> game | Strict game -> inspector | Strict inspector -> game | Left out (cause) | Cells late by the game\'s rule |',
                  '|---|---|---|---|---|---|---|']
        for s, q, qs, why, late, top in STREAMED:
            lines.append(f'| {s} | {q[0]}/{q[1]} ({q[0] / max(1, q[1]):.1%}) | {q[2]}/{q[3]} ({q[2] / max(1, q[3]):.1%}) | '
                         f'{qs[0]}/{qs[1]} ({qs[0] / max(1, qs[1]):.1%}) | {qs[2]}/{qs[3]} ({qs[2] / max(1, qs[3]):.1%}) | '
                         + ', '.join(f'{k} {v}' for k, v in why.most_common()) + f' | {len(late)} |')
        lines += ['', 'As streamed, the names missed most (position only), per stop:', '']
        for s, q, qs, why, late, top in STREAMED:
            lines.append(f'- {s}: game only: ' + ', '.join(f'{k} {v}' for k, v in top[0]) + '; inspector only: '
                         + ', '.join(f'{k} {v}' for k, v in top[1]))
    txt = NL.join(lines + [''] + ['Misses by name, all stops (the first 25 each way):', '', 'game -> inspector: ' + ', '.join(f'{k} {v}' for k, v in MISS_G.most_common(25)),
                                    '', 'inspector -> game: ' + ', '.join(f'{k} {v}' for k, v in MISS_I.most_common(25)), ''] + notes) + NL
    print(txt)
    if a.out:
        open(a.out, 'w', encoding='utf-8', newline='').write(txt)


if __name__ == '__main__':
    main()
