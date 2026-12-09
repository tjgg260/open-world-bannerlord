"""The world inspector's M7 rules (R-132; plan 8.1): T1, props made by game code, and T2, rooms through roofs and sky pockets.

T1  Every call site in the mod's source that makes an entity (spawners.py) has a contract row in spawners.tsv, and every row a
    call site. A fixed row has a port in spawned.py, whose props are judged as pieces (S1, S2, W8, S4-S8: src 'spawn:<spawner>');
    a fixed row with none is "could not judge" (C6 fails it, so it is never silent). State, outside, world, engine and test rows
    are counted with their reason. A site with no row, or a row with no site, fails.

T2  Rooms (interiors_in_buildings_<w>.tsv, then the extra file under interiors_extra_rows: InBuildings.Load): the room's scene
    (SandBox SceneObj, its entities about its sp_player, as stream_interiors.py cuts it) is placed at the row's frame (yaw about
    up, scale, origin) and every vertex of its meshes above the drawn ground must have a piece of its own settlement over it: an
    upward ray from the vertex meets the settlement's pieces (a roof, an upper floor, a wall's top). A vertex with nothing over it
    is open to the sky: the room shows through the roof or out of the walls (D021). T2_MIN of them is a finding, T2_FAIL of the
    judged vertices a fail. An arena in its town's ring loads only its working pieces (exempt). Not judged: a room's wall that
    shows through a house's wall under its eaves (an upward ray meets the eave).
    Sky pockets (InteriorLoader.Begin): every location of a settlement in the catalog (native_interiors4/_interiors 'L' rows)
    with no room in its building and not shut (interiors_closed: tavern, lord's hall, prison) is a pocket over the settlement's
    centre, PocketHeight + PocketStep * k up (k its place in InteriorLoader.Order); portal doors show it while the player is near its door, so it hangs in the town's
    sky: a finding per settlement (the rooms, their heights)."""
import math
import os
import sys
import xml.etree.ElementTree as ET

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from rules import Result  # noqa: E402

NL, TAB = chr(10), chr(9)
T2_MIN = 3              # vertices open to the sky: a finding
T2_FAIL = 0.05          # share of a room's judged vertices open to the sky: a fail
T2_TOL = 0.05           # a vertex this close under a covering face, or under the ground, counts as covered (m)
T2_NEAR = 6.0           # the settlement's pieces within this of the room's box are its cover (m)
T2_MAX_PTS = 4000       # vertices judged per room at most (an even sample)
SHUT = ('tavern', 'lordshall', 'prison')
ORDER = ('tavern', 'lordshall', 'prison', 'arena', 'house_1', 'house_2', 'house_3', 'port')   # InteriorLoader.Order: the k of a pocket
POCKET_H, POCKET_STEP = 400.0, 200.0


# ---------------------------------------------------------------------------------------------------------------- T1

