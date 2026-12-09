"""Per-node grass lists (--flora-palettes): every native battle scene's own grass layers grow where its tiles lie, with that
layer's own meshes, sizes, tints and densities, instead of the palette's four shared flora roles.

The engine can't take more than 16 terrain layers, and a layer's meshes are scene-wide. But a layer's flora is filed as one
season-list entry per <mesh>, each built over the whole map by 0x3E6950 against a weight image the side masks already
replace per node (TerrainFloraMasks). So each native grass layer becomes a "slot": its <mesh> entries per season are filed
as extra entries under a real carrier layer (FloraPalettes.cs), built by FloraStream with mask index 16 + slot, and the
masks come from a second side table: per node, the slots its tiles carry, each the native layer's own raw weight sampled
through the tile. Static RE: s5_flora_palettes_re.md (shared notes); census on build 60: 195 slots, 431-644 entries a season.

Files (module root, beside terrain_flora_masks_<world>.bin):
- terrain_flora_palette_<world>.txt: 'node <size> <x0> <y0>' (the nodes' grid in world metres), 'slot <i> <scene> <layer>' lines, then 'rec <slot> <season> <kind> <density> <seed>
  <colony_radius> <colony_threshold> <weight_offset> <size_min x,y,z> <size_max x,y,z> <albedo r,g,b>' (native season order:
  0 summer, 1 fall, 2 winter, 3 spring).
- terrain_flora_palette_<world>.bin: 'CWFP', u32 version 1, nodes x, nodes y, slots V; then for x, y (x * ny + y) and slots
  0..V-1 a u32 size and u64 offset (size 0: none); at an offset 64 bytes of the 8 x 8 coarse map (each cell the largest
  texel), then size x size bytes, rows as the side masks' (transposed with them)."""
import json
import os
import re
import struct

import numpy as np

import ground_layers as gl
import ground_stats as gs

SEASONS = ('summer', 'fall', 'winter', 'spring')
MESH = re.compile(r'<mesh ([^>]*?)/?>')
ATTR = re.compile(r'(\w+)="([^"]*)"')
MAX_RES = 129   # px a mask side at most: placement samples it by the node's normalized position (0x3E7761..0x3E7792), so any size fits


def _season_block(xml, season):
    m = re.search(r'<%s\b[^>]*?(/>|>.*?</%s>)' % (season, season), xml, re.S)
    return m.group(0) if m else ''


def _records(xml, fk):
    """{season index: [record attribute dicts]} of a native layer's non-tree flora (kinds the game knows)."""
    out = {}
    for si, season in enumerate(SEASONS):
        recs = []
        for m in MESH.finditer(_season_block(xml, season)):
            a = dict(ATTR.findall(m.group(1)))
            kind = fk.get(a.get('name', ''))
            if kind is None or kind.get('tree'):
                continue
            recs.append(a)
        if recs:
            out[si] = recs
    return out


def slots_for(M, modules, sids):
    """[(scene, layer index, layer name, {season: [records]})]: every native layer of these scenes with non-tree flora."""
    fk = gs.flora_kinds(modules)
    slots = []
    for sid in sorted(sids):
        g = gs.native_ground(M, sid)
        if g is None:
            continue
        for k, L in enumerate(g['layers']):
            recs = _records(L['xml'], fk)
            if recs and float(g['weights'][k].max()) > 0.0:
                slots.append((sid, k, L.get('name') or f'layer{k}', recs))
    return slots


def scene_slot_maps(M, sid, ks, margin=80.0, max_spacing=1.6):
    """(npy [len(ks), h, w] uint8 raw weights of the scene's layers ks over its playable area plus a margin, meta) cached in
    .cache/slots, on the same window and stride as native_ground.scene_roles."""
    modules = os.path.dirname(os.path.abspath(M))
    sd = gs.scene_dir(modules, sid)
    if sd is None:
        return None
    tbp = os.path.join(sd, 'terrain.bin')
    stamp = f"{','.join(map(str, ks))}:{os.path.getsize(tbp)}:{int(os.path.getmtime(tbp))}"
    d = os.path.join(gl.CACHE_DIR, 'slots')
    os.makedirs(d, exist_ok=True)
    npy, mj = os.path.join(d, f'{sid}.npy'), os.path.join(d, f'{sid}.json')
    if os.path.exists(npy) and os.path.exists(mj):
        meta = json.load(open(mj))
        if meta.get('stamp') == stamp:
            return npy, meta
    g = gs.native_ground(M, sid)
    if g is None:
        return None
    sp = g['spacing']
    win = gs.playable_window(sd, sp, g['weights'].shape[1:], margin=margin)
    st = max(1, int(round(max_spacing / sp - 0.25)))
    A = g['weights'][ks][:, slice(win[0].start, win[0].stop, st), slice(win[1].start, win[1].stop, st)]
    np.save(npy, np.clip(np.round(A.astype(np.float32) * 255), 0, 255).astype(np.uint8))
    meta = dict(stamp=stamp, spacing=sp * st, x0=(win[1].start or 0) * sp, y0=(win[0].start or 0) * sp, ks=list(ks))
    json.dump(meta, open(mj, 'w'))
    return npy, meta


