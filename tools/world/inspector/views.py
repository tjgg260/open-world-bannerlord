"""Views (R-132 M1): eye (a tour camera), orbit, plan and section pictures of a world, each with its identity buffer (which instance
every pixel shows) and overlays: highlighted instances (findings, a proposal's pieces) in their own colour, markers as dots.

  python -I wi.py view <module> <world> --cam eye --at X,Y,Z --yaw D --pitch D [--vfov 45] --out shot.png
  python -I wi.py view <module> <world> --cam orbit --target X,Y,Z --dist M --azim D --elev D --out o.png
  python -I wi.py view <module> <world> --cam plan --box X0,Y0,X1,Y1 --out p.png
  python -I wi.py view <module> <world> --cam section --a X,Y --b X,Y --z Z0,Z1 --out s.png
  common: --ground fine|coarse (fine: the fine ring over the coarse ground, as terrain_ring=1 near the player; coarse: ring off)
          --size WxH (1280x800) --reach M (700) --highlight instances.txt (one instance number a line) --threads 4

Colours: ground green to grey by slope, water blue, native settlement pieces sand, battle-tile props grey, the scene's own groups
(land growth, roadside, bridges) orange, rocks dark grey, highlighted instances red; shade by the sun; fog by distance."""
import math
import os
import re
import sys
import time

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import grounds  # noqa: E402
import kit  # noqa: E402
import tracer  # noqa: E402

KIND_RGB = {'native': (0.86, 0.78, 0.62), 'tile': (0.62, 0.62, 0.60), 'ours': (0.92, 0.58, 0.25), 'rock': (0.45, 0.45, 0.46),
            'far': (0.70, 0.66, 0.72), 'flora': (0.36, 0.50, 0.24), 'tree': (0.20, 0.36, 0.16), 'siege': (0.55, 0.40, 0.75)}
ROCK = re.compile(r'rock|cliff|stone|boulder|crag', re.I)
SUN = np.array([-0.45, -0.35, 0.82]) / np.linalg.norm([-0.45, -0.35, 0.82])


def instance_class(W):
    """Per instance: native / tile / ours / rock / far / flora / tree, from its source and shape."""
    out = []
    for k, r in enumerate(W.rows):
        src, kind = r[1], r[4]
        meta = W.shapes[int(W.shape[k])][0]
        if src.startswith('flora:'):
            out.append('tree' if kind == 'flora_tree' else ('rock' if ROCK.search(meta) else 'flora'))
        elif ROCK.search(meta):
            out.append('rock')
        elif src.startswith('farshell:'):
            out.append('far')
        elif src == 'custom_assets':
            out.append('ours')
        elif src.startswith('siege:'):
            out.append('siege')
        elif src == 'scene.xscene':
            out.append('far' if 'cwe_far' in kind else 'ours')
        elif src.startswith('tile_'):
            out.append('tile')
        else:
            out.append('native')
    return np.array(out)


# Draw rule, by the player's distance d to a settlement (NativeSettlementLoader.cs: StreamIn 2500 m; FarShells.cs: far_shell_radius_m
# 8000; SwapStandIn): d < StreamIn: its own pieces, its stand-in faded out; StreamIn <= d < the shell radius: its far shell (its largest
# pieces, chunk scenes <world>__<id>__far<k>), the map model hidden; beyond, or a settlement with no shell: the map model cwe_far_<id>.
STREAM_IN = 2500.0
FAR_SHELL_RADIUS = 8000.0
FAR_ID = re.compile(r'cwe_far_([A-Za-z0-9_]+?)(?:/|$)')
_CENTRES = {}


def settlement_centres(W):
    """{settlement id: (x, y)}: the mean of its pack pieces (not scene.xscene, tiles, flora or shells)."""
    k = id(W)
    if k not in _CENTRES:
        acc = {}
        for i in range(getattr(W, 'n_base', len(W.rows))):
            r = W.rows[i]
            if r[1] not in ('scene.xscene', 'custom_assets') and not r[1].startswith(('tile_', 'flora:', 'farshell:', 'siege:')):
                a = acc.setdefault(r[3] or r[1], [0.0, 0.0, 0])
                a[0] += W.M[i][0, 3]; a[1] += W.M[i][1, 3]; a[2] += 1
        _CENTRES[k] = {sid: (a[0] / a[2], a[1] / a[2]) for sid, a in acc.items()}
    return _CENTRES[k]