def t1(src=None, table=None, ported=None, S=None):
    import spawners
    import spawned
    S = spawned.settings() if S is None else S
    found = spawners.sites(src or spawners.SRC)
    rows = spawners.load(table or spawners.TABLE)
    ported = set(spawned.PORTS) if ported is None else set(ported)
    r = Result('T1', 'props made by game code: a contract row per call site (spawners.tsv), fixed-place spawners run offline')
    missing, stale, bad = spawners.check(rows, found)
    at = {s[:3]: s[3] for s in found}
    r.cov['eligible'] = len(found)
    for f, m, n, li in missing:
        r.add('fail', f'{f} {m} #{n}', f'{f}:{li}', 'a call site that makes an entity has no contract row (spawners.tsv)', key=f'nosite:{f}:{m}:{n}')
    for x in stale:
        r.add('fail', f"{x['file']} {x['method']} #{x['n']}", x['file'], 'a contract row with no call site (moved or gone: update spawners.tsv)',
              key=f"stale:{x['file']}:{x['method']}:{x['n']}")
    for x, why in bad:
        r.add('fail', f"{x['file']} {x['method']} #{x['n']}", x['file'], why, key=f"bad:{x['file']}:{x['method']}:{x['n']}")
    for x in rows:
        k = (x['file'], x['method'], x['n'])
        if k not in at:
            continue
        place = f"{x['file']}:{at[k]}"
        if x['cls'] == 'fixed':
            if x['port'] not in ('', '-') and x['port'] in ported:
                r.cov['judged'] += 1
            elif x['switch'] not in ('', '-') and x['switch'] in S and not spawned.on(S, x['switch']):
                r.exempt('off in the profile (ported when its switch ships)')
            else:
                r.cant(f"{x['file']} {x['method']} #{x['n']}", place, f"a fixed-place spawner with no offline port yet ({x['what']}; {x['reason']})",
                       key=f"port:{x['file']}:{x['method']}:{x['n']}")
        elif x['cls'] == 'fixed_gap':
            r.exempt('fixed_gap (a T1 finding, known red)')
            r.add('finding', f"{x['file']} {x['method']} #{x['n']}", place,
                  f"a fixed-place spawner the inspector cannot run offline yet: {x['reason']} ({x['what']})", key=f"gap:{x['file']}:{x['method']}:{x['n']}")
        else:
            r.exempt(x['cls'])
    by = {}
    for x in rows:
        by[x['cls']] = by.get(x['cls'], 0) + 1
    r.notes.append(f"{len(found)} call sites in {len({s[0] for s in found})} files; rows by class {by}; ports {sorted(ported)}")
    return r


# ---------------------------------------------------------------------------------------------------------------- T2 rooms

def room_rows(M, scene, S, files=None):
    """[(key, row dict, source file)] as InBuildings.Load reads them: the world's own table, then the extra file's rows it lacks.
    files: [(path, extra)] in place of the world's (a replay of an older table)."""
    import spawned
    out, have = [], set()
    if files is None:
        files = [(os.path.join(M, f'interiors_in_buildings_{scene}.tsv'), False)]
        if spawned.on(S, 'interiors_extra_rows'):
            files.append((os.path.join(M, f'interiors_in_buildings_extra_{scene}.tsv'), True))
    for p, extra in files:
        for l in (open(p, encoding='utf-8').read().splitlines() if os.path.exists(p) else ()):
            if not l.strip() or l.startswith('#'):
                continue
            f = l.split(TAB)
            if len(f) < 7:
                continue
            key = f[0] + '|' + f[1]
            if key in have:
                continue
            have.add(key)
            try:
                row = dict(settlement=f[0], location=f[1], x=float(f[2]), y=float(f[3]), z=float(f[4]), yaw=float(f[5]),
                           scale=float(f[6]), scene=f[7] if len(f) > 7 and f[7] not in ('', '-') else None,
                           ring=next((x for x in f[8:] if x.startswith('ring=')), None))
            except ValueError:
                continue
            out.append((key, row, os.path.basename(p)))
    return out


def room_frame(row):
    """InBuildings.Load: Identity, RotateAboutUp(yaw), ApplyScaleLocal(scale), origin."""
    c, s = math.cos(row['yaw']), math.sin(row['yaw'])
    M = np.eye(4)
    M[:3, :3] = np.array([[c, -s, 0.0], [s, c, 0.0], [0.0, 0.0, 1.0]]) * row['scale']
    M[:3, 3] = (row['x'], row['y'], row['z'])
    return M




def pack_scenes(path):
    """A stream pack's piece scenes: [(piece name, root element)] (the kit's layout: name, byte count, xml)."""
    data, i, out = open(path, 'rb').read(), 0, []
    while i < len(data):
        j = data.index(b'\n', i); pname = data[i:j].decode('latin1'); i = j + 1
        j = data.index(b'\n', i); nb = int(data[i:j]); i = j + 1
        try:
            out.append((pname, ET.fromstring(data[i:i + nb])))
        except ET.ParseError:
            pass
        i += nb
    return out


