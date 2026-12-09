"""Road shot gate (D067 follow-up, 11-26): a road camera must look along painted, visible road in the BUILT world, before a
game run is spent on it.

rm89vc8's road shots (run 20261126_194555) showed no roads although the paint was in the game. The gate camera stood in
Sargot's window, whose own harvested ground (the painter's step 4g, after the roads) carries no road; the footpath camera
stood in a village's window (its ground and tree masks over the path); the fork camera's yaw was reversed. This reads
the world's terrain.bin as the engine does (slot weights, higher slots drawn over lower) and for each camera:
  - samples the road slot's COVERAGE (w_road x prod(1 - w_above)) along the view, NEAR..FAR m ahead, on three parallel
    lines LAT m apart (a footpath is 1.6 m wide: an angular fan ran off it within 40 m);
    FAIL under MIN_COVER mean, and names the best yaw within 360 deg (the way may run the other way);
  - FAILs an eye inside a settlement window (within its outer reach + BLEND m of native_settlements' centre): the
    settlement's ground replaces the paint there (unless --allow-settlement: a shot that is about the settlement);
  - prints the flora on the road (the side masks) as a note.
Cameras are map metres (name x y yaw, yaw = compass bearing clockwise from +y), the window frame from
native_scene_map_<scene>.txt (cx0, cy0), or a pairs file's RUNFILES_PAIRS line (name`tx`ty`g+h`yaw...).
    python road_shot_gate.py --module <module> --scene <scene> --cams cams.txt [--allow-settlement]
Exit 0 = PASS, 1 = FAIL."""
import argparse
import os
import re
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, '..', 'navmesh'))

NEAR, FAR, STEP, LAT = 3.0, 40.0, 1.0, 0.6
MIN_COVER = 0.5
BLEND = 120.0


def read_cams(path):
    """[(name, x, y, yaw)] in map metres from 'name x y yaw' lines or a RUNFILES_PAIRS line (`t / `n escaped)."""
    out = []
    for ln in open(path, encoding='utf-8-sig'):
        ln = ln.strip()
        if not ln or ln.startswith('#'):
            continue
        if ln.startswith('RUNFILES_PAIRS'):
            for rec in ln[len('RUNFILES_PAIRS'):].strip().split('`n'):
                f = rec.split('`t')
                if len(f) >= 5:
                    out.append((f[1], float(f[2]), float(f[3]), float(f[5])))
            continue
        f = ln.split()
        if len(f) >= 4 and not ln.startswith(('SHOTS', 'RUNFILES')):
            out.append((f[0], float(f[1]), float(f[2]), float(f[3])))
    return out


def coverage_along(sample, x, y, yaw, near=NEAR, far=FAR, step=STEP, lat=LAT):
    """Mean road coverage along a view: sample(x, y) -> road coverage at scene metres, on three parallel lines lat m apart."""
    ds = np.arange(near, far + 1e-6, step)
    a = np.radians(yaw)
    ux, uy, vx, vy = np.sin(a), np.cos(a), np.cos(a), -np.sin(a)
    vals = []
    for o in ((-lat, 0.0, lat) if lat else (0.0,)):
        vals += [sample(x + d * ux + o * vx, y + d * uy + o * vy) for d in ds]
    return float(np.mean(vals))


TWO_LINE_REACH = 1.2   # m either side of the view line a wheel line may run (a two-line track's gauge is 1.5 m)


class Ruts:
    """--two-lines: the wheel lines of road_ruts_<scene>.tsv (road_decals.write_ruts; scene metres) -- with --track-two-lines a
    track's paint is light on purpose (its middle a grass crown) and its lines are these decals, so the paint is the wrong measure."""

    def __init__(self, path, kinds=('track', 'road')):
        rows = []
        for ln in open(path, encoding='utf-8'):
            c = ln.rstrip('\n').split('\t')
            if ln.startswith('#') or len(c) < 6 or c[0] not in kinds:
                continue
            rows.append([float(v) for v in c[1:6]])
        a = np.array(rows, np.float64).reshape(-1, 5)
        self.x, self.y, yaw, self.hl, self.hw = a.T
        self.ux, self.uy = np.cos(np.radians(yaw)), np.sin(np.radians(yaw))

    def lines_at(self, x, y, vx, vy, reach=TWO_LINE_REACH):
        """How many wheel-line pieces cross the segment from (x, y) - reach * v to + reach * v (v the unit across the view)."""
        near = np.nonzero(np.hypot(self.x - x, self.y - y) < reach + self.hl + self.hw + 1.0)[0]
        n = 0
        for i in near:
            for o in np.linspace(-reach, reach, 25):
                px, py = x + o * vx - self.x[i], y + o * vy - self.y[i]
                if abs(px * self.ux[i] + py * self.uy[i]) <= self.hl[i] and abs(-px * self.uy[i] + py * self.ux[i]) <= self.hw[i]:
                    n += 1
                    break
        return n

    def along(self, x, y, yaw, near=NEAR, far=FAR, step=STEP):
        """The share of the view's steps with a wheel line within TWO_LINE_REACH m of the view line."""
        a = np.radians(yaw)
        ux, uy, vx, vy = np.sin(a), np.cos(a), np.cos(a), -np.sin(a)
        ds = np.arange(near, far + 1e-6, step)
        return float(np.mean([self.lines_at(x + d * ux, y + d * uy, vx, vy) > 0 for d in ds]))


