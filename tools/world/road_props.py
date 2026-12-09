"""Roadside dressing (ROADS_DESIGN.md R5, first set): sparse props along the road network, baked into the world scene as
one static group (cwe_roadside) -- no streaming, so nothing is spawned at runtime and nothing rebuilds the occluder.
Placement is deterministic (a hash of the position), off the carriageway, outside every settlement's own ground,
on dry, gentle ground.

- junction landmarks: at junctions of three or more roads with a T1 or T2 among them, at least LANDMARK_GAP m apart,
  by culture: Empire shrine, Battanian / Sturgian / Nord statue, Aserai well; set back in the widest gap between the
  roads, facing the junction;
- pass towers: a small watch tower (empire_tower_a_mini) beside each mountain pass segment, Empire, Vlandia and Sturgia;
- village wells: one well beside the road 120-260 m short of each village.
Fences and milestones wait for measured piece lengths (meshdump) and a milestone stand-in.
"""
import math

import numpy as np

LANDMARK_GAP = 1500.0
OFFSET = 9.0          # m from the road's centre line
LANDMARK = {'empire': 'empire_house_shrine_a', 'battania': 'bd_battania_landmark_statue_a', 'sturgia': 'bd_sturgia_statue',
            'nord': 'nord_statue_a', 'aserai': 'arabian_waterwell_a', 'vlandia': 'bd_waterwell_a', 'khuzait': None}
PASS_TOWER = {'empire': 'empire_tower_a_mini', 'vlandia': 'empire_tower_a_mini', 'sturgia': 'empire_tower_a_mini'}
WELL = {'aserai': 'arabian_waterwell_a', 'khuzait': 'arabian_waterwell_a'}
WELL_DEFAULT = 'bd_waterwell_a'


def _hash(x, y):
    return ((int(x * 7.0) * 73856093) ^ (int(y * 7.0) * 19349663)) & 0xFFFF


