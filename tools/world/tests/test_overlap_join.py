"""D134 (2026-11-30): --river-overlap-join. Step C (water_surface.shape_ground) shapes each vertex by its nearest channel, after
the bank rule: a higher channel whose own cross-section reaches into a lower channel's half width lost its bank to that
channel's bed, and its ribbon's side stood over it (vc11: line 7 k53-56, W 58.1, beside line 23 at 52.9, 34 m apart; its west
side 6-8 m over line 23's bed). With the rule the bank rule brings it down to the lower water where they first meet, before
step C: one pass, no ratchet, no ribbon side left open. No game, no build.
    python -I tools/world/tests/test_overlap_join.py"""
import os
import sys
import unittest

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..'))
import water_slopes as ws  # noqa: E402
import water_surface as wsf  # noqa: E402

SP = 6.25
QUIET = dict(log=lambda *_: None)


def cw(wb, nav, wbt=None):
    return float(wb)          # (the test's 'w' is the channel width itself)


def line(lid, y, W, w, x0=50.0, x1=750.0, n=57):
    pts = np.stack([np.linspace(x0, x1, n), np.full(n, y)], 1)
    return dict(id=lid, down=-1, pts=pts, w=np.full(n, float(w)), nav=np.zeros(n, bool), W=np.full(n, W, np.float32),
                slope=np.ones(n, bool), bed=np.full(n, W - 3.5, np.float32), kind='stream', sea=False)


def world(gap=34.0, lo_w=52.0):
    """Ground at 60 m; the high channel (W 58, 45 m wide) along y 300; the low one (40 m wide) along y 300 + gap for x 250-550."""
    H = np.full((128, 128), 60.0, np.float32)
    return H, [line(0, 300.0, 58.0, 45.0), line(1, 300.0 + gap, lo_w, 40.0, x0=250.0, x1=550.0, n=25)]


def build(on, gap=34.0, lo_w=52.0):
    ws.OVERLAP_JOIN[0] = on
    try:
        H, L = world(gap, lo_w)
        r = ws.bank_fix(L, H, SP, (0.0, 0.0), cw, **QUIET)
        wsf.shape_ground(L, H, SP, (0.0, 0.0), cw, **QUIET)
        secs = ws.sections(L, H, SP, (0.0, 0.0), cw)
        return r, L, [s for s in secs if s['line'] == 0]
    finally:
        ws.OVERLAP_JOIN[0] = False


def open_sides(secs, x0=-1e9, x1=1e9):
    return sum(1 for s in secs if s['miss'] & 3 and x0 <= s['x'] <= x1)


OVERLAP = (240.0, 560.0)    # (where the two channels lie side by side; the meeting point's fall top, or a held run's cut end, stands
                            # at its upstream edge: a fall into the lower water, which the field marks as a step)


class OverlapJoin(unittest.TestCase):
    def test_off_the_high_side_stands_open(self):
        r, L, secs = build(False)
        self.assertGreater(open_sides(secs), 0, 'the defect: step C cut the high channel\'s bank, its ribbon side stands open')

    def test_on_it_comes_down_where_they_meet(self):
        r, L, secs = build(True)
        self.assertEqual(open_sides(secs, *OVERLAP), 0)
        self.assertLessEqual(open_sides(secs), 1)                    # (at most the fall's top where they meet)
        self.assertLess(open_sides(secs), open_sides(build(False)[2]))
        self.assertGreater(r['joined'], 0)
        W = np.asarray(L[0]['W'])
        x = L[0]['pts'][:, 0]
        self.assertTrue(np.all(W[x < 200.0] >= 58.0 - 1e-3))       # upstream of the meeting: its own level, untouched
        self.assertTrue(np.all(W[x >= 250.0] <= 52.0 + 1e-3))      # from where they meet: the lower water's level, no lower
        self.assertGreaterEqual(float(W.min()), 52.0 - 1e-3)       # no ratchet
        self.assertTrue(len(secs) > 0)

    def test_channels_apart_are_untouched(self):
        r, L, secs = build(True, gap=60.0)                          # 60 m apart: half widths 22.5 + 20 do not meet
        self.assertEqual(r['joined'], 0)
        self.assertTrue(np.all(np.asarray(L[0]['W']) >= 58.0 - 1e-3))

    def test_a_drop_past_bank_cut_is_held(self):
        r, L, secs = build(True, lo_w=45.0)                          # 13 m under: past BANK_CUT, no ribbon where they overlap
        self.assertTrue(any(h[3] == 'overlap' for h in r['held']))
        self.assertEqual(sum(1 for s in secs if OVERLAP[0] + 15 <= s['x'] <= OVERLAP[1] - 15), 0)   # no ribbon beside the lower one
        self.assertLessEqual(open_sides(secs), 2)                    # (the two cut ends, listed as held)


if __name__ == '__main__':
    unittest.main(verbosity=2)
