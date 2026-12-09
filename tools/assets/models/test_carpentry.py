"""Offline tests for the wayside carpentry (R-127 asset 8): python -I tools/assets/models/test_carpentry.py
No game, no Blender. The kit's rules (closed timbers facing out, grain along the piece, sheets and end grain inside their
places on the texture), each asset's shape, and that RuntimeAssets holds what the script writes."""
import json
import math
import os
import sys
import tempfile
import unittest

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import carpentry as cp  # noqa: E402

RUNTIME = os.path.join(HERE, '..', '..', '..', 'CalradiaWorldEngine', 'RuntimeAssets')
NATIVE = os.path.join(HERE, '..', 'native_materials.tsv')


def corners(kit, lod=0, key=None):
    """(n, 3, 8): every triangle of a detail level (of one material key)."""
    t = [np.stack(tl) for (lo, hi, k), tl in kit.tris.items() if lo <= lod <= hi and (key is None or k == key)]
    return np.concatenate(t, 0) if t else np.zeros((0, 3, 8))


def volume(t):
    p = t[:, :, :3]
    return float(np.einsum('ij,ij->i', p[:, 0], np.cross(p[:, 1], p[:, 2])).sum() / 6.0)


class KitRules(unittest.TestCase):
    def test_a_timber_is_closed_and_faces_out(self):
        for chamfer, tips in ((0.012, None), (0.0, None), (0.015, (0.03, 0.8))):
            K = cp.Kit('t', 1.0)
            K.timber('oak', (0.3, -0.2, 0.1), (1.5, 0.4, 0.9), 0.2, 0.1, chamfer=chamfer, tip0=tips, tip1=tips, lod=1, simple_from=2)
            t = corners(K)
            L = math.dist((0.3, -0.2, 0.1), (1.5, 0.4, 0.9))
            v = volume(t)
            self.assertGreater(v, 0.0, 'faces look inward')
            self.assertAlmostEqual(v, 0.2 * 0.1 * L, delta=0.2 * 0.1 * L * 0.06)
            # closed: every edge is used by two triangles, once each way
            edges = {}
            for tri in np.round(t[:, :, :3], 6):
                for a, b in ((0, 1), (1, 2), (2, 0)):
                    edges[(tuple(tri[a]), tuple(tri[b]))] = edges.get((tuple(tri[a]), tuple(tri[b])), 0) + 1
            self.assertTrue(all(n == 1 and edges.get((b, a)) == 1 for (a, b), n in edges.items()), 'an open or doubled edge')

    def test_normals_agree_with_the_winding(self):
        for name, fn in cp.ASSETS.items():
            t = corners(fn())
            p = t[:, :, :3]
            g = np.cross(p[:, 1] - p[:, 0], p[:, 2] - p[:, 0])
            g /= np.linalg.norm(g, axis=1, keepdims=True)
            self.assertTrue(np.allclose(np.linalg.norm(t[:, :, 3:6], axis=2), 1.0, atol=1e-3), name)
            self.assertGreater(float(np.einsum('ij,ikj->ik', g, t[:, :, 3:6]).min()), 0.3, f'{name}: a normal against its face')

    def test_grain_runs_along_the_piece(self):
        for key, axis in (('oak', 0), ('board', 1)):
            K = cp.Kit('t', 1.0)
            K.timber(key, (0, 0, 0), (0, 0, 2.0), 0.2, 0.2, chamfer=0.0, lod=0, end=None, caps=(False, False))
            t = corners(K)
            span = t[:, :, 6:8].reshape(-1, 2).max(0) - t[:, :, 6:8].reshape(-1, 2).min(0)
            tile = cp.MATERIALS[key][2]
            self.assertAlmostEqual(float(span[axis]), 2.0 / tile, places=3)        # the length, along the texture's grain
            self.assertAlmostEqual(float(span[1 - axis]), 0.8 / tile, places=3)    # the girth, across it

    def test_two_pieces_do_not_share_a_place_on_the_texture(self):
        K = cp.Kit('t', 1.0)
        for _ in range(2):
            K.timber('oak', (0, 0, 0), (0, 0, 1.0), 0.2, 0.2, lod=0, end=None)
        t = corners(K)
        half = len(t) // 2
        self.assertFalse(np.allclose(t[:half, :, 6:8], t[half:, :, 6:8]))

    def test_sheets_and_end_grain_stay_in_their_places(self):
        for name, fn in cp.ASSETS.items():
            K = fn()
            e = corners(K, key='end')[:, :, 6:8].reshape(-1, 2)
            if len(e):
                ok = np.zeros(len(e), bool)
                for u, v, h in cp.END_PATCHES:
                    ok |= (np.abs(e[:, 0] - u) <= h + 1e-6) & (np.abs(e[:, 1] - v) <= h + 1e-6)
                self.assertTrue(ok.all(), f'{name}: end grain off its round')
                # (inside the sawn round at (0.175, 0.455), radius 0.165 on the sheet, and its mirror in v)
                for vc in (0.455, 0.545):
                    self.assertLess(float(np.hypot(e[:, 0] - 0.175, e[:, 1] - vc).max()), 0.165, name)
            s = corners(K, key='paper')[:, :, 6:8].reshape(-1, 2)
            if len(s):
                ok = np.zeros(len(s), bool)
                for u0, v0, u1, v1 in cp.SHEETS.values():
                    ok |= (s[:, 0] >= u0 - 1e-6) & (s[:, 0] <= u1 + 1e-6) & (s[:, 1] >= v0 - 1e-6) & (s[:, 1] <= v1 + 1e-6)
                self.assertTrue(ok.all(), f'{name}: a sheet off its page')


