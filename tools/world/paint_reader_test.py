"""inspector/paint.Paint's texture coverage (node()['T']) against the raw WGHT block (ground_layers._node_weights) on an installed
palette world, so a reader that sees only part of the paint can't mislead a diagnosis again (S5 12-03: three conclusions rested on
node()['V'], which is FLORA placement visibility -- it treats the side-mask slots as flora and showed no ground on 55 % of a palette
node; the texture coverage is node()['T']).
Skipped when no installed palette world is found.
    python paint_reader_test.py [scene]
"""
import glob
import os
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, 'inspector'))
FAIL = []


def check(ok, what):
    print(('PASS ' if ok else 'FAIL ') + what)
    if not ok:
        FAIL.append(what)


HY = r'C:/Program Files (x86)/Steam/steamapps/common/Mount & Blade II Bannerlord/Modules/CalradiaWorldEngineHybrid'
if len(sys.argv) > 1:
    SC = sys.argv[1]
else:
    cands = sorted(glob.glob(os.path.join(HY, 'terrain_palettes_cwe_naval_rm89*.txt')), key=os.path.getmtime)
    SC = os.path.basename(cands[-1])[len('terrain_palettes_'):-4] if cands else None
if not SC or not os.path.isdir(os.path.join(HY, 'SceneObj', SC)):
    print('SKIP: no installed palette world')
    sys.exit(0)
import ground_layers as gl  # noqa: E402
import paint  # noqa: E402

P = paint.Paint(HY, SC)
nx_, ny_ = (2, 3) if (2, 3) in P.pal else (sorted(P.pal)[0] if P.pal else (None, None))
check(nx_ is not None, f'{SC}: a palette node to test ({nx_},{ny_})')
d = P.node(nx_, ny_)
T = np.asarray(d['T'], np.float64)
raw = gl._node_weights(P.w['d']['chunks']['WGHT']['nodes'][P.w['index'](nx_, ny_)])
cover = float((T.sum(0) > 0).mean())
check(cover > 0.999, f'T covers the node\'s ground ({cover:.1%} of the texels; V, the flora visibility, would not)')
bad = []
for k, w in raw.items():
    w = np.asarray(w, np.float64) / 255.0
    if k >= len(T) or w.mean() < 0.01 or T[k].std() == 0 or w.std() == 0:
        continue
    c = float(np.corrcoef(T[k].ravel(), w.ravel())[0, 1])
    if c < 0.3:
        bad.append(f'slot {k} r {c:+.2f}')
check(not bad, 'every slot with weight: T follows the raw weights (r >= 0.3; lower slots are hidden by the layers composited over them)'
      + (f'; not: {", ".join(bad)}' if bad else ''))
Vc = float((np.asarray(d['V'], np.float64).sum(0) > 0).mean())
check(Vc < cover, f'the same coverage check tells V (flora visibility, {Vc:.1%}) from T: it would catch a partial reader')
check(T.sum(0).max() <= 1.0 + 1e-3, f'T is a share (at most 1 a texel: {T.sum(0).max():.3f})')
print('paint_reader_test:', 'FAIL ' + str(len(FAIL)) if FAIL else 'all pass')
sys.exit(1 if FAIL else 0)
