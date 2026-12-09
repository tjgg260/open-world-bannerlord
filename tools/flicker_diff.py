"""Flicker spikes in a series of screenshots (the dn:flick test, DayNightTest.Flick; S2 flicker lane, 2026-10-24).

    python tools/flicker_diff.py <screens dir> [prefix=flick_] [--crop 0.2,0.2,0.8,0.8]

Groups the shots by pass (flick_<pass>_<nn>.png), computes the mean absolute difference between consecutive shots in
the crop (fractions of width/height; the centre of the view, where the wall is), and reports per pass: the median
diff (the slow change of pieces streaming in), the spikes (a shot that differs from BOTH its neighbours by more than
3x the median + 2 grey levels: a building missing in one frame and back the next), and the biggest diffs. A pass with
spikes only under 'fade' names the fade; spikes in every pass point at first-time loads or culling. Exit code 0.
"""
import sys
from pathlib import Path

import numpy as np
from PIL import Image


def main():
    args = [a for a in sys.argv[1:] if not a.startswith("--")]
    screens = Path(args[0] if args else ".")
    prefix = args[1] if len(args) > 1 else "flick_"
    crop = (0.2, 0.2, 0.8, 0.8)
    for a in sys.argv[1:]:
        if a.startswith("--crop"):
            crop = tuple(float(x) for x in a.split("=", 1)[1].split(","))
    files = sorted(screens.glob(prefix + "*.png"))
    passes = {}
    for f in files:
        stem = f.stem[len(prefix):]
        name, _, idx = stem.rpartition("_")
        if not idx.isdigit():
            continue
        passes.setdefault(name, []).append((int(idx), f))
    if not passes:
        print(f"no {prefix}*.png under {screens}")
        return
    for name, shots in passes.items():
        shots.sort()
        grey = []
        for _, f in shots:
            im = Image.open(f).convert("L")
            w, h = im.size
            box = (int(crop[0] * w), int(crop[1] * h), int(crop[2] * w), int(crop[3] * h))
            grey.append(np.asarray(im.crop(box), dtype=np.float32))
        diffs = [float(np.abs(grey[i] - grey[i - 1]).mean()) for i in range(1, len(grey))]
        if not diffs:
            print(f"[{name}] {len(shots)} shots, nothing to compare")
            continue
        med = float(np.median(diffs))
        thresh = 3.0 * med + 2.0
        spikes = []
        for i in range(1, len(diffs)):
            # shot i differs from shot i-1 (diffs[i-1]) and from shot i+1 (diffs[i]) by more than the threshold
            if diffs[i - 1] > thresh and diffs[i] > thresh:
                spikes.append((shots[i][0], diffs[i - 1], diffs[i]))
        top = sorted(range(len(diffs)), key=lambda k: -diffs[k])[:5]
        print(f"[{name}] {len(shots)} shots, median diff {med:.2f}, threshold {thresh:.2f}, spikes {len(spikes)}"
              + (": " + ", ".join(f"shot {s:02d} ({a:.1f}/{b:.1f})" for s, a, b in spikes) if spikes else ""))
        print("    biggest diffs: " + ", ".join(f"{shots[k][0]:02d}->{shots[k + 1][0]:02d} {diffs[k]:.1f}" for k in top))


if __name__ == "__main__":
    main()