class Assets(unittest.TestCase):
    def test_file_is_what_customassets_reads(self):
        for name, fn in cp.ASSETS.items():
            a = fn().asset()
            self.assertEqual(a['name'], 'cwe_' + name)
            self.assertEqual([l['dist'] for l in a['lods']], [40.0, 120.0, 400.0])
            for parts in [a['parts']] + [l['parts'] for l in a['lods']]:
                self.assertTrue(parts, f'{name}: a detail level with nothing to draw')
                for p in parts:
                    n = len(p['v']) // 3
                    self.assertEqual((len(p['v']), len(p['n']), len(p['uv'])), (3 * n, 3 * n, 2 * n))
                    self.assertEqual(len(p['i']) % 3, 0)
                    self.assertLess(max(p['i']), n)
                    self.assertTrue(all(isinstance(m, str) and m for m in [p['material']] + p['fallbacks']))
            self.assertEqual(len(a['collision']['i']) % 3, 0)

    def test_detail_levels_only_shed(self):
        for name, fn in cp.ASSETS.items():
            c = fn().asset()['lod_triangles']
            self.assertEqual(c, sorted(c, reverse=True), name)
            self.assertLessEqual(c[0], 1500, f'{name}: over the 1.5k budget')
            self.assertLessEqual(c[2], c[0] // 3, f'{name}: the 120 m level sheds too little')

    def test_same_bytes_every_time(self):
        for name, fn in cp.ASSETS.items():
            self.assertEqual(json.dumps(fn().asset()), json.dumps(fn().asset()), name)

    def test_materials_are_native(self):
        if not os.path.exists(NATIVE):
            self.skipTest('no native_materials.tsv')
        with open(NATIVE, encoding='utf-8') as fh:
            native = {l.split('\t')[0] for l in fh}
        for key, (mat, fallbacks, _, _) in cp.MATERIALS.items():
            self.assertIn(mat, native, key)
            self.assertTrue(any(f in native for f in fallbacks), f'{key}: no native fallback')

    def test_posts_stand_in_the_ground(self):
        for name in ('wayside_cross_oak', 'wayside_cross_plain', 'signpost_oak', 'signpost_post', 'notice_board_timber'):
            K = cp.ASSETS[name]()
            lo, hi = K.bounds()
            self.assertLess(lo[2], -0.85, f'{name}: not earth-fast')
            self.assertAlmostEqual(hi[2], K.height, delta=0.12, msg=name)
            self.assertTrue(K.base, name)
            fx, fy = zip(*K.footprint)
            for x, y in K.base:
                self.assertTrue(min(fx) < x < max(fx) and min(fy) < y < max(fy), f'{name}: a post outside the footprint')
            # nothing hangs in the air: every piece above the ground reaches a post through the model's own box
            t = corners(K)[:, :, :3].reshape(-1, 3)
            self.assertLess(float(np.abs(t[:, :2]).max()), 1.3, name)

    def test_cross_reads_as_a_cross(self):
        K = cp.ASSETS['wayside_cross_oak']()
        lo, hi = K.bounds()
        self.assertTrue(2.9 < hi[2] < 3.25 and 1.2 < hi[0] - lo[0] < 1.6)
        self.assertEqual([a[0] for a in K.anchors if not a[0].startswith('fx_')], ['use_pray'])
        self.assertLess(next(a for a in K.anchors if a[0] == 'use_pray')[1][1], -1.0)                                   # the kneeler is in front (-y)
        P = cp.ASSETS['wayside_cross_plain']()
        self.assertLess(P.bounds()[1][2], hi[2] - 0.2)                               # the old cross is the lower one
        self.assertLess(P.triangles(0), K.triangles(0))

    def test_signpost_boards(self):
        K = cp.ASSETS['signpost_oak']()
        boards = [a for a in K.anchors if a[0].startswith('board_')]
        self.assertEqual([a[0] for a in boards], ['board_1', 'board_2', 'board_3'])
        for (_, at, yaw), (y0, z0) in zip(boards, ((0.2, 2.5), (2.3, 2.2), (4.1, 1.9))):
            self.assertAlmostEqual(yaw, y0)
            self.assertAlmostEqual(at[2], z0)
            self.assertAlmostEqual(math.atan2(at[1], at[0]) % (2 * math.pi), y0, places=3)   # the board's middle lies along its yaw
        A = cp.ASSETS['signpost_arm']()
        lo, hi = A.bounds()
        self.assertTrue(0.9 < hi[1] < 1.0 and abs(lo[0]) < 0.12 and abs(hi[0]) < 0.12)       # it points +y from the post's axis
        self.assertTrue(-0.11 < lo[2] and hi[2] < 0.11)
        self.assertGreater(cp.ASSETS['signpost_post']().bounds()[1][2], 2.9)

    def test_roof_is_a_true_ridge(self):
        # the two weatherboards mirror each other and meet on x = 0: no board runs past the ridge
        K = cp.Kit('t', 1.0)
        cp._weather_roof(K, 0.72, 2.4, 3.13, 0.32)
        t = corners(K, key='board')[:, :, :3].reshape(-1, 3)
        left, right = t[t[:, 0] < -1e-6], t[t[:, 0] > 1e-6]
        self.assertEqual(len(left), len(right))
        self.assertAlmostEqual(float(-left[:, 0].min()), float(right[:, 0].max()), places=5)       # matching eaves
        self.assertAlmostEqual(float(left[:, 2].min()), float(right[:, 2].min()), places=5)
        self.assertAlmostEqual(float(t[:, 2].max()), 3.13, places=5)                                # the boards' tops end at the ridge
        self.assertGreater(volume(corners(K, key='board')), 0.0)
        # and the post's head stays under them
        C = cp.ASSETS['wayside_cross_oak']()
        oak = corners(C, key='oak')[:, :, :3].reshape(-1, 3)
        roof = corners(C, key='board')[:, :, :3].reshape(-1, 3)
        self.assertLess(float(oak[:, 2].max()), float(roof[:, 2].max()) - 0.03)

    def test_footings(self):
        # each earth-fast cross and fingerpost has three packing stones round its post: native stones, small, partly in the ground
        for name in ('wayside_cross_oak', 'wayside_cross_plain', 'signpost_oak', 'signpost_post'):
            K = cp.ASSETS[name]()
            st = [a for a in K.anchors if a[0].startswith('fx_stone_')]
            self.assertEqual(sorted(a[0] for a in st), ['fx_stone_a', 'fx_stone_b', 'fx_stone_c'], name)
            for _, at, _, sc in st:
                self.assertTrue(0.12 < math.hypot(at[0], at[1]) < 0.3 and -0.12 < at[2] < 0.0 and 0.25 < sc < 0.5, name)
            js = {a['name']: a for a in K.asset()['anchors']}
            self.assertTrue(all('scale' in js[a[0]] for a in st))
        with open(os.path.join(HERE, '..', '..', '..', 'CalradiaWorldEngine', 'src', 'Gameplay', 'World', 'CustomAssets.cs'), encoding='utf-8') as fh:
            src = fh.read()
        for k, prefab in cp.FOOT_PREFABS.items():
            self.assertIn(f'["stone_{k}"] = new[] {{ "{prefab}"', src)                              # the game hangs the same stone the picture shows

    def test_notice_board(self):
        K = cp.ASSETS['notice_board_timber']()
        lo, hi = K.bounds()
        self.assertTrue(1.5 < hi[0] - lo[0] < 2.3 and 2.3 < hi[2] < 2.6)
        s = corners(K, key='paper')[:, :, :3].reshape(-1, 3)
        self.assertEqual(len(s), 7 * 4 * 3)                                           # seven sheets, four triangles each
        self.assertTrue((s[:, 1] < -0.06).all() and (s[:, 2] > 1.0).all() and (s[:, 2] < 1.95).all())   # on the face, in reach, under the rail
        face = corners(K, key='board')[:, :, :3].reshape(-1, 3)
        face = face[(face[:, 2] < 1.0) & (np.abs(face[:, 1] + 0.048) < 0.02)]
        self.assertAlmostEqual(float(face[:, 2].min()), 0.9, places=4)                    # the face boards' feet are sawn to one line
        self.assertEqual(len(np.unique(np.round(face[face[:, 2] < 0.95][:, 2], 3))), 1)   # (one height, nothing stepped)
        self.assertEqual(len(corners(K, lod=2, key='paper')), 0)                      # gone by 120 m
        read = dict((a[0], a[1]) for a in K.anchors)['read']
        self.assertLess(read[1], -1.0)


class Shipped(unittest.TestCase):
    def test_contract_rows_are_current(self):
        with open(cp.CONTRACT, encoding='utf-8') as fh:
            rows = {l.split('\t')[0]: tuple(l.rstrip('\n').split('\t')) for l in fh if l.strip() and not l.startswith('#')}
        self.assertEqual(rows.get('name'), cp.CONTRACT_HEAD)
        for r in cp.contract_rows():
            self.assertEqual(rows.get(r[0]), r, f'{r[0]}: stale; python -I tools/assets/models/carpentry.py --contract')
            self.assertEqual(len(r), len(cp.CONTRACT_HEAD))
        # every name the builder or the game may place has a row
        for n in ('cwe_wayside_cross_oak', 'cwe_wayside_cross_plain', 'cwe_signpost_oak', 'cwe_signpost_post', 'cwe_signpost_arm', 'cwe_notice_board_timber'):
            self.assertIn(n, rows)

    def test_runtime_assets_hold_what_the_script_writes(self):
        with tempfile.TemporaryDirectory() as td:
            for name, fn in cp.ASSETS.items():
                path = os.path.join(RUNTIME, f'cwe_{name}.json')
                if not os.path.exists(path):
                    self.skipTest(f'{path} not there yet')
                fn().write(td)
                with open(os.path.join(td, f'cwe_{name}.json'), 'rb') as a, open(path, 'rb') as b:
                    self.assertEqual(a.read(), b.read(), f'cwe_{name}.json is stale: python -I tools/assets/models/carpentry.py CalradiaWorldEngine/RuntimeAssets')


if __name__ == '__main__':
    unittest.main(verbosity=1)
