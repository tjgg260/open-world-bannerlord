"""Offline tests for port_coast_keep (--coast-keep-port-ways, coordinator-2 16-11): a harbour shut from the open sea by campaign land
under the sea -- coast_fix's bar at the sea + 0.1 m -- gets its way out kept and B9's ship test joins it; nothing outside the
corridor changes; land over the sea, locked ground and joined ports are left alone.   python -I tools/world/port_coast_keep_test.py"""
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import oddity_gate as og       # noqa: E402
import port_coast_keep as pck  # noqa: E402
import rivers                  # noqa: E402
import road_data as rd         # noqa: E402

SEA, SP = 27.2, 10.0
PORT = ('p', 1300.0, 2000.0, 150.0)
ok = True


def check(name, cond, detail=''):
    global ok
    ok &= bool(cond)
    print(f'{"PASS" if cond else "FAIL"}  {name}' + (f': {detail}' if detail else ''))


def world(strip=SEA - 0.5):
    """West of x 1000 m: open sea (10 m deep, at the map's edge). x 1000-1100 m: a strip, `strip` high for y 1900-2100 m, land
    elsewhere. The harbour: a basin 5 m deep round the port (r 200 m). Land at the sea + 20 m elsewhere. T: OpenSea west, Plain."""
    yy, xx = np.mgrid[0:400, 0:400]
    X, Y = xx * SP, yy * SP
    H = np.full(X.shape, SEA + 20.0, np.float32)
    H[X < 1000] = SEA - 10.0
    H[(X >= 1000) & (X < 1100) & (Y >= 1900) & (Y <= 2100)] = strip
    H[np.hypot(X - 1300, Y - 2000) <= 200] = SEA - 5.0
    T = np.where(X < 1000, rd.TERRAIN['OpenSea'], rd.TERRAIN['Plain']).astype(np.int32)
    return H, T, X, Y


def run(H, T, lock=None, keep_on=True):
    yy, xx = np.mgrid[0:H.shape[0], 0:H.shape[1]]
    disc = np.hypot(xx * SP - PORT[1], yy * SP - PORT[2]) <= PORT[3]   # (the builder: a port's own ground is locked)
    lock = disc if lock is None else (lock | disc)
    keep = None
    rep = {}
    if keep_on:
        keep, dredge, rep = pck.ways(H, SP, [PORT], SEA, campaign_sea=np.isin(T, [rd.TERRAIN['CoastalSea'], rd.TERRAIN['OpenSea']]), lock=lock)
        pck.apply(H, keep, dredge)
    rivers.coast_fix(H, T, SEA - 0.3, lock=lock, keep=keep, log=lambda *_: None)
    return keep, rep


# 1. the bar: without the switch the strip is lifted to the sea + 0.1 and B9 fails; with it, B9 joins
H, T, X, Y = world()
H0 = H.copy()
run(H, T, keep_on=False)
w = og.port_ship_ways(H, SP, [PORT], SEA)['p']
check('off: coast_fix shuts the harbour at the sea + 0.1 m', w is not None and abs(w[0] - 0.1) < 0.02, str(w))
off = H.copy()
H = H0.copy()
keep, rep = run(H, T)
w = og.port_ship_ways(H, SP, [PORT], SEA)['p']
check('on: B9 joins the harbour at a ship\'s 2 m', w is None, f"{w}; {rep['p']}")
across = int(keep[:, 105].sum()) if keep is not None else 0
check('the corridor is 2 x HALF_W wide (away from the shore)', across * SP >= 2 * pck.HALF_W, f'{across} cells across at x 1050 m')

# 2. nothing outside the corridor differs from the switch off
diff = np.abs(H - off) > 1e-4
check('changes only inside the kept corridor', not (diff & ~keep).any(), f'{int(diff.sum())} cells differ, {int((diff & ~keep).sum())} outside it')
check('the corridor is water only (no land over the sea in it)', bool((H0[keep] < SEA).all()), f'{int(keep.sum())} cells')

# 3. a strip of real land (the sea + 3 m) is not cut: port_mouths' work
H, T, X, Y = world(strip=SEA + 3.0)
H0 = H.copy()
keep, rep = run(H, T)
check('land over the sea: reported, nothing kept', rep['p']['status'].startswith('needs land') and not keep.any(), str(rep['p']))

# 4. locked ground is never in the corridor nor changed
H, T, X, Y = world()
H0 = H.copy()
lock = (X >= 1040) & (X < 1060) & (Y >= 1900) & (Y < 1990)
keep, rep = run(H, T, lock=lock)
check('locked ground: never kept, never changed', not (keep & lock).any() and bool(keep.any()) and np.array_equal(H[lock], H0[lock]), str(rep['p']))

# 5. a port already joined at a ship's depth: nothing kept
H, T, X, Y = world(strip=SEA - 5.0)
keep, rep = run(H, T)
check('a joined port keeps nothing', rep['p']['status'] == 'joined' and not keep.any(), str(rep['p']))

print('ALL PASS' if ok else 'FAILED')
sys.exit(0 if ok else 1)
