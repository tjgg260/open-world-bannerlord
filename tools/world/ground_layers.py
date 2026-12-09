"""Settlement ground in the open world: each settlement scene's own terrain layers (mud, paths, cobbles, stone...)
painted into the world terrain inside its footprint, so its streets are not world grass.

A scene's ground = its <layers> (materials, slot order) + per-node weight maps in terrain.bin (WGHT: 16 slots, each
u32 0 or u32 1 + u32 len + PNG). Layers composite in slot order, each over the ones below by its weight, so a vertex's
coverage of layer k is w_k * prod_{j>k} (1 - w_j).

The world has 16 slots too (its own base layers first). The palette for the free slots is the settlement materials
covering most ground (by diffuse texture); every settlement layer maps to its palette entry, else the nearest one by
physics material, else world grass. Coverages are blended with the world's over the settlement's blend ring and
turned back into slot-order weights: w_k = c_k / sum_{j<=k} c_j.
"""
import io
import math
import os
import pickle
import re
import struct
import sys

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..', 'navmesh'))
import terrain_bin as tb  # noqa: E402

CACHE_DIR = os.path.join(HERE, '.cache')


def _layer_blocks(xs):
    blk = xs[xs.find('<layers'):xs.find('</layers>')]
    out = []
    for m in re.finditer(r'\t*<layer name="([^"]+)">.*?</layer>\n?', blk, re.S):
        body = m.group(0)
        tex = re.search(r'<texture type="diffusemap" name="([^"]*)"', body)
        phys = re.search(r'physics_material="([^"]*)"', body)
        flora = re.search(r'is_flora_layer="([^"]*)"', body)
        summer = re.search(r'<summer is_enabled="([^"]*)"', body)
        sb = re.search(r'<summer\b.*?</summer>', body, re.S)
        meshes = [(mm.group(1), float(mm.group(2))) for mm in re.finditer(r'<mesh name="([^"]+)"[^>]*?density="([-\d.]+)"', sb.group(0))] if sb else []
        out.append(dict(name=m.group(1), xml=body, tex=tex.group(1) if tex else '', phys=phys.group(1) if phys else '',
                        flora=(flora.group(1) == 'true') if flora else False,
                        summer=(summer.group(1) == 'true') if summer else True, meshes=meshes))
    return out


def _node_weights(block):
    """WGHT node -> {slot: uint8 array}."""
    out, o, k = {}, 0, 0
    while o + 4 <= len(block) and k < 16:
        flag = struct.unpack_from('<I', block, o)[0]
        o += 4
        if flag:
            n = struct.unpack_from('<I', block, o)[0]
            out[k] = np.array(Image.open(io.BytesIO(block[o + 4:o + 4 + n])).convert('L'))
            o += 4 + n
        k += 1
    return out


def _assemble(nodes, nx, ny, verts, index, transposed):
    """Per-node (verts x verts) images -> one (ny*(verts-1)+1) x (nx*(verts-1)+1) grid, y down the rows."""
    s = verts - 1
    g = np.zeros((ny * s + 1, nx * s + 1), np.float32)
    for y in range(ny):
        for x in range(nx):
            im = nodes[index(x, y)]
            if im is None:
                continue
            a = im.T if transposed else im
            if a.shape[0] != verts:
                a = np.array(Image.fromarray(a.astype(np.float32)).resize((verts, verts), Image.BILINEAR))
            g[y * s:y * s + verts, x * s:x * s + verts] = a
    return g


