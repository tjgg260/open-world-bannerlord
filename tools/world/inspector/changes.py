"""Which views and places changed (R-132 M4, its computed part; the picture review was parked by the user on 11-28):
a view (a tile spec: camera, box, hide, siege) has a content hash over what it shows, so two plans of a world (or a world and a
proposal over it) differ exactly in the tiles whose hash differs. Rules can use it to re-judge only what changed.

  python -I changes.py <old tiles.tsv> <new tiles.tsv>     the tile ids whose content changed

Taken from claude/r-132-m4-review 3a253e70 (review.py: spec, rays_of, eye_of, tile_hash, Ctx, tiles.tsv; diag.py: water_tris,
spots_in). The views themselves (settlement, place, water, road, lattice) stay on that branch with the pictures."""
import hashlib
import json
import math
import os
import re
import sys
import time

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import grounds  # noqa: E402
import tracer  # noqa: E402
import views  # noqa: E402

NL, TAB = chr(10), chr(9)
TW, TH = 640, 400
VFOV = 45.0
DRAW_VERSION = 'm4-1'             # part of every hash: a change to the drawing re-reviews everything
FIELDS = ['id', 'set', 'subject', 'cam', 'params', 'box', 'hide', 'siege', 'label', 'hash']
SPOT = re.compile(r'^sp_|door', re.I)


def water_tris(sections, planes=(), box=None):
    """River ribbons (water.read_sections rows: l, r, W level, z the 5 vertex heights or None, reach, fall) and flat planes
    (cx, cy, z, sx, sy) as triangles (n, 9) for the tracer: two a section pair, a fall face left out (no water stands on it)."""
    out = []
    for a, b in zip(sections, sections[1:]):
        if a['reach'] != b['reach'] or a['fall']:
            continue
        if box is not None:
            x0, y0, x1, y1 = box
            xs = (a['l'][0], a['r'][0], b['l'][0], b['r'][0])
            ys = (a['l'][1], a['r'][1], b['l'][1], b['r'][1])
            if max(xs) < x0 or min(xs) > x1 or max(ys) < y0 or min(ys) > y1:
                continue
        za = a.get('z') or [a['W']] * 5
        zb = b.get('z') or [b['W']] * 5
        pa = [(a['l'][0] + (a['r'][0] - a['l'][0]) * k / 4.0, a['l'][1] + (a['r'][1] - a['l'][1]) * k / 4.0, za[k]) for k in range(5)]
        pb = [(b['l'][0] + (b['r'][0] - b['l'][0]) * k / 4.0, b['l'][1] + (b['r'][1] - b['l'][1]) * k / 4.0, zb[k]) for k in range(5)]
        for k in range(4):
            out.append(pa[k] + pa[k + 1] + pb[k + 1])
            out.append(pa[k] + pb[k + 1] + pb[k])
    for cx, cy, z, sx, sy in planes:
        if box is not None and (cx + sx / 2 < box[0] or cx - sx / 2 > box[2] or cy + sy / 2 < box[1] or cy - sy / 2 > box[3]):
            continue
        q = [(cx - sx / 2, cy - sy / 2, z), (cx + sx / 2, cy - sy / 2, z), (cx + sx / 2, cy + sy / 2, z), (cx - sx / 2, cy + sy / 2, z)]
        out.append(q[0] + q[1] + q[2])
        out.append(q[0] + q[2] + q[3])
    return np.asarray(out, np.float32).reshape(-1, 9)


def spots_in(markers, box, siege=False):
    """The spawn spots and doors of a box: [(name, x, y, z, key, owner)] (the siege layer's only in a siege view)."""
    x0, y0, x1, y1 = box
    out = []
    for m in markers:
        if not SPOT.search(m[1]) or m[5].startswith('farshell:') or m[5].startswith('siege:') != siege:
            continue
        try:
            x, y, z = float(m[2]), float(m[3]), float(m[4])
        except ValueError:
            continue
        if x0 <= x <= x1 and y0 <= y <= y1:
            out.append((m[1], x, y, z, m[6], m[7] or m[5]))
    return out


def spec(set_, subject, cam, params, box, hide=(), label='', siege=False):
    return dict(set=set_, subject=subject, cam=cam, params=[round(float(v), 3) for v in params],
                box=[round(float(v), 2) for v in box], hide=list(hide), siege=bool(siege), label=label)


def rays_of(s, w=TW, h=TH):
    """(rays, camera point or None, ortho)."""
    p = s['params']
    if s['cam'] == 'eye':
        x, y, z, yaw, pitch = p
        return tracer.eye_rays(x, y, z, yaw, pitch, VFOV, w, h), (x, y, z), False
    if s['cam'] == 'orbit':
        tx, ty, tz, dist, azim, elev = p
        r, cam = tracer.orbit_rays(tx, ty, tz, dist, azim, elev, VFOV, w, h)
        return r, cam, False
    if s['cam'] == 'plan':
        x0, y0, x1, y1 = p
        return tracer.plan_rays(x0, y0, x1, y1, 1000.0, w, h), None, True
    if s['cam'] == 'section':
        ax, ay, bx, by, z0, z1 = p
        return tracer.section_rays(ax, ay, bx, by, z0, z1, w, h), None, True
    raise ValueError(s['cam'])


def eye_of(s):
    """(x, y, z, yaw, pitch, vfov) of a perspective tile (as tracer.eye_rays / orbit_rays make it), None for plan and section."""
    p = s['params']
    if s['cam'] == 'eye':
        return (p[0], p[1], p[2], p[3], p[4], VFOV)
    if s['cam'] == 'orbit':
        tx, ty, tz, dist, azim, elev = p
        a, e = math.radians(azim), math.radians(elev)
        cx, cy, cz = tx + dist * math.sin(a) * math.cos(e), ty + dist * math.cos(a) * math.cos(e), tz + dist * math.sin(e)
        return (cx, cy, cz, math.degrees(math.atan2(tx - cx, ty - cy)) % 360, -elev, VFOV)
    return None