def place(segments, towns, ground, slope_ok, wet, cx0=0.0, cy0=0.0, known=None, log=print):
    """[(prefab, x, y, z, yaw)] in scene coordinates. segments: roads.build's (pts scene m, tier, culture, flags, a, b);
    ground(x, y) scene heights; slope_ok(x, y) -> gentle enough; wet(x, y) -> under water."""
    own = [(t.world[0] - cx0, t.world[1] - cy0, getattr(t, 'outer', t.radius) + 25.0) for t in towns]

    def free(x, y, roads_near):
        if any(math.hypot(x - ox, y - oy) < r for ox, oy, r in own):
            return False
        if wet(x, y) or not slope_ok(x, y):
            return False
        return all(np.hypot(*(p - (x, y)).T).min() > OFFSET - 2.0 for p in roads_near)

    ok = (lambda pf: pf and (known is None or pf in known))
    out, counts = [], {'landmark': 0, 'pass': 0, 'well': 0}
    # Junctions: segment ends shared by three or more segments.
    ends = {}
    for s in segments:
        for key, p, q in ((s['a'], s['pts'][0], s['pts'][min(4, len(s['pts']) - 1)]),
                          (s['b'], s['pts'][-1], s['pts'][max(-5, -len(s['pts']))])):
            ends.setdefault(tuple(key), []).append((s, np.asarray(p), np.asarray(q)))
    placed = []
    for key, legs in sorted(ends.items()):
        if len(legs) < 3 or min(s['tier'] for s, _, _ in legs) > 2:
            continue
        c = legs[0][1]
        if any(math.hypot(c[0] - px, c[1] - py) < LANDMARK_GAP for px, py in placed):
            continue
        culture = max(legs, key=lambda l: -l[0]['tier'])[0]['culture']
        pf = LANDMARK.get(culture)
        if not ok(pf):
            continue
        # Widest gap between the legs' directions: the landmark stands there, facing the junction.
        ang = sorted(math.atan2(q[1] - c[1], q[0] - c[0]) for _, _, q in legs)
        gaps = [((ang[(k + 1) % len(ang)] - ang[k]) % (2 * math.pi), ang[k]) for k in range(len(ang))]
        g, a0 = max(gaps)
        a = a0 + g / 2
        x, y = c[0] + math.cos(a) * (OFFSET + 3.0), c[1] + math.sin(a) * (OFFSET + 3.0)
        near = [np.asarray(s['pts']) for s, _, _ in legs]
        if not free(x, y, near):
            continue
        out.append((pf, x, y, ground(x, y), a + math.pi))
        placed.append((c[0], c[1]))
        counts['landmark'] += 1
    # Pass towers.
    for s in segments:
        if 'pass' not in s['flags']:
            continue
        pf = PASS_TOWER.get(s['culture'])
        if not ok(pf):
            continue
        p = np.asarray(s['pts'])
        k = len(p) // 2
        d = p[min(k + 1, len(p) - 1)] - p[max(k - 1, 0)]
        d = d / (np.hypot(*d) or 1.0)
        side = 1.0 if _hash(*p[k]) & 1 else -1.0
        x, y = p[k][0] - d[1] * side * (OFFSET + 6.0), p[k][1] + d[0] * side * (OFFSET + 6.0)
        if free(x, y, [p]):
            out.append((pf, x, y, ground(x, y), math.atan2(d[1], d[0])))
            counts['pass'] += 1
    # Village wells: on a road reaching the village, about 140 m beyond its own ground.
    for t in towns:
        if t.kind != 'village':
            continue
        vx, vy, reach = t.world[0] - cx0, t.world[1] - cy0, getattr(t, 'outer', t.radius)
        best = None
        for s in segments:
            p = np.asarray(s['pts'])
            d = np.hypot(p[:, 0] - vx, p[:, 1] - vy)
            if d.min() > reach + 80.0:
                continue
            k = int(np.argmin(np.abs(d - (reach + 140.0))))
            if best is None or abs(d[k] - reach - 140.0) < best[0]:
                best = (abs(d[k] - reach - 140.0), p, k, s['culture'])
        if best is None or best[0] > 60.0:
            continue
        _, p, k, culture = best
        d = p[min(k + 1, len(p) - 1)] - p[max(k - 1, 0)]
        d = d / (np.hypot(*d) or 1.0)
        side = 1.0 if _hash(*p[k]) & 2 else -1.0
        x, y = p[k][0] - d[1] * side * OFFSET, p[k][1] + d[0] * side * OFFSET
        pf = WELL.get(culture, WELL_DEFAULT)
        if ok(pf) and free(x, y, [p]):
            out.append((pf, x, y, ground(x, y), _hash(x, y) / 65535.0 * 2 * math.pi))
            counts['well'] += 1
    log(f"roadside: {counts['landmark']} junction landmarks, {counts['pass']} pass towers, {counts['well']} village wells")
    return out


def ferry_landings(landings, sea, ground, known=None):
    """A dock reaching out over the water from each ferry landing and a fishing boat moored at its end (the crossing
    itself is the naval workstream's)."""
    out = []
    for x, y, h in landings:
        ux, uy = math.cos(h), math.sin(h)
        if known is None or 'dock' in known:
            out.append(('dock', x + ux * 6.0, y + uy * 6.0, max(sea + 0.5, ground(x, y)), h))
        if known is None or 'fishing_boat' in known:
            out.append(('fishing_boat', x + ux * 14.0 - uy * 5.0, y + uy * 14.0 + ux * 5.0, sea, h + math.pi / 2))
    return out


def xml(props):
    """One static group entity (scene coordinates) holding the props."""
    kids = ''.join(f'<game_entity prefab="{pf}"><transform position="{x:.3f}, {y:.3f}, {z:.3f}" '
                   f'rotation_euler="0.000, 0.000, {yaw:.6f}"/></game_entity>' for pf, x, y, z, yaw in props)
    return (f'<game_entity name="cwe_roadside" mobility="0"><transform position="0.000, 0.000, 0.000" '
            f'rotation_euler="0.000, 0.000, 0.000"/><children>{kids}</children></game_entity>')