def room_instances(Mod, scene, row, name):
    """The room as the game loads it, as instances in the world: the pieces of its scene in the world's interiors pack
    (StreamPacks/<w>_<set>/<scene>.pack, InteriorCatalog.PackDir: cut by stream_interiors.py about the scene's sp_player, its
    variants, siege dressing and drops already out) at the row's frame. -> (instances, source) or (None, why)."""
    import kit
    w = kit.World(Mod, scene)
    for setname in ('interiors4', 'interiors'):
        p = os.path.join(Mod, 'StreamPacks', f'{scene}_{setname}', name + '.pack')
        if os.path.exists(p):
            P = room_frame(row)
            for pname, root in pack_scenes(p):
                es = root.find('entities')
                for k, e in enumerate(es.findall('game_entity') if es is not None else ()):
                    w._entity(e, P, 'room:' + name, f"{row['settlement']}|{row['location']}/{pname}/{k}", row['settlement'], 'room')
            return w.inst, f'{scene}_{setname}/{name}.pack'
    return None, f'no {name}.pack in StreamPacks/{scene}_interiors4 or _interiors'


def tris_of(lib, shape, M):
    """World triangles (n, 3, 3) of a shape under a 3 x 4 or 4 x 4 matrix."""
    meta, meshes = shape
    T = lib.shape(meta, list(meshes) if meshes else None).reshape(-1, 3, 3).astype(np.float64)
    if not len(T):
        return T
    R, t = np.asarray(M)[:3, :3], np.asarray(M)[:3, 3]
    return T @ R.T + t


def covered(P, C, tol=T2_TOL, chunk=256):
    """For points P (n, 3): is there a face of C (m, 3, 3) straight above (its height at the point's x, y over the point's z - tol)?"""
    out = np.zeros(len(P), bool)
    if not len(C) or not len(P):
        return out
    a, b, c = C[:, 0], C[:, 1], C[:, 2]
    lo, hi = C[:, :, :2].min(1), C[:, :, :2].max(1)
    top = C[:, :, 2].max(1)
    d = (b[:, 1] - c[:, 1]) * (a[:, 0] - c[:, 0]) + (c[:, 0] - b[:, 0]) * (a[:, 1] - c[:, 1])
    ok = np.abs(d) > 1e-9
    a, b, c, lo, hi, top, d = a[ok], b[ok], c[ok], lo[ok], hi[ok], top[ok], d[ok]
    for s in range(0, len(P), chunk):
        p = P[s:s + chunk]
        x, y, z = p[:, 0:1], p[:, 1:2], p[:, 2:3]
        cand = (x >= lo[:, 0] - 1e-6) & (x <= hi[:, 0] + 1e-6) & (y >= lo[:, 1] - 1e-6) & (y <= hi[:, 1] + 1e-6) & (top > z[:, 0:1] - tol)
        ii, jj = np.nonzero(cand)
        if not len(ii):
            continue
        px, py, pz = p[ii, 0], p[ii, 1], p[ii, 2]
        l1 = ((b[jj, 1] - c[jj, 1]) * (px - c[jj, 0]) + (c[jj, 0] - b[jj, 0]) * (py - c[jj, 1])) / d[jj]
        l2 = ((c[jj, 1] - a[jj, 1]) * (px - c[jj, 0]) + (a[jj, 0] - c[jj, 0]) * (py - c[jj, 1])) / d[jj]
        l3 = 1.0 - l1 - l2
        inside = (l1 >= -1e-6) & (l2 >= -1e-6) & (l3 >= -1e-6)
        zz = l1 * a[jj, 2] + l2 * b[jj, 2] + l3 * c[jj, 2]
        hit = inside & (zz > pz - tol)
        out[s + ii[hit]] = True
    return out