def best_yaw(sample, x, y, every=5.0):
    """(yaw, coverage) with the most road ahead."""
    best = (0.0, -1.0)
    for yaw in np.arange(0.0, 360.0, every):
        c = coverage_along(sample, x, y, yaw, step=2.0, lat=0.0)
        if c > best[1]:
            best = (float(yaw), c)
    return best


def in_settlement(settlements, x, y):
    """(id, distance) of the first settlement whose window holds scene point x, y, or None."""
    for sid, sx, sy, r in settlements:
        d = float(np.hypot(sx - x, sy - y))
        if d < r + BLEND:
            return sid, d
    return None


class Built:
    """The world's built ground: road coverage and flora side masks at scene metres."""

    def __init__(self, module, scene, nodes_from=None):
        import ground_layers as gl
        import terrain_bin as tb
        xs = open(os.path.join(module, 'SceneObj', scene, 'scene.xscene'), encoding='utf-8').read()
        names = [b['name'][3:] if b['name'].startswith('ng_') else b['name'] for b in gl._layer_blocks(xs)]
        self.R = names.index('road')
        self.names = names
        t = re.search(r'<terrain [^>]*>', xs).group(0)
        self.nx = int(re.search(r'node_dimension_x="(\d+)"', t).group(1))
        self.ny = int(re.search(r'node_dimension_y="(\d+)"', t).group(1))
        self.ns = float(re.search(r'node_size="([\d.]+)"', t).group(1))
        del xs
        tr = tb.read(os.path.join(module, 'SceneObj', scene, 'terrain.bin'), self.nx * self.ny)
        self.W = [gl._node_weights(b) for b in tr['chunks']['WGHT']['nodes']]
        del tr
        fp = os.path.join(module, f'terrain_flora_masks_{scene}.bin')
        self.side = gl.read_flora_side(fp) if os.path.exists(fp) else None
        self._gl = gl
        # nodes_from: a dir of node_<x>_<y>.pkl (native_ground's CWE_NG_DUMP: a node painted by another tree or switch) in place
        # of the built world's -- an offline proof of a painter change on the world's own inputs, before any build or game run
        self.side_over = {}
        self.replaced = []
        if nodes_from:
            import pickle
            for fn in sorted(os.listdir(nodes_from)):
                m = re.match(r'node_(\d+)_(\d+)\.pkl$', fn)
                if not m:
                    continue
                with open(os.path.join(nodes_from, fn), 'rb') as fh:
                    d = pickle.load(fh)
                x, y = int(m.group(1)), int(m.group(2))
                self.W[y * self.nx + x] = gl._node_weights(d['block'])
                self.side_over[(x, y)] = d.get('side') or {}
                self.replaced.append((x, y))

    def _texel(self, x, y):
        ix = min(self.nx - 1, max(0, int(x // self.ns)))
        iy = min(self.ny - 1, max(0, int(y // self.ns)))
        w = self.W[iy * self.nx + ix]
        v = next(iter(w.values())).shape[0] - 1
        i = min(v, max(0, int(round((y - iy * self.ns) / self.ns * v))))
        j = min(v, max(0, int(round((x - ix * self.ns) / self.ns * v))))
        return ix, iy, w, i, j

    def road(self, x, y):
        _, _, w, i, j = self._texel(x, y)
        r = w[self.R][i, j] / 255.0 if self.R in w else 0.0
        above = 1.0
        for s in sorted(w, reverse=True):
            if s == self.R:
                break
            above *= 1.0 - w[s][i, j] / 255.0
        return r * above

    def flora(self, x, y):
        ix, iy, w, _, _ = self._texel(x, y)
        if (ix, iy) in self.side_over:
            masks = self.side_over[(ix, iy)]
        elif self.side is None:
            return {}
        else:
            masks = self._gl.flora_side_masks(self.side, ix, iy)
        out = {}
        for s, img in masks.items():
            v = img.shape[0] - 1
            i = int(round((y - iy * self.ns) / self.ns * v))
            j = int(round((x - ix * self.ns) / self.ns * v))
            out[self.names[s]] = img[min(v, max(0, i)), min(v, max(0, j))] / 255.0
        return out


def settlements_of(module, scene):
    out = []
    p = os.path.join(module, f'native_settlements_{scene}.tsv')
    if not os.path.exists(p):
        return out
    for ln in open(p, encoding='utf-8'):
        if ln.startswith('#') or not ln.strip():
            continue
        f = ln.rstrip('\n').split('\t')
        # (id kind centre_x centre_y gate_x gate_y radius outer: the window is the outer reach of its own ground, scene metres)
        out.append((f[0], float(f[2]), float(f[3]), max(float(f[6]), float(f[7]))))
    return out


def frame_of(module, scene):
    p = os.path.join(module, f'native_scene_map_{scene}.txt')
    kv = dict(l.strip().split('=', 1) for l in open(p, encoding='utf-8') if '=' in l)
    return float(kv['cx0']), float(kv['cy0'])


def gate(built, settlements, cams, frame, allow_settlement=False, log=print, min_cover=MIN_COVER, two_lines=(), ruts=None):
    bad = []
    for name, mx, my, yaw in cams:
        x, y = mx - frame[0], my - frame[1]
        c = coverage_along(built.road, x, y, yaw)
        st = in_settlement(settlements, x, y)
        fl = {k: v for k, v in built.flora(x + 5 * np.sin(np.radians(yaw)), y + 5 * np.cos(np.radians(yaw))).items() if v > 0.05}
        if name in two_lines:
            # a two-line track: its wheel-line decals along the view; the paint (light on purpose) is a note
            w = ruts.along(x, y, yaw) if ruts is not None else 0.0
            msg = f'{name}: wheel lines along {w:.2f} of {NEAR:g}-{FAR:g} m at yaw {yaw:g} (two-line track; its light paint {c:.2f})'
            if ruts is None or w < min_cover:
                msg += f' (under {min_cover:g})' if ruts is not None else ' (no --ruts table)'
                bad.append(name)
        else:
            msg = f'{name}: road coverage {c:.2f} along {NEAR:g}-{FAR:g} m at yaw {yaw:g}'
        if name not in two_lines and c < min_cover:
            by, bc = best_yaw(built.road, x, y)
            msg += f' (under {min_cover:g}; the most road ahead is at yaw {by:g}: {bc:.2f})'
            bad.append(name)
        if st and not (allow_settlement is True or (allow_settlement and name in allow_settlement)):
            msg += f'; the eye is in {st[0]}\'s window ({st[1]:.0f} m from its centre): its own ground replaces the road paint'
            if name not in bad:
                bad.append(name)
        msg += '; flora 5 m ahead: ' + (', '.join(f'{k} {v:.2f}' for k, v in sorted(fl.items(), key=lambda kv: -kv[1])) or 'none')
        log(('FAIL  ' if name in bad else 'PASS  ') + msg)
    return bad


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__.split('\n')[0])
    ap.add_argument('--module', required=True)
    ap.add_argument('--scene', required=True)
    ap.add_argument('--cams', required=True, help="'name x y yaw' lines (map metres) or a pairs file")
    ap.add_argument('--only', help='comma-separated camera names (default: all)')
    ap.add_argument('--allow-settlement', nargs='?', const=True, default=False, help='every camera, or a comma-separated list of the cameras '
                    'that stand in a settlement window on purpose (a road through one: --road-through-settlements)')
    ap.add_argument('--nodes-from', help="a dir of painted nodes (native_ground CWE_NG_DUMP) in place of the built world's")
    ap.add_argument('--min-cover', type=float, default=MIN_COVER, help=f'coverage a camera needs (default {MIN_COVER})')
    ap.add_argument('--two-lines', default='', help='comma-separated cameras on a two-line track (--track-two-lines): measured by their '
                    'wheel-line decals in --ruts, not the paint')
    ap.add_argument('--ruts', help='road_ruts_<scene>.tsv (road_decals.write_ruts), for --two-lines')
    a = ap.parse_args(argv)
    cams = read_cams(a.cams)
    if a.only:
        keep = set(a.only.split(','))
        cams = [c for c in cams if c[0] in keep]
    if not cams:
        print('ROAD SHOT GATE FAIL (no cameras)')
        return 1
    built = Built(a.module, a.scene, a.nodes_from)
    if built.replaced:
        print(f'  nodes painted elsewhere in place of the built world\'s: {built.replaced} ({a.nodes_from})')
    allow = a.allow_settlement if a.allow_settlement in (True, False) else set(a.allow_settlement.split(','))
    two = set(filter(None, a.two_lines.split(',')))
    bad = gate(built, settlements_of(a.module, a.scene), cams, frame_of(a.module, a.scene), allow, min_cover=a.min_cover,
               two_lines=two, ruts=Ruts(a.ruts) if a.ruts else None)
    print('ROAD SHOT GATE PASS' if not bad else f'ROAD SHOT GATE FAIL ({len(bad)} of {len(cams)}: {", ".join(bad)})')
    return 0 if not bad else 1


if __name__ == '__main__':
    sys.exit(main())
