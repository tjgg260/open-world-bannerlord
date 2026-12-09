"""road_shot_gate.py on a synthetic built ground: a straight east-west road, a settlement, cameras in both pairs-file and
plain forms.    python road_shot_gate_test.py"""
import os
import sys
import tempfile

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import road_shot_gate as rg  # noqa: E402

ok = True


def check(name, cond, detail=''):
    global ok
    ok &= bool(cond)
    print(f'{"PASS" if cond else "FAIL"}  {name}' + (f': {detail}' if detail else ''))


class Fake:
    """A road 2 m wide along y = 500 (scene metres), coverage 1 on it, 0 elsewhere; a footpath 1.6 m wide along x = 800."""

    def road(self, x, y):
        return 1.0 if abs(y - 500.0) <= 1.0 or abs(x - 800.0) <= 0.8 else 0.0

    def flora(self, x, y):
        return {'meadow_grass': 0.0 if self.road(x, y) else 0.9}


F = Fake()
check('looking along the road (yaw 90, east): coverage 1', rg.coverage_along(F.road, 100.0, 500.0, 90.0) > 0.99)
check('looking across it (yaw 0): coverage near 0', rg.coverage_along(F.road, 100.0, 500.0, 0.0) < 0.05)
check('looking along a 1.6 m footpath (yaw 0): the lateral band stays on it', rg.coverage_along(F.road, 800.0, 100.0, 0.0) > 0.99)
by, bc = rg.best_yaw(F.road, 100.0, 500.0)
check('best yaw from a camera on the road facing across it: east or west', bc > 0.99 and by in (90.0, 270.0), f'{by} {bc}')
S = [('village_x', 600.0, 520.0, 100.0)]
check('in a settlement window (within its radius + BLEND)', rg.in_settlement(S, 600.0, 500.0)[0] == 'village_x')
check('outside it', rg.in_settlement(S, 600.0 + 100.0 + rg.BLEND + 5.0, 520.0) is None)
frame = (1000.0, 2000.0)
cams = [('good', 1100.0, 2500.0, 90.0), ('across', 1100.0, 2500.0, 0.0), ('in_village', 1600.0, 2500.0, 90.0)]
lines = []
bad = rg.gate(F, S, cams, frame, log=lines.append)
check('gate: the camera along the road passes, the one across fails, the one in the village fails',
      bad == ['across', 'in_village'], f'{bad}')
check('gate: a failing camera names the yaw with the most road ahead', 'the most road ahead is at yaw' in lines[1], lines[1])
check('gate: the settlement camera says why', "village_x's window" in lines[2], lines[2])
bad = rg.gate(F, S, cams[2:], frame, allow_settlement=True, log=lines.append)
check('gate --allow-settlement: the village camera along the road passes', bad == [])
with tempfile.TemporaryDirectory() as td:
    p = os.path.join(td, 'cams.txt')
    open(p, 'w', encoding='utf-8').write('# x\nd067b_road 15324.8 20959.2 225.0\nSHOTS hero@w:a:12:daily\n'
                                         'RUNFILES_PAIRS hero@w`ta_spot`t15617.2`t20861.6`tg+1.7`t311.3`t-3`t45`nhero@w`tb_spot`t1`t2`tg+1.7`t90`t-3`t45\n')
    c = rg.read_cams(p)
    check('read_cams: plain lines and a pairs file\'s RUNFILES_PAIRS line',
          c == [('d067b_road', 15324.8, 20959.2, 225.0), ('a_spot', 15617.2, 20861.6, 311.3), ('b_spot', 1.0, 2.0, 90.0)], f'{c}')
with tempfile.TemporaryDirectory() as td:
    # --two-lines: a track's wheel lines are decals (road_decals.rut_rows on a track running north at scene x = 100 from y = 450)
    import road_decals as rdc
    p = os.path.join(td, 'road_ruts_x.tsv')
    rdc.write_ruts(p, rdc.rut_rows([{'pts': [(100.0, 450.0), (100.0, 560.0)], 'tier': 3, 'flags': ['track']}]), log=lambda s: None)
    R = rg.Ruts(p)
    check('two lines: along the track nearly every step has a wheel line', R.along(100.0, 450.0, 0.0) > 0.95, f'{R.along(100.0, 450.0, 0.0):.2f}')
    check('two lines: both lines cross the view line\'s reach', R.lines_at(100.0, 480.0, 1.0, 0.0) >= 2)
    check('two lines: looking across the track, almost none', R.along(100.0, 480.0, 90.0) < 0.15, f'{R.along(100.0, 480.0, 90.0):.2f}')
    lines = []
    cams2 = [('trk', 1100.0, 2450.0, 0.0), ('trk_across', 1100.0, 2480.0, 90.0)]
    bad = rg.gate(F, [], cams2, frame, log=lines.append, min_cover=0.7, two_lines={'trk', 'trk_across'}, ruts=R)
    check('gate --two-lines: along the wheel lines passes, across fails; the paint is a note', bad == ['trk_across'] and 'its light paint' in lines[0],
          f'{bad} {lines[0]}')
    bad = rg.gate(F, [], cams2[:1], frame, log=lines.append, two_lines={'trk'}, ruts=None)
    check('gate --two-lines without a ruts table: fails, says so', bad == ['trk'] and 'no --ruts table' in lines[-1])
print('ALL PASS' if ok else 'FAILED')
sys.exit(0 if ok else 1)
