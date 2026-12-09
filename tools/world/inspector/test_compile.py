"""Every inspector module and the builder's plan-side modules compile (R-132, 2026-11-29: a syntax error in wi.py's cmd_kit passed every
other test, none of which imports it at the top, and cost a no-game slot's whole inspector half). python -I test_compile.py -> ALL PASS."""
import glob
import os

import sys

HERE = os.path.dirname(os.path.abspath(__file__))
WORLD = os.path.dirname(HERE)
files = sorted(glob.glob(os.path.join(HERE, '*.py'))) + [os.path.join(WORLD, f) for f in (
    'build_native_scene.py', 'preview_build.py', 'flora_cells.py', 'road_kit.py', 'road_kit_check.py', 'land_growth_build.py',
    'hedge_kit.py', 'bank_kit.py', 'bake_entities.py')]
bad = []
for f in files:
    try:
        compile(open(f, encoding="utf-8").read(), f, "exec")
    except SyntaxError as e:
        bad.append(f"{os.path.basename(f)}:{e.lineno}: {e.msg}")
for b in bad:
    print('FAIL', b)
print(f'{len(files)} files compiled; ' + ('ALL PASS' if not bad else f'{len(bad)} FAIL'))
sys.exit(1 if bad else 0)