def scene_ground(scene, scene_obj_dirs, harvest_h, harvest_spacing, keep_flora=False):
    """{layers, weights [L, H, W] float16 0..1 (scene grid, y rows), spacing} for a settlement scene, cached. The node
    order / transposition is the one whose heights match the in-game harvested heights. Flora layers painted on the
    editor grid texture (trees, grass masks) are zeroed unless keep_flora (native ground reads them; own cache file)."""
    sd = next((os.path.join(d, scene) for d in scene_obj_dirs if os.path.exists(os.path.join(d, scene, 'terrain.bin'))), None)
    if sd is None:
        return None
    tbp, xsp = os.path.join(sd, 'terrain.bin'), os.path.join(sd, 'scene.xscene')
    stamp = (os.path.getsize(tbp), os.path.getmtime(tbp), os.path.getsize(xsp))
    cp = os.path.join(CACHE_DIR, scene + ('.groundf.pkl' if keep_flora else '.ground.pkl'))
    if os.path.exists(cp):
        with open(cp, 'rb') as fh:
            c = pickle.load(fh)
        if c.get('stamp') == stamp:
            return c
    xs = open(xsp, encoding='utf-8').read()
    t = re.search(r'<terrain [^>]*>', xs).group(0)
    g = lambda k: re.search(k + r'="([-\d.]+)"', t).group(1)
    nx, ny, node_size = int(g('node_dimension_x')), int(g('node_dimension_y')), float(g('node_size'))
    hmin, hmax = float(g('min_height')), float(g('max_height'))
    layers = _layer_blocks(xs)
    tr = tb.read(tbp, nx * ny)
    hnodes = [np.array(tb.node_pngs(b), dtype=np.float64) / 65535 * (hmax - hmin) + hmin for b in tr['chunks']['HGHT']['nodes']]
    verts = max(h.shape[0] for h in hnodes)   # old (ZGR4) scenes mix node resolutions
    spacing = node_size / (verts - 1)
    # Orientation: compare with the harvested heights (engine ground truth) at matching points.
    best = None
    for order in ('row', 'col'):
        index = (lambda x, y: y * nx + x) if order == 'row' else (lambda x, y: x * ny + y)
        for transposed in (False, True):
            grid = _assemble(hnodes, nx, ny, verts, index, transposed)
            ys = np.arange(0, grid.shape[0], 4); xs_ = np.arange(0, grid.shape[1], 4)
            hy = np.clip((ys * spacing / harvest_spacing).astype(int), 0, harvest_h.shape[0] - 1)
            hx = np.clip((xs_ * spacing / harvest_spacing).astype(int), 0, harvest_h.shape[1] - 1)
            err = float(np.mean(np.abs(grid[np.ix_(ys, xs_)] - harvest_h[np.ix_(hy, hx)])))
            if best is None or err < best[0]:
                best = (err, index, transposed, order)
    _, index, transposed, order = best
    wnodes = [_node_weights(b) for b in tr['chunks']['WGHT']['nodes']]
    weights = []
    for k in range(len(layers)):
        imgs = [w.get(k) for w in wnodes]
        if not any(im is not None for im in imgs):
            weights.append(None)
            continue
        wv = max(im.shape[0] for im in imgs if im is not None)
        imgs = [im if im is not None else np.zeros((wv, wv), np.uint8) for im in imgs]
        grid = _assemble(imgs, nx, ny, wv, index, transposed)
        if wv != verts:
            grid = np.array(Image.fromarray(grid).resize(((verts - 1) * nx + 1, (verts - 1) * ny + 1), Image.BILINEAR))
        weights.append((grid / 255.0).astype(np.float16))
    shape = ((verts - 1) * ny + 1, (verts - 1) * nx + 1)
    # Seasonal layers (snow, winter mud) are painted too but only drawn in their season: summer ground only.
    weights = [w if (w is not None and layers[k]['summer'] and (keep_flora or layers[k]['tex'] != 'editor_grid_8')) else None
               for k, w in enumerate(weights)]
    W = np.stack([w if w is not None else np.zeros(shape, np.float16) for w in weights]) if weights else np.zeros((0,) + shape, np.float16)
    out = dict(stamp=stamp, layers=layers, weights=W, spacing=spacing, orientation=(order, transposed, round(best[0], 2)))
    os.makedirs(CACHE_DIR, exist_ok=True)
    with open(cp, 'wb') as fh:
        pickle.dump(out, fh, protocol=pickle.HIGHEST_PROTOCOL)
    return out


def coverage(alpha):
    """[L, ...] slot-order weights 0..1 -> per-layer coverage (each layer over the ones below)."""
    cov = np.zeros_like(alpha)
    above = np.ones_like(alpha[0])
    for k in range(alpha.shape[0] - 1, -1, -1):
        cov[k] = alpha[k] * above
        above = above * (1 - alpha[k])
    return cov


