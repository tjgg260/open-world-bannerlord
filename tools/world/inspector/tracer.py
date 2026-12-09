"""The tracer's Python side (R-132 WP2): a view's scene file (the instances it needs, each distinct shape once, the grounds, the sea,
the water triangles), its rays, the C# tracer (tools/inspect_tracer, built once in a no-game slot), and the hits back.

Scene file: tools/inspect_tracer/Program.cs's WIS1 layout. Hits: kind (0 sky, 1 ground, 2 water, 3 instance), id, t, normal."""
import os
import struct
import subprocess
import sys
import time

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
EXE = os.environ.get('CWE_TRACER') or os.path.join(HERE, '..', '..', 'inspect_tracer', 'bin', 'Release', 'net9.0', 'InspectTracer.exe')   # CWE_TRACER: a worktree's own build
WORK = r'C:\Users\tjgg2\cwe_inspect\work'
FULL_DETAIL_M = 300.0       # instances nearer the camera than this get their full-detail shape, the rest their coarsest


def write_scene(path, lib, W, sel, cam, grids, sea, water_tris=None, coarse_beyond=FULL_DETAIL_M):
    """sel: instance indices of the loaded world W (wi.Loaded); cam: (x, y, z) for the detail choice (None: full detail)."""
    shapes = {}
    rows = []
    for k in sel:
        sid = int(W.shape[k])
        meta, meshes = W.shapes[sid]
        far = cam is not None and np.hypot(*(W.M[k][:2, 3] - np.asarray(cam[:2]))) > coarse_beyond
        key = (sid, far)
        if key not in shapes:
            shapes[key] = len(shapes)
        rows.append((shapes[key], k))
    tris = [None] * len(shapes)
    for (sid, far), m in shapes.items():
        meta, meshes = W.shapes[sid]
        tris[m] = lib.shape(meta, list(meshes) if meshes else None, coarse=far).reshape(-1, 9).astype('<f4')
    with open(path, 'wb') as f:
        f.write(b'WIS1')
        f.write(struct.pack('<i', len(tris)))
        for t in tris:
            f.write(struct.pack('<i', len(t)))
            f.write(t.tobytes())
        f.write(struct.pack('<i', len(rows)))
        for m, k in rows:
            f.write(struct.pack('<ii', m, int(k)))
            f.write(W.M[k].astype('<f4').reshape(12).tobytes())
        f.write(struct.pack('<i', len(grids)))
        for g in grids:
            ny, nx = g.H.shape
            f.write(struct.pack('<fffii', g.x0, g.y0, g.step, nx, ny))
            f.write(np.ascontiguousarray(g.H, '<f4').tobytes())
        f.write(struct.pack('<f', float('nan') if sea is None else sea))
        wt = np.zeros((0, 9), '<f4') if water_tris is None else np.asarray(water_tris, '<f4').reshape(-1, 9)
        f.write(struct.pack('<i', len(wt)))
        f.write(wt.tobytes())
    return dict(shapes=len(tris), triangles=int(sum(len(t) for t in tris)), instances=len(rows))


def trace(scene_path, rays, threads=4, far=3000.0, log=print):
    """rays (n, 6) float32 -> (kind int32 n, id int32 n, t, normal (n, 3)); the tracer's line logged."""
    os.makedirs(WORK, exist_ok=True)
    rp = os.path.join(WORK, f'rays_{os.getpid()}.bin')
    hp = os.path.join(WORK, f'hits_{os.getpid()}.bin')
    np.asarray(rays, '<f4').tofile(rp)
    t0 = time.time()
    for attempt in range(3):           # a silent non-zero exit was seen once in ~600 calls (a scan holding a fresh file?): retry
        r = subprocess.run([os.path.abspath(EXE), '--scene', scene_path, '--rays', rp, '--out', hp, '--threads', str(threads), '--far', str(far)],
                           capture_output=True, text=True)
        if r.returncode == 0 or r.stdout.strip() or r.stderr.strip():
            break
        time.sleep(1.0 + attempt)
    if r.returncode != 0:
        raise RuntimeError(f'tracer failed: {r.stdout} {r.stderr}')
    if log:
        log(r.stdout.strip() + f' (wall {time.time() - t0:.1f} s)')
    h = np.fromfile(hp, dtype=np.dtype([('k', '<i4'), ('i', '<i4'), ('t', '<f4'), ('n', '<f4', 3)]))
    os.remove(rp); os.remove(hp)
    return h['k'], h['i'], h['t'], h['n'], r.stdout.strip()


HIT = np.dtype([('k', '<i4'), ('i', '<i4'), ('t', '<f4'), ('n', '<f4', 3)])


