"""Pop-in screen diff for a tour: sharp, compact changes between frames taken a little apart (look_qa POPIN.md section 3b).

    python -I tools/popin_screen_diff.py <t.png> <t+0.5s.png> <t+2s.png> [--json out.json]
        [--thresh 24] [--min-area 200] [--max-span 0.25] [--strong 50] [--hud-x 0.8] [--hud-y 0.82]

The camera is the same in the three frames, the clouds are frozen (sky_own_cloud_speed=0.00001 for the pairs), and the HUD
is masked (x >= hud-x and y >= hud-y, the same mask as the dark-ground measurement). Two consecutive differences are taken,
t -> t+0.5 and t+0.5 -> t+2, and each is searched for POP candidates: a blob of changed pixels that is

  * compact: its box is at most max-span of the frame's width on each side,
  * large enough: at least min-area pixels,
  * strong: its mean change is at least strong grey levels (a building that appears is a big, sharp change; a fade is spread
    over the frames and a grass sway is many tiny blobs).

A fade in progress looks like a pop to two frames (a half-faded building is a compact, strong change), so this script only
PROPOSES candidates: the spawner log (PopLog, pop_gate_log=1) knows whether a change faded, and the gate fails on a candidate
only when the log has no faded event for it. The diff is the check for what the log cannot see (stand-ins, flora, a whole town).

Exit 0 when no pop candidate is found, 1 when one or more is, 2 on bad input. The defaults are NOT calibrated yet: the
calibration set (D010 far-view stand-in, the grass edge, a no-change pair) needs a tour run, see POPIN.md section 3b.
"""
import json
import sys
from pathlib import Path

import numpy as np
from PIL import Image

DEFAULTS = {"thresh": 24, "min_area": 200, "max_span": 0.25, "strong": 50.0, "hud_x": 0.8, "hud_y": 0.82}


def luma(path):
    """Rec. 601 luma as float32, one value per pixel (0-255)."""
    rgb = np.asarray(Image.open(path).convert("RGB"), dtype=np.float32)
    return rgb[..., 0] * 0.299 + rgb[..., 1] * 0.587 + rgb[..., 2] * 0.114


def hud_mask(shape, hud_x, hud_y):
    """True where a pixel is in the picture (not the HUD corner)."""
    h, w = shape
    keep = np.ones(shape, dtype=bool)
    keep[int(h * hud_y):, int(w * hud_x):] = False
    return keep


def label_runs(mask):
    """4-connected components of a boolean mask, by horizontal runs merged between rows.

    Returns a list of components, each a list of (row, x0, x1) runs (x1 exclusive). Works with no scipy and is quick for sparse
    masks; a dense mask (a whole field of grass moving) gives many runs and is slow but correct.
    """
    runs = []
    rows = []
    for y in range(mask.shape[0]):
        line = mask[y]
        if not line.any():
            rows.append([])
            continue
        d = np.diff(np.concatenate(([0], line.view(np.int8), [0])))
        starts = np.flatnonzero(d == 1)
        ends = np.flatnonzero(d == -1)
        ids = []
        for s, e in zip(starts, ends):
            runs.append((y, int(s), int(e)))
            ids.append(len(runs) - 1)
        rows.append(ids)
    parent = list(range(len(runs)))

    def find(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i

    for y in range(1, mask.shape[0]):
        above, below = rows[y - 1], rows[y]
        i = j = 0
        while i < len(above) and j < len(below):
            a, b = runs[above[i]], runs[below[j]]
            if a[1] < b[2] and b[1] < a[2]:
                ra, rb = find(above[i]), find(below[j])
                if ra != rb:
                    parent[rb] = ra
            if a[2] <= b[2]:
                i += 1
            else:
                j += 1
    groups = {}
    for k, run in enumerate(runs):
        groups.setdefault(find(k), []).append(run)
    return list(groups.values())


def blobs_of(diff, keep, thresh, min_area, max_span, strong):
    """Blobs of changed pixels, each with its box, area, mean change and whether it is a POP candidate."""
    changed = (diff > thresh) & keep
    h, w = diff.shape
    out = []
    for comp in label_runs(changed):
        area = sum(e - s for _, s, e in comp)
        ys = [r[0] for r in comp]
        x0 = min(r[1] for r in comp)
        x1 = max(r[2] for r in comp)
        y0, y1 = min(ys), max(ys) + 1
        total = sum(float(diff[y, s:e].sum()) for y, s, e in comp)
        mean = total / area
        span = max(x1 - x0, y1 - y0) / float(w)
        pop = area >= min_area and span <= max_span and mean >= strong
        out.append({"box": [x0, y0, x1, y1], "area": area, "mean": round(mean, 1), "span": round(span, 3), "pop": pop})
    out.sort(key=lambda b: -b["area"])
    return out


def diff_pair(a_path, b_path, opts):
    a, b = luma(a_path), luma(b_path)
    if a.shape != b.shape:
        raise ValueError(f"frames differ in size: {a_path} {a.shape} vs {b_path} {b.shape}")
    keep = hud_mask(a.shape, opts["hud_x"], opts["hud_y"])
    diff = np.abs(a - b)
    blobs = blobs_of(diff, keep, opts["thresh"], opts["min_area"], opts["max_span"], opts["strong"])
    changed_frac = float(((diff > opts["thresh"]) & keep).sum()) / float(keep.sum())
    return {"changed_frac": round(changed_frac, 5), "blobs": blobs, "pops": sum(1 for b in blobs if b["pop"])}


def parse(argv):
    opts = dict(DEFAULTS)
    files, json_out = [], None
    it = iter(argv)
    for a in it:
        if a == "--json":
            json_out = next(it)
        elif a.startswith("--"):
            key = a[2:].replace("-", "_")
            if key not in opts:
                raise SystemExit(f"unknown option {a}")
            opts[key] = type(DEFAULTS[key])(next(it))
        else:
            files.append(a)
    return files, json_out, opts


def main(argv):
    files, json_out, opts = parse(argv)
    if len(files) != 3:
        print(__doc__.strip().splitlines()[2])
        return 2
    t, t05, t2 = (Path(f) for f in files)
    for f in (t, t05, t2):
        if not f.is_file():
            print(f"no such frame: {f}")
            return 2
    try:
        pairs = {
            "t_to_t05": diff_pair(t, t05, opts),
            "t05_to_t2": diff_pair(t05, t2, opts),
        }
    except ValueError as e:
        print(str(e))
        return 2
    pops = sum(p["pops"] for p in pairs.values())
    report = {"frames": [str(t), str(t05), str(t2)], "options": opts, "pairs": pairs, "pops": pops,
              "verdict": "FAIL" if pops else "PASS", "calibrated": False}
    for name, p in pairs.items():
        print(f"{name}: changed {p['changed_frac'] * 100:.3f}% of the picture, {len(p['blobs'])} blob(s), {p['pops']} pop candidate(s)")
        for b in p["blobs"][:5]:
            tag = "POP " if b["pop"] else "    "
            print(f"  {tag}box {b['box']} area {b['area']} mean {b['mean']} span {b['span']}")
    print(f"verdict {report['verdict']} (uncalibrated defaults; see POPIN.md 3b)")
    if json_out:
        Path(json_out).write_text(json.dumps(report, indent=2), encoding="utf-8")
    return 1 if pops else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