def split_count(density, split):
    """--flora-palettes-split: into how many records a record of this density goes (1: as it is)."""
    return 1 if split <= 0 or density <= split else int(np.ceil((density / split) ** 2))


def write_records(path, slots, node_size, x0, y0, split=0.0):
    """split (--flora-palettes-split, S5 2026-11-03; S1's C2 frames: the stream builds a record whole in one frame and its worst
    frame was 38.1 ms against the role ground's 16.1): a record denser than split, with no colony, goes as k = ceil((d / split)^2)
    records of density d / sqrt(k) and their own seeds -- the engine places PLACE_C x density^2, so the same instances in all, each
    record about 1 / k of the build. A colony record (its spacing is the colony radius over the density) stays whole."""
    with open(path, 'w', encoding='utf-8', newline='\n') as fh:
        fh.write(f'node {node_size:.4f} {x0:.4f} {y0:.4f}\n')
        for i, (sid, k, name, recs) in enumerate(slots):
            fh.write(f'slot {i} {sid} {name.replace(" ", "_")}\n')
        for i, (sid, k, name, recs) in enumerate(slots):
            for si, rs in sorted(recs.items()):
                for a in rs:
                    d = float(a.get('density', '0') or 0)
                    k = split_count(d, split) if float(a.get('colony_radius', '0') or 0) <= 0 else 1
                    seed = int(float(a.get('seed_index', '0') or 0))
                    for j in range(k):
                        fh.write(' '.join(['rec', str(i), str(si), a['name'], a.get('density', '0') if k == 1 else f'{d / k ** 0.5:.3f}',
                                           str(seed + 97 * j) if k > 1 else a.get('seed_index', '0'), a.get('colony_radius', '0'),
                                           a.get('colony_threshold', '0'), a.get('weight_offset', '0.5'),
                                           a.get('size_min', '0.65, 0.65, 0.65').replace(' ', ''), a.get('size_max', '1.55, 1.55, 1.75').replace(' ', ''),
                                           a.get('albedo_multiplier', '1, 1, 1').replace(' ', '')]) + '\n')


RES = [MAX_RES]   # --flora-palette-res (R-155 gap 1, S5 12-02): 129 px left the grass in 12.7 m blocks; 513 (3.2 m) or 1025 (1.6 m, native's own)


def downsample(a, res=None, seed=0, thr=128, hard=None):
    """A node's mask (uint8, n x n) to at most res px a side. Each block is on (255) with the chance of its share of texels at
    or over thr (the step placement takes at 1 - weight_offset, 0.5 for the native grass layers), on a deterministic noise per
    seed: the layer keeps its native share of the ground. (By the largest texel of each block, S1's retest on 2026-11-03: a
    sparse layer's tufts filled whole 25 m blocks, biome_040's 2.0-6.8 x native, its bare ground dense scrub.)"""
    # hard (R-154 / D067, with a res other than 129): texels no grass may stand on (a road's core). A block touching one is off:
    # at 129 a 12.7 m block mostly of meadow was on over the whole road it held (vc14: 93 % of the flora on Sargot's carriageways)
    res = RES[0] if res is None else res
    n = a.shape[0]
    if n <= res:
        if hard is not None and hard.any():
            a = np.where(hard, 0, a).astype(np.uint8)
        return a
    f = -(-(n - 1) // (res - 1))
    m = (n - 1) // f + 1
    p = np.pad(a, ((0, m * f - n), (0, m * f - n)), mode='edge') if m * f > n else a[:m * f, :m * f]
    share = (p >= thr).reshape(m, f, m, f).mean(axis=(1, 3))
    u = np.random.default_rng(seed & 0xFFFFFFFF).random(share.shape)
    on = share > u
    if hard is not None and hard.any():
        hp = np.pad(hard, ((0, m * f - n), (0, m * f - n)), mode='edge') if m * f > n else hard[:m * f, :m * f]
        on &= ~hp.reshape(m, f, m, f).any(axis=(1, 3))
    return np.where(on, 255, 0).astype(np.uint8)


def write_masks(path, nodes, V, side):
    """side: {(x, y): {slot: uint8 n x n}}; the format in the module docstring."""
    table, pos, blobs = [], 20 + nodes * nodes * V * 12, []
    for x in range(nodes):
        for y in range(nodes):
            s = side.get((x, y)) or {}
            for k in range(V):
                a = s.get(k)
                if a is None:
                    table.append(struct.pack('<IQ', 0, 0))
                    continue
                size = a.shape[0]
                ci = np.arange(size) * 8 // size
                coarse = np.zeros((8, 8), np.uint8)
                np.maximum.at(coarse, (ci[:, None].repeat(size, 1), ci[None, :].repeat(size, 0)), a)
                table.append(struct.pack('<IQ', size, pos))
                blobs.append(coarse.tobytes())
                blobs.append(np.ascontiguousarray(a).tobytes())
                pos += 64 + size * size
    tmp = path + '.tmp'
    with open(tmp, 'wb') as fh:
        fh.write(b'CWFP' + struct.pack('<IIII', 1, nodes, nodes, V))
        for t in table:
            fh.write(t)
        for bl in blobs:
            fh.write(bl)
    os.replace(tmp, path)
    return pos
