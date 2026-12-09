"""Offline test for ground_ledger (--ground-ledger): snaps per step, the level offset, the fine and coarse ground, the row format.
    python -I ground_ledger_test.py"""
import os
import sys
import tempfile

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import ground_ledger as gl  # noqa: E402

FAILS = []


def fine_world(td, V=129, node=256.0, nodes=2, h=None, hmin=0.0, hmax=200.0, origin=(1000.0, 2000.0)):
    """A nodes x nodes fine grid (x-major u16 files, terrain_fine_t) of heights h(map x, map y)."""
    d = os.path.join(td, 'terrain_fine_t')
    os.makedirs(d)
    q = node / (V - 1)
    with open(os.path.join(d, 'meta.txt'), 'w', encoding='utf-8') as f:
        f.write(f'level 7\nV {V}\nhmin {hmin}\nhmax {hmax}\norder x-major\nquad {q}\nnode_size {node}\nnodes {nodes}\norigin {origin[0]} {origin[1]}\n')
    for nx in range(nodes):
        for ny in range(nodes):
            Xg, Yg = np.meshgrid(origin[0] + nx * node + np.arange(V) * q, origin[1] + ny * node + np.arange(V) * q, indexing='ij')
            np.round((h(Xg, Yg) - hmin) / (hmax - hmin) * 65535).astype('<u2').tofile(os.path.join(d, f'{nx}_{ny}.u16'))


def check(name, cond, detail=''):
    print(('PASS ' if cond else 'FAIL ') + name + (f': {detail}' if detail and not cond else ''))
    if not cond:
        FAILS.append(name)


class St:
    """A settlement whose scene is flat at self.base (scene x = map x - 1000, scene y = map y - 2000), level dz 5."""
    id, dz, base = 'village_T', 5.0, 30.0

    def scene_height(self, sx, sy):
        return self.base + 0.0 * np.asarray(sx, dtype=np.float64)

    def to_world(self, sx, sy):
        return np.asarray(sx) + 1000.0, np.asarray(sy) + 2000.0


check('kinds: houses, huts, tents are whole buildings; walls and sacks are not',
      all(gl.is_whole(k) for k in ('hut_b_fishing', 'pict_houses_m', 'village_tent_e', 'empire_house_fake_a'))
      and not any(gl.is_whole(k) for k in ('battania_castle_wall_a', 'bd_mill_flour_sack', 'european_castle_keep_part_a')))
with tempfile.TemporaryDirectory() as td:
    fine_world(td, h=lambda X, Y: 33.0 + 0.0 * X, origin=(1000.0, 2000.0), node=256.0)   # the final fine ground: 33 (2 m under the scene's 35)
    L = gl.Ledger.__new__(gl.Ledger)
    st = St()
    pts = np.array([(100.0, 100.0)] + [(100.0 + 5 * np.cos(a), 100.0 + 5 * np.sin(a)) for a in np.linspace(0, 2 * np.pi, 9)[:-1]])
    L.items = [[st, 'hut_a', True, 100.0, 100.0, 30.2, pts, {}], [st, 'empire_house_fake_a', False, 100.0, 100.0, 30.2, pts, {}]]
    L.snap('loaded')
    st.base = 31.0
    L.snap('hybrid')
    L.snap('supports')
    st.base = 34.0
    L.snap('footings')
    H = np.full((60, 60), 20.0)          # coarse: 20 (map = cx0 + j sp)
    p = L.write(td, 't', H, 12.0, 1000.0, 2000.0, log=lambda *_: None)
    rows = [l.rstrip('\n').split('\t') for l in open(p, encoding='utf-8')]
    hd, r = rows[0], dict(zip(rows[0], rows[1]))
    check('one row a building, a header', len(rows) == 3, str(len(rows)))
    check('steps with the level offset: loaded 35, hybrid 36, supports 36, footings 39', (float(r['loaded_med']), float(r['hybrid_med']),
          float(r['supports_med']), float(r['footings_med'])) == (35.0, 36.0, 36.0, 39.0), str(r))
    check('the final fine ground read where the building stands (33) and the coarse (20)',
          abs(float(r['fine_med']) - 33.0) < 0.01 and abs(float(r['coarse_med']) - 20.0) < 1e-6, f"{r['fine_med']} {r['coarse_med']}")
    check('window metres, its base with the level (35.2), in its own ground, not a fake',
          (r['x'], r['y'], r['z'], r['inside'], r['fake']) == ('100.0', '100.0', '35.20', 'in', '-'), str(r))
    check('a fake backdrop house is flagged and past its ground', rows[2][2:4] == ['fake', 'past'], str(rows[2][:4]))
print('ALL PASS' if not FAILS else f'{len(FAILS)} FAILED')
sys.exit(1 if FAILS else 0)