class Session:
    """One scene loaded once, traced many times (the tracer's --serve mode: S1's passes load the scene once, not once a pass).
    Falls back to one trace() call a pass when the built tracer predates --serve. Use as a context manager."""

    def __init__(self, scene_path, threads=4):
        self.scene, self.threads, self.p, self.line = scene_path, threads, None, ''
        try:
            self.p = subprocess.Popen([os.path.abspath(EXE), '--scene', scene_path, '--serve', '--threads', str(threads)],
                                      stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True, bufsize=1)
            self.line = self.p.stdout.readline().strip()
            if not self.line.startswith('ready'):
                self.close()
        except OSError:
            self.p = None
        self.n = 0

    def trace(self, rays, far=3000.0):
        if self.p is None:
            k, i, t, n, line = trace(self.scene, rays, self.threads, far, log=None)
            return k, i, t, n, line
        rp = os.path.join(WORK, f'srays_{os.getpid()}_{self.n}.bin')
        hp = os.path.join(WORK, f'shits_{os.getpid()}_{self.n}.bin')
        self.n += 1
        np.asarray(rays, '<f4').tofile(rp)
        self.p.stdin.write(f'{rp}\t{hp}\t{far}' + chr(10))
        self.p.stdin.flush()
        ans = self.p.stdout.readline().strip()
        if not ans.startswith('ok'):
            err = self.p.stderr.read() if self.p.poll() is not None else ''
            raise RuntimeError(f'tracer session failed: {ans} {err}')
        h = np.fromfile(hp, dtype=HIT)
        os.remove(rp); os.remove(hp)
        return h['k'], h['i'], h['t'], h['n'], self.line + '; ' + ans

    def close(self):
        if self.p is not None:
            try:
                if self.p.poll() is None:
                    self.p.stdin.write(chr(10)); self.p.stdin.flush()
                    self.p.wait(timeout=30)
            except (OSError, subprocess.TimeoutExpired, ValueError):
                try:
                    self.p.kill()
                except OSError:
                    pass
            for f in (self.p.stdin, self.p.stdout, self.p.stderr):
                try:
                    f.close()
                except OSError:
                    pass
            self.p = None

    def __enter__(self):
        return self

    def __exit__(self, *a):
        self.close()


# ---------------------------------------------------------------------------------------------------------------- cameras

def eye_rays(x, y, z, yaw, pitch, vfov, w, h):
    """A perspective camera: compass yaw (0 = +y, 90 = +x), pitch (negative looks down), the game's VERTICAL field of view."""
    a, p = np.radians(yaw), np.radians(pitch)
    fwd = np.array([np.sin(a) * np.cos(p), np.cos(a) * np.cos(p), np.sin(p)])
    right = np.array([np.cos(a), -np.sin(a), 0.0])
    up = np.cross(right, fwd)
    f = (h / 2.0) / np.tan(np.radians(vfov) / 2.0)
    u = (np.arange(w) - w / 2.0 + 0.5) / f
    v = (h / 2.0 - np.arange(h) - 0.5) / f
    U, Vv = np.meshgrid(u, v)
    d = fwd[None, None] + right[None, None] * U[..., None] + up[None, None] * Vv[..., None]
    d /= np.linalg.norm(d, axis=-1, keepdims=True)
    o = np.broadcast_to(np.array([x, y, z]), d.shape)
    return np.concatenate([o, d], -1).reshape(-1, 6).astype(np.float32)


def orbit_rays(tx, ty, tz, dist, azim, elev, vfov, w, h):
    """Looking at a target from dist m, azimuth (compass deg the camera stands at), elevation deg."""
    a, e = np.radians(azim), np.radians(elev)
    cx = tx + dist * np.sin(a) * np.cos(e)
    cy = ty + dist * np.cos(a) * np.cos(e)
    cz = tz + dist * np.sin(e)
    yaw = (np.degrees(np.arctan2(tx - cx, ty - cy))) % 360
    return eye_rays(cx, cy, cz, yaw, -elev, vfov, w, h), (cx, cy, cz)


def plan_rays(x0, y0, x1, y1, z, w, h):
    """Straight down over a box (north up)."""
    xs = x0 + (np.arange(w) + 0.5) / w * (x1 - x0)
    ys = y1 - (np.arange(h) + 0.5) / h * (y1 - y0)
    X, Y = np.meshgrid(xs, ys)
    o = np.stack([X, Y, np.full_like(X, z)], -1)
    d = np.broadcast_to(np.array([0.0, 0.0, -1.0]), o.shape)
    return np.concatenate([o, d], -1).reshape(-1, 6).astype(np.float32)


def section_rays(ax, ay, bx, by, z0, z1, w, h, back=400.0):
    """A cut: the vertical plane through a..b seen square on, rays starting ON the plane and looking away from the viewer (so what
    stands in front of the cut is gone); left = a, right = b, rows z1 at the top to z0."""
    t = (np.arange(w) + 0.5) / w
    X, Y = ax + (bx - ax) * t, ay + (by - ay) * t
    Z = z1 - (np.arange(h) + 0.5) / h * (z1 - z0)
    XX, ZZ = np.meshgrid(X, Z); YY, _ = np.meshgrid(Y, Z)
    L = np.hypot(bx - ax, by - ay)
    nx, ny = (by - ay) / L, -(bx - ax) / L          # the plane's normal, to the viewer's far side
    o = np.stack([XX, YY, ZZ], -1)
    d = np.broadcast_to(np.array([nx, ny, 0.0]), o.shape)
    return np.concatenate([o, d], -1).reshape(-1, 6).astype(np.float32)
