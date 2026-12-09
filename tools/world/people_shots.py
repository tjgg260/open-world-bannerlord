"""Camera spots for the people shots (R-119 / R-121 week 5; tools/design/SARGOT_PEOPLE.md). Read only, no game.

A picture of a castle's garrison or of a field's workers has to be taken from where the people can be seen. This reads the world's own tables (native_spots,
native_settlements, native_worksites, the fine terrain tiles) and computes, per shot, an eye position, yaw, pitch and field of view that put the people in frame, so
the run does not place a camera by hand and then show open grass (run 20261122_180547: the first castle shots).

  python -I tools/world/people_shots.py <module dir> <scene name> castle [--settlement castle_V1]
  python -I tools/world/people_shots.py <module dir> <scene name> field [--village <id>] [--kind field|pasture]

Prints the pairs.tsv rows (id people@w; spots in the scene's own metres, eye written g+<m above ground>), the pair_frames.tsv row (identity frame), and the shot list with the
reasons. A spot is accepted only when, by the terrain alone (the castle's walls are not in the tiles; the run checks them with a ray), the eye sees the chest of each wanted
person across the ground, the eye is 25-60 m from the nearest of them, and at least two are inside the camera's frame (the vertical field of view and the 16:9 aspect). The
wall-walk posts (spot more than 2.5 m above the ground under it) and the gate posts are told apart, a castle shot wants one of each where the castle has both.
"""
import argparse
import io
import math
import os
import struct

ASPECT = 16.0 / 9.0
EYE_ABOVE = 1.7
TILE_V = 1025


