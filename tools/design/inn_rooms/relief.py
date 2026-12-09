"""Each valley inn / lp_alehouse_4: its house box in the world, z0 as CustomAssets sets it (lowest ground at the footprint corners and the
origin), and the ground's rise inside the house over z0 (bilinear on the build's 12.7 m height grid: an estimate)."""
import json, math, sys
import numpy as np
mod, assets, heights = sys.argv[1], sys.argv[2], sys.argv[3]
z = np.load(heights); H = z['H']; sp = float(z['sp'])
def ground(x, y):
    i, j = y / sp, x / sp          # rows y, cols x (checked below against the sites' z)
    i0, j0 = int(math.floor(i)), int(math.floor(j)); fi, fj = i - i0, j - j0
    h = H[i0:i0 + 2, j0:j0 + 2]
    return float(h[0, 0] * (1 - fi) * (1 - fj) + h[0, 1] * (1 - fi) * fj + h[1, 0] * fi * (1 - fj) + h[1, 1] * fi * fj)
HOUSE = {'cwe_inn_vlandia': (-8.0, 0.0, 8.0, 9.0, 6.4, 2), 'cwe_inn_battania': (-11.0, -4.0, 11.0, 4.0, 3.0, 1),
         'cwe_inn_empire': (-10.0, 6.0, 10.0, 13.0, 6.0, 2), 'cwe_alehouse_vlandia': (-4.1, -3.1, 4.1, 3.1, 3.2, 1)}
sites = {}
for line in open(mod + '/wilderness_sites_cwe_naval_rm89vc6.tsv', encoding='utf-8'):
    if line.startswith('#'): continue
    f = line.rstrip('\n').split('\t'); sites[(round(float(f[4]), 1), round(float(f[5]), 1))] = (f[0], f[3], float(f[6]))
for line in open(mod + '/custom_assets_cwe_naval_rm89vc6.tsv', encoding='utf-8'):
    f = line.rstrip('\n').split('\t')
    if f[0] not in HOUSE: continue
    x, y, yaw = float(f[1]), float(f[2]), math.radians(float(f[4]))
    sid = next((v for k, v in sites.items() if abs(k[0] - x) < 1 and abs(k[1] - y) < 1), None)
    if sid is None or not (sid[0].startswith('lp_inn') or sid[0] == 'lp_alehouse_4'): continue
    a = json.load(open(assets + '/' + f[0] + '.json'))
    c, s = math.cos(yaw), math.sin(yaw)
    W = lambda u, v: (x + c * u - s * v, y + s * u + c * v)
    z0 = min([ground(*W(u, v)) for u, v in a['footprint']] + [ground(x, y)])
    x0, y0, x1, y1, wall, storeys = HOUSE[f[0]]
    g = [ground(*W(u, v)) for u in np.arange(x0 + 0.3, x1 - 0.29, 0.5) for v in np.arange(y0 + 0.3, y1 - 0.29, 0.5)]
    inner = (x1 - x0 - 0.6) * (y1 - y0 - 0.6)
    door = [an for an in a['anchors'] if an['name'] == 'passage_taproom'][0]
    dx, dy = W(door['x'], door['y'])
    print(f"{sid[0]:14s} {sid[1]:22s} {f[0]:22s} yaw {float(f[4]):7.1f}  house {x1-x0:.1f} x {y1-y0:.1f} m, {storeys} storey(s), wall {wall} m, inside ~{inner:.0f} m2/storey"
          f"  z0 {z0:7.2f} (site z {sid[2]:.2f})  ground inside: max +{max(g) - z0:.2f} m, p50 +{np.median(g) - z0:.2f}  door ({dx:.1f},{dy:.1f}) ground +{ground(dx, dy) - z0:.2f}")
