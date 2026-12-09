"""The district plan file of a city (CITIES_1200.md 4.4): tools/world/cities/<settlement_id>.json, drawn in the town
scene's own frame (scene metres, x and y as the scene's, so the plan turns with the town as it is placed).

{
  "settlement": "town_EN1", "scene": "empire_town_g", "tier": "regional", "culture": "empire",
  "core": {"keep": "native"},
  "radius": 400,                    # m from the scene centre: the city's extent (its navmesh and the world grid's hole)
  "glacis": 50,                     # m kept free of building round the walled core (sieges stay at the old walls)
  "districts": [{"name": ..., "kind": "lower_town|forum|workshops|harbour|suburb|gardens",
                 "outline": [[x, y], ...], "palette": {"scenes": [...], "max_relief": 6, "min_houses": 2},
                 "density": 0..1}],
  "streets":   [{"name": ..., "line": [[x, y], ...], "width": 10, "surface": "paved|road", "front": true}],
  "landmarks": [{"name": ..., "prefab": ..., "at": [x, y], "yaw": deg, "plaza": r}],
  "villas":    [{"at": [x, y], "yaw": deg, "house": prefab, "garden": [w, d]}],
  "clear_zones": [{"name": ..., "kind": "glacis|siege_approach|ladder|water", "outline": [[x, y], ...]}],
  "crowd": {"budget": 200, "by_district": {...}, "hours": [6, 21]},
  "triumph": null
}

load() validates a plan against the town (the core's walled hull, its room from city_extent) and returns it with
numpy outlines; checks() lists what is wrong. The builder reads plans for the towns named by --cities (and the runtime
switches city_districts / city_districts_at choose which are shown).
"""
import json
import math
import os

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
PLAN_DIR = os.path.join(HERE, 'cities')
KINDS = ('lower_town', 'forum', 'workshops', 'harbour', 'suburb', 'gardens', 'posad', 'medina', 'bourg')
SURFACES = ('paved', 'road')


def path(sid):
    return os.path.join(PLAN_DIR, f'{sid}.json')


def available():
    return sorted(f[:-5] for f in os.listdir(PLAN_DIR) if f.endswith('.json')) if os.path.isdir(PLAN_DIR) else []


def load(sid):
    with open(path(sid), encoding='utf-8') as fh:
        p = json.load(fh)
    for d in p.get('districts', []):
        d['outline'] = np.asarray(d['outline'], np.float64)
    for s in p.get('streets', []):
        s['line'] = np.asarray(s['line'], np.float64)
    for z in p.get('clear_zones', []):
        z['outline'] = np.asarray(z['outline'], np.float64)
    p['digest'] = digest(sid)
    return p


def digest(sid):
    import hashlib
    with open(path(sid), 'rb') as fh:
        return hashlib.sha1(fh.read()).hexdigest()


def sector(c, r0, r1, a0, a1, n=24):
    """An annular sector round c (scene frame), angles in degrees anticlockwise from +x: a closed outline."""
    c = np.asarray(c, np.float64)
    a = np.radians(np.linspace(a0, a1, n))
    outer = np.stack([c[0] + r1 * np.cos(a), c[1] + r1 * np.sin(a)], -1)
    inner = np.stack([c[0] + r0 * np.cos(a[::-1]), c[1] + r0 * np.sin(a[::-1])], -1)
    return np.concatenate([outer, inner])


def ray(c, r0, r1, a, n=12):
    c = np.asarray(c, np.float64)
    t = np.linspace(r0, r1, n)
    return np.stack([c[0] + t * math.cos(math.radians(a)), c[1] + t * math.sin(math.radians(a))], -1)


def checks(p, core_hull, centre, room=None):
    """Problems with a plan, as text lines (empty: none)."""
    from city_blocks import point_in_poly
    out = []
    centre = np.asarray(centre, np.float64)
    if room is not None and p['radius'] > room:
        out.append(f"radius {p['radius']:.0f} m is past the town's room ({room:.0f} m before a neighbour's ground)")
    for d in p.get('districts', []):
        if d.get('kind') not in KINDS:
            out.append(f"district {d.get('name')}: unknown kind {d.get('kind')}")
        o = d['outline']
        far = np.hypot(*(o - centre).T).max()
        if far > p['radius'] + 1.0:
            out.append(f"district {d.get('name')} reaches {far:.0f} m, past the radius {p['radius']:.0f}")
        if point_in_poly(o[:, 0], o[:, 1], core_hull).any():
            out.append(f"district {d.get('name')} overlaps the walled core")
    for s in p.get('streets', []):
        if s.get('surface') not in SURFACES:
            out.append(f"street {s.get('name')}: unknown surface {s.get('surface')}")
    return out