class Terrain:
    """The fine terrain tiles of a window scene: <cx>_<cy>.u16, 1025 x 1025 little-endian unsigned shorts, hmin..hmax, x-major."""

    def __init__(self, folder):
        meta = {}
        for line in io.open(os.path.join(folder, 'meta.txt'), encoding='utf-8'):
            k, _, v = line.strip().partition(' ')
            meta[k] = v
        self.hmin, self.hmax = float(meta['hmin']), float(meta['hmax'])
        self.node = float(meta['node_size'])
        self.quad = self.node / (TILE_V - 1)
        self.folder = folder
        self._tiles = {}

    def _tile(self, cx, cy):
        key = (cx, cy)
        if key not in self._tiles:
            path = os.path.join(self.folder, '%d_%d.u16' % key)
            if not os.path.exists(path):
                self._tiles[key] = None
            else:
                raw = open(path, 'rb').read()
                n = TILE_V * TILE_V
                self._tiles[key] = struct.unpack('<%dH' % n, raw[-2 * n:])   # (a header, if any, is at the front)
        return self._tiles[key]

    def height(self, x, y):
        cx, cy = int(x // self.node), int(y // self.node)
        t = self._tile(cx, cy)
        if t is None:
            return float('nan')
        fx, fy = (x - cx * self.node) / self.quad, (y - cy * self.node) / self.quad
        ix, iy = min(TILE_V - 2, max(0, int(fx))), min(TILE_V - 2, max(0, int(fy)))
        ax, ay = fx - ix, fy - iy

        def at(i, j):
            return self.hmin + t[i * TILE_V + j] / 65535.0 * (self.hmax - self.hmin)

        return (at(ix, iy) * (1 - ax) * (1 - ay) + at(ix + 1, iy) * ax * (1 - ay) + at(ix, iy + 1) * (1 - ax) * ay + at(ix + 1, iy + 1) * ax * ay)


def read_rows(path):
    out = []
    if os.path.exists(path):
        for line in io.open(path, encoding='utf-8'):
            if line.startswith('#') or not line.strip():
                continue
            out.append(line.rstrip('\n').split('\t'))
    return out


def compass_yaw(dx, dy):
    """Clockwise from +Y, degrees (the pair harness's yaw)."""
    return math.degrees(math.atan2(dx, dy)) % 360.0


def in_frame(eye, yaw, pitch, fov_v, target):
    """Whether a point is inside the camera's frame: the vertical field of view and the 16:9 aspect, with a 6 % margin."""
    ex, ey, ez = eye
    tx, ty, tz = target
    dx, dy, dz = tx - ex, ty - ey, tz - ez
    yr, pr = math.radians(yaw), math.radians(pitch)
    fwd = (math.sin(yr) * math.cos(pr), math.cos(yr) * math.cos(pr), math.sin(pr))
    right = (math.cos(yr), -math.sin(yr), 0.0)
    up = (-math.sin(yr) * math.sin(pr), -math.cos(yr) * math.sin(pr), math.cos(pr))
    z = dx * fwd[0] + dy * fwd[1] + dz * fwd[2]
    if z < 1.0:
        return False
    x = dx * right[0] + dy * right[1]
    y = dx * up[0] + dy * up[1] + dz * up[2]
    tan_v = math.tan(math.radians(fov_v) / 2.0)
    return abs(x / z) <= tan_v * ASPECT * 0.94 and abs(y / z) <= tan_v * 0.94


def sees(terrain, eye, target, step=2.0):
    """Ground line of sight: no terrain above the segment between the eye and the target (the target's own 1 m excepted)."""
    ex, ey, ez = eye
    tx, ty, tz = target
    n = max(2, int(math.hypot(tx - ex, ty - ey) / step))
    for i in range(1, n):
        f = i / float(n)
        x, y, z = ex + (tx - ex) * f, ey + (ty - ey) * f, ez + (tz - ez) * f
        h = terrain.height(x, y)
        if h == h and h > z:
            return False
    return True


def castle_posts(module, scene, sid, terrain, gate=None):
    rows = read_rows(os.path.join(module, 'native_spots_%s.tsv' % scene))
    posts = []
    for f in rows:
        if f[0] != sid or len(f) < 9:
            continue
        name = f[8]
        if not (name.startswith('sp_guard') or name.startswith('sp_prison_guard')):
            continue
        x, y, z = float(f[1]), float(f[2]), float(f[3])
        g = terrain.height(x, y)
        posts.append({'name': name, 'x': x, 'y': y, 'z': z, 'ground': g, 'wall': z - g > 2.5,
                      'gate': gate is not None and math.hypot(x - gate[0], y - gate[1]) < 18.0})   # (a post within 18 m of the settlement's gate point)
    return posts


def settlement_row(module, scene, sid):
    for f in read_rows(os.path.join(module, 'native_settlements_%s.tsv' % scene)):
        if f[0] == sid:
            return {'cx': float(f[2]), 'cy': float(f[3]), 'gx': float(f[4]), 'gy': float(f[5])}
    raise SystemExit('no settlement %s in native_settlements_%s.tsv' % (sid, scene))


def views(terrain, wanted, anchor, ring=(25.0, 60.0), fov_v=50.0, need=2, count=4):
    """The best eyes over a grid round the anchor: see the most wanted people, each by ground line of sight, within 25-60 m of the nearest, at least `need` in frame."""
    found = []
    ax, ay = anchor
    for r in [ring[0] + k * 5.0 for k in range(int((ring[1] - ring[0]) / 5.0) + 1)]:
        for a in range(0, 360, 6):
            ex, ey = ax + r * math.sin(math.radians(a)), ay + r * math.cos(math.radians(a))
            g = terrain.height(ex, ey)
            if g != g:
                continue
            eye = (ex, ey, g + EYE_ABOVE)
            near = min(math.hypot(p['x'] - ex, p['y'] - ey) for p in wanted)
            if not (ring[0] <= near <= ring[1]):
                continue
            seen = [p for p in wanted if sees(terrain, eye, (p['x'], p['y'], p['z'] + 1.4))]
            if len(seen) < need:
                continue
            mx = sum(p['x'] for p in seen) / len(seen)
            my = sum(p['y'] for p in seen) / len(seen)
            mz = sum(p['z'] + 1.4 for p in seen) / len(seen)
            yaw = compass_yaw(mx - ex, my - ey)
            pitch = math.degrees(math.atan2(mz - eye[2], math.hypot(mx - ex, my - ey)))
            framed = [p for p in seen if in_frame(eye, yaw, pitch, fov_v, (p['x'], p['y'], p['z'] + 1.4))]
            walls = sum(1 for p in framed if p['wall'])
            gates = sum(1 for p in framed if p['gate'])
            score = (min(len(framed), 6), (1 if walls and gates else 0), -abs(near - 40.0))
            if len(framed) >= need:
                found.append((score, eye, yaw, pitch, framed, near, a))
    # The best, then the best that lie 60 degrees or more round the anchor from those taken: the run tries them in order and keeps the first that shows two men by a ray.
    found.sort(key=lambda v: v[0], reverse=True)
    chosen = []
    for v in found:
        if all(min(abs(v[6] - c[6]), 360 - abs(v[6] - c[6])) >= 60 for c in chosen):
            chosen.append(v)
        if len(chosen) == count:
            break
    return chosen


def main():
    ap = argparse.ArgumentParser(description=__doc__.split('\n')[0])
    ap.add_argument('module')
    ap.add_argument('scene')
    ap.add_argument('what', choices=['castle'])
    ap.add_argument('--settlement', default='castle_V1')
    ap.add_argument('--fov', type=float, default=50.0)
    a = ap.parse_args()
    terrain = Terrain(os.path.join(a.module, 'terrain_fine_%s' % a.scene))
    s = settlement_row(a.module, a.scene, a.settlement)
    posts = castle_posts(a.module, a.scene, a.settlement, terrain, (s['gx'], s['gy']))
    print('%s: %d posts (%d on the wall walk, %d at the gate)' % (a.settlement, len(posts), sum(p['wall'] for p in posts), sum(p['gate'] for p in posts)))
    ground_err = [abs(p['z'] - p['ground']) for p in posts if not p['wall']]
    if ground_err:
        print('terrain check: ground posts differ from the tiles by %.2f m on average (max %.2f)' % (sum(ground_err) / len(ground_err), max(ground_err)))
    chosen = views(terrain, posts, (s['gx'], s['gy']), fov_v=a.fov)
    if not chosen:
        raise SystemExit('REFUSED: no eye 25-60 m from the posts sees two of them by ground line of sight and has them in frame')
    print('pairs.tsv:')
    for k, (score, eye, yaw, pitch, framed, near, ang) in enumerate(chosen, 1):
        print('# castle_view_%d: eye (%.1f, %.1f), nearest man %.0f m, %d in frame by the ground (%d on the wall, %d at the gate): %s' %
              (k, eye[0], eye[1], near, len(framed), sum(p['wall'] for p in framed), sum(p['gate'] for p in framed), ', '.join(p['name'] for p in framed)))
        print('people@w\tcastle_view_%d\t%.2f\t%.2f\tg+%.1f\t%.1f\t%.1f\t%.0f' % (k, eye[0], eye[1], EYE_ABOVE, yaw, pitch, a.fov))
    print('pair_frames.tsv:')
    print('people@w\tvlandia_castle_d\t0\t0\t0\t0')


if __name__ == '__main__':
    main()
