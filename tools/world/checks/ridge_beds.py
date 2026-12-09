"""Oddity check: the river plan's ridge passes against the built world -- is each navigable cut open to the sea or left as a sill?

  python -I ridge_beds.py <module dir> <scene> <build log> [--sea 26.9]

The ridge passes come from the build log's "  ridge line {line} ({x},{y}) cut {c} m: ..." rows (--river-nav-cut builds) or, before
that, from the "river plan: --river-ridge-pass ...: line L (x,y) C m over N m" list. Per ridge: the lowest FINE ground within 60 m;
open when under sea - 2 m. Verdict: "ridge passes: N closed of M"; exit 1 if any closed that the log doesn't name as held by a
settlement (build 70: 1 of 16 closed, line 36 by village_A6_2's lock, as decided)."""
import os
import re
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from fine_util import FineHeights, sea_level  # noqa: E402

R_OPEN = 60.0


def ridges_from_log(log_path):
    txt = open(log_path, encoding='utf-8', errors='ignore').read()
    rows = re.findall(r'  ridge line (\d+) \((\d+),(\d+)\) cut ([\d.]+) m: built bed [-\d.]+ m \((?:open|CLOSED)\); held within 150 m: (\d+) settlement', txt)
    if rows:
        return [(int(l), float(x), float(y), float(c), int(s)) for l, x, y, c, s in rows]
    m = re.search(r'river plan: --river-ridge-pass [^\n]*', txt)
    return [(int(l), float(x), float(y), float(c), 0) for l, x, y, c in re.findall(r'line (\d+) \((\d+),(\d+)\) ([\d.]+) m over', m.group(0))] if m else []


def run(M, scene, log_path, sea=None, out=print):
    sea = sea_level(M, scene) if sea is None else sea
    fh = FineHeights(M, scene)
    rows = ridges_from_log(log_path)
    closed, bad = [], []
    for line, x, y, cut, held_s in rows:
        xs, ys = np.meshgrid(np.arange(x - R_OPEN, x + R_OPEN + 1, 3.0), np.arange(y - R_OPEN, y + R_OPEN + 1, 3.0))
        f = fh.at(xs, ys)
        inside = np.hypot(xs - x, ys - y) <= R_OPEN
        lo = float(np.nanmin(f[inside])) if np.isfinite(f[inside]).any() else float('nan')
        ok = lo < sea - 2.0
        out(f'  ridge line {line} ({x:.0f},{y:.0f}) cut {cut:.1f} m: lowest fine ground within {R_OPEN:.0f} m {lo:.1f} m -> '
            f'{"open" if ok else "CLOSED"}' + (f' (held by {held_s} settlement-lock vertices)' if not ok and held_s else ''))
        if not ok:
            closed.append(line)
            if not held_s:
                bad.append(line)
    out(f'ridge passes: {len(closed)} closed of {len(rows)} ({len(bad)} not held by a settlement)')
    return len(bad)


if __name__ == '__main__':
    a = sys.argv[1:]
    sea_ = float(a[a.index('--sea') + 1]) if '--sea' in a else None
    sys.exit(1 if run(a[0], a[1], a[2], sea_) else 0)