def judge_room(room_tris, cover_tris, ground_at, max_pts=T2_MAX_PTS):
    """-> dict(points, under_ground, judged, open, worst (point, height over the nearest cover below it or the ground))."""
    V = np.unique(np.round(room_tris.reshape(-1, 3), 2), axis=0)
    if len(V) > max_pts:
        V = V[np.linspace(0, len(V) - 1, max_pts).astype(int)]
    g = ground_at(V[:, 0], V[:, 1])
    under = np.isfinite(g) & (V[:, 2] < g + T2_TOL)
    J = V[~under]
    cov = covered(J, cover_tris)
    O = J[~cov]
    worst = None
    if len(O):
        gg = ground_at(O[:, 0], O[:, 1])
        k = int(np.nanargmax(O[:, 2] - np.where(np.isfinite(gg), gg, O[:, 2])))
        worst = (O[k], float(O[k, 2] - (gg[k] if np.isfinite(gg[k]) else O[k, 2])))
    return dict(points=len(V), under_ground=int(under.sum()), judged=len(J), open=len(O), open_pts=O, worst=worst)


def t2_rooms(Mod, scene, W, lib, S, rows=None, ground_at=None, log=print):
    import grounds
    import rules
    r = Result('T2', 'rooms inside their buildings: nothing of the room open to the sky (D021)')
    if not __import__('spawned').on(S, 'interiors_in_buildings'):
        r.notes.append('interiors_in_buildings is off: no rooms in buildings')
        return r
    rows = room_rows(Mod, scene, S) if rows is None else rows
    if ground_at is None:
        ground_at = grounds.fine(Mod, scene).at
    for key, row, src in rows:
        r.cov['eligible'] += 1
        obj = f"{row['settlement']} {row['location']}"
        place = f"({row['x']:.0f},{row['y']:.0f})"
        if row['ring']:
            r.exempt('arena in its ring (working pieces only)')
            continue
        if not row['scene']:
            r.cant(obj, place, "no scene named: the loader's own choice (LocationComplex) is not read offline", key=key)
            continue
        inst, how = room_instances(Mod, scene, row, row['scene'])
        if inst is None:
            r.cant(obj, place, how, key=key)
            continue
        lib.extract(sorted({i['shape'][0] for i in inst}), log=None)
        RT = [tris_of(lib, i['shape'], i['M']) for i in inst if lib.has(i['shape'][0])]
        RT = np.concatenate([t for t in RT if len(t)]) if RT else np.zeros((0, 3, 3))
        if not len(RT):
            r.cant(obj, place, f"scene {row['scene']}: no meshes resolved", key=key)
            continue
        lo, hi = RT.reshape(-1, 3).min(0) - T2_NEAR, RT.reshape(-1, 3).max(0) + T2_NEAR
        cov_idx = [k for k in range(getattr(W, 'n_base', len(W.rows))) if W.rows[k][3] == row['settlement'] and not rules.is_copy(W.rows[k])
                   and lo[0] <= W.M[k][0, 3] <= hi[0] and lo[1] <= W.M[k][1, 3] <= hi[1]]
        CT = [tris_of(lib, W.shapes[int(W.shape[k])], W.M[k]) for k in cov_idx if lib.has(W.shapes[int(W.shape[k])][0])]
        CT = np.concatenate([t for t in CT if len(t)]) if CT else np.zeros((0, 3, 3))
        j = judge_room(RT, CT, ground_at)
        r.cov['judged'] += 1
        share = j['open'] / max(1, j['judged'])
        what = (f"{j['open']} of {j['judged']} vertices above the ground open to the sky ({100 * share:.1f} %); {len(cov_idx)} pieces of "
                f"{row['settlement']} as cover, {len(CT):,} faces; {row['scene']} at z {row['z']:.3f}, yaw {row['yaw']:.4f} ({src}; {how})")
        if j['open'] >= T2_MIN:
            p, h = j['worst']
            r.add('fail' if share > T2_FAIL else 'finding', obj, f'({p[0]:.1f},{p[1]:.1f},{p[2]:.1f})',
                  what + f"; the highest {h:.2f} m over the ground", key=f"room:{key}")
        else:
            r.explain(obj, place, what, key=f"room:{key}")
        if log:
            log(f'T2 {obj}: {what}')
    return r


