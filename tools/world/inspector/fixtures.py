"""Shared synthetic-world helpers for the inspector's tests (R-132): a unit box, a stub mesh library, a wi.Loaded-shaped world,
flat or shaped grounds, and stubs for grounds' readers."""
import os
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import grounds  # noqa: E402

FAILS = []


def check(name, cond, info=None):
    print(('PASS ' if cond else 'FAIL ') + name)
    if not cond:
        if info is not None:
            print("     got:", info)
        FAILS.append(name)


def done():
    print('ALL PASS' if not FAILS else f'{len(FAILS)} FAILED')
    sys.exit(1 if FAILS else 0)


def cube():
    """A unit box: x, y -0.5..0.5, z 0..1 (its foot on z 0)."""
    c = np.array([[x, y, z] for z in (0, 1) for y in (-0.5, 0.5) for x in (-0.5, 0.5)], np.float32)
    q = [(0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)]
    return np.array([t for a, b, d, e in q for t in ([c[a], c[b], c[d]], [c[a], c[d], c[e]])], np.float32)


class Lib:
    """meta 'box' (any other name too) is the unit box; 'nothing' has no triangles; 'gone' is not in the packs. Shapes given in
    extra (name: triangles) win."""
    def __init__(self, extra=None):
        self.extra = extra or {}

    def shape(self, meta, meshes=None, coarse=False):
        if meta in self.extra:
            return self.extra[meta]
        if meta == 'nothing':
            return np.zeros((0, 3, 3), np.float32)
        return cube()

    def has(self, meta):
        return meta not in ('nothing', 'gone')


class World:
    """wi.Loaded's shape: rows (#, src, key, owner, kind, name), M (N x 3 x 4), shape ids into shapes [(meta, meshes)], markers
    (kind, name, x, y, z, src, key, owner), ledger. items: (src, key, owner, kind, name, meta, x, y, z, scale) or with a 3 x 3
    matrix in place of the scale (rotation and stretch)."""
    def __init__(self, items, markers=(), ledger=None):
        self.shapes, sid = [], {}
        self.rows, Ms, sh = [], [], []
        for i, it in enumerate(items):
            src, key, owner, kind, name, meta, x, y, z, s = it
            if meta not in sid:
                sid[meta] = len(self.shapes); self.shapes.append((meta, None))
            self.rows.append((str(i), src, key, owner, kind, name))
            R = np.eye(3) * s if np.isscalar(s) else np.asarray(s, np.float64)
            Ms.append(np.concatenate([R, [[x], [y], [z]]], 1))
            sh.append(sid[meta])
        self.M = np.array(Ms, np.float64).reshape(-1, 3, 4)
        self.shape = np.array(sh, np.int32)
        self.markers = list(markers)
        self.ledger = ledger or dict(rows=[], unresolved={}, skipped={})
        self.n_base = len(self.rows)


def flat(z, x0=-100, y0=-100, n=401, step=0.5):
    return grounds.Grid(np.full((n, n), float(z)), x0, y0, step, 'stub')


def stub(G, sea=-1000.0):
    grounds.fine = lambda M, scene, box=None: G
    grounds.coarse = lambda M, scene: G
    grounds.sea_level = lambda M, scene, default=26.9: sea