def read_flora_side(path):
    """A world's terrain_flora_masks_<world>.bin (native_ground.write_flora_side) or None: (memmap, ny, {(x, y, slot): (size, offset)})."""
    if not os.path.exists(path):
        return None
    data = np.memmap(path, np.uint8, 'r')
    nx, ny = struct.unpack_from('<II', data, 8)
    table = {}
    at = 16
    for x in range(nx):
        for y in range(ny):
            for k in range(16):
                size, off = struct.unpack_from('<IQ', data, at)
                at += 12
                if size:
                    table[(x, y, k)] = (size, off)
    return data, ny, table


def flora_side_masks(side, x, y):
    """{slot: uint8 array} of a node, as _node_weights gives them from a WGHT node."""
    data, _, table = side
    return {k: np.array(data[table[(x, y, k)][1] + 64:table[(x, y, k)][1] + 64 + table[(x, y, k)][0] ** 2]).reshape(table[(x, y, k)][0], table[(x, y, k)][0])
            for k in range(16) if (x, y, k) in table}


def to_weights(cov):
    """[L, ...] coverages -> slot-order weights reproducing them: w_k = c_k / sum_{j<=k} c_j."""
    cum = np.cumsum(cov, axis=0)
    return np.where(cum > 1e-6, cov / np.maximum(cum, 1e-6), 0.0)


def harvest_heights(module_dir, sid):
    """(heights [ny, nx], spacing) of a harvested scene (harvest/<scene>/heights.bin + summary.txt)."""
    hd = os.path.join(module_dir, 'harvest', sid)
    summary = open(os.path.join(hd, 'summary.txt'), encoding='utf-8').read()
    m = re.search(r'heights=(\d+)x(\d+) spacing=([\d.]+)', summary)
    nx, ny, sp = int(m.group(1)), int(m.group(2)), float(m.group(3))
    return np.fromfile(os.path.join(hd, 'heights.bin'), dtype='<f4').reshape(ny, nx), sp


TILE_K = 12.0   # battle tile weight exp(-K d^2 / D^2): same blend as build_stitched_world --tiles


def tile_coverage(X, Y, region_key, tiles, codes, sample, nroles, tile_spacing=600.0, noise=None, tile_ids=None):
    """Native ground from the battle tiles, for native mode (NATIVE_GROUND_DESIGN.md 3.3 step 2). Each texel takes ONE
    tile: of the tiles of its own region (region_key, the battle scene code at the texel), the one with the largest
    w (1 + 0.6 n), w = exp(-K d^2 / D^2) and n a per-tile noise field (about 25 m). So whole native patches meet along
    noisy seams instead of two patterns averaging into grey. tiles = [(x, y, angle, scene, centre_x, centre_y, half)]
    in X/Y coordinates; codes = their region codes; sample(scene, sx, sy) -> [nroles, n] coverage at scene coords;
    noise(X, Y, k) -> -1..1 for tile k. Returns (coverage [nroles, ...] float32, assigned mask, tile index map)."""
    D = tile_spacing
    shape = X.shape
    best = np.full(shape, -1.0, np.float32)
    idx = np.full(shape, -1, np.int32)
    x0, y0 = float(X[0, 0]), float(Y[0, 0])
    step = float(X[0, 1] - X[0, 0]) if shape[1] > 1 else 1.0
    for k, (tx, ty, ang, sid, scx, scy, half) in enumerate(tiles):
        j0 = max(0, int((tx - 1.3 * D - x0) / step)); j1 = min(shape[1], int((tx + 1.3 * D - x0) / step) + 1)
        i0 = max(0, int((ty - 1.3 * D - y0) / step)); i1 = min(shape[0], int((ty + 1.3 * D - y0) / step) + 1)
        if j0 >= j1 or i0 >= i1:
            continue
        win = (slice(i0, i1), slice(j0, j1))
        mine = region_key[win] == codes[k]
        if not mine.any():
            continue
        wx, wy = X[win], Y[win]
        s = np.exp(-TILE_K * ((wx - tx) ** 2 + (wy - ty) ** 2) / (D * D)).astype(np.float32)
        if noise is not None:
            s *= 1.0 + 0.6 * noise(wx, wy, tile_ids[k] if tile_ids is not None else k)
        s = np.where(mine & (s > 1e-4), s, -1.0)
        b = best[win]
        upd = s > b
        b[upd] = s[upd]
        idx[win][upd] = k
    cov = np.zeros((nroles,) + shape, np.float32)
    for k in np.unique(idx[idx >= 0]):
        tx, ty, ang, sid, scx, scy, half = tiles[k]
        m = idx == k
        lx, ly = X[m] - tx, Y[m] - ty
        c_, s_ = math.cos(-ang), math.sin(-ang)
        cov[:, m] = sample(sid, scx + c_ * lx - s_ * ly, scy + s_ * lx + c_ * ly)
    return cov, idx >= 0, idx