def drawn_by_distance(rows, sel, centres, player, shells=None, siege=False):
    """Mask over sel: what the game draws of each settlement with the player at `player` (x, y), by the rule above. rows: (#, src,
    key, owner, kind, name); shells: the settlement ids that have a far shell (default: those with a farshell row in rows)."""
    if shells is None:
        shells = {rows[k][3] for k in sel if rows[k][1].startswith('farshell:')}
    out = np.ones(len(sel), bool)
    for j, k in enumerate(sel):
        r = rows[k]
        src = r[1]
        if src.startswith('siege:'):                   # the siege layer: drawn only in a siege view (siege=True)
            out[j] = siege
            continue
        if src.startswith(('tile_', 'flora:')) or src == 'custom_assets':      # not a settlement's: always drawn
            continue
        if src == 'scene.xscene':
            if 'cwe_far' not in r[4]:
                continue
            m = FAR_ID.search(r[2])
            sid = m.group(1) if m else None
        else:
            sid = r[3] or src
        c = centres.get(sid)
        if c is None:
            continue
        d = float(np.hypot(c[0] - player[0], c[1] - player[1]))
        if src.startswith('farshell:'):
            out[j] = STREAM_IN <= d < FAR_SHELL_RADIUS
        elif src == 'scene.xscene':                     # the map model
            out[j] = d >= STREAM_IN and not (sid in shells and d < FAR_SHELL_RADIUS)
        else:                                           # the settlement's own pieces
            out[j] = d < STREAM_IN
    return out


def select(W, box, player=None, siege=False):
    x0, y0, x1, y1 = box
    p = W.M[:, :2, 3]
    sel = np.nonzero((p[:, 0] >= x0) & (p[:, 0] <= x1) & (p[:, 1] >= y0) & (p[:, 1] <= y1))[0]
    player = player if player is not None else ((x0 + x1) / 2, (y0 + y1) / 2)
    shells = {W.rows[k][3] for k in range(getattr(W, 'n_base', len(W.rows))) if W.rows[k][1].startswith('farshell:')}
    return sel[drawn_by_distance(W.rows, sel, settlement_centres(W), player, shells, siege)]


def shown(sel, cls, hide):
    """sel without the instances whose class is in hide."""
    sel = np.asarray(sel)
    return sel[~np.isin(np.asarray(cls)[sel], list(hide))] if len(hide) and len(sel) else sel


def render(M, scene, W, lib, rays, w, h, box, cam=None, ground='fine', highlight=(), water_tris=None, threads=4, log=print, cls=None,
           hide=(), siege=False, sel=None):
    """Trace and colour (sel: the instances already chosen by select() and the hide rule, M4; None: chosen here): (rgb uint8 (h, w, 3), identity int32 (h, w): the instance per pixel or -1, kind, t, stats)."""
    t0 = time.time()
    if sel is not None:
        hide = ()
    else:
        sel = select(W, box, cam[:2] if cam is not None else None, siege)
    if hide:                                            # the twin: these classes left out (hide=('tree', 'flora'): trees hidden)
        cls = instance_class(W) if cls is None else cls
        sel = shown(sel, cls, hide)
    grids = []
    if ground == 'fine':
        f = grounds.fine(M, scene, box)
        grids.append(f)
    c = grounds.coarse(M, scene).crop(*box)
    if c is not None:
        grids.append(c)
    sea = grounds.sea_level(M, scene)
    os.makedirs(tracer.WORK, exist_ok=True)
    sp = os.path.join(tracer.WORK, f'scene_{os.getpid()}.bin')
    st = tracer.write_scene(sp, lib, W, sel, cam, grids, sea, water_tris)
    t1 = time.time()
    kind, ident, t, n, line = tracer.trace(sp, rays, threads=threads, log=None)
    os.remove(sp)
    cls = instance_class(W) if cls is None else cls
    rgb = np.zeros((len(kind), 3), np.float32)
    rgb[:] = (0.80, 0.87, 0.94)                                    # sky
    g = kind == 1
    slope = np.degrees(np.arccos(np.clip(n[:, 2], -1, 1)))
    grass, rock = np.array([0.42, 0.55, 0.30]), np.array([0.52, 0.50, 0.47])
    mix = np.clip((slope - 30.0) / 20.0, 0, 1)[:, None]
    rgb[g] = (grass * (1 - mix) + rock * mix)[g]
    rgb[kind == 2] = (0.22, 0.42, 0.62)
    ins = kind == 3
    if ins.any():
        ids = ident[ins]
        rgb[ins] = np.array([KIND_RGB[c] for c in cls[ids]])
        hl = np.isin(ids, np.asarray(list(highlight), np.int64)) if len(highlight) else np.zeros(len(ids), bool)
        tmp = rgb[ins]
        tmp[hl] = (0.90, 0.12, 0.10)
        rgb[ins] = tmp
    lit = kind > 0
    shade = 0.45 + 0.55 * np.clip(n @ SUN, 0, 1)
    rgb[lit] *= shade[lit, None]
    reach = max(box[2] - box[0], box[3] - box[1])
    fog = np.clip((t / reach) ** 1.5 * 0.8, 0, 0.8)[:, None] * (1.0 if cam is not None else 0.0)   # no fog in plan and section views
    rgb[lit] = rgb[lit] * (1 - fog[lit]) + np.array([0.80, 0.86, 0.92]) * fog[lit]
    img = (np.clip(rgb, 0, 1) * 255).astype(np.uint8).reshape(h, w, 3)
    identity = np.where(ins, ident, -1).reshape(h, w)
    stats = dict(st, seconds_scene=round(t1 - t0, 2), seconds_trace=round(time.time() - t1, 2), tracer=line)
    if log:
        log(f'view: {st["instances"]} instances ({st["shapes"]} shapes, {st["triangles"]:,} triangles), grounds {[g_.name for g_ in grids]}; '
            f'scene {t1 - t0:.1f} s; {line}')
    return img, identity, kind.reshape(h, w), t.reshape(h, w), stats


