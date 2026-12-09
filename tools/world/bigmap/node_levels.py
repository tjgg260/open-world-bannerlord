"""Per-node height levels for a built world scene (tools/design/BIGGER_MAP_PLAN.md approach A: sharp land, cheap sea).

The builder writes every terrain node at one heightmap level. This post-pass lowers chosen nodes, by category, to a
coarser level: their heights (HGHT), normals (NRML) and per-vertex physics materials (PHYM) become exact subsamples of
the node's own grid -- every 2^(L0-L)-th vertex, corners and edges included, so a coarse node's edge samples are a
subset of its fine neighbour's (vanilla mixes height levels across nodes; verified seamless in game 2026-10-12) -- and
the node's heightmap_level / normalmap_level (and min_heightmap_level) in scene.xscene follow. Weights are untouched.
Only ever lowers a node (the builder already made everything at the global level). The navmesh is built from the full
grid and is unchanged; coarse nodes should be ones nobody walks (open sea) or flat ones.

Categories (as tools/world/terrain_budget.py): sea (whole node below water + 1 m), coast, flat (relief < 40 m),
hilly (< 150 m), rugged.

Usage: python -I node_levels.py <scene_dir> --levels sea=5,flat=7 [--out <new scene dir>] [--check]
  --out: write a new scene folder (navmesh / flora hard-linked) instead of rewriting <scene_dir> in place.
  --check: only report what would change and the vertices / memory saved.
"""
import argparse, io, os, re, shutil, struct, sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..', '..', 'navmesh'))
import terrain_bin as tb  # noqa: E402

NODE_RE = re.compile(r'<node idx="(\d+)" idy="(\d+)"[^>]*?min_height="([-\d.]+)" max_height="([-\d.]+)">(.*?)</node>', re.S)
RESIDENT_B = 17.0   # per height vertex after load (terrain_budget.py)


def category(lo, hi, sea):
    if hi < sea + 1: return 'sea'
    if lo < sea: return 'coast'
    relief = hi - lo
    return 'flat' if relief < 40 else 'hilly' if relief < 150 else 'rugged'


def png(img):
    buf = io.BytesIO()
    img.save(buf, format='PNG')
    d = buf.getvalue()
    return struct.pack('<I', len(d)) + d


def sub_png(block, step):
    """A node's HGHT/NRML payload (u32 len + PNG) subsampled every step-th pixel, corners kept."""
    img = tb.node_pngs(block)
    a = np.array(img)
    out = Image.fromarray(np.ascontiguousarray(a[::step, ::step]))   # (uint16 grey -> I;16, uint8 x4 -> RGBA, as read)
    if out.mode != img.mode:
        raise ValueError(f'subsampled image came back as {out.mode}, read as {img.mode}')
    return png(out)