def settlement_coverage(X, Y, town, ground_cov, spacing):
    """A settlement's own ground in a window of world texels, for native mode: (coverage [R, ...] float32 from its
    scene's role coverage ground_cov [R, Hs, Ws] uint8 at `spacing`, blend t: 0 = settlement ground, 1 = the world).
    Same placement and blend ring as apply(): the scene turned and moved onto its world position, eased out over
    town.blend beyond its own ground's outline."""
    outer, blend = getattr(town, 'outer', town.radius), getattr(town, 'blend', 60.0)
    d = np.hypot(X - town.world[0], Y - town.world[1])
    sx, sy = town.to_scene(X, Y)
    tt = np.clip((d - town.outer_at_scene(sx, sy)) / blend, 0, 1)
    Hs, Ws = ground_cov.shape[1:]
    iy = np.clip(np.round(sy / spacing).astype(int), 0, Hs - 1)
    ix = np.clip(np.round(sx / spacing).astype(int), 0, Ws - 1)
    return ground_cov[:, iy, ix].astype(np.float32) / 255.0, (tt * tt * (3 - 2 * tt)).astype(np.float32)


def apply(xs, maps, layer_names, towns, scene_obj_dirs, rng_x, rng_y, max_slots=16, tiles=None, tile_spacing=600.0,
          module_dir=None, road=None, wet=None):
    """Paints the ground into the world layer maps (in place; adds palette layers to `maps` and their <layer> blocks
    to the scene xml): first the battle tiles' ground (each tile its battle scene's painted layers, turned with it;
    tiles = [(x, y, angle, scene, centre_x, centre_y, half)] in this scene's coordinates), then each settlement's,
    eased into what is around it. Returns (xml, layer names)."""
    tiles = tiles or []
    # Scene grounds are large (up to ~0.2 GB each, ~9 GB for a whole map's settlements), so only one is held at a
    # time: each settlement's is read once and sampled at its window of the world grid (kept, small); each battle
    # scene's is read once for the palette and again while its tiles are painted.

    def town_ground(t):
        try:
            return scene_ground(t.scene, scene_obj_dirs, t.h, t.spacing)
        except Exception as ex:   # an unreadable terrain.bin: that settlement keeps the world's ground
            print(f'  ground of {t.scene} not read ({type(ex).__name__}: {ex})')
            return None

    def battle_ground(sid):
        try:
            h, sp = harvest_heights(module_dir, sid)
            return scene_ground(sid, scene_obj_dirs, h, sp)
        except Exception as ex:
            print(f'  ground of battle scene {sid} not read ({type(ex).__name__}: {ex})')
            return None
    world_tex = {}
    blk = xs[xs.find('<layers'):xs.find('</layers>')]
    for k, lb in enumerate(_layer_blocks(xs)):
        world_tex.setdefault(lb['tex'], k)
    # Palette: settlement materials (by diffuse texture) covering most ground inside the placed footprints.
    area = {}
    samples = {}   # town id -> (its scene's layers, window, blend t, the scene's weights at the window's vertices)
    by_scene = {}
    for t in towns:
        by_scene.setdefault(t.scene, []).append(t)
    for scene, group in by_scene.items():
        g = town_ground(group[0])
        if g is None or not len(g['weights']):
            continue
        a = g['weights'].astype(np.float32)
        a[0] = 1.0
        cov = coverage(a)
        del a
        for t in group:
            r = int(getattr(t, 'outer', t.radius) / g['spacing'])
            cy, cx = int(t.center[1] / g['spacing']), int(t.center[0] / g['spacing'])
            sub = cov[:, max(0, cy - r):cy + r, max(0, cx - r):cx + r]
            for l, lay in enumerate(g['layers']):
                if lay['summer'] and lay['tex'] not in ('', 'editor_grid_8') and lay['tex'] not in world_tex:
                    area[lay['tex']] = area.get(lay['tex'], (0.0, lay))
                    area[lay['tex']] = (area[lay['tex']][0] + float(sub[l].sum()), area[lay['tex']][1])
            outer, blend = getattr(t, 'outer', t.radius), getattr(t, 'blend', 60.0)
            R = outer + blend
            rows = np.nonzero(np.abs(rng_y[:, 0] - t.world[1]) <= R)[0]
            cols = np.nonzero(np.abs(rng_x[0, :] - t.world[0]) <= R)[0]
            if not len(rows) or not len(cols):
                continue
            win = (slice(rows[0], rows[-1] + 1), slice(cols[0], cols[-1] + 1))
            wx, wy = rng_x[win], rng_y[win]
            d = np.hypot(wx - t.world[0], wy - t.world[1])
            sx, sy = t.to_scene(wx, wy)
            tt = np.clip((d - t.outer_at_scene(sx, sy)) / blend, 0, 1)
            sp_ = g['spacing']
            Hs, Ws = g['weights'].shape[1:]
            iy = np.clip(np.round(sy / sp_).astype(int), 0, Hs - 1)
            ix = np.clip(np.round(sx / sp_).astype(int), 0, Ws - 1)
            samples[t.id] = (g['layers'], win, tt * tt * (3 - 2 * tt), g['weights'][:, iy, ix])
        del g, cov
    # Battle tiles weigh in by the ground they cover: each tile owns about tile_spacing^2.
    tile_count = {}
    for t in tiles:
        tile_count[t[3]] = tile_count.get(t[3], 0) + 1
    g = None
    for sid, cnt in tile_count.items():
        g = None
        g = battle_ground(sid)
        if g is None or not len(g['weights']):
            continue
        a = g['weights'][:, ::8, ::8].astype(np.float32)
        a[0] = 1.0
        cov = coverage(a)
        cells = tile_spacing * tile_spacing / (g['spacing'] * g['spacing'])
        for l, lay in enumerate(g['layers']):
            if lay['summer'] and lay['tex'] not in ('', 'editor_grid_8') and lay['tex'] not in world_tex:
                area[lay['tex']] = area.get(lay['tex'], (0.0, lay))
                area[lay['tex']] = (area[lay['tex']][0] + float(cov[l].mean()) * cells * cnt, area[lay['tex']][1])
    free = max_slots - len(layer_names)
    palette = sorted(area.items(), key=lambda kv: -kv[1][0])[:free]
    names = list(layer_names)
    slot_tex = dict(world_tex)
    added = []
    for tex, (_, lay) in palette:
        nm = 'cwe_' + re.sub(r'[^a-z0-9_]', '_', tex.lower())
        names.append(nm)
        slot_tex[tex] = len(names) - 1
        xml = re.sub(r'<layer name="[^"]+">', f'<layer name="{nm}">', lay['xml'], count=1)
        xml = re.sub(r'(<(?:summer|fall|winter|spring) is_enabled="[^"]*" name=")[^"]*', r'\g<1>' + nm, xml)
        added.append(xml if xml.endswith('\n') else xml + '\n')
        maps[nm] = np.zeros_like(maps[next(iter(maps))], dtype=np.float16)
    phys_slot = {}
    for tex, k in slot_tex.items():
        for lay in [lb for lb in _layer_blocks(xs) if lb['tex'] == tex] + [p[1][1] for p in palette if p[0] == tex]:
            phys_slot.setdefault(lay['phys'], k)
    slot_of_name = {n: k for k, n in enumerate(names)}
    end = xs.find('</layers>')
    xs = xs[:end] + ''.join(added) + xs[end:]
    n = len(names)
    def slot_for(lay):
        return slot_tex.get(lay['tex'], phys_slot.get(lay['phys'], 0))
    # Battle tiles: every land vertex takes the coverage of the tiles around it (normalised tile weights); roads are
    # laid over the top. Built tile by tile into per-slot coverage maps.
    if tiles:
        D = tile_spacing
        shape = rng_x.shape
        cov_b = np.zeros((n,) + shape, np.float16)
        wsum = np.zeros(shape, np.float32)
        x0, y0 = float(rng_x[0, 0]), float(rng_y[0, 0])
        step = float(rng_x[0, 1] - rng_x[0, 0])
        g, gsid = None, None
        for (tx, ty, ang, sid, scx, scy, half) in sorted(tiles, key=lambda t: t[3]):   # one battle scene's ground at a time
            if sid != gsid:
                g = None
                g, gsid = battle_ground(sid), sid
            j0 = max(0, int((tx - 1.3 * D - x0) / step)); j1 = min(shape[1], int((tx + 1.3 * D - x0) / step) + 1)
            i0 = max(0, int((ty - 1.3 * D - y0) / step)); i1 = min(shape[0], int((ty + 1.3 * D - y0) / step) + 1)
            if j0 >= j1 or i0 >= i1:
                continue
            win = (slice(i0, i1), slice(j0, j1))
            wx, wy = rng_x[win], rng_y[win]
            w = np.exp(-TILE_K * ((wx - tx) ** 2 + (wy - ty) ** 2) / (D * D)).astype(np.float32)
            wsum[win] += w
            if g is None or not len(g['weights']):
                cov_b[0][win] += w.astype(np.float16)
                continue
            c_, s_ = math.cos(-ang), math.sin(-ang)
            lx, ly = wx - tx, wy - ty
            sx = scx + c_ * lx - s_ * ly; sy = scy + s_ * lx + c_ * ly
            sp_ = g['spacing']
            Hs, Ws = g['weights'].shape[1:]
            iy = np.clip(np.round(sy / sp_).astype(int), 0, Hs - 1)
            ix = np.clip(np.round(sx / sp_).astype(int), 0, Ws - 1)
            As = g['weights'][:, iy, ix].astype(np.float32)
            As[0] = 1.0
            Cs = coverage(As)
            acc = cov_b[(slice(None),) + win].astype(np.float32)
            for l, lay in enumerate(g['layers']):
                if lay['summer'] and lay['tex'] not in ('', 'editor_grid_8'):
                    acc[slot_for(lay)] += w * Cs[l]
            cov_b[(slice(None),) + win] = acc.astype(np.float16)
        land = wsum > 1e-3
        if wet is not None:
            land &= ~wet                     # sea floor: battle scenes' grass and fields do not reach under the water
        R = road if road is not None else np.zeros(shape, np.float32)
        road_slot = next((k for k, nm in enumerate(names) if nm == 'yol'), None)
        for i in range(0, shape[0], 512):   # row bands keep the float32 working set small
            band = slice(i, min(shape[0], i + 512))
            C = cov_b[:, band].astype(np.float32) / np.maximum(wsum[band], 1e-3)
            if road_slot is not None:
                C *= (1 - R[band])
                C[road_slot] += R[band]
            Wn = to_weights(C)
            mband = land[band]
            for nm in list(maps):
                if nm in slot_of_name:
                    tgt = maps[nm][band]
                    tgt[mband] = Wn[slot_of_name[nm]][mband].astype(tgt.dtype)
                    maps[nm][band] = tgt
        del cov_b, g
        print(f'battle ground: {len(tiles)} tiles painted over {land.mean() * 100:.0f}% of the terrain')
    # Paint each settlement: coverage blend of its ground and the world's over its blend ring.
    painted = 0
    for t in towns:
        if t.id not in samples:
            continue
        layers, win, tt, ws = samples.pop(t.id)
        n = len(names)
        A = np.zeros((n,) + tt.shape, np.float32)
        for nm, m in maps.items():
            if nm in slot_of_name:
                A[slot_of_name[nm]] = m[win]
        A[0] = 1.0
        Cw = coverage(A)
        As = ws.astype(np.float32)
        As[0] = 1.0
        Cs = coverage(As)
        Cm = np.zeros_like(Cw)
        for l, lay in enumerate(layers):
            if not lay['summer'] or lay['tex'] in ('', 'editor_grid_8'):
                continue
            k = slot_tex.get(lay['tex'], phys_slot.get(lay['phys'], 0))
            Cm[k] += Cs[l]
        C = Cm * (1 - tt) + Cw * tt
        Wn = to_weights(C)
        for nm in list(maps):
            if nm in slot_of_name:
                maps[nm][win] = Wn[slot_of_name[nm]].astype(maps[nm].dtype)
        painted += 1
    print(f'settlement ground: {painted} settlements painted; palette ' +
          ', '.join(f'{tex} ({int(a / 1000)}k)' for tex, (a, _) in palette) + f'; {len(names)} of {max_slots} layer slots')
    return xs, names
