"""Offline tests for sea_bank.bank (the coordinator-2's ask, 15-11): the bank's profile, its stop under the sea, and that it never
touches held ground (the port's way out), ship lanes, deep water, or builds from a low edge.   python -I tools/world/sea_bank_test.py"""
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import sea_bank as sb   # noqa: E402

SEA, HS, S = 27.0, 5.0, 0.6
ok = True


def window(floor=25.0, edge=100.0):
    yy, xx = np.mgrid[0:120, 0:120]
    X, Y = xx * HS - 100.0, yy * HS        # x from -100 to 495 m; the own ground is x < 0, the sea x >= 0
    own = X < 0
    hz = np.where(own, edge, floor).astype(np.float32)
    return hz, X, Y, own


def check(name, cond, detail=''):
    global ok
    ok &= bool(cond)
    print(f'{"PASS" if cond else "FAIL"}  {name}' + (f': {detail}' if detail else ''))


# 1. the profile: edge height - S x distance, down to STOP under the sea, then the sea floor as it was
hz, X, Y, own = window()
rep = sb.bank(hz, X, Y, own, SEA, S)
row = hz[60]
xs = X[60]
prof = [(float(x), float(h)) for x, h in zip(xs, row) if 0 <= x <= 160]
exp_end = (100.0 - (SEA - sb.STOP)) / S                 # (the distance where the bank reaches STOP under the sea)
errs = [abs(h - (100.0 - S * (x - (-5.0)))) for x, h in prof if (x + 5.0) < exp_end - 5]   # (the edge cell is x = -5)
check('profile follows edge - S x distance', max(errs) < 0.6, f'worst {max(errs):.2f} m over {len(errs)} cells; S {S}, edge 100 m')
tail = [h for x, h in prof if (x + 5.0) > exp_end + 5]
check('the bank stops STOP m under the sea, the floor beyond unchanged', all(abs(h - 25.0) < 1e-3 for h in tail), f'{len(tail)} cells past {exp_end:.0f} m')
check('report', rep['cells'] > 0 and rep['new_land'] > 0 and 110 <= rep['width'] <= 130, str(rep))

# 2. held ground (the port and its way out) is never built on
hz, X, Y, own = window()
hold = (Y > 250) & (Y < 300) & (X >= 0)                # a 50 m corridor out to the sea
before = hz.copy()
rep = sb.bank(hz, X, Y, own, SEA, S, hold=hold)
check('held ground untouched', np.array_equal(hz[hold], before[hold]), f"{rep['held']} cells held")

# 3. a ship lane: nothing within LANE_CLEAR of a lane point
hz, X, Y, own = window()
lane = (60.0, 450.0)
rep = sb.bank(hz, X, Y, own, SEA, S, lanes=[lane])
near = np.hypot(X - lane[0], Y - lane[1]) <= sb.LANE_CLEAR
check('no bank within LANE_CLEAR of a ship lane', np.all(hz[near & ~own] == 25.0), f"{int((near & ~own).sum())} cells near the lane")

# 4. deep water is not filled
hz, X, Y, own = window(floor=SEA - sb.DEEP_MAX - 5.0)
before = hz.copy()
rep = sb.bank(hz, X, Y, own, SEA, S)
check('deep water (floor > DEEP_MAX under the sea) untouched', np.array_equal(hz[~own], before[~own]), str(rep))

# 5. a low edge (a shore already) gets no bank
hz, X, Y, own = window(edge=SEA + 5.0)
before = hz.copy()
rep = sb.bank(hz, X, Y, own, SEA, S)
check('a low edge builds nothing', np.array_equal(hz, before), str(rep))

# 5b. an own rim on land (no water next to it) builds nothing, even with the sea in reach beyond that land
hz, X, Y, own = window()
hz[(X >= 0) & (X < 40)] = SEA + 2.0                      # a 40 m strip of low land between the own edge and the sea
before = hz.copy()
rep = sb.bank(hz, X, Y, own, SEA, S)
check('an own edge on land banks nothing', np.array_equal(hz, before), str(rep))

# 5c. the own ground is the source wherever it meets the water (mkS, 15-11: the face was at the campaign coast, past the own disc)
hz, X, Y, own = window()
own2 = own | ((X >= 0) & (X < 60))                         # own ground reaching 60 m into the window, at the edge height
hz[own2] = 100.0
rep = sb.bank(hz, X, Y, own2, SEA, S)
check('the bank starts at the water edge of the own ground', hz[60, 32] > SEA and abs(float(hz[60, 32]) - (100.0 - S * 5.0)) < 0.6,
      f"x {X[60, 32]:.0f} m: {float(hz[60, 32]):.1f} m; {rep}")

# 6. off (slope 0) changes nothing
hz, X, Y, own = window()
before = hz.copy()
sb.bank(hz, X, Y, own, SEA, 0.0)
check('slope 0 = off', np.array_equal(hz, before))

print('ALL PASS' if ok else 'FAILED')
sys.exit(0 if ok else 1)