def sub_phym(block, v0, step):
    """PHYM: 4 season records of u32 index, i32 V^2, V^2 int8 -- each subsampled."""
    out, o = bytearray(), 0
    v1 = (v0 - 1) // step + 1
    for _ in range(4):
        idx, n = struct.unpack_from('<Ii', block, o)
        if n != v0 * v0:
            raise ValueError(f'PHYM record of {n} vertices, expected {v0}^2')
        vals = np.frombuffer(block, np.int8, n, o + 8).reshape(v0, v0)
        o += 8 + n
        out += struct.pack('<Ii', idx, v1 * v1) + np.ascontiguousarray(vals[::step, ::step]).tobytes()
    if o != len(block):
        raise ValueError('PHYM payload longer than 4 records')
    return bytes(out)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('scene_dir')
    ap.add_argument('--levels', required=True, help='category=level, e.g. sea=5,flat=7 (categories not named keep the built level)')
    ap.add_argument('--out', default=None)
    ap.add_argument('--check', action='store_true')
    a = ap.parse_args()
    want = {k: int(v) for k, v in (kv.split('=') for kv in a.levels.split(','))}
    xs = open(os.path.join(a.scene_dir, 'scene.xscene'), encoding='utf-8').read()
    t = re.search(r'node_dimension_x="(\d+)" node_dimension_y="(\d+)"', xs)
    nx, ny = int(t.group(1)), int(t.group(2))
    sea = float(re.search(r'name="water_level" value="([-\d.]+)"', xs).group(1))
    terr = tb.read(os.path.join(a.scene_dir, 'terrain.bin'), nx * ny)
    hg = terr['chunks']['HGHT']['nodes']

    # Which terrain.bin index is xscene node (x, y): the one whose HGHT range matches the node's min/max height.
    nodes = [(int(m.group(1)), int(m.group(2)), float(m.group(3)), float(m.group(4)), m.group(5)) for m in NODE_RE.finditer(xs)]
    tmin = float(re.search(r'<terrain [^>]*min_height="([-\d.]+)"', xs).group(1))
    tmax = float(re.search(r'<terrain [^>]*max_height="([-\d.]+)"', xs).group(1))

    def h_range(i):
        q = np.array(tb.node_pngs(hg[i]), dtype=np.float64)
        return q.min() / 65535 * (tmax - tmin) + tmin, q.max() / 65535 * (tmax - tmin) + tmin
    probe = [n for n in nodes if n[3] - n[2] > 5][:12] or nodes[:12]
    mapping = None
    for name, idx in (('y-major', lambda x, y: y * nx + x), ('x-major', lambda x, y: x * ny + y)):
        if all(abs(h_range(idx(x, y))[0] - lo) < 0.5 and abs(h_range(idx(x, y))[1] - hi) < 0.5 for x, y, lo, hi, _ in probe):
            mapping = (name, idx)
            break
    if mapping is None:
        raise SystemExit('no node mapping matches the xscene heights: not touching this scene')
    name, idx = mapping

    changed, saved = {}, 0
    for x, y, lo, hi, body in nodes:
        cat = category(lo, hi, sea)
        l0 = int(re.search(r'name="heightmap_level" value="(\d+)"', body).group(1))
        l1 = want.get(cat, l0)
        if l1 >= l0:
            continue
        if l1 < 2:
            raise SystemExit(f'level {l1} below the engine minimum 2')
        changed[(x, y)] = (l0, l1, cat)
        saved += ((1 << l0) + 1) ** 2 - ((1 << l1) + 1) ** 2
    from collections import Counter
    print(f"{os.path.basename(a.scene_dir)}: {nx}x{ny} nodes ({name}); lowering {len(changed)} nodes "
          f"({dict(Counter(c for _, _, c in changed.values()))}): {saved / 1e6:.1f} M height vertices less, "
          f"~{saved * RESIDENT_B / 1e9:.2f} GB resident")
    if a.check or not changed:
        return

    for (x, y), (l0, l1, cat) in changed.items():
        i = idx(x, y)
        step = 1 << (l0 - l1)
        v0 = (1 << l0) + 1
        terr['chunks']['HGHT']['nodes'][i] = sub_png(terr['chunks']['HGHT']['nodes'][i], step)
        terr['chunks']['NRML']['nodes'][i] = sub_png(terr['chunks']['NRML']['nodes'][i], step)
        terr['chunks']['PHYM']['nodes'][i] = sub_phym(terr['chunks']['PHYM']['nodes'][i], v0, step)

    def edit(m):
        x, y = int(m.group(1)), int(m.group(2))
        if (x, y) not in changed:
            return m.group(0)
        l0, l1, _ = changed[(x, y)]
        s = m.group(0)
        s = re.sub(r'(name="heightmap_level" value=")\d+', lambda v: v.group(1) + str(l1), s)
        s = re.sub(r'(name="normalmap_level" value=")\d+', lambda v: v.group(1) + str(l1), s)
        s = re.sub(r'(name="min_heightmap_level" value=")(\d+)', lambda v: v.group(1) + str(min(l1, int(v.group(2)))), s)
        return s
    xs2 = NODE_RE.sub(edit, xs)
    dst = a.out or a.scene_dir
    if a.out:
        if os.path.exists(dst):
            shutil.rmtree(dst)
        os.makedirs(dst)
        for f in os.listdir(a.scene_dir):
            s, d = os.path.join(a.scene_dir, f), os.path.join(dst, f)
            if f in ('scene.xscene', 'terrain.bin') or f.endswith('.baked'):
                continue
            if os.path.isdir(s):
                shutil.copytree(s, d)
            elif f in ('navmesh.bin', 'flora.bin'):
                try:
                    os.link(s, d)
                except OSError:
                    shutil.copyfile(s, d)
            else:
                shutil.copyfile(s, d)
    open(os.path.join(dst, 'scene.xscene'), 'w', encoding='utf-8', newline='').write(xs2)
    tb.write(os.path.join(dst, 'terrain.bin'), terr['version'],
             {k: ({'version': c['version'], 'data': c['data']} if 'data' in c else {'version': c['version'], 'nodes': c['nodes']}) for k, c in terr['chunks'].items()})
    print(f'written: {dst} (the terrain shader cache is per scene name: a new name compiles fresh)')


if __name__ == '__main__':
    main()
