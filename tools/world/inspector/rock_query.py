"""A read-only query over a world's inspector tables (R-132, for the asset lane's R-127 rock groups): rock-like pieces that may look
dropped: taller than --min-h m, on ground flatter than --max-slope degrees, more than --out-m m outside every settlement's disc.

  python -I rock_query.py <module> <world> --out DIR [--flora] [--cam x,y,yaw[,vfov]] [--match REGEX] [--exclude REGEX] [--min-h 2] [--max-slope 8] [--out-m 60]

Writes DIR/rocks_<world>.tsv (name, mesh, x, y, z, height, base_vs_ground: the lowest vertex against the fine ground under the
pivot, negative = sunk; ground slope; distance outside the nearest settlement's disc; source: stream pack / tile pack / scene.xscene
/ flora record / own model; key), DIR/rocks_<world>_counts.tsv (by name and by source), and with --cam the ones in that camera's
view within 400 m, nearest first (DIR/rocks_<world>_cam.tsv). Needs the world's kit tables (wi.py kit) in cwe_inspect\\worlds.
Memory: about 0.5 GB, 1.5 GB with --flora; run it in a no-game slot."""
import math
import os
import re
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
NL, TAB = chr(10), chr(9)


def source(row):
    src = row[1]
    if src.startswith('flora:'):
        return 'flora record'
    if src == 'scene.xscene':
        return 'scene.xscene'
    if src == 'custom_assets':
        return 'own model'
    if src.startswith('tile_'):
        return 'tile pack'
    return 'stream pack'


def main():
    import argparse
    import grounds
    import kit
    import wi
    from rules import is_copy
    ap = argparse.ArgumentParser()
    ap.add_argument('module'); ap.add_argument('world')
    ap.add_argument('--out', required=True)
    ap.add_argument('--flora', action='store_true')
    ap.add_argument('--cam', default=None)
    ap.add_argument('--match', default=r'rock|boulder|stone|cliff')
    ap.add_argument('--exclude', default=r'bridge|wall|house|tower|ruin|castle|gate|stair|well|statue|shrine|cross')
    ap.add_argument('--min-h', type=float, default=2.0)
    ap.add_argument('--max-slope', type=float, default=8.0)
    ap.add_argument('--out-m', type=float, default=60.0)
    a = ap.parse_args()
    rx = re.compile(a.match, re.I)
    W = wi.Loaded(a.world, flora=a.flora)
    lib = kit.Library()
    G = grounds.fine(a.module, a.world)
    discs = []
    for l in open(os.path.join(a.module, f'native_settlements_{a.world}.tsv'), encoding='utf-8'):
        f = l.rstrip(NL).split(TAB)
        try:
            discs.append((f[0], float(f[2]), float(f[3]), float(f[6])))
        except (ValueError, IndexError):
            pass
    D = np.array([d[1:] for d in discs])
    cache = {}
    rows = []
    for k in range(len(W.rows)):
        row = W.rows[k]
        if row[1].startswith(('farshell:', 'siege:')) or row[4] == 'scene:cwe_far':
            continue
        sid = int(W.shape[k])
        meta = W.shapes[sid][0]
        if not (rx.search(row[5]) or rx.search(meta)) or re.search(a.exclude, row[5] + ' ' + meta, re.I):
            continue
        if sid not in cache:
            ms = W.shapes[sid][1]
            T = lib.shape(meta, list(ms) if ms else None, coarse=True).reshape(-1, 3)
            cache[sid] = T[::max(1, len(T) // 200)] if len(T) else None
        V = cache[sid]
        if V is None:
            continue
        Vw = V @ W.M[k][:, :3].T + W.M[k][:, 3]
        h = float(Vw[:, 2].max() - Vw[:, 2].min())
        if h < a.min_h:
            continue
        x, y = float(W.M[k][0, 3]), float(W.M[k][1, 3])
        out_d = float(np.min(np.hypot(D[:, 0] - x, D[:, 1] - y) - D[:, 2])) if len(D) else math.inf
        if out_d < a.out_m:
            continue
        ang = np.linspace(0, 2 * math.pi, 9)[:-1]
        g = G.at(np.concatenate([[x], x + 3 * np.cos(ang)]), np.concatenate([[y], y + 3 * np.sin(ang)]))
        if np.isnan(g).any():
            continue
        slope = float(np.degrees(np.arctan(np.mean(np.abs(g[1:] - g[0]) / 3.0))))
        if slope > a.max_slope:
            continue
        rows.append((row[5], meta, x, y, float(W.M[k][2, 3]), h, float(Vw[:, 2].min() - g[0]), slope, out_d, source(row), row[2]))
    os.makedirs(a.out, exist_ok=True)
    p = os.path.join(a.out, f'rocks_{a.world}.tsv')
    with open(p, 'w', encoding='utf-8', newline='') as f:
        f.write('name\tmesh\tx\ty\tz\theight_m\tbase_vs_ground_m\tslope_deg\toutside_settlement_m\tsource\tkey' + NL)
        for r in sorted(rows, key=lambda r: -r[5]):
            f.write(TAB.join([r[0], r[1]] + [f'{v:.2f}' for v in r[2:9]] + [r[9], r[10]]) + NL)
    by_name, by_src = {}, {}
    for r in rows:
        by_name[r[0]] = by_name.get(r[0], 0) + 1
        by_src[r[9]] = by_src.get(r[9], 0) + 1
    with open(os.path.join(a.out, f'rocks_{a.world}_counts.tsv'), 'w', encoding='utf-8', newline='') as f:
        f.write('by\tkey\tcount' + NL)
        for k_, v in sorted(by_src.items(), key=lambda kv: -kv[1]):
            f.write(f'source\t{k_}\t{v}' + NL)
        for k_, v in sorted(by_name.items(), key=lambda kv: -kv[1]):
            f.write(f'name\t{k_}\t{v}' + NL)
    print(f'{len(rows)} rock-like pieces over {a.min_h:g} m on ground under {a.max_slope:g} deg, {a.out_m:g} m or more outside settlements -> {p}')
    print('by source: ' + ', '.join(f'{k_} {v}' for k_, v in sorted(by_src.items(), key=lambda kv: -kv[1])))
    if a.cam:
        c = [float(v) for v in a.cam.split(',')]
        cx, cy, yaw = c[0], c[1], c[2]
        half = (c[3] if len(c) > 3 else 45.0) * 1.6 / 2           # (16:10: the horizontal half-angle from the vertical fov)
        seen = []
        for r in rows:
            dx, dy = r[2] - cx, r[3] - cy
            d = math.hypot(dx, dy)
            b = math.degrees(math.atan2(dx, dy)) % 360
            off = (b - yaw + 180) % 360 - 180
            if d <= 400 and abs(off) <= half:
                seen.append((d, off, r))
        with open(os.path.join(a.out, f'rocks_{a.world}_cam.tsv'), 'w', encoding='utf-8', newline='') as f:
            f.write('distance_m\tbearing_off_deg\tname\tx\ty\theight_m\tbase_vs_ground_m\tsource\tkey' + NL)
            for d, off, r in sorted(seen):
                f.write(f'{d:.0f}\t{off:.0f}\t{r[0]}\t{r[2]:.1f}\t{r[3]:.1f}\t{r[5]:.1f}\t{r[6]:.2f}\t{r[9]}\t{r[10]}' + NL)
        print(f'in the camera\'s view within 400 m: {len(seen)}' + (f'; nearest {seen and sorted(seen)[0][2][0]}' if seen else ''))


if __name__ == '__main__':
    main()