# ---------------------------------------------------------------------------------------------------------------- T2 pockets

def catalog(M, scene):
    """{settlement: [(location, door (x, y, z) or None)]} from the newest interiors set present (InteriorCatalog.Sets)."""
    for setname in ('interiors4', 'interiors'):
        p = os.path.join(M, f'native_{setname}_{scene}.tsv')
        if not os.path.exists(p):
            continue
        out = {}
        for l in open(p, encoding='utf-8').read().splitlines():
            f = l.split(TAB)
            if len(f) < 10 or f[0] != 'L':
                continue
            try:
                door = (float(f[7]), float(f[8]), float(f[9]))
                door = None if any(v != v for v in door) else door
            except ValueError:
                door = None
            out.setdefault(f[1], []).append((f[2], door))
        return out, setname
    return {}, None


def t2_pockets(Mod, scene, S, rooms=None, ground_at=None):
    """Sky pockets over settlements (module doc). rooms: the placed rooms' keys ('settlement|location')."""
    import grounds
    import spawned
    r = Result('T2p', 'no sky pocket over a settlement (rooms with no building of their own)')
    if not spawned.on(S, 'interiors', 1):
        r.notes.append('interiors is off: no pockets')
        return r
    placed = {k for k, _row, _src in room_rows(Mod, scene, S)} if rooms is None else set(rooms)
    if not spawned.on(S, 'interiors_in_buildings'):
        placed = set()
    cat, setname = catalog(Mod, scene)
    cen = {}
    p = os.path.join(Mod, f'native_settlements_{scene}.tsv')
    for l in (open(p, encoding='utf-8') if os.path.exists(p) else ()):
        f = l.rstrip(NL).split(TAB)
        try:
            cen[f[0]] = (float(f[2]), float(f[3]))
        except (ValueError, IndexError):
            pass
    if ground_at is None:
        ground_at = grounds.fine(Mod, scene).at
    closed = spawned.on(S, 'interiors_closed')
    for sett, locs in sorted(cat.items()):
        doors = dict(locs)
        c = cen.get(sett) or next((d[:2] for d in doors.values() if d), None)
        g = float(ground_at(np.array([c[0]]), np.array([c[1]]))[0]) if c else float('nan')
        pockets = []
        for loc in doors:
            r.cov['eligible'] += 1
            key = f'{sett}|{loc}'
            if loc not in ORDER:
                r.exempt('not in the loader order (never loaded)')
                continue
            k = ORDER.index(loc)
            if key in placed:
                r.exempt('in its own building')
                continue
            if closed and loc in SHUT:
                r.exempt('shut (interiors_closed)')
                continue
            r.cov['judged'] += 1
            pockets.append((loc, POCKET_H + POCKET_STEP * k, doors.get(loc) is not None))
        if pockets:
            shown = [x for x in pockets if x[2]]
            text = (f"{', '.join(f'{l} {h:.0f} m up' + ('' if d else ' (no door: never shown from outside)') for l, h, d in pockets)} over the "
                    f"ground at the centre ({g:.1f} m); {len(shown)} shown in the town's sky while the player is near its door (portal doors) "
                    f"[{setname}]")
            where = f'({c[0]:.0f},{c[1]:.0f})' if c else '-'
            if shown:
                r.add('finding', f'{sett}: {len(shown)} sky pockets shown over it', where, text, key=f'pocket:{sett}')
            else:
                r.explain(f'{sett}: {len(pockets)} sky pockets, none with a door', where, text, key=f'pocket:{sett}')
    return r
