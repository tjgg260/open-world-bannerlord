"""land_growth_coarse (R1, S5 12-05): the coarse plan dump and the jittered upsample back onto the builder grid. No world.
    python land_growth_coarse_test.py
"""
import json
import os
import pickle
import shutil
import sys
import tempfile

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import land_growth_coarse as lgc  # noqa: E402

FAIL = []


def check(ok, what):
    print(('PASS ' if ok else 'FAIL ') + what)
    if not ok:
        FAIL.append(what)


k = 3
fine = (301, 299)                       # (not a whole multiple of k: the far edges clip)
coarse = (fine[0] // k, fine[1] // k)
ii, jj = lgc.pick(fine, k, coarse)
check(ii.shape == fine and jj.shape == fine, f'one pick per fine cell {ii.shape}')
own_i = np.minimum(np.arange(fine[0]) // k, coarse[0] - 1)[:, None]
own_j = np.minimum(np.arange(fine[1]) // k, coarse[1] - 1)[None, :]
check(int(np.abs(ii - own_i).max()) <= 1 and int(np.abs(jj - own_j).max()) <= 1,
      'every pick within one coarse cell of its own block (an edge moves at most half a coarse cell)')
check(float(((ii != own_i) | (jj != own_j)).mean()) > 0.05, f'and some do wander ({float(((ii != own_i) | (jj != own_j)).mean()):.0%})')
ii2, jj2 = lgc.pick(fine, k, coarse)
check(np.array_equal(ii, ii2) and np.array_equal(jj, jj2), 'deterministic (the same pick every run)')

# a straight class boundary along a diagonal: plain nearest stairs in k-cell steps, the jittered pick doesn't
lu = np.zeros(coarse, np.int8)
cy, cx = np.mgrid[:coarse[0], :coarse[1]]
lu[cx > cy] = 4                         # arable above the diagonal, untouched below
plain = lgc.upsample(lu, fine, k)
jit = lgc.upsample(lu, fine, k, (ii, jj))


def run_lengths(b):
    """Mean length of the boundary's straight horizontal runs along rows (a staircase has long runs of k)."""
    edge = np.argmax(b != 0, axis=1)
    steps = np.flatnonzero(np.diff(edge) != 0)
    return float(np.diff(steps).mean()) if len(steps) > 2 else float('inf')


check(run_lengths(jit) < run_lengths(plain), f'the boundary bends instead of stairing (straight runs {run_lengths(plain):.1f} -> {run_lengths(jit):.1f} rows)')
check(abs(float((jit == 4).mean()) - float((plain == 4).mean())) < 0.02, 'the classes keep their share')
hist = np.stack([lu, lu])
h2 = lgc.upsample(hist, fine, k, (ii, jj))
check(h2.shape == (2,) + fine and np.array_equal(h2[1], jit), 'land use history takes the same pick, layer by layer')

# the round trip through files
tmp = tempfile.mkdtemp()
try:
    H = np.random.default_rng(3).uniform(0, 50, fine).astype(np.float32)
    d = dict(H=H, sp=12.72, sea=27.0, cx0=100.0, cy0=200.0, towns=[], lines=[], segments=[], lock=np.zeros(fine, bool))
    pickle.dump(d, open(os.path.join(tmp, 'plan.pkl'), 'wb'))
    lgc.coarse_dump(os.path.join(tmp, 'plan.pkl'), os.path.join(tmp, 'coarse.pkl'), k)
    c = pickle.load(open(os.path.join(tmp, 'coarse.pkl'), 'rb'))
    check(np.shape(c['H']) == coarse and abs(c['sp'] - 12.72 * k) < 1e-6 and np.shape(c['lock']) == coarse,
          f'coarse dump: H and lock {np.shape(c["H"])} at {c["sp"]:g} m; origin kept ({c["cx0"]}, {c["cy0"]})')
    check(abs(float(c['H'][0, 0]) - float(H[:k, :k].mean())) < 1e-3, 'heights are the block means')
    run = os.path.join(tmp, 'run')
    os.makedirs(run)
    np.save(os.path.join(run, 'land_growth_landuse.npy'), lu)
    np.save(os.path.join(run, 'land_growth_crop.npy'), lu)
    json.dump(dict(classes=['u'], sp=12.72 * k, origin=[100.0, 200.0], rows='y'), open(os.path.join(run, 'land_growth_landuse.json'), 'w'))
    open(os.path.join(run, 'land_places_window.tsv'), 'w').write('id\n')
    lgc.up(run, os.path.join(tmp, 'plan.pkl'), os.path.join(tmp, 'up'))
    u = np.load(os.path.join(tmp, 'up', 'land_growth_landuse.npy'))
    m = json.load(open(os.path.join(tmp, 'up', 'land_growth_landuse.json')))
    check(u.shape == fine and abs(m['sp'] - 12.72) < 1e-6 and m['coarse_k'] == k, f'up: land use {u.shape} at {m["sp"]} m (k {m["coarse_k"]})')
    check(np.array_equal(np.load(os.path.join(tmp, 'up', 'land_growth_crop.npy')), u), 'crop and land use agree cell for cell')
    check(os.path.exists(os.path.join(tmp, 'up', 'land_places_window.tsv')), 'the tables are copied as they are')
finally:
    shutil.rmtree(tmp, ignore_errors=True)

print('land_growth_coarse_test:', 'FAIL ' + str(len(FAIL)) if FAIL else 'all pass')
sys.exit(1 if FAIL else 0)