def save(img, path, label=None):
    from PIL import Image, ImageDraw
    im = Image.fromarray(img)
    if label:
        ImageDraw.Draw(im).text((6, 4), label, fill=(0, 0, 0))
    os.makedirs(os.path.dirname(os.path.abspath(path)) or '.', exist_ok=True)
    im.save(path)


def main(a, rest):
    import argparse
    import wi
    ap = argparse.ArgumentParser()
    ap.add_argument('--cam', required=True)
    for k in ('--at', '--target', '--box', '--a', '--b', '--z', '--highlight'):
        ap.add_argument(k, default=None)
    for k, d in (('--yaw', 0.0), ('--pitch', 0.0), ('--vfov', 45.0), ('--dist', 150.0), ('--azim', 0.0), ('--elev', 20.0), ('--reach', 700.0)):
        ap.add_argument(k, type=float, default=d)
    ap.add_argument('--ground', default='fine')
    ap.add_argument('--size', default='1280x800')
    ap.add_argument('--threads', type=int, default=4)
    ap.add_argument('--out', required=True)
    b = ap.parse_args(rest)
    w, h = (int(v) for v in b.size.split('x'))
    W = wi.Loaded(a.world, a.overlay)
    lib = kit.Library()
    hl = [int(l) for l in open(b.highlight).read().split()] if b.highlight else ()
    nums = lambda s: [float(v) for v in s.split(',')]  # noqa: E731
    if b.cam == 'eye':
        x, y, z = nums(b.at)
        rays = tracer.eye_rays(x, y, z, b.yaw, b.pitch, b.vfov, w, h); cam = (x, y, z)
        box = (x - b.reach, y - b.reach, x + b.reach, y + b.reach)
    elif b.cam == 'orbit':
        tx, ty, tz = nums(b.target)
        rays, cam = tracer.orbit_rays(tx, ty, tz, b.dist, b.azim, b.elev, b.vfov, w, h)
        box = (tx - b.reach, ty - b.reach, tx + b.reach, ty + b.reach)
    elif b.cam == 'plan':
        box = tuple(nums(b.box))
        rays = tracer.plan_rays(*box, 1000.0, w, h); cam = None
    elif b.cam == 'section':
        ax, ay = nums(b.a); bx, by = nums(b.b); z0, z1 = nums(b.z)
        rays = tracer.section_rays(ax, ay, bx, by, z0, z1, w, h); cam = None
        r = max(abs(bx - ax), abs(by - ay)) / 2 + b.reach
        box = ((ax + bx) / 2 - r, (ay + by) / 2 - r, (ax + bx) / 2 + r, (ay + by) / 2 + r)
    else:
        raise SystemExit(f'unknown camera {b.cam}')
    img, ident, kind, t, st = render(a.module, a.world, W, lib, rays, w, h, box, cam, b.ground, hl, threads=b.threads)
    save(img, b.out, f'{a.world} {b.cam} ({b.ground} ground)')
    np.save(os.path.splitext(b.out)[0] + '_id.npy', ident)