def tile_hash(s, W, sel, G, road_edges, spots, wt):
    """The content a tile shows: the camera, the instances drawn (shape name and frame to 1 cm and 0.0001), the ground under the
    box, the water triangles, the roads and the spots in it, and the drawing's version. Same hash, same picture."""
    h = hashlib.sha1()
    h.update(json.dumps({k: s[k] for k in ('cam', 'params', 'box', 'hide', 'siege')}, sort_keys=True).encode())
    h.update(DRAW_VERSION.encode())
    sel = np.sort(np.asarray(sel))
    names = '|'.join(W.shapes[int(W.shape[k])][0] for k in sel)
    h.update(names.encode())
    h.update(np.round(W.M[sel].astype(np.float64), 2).tobytes())
    if G is not None:
        x0, y0, x1, y1 = s['box']
        c = G.crop(x0, y0, x1, y1)
        if c is not None:
            h.update(np.round(c.H.astype(np.float64), 2).tobytes())
    h.update(np.round(np.asarray(wt, np.float64), 2).tobytes())
    for e in road_edges:
        h.update(np.round(np.asarray(e['pts'], np.float64), 2).tobytes())
    for sp in spots:
        h.update(repr((sp[0], round(sp[1], 2), round(sp[2], 2), round(sp[3], 2))).encode())
    return h.hexdigest()[:16]


def edges_in(edges, box, pad=20.0):
    x0, y0, x1, y1 = box
    out = []
    for e in edges:
        P = np.asarray(e['pts'], float)
        if len(P) and P[:, 0].max() >= x0 - pad and P[:, 0].min() <= x1 + pad and P[:, 1].max() >= y0 - pad and P[:, 1].min() <= y1 + pad:
            out.append(e)
    return out


class Ctx:
    """What every tile of a world needs, read once."""

    def __init__(self, module, world, overlay=None, log=print):
        import road_rules
        import wi
        import water
        self.M, self.world, self.log = module, world, log
        t0 = time.time()
        self.W = wi.Loaded(world, overlay)
        self.cls = views.instance_class(self.W)
        self.F = grounds.fine(module, world)
        self.edges = road_rules.edges(module, world)
        self.sections = water.read_sections(module, world)
        self.planes = water.planes(module, world)
        self.lib = None
        self.spots = {False: spots_in(self.W.markers, (-1e9, -1e9, 1e9, 1e9), False),
                      True: spots_in(self.W.markers, (-1e9, -1e9, 1e9, 1e9), True)}
        self.spot_xy = {k: np.array([(s[1], s[2]) for s in v], float).reshape(-1, 2) for k, v in self.spots.items()}
        log(f'review: {world} loaded in {time.time() - t0:.1f} s: {len(self.W.rows):,} instances, {len(self.edges)} road edges, '
            f'{len(self.sections)} river sections, {len(self.planes)} planes')

    def selection(self, s, rays_cam):
        sel = views.select(self.W, tuple(s['box']), rays_cam[:2] if rays_cam is not None else None, s['siege'])
        if s['hide']:
            sel = views.shown(sel, self.cls, tuple(s['hide']))
        return sel

    def content(self, s):
        rays, cam, ortho = rays_of(s, 4, 4)
        sel = self.selection(s, cam)
        box = tuple(s['box'])
        wt = water_tris(self.sections, self.planes, box)
        ed = edges_in(self.edges, box)
        q = self.spot_xy[s['siege']]
        m = np.nonzero((q[:, 0] >= box[0]) & (q[:, 0] <= box[2]) & (q[:, 1] >= box[1]) & (q[:, 1] <= box[3]))[0] if len(q) else []
        spots = [self.spots[s['siege']][i] for i in m]
        return sel, wt, ed, spots

    def hash(self, s):
        sel, wt, ed, spots = self.content(s)
        return tile_hash(s, self.W, sel, self.F, ed, spots, wt)


# ---------------------------------------------------------------------------------------------------------------- tiles.tsv

def write_tiles(path, specs):
    with open(path, 'w', encoding='utf-8', newline='') as f:
        f.write(TAB.join(FIELDS) + NL)
        for s in specs:
            f.write(TAB.join([s['id'], s['set'], s['subject'], s['cam'], ','.join(map(str, s['params'])), ','.join(map(str, s['box'])),
                              ','.join(s['hide']), '1' if s['siege'] else '0', s['label'], s.get('hash', '')]) + NL)


def read_tiles(path):
    out = []
    lines = open(path, encoding='utf-8').read().splitlines()
    for l in lines[1:]:
        f = l.split(TAB)
        out.append(dict(id=f[0], set=f[1], subject=f[2], cam=f[3], params=[float(v) for v in f[4].split(',')],
                        box=[float(v) for v in f[5].split(',')], hide=[v for v in f[6].split(',') if v], siege=f[7] == '1',
                        label=f[8], hash=f[9] if len(f) > 9 else ''))
    return out


def changed(old, new):
    """Tile ids of `new` whose hash is new or differs from `old`'s tile with the same camera (ids may shift between plans, so
    tiles are matched by camera, set and subject)."""
    key = lambda s: (s['set'], s['subject'], s['cam'], tuple(s['params']), tuple(s['hide']), s['siege'])  # noqa: E731
    was = {key(s): s['hash'] for s in old}
    return [s['id'] for s in new if was.get(key(s)) != s['hash']]


def main():
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    print(NL.join(changed(read_tiles(sys.argv[1]), read_tiles(sys.argv[2]))))


if __name__ == '__main__':
    main()
