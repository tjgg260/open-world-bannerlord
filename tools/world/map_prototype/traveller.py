#!/usr/bin/env python3
"""The traveller's map: a period itinerary map of the open world (design: ../MAP_UI_DESIGN.md section 9).

Run through render_map.py:
  python render_map.py --style traveller        the crude sheet (topology right, geometry wrong)
  python render_map.py --style traveller_fine   the same sheet nearly accurate (about 2 % distortion)
(--style precise, the default there, is the portolan-style map with the player's arrow.)

A credible medieval object, after the itinerary and regional maps of the 12th-14th centuries (Tabula Peutingeriana,
Matthew Paris's maps of Britain and his itinerary to Apulia, the Gough map) and the Arab and portolan-era sketch maps:
  - the roads are the backbone: the game's own fortification neighbour pairs (NavalDLC settlements_distance_cache_Default.bin,
    ROADS_DESIGN.md 2.1) routed over the land, with the distance between stops written in days on foot (navmesh length,
    so approximately right however the sheet is drawn);
  - pictorial, simplified geography: walled towns, castle towers, a few villages, humps for mountains, tree clumps for
    forests, rivers with bridges and fords, the sea in wavy hatching, named landmarks;
  - no player marker and no exact scale; a sun motif at each cardinal point and a rough "day's march" note;
  - aged, used paper: fold lines, creases, foxing, a stain, margin notes.
The crude sheet (the default traveller style) adds the period's real errors:
  - a strong, smooth, fold-free warp (Warp.crude): longer along the main routes and squeezed across them, turned some
    degrees, the road web spread out and empty land squeezed (a cartogram step), long wanders, islands moved and
    resized. Every road still joins the same places in the same order and nothing changes sides of a river or coast;
  - schematic coasts: smoothed hard, bays and peninsulas exaggerated or lost, simplified to a few strokes, guessed
    (looser, freehand, broken) where nobody travels; land at the world's edge runs off the sheet;
  - size by importance (towns by prosperity), fewer villages (only on the main roads), castles small;
  - mountains as chains of humps along the ridges near the roads, forests as clumps lining the roads they border;
  - rivers only where travellers know them, as straight strokes through the known crossings;
  - the land far from the roads left empty with notes ("here are wild hills", "unknown");
  - a looser hand and some names misspelled (written to the JSON as names_as_written).

Outputs (in --out; <p> is calradia_travellers_map, or calradia_travellers_map_fine for traveller_fine):
  <p>.png                      the sheet (--size px, default 3600)
  <p>_preview.jpg              1600 px preview
  <p>_annotated_preview.jpg    the same sheet with the owner's annotation layer (ticked towns, a pencilled route,
                               notes, a companion's "we are here" circle)
  <p>.json                     world <-> sheet transform, including the distortion grid and (crude) its inverse

The distortion means the sheet is NOT the world: world -> sheet is  q = p + D(p)  with p the precise-map pixel
(render_map.Layout.w2m) and D bilinear in the JSON grid (sheet -> world: p = q + E(q), the inverse grid). Anything the
game draws on this sheet (annotations, a companion's circle) goes through the same D, so it lands where the map's own
drawing puts that place.
"""
import collections
import heapq
import json
import math
import os
import struct
import time
import xml.etree.ElementTree as ET

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

import render_map as rm
from render_map import SS, INK, fimg, gblur, noise, smoothstep, lerp, iso_line, font, Occupancy, poly, line, ellipse

DAY_M = 3900.0          # a day's march on foot: 1.4 m/s over a 47-minute campaign day (GAMEPLAY_PLAN, Phase 1 pacing)

rm.FONT_CHOICES.update({
    'hand_black': ['OLDENGL.TTF', 'GOTHICB.TTF', 'GARABD.TTF', 'georgiab.ttf', 'timesbd.ttf'],
    'hand': ['MTCORSVA.TTF', 'LCALLIG.TTF', 'GARAIT.TTF', 'georgiai.ttf', 'timesi.ttf'],
    'hand_caps': ['GARA.TTF', 'CENTAUR.TTF', 'pala.ttf', 'georgia.ttf', 'times.ttf'],
    'ink_note': ['segoesc.ttf', 'LHANDW.TTF', 'MTCORSVA.TTF', 'georgiai.ttf'],
    'pencil': ['Inkfree.ttf', 'segoesc.ttf', 'LHANDW.TTF', 'georgiai.ttf'],
})

IRON = (44, 32, 28)            # iron-gall ink: the scribe's outlines and names
SEPIA = (92, 64, 40)
VERM = (158, 60, 38)           # faded vermilion: roads, distances, rubrics
RIVER_INK = (58, 90, 104)
SEA_TINT = (156, 172, 150)
MTN_FILL = (224, 204, 160)
GREEN_WASH = (112, 128, 70)
OCHRE = (206, 160, 70)
PAPER = (232, 216, 178)
GRAPHITE = (70, 70, 78)
OWNER_INK = (24, 22, 44)       # the owner's own, darker and bluer ink

TT_FOREST, TT_MOUNTAIN, TT_RIVER, TT_NONNAV, TT_BRIDGE, TT_UNDERBRIDGE = 4, 7, 11, 22, 17, 25

HAND_JITTER = 1.0       # the crude sheet's scribe has a looser hand (set by TravellerRenderer)

# The two traveller styles (MAP_UI_DESIGN 9.1). 'traveller' is the crude sheet, after the itinerary maps' real errors:
# topology right, geometry wrong. 'traveller_fine' is the earlier, nearly accurate sheet (about 2 % distortion).
STYLES = {
    'traveller': dict(crude=True, prefix='calradia_travellers_map'),
    'traveller_fine': dict(crude=False, prefix='calradia_travellers_map_fine'),
}


# ---------------------------------------------------------------------------------------------------------------------
# Small helpers

def remap(src, sx, sy, chunk=384):
    """Bilinear sample of src at float pixel coordinates (sx, sy), edge-clamped."""
    h, w = src.shape
    out = np.empty(sx.shape, np.float32)
    for r0 in range(0, sx.shape[0], chunk):
        X, Y = sx[r0:r0 + chunk], sy[r0:r0 + chunk]
        x0 = np.clip(np.floor(X).astype(np.int32), 0, w - 2)
        y0 = np.clip(np.floor(Y).astype(np.int32), 0, h - 2)
        fx = np.clip(X - x0, 0, 1)
        fy = np.clip(Y - y0, 0, 1)
        a, b = src[y0, x0], src[y0, x0 + 1]
        c, d = src[y0 + 1, x0], src[y0 + 1, x0 + 1]
        out[r0:r0 + chunk] = (a * (1 - fx) + b * fx) * (1 - fy) + (c * (1 - fx) + d * fx) * fy
    return out


def chaikin(pts, rounds=3):
    p = np.asarray(pts, np.float64)
    for _ in range(rounds):
        if len(p) < 3:
            break
        q = 0.75 * p[:-1] + 0.25 * p[1:]
        r = 0.25 * p[:-1] + 0.75 * p[1:]
        p = np.vstack([p[:1], np.column_stack([q, r]).reshape(-1, 2), p[-1:]])
    return p


def resample(pts, step):
    p = np.asarray(pts, np.float64)
    s = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(p, axis=0).T))])
    if s[-1] < step:
        return p
    t = np.arange(0, s[-1], step)
    t = np.append(t, s[-1])
    return np.column_stack([np.interp(t, s, p[:, 0]), np.interp(t, s, p[:, 1])])


def wobble(pts, rng, amp=0.6, wl=40.0, step=2.0):
    """A hand-drawn line: resampled, with a smooth random sideways drift."""
    p = resample(pts, step)
    if len(p) < 3:
        return p
    d = np.gradient(p, axis=0)
    n = np.column_stack([-d[:, 1], d[:, 0]])
    n /= np.maximum(np.hypot(n[:, 0], n[:, 1]), 1e-6)[:, None]
    k = max(2, int(len(p) * step / wl) + 2)
    ctrl = rng.normal(0, amp, k)
    off = np.interp(np.linspace(0, k - 1, len(p)), np.arange(k), ctrl)
    off[0] = off[-1] = 0
    return p + n * off[:, None]


def ink_line(d, pts, col, w, rng, alpha=235, vary=0.25, seg=10):
    """Polyline with a gently varying pen width (pieces of seg points)."""
    p = [tuple(v) for v in pts]
    if len(p) < 2:
        return
    ww = w
    for i in range(0, len(p) - 1, seg):
        ww = max(w * (1 - vary), min(w * (1 + vary), ww + rng.normal(0, w * vary * 0.5)))
        line(d, p[i:i + seg + 1], col + (alpha,), ww)


def bfs_label(mask):
    """4-connected component labels of a boolean grid (pure Python BFS; for grids of a few hundred cells a side)."""
    h, w = mask.shape
    lab = np.zeros((h, w), np.int32)
    m = mask.tolist()
    lab_l = [[0] * w for _ in range(h)]
    sizes = [0]
    cur = 0
    for y in range(h):
        row = m[y]
        for x in range(w):
            if row[x] and not lab_l[y][x]:
                cur += 1
                n = 0
                dq = collections.deque([(y, x)])
                lab_l[y][x] = cur
                while dq:
                    cy, cx = dq.popleft()
                    n += 1
                    for ny, nx in ((cy - 1, cx), (cy + 1, cx), (cy, cx - 1), (cy, cx + 1)):
                        if 0 <= ny < h and 0 <= nx < w and m[ny][nx] and not lab_l[ny][nx]:
                            lab_l[ny][nx] = cur
                            dq.append((ny, nx))
                sizes.append(n)
    return np.array(lab_l, np.int32), np.array(sizes)


def bfs_distance(src_mask):
    """Grid distance (8-connected, chamfer 1/1.414 approximated by BFS rings) from the True cells."""
    h, w = src_mask.shape
    INF = 1e9
    dist = np.full((h, w), INF, np.float32)
    pq = []
    ys, xs = np.nonzero(src_mask)
    for y, x in zip(ys.tolist(), xs.tolist()):
        dist[y, x] = 0
        pq.append((0.0, y, x))
    heapq.heapify(pq)
    dl = dist.tolist()
    nb = [(-1, 0, 1.0), (1, 0, 1.0), (0, -1, 1.0), (0, 1, 1.0), (-1, -1, 1.414), (-1, 1, 1.414), (1, -1, 1.414), (1, 1, 1.414)]
    while pq:
        dd, y, x = heapq.heappop(pq)
        if dd > dl[y][x]:
            continue
        for dy, dx, c in nb:
            ny, nx = y + dy, x + dx
            if 0 <= ny < h and 0 <= nx < w and dd + c < dl[ny][nx]:
                dl[ny][nx] = dd + c
                heapq.heappush(pq, (dd + c, ny, nx))
    return np.array(dl, np.float32)


def thin(m):
    """Zhang-Suen thinning of a binary image (numpy, vectorised per pass)."""
    m = (m > 0).astype(np.uint8)
    while True:
        changed = False
        for step in (0, 1):
            P = np.pad(m, 1)
            p2, p3, p4 = P[:-2, 1:-1], P[:-2, 2:], P[1:-1, 2:]
            p5, p6, p7 = P[2:, 2:], P[2:, 1:-1], P[2:, :-2]
            p8, p9 = P[1:-1, :-2], P[:-2, :-2]
            B = p2.astype(np.int32) + p3 + p4 + p5 + p6 + p7 + p8 + p9
            seq = [p2, p3, p4, p5, p6, p7, p8, p9, p2]
            A = sum(((seq[i] == 0) & (seq[i + 1] == 1)).astype(np.int32) for i in range(8))
            if step == 0:
                c1, c2 = (p2 * p4 * p6) == 0, (p4 * p6 * p8) == 0
            else:
                c1, c2 = (p2 * p4 * p8) == 0, (p2 * p6 * p8) == 0
            rem = (m == 1) & (B >= 2) & (B <= 6) & (A == 1) & c1 & c2
            if rem.any():
                m[rem] = 0
                changed = True
        if not changed:
            return m


def trace_skeleton(sk):
    """Polylines (lists of (x, y)) along a one-pixel skeleton."""
    ys, xs = np.nonzero(sk)
    pts = set(zip(xs.tolist(), ys.tolist()))
    nbr = {}
    for x, y in pts:      # m-adjacency: a diagonal step only where no orthogonal path joins the two pixels
        nb = []
        for dx in (-1, 0, 1):
            for dy in (-1, 0, 1):
                if (dx or dy) and (x + dx, y + dy) in pts:
                    if dx and dy and ((x + dx, y) in pts or (x, y + dy) in pts):
                        continue
                    nb.append((x + dx, y + dy))
        nbr[(x, y)] = nb
    used = set()
    lines = []

    def walk(a, b):
        path = [a, b]
        used.add(frozenset((a, b)))
        while True:
            cur = path[-1]
            if len(nbr[cur]) != 2:
                break
            nxt = [q for q in nbr[cur] if frozenset((cur, q)) not in used]
            if not nxt:
                break
            used.add(frozenset((cur, nxt[0])))
            path.append(nxt[0])
        return path
    for p in pts:
        if len(nbr[p]) != 2:
            for q in nbr[p]:
                if frozenset((p, q)) not in used:
                    lines.append(walk(p, q))
    for p in pts:   # loops
        for q in nbr[p]:
            if frozenset((p, q)) not in used:
                lines.append(walk(p, q))
    return lines


def contours(f, level=0.5):
    """Closed iso-lines of a 2-D field (marching squares; the field is padded below level so every line closes).
    Returns a list of (k, 2) arrays of (x, y) in the field's pixel coordinates."""
    g = np.pad(np.asarray(f, np.float64) - level, 1, constant_values=-max(level, 1e-3))
    b = g > 0
    idx = b[:-1, :-1] * 1 | b[:-1, 1:] * 2 | b[1:, 1:] * 4 | b[1:, :-1] * 8
    ii, jj = np.nonzero((idx > 0) & (idx < 15))
    adj = collections.defaultdict(list)
    for i, j, c in zip(ii.tolist(), jj.tolist(), idx[ii, jj].tolist()):
        top, bot, left, right = (0, i, j), (0, i + 1, j), (1, i, j), (1, i, j + 1)
        tl, tr, br, bl = bool(c & 1), bool(c & 2), bool(c & 4), bool(c & 8)
        if c in (5, 10):
            centre = g[i, j] + g[i, j + 1] + g[i + 1, j] + g[i + 1, j + 1] > 0
            if c == 5:
                pairs = [(top, right), (bot, left)] if centre else [(top, left), (right, bot)]
            else:
                pairs = [(top, left), (right, bot)] if centre else [(top, right), (bot, left)]
        else:
            e = [ed for ed, on in ((top, tl != tr), (right, tr != br), (bot, br != bl), (left, bl != tl)) if on]
            pairs = [(e[0], e[1])]
        for p_, q_ in pairs:
            adj[p_].append(q_)
            adj[q_].append(p_)

    def pt(e):
        k, i, j = e
        if k == 0:
            a, c = g[i, j], g[i, j + 1]
            return (j + a / (a - c) - 1, i - 1)
        a, c = g[i, j], g[i + 1, j]
        return (j - 1, i + a / (a - c) - 1)
    seen, rings = set(), []
    for e0 in list(adj):
        if e0 in seen:
            continue
        ring, prev, cur = [e0], None, e0
        seen.add(e0)
        while True:
            nb = adj[cur]
            nxt = nb[0] if nb[0] != prev else (nb[1] if len(nb) > 1 else None)
            if nxt is None or nxt == e0 or nxt in seen:
                break
            ring.append(nxt)
            seen.add(nxt)
            prev, cur = cur, nxt
        if len(ring) >= 3:
            rings.append(np.array([pt(e) for e in ring], np.float64))
    return rings


def dp_simplify(pts, tolf, keep=()):
    """Douglas-Peucker on an open polyline. tolf(x, y) gives the tolerance at a point (so the scribe can be careful in
    one place and careless in another); indices in keep always stay."""
    p = np.asarray(pts, np.float64)
    n = len(p)
    if n < 3:
        return p
    mark = np.zeros(n, bool)
    mark[0] = mark[-1] = True
    for k in keep:
        mark[k] = True
    ids = np.nonzero(mark)[0]
    stack = list(zip(ids[:-1].tolist(), ids[1:].tolist()))
    while stack:
        a, b = stack.pop()
        if b - a < 2:
            continue
        seg = p[a + 1:b]
        d = p[b] - p[a]
        ln = math.hypot(*d)
        if ln < 1e-9:
            dist = np.hypot(seg[:, 0] - p[a][0], seg[:, 1] - p[a][1])
        else:
            dist = np.abs(d[0] * (seg[:, 1] - p[a][1]) - d[1] * (seg[:, 0] - p[a][0])) / ln
        k = int(np.argmax(dist))
        if dist[k] > tolf(*seg[k]):
            m = a + 1 + k
            mark[m] = True
            stack += [(a, m), (m, b)]
    return p[mark]


def ring_area(p):
    x, y = p[:, 0], p[:, 1]
    return 0.5 * abs(float(np.dot(x, np.roll(y, -1)) - np.dot(y, np.roll(x, -1))))


def label_voronoi(labels):
    """Spread the non-zero labels of a grid over the zero cells (multi-source BFS, 4-connected)."""
    h, w = labels.shape
    out = labels.astype(np.int32).tolist()
    dq = collections.deque((y, x) for y, x in zip(*np.nonzero(labels)))
    while dq:
        y, x = dq.popleft()
        v = out[y][x]
        for ny, nx in ((y - 1, x), (y + 1, x), (y, x - 1), (y, x + 1)):
            if 0 <= ny < h and 0 <= nx < w and not out[ny][nx]:
                out[ny][nx] = v
                dq.append((ny, nx))
    return np.array(out, np.int32)


def poisson_neumann(rhs):
    """phi with lap(phi) = rhs - mean(rhs) on a square grid (unit spacing), zero normal gradient at the edges
    (mirror-extended FFT with the discrete Laplacian's eigenvalues)."""
    n0, n1 = rhs.shape
    r = rhs - rhs.mean()
    ext = np.block([[r, r[:, ::-1]], [r[::-1], r[::-1, ::-1]]])
    F = np.fft.fft2(ext)
    ky = np.fft.fftfreq(2 * n0) * 2 * math.pi
    kx = np.fft.fftfreq(2 * n1) * 2 * math.pi
    K = (2 - 2 * np.cos(ky))[:, None] + (2 - 2 * np.cos(kx))[None, :]
    K[0, 0] = 1
    P = F / -K
    P[0, 0] = 0
    return np.real(np.fft.ifft2(P))[:n0, :n1]


MISSPELL = [('v', 'u'), ('V', 'U'), ('ph', 'f'), ('th', 't'), ('ae', 'e'), ('k', 'c'), ('K', 'C'), ('c', 'k'), ('y', 'i'),
            ('i', 'y'), ('z', 's'), ('x', 'cs'), ('ou', 'u'), ('ll', 'l'), ('ss', 's'), ('w', 'u'), ('gh', 'g')]


def misspell(name, rng):
    """One scribal variant of a name: u for v, c for k, y for i, a doubled or dropped letter, an added final e..."""
    cands = [(a, b) for a, b in MISSPELL if a in name[1:] or (a[0].isupper() and name.startswith(a))]
    vow = 'aeiouy'
    dbl = [i for i in range(1, len(name) - 1) if name[i] in 'lnrst' and name[i - 1] in vow and name[i + 1] in vow]
    opts = [('rule', c) for c in cands] + [('double', i) for i in dbl]
    if name[-1] not in vow + 'h':
        opts.append(('e', None))
    if name.endswith('h'):
        opts.append(('droph', None))
    if not opts:
        return name
    kind, arg = opts[int(rng.integers(len(opts)))]
    if kind == 'rule':
        a, b = arg
        pos = [i for i in range(len(name)) if name.startswith(a, i) and (i > 0 or a[0].isupper())]
        i = pos[int(rng.integers(len(pos)))]
        out = name[:i] + b + name[i + len(a):]
    elif kind == 'double':
        out = name[:arg + 1] + name[arg] + name[arg + 1:]
    elif kind == 'e':
        out = name + 'e'
    else:
        out = name[:-1]
    return out[0].upper() + out[1:]


def fmt_days(m):
    """Days on foot, to the quarter, in a medieval hand: j, ij, iij for 1-3 (final i written j), with a fraction."""
    q = max(1, int(round(m / DAY_M * 4)))
    whole, frac = divmod(q, 4)
    roman = ['', 'j', 'ij', 'iij', 'iiij', 'v', 'vj', 'vij'][whole] if whole < 8 else str(whole)
    return roman + ['', '¼', '½', '¾'][frac]


# ---------------------------------------------------------------------------------------------------------------------
# Hand lettering

def hand_text(text, kind, size, colour, rng, jitter=1.0, tracking=0.0, alpha=1.0, angle=0.0):
    """A label as an RGBA image at SS x scale: each letter separately rotated and set on a drifting baseline, with
    uneven ink. Returns the image (cropped; (0, 0) is its top-left)."""
    jitter = jitter * HAND_JITTER
    f = font(kind, max(6, int(size * SS)))
    asc, desc = f.getmetrics()
    pad = int(size * SS * 0.45) + 2
    H = asc + desc + 2 * pad
    widths = [f.getlength(ch) for ch in text]
    W = int(sum(widths) * 1.08 + tracking * size * SS * max(0, len(text) - 1) + 2 * pad + size * SS)
    im = Image.new('RGBA', (max(W, 4), H), (0, 0, 0, 0))
    x, drift = float(pad), 0.0
    for ch, w in zip(text, widths):
        if ch.strip():
            ci = Image.new('RGBA', (int(w + 2 * pad) + 2, H), (0, 0, 0, 0))
            ImageDraw.Draw(ci).text((pad, pad + drift), ch, font=f, fill=colour + (255,))
            a = float(rng.normal(0, 2.0 * jitter))
            if abs(a) > 0.2:
                ci = ci.rotate(a, resample=Image.BICUBIC, center=(pad + w / 2, pad + asc * 0.6))
            im.alpha_composite(ci, (max(0, int(x - pad)), 0))
        drift = drift * 0.8 + rng.normal(0, 0.018 * size * SS * jitter)
        drift = max(-pad * 0.8, min(pad * 0.8, drift))
        x += w * (1 + rng.normal(0, 0.02 * jitter)) + tracking * size * SS
    bb = im.getbbox()
    if bb is None:
        return im.crop((0, 0, 2, 2))
    im = im.crop(bb)
    # uneven ink: a soft random density field
    a = np.asarray(im.split()[3], np.float32)
    h, w = a.shape
    g = rng.random((max(2, h // 10), max(2, w // 10))).astype(np.float32)
    g = np.asarray(fimg(g).resize((w, h), Image.BICUBIC))
    a = a * np.clip(0.72 + 0.34 * g, 0, 1) * alpha
    im.putalpha(Image.fromarray(np.clip(a, 0, 255).astype(np.uint8), 'L'))
    if angle:
        im = im.rotate(angle, resample=Image.BICUBIC, expand=True)
    return im


def halo_of(im, r=2.2, strength=0.55, col=PAPER):
    """A soft paper-coloured knock-out behind a label (the scribe leaves a gap in the hatching)."""
    m = int(r * SS * 2) + 2
    a = Image.new('L', (im.width + 2 * m, im.height + 2 * m), 0)
    a.paste(im.split()[3], (m, m))
    a = a.filter(ImageFilter.MaxFilter(2 * int(r * SS) + 1)).filter(ImageFilter.GaussianBlur(r * SS * 0.8))
    a = a.point(lambda v: int(v * strength))
    h = Image.new('RGBA', a.size, col + (0,))
    h.putalpha(a)
    return h, m


# ---------------------------------------------------------------------------------------------------------------------
# Glyphs (1x canvas coordinates, drawn on the SS x overlay)

def wash(d, pts, col, alpha, shift):
    """A colour wash, slightly off the outline as hand-colouring is."""
    poly(d, [(x + shift[0], y + shift[1]) for x, y in pts], fill=col + (alpha,))


def t_town(d, x, y, s, rng):
    """A little walled town: curtain wall with a gate, two flanking towers, a hall or church with a spire behind."""
    base = y + 9 * s
    W = 36 * s
    top = base - 9 * s
    sh = (rng.uniform(-1.2, 1.2), rng.uniform(-1.0, 0.6))
    paper = PAPER + (255,)
    # the hall / church behind
    hx = x + rng.uniform(-5, 5) * s
    hw, hh = 10 * s, rng.uniform(20, 25) * s
    poly(d, [(hx - hw / 2, top), (hx - hw / 2, base - hh), (hx + hw / 2, base - hh), (hx + hw / 2, top)], fill=paper, outline=IRON + (255,), width=0.95)
    sp = [(hx - hw / 2 - 1 * s, base - hh), (hx, base - hh - rng.uniform(11, 15) * s), (hx + hw / 2 + 1 * s, base - hh)]
    wash(d, sp, VERM, 150, sh)
    poly(d, sp, outline=IRON + (255,), width=0.95)
    line(d, [(hx, sp[1][1]), (hx, sp[1][1] - 4 * s)], IRON + (255,), 0.8)
    line(d, [(hx - 1.6 * s, sp[1][1] - 2.6 * s), (hx + 1.6 * s, sp[1][1] - 2.6 * s)], IRON + (255,), 0.8)
    ellipse(d, hx, base - hh + 5 * s, 1.2 * s, 2 * s, fill=IRON + (255,))
    # flanking towers
    for tx, th in ((x - 14 * s, rng.uniform(16, 19) * s), (x + 14 * s, rng.uniform(15, 18) * s)):
        tw = 7.5 * s
        poly(d, [(tx - tw / 2, base), (tx - tw / 2, base - th), (tx + tw / 2, base - th), (tx + tw / 2, base)], fill=paper, outline=IRON + (255,), width=0.95)
        roof = [(tx - tw / 2 - 1.2 * s, base - th), (tx, base - th - tw * 1.3), (tx + tw / 2 + 1.2 * s, base - th)]
        wash(d, roof, VERM, 150, sh)
        poly(d, roof, outline=IRON + (255,), width=0.95)
        ellipse(d, tx, base - th + 4.5 * s, 0.9 * s, 1.5 * s, fill=IRON + (255,))
    # the curtain wall in front, crenellated, with a gate
    cr = rm.crenel_top(x - W / 2 + 4 * s, x + W / 2 - 4 * s, top, 5, 2.6 * s)
    wall = [(x - W / 2 + 4 * s, base)] + cr + [(x + W / 2 - 4 * s, base)]
    poly(d, wall, fill=paper, outline=IRON + (255,), width=1.05)
    gw, gh = 5.5 * s, 6.5 * s
    gate = [(x - gw / 2, base)] + [(x + gw / 2 * math.cos(a), base - gh + gw / 2 - gw / 2 * math.sin(a)) for a in np.linspace(math.pi, 0, 9)] + [(x + gw / 2, base)]
    poly(d, gate, fill=IRON + (255,))
    for k in (0.4, 0.72):
        line(d, [(x - W / 2 + 5 * s, top + 9 * s * k), (x - gw / 2 - 1, top + 9 * s * k)], SEPIA + (130,), 0.5)
        line(d, [(x + gw / 2 + 1, top + 9 * s * k), (x + W / 2 - 5 * s, top + 9 * s * k)], SEPIA + (130,), 0.5)
    return (x - W / 2 - 1, base - 42 * s, x + W / 2 + 1, base + 2)


def t_castle(d, x, y, s, rng):
    """A single crenellated tower on a mound."""
    base = y + 7 * s
    w, h = 9 * s, rng.uniform(15, 18) * s
    mound = [(x - w * 1.3 + w * 2.6 * t, base - 3 * s * math.sin(math.pi * t)) for t in np.linspace(0, 1, 12)]
    poly(d, mound + [(x + w * 1.3, base), (x - w * 1.3, base)], fill=(214, 194, 146, 255))
    line(d, mound, IRON + (230,), 0.8)
    top = base - 2.4 * s - h
    cr = rm.crenel_top(x - w / 2 - 1.2 * s, x + w / 2 + 1.2 * s, top, 3, 2.8 * s)
    body = [(x - w / 2, base - 2.4 * s), (x - w / 2, top + 3 * s), (x - w / 2 - 1.2 * s, top + 1.4 * s)] + cr + \
           [(x + w / 2 + 1.2 * s, top + 1.4 * s), (x + w / 2, top + 3 * s), (x + w / 2, base - 2.4 * s)]
    poly(d, body, fill=PAPER + (255,), outline=IRON + (255,), width=1.0)
    ellipse(d, x, top + 7 * s, 0.9 * s, 1.7 * s, fill=IRON + (255,))
    poly(d, [(x - 1.8 * s, base - 2.4 * s), (x - 1.8 * s, base - 6 * s), (x + 1.8 * s, base - 6 * s), (x + 1.8 * s, base - 2.4 * s)], fill=IRON + (255,))
    pole = top - 2.8 * s - 8 * s
    line(d, [(x, top - 2.8 * s), (x, pole)], IRON + (255,), 0.75)
    pen = [(x, pole), (x + 7 * s, pole + 1.8 * s), (x, pole + 3.6 * s)]
    wash(d, pen, VERM, 170, (0.6, 0.4))
    poly(d, pen, outline=IRON + (230,), width=0.6)
    return (x - w * 1.3 - 1, pole - 1, x + w * 1.3 + 1, base + 2)


def t_village(d, x, y, s, rng):
    """A small church with a cross, a house beside it."""
    base = y + 4 * s
    cw, ch = 7 * s, 5 * s
    poly(d, [(x - cw / 2, base), (x - cw / 2, base - ch), (x + cw / 2, base - ch), (x + cw / 2, base)], fill=PAPER + (255,), outline=IRON + (255,), width=0.8)
    roof = [(x - cw / 2 - 0.8 * s, base - ch), (x, base - ch - 4.5 * s), (x + cw / 2 + 0.8 * s, base - ch)]
    wash(d, roof, VERM, 120, (0.6, -0.4))
    poly(d, roof, outline=IRON + (255,), width=0.8)
    cx_, cy_ = x, base - ch - 4.5 * s
    line(d, [(cx_, cy_), (cx_, cy_ - 3.6 * s)], IRON + (255,), 0.7)
    line(d, [(cx_ - 1.3 * s, cy_ - 2.4 * s), (cx_ + 1.3 * s, cy_ - 2.4 * s)], IRON + (255,), 0.7)
    hx = x + 6.5 * s * (1 if rng.random() < 0.5 else -1)
    poly(d, [(hx - 2.6 * s, base + 0.5), (hx - 2.6 * s, base - 3 * s), (hx + 2.6 * s, base - 3 * s), (hx + 2.6 * s, base + 0.5)], fill=PAPER + (255,), outline=IRON + (240,), width=0.7)
    poly(d, [(hx - 3.2 * s, base - 3 * s), (hx, base - 6 * s), (hx + 3.2 * s, base - 3 * s)], outline=IRON + (240,), width=0.7)
    return (min(x, hx) - 5 * s, base - ch - 9 * s, max(x, hx) + 5 * s, base + 2)


def t_hump(d, x, y, w, h, rng, peak=False, hatch=True):
    """A mountain as the period draws it: a rounded hump (or a taller peak) with hatching on the shaded east side."""
    skew = rng.uniform(-0.12, 0.12)
    ex = 1.25 if peak else rng.uniform(0.6, 0.85)
    ts = np.linspace(0, 1, 18)
    pts = [(x - w / 2 + w * t, y - h * max(0.0, math.sin(math.pi * min(1, max(0, t + skew * math.sin(math.pi * t))))) ** ex) for t in ts]
    poly(d, pts + [(x + w / 2, y), (x - w / 2, y)], fill=MTN_FILL + (238,))
    ink_line(d, pts, IRON, 1.05 if not peak else 1.25, rng, alpha=240, vary=0.15, seg=6)
    if hatch:
        n = max(3, int(w / 4.2))
        for k in range(n):
            t = 0.52 + 0.42 * (k + rng.uniform(0, 0.6)) / n
            i = min(len(pts) - 1, int(t * (len(pts) - 1)))
            px, py = pts[i]
            ln = (y - py) * rng.uniform(0.45, 0.8)
            line(d, [(px - 0.4, py + 1.2), (px - 0.4 - ln * 0.18, py + 1.2 + ln)], SEPIA + (190,), 0.55)
    return (x - w / 2, y - h, x + w / 2, y)


def t_tree(d, x, y, s, kind, rng):
    if kind == 'conifer':
        h, w = 11 * s, 5.4 * s
        tri = [(x, y - h), (x + w / 2, y - 2.2 * s), (x - w / 2, y - 2.2 * s)]
        wash(d, tri, GREEN_WASH, 120, (0.7, 0.3))
        poly(d, tri, outline=IRON + (225,), width=0.7)
        for k in (0.4, 0.65):
            yy = y - h + (h - 2.2 * s) * k
            hw = w / 2 * k
            line(d, [(x - hw * 0.8, yy + 1.2), (x, yy - 0.6), (x + hw * 0.8, yy + 1.2)], IRON + (170,), 0.5)
        line(d, [(x, y), (x, y - 2.2 * s)], IRON + (225,), 0.7)
    elif kind == 'acacia':
        line(d, [(x, y), (x, y - 5 * s)], IRON + (225,), 0.7)
        cr = [(x - 5 * s + 10 * s * t, y - 5 * s - 2.5 * s * math.sin(math.pi * t)) for t in np.linspace(0, 1, 9)]
        wash(d, cr + [(x + 5 * s, y - 5 * s)], (150, 140, 80), 130, (0.5, 0.3))
        line(d, cr + [(x - 5 * s, y - 5 * s)], IRON + (225,), 0.7)
    else:
        r = 3.6 * s
        cy = y - 3.5 * s - r
        pts = []
        nb = 7
        for k in range(nb * 4 + 1):
            a = k / (nb * 4) * 2 * math.pi
            bump = 1 + 0.12 * abs(math.sin(a * nb / 2))
            pts.append((x + r * bump * math.cos(a), cy + r * 0.95 * bump * math.sin(a)))
        wash(d, pts, GREEN_WASH, 120, (0.8, 0.4))
        line(d, pts, IRON + (225,), 0.7)
        line(d, [(x, y), (x, cy + r * 0.8)], IRON + (225,), 0.75)
        line(d, [(x + r * 0.2, cy + r * 0.2), (x + r * 0.55, cy - r * 0.15)], IRON + (150,), 0.45)


def t_ship(d, x, y, s, rng, flip=False):
    """A cog under sail."""
    sg = -1 if flip else 1
    hull = [(x - 16 * s, y - 4 * s), (x - 12 * s, y + 3 * s), (x + 11 * s, y + 3 * s), (x + 16 * s, y - 5 * s)]
    hull = [(x + (px - x) * sg, py) for px, py in hull]
    poly(d, hull + [(x + 16 * s * sg, y - 3 * s), (x - 16 * s * sg, y - 2.5 * s)], fill=(196, 160, 110, 255), outline=IRON + (255,), width=1.0)
    line(d, [(x - 14 * s * sg, y - 1.5 * s), (x + 14 * s * sg, y - 2 * s)], IRON + (180,), 0.6)
    line(d, [(x, y - 3 * s), (x, y - 27 * s)], IRON + (255,), 1.0)
    sail = [(x - 9 * s, y - 24 * s), (x + 9 * s, y - 24 * s), (x + 10 * s, y - 8 * s), (x - 8 * s, y - 8 * s)]
    sail = [(px, py) for px, py in sail]
    curve = [(x - 9 * s + 18 * s * t, y - 24 * s + 1.5 * s * math.sin(math.pi * t)) for t in np.linspace(0, 1, 8)]
    curve2 = [(x - 8 * s + 18 * s * t, y - 8 * s + 3 * s * math.sin(math.pi * t)) for t in np.linspace(1, 0, 8)]
    wash(d, curve + curve2, (238, 228, 200), 255, (0, 0))
    wash(d, curve + curve2, VERM, 70, (0.8, 0.5))
    poly(d, curve + curve2, outline=IRON + (255,), width=0.9)
    line(d, [(x, y - 24 * s), (x, y - 8 * s)], VERM + (200,), 1.4)
    pen = [(x, y - 27 * s), (x + 7 * s * sg, y - 25.5 * s), (x, y - 24 * s)]
    wash(d, pen, VERM, 200, (0, 0))
    return (x - 17 * s, y - 28 * s, x + 17 * s, y + 4 * s)


def t_sun(d, cx, cy, r, mode, rng):
    """The sun with a face, full (noon), rising or setting (half above a horizon line); rays alternate straight and wavy."""
    gold = OCHRE
    clip_y = cy if mode in ('rising', 'setting') else 1e9
    n = 16
    for k in range(n):
        a = k / n * 2 * math.pi + (0.1 if mode == 'setting' else 0)
        r0, r1 = r * 1.12, r * (1.75 if k % 2 == 0 else 1.5)
        pts = []
        for t in np.linspace(0, 1, 10):
            rr = r0 + (r1 - r0) * t
            off = (math.sin(t * math.pi * 3) * r * 0.08) if k % 2 else 0
            pts.append((cx + rr * math.cos(a) - off * math.sin(a), cy + rr * math.sin(a) + off * math.cos(a)))
        if all(p[1] <= clip_y - 2 for p in pts):
            line(d, pts, IRON + (230,), 1.0 if k % 2 == 0 else 0.8)
    if mode in ('rising', 'setting'):
        arc = [(cx + r * math.cos(a), cy - r * math.sin(a)) for a in np.linspace(0, math.pi, 30)]
        wash(d, arc, gold, 190, (0.8, -0.6))
        line(d, arc, IRON + (255,), 1.3)
        line(d, [(cx - r * 2.0, cy), (cx + r * 2.0, cy)], IRON + (255,), 1.2)
        for k in range(1, 4):
            yy = cy + k * 4.5
            line(d, [(cx - r * (1.8 - k * 0.35) + i * 4, yy + 1.2 * math.sin(i * 1.3)) for i in range(int(r * (3.6 - k * 0.7) / 4))],
                 RIVER_INK + (200,), 0.8)
        ey = cy - r * 0.45
        ellipse(d, cx - r * 0.3, ey, r * 0.08, r * 0.06, fill=IRON + (255,))
        ellipse(d, cx + r * 0.3, ey, r * 0.08, r * 0.06, fill=IRON + (255,))
        line(d, [(cx - r * 0.25, cy - r * 0.15), (cx, cy - r * 0.08), (cx + r * 0.25, cy - r * 0.15)], IRON + (230,), 0.9)
    else:
        circ = [(cx + r * math.cos(a), cy + r * math.sin(a)) for a in np.linspace(0, 2 * math.pi, 40)]
        wash(d, circ, gold, 190, (0.8, -0.6))
        line(d, circ, IRON + (255,), 1.3)
        ellipse(d, cx - r * 0.33, cy - r * 0.2, r * 0.09, r * 0.07, fill=IRON + (255,))
        ellipse(d, cx + r * 0.33, cy - r * 0.2, r * 0.09, r * 0.07, fill=IRON + (255,))
        line(d, [(cx, cy - r * 0.15), (cx - r * 0.07, cy + r * 0.15), (cx + r * 0.05, cy + r * 0.17)], IRON + (220,), 0.8)
        line(d, [(cx - r * 0.3, cy + r * 0.38), (cx, cy + r * 0.5), (cx + r * 0.3, cy + r * 0.38)], IRON + (230,), 0.9)


def t_star(d, cx, cy, r):
    """The pole star: an eight-pointed star."""
    pts = []
    for k in range(16):
        a = k / 16 * 2 * math.pi - math.pi / 2
        rr = r if k % 2 == 0 else r * 0.38
        if k % 4 == 2:
            rr = r * 0.62
        pts.append((cx + rr * math.cos(a), cy + rr * math.sin(a)))
    wash(d, pts, OCHRE, 170, (0.6, -0.5))
    poly(d, pts, outline=IRON + (255,), width=1.1)
    ellipse(d, cx, cy, r * 0.12, r * 0.12, fill=IRON + (255,))


# ---------------------------------------------------------------------------------------------------------------------
# The distortion field

class Warp:
    """q = p + D(p) on the map square (pixels), D stored on an n x n grid and interpolated bilinearly.
    fine():  a few long sinusoids (about 2 % of the map), a small rotation, extra noise where the land is thinly settled.
    crude(): the itinerary maps' errors (see crude's doc). Both are smooth and fold-free, so the topology holds."""

    def __init__(self, MS, n, dx, dy):
        self.MS, self.n = MS, n
        self.dx, self.dy = np.asarray(dx, np.float32), np.asarray(dy, np.float32)
        self.inv = None
        self.stats = {}

    @classmethod
    def fine(cls, MS, seed, certainty, amp=0.022, rot_deg=1.3, n=65):
        rng = np.random.default_rng(seed + 501)
        g = np.linspace(0, MS, n)
        X, Y = np.meshgrid(g, g)
        dx = np.zeros_like(X)
        dy = np.zeros_like(X)
        for D in (dx, dy):
            for k in range(3):
                th = rng.uniform(0, 2 * math.pi)
                lam = rng.uniform(0.6, 1.4) * MS
                a = amp * MS * rng.uniform(0.25, 0.5)
                D += a * np.sin(2 * math.pi * (X * math.cos(th) + Y * math.sin(th)) / lam + rng.uniform(0, 2 * math.pi))
        r = math.radians(rot_deg)
        c = MS / 2
        dx += (X - c) * (math.cos(r) - 1) - (Y - c) * math.sin(r)
        dy += (X - c) * math.sin(r) + (Y - c) * (math.cos(r) - 1)
        # vaguer where few people live: extra wander up to ~1.5 % of the map
        cert = np.asarray(fimg(certainty.astype(np.float32)).resize((n, n), Image.BILINEAR))
        for D, sd in ((dx, 11), (dy, 12)):
            nz = noise((n, n), 4, seed + 600 + sd, 2, 0.5) - 0.5
            D += nz * 2 * 0.015 * MS * (1 - cert)
        # the whole drawing shrinks a touch so the frame keeps it
        dx -= (X - c) * 0.012
        dy -= (Y - c) * 0.012
        return cls(MS, n, dx, dy)

    CRUDE = dict(stretch=0.35, squash=0.25, rot=(6, 9), carto=0.14, sine=(0.045, 0.06), lam=(1.3, 2.4), unknown=0.035,
                 isl_shift=(0.03, 0.055))

    @classmethod
    def crude(cls, MS, seed, cert, dens, content, islands, axis_pts, n=97, strength=1.0, min_det=0.3, amps=None):
        """The itinerary maps' kind of error (MAP_UI_DESIGN 9.1):
          - the whole drawn longer along the main routes and squeezed across them, and turned some degrees
            (Matthew Paris drew Britain along the Dover-Newcastle road; the Peutinger table squeezes north-south);
          - room by information: the well-travelled road web is spread out, empty land and sea squeezed
            (a density-equalising cartogram step: D = k grad(phi), lap(phi) = density - mean);
          - a few long sinusoid wanders and extra wander where the land is unknown;
          - islands moved and resized (local bumps of translation and scale).
        Then the drawing is fitted to the frame, and the non-affine part is scaled down until the field cannot fold
        (det(I + grad D) >= min_det everywhere), so every road, coast and river keeps its sides.
        cert, dens: square source-space grids; content: (k, 2) source points that must fit the frame; islands: list of
        (cx, cy, r) in source pixels; axis_pts: (k, 2) points of the main roads."""
        am = dict(cls.CRUDE, **(amps or {}))
        rng = np.random.default_rng(seed + 503)
        g = np.linspace(0, MS, n)
        X, Y = np.meshgrid(g, g)
        c = MS / 2
        h = MS / (n - 1)
        # 1. the global shape: longer along the routes, narrower across, turned
        P = axis_pts - axis_pts.mean(axis=0)
        _, evec = np.linalg.eigh(np.cov(P.T))
        u = evec[:, -1]
        v = np.array([-u[1], u[0]])
        stretch, squash = 1.0 + am['stretch'] * strength, 1.0 - am['squash'] * strength
        rot = math.radians(float(rng.choice([-1, 1])) * rng.uniform(*am['rot']) * strength)
        R = np.array([[math.cos(rot), -math.sin(rot)], [math.sin(rot), math.cos(rot)]])
        A = R @ (stretch * np.outer(u, u) + squash * np.outer(v, v))
        rx, ry = X - c, Y - c
        gdx = A[0, 0] * rx + A[0, 1] * ry - rx
        gdy = A[1, 0] * rx + A[1, 1] * ry - ry
        # 2. room by information
        rho = np.asarray(fimg(dens.astype(np.float32)).resize((n, n), Image.BILINEAR)).astype(np.float64)
        phi = poisson_neumann(rho)
        cy_, cx_ = np.gradient(phi)
        mag = float(np.max(np.hypot(cx_, cy_))) or 1.0
        cdx, cdy = cx_ / mag * am['carto'] * MS, cy_ / mag * am['carto'] * MS
        # 3. long wanders
        sdx, sdy = np.zeros_like(X), np.zeros_like(X)
        for D_ in (sdx, sdy):
            for k in range(3):
                th = rng.uniform(0, 2 * math.pi)
                lam = rng.uniform(*am['lam']) * MS
                D_ += MS * rng.uniform(*am['sine']) * np.sin(2 * math.pi * (X * math.cos(th) + Y * math.sin(th)) / lam + rng.uniform(0, 2 * math.pi))
        # 4. more wander where nobody goes
        cg = np.asarray(fimg(cert.astype(np.float32)).resize((n, n), Image.BILINEAR))
        udx = (noise((n, n), 3, seed + 611, 2, 0.5) - 0.5) * 2 * am['unknown'] * MS * (1 - cg)
        udy = (noise((n, n), 3, seed + 612, 2, 0.5) - 0.5) * 2 * am['unknown'] * MS * (1 - cg)
        # 5. islands moved and resized
        idx_, idy_ = np.zeros_like(X), np.zeros_like(X)
        for ix, iy, ir in islands:
            ang = rng.uniform(0, 2 * math.pi)
            t = MS * rng.uniform(*am['isl_shift'])
            k = rng.uniform(0.62, 0.8) if rng.random() < 0.5 else rng.uniform(1.25, 1.5)
            d = np.hypot(X - ix, Y - iy)
            r_in = ir * 1.25
            w_t = smoothstep(r_in + max(0.14 * MS, 3 * t), r_in, d)
            w_s = smoothstep(r_in * 2.4, r_in, d)
            idx_ += w_t * t * math.cos(ang) + w_s * (k - 1) * (X - ix)
            idy_ += w_t * t * math.sin(ang) + w_s * (k - 1) * (Y - iy)
        ldx = cdx + sdx + udx + idx_
        ldy = cdy + sdy + udy + idy_
        cont = np.asarray(content, np.float64)
        kk = strength
        for it in range(14):
            dx, dy = gdx + kk * ldx, gdy + kk * ldy
            # fit what the travellers know (roads and places) to the frame, centred; unknown land may run off it
            w = cls(MS, n, dx, dy)
            qx, qy = w.fwd(cont[:, 0], cont[:, 1])
            x0, x1, y0, y1 = float(qx.min()), float(qx.max()), float(qy.min()), float(qy.max())
            s = min(MS * 0.9 / (x1 - x0), MS * 0.9 / (y1 - y0))
            ox, oy = c - s * (x0 + x1) / 2, c - s * (y0 + y1) / 2
            dx = s * (X + dx) + ox - X
            dy = s * (Y + dy) + oy - Y
            gxx = np.gradient(dx, h, axis=1)
            gxy = np.gradient(dx, h, axis=0)
            gyx = np.gradient(dy, h, axis=1)
            gyy = np.gradient(dy, h, axis=0)
            det = ((1 + gxx) * (1 + gyy) - gxy * gyx) / (s * s)
            if float(det.min()) >= min_det:
                break
            kk *= 0.88
        w = cls(MS, n, dx, dy)
        # how wrong is it: the displacement left after the best-fitting similarity (rotation, scale, shift)
        qx, qy = w.fwd(cont[:, 0], cont[:, 1])
        pc, qc = cont - cont.mean(axis=0), np.column_stack([qx, qy]) - [qx.mean(), qy.mean()]
        zp, zq = pc[:, 0] + 1j * pc[:, 1], qc[:, 0] + 1j * qc[:, 1]
        a_ = np.vdot(zp, zq) / np.vdot(zp, zp)
        res = np.abs(zq - a_ * zp) / abs(a_)
        loc = np.sqrt(np.clip(det * s * s, 1e-6, None)) / abs(a_)
        w.stats = dict(local_strength=round(kk, 3), min_det=round(float(det.min()), 3), fit_scale=round(s, 3),
                       rotation_deg=round(math.degrees(np.angle(a_)), 1), mean_scale=round(abs(a_), 3),
                       residual_rms_pct=round(float(np.sqrt(np.mean(res ** 2))) / MS * 100, 1),
                       residual_max_pct=round(float(res.max()) / MS * 100, 1),
                       local_scale_p5_p95=[round(float(np.percentile(loc, 5)), 2), round(float(np.percentile(loc, 95)), 2)])
        return w

    def local_scale(self, px, py, h=4.0):
        """sqrt(det J) of the warp at a source point (sheet px per source px)."""
        x0, y0 = self.fwd(px - h, py)
        x1, y1 = self.fwd(px + h, py)
        x2, y2 = self.fwd(px, py - h)
        x3, y3 = self.fwd(px, py + h)
        j = ((x1 - x0) * (y3 - y2) - (y1 - y0) * (x3 - x2)) / (4 * h * h)
        return float(math.sqrt(max(1e-6, float(j))))

    def build_inverse(self, n=161):
        """The inverse field on its own grid: p = q + E(q) (Newton per grid point, finite-difference Jacobian)."""
        MS = self.MS
        g = np.linspace(0, MS, n)
        QX, QY = np.meshgrid(g, g)
        PX, PY = QX.copy(), QY.copy()
        for _ in range(4):
            dx, dy = self.D(PX, PY)
            PX, PY = QX - dx, QY - dy
        hh = 0.5
        for _ in range(8):
            fx, fy = self.fwd(PX, PY)
            rx, ry = fx - QX, fy - QY
            ax, ay = self.fwd(PX + hh, PY)
            bx, by = self.fwd(PX, PY + hh)
            j11, j21 = (ax - fx) / hh, (ay - fy) / hh
            j12, j22 = (bx - fx) / hh, (by - fy) / hh
            det = j11 * j22 - j12 * j21
            det = np.where(np.abs(det) < 1e-6, 1e-6, det)
            PX = PX - (j22 * rx - j12 * ry) / det
            PY = PY - (-j21 * rx + j11 * ry) / det
        fx, fy = self.fwd(PX, PY)
        self.inv = dict(n=n, ex=(PX - QX).astype(np.float32), ey=(PY - QY).astype(np.float32))
        return float(np.max(np.hypot(fx - QX, fy - QY)))

    def E(self, qx, qy):
        n, MS = self.inv['n'], self.MS
        f = (n - 1) / MS
        u = np.clip(np.asarray(qx, np.float64) * f, 0, n - 1.0001)
        v = np.clip(np.asarray(qy, np.float64) * f, 0, n - 1.0001)
        i, j = np.floor(v).astype(int), np.floor(u).astype(int)
        fu, fv = u - j, v - i
        out = []
        for G in (self.inv['ex'], self.inv['ey']):
            a = G[i, j] * (1 - fu) + G[i, j + 1] * fu
            b = G[i + 1, j] * (1 - fu) + G[i + 1, j + 1] * fu
            out.append(a * (1 - fv) + b * fv)
        return out[0], out[1]

    def D(self, px, py):
        px = np.asarray(px, np.float64)
        py = np.asarray(py, np.float64)
        f = (self.n - 1) / self.MS
        u = np.clip(px * f, 0, self.n - 1.0001)
        v = np.clip(py * f, 0, self.n - 1.0001)
        i, j = np.floor(v).astype(int), np.floor(u).astype(int)
        fu, fv = u - j, v - i
        out = []
        for G in (self.dx, self.dy):
            a = G[i, j] * (1 - fu) + G[i, j + 1] * fu
            b = G[i + 1, j] * (1 - fu) + G[i + 1, j + 1] * fu
            out.append(a * (1 - fv) + b * fv)
        return out[0], out[1]

    def fwd(self, px, py):
        dx, dy = self.D(px, py)
        return np.asarray(px) + dx, np.asarray(py) + dy

    def inverse_maps(self, size):
        """For every output pixel, the source pixel (two fixed-point iterations of p = q - D(p))."""
        sx = np.empty((size, size), np.float32)
        sy = np.empty((size, size), np.float32)
        xs = np.arange(size, dtype=np.float64) + 0.5
        for r0 in range(0, size, 256):
            ys = np.arange(r0, min(size, r0 + 256), dtype=np.float64) + 0.5
            QX, QY = np.meshgrid(xs, ys)
            if self.inv is not None:
                ex, ey = self.E(QX, QY)
                PX, PY = QX + ex, QY + ey
            else:
                PX, PY = QX.copy(), QY.copy()
                for _ in range(3):
                    dx, dy = self.D(PX, PY)
                    PX, PY = QX - dx, QY - dy
            sx[r0:r0 + len(ys)] = PX - 0.5
            sy[r0:r0 + len(ys)] = PY - 0.5
        return sx, sy


# ---------------------------------------------------------------------------------------------------------------------
# The renderer

class TravellerRenderer(rm.MapRenderer):

    def __init__(self, a):
        super().__init__(a)
        global HAND_JITTER
        st = STYLES[getattr(a, 'style', 'traveller')]
        self.crude, self.prefix = st['crude'], st['prefix']
        HAND_JITTER = 1.45 if self.crude else 1.0
        self.trng = np.random.default_rng(a.seed + 1000)
        self.blits = []          # (image at SS, x, y in 1x px, halo)
        self.region_labels = []  # drawn first, under everything
        self.spelled = {}        # settlement id -> the name as this scribe wrote it

    # -- extra data ------------------------------------------------------------------------------------------------
    def load_extra(self):
        w = self.w
        root = ET.parse(os.path.join(w.modules, r'NavalDLC\ModuleData\settlements.xml')).getroot()
        for s in root:
            comp = s.find('Components')
            if comp is None or not len(comp):
                continue
            c0 = comp[0]
            sid = s.get('id')
            if sid in self.sett and c0.get('hearth'):
                self.sett[sid]['hearth'] = float(c0.get('hearth'))
            if sid in self.sett and c0.get('prosperity'):
                self.sett[sid]['prosperity'] = float(c0.get('prosperity'))
        # the game's own neighbour graph and its navmesh path lengths
        p = os.path.join(w.modules, 'NavalDLC', 'ModuleData', 'DistanceCaches', 'settlements_distance_cache_Default.bin')
        self.pairs, self.pair_m = [], {}
        if os.path.exists(p):
            dist, nb = read_distance_cache(p)
            und = sorted({tuple(sorted(q)) for q in nb})
            for a_, c_ in und:
                if a_ in self.sett and c_ in self.sett:
                    self.pairs.append((a_, c_))
                    d = dist.get((a_, 0, c_, 0)) or dist.get((c_, 0, a_, 0))
                    if d and d < 1e6:
                        self.pair_m[(a_, c_)] = d * w.map_scale
        print(f'neighbour graph: {len(self.pairs)} fortification pairs, {len(self.pair_m)} with navmesh lengths')
        # bridge sites: UnderBridge faces (with Bridge decks), clustered at 400 m
        cents = []
        for t in (TT_UNDERBRIDGE, TT_BRIDGE):
            for pts in self.faces.get(t, []):
                a = np.array(pts)
                cents.append(a.mean(axis=0))
        sites = []
        for c in cents:
            for s_ in sites:
                if math.hypot(s_[0] - c[0], s_[1] - c[1]) < 400:
                    break
            else:
                sites.append((float(c[0]), float(c[1])))
        self.bridge_sites = np.array(sites).reshape(-1, 2)
        print(f'bridge sites: {len(self.bridge_sites)}')

    # -- certainty: how well the land is known (settlement density) -----------------------------------------------
    def certainty_field(self):
        L = self.L
        n = 128
        f = n / L.MS
        acc = np.zeros((n, n), np.float32)
        yy, xx = np.mgrid[0:n, 0:n].astype(np.float32) + 0.5
        sig = 2600.0 / L.mpp * f
        for s in self.sett.values():
            mx, my = L.w2m(s['x'], s['y'])
            wgt = {'town': 3.0, 'castle': 2.0, 'village': 1.0}[s['kind']]
            acc += wgt * np.exp(-((xx - mx * f) ** 2 + (yy - my * f) ** 2) / (2 * sig * sig))
        cert = 1 - np.exp(-acc / 2.2)
        self.cert_small = cert
        self.cert = np.asarray(fimg(cert).resize((L.MS, L.MS), Image.BILINEAR))
        return cert

    def road_usage(self):
        """How much each link is used: the number of town-to-town shortest journeys over it (edge betweenness on the
        towns). The busiest links are the main roads; certainty and the cartogram follow them."""
        adj = collections.defaultdict(list)
        for k, lk in enumerate(self.links):
            adj[lk['a']].append((lk['c'], k))
            adj[lk['c']].append((lk['a'], k))
        towns = [s['id'] for s in self.sett.values() if s['kind'] == 'town']
        use = np.zeros(len(self.links))
        for t0 in towns:
            dist, prev = {t0: 0.0}, {}
            pq = [(0.0, t0)]
            while pq:
                dd, u = heapq.heappop(pq)
                if dd > dist.get(u, 1e18):
                    continue
                for v, k in adj[u]:
                    nd = dd + self.links[k]['m']
                    if nd < dist.get(v, 1e18):
                        dist[v] = nd
                        prev[v] = (u, k)
                        heapq.heappush(pq, (nd, v))
            for t1 in towns:
                if t1 == t0 or t1 not in prev:
                    continue
                n_ = t1
                while n_ != t0:
                    u, k = prev[n_]
                    use[k] += 1
                    n_ = u
        thr = float(np.percentile(use, 55))
        for k, lk in enumerate(self.links):
            lk['use'] = float(use[k])
            lk['main'] = bool(use[k] > thr)
        print(f'road usage: {sum(lk["main"] for lk in self.links)} main links of {len(self.links)} (use > {thr:.0f})')

    def certainty_crude(self):
        """How well a place is known, on the crude sheet: by the roads (main roads more), the towns, and the ports'
        coasts. Over a day off any road the land is unknown. Also the information density for the cartogram."""
        L = self.L
        n = 128
        cellm = L.world / n

        def splat(pts, wts, sigma_m):
            if not len(pts):
                return np.zeros((n, n), np.float32)
            p = np.asarray(pts, np.float64)
            h2, _, _ = np.histogram2d((L.world - p[:, 1]) / cellm, p[:, 0] / cellm, bins=n, range=[[0, n], [0, n]], weights=wts)
            return gblur(h2.astype(np.float32), sigma_m / cellm)
        rp, rw = [], []
        for lk in self.links:
            q = resample(np.asarray(lk['world']), 300.0)
            rp.append(q)
            rw.append(np.full(len(q), 1.6 if lk['main'] else 0.7))
        rp, rw = np.vstack(rp), np.concatenate(rw)
        R = splat(rp, rw, 2200.0)
        S = splat([(s['x'], s['y']) for s in self.sett.values()], [{'town': 3.0, 'castle': 1.5, 'village': 0.4}[s['kind']] for s in self.sett.values()], 3000.0)
        ports = [s['port'] for s in self.sett.values() if 'port' in s]
        P = splat(ports, np.ones(len(ports)), 3500.0)
        on_road = R[np.clip(((L.world - rp[:, 1]) / cellm).astype(int), 0, n - 1), np.clip((rp[:, 0] / cellm).astype(int), 0, n - 1)]
        rn = float(np.median(on_road)) or 1.0
        acc = R / rn + 0.5 * S / (float(S.max()) or 1) * 2 + 0.7 * P / (float(P.max()) or 1)
        cert = 1 - np.exp(-2.2 * acc)
        self.cert_small = cert.astype(np.float32)
        self.cert = np.asarray(fimg(self.cert_small).resize((L.MS, L.MS), Image.BILINEAR))
        Rb = splat(rp, rw, 5000.0)
        land128 = np.asarray(fimg(self.land.astype(np.float32)).resize((n, n), Image.BOX)) > 0.5
        self.info_density = 0.4 + Rb / (float(Rb[land128].mean()) or 1.0)
        return cert

    def schematic_land(self):
        """The crude coast (MAP_UI_DESIGN 9.1): the true land smoothed hard (harder where unknown), bays and
        peninsulas exaggerated or lost by low-frequency noise, every road and settlement kept on land, and a sea
        channel kept between separate landmasses so none merge. Contoured on the sheet, simplified to a few strokes
        (Douglas-Peucker, a loose hand where unknown), and filled from the strokes. Returns the sheet land mask."""
        L = self.L
        MS, q = L.MS, 4
        n = MS // q
        seed = self.a.seed
        keep8 = np.asarray(fimg(self.land8.astype(np.float32)).resize((n, n), Image.NEAREST)) > 0.5
        land4 = gblur(keep8.astype(np.float32), 0.8)          # islets dropped, ponds filled (simplify_land)
        c4 =np.asarray(fimg(self.cert).resize((n, n), Image.BILINEAR))
        pw = 40
        lp = np.pad(land4, pw, mode='edge')        # land at the world's edge runs on off the sheet
        Fk, Fu = gblur(lp, 18 / q)[pw:-pw, pw:-pw], gblur(lp, 46 / q)[pw:-pw, pw:-pw]
        F = lerp(Fu, Fk, np.clip(c4 * 1.4, 0, 1))
        nz = noise((n, n), 13, seed + 701, 2, 0.5) - 0.5
        F = F + nz * lerp(0.62, 0.26, np.clip(c4 * 1.3, 0, 1))
        # roads and settlements stay on land
        im = Image.new('L', (n, n), 0)
        dr = ImageDraw.Draw(im)
        for lk in self.links:
            dr.line([(mx / q, my / q) for mx, my in (L.w2m(x, y) for x, y in lk['world'])],
                    fill=255, width=max(3, int(800 / (L.mpp * q))))
        for s in self.sett.values():
            if s['kind'] == 'village':
                continue
            mx, my = L.w2m(s['x'], s['y'])
            r = 450 / (L.mpp * q)
            dr.ellipse([mx / q - r, my / q - r, mx / q + r, my / q + r], fill=255)
        force = gblur(np.asarray(im, np.float32) / 255.0, 2.0)
        F = np.maximum(F, 0.62 * smoothstep(0.05, 0.45, force))
        # separate landmasses stay separate: a sea channel along the boundaries of their Voronoi cells
        lab8 = self.lab8 * self.land8
        vor = np.asarray(Image.fromarray(label_voronoi(lab8).astype(np.int32)).resize((n, n), Image.NEAREST))
        edge = (vor != np.roll(vor, 1, 0)) | (vor != np.roll(vor, 1, 1))
        edge[0, :] = edge[:, 0] = False
        edge = gblur(edge.astype(np.float32), 1.0) > 0.12
        F = np.where(edge & (land4 < 0.5), np.minimum(F, 0.15), F)
        self.F_src4 = F
        # onto the sheet, contoured and simplified
        sx4 = self.sx[q // 2::q, q // 2::q] / q - 0.5
        sy4 = self.sy[q // 2::q, q // 2::q] / q - 0.5
        Fs = remap(F.astype(np.float32), sx4, sy4)
        cw = remap(self.cert, self.sx[::8, ::8], self.sy[::8, ::8])

        def tol(x, y):
            c_ = cw[int(min(cw.shape[0] - 1, max(0, y / 8))), int(min(cw.shape[1] - 1, max(0, x / 8)))]
            return lerp(44.0, 10.0, min(1.0, c_ * 1.3))
        rings, strokes = [], []
        min_area = 1.2e6 / (L.mpp ** 2)
        grng = np.random.default_rng(seed + 707)

        def guess(p):
            """A long stroke drawn freehand: gentle bulges on the long straight pieces, then smoothed."""
            out = [p[0]]
            for a_, b_ in zip(p[:-1], p[1:]):
                ln = math.hypot(*(b_ - a_))
                k = int(ln // 110)
                if k:
                    nx_, ny_ = -(b_ - a_)[1] / ln, (b_ - a_)[0] / ln
                    amp = min(22.0, 0.05 * ln) * grng.choice([-1, 1])
                    for t in np.linspace(0, 1, k + 2)[1:-1]:
                        o = amp * math.sin(math.pi * t) * (1 + 0.3 * grng.normal())
                        out.append(a_ + (b_ - a_) * t + np.array([nx_, ny_]) * o)
                out.append(b_)
            return chaikin(np.array(out), 2)
        for r in contours(Fs, 0.5):
            r = r * q + q / 2
            if ring_area(r) < min_area:
                continue
            onb = (r[:, 0] < 3) | (r[:, 0] > MS - 3) | (r[:, 1] < 3) | (r[:, 1] > MS - 3)
            if not onb.any():
                far = int(np.argmax(np.hypot(r[:, 0] - r[0, 0], r[:, 1] - r[0, 1])))
                a_ = dp_simplify(r[:far + 1], tol)
                b_ = dp_simplify(np.vstack([r[far:], r[:1]]), tol)
                s_ = np.vstack([a_, b_[1:]])
                if len(s_) < 4 or ring_area(s_) < min_area:
                    continue
                g_ = guess(s_)[:-1]
                rings.append(g_)
                strokes.append(np.vstack([g_, g_[:1]]))
                continue
            # the land runs off the sheet: the border pieces stay on the border, only the real coast is drawn
            r[:, 0] = np.where(r[:, 0] < 3, 0, np.where(r[:, 0] > MS - 3, MS, r[:, 0]))
            r[:, 1] = np.where(r[:, 1] < 3, 0, np.where(r[:, 1] > MS - 3, MS, r[:, 1]))
            k0 = int(np.argmax(onb))
            r, onb = np.roll(r, -k0, axis=0), np.roll(onb, -k0)
            r, onb = np.vstack([r, r[:1]]), np.append(onb, True)
            pieces, i = [], 0
            while i < len(r) - 1:
                j = i
                while j + 1 < len(r) and onb[j + 1] == onb[i]:
                    j += 1
                if onb[i]:
                    pieces.append((dp_simplify(r[i:j + 1], lambda x, y: 0.5), True))
                    i = j + 1
                else:
                    seg = r[i - 1 if i > 0 else i:min(len(r), j + 2)]
                    g_ = guess(dp_simplify(seg, tol)) if len(seg) >= 2 else seg
                    pieces.append((g_, False))
                    strokes.append(g_)
                    i = j + 1
            ring = np.vstack([pc for pc, _ in pieces])
            if ring_area(ring) >= min_area:
                rings.append(ring)
        # fill from the strokes (even-odd)
        mask = np.zeros((MS, MS), bool)
        for r in rings:
            x0, y0 = int(max(0, r[:, 0].min() - 2)), int(max(0, r[:, 1].min() - 2))
            x1, y1 = int(min(MS, r[:, 0].max() + 3)), int(min(MS, r[:, 1].max() + 3))
            im = Image.new('1', (x1 - x0, y1 - y0), 0)
            ImageDraw.Draw(im).polygon([(x - x0, y - y0) for x, y in r], fill=1)
            mask[y0:y1, x0:x1] ^= np.asarray(im, bool)
        self.coast_rings = rings
        self.coast_strokes = [st for st in strokes if len(st) >= 2]
        print(f'schematic coast: {len(rings)} landmasses, {len(self.coast_strokes)} strokes')
        return mask

    def riv_src_raster(self):
        """The true rivers in source space (for what companions know of the world, not what the sheet shows)."""
        polys = self.faces.get(TT_RIVER, []) + self.faces.get(TT_NONNAV, [])
        return gblur(self.raster_polys(polys, scale=1), 1.5) if polys else np.zeros((self.L.MS, self.L.MS), np.float32)

    def make_crude_warp(self):
        L = self.L
        MS = L.MS
        cont = np.vstack([np.array([L.w2m(x, y) for x, y in resample(np.asarray(lk['world']), 500.0)]) for lk in self.links] +
                         [np.array([L.w2m(s['x'], s['y']) for s in self.sett.values() if s['kind'] != 'village'])])
        lab = self.lab8 * self.land8
        sizes = np.bincount(lab.ravel())
        sizes[0] = 0
        tot = sizes.sum()
        isl = []
        for k in np.argsort(-sizes):
            if sizes[k] == 0:
                break
            if sizes[k] > 0.08 * tot or sizes[k] < 150:
                continue
            ys, xs = np.nonzero(lab == k)
            isl.append(((xs.mean() + 0.5) * 8, (ys.mean() + 0.5) * 8, math.sqrt(len(xs) / math.pi) * 8))
            if len(isl) >= 6:
                break
        axis = np.vstack([np.array([L.w2m(x, y) for x, y in lk['world']]) for lk in self.links if lk['main']])
        w = Warp.crude(MS, self.a.seed, self.cert_small, self.info_density, cont, isl, axis)
        self.islands = isl
        print(f'warp (crude): {w.stats}; {len(isl)} islands moved and resized')
        return w

    def map_mask_full(self):
        L = self.L
        m = np.zeros((L.H, L.W), np.float32)
        m[L.B - 40:L.B + L.MS + 40, L.B - 40:L.B + L.MS + 40] = 1
        return gblur(m, 20)

    def wq(self, x, y):
        """World metres -> warped canvas pixels."""
        mx, my = self.L.w2m(x, y)
        qx, qy = self.warp.fwd(mx, my)
        return float(qx) + self.L.B, float(qy) + self.L.B

    def wq_arr(self, pts):
        p = np.asarray(pts, np.float64)
        mx = p[:, 0] / self.L.world * self.L.MS
        my = (1 - p[:, 1] / self.L.world) * self.L.MS
        qx, qy = self.warp.fwd(mx, my)
        return np.column_stack([qx + self.L.B, qy + self.L.B])

    def src_at(self, field, qx, qy):
        """Look a source-space raster up at a warped map-square pixel."""
        MS = self.L.MS
        ix = int(min(MS - 1, max(0, qx)))
        iy = int(min(MS - 1, max(0, qy)))
        sx = int(min(MS - 1, max(0, self.sx[iy, ix])))
        sy = int(min(MS - 1, max(0, self.sy[iy, ix])))
        return field[sy, sx]

    # -- geography ---------------------------------------------------------------------------------------------------
    def simplify_land(self):
        """Drop islets and ponds, smooth the coast more where the land is little known; returns the source-space mask."""
        L = self.L
        MS = L.MS
        q = 8
        n = MS // q
        land8 = np.asarray(fimg(self.land.astype(np.float32)).resize((n, n), Image.BOX)) > 0.5
        lab, sizes = bfs_label(land8)
        keep = np.zeros(len(sizes), bool)
        keep[sizes >= 60] = True                   # about 1 km2
        for s in self.sett.values():
            mx, my = L.w2m(s['x'], s['y'])
            k = lab[min(n - 1, int(my / q)), min(n - 1, int(mx / q))]
            if k:
                keep[k] = True
        keep[0] = False
        land8k = keep[lab]
        wlab, wsizes = bfs_label(~land8k)
        border = set(np.unique(np.concatenate([wlab[0], wlab[-1], wlab[:, 0], wlab[:, -1]])).tolist())
        lakes = []
        fill = np.zeros(len(wsizes), bool)
        for k in range(1, len(wsizes)):
            if k in border:
                continue
            if wsizes[k] < 80:
                fill[k] = True
            else:
                lakes.append(k)
        land8k = land8k | fill[wlab]
        self.land8, self.lab8, self.wlab8 = land8k, lab, wlab
        self.lakes8 = lakes
        # back to full resolution: the original coast where kept, ponds filled, islets gone
        up = np.asarray(fimg(land8k.astype(np.float32)).resize((MS, MS), Image.BILINEAR))
        keepmask = np.asarray(fimg(gblur(land8k.astype(np.float32), 1.5)).resize((MS, MS), Image.BILINEAR))
        m = np.where(keepmask > 0.5, np.maximum(self.land.astype(np.float32), up > 0.5), 0).astype(np.float32)
        a = gblur(m, 3.0)
        b = gblur(m, 9.0)
        c = np.clip(self.cert * 1.3, 0, 1)
        return lerp(b, a, c)

    def river_lines(self):
        """River centre lines on the sheet: campaign River and NonNavigableRiver faces, warped, thinned and traced."""
        if TT_RIVER not in self.faces and TT_NONNAV not in self.faces:
            return []
        L = self.L
        polys = self.faces.get(TT_RIVER, []) + self.faces.get(TT_NONNAV, [])
        riv = self.raster_polys(polys, scale=1)
        rw = remap(gblur(riv, 1.5), self.sx, self.sy)
        rw *= self.land_w > 0.35
        h = L.MS // 2
        small = gblur(np.asarray(fimg(rw).resize((h, h), Image.BILINEAR)), 1.2) > 0.14     # closes the gaps at bridges
        sk = thin(small)
        segs = [np.array(pl, np.float64) for pl in trace_skeleton(sk)]
        # drop spurs (short pieces with a free end), then merge pieces through the nodes where only two remain
        def key(p):
            return (int(p[0]), int(p[1]))
        for _ in range(2):
            deg = collections.Counter()
            for sg in segs:
                deg[key(sg[0])] += 1
                deg[key(sg[-1])] += 1
            segs = [sg for sg in segs if not ((deg[key(sg[0])] == 1 or deg[key(sg[-1])] == 1) and len(sg) < 14
                                              and not (deg[key(sg[0])] == 1 and deg[key(sg[-1])] == 1 and len(sg) >= 6))]
        merged = True
        while merged:
            merged = False
            ends = collections.defaultdict(list)
            for i, sg in enumerate(segs):
                ends[key(sg[0])].append((i, 0))
                ends[key(sg[-1])].append((i, 1))
            for k, lst in ends.items():
                if len(lst) == 2 and lst[0][0] != lst[1][0]:
                    (i, ei), (j, ej) = lst
                    a_ = segs[i] if ei == 1 else segs[i][::-1]
                    b_ = segs[j] if ej == 0 else segs[j][::-1]
                    segs[i] = np.vstack([a_, b_[1:]])
                    segs.pop(j)
                    merged = True
                    break
        deg = collections.Counter()
        for sg in segs:
            deg[key(sg[0])] += 1
            deg[key(sg[-1])] += 1
        lines = [sg * 2 + 1 for sg in segs if len(sg) >= 2 and not (deg[key(sg[0])] == 1 and deg[key(sg[-1])] == 1 and len(sg) < 12)]
        # width: navigable rivers are wider
        self.riv_w = rw
        print(f'rivers: {len(lines)} traced lines')
        return lines

    def rdist(self, x, y):
        """Distance on the sheet (px) from a map-square point to the nearest drawn road (crude)."""
        r = self.road_dist8
        return float(r[int(min(r.shape[0] - 1, max(0, y / 8))), int(min(r.shape[1] - 1, max(0, x / 8)))])

    def schematic_rivers(self, lines):
        """Crude rivers: only what travellers know, the stretches near the roads, drawn as a few straight strokes
        linking the known crossings (each crossing is a fixed vertex, so the bridge sits on the river), with the
        vertices next to a settlement kept so no place changes bank. Lines in map-square px."""
        B, MS = self.L.B, self.L.MS
        cp = []
        for lk in self.links:
            for i, isb in lk['cross_q']:
                cp.append(lk['sheet'][i] - B)
        cp = np.array(cp).reshape(-1, 2)
        sp = np.array([(s['qx'] - B, s['qy'] - B) for s in self.shown]).reshape(-1, 2)

        def tolf(x, y):
            dd = float(np.min(np.hypot(sp[:, 0] - x, sp[:, 1] - y))) if len(sp) else 1e9
            return 5.0 if dd < 80 else 18.0
        out = []
        for ln in lines:
            p = resample(ln, 4.0)
            if len(p) < 3:
                continue
            dd = np.array([self.rdist(x, y) for x, y in p])
            known = dd < 250
            i = 0
            while i < len(p):
                if not known[i]:
                    i += 1
                    continue
                j = i
                while j + 1 < len(p) and known[j + 1]:
                    j += 1
                seg = p[i:j + 1].copy()
                i = j + 1
                if len(seg) < 3:
                    continue
                length = float(np.hypot(*np.diff(seg, axis=0).T).sum())
                keep = set()
                if len(cp):
                    dcp = np.hypot(seg[:, 0][:, None] - cp[:, 0][None], seg[:, 1][:, None] - cp[:, 1][None])
                    for c in np.nonzero(dcp.min(axis=0) < 28)[0]:
                        k = int(np.argmin(dcp[:, c]))
                        seg[k] = cp[c]
                        keep.add(k)
                if not keep and not (length > 160 and float(dd[i - len(seg):i].min()) < 50):
                    continue
                if len(sp):
                    dsp = np.hypot(seg[:, 0][:, None] - sp[:, 0][None], seg[:, 1][:, None] - sp[:, 1][None])
                    for c in np.nonzero(dsp.min(axis=0) < 80)[0]:
                        keep.add(int(np.argmin(dsp[:, c])))
                s_ = dp_simplify(seg, tolf, sorted(keep))
                if len(s_) >= 2:
                    out.append(s_)
        im = Image.new('L', (MS, MS), 0)
        dr = ImageDraw.Draw(im)
        for s_ in out:
            dr.line([tuple(v) for v in chaikin(s_, 2)], fill=255, width=9)
        self.riv_wide = self.riv_w                # the true rivers on the sheet (width only)
        self.riv_w = np.asarray(im, np.float32) / 255.0
        print(f'rivers (schematic): {len(out)} known stretches of {len(lines)} traced, {len(cp)} crossings pinned')
        return out

    def hump_ok(self, landm, res_m, mres, cx, cy, wdt, hgt):
        B, MS = self.L.B, self.L.MS
        x0, x1 = int(cx - wdt * 0.5), int(cx + wdt * 0.5)
        y0, y1 = int(cy - hgt), int(cy + 2)
        if x0 - B < 0 or x1 - B >= MS or y0 - B < 0 or y1 - B >= MS:
            return False
        foot = landm[min(MS - 1, y1 - B), x0 - B:x1 - B]
        if not foot.size or not foot.all() or not landm[y0 - B, int(cx) - B]:
            return False
        if res_m[y0:y1, x0:x1].any() or mres[y0 - B:y1 - B, x0 - B:x1 - B].any():
            return False
        if self.riv_w[y0 - B:y1 - B, x0 - B:x1 - B].max() > 0.3 or self.road_mask[y0 - B:y1 - B, x0 - B:x1 - B].any():
            return False
        return True

    def crude_glyphs(self, rng, landm, res_m, roads, extra):
        """Mountains and forests as symbols where they matter to the traveller (MAP_UI_DESIGN 9.1): ridges near the
        roads drawn as chains of humps along the ridge line, forests as clumps lining the roads they border. Far
        from the roads: nothing, except the few clusters vague_notes asked for."""
        B, MS = self.L.B, self.L.MS
        q = 4
        sx4 = self.sx[q // 2::q, q // 2::q]
        sy4 = self.sy[q // 2::q, q // 2::q]
        msc = remap(gblur(self.mscore, 2.0), sx4, sy4)
        lv = self.mscore[self.Hm > self.w.sea]
        p_mount, p_hill = float(np.percentile(lv, 90)), float(np.percentile(lv, 81))
        humps = []
        mres = np.zeros((MS, MS), bool)

        def add(cx, cy, wdt, hgt, mount):
            humps.append((cy, 'hump', cx, cy, wdt, hgt, mount))
            mres[max(0, int(cy - hgt * 0.8 - B)):max(0, int(cy + 2 - B)), max(0, int(cx - wdt * 0.42 - B)):max(0, int(cx + wdt * 0.42 - B))] = True
        for qx, qy, gw, gh in self.peak_glyphs:
            humps.append((qy, 'peak', qx, qy, gw, gh, True))
            mres[max(0, int(qy - gh - B)):max(0, int(qy + 3 - B)), max(0, int(qx - gw * 0.55 - B)):max(0, int(qx + gw * 0.55 - B))] = True
        mount_m = None
        for thr, mount, lim in ((p_mount, True, 300), (p_hill, False, 130)):
            m = gblur((msc >= thr).astype(np.float32), 1.2) > 0.5
            if mount_m is not None:
                m &= ~(gblur(mount_m.astype(np.float32), 2.5) > 0.05)
            else:
                mount_m = m
            for sg in trace_skeleton(thin(m)):
                if len(sg) < 7:
                    continue
                p = resample(chaikin(np.array(sg, np.float64) * q + q / 2, 2), 3.0)
                i = 0
                while i < len(p):
                    x, y = p[i]
                    if self.rdist(x, y) > lim:
                        i += 4
                        continue
                    wdt = rng.uniform(26, 34) if mount else rng.uniform(16, 21)
                    hgt = wdt * (rng.uniform(0.62, 0.82) if mount else rng.uniform(0.32, 0.42))
                    j0, j1 = max(0, i - 3), min(len(p) - 1, i + 3)
                    tx, ty = p[j1] - p[j0]
                    tl = math.hypot(tx, ty) or 1
                    for off in (0, 9, -9):
                        cx, cy = x + B - ty / tl * off, y + B + tx / tl * off + rng.uniform(-2, 2)
                        if self.hump_ok(landm, res_m, mres, cx, cy, wdt, hgt):
                            add(cx, cy, wdt, hgt, mount)
                            break
                    i += max(2, int(wdt * rng.uniform(0.55, 0.7) / 3))
        # forests lining the roads
        trees = []
        if self.cover:
            kinds = list(self.cover)
            stack = np.stack([self.cover[k] for k in kinds])
            tot = 1 - np.prod(1 - stack, axis=0)
            placed = []
            for qq in roads:
                p = resample(qq, 30.0)
                for i in range(1, len(p) - 1):
                    tx, ty = p[i + 1] - p[i - 1]
                    tl = math.hypot(tx, ty) or 1
                    for side in (-1, 1):
                        r_ = rng.uniform(24, 56)
                        cx, cy = p[i][0] - ty / tl * r_ * side, p[i][1] + tx / tl * r_ * side
                        mx, my = cx - B, cy - B
                        if not (12 < mx < MS - 12 and 16 < my < MS - 8):
                            continue
                        cov = self.src_at(tot, mx, my)
                        if cov < 0.42 or rng.random() > cov:
                            continue
                        if any(abs(cx - a_) < 26 and abs(cy - b_) < 18 for a_, b_ in placed[-60:]):
                            continue
                        ix, iy = int(mx), int(my)
                        if not landm[iy, ix] or mres[max(0, iy - 14):iy + 4, max(0, ix - 12):ix + 12].any():
                            continue
                        if self.road_mask[max(0, iy - 10):iy + 4, max(0, ix - 10):ix + 10].any() or self.riv_w[max(0, iy - 10):iy + 4, max(0, ix - 10):ix + 10].max() > 0.2:
                            continue
                        if res_m[int(cy - 16):int(cy + 4), int(cx - 14):int(cx + 14)].any():
                            continue
                        sx_, sy_ = int(self.sx[iy, ix]), int(self.sy[iy, ix])
                        kind = kinds[int(np.argmax(stack[:, min(MS - 1, max(0, sy_)), min(MS - 1, max(0, sx_))]))]
                        placed.append((cx, cy))
                        for _ in range(int(rng.integers(3, 6))):
                            tx_, ty_ = cx + rng.uniform(-12, 12), cy + rng.uniform(-6, 6)
                            trees.append((ty_, 'tree', tx_, ty_, rng.uniform(1.15, 1.4), kind, None))
        # the clusters the notes over unknown land asked for
        for kind, cx, cy in extra:
            if kind == 'hills':
                for k in range(int(rng.integers(4, 7))):
                    wdt = rng.uniform(20, 28)
                    hx, hy = cx + rng.uniform(-70, 70), cy + rng.uniform(-10, 34)
                    hgt = wdt * rng.uniform(0.5, 0.7)
                    if self.hump_ok(landm, res_m, mres, hx, hy, wdt, hgt):
                        add(hx, hy, wdt, hgt, True)
            else:
                for k in range(int(rng.integers(5, 9))):
                    tx_, ty_ = cx + rng.uniform(-60, 60), cy + rng.uniform(0, 30)
                    ix, iy = int(tx_ - B), int(ty_ - B)
                    if 0 <= ix < MS and 0 <= iy < MS and landm[iy, ix] and not res_m[int(ty_ - 14):int(ty_ + 3), int(tx_ - 6):int(tx_ + 6)].any():
                        trees.append((ty_, 'tree', tx_, ty_, rng.uniform(1.15, 1.4), 'conifer' if rng.random() < 0.5 else 'broadleaf', None))
        return humps, trees

    def vague_notes(self, rng, landm):
        """Notes over the land nobody on the roads knows (MAP_UI_DESIGN 9.1), the way the period wrote over the
        blank: 'here are wild hills', 'great woods, no road', 'unknown', and one off the least known coast.
        Returns the glyph clusters to add near the hills and woods notes ('hills' | 'woods', x, y in canvas px)."""
        B, MS = self.L.B, self.L.MS
        q = 8
        n = MS // q
        cw8 = self.cert_w[q // 2::q, q // 2::q][:n, :n]
        lm8 = landm[q // 2::q, q // 2::q][:n, :n]
        low = (cw8 < 0.16) & lm8
        lab, sizes = bfs_label(low)
        lv = self.mscore[self.Hm > self.w.sea]
        p_hill = float(np.percentile(lv, 80))
        tot = (1 - np.prod(1 - np.stack(list(self.cover.values())), axis=0)) if self.cover else None
        extra, notes = [], []
        used = set()
        for k in np.argsort(-sizes)[:8]:
            if k == 0 or sizes[k] < 420:
                continue
            m = lab == k
            b = gblur(m.astype(np.float32), 3.0) * m
            i = int(np.argmax(b))
            y, x = divmod(i, n)
            mx, my = (x + 0.5) * q, (y + 0.5) * q
            ys, xs = np.nonzero(m)
            pick = rng.choice(len(xs), min(150, len(xs)), replace=False)
            hs = np.mean([self.src_at(self.mscore, (xs[j] + 0.5) * q, (ys[j] + 0.5) * q) >= p_hill for j in pick])
            fs = np.mean([self.src_at(tot, (xs[j] + 0.5) * q, (ys[j] + 0.5) * q) for j in pick]) if tot is not None else 0
            if hs > 0.3:
                txt, kind = ('here are wild hills' if 'hills' not in used else 'wild hills, no road'), 'hills'
                used.add('hills')
            elif fs > 0.35:
                txt, kind = 'great woods, no road', 'woods'
            else:
                txt, kind = ('unknown' if 'unknown' not in used else 'waste land, unknown'), None
                used.add('unknown')
            im = hand_text(txt, 'hand', 27, SEPIA, rng, jitter=1.3, alpha=0.8, angle=float(rng.uniform(-6, 6)))
            w_, h_ = im.width / SS, im.height / SS
            cx, cy = mx + B, my + B
            res = self.try_place(im, [(cx - w_ / 2 + dx, cy - h_ / 2 + dy) for dy in (0, -40, 40, -80, 80) for dx in (0, -80, 80)], 0.1)
            if res:
                self.blit(im, res[0], res[1])
                notes.append(txt)
                if kind:
                    extra.append((kind, res[0] + w_ / 2, res[1] + h_ + 26))
        # the least known coast
        best = None
        for r in self.coast_strokes:
            for x, y in resample(r, 6.0):
                c_ = self.cert_w[int(min(MS - 1, max(0, y))), int(min(MS - 1, max(0, x)))]
                if 0.03 * MS < x < 0.97 * MS and 0.03 * MS < y < 0.97 * MS and (best is None or c_ < best[0]):
                    best = (c_, x, y)
        if best and best[0] < 0.2:
            _, x, y = best
            im = hand_text('of this coast nothing is known', 'hand', 24, SEPIA, rng, jitter=1.3, alpha=0.8)
            w_, h_ = im.width / SS, im.height / SS
            cands = []
            for rr in (50, 90, 140):
                for a_ in np.linspace(0, 2 * math.pi, 16, endpoint=False):
                    lx, ly = x + B + rr * math.cos(a_) - w_ / 2, y + B + rr * math.sin(a_) - h_ / 2
                    xs_ = [int(min(MS - 1, max(0, lx - B + w_ * f))) for f in (0.05, 0.5, 0.95)]
                    yy_ = int(min(MS - 1, max(0, ly - B + h_ / 2)))
                    if not any(landm[yy_, xx] for xx in xs_):
                        cands.append((lx, ly))
            res = self.try_place(im, cands, 0.1) if cands else None
            if res:
                self.blit(im, res[0], res[1], strength=0.8)
                notes.append('coast')
        print(f'notes over the unknown: {notes}')
        return extra

    # -- roads -------------------------------------------------------------------------------------------------------
    def route_roads(self):
        """Route every neighbour pair over a coarse cost grid (ROADS_DESIGN 5.5's coarse pass, simplified)."""
        t0 = time.time()
        L, w = self.L, self.w
        n = 320
        cs = L.world / n
        Hg = np.asarray(fimg(self.Hm).resize((n, n), Image.BOX)).astype(np.float32)
        land = np.asarray(fimg(self.land.astype(np.float32)).resize((n, n), Image.BOX)) > 0.55

        def rast(types):
            im = Image.new('L', (n * 2, n * 2), 0)
            dr = ImageDraw.Draw(im)
            for t in types:
                for pts in self.faces.get(t, []):
                    dr.polygon([(x / cs * 2, (L.world - y) / cs * 2) for x, y in pts], fill=255)
            return np.asarray(im.resize((n, n), Image.BOX), np.float32) / 255.0
        mtn, forest = rast([TT_MOUNTAIN]), rast([TT_FOREST])
        river = rast([TT_RIVER, TT_NONNAV])
        gy, gx = np.gradient(Hg, cs)
        slope = np.hypot(gx, gy)
        cost = 1 + 60 * slope ** 2
        cost *= 1 + 2.5 * mtn + 0.25 * forest
        bridge = np.zeros((n, n), bool)
        for bx, by in self.bridge_sites:
            j, i = int(bx / cs), int((L.world - by) / cs)
            bridge[max(0, i - 2):i + 3, max(0, j - 2):j + 3] = True
        cost = np.where((river > 0.25) & ~bridge, cost * 9.0, cost)
        cost[~land] = np.inf
        self.road_river = river
        flat = cost.ravel().tolist()
        INF = float('inf')
        N8 = [(-1, 0, 1.0), (1, 0, 1.0), (0, -1, 1.0), (0, 1, 1.0), (-1, -1, 1.4142), (-1, 1, 1.4142), (1, -1, 1.4142), (1, 1, 1.4142)]

        def cell(x, y):
            j, i = int(x / cs), int((L.world - y) / cs)
            j, i = min(n - 1, max(0, j)), min(n - 1, max(0, i))
            if flat[i * n + j] != INF:
                return i * n + j
            best = None
            for r in range(1, 8):
                for di in range(-r, r + 1):
                    for dj in range(-r, r + 1):
                        ii, jj = i + di, j + dj
                        if 0 <= ii < n and 0 <= jj < n and flat[ii * n + jj] != INF:
                            dd = di * di + dj * dj
                            if best is None or dd < best[0]:
                                best = (dd, ii * n + jj)
                if best:
                    return best[1]
            return i * n + j

        def astar(s, t):
            tx, ty = t % n, t // n
            g = {s: 0.0}
            prev = {}
            pq = [(0.0, 0.0, s)]
            while pq:
                _, gs, u = heapq.heappop(pq)
                if u == t:
                    break
                if gs > g.get(u, INF):
                    continue
                ux, uy = u % n, u // n
                cu = flat[u]
                for dx, dy, ln in N8:
                    vx, vy = ux + dx, uy + dy
                    if 0 <= vx < n and 0 <= vy < n:
                        v = vy * n + vx
                        cv = flat[v]
                        if cv == INF:
                            continue
                        ng = gs + ln * (cu + cv) * 0.5
                        if ng < g.get(v, INF):
                            g[v] = ng
                            prev[v] = u
                            heapq.heappush(pq, (ng + 0.6 * math.hypot(vx - tx, vy - ty), ng, v))
            if t not in prev and s != t:
                return None
            path = [t]
            while path[-1] != s:
                path.append(prev[path[-1]])
            return path[::-1]
        links = []
        order = sorted(self.pairs, key=lambda p: self.pair_m.get(p, 1e9))
        for a_, c_ in order:
            A, C = self.sett[a_], self.sett[c_]
            s, t = cell(A['x'], A['y']), cell(C['x'], C['y'])
            path = astar(s, t)
            if path is None:
                continue
            for u in path:
                if flat[u] != INF and flat[u] > 0.5:
                    flat[u] *= 0.6        # reuse: later links join earlier roads
            pts = [((u % n + 0.5) * cs, L.world - (u // n + 0.5) * cs) for u in path]
            pts = [(A['x'], A['y'])] + pts[1:-1] + [(C['x'], C['y'])] if len(pts) > 2 else [(A['x'], A['y']), (C['x'], C['y'])]
            sub = pts[:1] + pts[1:-1][::2] + pts[-1:]
            wl = chaikin(sub, 3)
            # river crossings along the route (for bridges and fords)
            cross = []
            inriv = False
            for k, u in enumerate(path):
                r = river.ravel()[u] > 0.25
                if r and not inriv:
                    cross.append([k, k])
                if r and inriv:
                    cross[-1][1] = k
                inriv = r
            cr_pts = []
            for k0, k1 in cross:
                u = path[(k0 + k1) // 2]
                cx_, cy_ = (u % n + 0.5) * cs, L.world - (u // n + 0.5) * cs
                isb = bool(len(self.bridge_sites)) and float(np.min(np.hypot(self.bridge_sites[:, 0] - cx_, self.bridge_sites[:, 1] - cy_))) < 650
                cr_pts.append((cx_, cy_, isb))
            length = float(np.hypot(*np.diff(np.array(pts), axis=0).T).sum())
            links.append(dict(a=a_, c=c_, world=wl, m=self.pair_m.get((a_, c_), length), cross=cr_pts))
        self.links = links
        print(f'roads: {len(links)} of {len(self.pairs)} neighbour links routed ({time.time() - t0:.0f} s)')

    # -- landmarks -----------------------------------------------------------------------------------------------------
    def nearest_name(self, x, y, kinds=('town',)):
        best = min((s for s in self.sett.values() if s['kind'] in kinds), key=lambda s: math.hypot(s['x'] - x, s['y'] - y))
        return best['name']

    def landmarks(self):
        """Peaks, lakes, straits, capes and seas, found in the source geography (world metres)."""
        L = self.L
        MS = L.MS
        q = 8
        n = MS // q
        cellm = L.mpp * q
        out = []
        land8 = self.land8
        # peaks: the highest local maxima, well apart
        H8 = np.asarray(fimg(gblur(self.Hm, 3)).resize((n, n), Image.BOX))
        mx8 = H8.copy()
        for dy in range(-6, 7):
            for dx in range(-6, 7):
                mx8 = np.maximum(mx8, np.roll(np.roll(H8, dy, 0), dx, 1))
        ys, xs = np.nonzero((H8 >= mx8) & land8 & (H8 > self.w.sea + 120))
        cand = sorted(zip(H8[ys, xs].tolist(), xs.tolist(), ys.tolist()), reverse=True)
        names = ['the White Mount', 'the Grey Mount', 'the Horn', 'the Bald Mount', 'the Old Man', 'the Iron Mount', 'the Windy Mount', 'the Black Mount']
        peaks = []
        for h, x, y in cand:
            wx, wy = (x + 0.5) * cellm, L.world - (y + 0.5) * cellm
            if all(math.hypot(wx - p[0], wy - p[1]) > 7000 for p in peaks):
                peaks.append((wx, wy, h))
            if len(peaks) >= 7:
                break
        for k, (wx, wy, h) in enumerate(peaks):
            out.append(dict(kind='peak', x=wx, y=wy, name=names[k % len(names)], h=h))
        # lakes
        for k in self.lakes8:
            ys, xs = np.nonzero(self.wlab8 == k)
            if len(xs) < 80:
                continue
            m = (self.wlab8 == k).astype(np.float32)
            b = gblur(m, 2.0) * m
            i = int(np.argmax(b))
            y, x = divmod(i, n)
            wx, wy = (x + 0.5) * cellm, L.world - (y + 0.5) * cellm
            out.append(dict(kind='lake', x=wx, y=wy, name='Lake of ' + self.nearest_name(wx, wy), area=len(xs)))
        # distance to land over the sea, the land fractions
        sea8 = ~land8
        dl = bfs_distance(land8)
        frac1 = gblur(land8.astype(np.float32), 8)
        frac2 = gblur(land8.astype(np.float32), 18)
        # straits: narrow water with two shores and open water on both ends
        sts = []
        ring = [(math.cos(a), math.sin(a)) for a in np.linspace(0, 2 * math.pi, 64, endpoint=False)]
        ys, xs = np.nonzero(sea8 & (dl <= 6) & (dl >= 1.5))
        for y, x in zip(ys[::2].tolist(), xs[::2].tolist()):
            R = dl[y, x] + 5
            pat = []
            for cx, cy in ring:
                xx, yy = int(round(x + cx * R)), int(round(y + cy * R))
                pat.append(bool(land8[min(n - 1, max(0, yy)), min(n - 1, max(0, xx))]))
            trans = sum(1 for i in range(64) if pat[i] != pat[i - 1])
            if trans < 4:
                continue
            # the sea arcs
            arcs, cur = [], []
            start = next((i for i in range(64) if pat[i] and not pat[(i + 1) % 64]), 0)
            for k in range(1, 65):
                i = (start + k) % 64
                if not pat[i]:
                    cur.append(i)
                elif cur:
                    arcs.append(cur)
                    cur = []
            if cur:
                arcs.append(cur)
            arcs = [a_ for a_ in arcs if len(a_) >= 4]
            if len(arcs) < 2:
                continue
            ok = 0
            for a_ in arcs:
                cx, cy = ring[a_[len(a_) // 2]]
                px, py = int(x + cx * 32), int(y + cy * 32)
                if 0 <= px < n and 0 <= py < n and not land8[py, px] and frac2[py, px] < 0.5:
                    ok += 1
            if ok >= 2:
                sts.append((dl[y, x], x, y))
        sts.sort()
        chosen = []
        for dd, x, y in sts:
            wx, wy = (x + 0.5) * cellm, L.world - (y + 0.5) * cellm
            if all(math.hypot(wx - c[0], wy - c[1]) > 9000 for c in chosen):
                chosen.append((wx, wy, dd))
            if len(chosen) >= 4:
                break
        for wx, wy, dd in chosen:
            out.append(dict(kind='strait', x=wx, y=wy, name='Narrows of ' + self.nearest_name(wx, wy, ('town', 'castle')).replace(' Castle', '')))
        # capes: coast cells with little land around them, on a large landmass
        big = np.zeros(self.lab8.max() + 1, bool)
        sizes = np.bincount(self.lab8.ravel())
        big[sizes > 2000] = True
        big[0] = False
        coast = land8 & (~np.roll(land8, 1, 0) | ~np.roll(land8, -1, 0) | ~np.roll(land8, 1, 1) | ~np.roll(land8, -1, 1))
        cand = np.nonzero(coast & big[self.lab8] & (frac1 < 0.3))
        cc = sorted(zip(frac1[cand].tolist(), cand[1].tolist(), cand[0].tolist()))
        capes = []
        for f_, x, y in cc:
            wx, wy = (x + 0.5) * cellm, L.world - (y + 0.5) * cellm
            if all(math.hypot(wx - c[0], wy - c[1]) > 9000 for c in capes):
                # point the label out to sea
                gyy, gxx = np.gradient(frac2)
                capes.append((wx, wy, -gxx[y, x], gyy[y, x]))
            if len(capes) >= 4:
                break
        for wx, wy, ox, oy in capes:
            nm = self.nearest_name(wx, wy, ('town', 'castle', 'village')).replace(' Castle', '')
            out.append(dict(kind='cape', x=wx, y=wy, name='Cape ' + nm, ox=ox, oy=oy))
        # seas: the widest water
        seas = []
        ys, xs = np.nonzero(sea8 & (dl > 14))
        order = np.argsort(-dl[ys, xs])
        for i in order:
            x, y = int(xs[i]), int(ys[i])
            if x < n * 0.12 or y < n * 0.12 or x > n * 0.88 or y > n * 0.88:
                continue
            wx, wy = (x + 0.5) * cellm, L.world - (y + 0.5) * cellm
            if all(math.hypot(wx - c[0], wy - c[1]) > 14000 for c in seas):
                seas.append((wx, wy, frac2[y, x]))
            if len(seas) >= 3:
                break
        used = set()
        for wx, wy, enc in seas:
            if enc > 0.42:
                nm = 'The Inner Sea'
            else:
                ux, uy = wx / L.world - 0.5, wy / L.world - 0.5
                nm = ('The Northern Sea' if uy > 0 else 'The Southern Sea') if abs(uy) > abs(ux) else ('The Western Sea' if ux < 0 else 'The Eastern Sea')
            if nm in used:
                continue
            used.add(nm)
            out.append(dict(kind='sea', x=wx, y=wy, name=nm))
        # the least known stretch of land
        cs_ = np.asarray(fimg(self.cert).resize((n, n), Image.BILINEAR))
        vague = (cs_ < 0.12) & land8 & (frac1 > 0.85)
        vb = gblur(vague.astype(np.float32), 6) * vague
        if vb.max() > 0.5:
            i = int(np.argmax(vb))
            y, x = divmod(i, n)
            out.append(dict(kind='vague', x=(x + 0.5) * cellm, y=L.world - (y + 0.5) * cellm, name='wild country, little travelled'))
        print('landmarks: ' + ', '.join(f"{o['kind']} {o['name']}" for o in out))
        return out

    # -- labels --------------------------------------------------------------------------------------------------------
    def try_place(self, im, cands, limit, inside=True):
        """Place a label image (SS scale) at the first candidate top-left (1x) with little overlap; returns its rect."""
        L = self.L
        w, h = im.width / SS, im.height / SS
        best = None
        for k, (lx, ly) in enumerate(cands):
            r = (lx - 1, ly - 1, lx + w + 1, ly + h + 1)
            if inside and (r[0] < L.B + 6 or r[2] > L.B + L.MS - 6 or r[1] < L.B + 6 or r[3] > L.B + L.MS - 6):
                continue
            c = self.occ.area(r) + k * 3
            if best is None or c < best[0]:
                best = (c, lx, ly, r)
        if best is None or best[0] > w * h * limit:
            return None
        _, lx, ly, r = best
        self.occ.add(r)
        return lx, ly, r

    def blit(self, im, x, y, halo=True, strength=0.55):
        self.blits.append((im, x, y, halo, strength))

    # -- assembly --------------------------------------------------------------------------------------------------------
    def render(self):
        a = self.a
        L = self.L
        rng = self.trng
        self.load()
        self.load_extra()
        self.land_true = self.land.copy()      # source space; self.land becomes the sheet's land below
        self.route_roads()
        if self.crude:
            self.road_usage()
            self.certainty_crude()
        else:
            self.certainty_field()
        land_src = self.simplify_land()
        t = time.time()
        if self.crude:
            self.warp = self.make_crude_warp()
            err = self.warp.build_inverse()
            print(f'warp inverse: max residual {err:.2f} px')
        else:
            self.warp = Warp.fine(L.MS, a.seed, self.cert_small)
        self.sx, self.sy = self.warp.inverse_maps(L.MS)
        print(f'warp: max displacement {float(np.max(np.hypot(self.warp.dx, self.warp.dy))):.0f} px '
              f'({float(np.max(np.hypot(self.warp.dx, self.warp.dy))) * L.mpp / 1000:.1f} km) ({time.time() - t:.0f} s)')
        self.glyph_fields()
        if self.crude:
            landm = self.schematic_land()
            self.land_w = gblur(landm.astype(np.float32), 1.0)
        else:
            self.land_w = remap(land_src, self.sx, self.sy)
            landm = self.land_w > 0.5
        self.landm = landm
        self.land = landm                      # placement helpers (place_box) look at the sheet's land
        rivers = self.river_lines()
        self.riv_src = self.riv_src_raster()
        lms = self.landmarks()
        self.lms = lms

        # ---- raster: paper, sea wash, hatching, coast --------------------------------------------------------------
        t = time.time()
        par = self.parchment(a.seed + 3)
        mean = par[L.B:-L.B, L.B:-L.B].reshape(-1, 3).mean(axis=0)
        par = lerp(par, mean * np.array([1.04, 1.02, 0.95], np.float32), 0.45 * self.map_mask_full()[..., None])   # less mottled, a touch yellowed
        self.par = par
        img = par.copy()
        B, MS = L.B, L.MS
        m = img[B:B + MS, B:B + MS]
        lw = self.land_w
        sh = np.roll(np.roll(lw, 2, 0), -2, 1)                                     # the wash misses the line a little
        seaw = 1 - smoothstep(0.35, 0.65, sh)
        nz = self.rng_noise((MS, MS), 14, 41)
        near = gblur(landm.astype(np.float32), 40)
        wa = seaw * (0.36 + 0.18 * nz + 0.2 * np.clip(near * 3, 0, 1))
        m = lerp(m, m * (np.array(SEA_TINT, np.float32) / 225.0), wa[..., None])
        # wavy hatching: broken rows of waves, denser near the shore
        yy, xx = np.mgrid[0:MS, 0:MS].astype(np.float32)
        sp = 13.0
        row = np.floor(yy / sp)
        ph = (np.sin(row * 1.7) * 3 + np.cos(row * 0.53) * 2)
        yo = yy + 2.6 * np.sin(2 * math.pi * xx / 26.0 + ph) + (self.rng_noise((MS, MS), 30, 43) - 0.5) * 3
        v = np.mod(yo, sp)
        dd = np.minimum(v, sp - v)
        hl = np.clip(1.5 - dd, 0, 1)
        brk = self.rng_noise((MS, MS), 90, 44)
        brk2 = noise((MS // 4, MS), 3, a.seed + 45, 2, 0.5)
        brk2 = np.asarray(fimg(brk2).resize((MS, MS), Image.BILINEAR))
        dens = 0.38 + 0.5 * np.clip(near * 2.5, 0, 1)
        on = smoothstep(1 - dens - 0.05, 1 - dens + 0.05, 0.5 * brk + 0.5 * brk2)
        cdf, xs_ = rm.norm_ppf_lut()
        sig = 6.0
        g = np.clip(gblur(landm.astype(np.float32), sig), 1e-7, 1 - 1e-7)
        Dc = -np.interp(g, cdf, xs_).astype(np.float32) * sig
        hatch = hl * on * smoothstep(3.5, 6.0, Dc) * (1 - landm)
        m = lerp(m, np.array(RIVER_INK, np.float32) * 0.8, (hatch * 0.62)[..., None])
        # coast: an uneven pen; looser and broken where the land is little known
        cert_w = remap(self.cert, self.sx, self.sy)
        self.cert_w = cert_w
        if not self.crude:          # the crude sheet's coast is drawn as pen strokes on the overlay instead
            wid = 0.75 + 0.55 * self.rng_noise((MS, MS), 40, 46) + 0.35 * cert_w
            coast = iso_line(gblur(lw, 0.7), 0.5, 1.0) * np.clip(wid, 0.4, 1.6)
            dash = smoothstep(0.35, 0.55, self.rng_noise((MS, MS), 160, 47))
            coast *= lerp(dash * 0.75, np.ones_like(dash), np.clip(cert_w * 2.2, 0, 1))
            # a second, fainter shore line just off the coast where the scribe went over it again
            coast2 = iso_line(gblur(lw, 1.5), 0.36, 0.5) * 0.35 * smoothstep(0.4, 0.6, self.rng_noise((MS, MS), 60, 48))
            m = lerp(m, np.array(IRON, np.float32), np.clip(np.maximum(coast, coast2), 0, 1)[..., None] * 0.9)
        img[B:B + MS, B:B + MS] = m
        print(f'raster: {time.time() - t:.0f} s')

        # ---- vectors on the overlay ----------------------------------------------------------------------------------
        ov = Image.new('RGBA', (L.W * SS, L.H * SS), (0, 0, 0, 0))
        d = ImageDraw.Draw(ov)
        self.occ = Occupancy()

        # road polylines on the sheet
        roads = []
        rmask = Image.new('L', (MS, MS), 0)
        rd = ImageDraw.Draw(rmask)
        crude = self.crude
        for lk in self.links:
            q = self.wq_arr(lk['world'])
            q = wobble(q, rng, amp=1.3 if crude else 0.9, wl=60, step=3)
            lk['sheet'] = q
            roads.append(q)
            rd.line([(x - B, y - B) for x, y in q], fill=255, width=7)
        self.road_mask = np.asarray(rmask) > 0
        # where the roads cross rivers, as indices on the sheet road (bridges and fords; crude rivers pass through them)
        for lk in self.links:
            q = lk['sheet']
            lk['cross_q'] = []
            for cx_, cy_, isb in lk['cross']:
                qx, qy = self.wq(cx_, cy_)
                lk['cross_q'].append((int(np.argmin(np.hypot(q[:, 0] - qx, q[:, 1] - qy))), isb))
        if crude:
            r8 = np.asarray(Image.fromarray(self.road_mask.astype(np.uint8) * 255).resize((MS // 8, MS // 8), Image.BOX)) > 0
            self.road_dist8 = bfs_distance(r8) * 8

        # settlements: towns, castles, and the larger villages near the roads (crude: near the main roads, fewer)
        roadpts = np.vstack([lk['world'] for lk in self.links if lk.get('main', True) or not crude]) if self.links else np.zeros((0, 2))
        cellk = {}
        for x, y in roadpts[::2]:
            cellk.setdefault((int(x // 500), int(y // 500)), []).append((x, y))

        def road_dist(x, y):
            best = 1e9
            for dx in (-1, 0, 1):
                for dy in (-1, 0, 1):
                    for px, py in cellk.get((int(x // 500) + dx, int(y // 500) + dy), ()):
                        best = min(best, math.hypot(px - x, py - y))
            return best
        shown = [s for s in self.sett.values() if s['kind'] in ('town', 'castle')]
        vills = [s for s in self.sett.values() if s['kind'] == 'village']
        hearths = np.array([s.get('hearth', 0) for s in vills])
        hmed = float(np.median(hearths)) if len(hearths) else 0
        vmax_d, vspace, vcap = (450, 1500, 18) if crude else (900, 1300, 10 ** 6)
        cand = sorted([s for s in vills if s.get('hearth', 0) >= hmed * 0.9 and road_dist(s['x'], s['y']) < vmax_d],
                      key=lambda s: -s.get('hearth', 0))
        chosen_v = []
        for s in cand:
            if len(chosen_v) < vcap and all(math.hypot(s['x'] - o['x'], s['y'] - o['y']) > vspace for o in shown + chosen_v):
                chosen_v.append(s)
        shown += chosen_v
        self.shown_ids = [s['id'] for s in shown]
        print(f'settlements drawn: {sum(1 for s in shown if s["kind"] == "town")} towns, '
              f'{sum(1 for s in shown if s["kind"] == "castle")} castles, {len(chosen_v)} of {len(vills)} villages')
        # size by importance (crude): towns by prosperity rank, castles and villages small
        towns = sorted([s for s in shown if s['kind'] == 'town'], key=lambda s: s.get('prosperity', 0))
        for k, s in enumerate(towns):
            s['imp'] = k / max(1, len(towns) - 1)
        base = {'town': 1.08, 'castle': 1.0, 'village': 1.0}
        for s in shown:
            if crude:
                s['sc'] = {'town': 0.74 + 0.86 * s.get('imp', 0) ** 1.6, 'castle': 0.7, 'village': 0.78}[s['kind']]
            else:
                s['sc'] = base[s['kind']]
            s['qx'], s['qy'] = self.wq(s['x'], s['y'])
            f_ = s['sc'] / base[s['kind']]
            r = [v * f_ for v in {'town': (20, 34, 20, 12), 'castle': (13, 27, 13, 9), 'village': (11, 14, 11, 6)}[s['kind']]]
            s['box'] = (s['qx'] - r[0], s['qy'] - r[1], s['qx'] + r[2], s['qy'] + r[3])
            self.occ.add(s['box'])
        self.shown = shown
        if crude:
            # every place must stand on the sheet's land (the schematic coast keeps them, this is the check)
            off = [s for s in shown if not landm[int(min(MS - 1, max(0, s['qy'] - B))), int(min(MS - 1, max(0, s['qx'] - B)))]]
            for s in off:
                yy_, xx_ = np.ogrid[0:MS, 0:MS]
                landm |= (xx_ - (s['qx'] - B)) ** 2 + (yy_ - (s['qy'] - B)) ** 2 < 30 ** 2
            if off:
                print(f'schematic coast: {len(off)} settlements were at sea, land added under them')
            rs = np.vstack([lk['sheet'] for lk in self.links])
            sea_f = float(np.mean([not landm[int(min(MS - 1, max(0, y - B))), int(min(MS - 1, max(0, x - B)))] for x, y in rs[::3]]))
            print(f'schematic coast: {sea_f * 100:.2f} % of road points at sea')
            rivers = self.schematic_rivers(rivers)

        # titles and furniture reserve their room first (over the sea)
        self.title_box = self.place_box(980, 300, (0.25, 0.07))
        self.note_box = self.place_box(760, 230, (0.12, 0.93))

        # settlement names
        lab_n = 0
        for s in sorted(shown, key=lambda s: {'town': 0, 'castle': 1, 'village': 2}[s['kind']]):
            k = s['kind']
            nm = s['name'].replace(' Castle', '') if k == 'castle' else s['name']
            if crude and rng.random() < 0.22:
                nm = misspell(nm, rng)
            self.spelled[s['id']] = nm
            if k == 'town':
                im = hand_text(nm, 'hand_black', (23 + 19 * s['imp'] ** 1.4) if crude else 30, IRON, rng, jitter=1.0)
            elif k == 'castle':
                im = hand_text(nm, 'hand', 18 if crude else 22, SEPIA, rng, jitter=1.1)
            else:
                im = hand_text(nm, 'hand', 16 if crude else 18, SEPIA, rng, jitter=1.2, alpha=0.9)
            w_, h_ = im.width / SS, im.height / SS
            b = s['box']
            x, y = s['qx'], s['qy']
            cands = [(b[2] + 3, y - h_ / 2 - 3), (b[0] - 3 - w_, y - h_ / 2 - 3), (x - w_ / 2, b[1] - 2 - h_), (x - w_ / 2, b[3] + 2),
                     (b[2] + 3, b[1] - h_ / 2), (b[0] - 3 - w_, b[1] - h_ / 2), (b[2] + 3, b[3] - h_ / 2), (b[0] - 3 - w_, b[3] - h_ / 2)]
            res = self.try_place(im, cands, {'town': 0.5, 'castle': 0.12, 'village': 0.04}[k])
            if res:
                self.blit(im, res[0], res[1])
                lab_n += 1
        print(f'names: {lab_n} of {len(shown)}')

        # region names: the old peoples, in red capitals
        groups = {}
        for s in self.sett.values():
            if s['kind'] in ('town', 'castle'):
                groups.setdefault(s['culture'], []).append(self.wq(s['x'], s['y']))
        reg_occ = Occupancy()
        region = {'empire': 'IMPERIUM', 'vlandia': 'VLANDIA', 'battania': 'BATTANIA', 'sturgia': 'STURGIA', 'nord': 'NORDLAND',
                  'aserai': 'ASERAI', 'khuzait': 'KHUZAIT'}
        for cu, pts in groups.items():
            if cu not in region:
                continue
            p = np.array(pts)
            cx, cy = float(np.median(p[:, 0])), float(np.median(p[:, 1]))
            ang = float(rng.uniform(-5, 5))
            im = hand_text(region[cu], 'hand_caps', 60 if cu == 'empire' else 46, VERM, rng, jitter=0.7, tracking=0.6 if cu == 'empire' else 0.45, alpha=0.66, angle=ang)
            w_, h_ = im.width / SS, im.height / SS
            best = None
            for rr in range(0, 900, 25):
                for an in (np.linspace(0, 2 * math.pi, 20, endpoint=False) if rr else [0]):
                    lx, ly = cx + rr * math.cos(an) - w_ / 2, cy + rr * math.sin(an) - h_ / 2
                    if lx < B + 20 or ly < B + 20 or lx + w_ > B + MS - 20 or ly + h_ > B + MS - 20:
                        continue
                    ok = all(landm[int(ly + h_ * fy - B), int(lx + w_ * fx - B)] for fx in (0.02, 0.2, 0.4, 0.6, 0.8, 0.98) for fy in (0.25, 0.75))
                    if not ok:
                        continue
                    c = self.occ.area((lx, ly, lx + w_, ly + h_)) * 0.25 + rr * 4 + reg_occ.area((lx, ly, lx + w_, ly + h_)) * 50
                    if best is None or c < best[0]:
                        best = (c, lx, ly)
            if best:
                self.region_labels.append((im, best[1], best[2]))
                reg_occ.add((best[1], best[2], best[1] + w_, best[2] + h_))

        # landmarks
        self.peak_glyphs = []
        for lm in lms:
            qx, qy = self.wq(lm['x'], lm['y'])
            k = lm['kind']
            if crude and k == 'vague':
                continue                # the crude sheet writes its own notes over the unknown land (vague_notes)
            if crude and k == 'peak':
                mx_, my_ = L.w2m(lm['x'], lm['y'])
                if self.cert[int(min(MS - 1, my_)), int(min(MS - 1, mx_))] < 0.3:
                    continue            # nobody on the roads has seen it
            if k == 'peak':
                gw, gh = 62, 52
                box = (qx - gw / 2, qy - gh + 4, qx + gw / 2, qy + 6)
                self.occ.add(box)
                self.peak_glyphs.append((qx, qy + 6, gw, gh))
                im = hand_text(lm['name'], 'hand', 22, IRON, rng, jitter=1.0)
                w_, h_ = im.width / SS, im.height / SS
                res = self.try_place(im, [(qx - w_ / 2, qy + 8), (qx + gw / 2 + 4, qy - h_ / 2 - 8), (qx - gw / 2 - 4 - w_, qy - h_ / 2 - 8), (qx - w_ / 2, qy - gh - h_)], 0.2)
                if res:
                    self.blit(im, res[0], res[1])
            elif k == 'sea':
                im = hand_text(lm['name'], 'hand', 40, SEPIA, rng, jitter=0.8, tracking=0.25, alpha=0.75, angle=float(rng.uniform(-8, 8)))
                w_, h_ = im.width / SS, im.height / SS
                cands = [(qx - w_ / 2 + dx, qy - h_ / 2 + dy) for dy in (0, -60, 60, -120, 120) for dx in (0, -120, 120)]
                res = self.try_place(im, cands, 0.08)
                if res:
                    self.blit(im, res[0], res[1], strength=0.8)
            elif k == 'vague':
                im = hand_text(lm['name'], 'hand', 24, SEPIA, rng, jitter=1.3, alpha=0.7)
                w_, h_ = im.width / SS, im.height / SS
                cands = [(qx - w_ / 2 + dx, qy - h_ / 2 + dy) for dy in (0, -50, 50, -100, 100) for dx in (0, -100, 100)]
                res = self.try_place(im, cands, 0.1)
                if res:
                    self.blit(im, res[0], res[1])
            else:
                im = hand_text(lm['name'], 'hand', 22 if k != 'lake' else 24, (52, 74, 90), rng, jitter=1.0, alpha=0.9)
                w_, h_ = im.width / SS, im.height / SS
                if k == 'cape':
                    ox, oy = lm['ox'], -lm['oy']
                    ol = math.hypot(ox, oy) or 1
                    ox, oy = ox / ol, oy / ol
                    cands = [(qx + ox * r_ - w_ / 2 + ox * w_ / 2, qy + oy * r_ - h_ / 2) for r_ in (24, 44, 70)]
                else:
                    cands = [(qx - w_ / 2 + dx, qy - h_ / 2 + dy) for dy in (0, -30, 30, -60, 60) for dx in (0, -50, 50)]
                res = self.try_place(im, cands, 0.12)
                if res:
                    self.blit(im, res[0], res[1], strength=0.8)

        # distances along the roads, in days on foot
        nd = 0
        for lk in self.links:
            q = lk['sheet']
            if len(q) < 4:
                continue
            s_ = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(q, axis=0).T))])
            if s_[-1] < 70:
                continue
            i = int(np.searchsorted(s_, s_[-1] / 2))
            i = min(max(1, i), len(q) - 2)
            tx, ty = q[i + 1] - q[i - 1]
            tl = math.hypot(tx, ty) or 1
            nx_, ny_ = -ty / tl, tx / tl
            im = hand_text(fmt_days(lk['m']), 'hand', 19, VERM, rng, jitter=1.2)
            w_, h_ = im.width / SS, im.height / SS
            cands = [(q[i][0] + nx_ * r_ - w_ / 2, q[i][1] + ny_ * r_ - h_ / 2) for r_ in (10, -10, 16, -16)]
            res = self.try_place(im, cands, 0.06)
            if res:
                self.blit(im, res[0], res[1], strength=0.7)
                nd += 1
        print(f'distances written: {nd} of {len(self.links)}')

        extra = self.vague_notes(rng, landm) if crude else []
        # ---- glyphs: mountains in rows of humps, forest clumps --------------------------------------------------------
        res_m = np.zeros((L.H, L.W), bool)
        for g in self.occ.grid.values():
            for r in g:
                x0, y0, x1, y1 = (int(max(0, v)) for v in r)
                res_m[y0:y1, x0:x1] = True
        if crude:
            humps, trees = self.crude_glyphs(rng, landm, res_m, roads, extra)
        else:
            sc = self.mscore
            hi = np.percentile(sc[self.Hm > self.w.sea], 93)
            mid = np.percentile(sc[self.Hm > self.w.sea], 86)
            humps = []
            row_h = 19
            for ry in range(30, MS - 6, row_h):
                x = rng.uniform(0, 20)
                while x < MS - 6:
                    y = ry + rng.uniform(-3, 3)
                    s = self.src_at(sc, x, y)
                    cw = self.src_at(self.cert, x, y)
                    if s >= mid and landm[int(y), int(min(MS - 1, x))]:
                        mount = s >= hi
                        sparse = rng.random() > (0.45 + 0.55 * cw)
                        if sparse and not mount:
                            x += 26
                            continue
                        wdt = (rng.uniform(26, 36) if mount else rng.uniform(17, 23)) * (1.15 if cw < 0.3 else 1.0)
                        hgt = wdt * (rng.uniform(0.6, 0.8) if mount else rng.uniform(0.32, 0.42))
                        cx, cy = x + B, y + B
                        x0, x1 = int(cx - wdt * 0.5), int(cx + wdt * 0.5)
                        y0, y1 = int(cy - hgt), int(cy + 2)
                        foot = landm[min(MS - 1, int(y) + 1), max(0, x0 - B):min(MS, x1 - B)]
                        rv = self.riv_w[max(0, y0 - B):min(MS, y1 - B), max(0, x0 - B):min(MS, x1 - B)]
                        rdm = self.road_mask[max(0, y0 - B):min(MS, y1 - B), max(0, x0 - B):min(MS, x1 - B)]
                        if foot.all() and not res_m[max(0, y0):y1, max(0, x0):x1].any() and (rv.size == 0 or rv.max() < 0.3) and not rdm.any():
                            humps.append((cy, 'hump', cx, cy, wdt, hgt, mount))
                        x += wdt * rng.uniform(0.55, 0.75)
                    else:
                        x += rng.uniform(10, 16)
            for qx, qy, gw, gh in self.peak_glyphs:
                humps.append((qy, 'peak', qx, qy, gw, gh, True))
            mres = np.zeros((MS, MS), bool)
            for _, _, cx, cy, wdt, hgt, _ in humps:
                mres[max(0, int(cy - hgt - B)):max(0, int(cy + 3 - B)), max(0, int(cx - wdt * 0.55 - B)):max(0, int(cx + wdt * 0.55 - B))] = True
            trees = []
            if self.cover:
                kinds = list(self.cover)
                stack = np.stack([self.cover[k] for k in kinds])
                tot = 1 - np.prod(1 - stack, axis=0)
                step = 26
                for y in range(step, MS - 8, step):
                    for x in range(step // 2, MS - 8, step):
                        jx, jy = x + rng.uniform(-step * 0.45, step * 0.45), y + rng.uniform(-step * 0.4, step * 0.4)
                        c = self.src_at(tot, jx, jy)
                        cw = self.src_at(self.cert, jx, jy)
                        if c < 0.5 or rng.random() > (c - 0.35) * (0.8 + 0.6 * cw):
                            continue
                        ix, iy = int(jx), int(jy)
                        if not landm[iy, ix] or mres[max(0, iy - 14):iy + 4, max(0, ix - 12):ix + 12].any():
                            continue
                        if self.road_mask[max(0, iy - 10):iy + 4, max(0, ix - 10):ix + 10].any():
                            continue
                        if self.riv_w[max(0, iy - 10):iy + 4, max(0, ix - 10):ix + 10].max() > 0.2:
                            continue
                        if res_m[int(jy + B - 16):int(jy + B + 4), int(jx + B - 14):int(jx + B + 14)].any():
                            continue
                        sx_, sy_ = int(self.sx[iy, ix]), int(self.sy[iy, ix])
                        kind = kinds[int(np.argmax(stack[:, min(MS - 1, max(0, sy_)), min(MS - 1, max(0, sx_))]))]
                        nt = int(rng.integers(3, 7))
                        for _ in range(nt):
                            tx, ty = jx + B + rng.uniform(-13, 13), jy + B + rng.uniform(-7, 7)
                            trees.append((ty, 'tree', tx, ty, rng.uniform(1.15, 1.4), kind, None))
        print(f'glyphs: {len(humps)} humps, {len(trees)} trees')

        # ---- draw ------------------------------------------------------------------------------------------------------
        for im, x, y in self.region_labels:
            ov.alpha_composite(im, (int(x * SS), int(y * SS)))
        # the crude coast: a few pen strokes, heavier where known, broken where guessed
        if crude:
            cw = self.cert_w
            for run in self.coast_strokes:
                p = wobble(run + B, rng, amp=1.1, wl=70, step=3)
                cv = cw[np.clip((p[:, 1] - B).astype(int), 0, MS - 1), np.clip((p[:, 0] - B).astype(int), 0, MS - 1)]
                for i0 in range(0, len(p) - 1, 36):
                    c_ = float(cv[i0:i0 + 37].mean())
                    if c_ < 0.3 and rng.random() < 0.5 * (1 - c_ / 0.3):
                        continue
                    ink_line(d, p[i0:i0 + 37], IRON, 1.3 + 1.2 * min(1.0, c_ * 1.4), rng, alpha=235, vary=0.3, seg=9)
        # rivers
        for p in rivers:
            if crude:
                pp = chaikin(p, 2) + B
                ww = wobble(pp, rng, amp=0.7, wl=40, step=2)
            else:
                pp = chaikin(np.vstack([p[::3], p[-1:]]) if len(p) > 9 else p, 2) + B
                if len(pp) < 2:
                    continue
                ww = wobble(pp, rng, amp=1.6, wl=26, step=2)
            if len(ww) < 2:
                continue
            mid_i = len(ww) // 2
            mx_, my_ = int(min(MS - 1, max(0, ww[mid_i][0] - B))), int(min(MS - 1, max(0, ww[mid_i][1] - B)))
            wide = (self.riv_wide[my_, mx_] if crude else self.riv_w[my_, mx_]) > 0.6
            ink_line(d, ww, RIVER_INK, (2.6 if wide else 1.8) if crude else (2.1 if wide else 1.5), rng, alpha=225, vary=0.3, seg=8)
        for g in sorted(humps + trees, key=lambda g: g[0]):
            if g[1] == 'tree':
                t_tree(d, g[2], g[3], g[4], g[5], rng)
            elif g[1] == 'peak':
                t_hump(d, g[2], g[3], g[4], g[5], rng, peak=True)
            else:
                t_hump(d, g[2], g[3], g[4], g[5], rng, peak=False, hatch=g[6])
        # roads
        for lk, q in zip(self.links, roads):
            ink_line(d, q, VERM, (2.7 if lk['main'] else 1.6) if crude else 2.0, rng, alpha=225, vary=0.3, seg=12)
        # bridges and fords
        nb_, nf_ = 0, 0
        ford_at = []
        for lk in self.links:
            for i, isb in lk['cross_q']:
                q = lk['sheet']
                qx, qy = q[i]
                j0, j1 = max(0, i - 3), min(len(q) - 1, i + 3)
                tx, ty = q[j1] - q[j0]
                tl = math.hypot(tx, ty) or 1
                tx, ty = tx / tl, ty / tl
                nx_, ny_ = -ty, tx
                if isb:
                    L_ = 9
                    ellipse(d, qx, qy, 6, 6, fill=PAPER + (230,))
                    for sg in (-1, 1):
                        line(d, [(qx - tx * L_ + nx_ * 3 * sg, qy - ty * L_ + ny_ * 3 * sg), (qx + tx * L_ + nx_ * 3 * sg, qy + ty * L_ + ny_ * 3 * sg)], IRON + (255,), 1.1)
                    arc = [(qx + tx * L_ * math.cos(a_) + nx_ * (3 + 3 * math.sin(a_)), qy + ty * L_ * math.cos(a_) + ny_ * (3 + 3 * math.sin(a_))) for a_ in np.linspace(0.15, math.pi - 0.15, 10)]
                    line(d, arc, IRON + (220,), 0.8)
                    nb_ += 1
                else:
                    for k in (-1, 0, 1):
                        px_, py_ = qx + tx * k * 4, qy + ty * k * 4
                        line(d, [(px_ - nx_ * 4, py_ - ny_ * 4), (px_ + nx_ * 4, py_ + ny_ * 4)], RIVER_INK + (230,), 1.0)
                    nf_ += 1
                    if crude and any(math.hypot(qx - fx_, qy - fy_) < 110 for fx_, fy_ in ford_at):
                        continue            # one word does for a cluster of fords
                    ford_at.append((qx, qy))
                    im = hand_text('ford', 'hand', 15, RIVER_INK, rng)
                    w_, h_ = im.width / SS, im.height / SS
                    res = self.try_place(im, [(qx + 6, qy - h_ - 2), (qx - w_ - 6, qy - h_ - 2), (qx + 6, qy + 3)], 0.15)
                    if res:
                        self.blit(im, res[0], res[1])
        print(f'crossings: {nb_} bridges, {nf_} fords')
        # settlements
        for s in sorted(self.shown, key=lambda s: s['qy']):
            if s['kind'] == 'town':
                t_town(d, s['qx'], s['qy'], s['sc'], rng)
            elif s['kind'] == 'castle':
                t_castle(d, s['qx'], s['qy'], s['sc'], rng)
            else:
                t_village(d, s['qx'], s['qy'], s['sc'], rng)
        # ships on the open sea
        ns = 0
        for lm in lms:
            if lm['kind'] == 'sea' and ns < 2:
                qx, qy = self.wq(lm['x'], lm['y'])
                for dx, dy in ((170, 110), (-190, 120), (200, -120), (-200, -130), (0, 190)):
                    box = (qx + dx - 20, qy + dy - 32, qx + dx + 20, qy + dy + 6)
                    if self.occ.area(box) == 0 and not landm[int(min(MS - 1, max(0, qy + dy - B))), int(min(MS - 1, max(0, qx + dx - B)))]:
                        self.occ.add(box)
                        t_ship(d, qx + dx, qy + dy, 1.2, rng, flip=bool(ns % 2))
                        ns += 1
                        break
        self.furniture(d, rng)
        # labels last
        for im, x, y, halo, st in self.blits:
            if halo:
                h, mg = halo_of(im, strength=st)
                ov.alpha_composite(h, (max(0, int(x * SS) - mg), max(0, int(y * SS) - mg)))
            ov.alpha_composite(im, (max(0, int(x * SS)), max(0, int(y * SS))))
        ov = ov.resize((L.W, L.H), Image.LANCZOS)
        self.mapimg = Image.alpha_composite(Image.fromarray(np.clip(img, 0, 255).astype(np.uint8), 'RGB').convert('RGBA'), ov)
        return self.mapimg

    # -- frame, title, sun motifs, notes ---------------------------------------------------------------------------------
    def furniture(self, d, rng):
        L = self.L
        W, B, MS = L.W, L.B, L.MS
        # a ruled double border, by hand
        for off, wd in ((-14, 2.4), (-6, 1.0)):
            for x0, x1 in (((B + off, B + off), (W - B - off, B + off)), ((W - B - off, B + off), (W - B - off, W - B - off)),
                           ((W - B - off, W - B - off), (B + off, W - B - off)), ((B + off, W - B - off), (B + off, B + off))):
                pts = wobble(np.array([x0, x1], np.float64), rng, amp=1.2, wl=300, step=6)
                ink_line(d, pts, IRON, wd, rng, alpha=230, vary=0.2, seg=20)
        # the four quarters: the sun where it stands, the pole star in the north
        mid = B / 2 - 2
        t_star(d, W / 2, mid - 6, 34)
        t_sun(d, W / 2, W - mid - 2, 34, 'full', rng)
        t_sun(d, W - mid + 4, W / 2 + 18, 30, 'rising', rng)
        t_sun(d, mid - 4, W / 2 + 18, 30, 'setting', rng)
        for txt, x, y, ang in (('Septentrio', W / 2 + 60, mid - 22, 0), ('Meridies', W / 2 + 62, W - mid - 20, 0),
                               ('Oriens', W - mid, W / 2 - 110, -90), ('Occidens', mid - 8, W / 2 - 120, 90)):
            im = hand_text(txt, 'hand', 34, VERM, rng, jitter=0.8, tracking=0.12, angle=ang)
            self.blit(im, x if ang == 0 else x - im.width / SS / 2, y if ang == 0 else y - im.height / SS / 2, halo=False)
        for txt, x, y in (('the sun at noon', W / 2 - 300, W - mid - 14), ('the star that does not move', W / 2 - 400, mid - 20)):
            im = hand_text(txt, 'hand', 20, SEPIA, rng, alpha=0.8)
            self.blit(im, x, y, halo=False)
        im = hand_text('where it rises', 'hand', 18, SEPIA, rng, alpha=0.8, angle=-90)
        self.blit(im, W - mid + 26, W / 2 + 70, halo=False)
        im = hand_text('where it sets', 'hand', 18, SEPIA, rng, alpha=0.8, angle=90)
        self.blit(im, mid - 46, W / 2 + 70, halo=False)
        # the title in a ruled box over the sea
        x0, y0, x1, y1 = self.title_box
        bx = [(x0 + 10, y0 + 12), (x1 - 8, y0 + 8), (x1 - 12, y1 - 10), (x0 + 6, y1 - 6)]
        poly(d, bx, fill=PAPER + (225,))
        ink_line(d, wobble(np.array(bx + bx[:1], np.float64), rng, amp=0.8, wl=200, step=4), IRON, 1.6, rng, seg=20)
        im = hand_text('Itinerarium Calradiae', 'hand_black', 58, VERM, rng, jitter=0.6)
        self.blit(im, (x0 + x1) / 2 - im.width / SS / 2, y0 + 34, halo=False)
        for k, (txt, sz) in enumerate((('the roads, towns & stations of Calradia', 26),
                                       ('as told by carters, pilgrims & the men of the caravans', 24),
                                       ('copied at Diathma, in the year 1084', 22))):
            im = hand_text(txt, 'hand', sz, IRON, rng, jitter=0.9, alpha=0.9)
            self.blit(im, (x0 + x1) / 2 - im.width / SS / 2, y0 + 120 + k * 42, halo=False)
        # the note on distances, with a rough day's march
        x0, y0, x1, y1 = self.note_box
        lines_ = ['The numbers along the roads are days on foot', 'from one stop to the next, by the common reckoning.',
                  'A horseman makes them in two parts of three.']
        for k, txt in enumerate(lines_):
            im = hand_text(txt, 'hand', 23, IRON, rng, jitter=1.0, alpha=0.88)
            self.blit(im, x0 + 20, y0 + 16 + k * 36, halo=True, strength=0.7)
        dm = DAY_M / L.mpp * 0.93            # drawn from memory, a little short
        if self.crude:                       # ... at the sheet's typical scale, which differs everywhere
            dm *= float(np.median([self.warp.local_scale(*L.w2m(s['x'], s['y'])) for s in self.sett.values() if s['kind'] == 'town']))
        lx, ly = x0 + 30, y0 + 170
        pts = wobble(np.array([(lx, ly), (lx + dm, ly + 3)], np.float64), rng, amp=1.0, wl=80, step=3)
        ink_line(d, pts, VERM, 2.0, rng, seg=10)
        for px, py in (pts[0], pts[-1]):
            line(d, [(px, py - 7), (px, py + 7)], VERM + (230,), 1.6)
        im = hand_text("about a day's march", 'hand', 22, VERM, rng)
        self.blit(im, lx + dm + 14, ly - 16, halo=True, strength=0.7)
        # margin notes from an earlier owner
        im = hand_text('the passes are shut by snow from the feast of the Saint until spring', 'hand', 20, SEPIA, rng, alpha=0.65, jitter=1.3, angle=0)
        self.blit(im, B + 80, W - B + 34, halo=False)
        im = hand_text('ask at the inns for the way', 'hand', 20, SEPIA, rng, alpha=0.6, jitter=1.3, angle=0)
        self.blit(im, W - B - 520, B - 54, halo=False)
        if self.crude:      # after Matthew Paris's note on his map of Britain: the page set the shape, not the land
            im = hand_text('had the skin been longer, the land had been drawn longer', 'hand', 20, SEPIA, rng, alpha=0.62, jitter=1.3)
            self.blit(im, W - B - im.width / SS - 60, W - B + 34, halo=False)

    # -- the sheet's wear (applied last, over the annotations too) -----------------------------------------------------
    def wear(self, img, seed):
        L = self.L
        W, H = L.W, L.H
        rng = np.random.default_rng(seed)
        out = np.asarray(img.convert('RGB'), np.float32).copy()
        yy, xx = np.mgrid[0:H, 0:W].astype(np.float32)
        fine = noise((H, W), 200, seed + 1, 2, 0.5)
        paper = np.array(PAPER, np.float32)
        # folds: the sheet was folded in four
        fx = W * 0.5 + rng.uniform(-30, 30)
        fy = H * 0.5 + rng.uniform(-30, 30)
        dxf = xx - (fx + 4 * np.sin(yy / 410.0 + 1.3) + 2 * np.sin(yy / 97.0))
        dyf = yy - (fy + 4 * np.sin(xx / 380.0 + 0.4) + 2 * np.sin(xx / 113.0))
        for dd_, k in ((dxf, 1.0), (dyf, 0.85)):
            shade = 1 + 0.07 * np.exp(-((dd_ + 2.5) / 2.5) ** 2) - 0.13 * np.exp(-((dd_ - 2.5) / 3.5) ** 2) - 0.035 * np.exp(-(dd_ / 28.0) ** 2)
            out *= (1 + (shade - 1) * k)[..., None]
            rub = np.exp(-(dd_ / 4.0) ** 2) * (0.25 + 0.55 * (fine > 0.55))
            out = lerp(out, paper * 1.02, (rub * 0.45 * k)[..., None])
        cr = np.exp(-(np.hypot(xx - fx, yy - fy) / 30.0) ** 2)
        out = lerp(out, paper * 1.04, (cr * 0.55 * (0.5 + 0.5 * fine))[..., None])
        # creases
        for _ in range(9):
            x0, y0 = rng.uniform(0, W), rng.uniform(0, H)
            an = rng.uniform(0, math.pi)
            ln = rng.uniform(250, 900)
            ux, uy = math.cos(an), math.sin(an)
            tt = (xx - x0) * ux + (yy - y0) * uy
            dd_ = -(xx - x0) * uy + (yy - y0) * ux + 1.5 * np.sin(tt / 60.0)
            env = np.clip(1 - np.abs(tt) / (ln / 2), 0, 1) ** 0.5
            s_ = 1 + env * (0.05 * np.exp(-((dd_ + 1.2) / 1.2) ** 2) - 0.07 * np.exp(-((dd_ - 1.2) / 1.6) ** 2))
            out *= s_[..., None]
        # a stain (wine, by the colour) with a tide line, and a spot of candle wax
        cx, cy = W * rng.uniform(0.8, 0.85), H * rng.uniform(0.17, 0.22)
        r = W * 0.06
        sn = noise((H, W), 7, seed + 3, 3, 0.55) - 0.5
        dd_ = np.minimum(np.hypot((xx - cx) * 1.15, (yy - cy) * 0.9) / r, np.hypot((xx - cx - r * 0.7), (yy - cy - r * 0.5)) / (r * 0.6)) + sn * 0.6
        ring = np.exp(-((dd_ - 1.0) / 0.035) ** 2) * 0.16 + np.exp(-((dd_ - 0.9) / 0.08) ** 2) * 0.05
        blot = np.clip(1 - dd_, 0, 1) ** 0.5 * 0.08
        out *= (1 - (ring + blot)[..., None] * np.array([0.3, 0.55, 1.0], np.float32))
        ex, ey = W * 0.18, H * 0.37
        dd2 = np.hypot(xx - ex, yy - ey) / 26.0 + (fine - 0.5) * 0.3
        wax = smoothstep(1.0, 0.8, dd2)
        out = lerp(out, out * 0.86 + np.array([28, 22, 6], np.float32), (wax * 0.55)[..., None])
        # foxing
        for _ in range(55):
            fx_, fy_ = rng.uniform(0, W), rng.uniform(0, H)
            rr = rng.uniform(2, 10)
            y0, y1, x0, x1 = int(max(0, fy_ - rr * 3)), int(min(H, fy_ + rr * 3)), int(max(0, fx_ - rr * 3)), int(min(W, fx_ + rr * 3))
            dd3 = np.hypot(xx[y0:y1, x0:x1] - fx_, yy[y0:y1, x0:x1] - fy_) / rr
            out[y0:y1, x0:x1] *= (1 - (np.exp(-dd3 ** 2) * rng.uniform(0.06, 0.16))[..., None] * np.array([0.5, 0.8, 1.0], np.float32))
        # paper grain over everything (ink included)
        out *= (0.965 + 0.05 * fine)[..., None]
        # deckle edge on a dark table
        m = 26
        e = np.minimum(np.minimum(xx - m, W - 1 - m - xx), np.minimum(yy - m, H - 1 - m - yy))
        e = e + (noise((H, W), 40, seed + 5, 3, 0.5) - 0.5) * 14
        for _ in range(4):        # small tears
            tx, ty = (rng.uniform(0.1, 0.9) * W, m) if rng.random() < 0.5 else (W - m, rng.uniform(0.1, 0.9) * H)
            e = e - 14 * np.exp(-((xx - tx) ** 2 + (yy - ty) ** 2) / (2 * 9.0 ** 2))
        e = np.minimum(e, (xx * -1 + yy * -1 + (W - m) + (H - m) - 60) / 1.4)   # a worn corner, bottom right
        sheet = smoothstep(-1.0, 1.0, e)
        edge = smoothstep(0, 16, e)
        out = lerp(out * np.array([0.8, 0.7, 0.55], np.float32), out, edge[..., None] * 0.75 + 0.25)
        wood = np.array((54, 38, 26), np.float32) * (0.85 + 0.3 * noise((H // 16, W), 6, seed + 6, 3, 0.5)[np.minimum(yy.astype(int) // 16, H // 16 - 1), xx.astype(int)][..., None])
        shadow = np.asarray(fimg(gblur(sheet, 9)).transform((W, H), Image.AFFINE, (1, 0, -7, 0, 1, -9)), np.float32)
        wood *= (1 - 0.55 * shadow)[..., None]
        out = lerp(wood, out, sheet[..., None])
        return Image.fromarray(np.clip(out, 0, 255).astype(np.uint8), 'RGB')

    # -- the owner's annotations ---------------------------------------------------------------------------------------
    def journey(self, start_id, end_id):
        """Dijkstra over the link graph (navmesh lengths); returns the list of links in travel order."""
        adj = collections.defaultdict(list)
        for k, lk in enumerate(self.links):
            adj[lk['a']].append((lk['c'], k))
            adj[lk['c']].append((lk['a'], k))
        dist, prev = {start_id: 0.0}, {}
        pq = [(0.0, start_id)]
        while pq:
            dd, u = heapq.heappop(pq)
            if u == end_id:
                break
            if dd > dist.get(u, 1e18):
                continue
            for v, k in adj[u]:
                nd = dd + self.links[k]['m']
                if nd < dist.get(v, 1e18):
                    dist[v] = nd
                    prev[v] = (u, k)
                    heapq.heappush(pq, (nd, v))
        if end_id not in prev:
            return [], [start_id]
        out, nodes, n = [], [end_id], end_id
        while n != start_id:
            u, k = prev[n]
            q = self.links[k]['sheet']
            out.append(q if self.links[k]['c'] == n else q[::-1])
            nodes.append(u)
            n = u
        return out[::-1], nodes[::-1]

    def annotations(self, rng):
        """The owner's layer: towns ticked in darker ink, the ridden route in pencil, notes, Ulfr's circle."""
        L = self.L
        W = L.W
        ink = Image.new('RGBA', (W * SS, W * SS), (0, 0, 0, 0))
        di = ImageDraw.Draw(ink)
        pen = Image.new('L', (W * SS, W * SS), 0)
        dp = ImageDraw.Draw(pen)
        blits = []
        en1 = self.sett.get('town_EN1')
        lm_ = {(lk['a'], lk['c']): lk['m'] for lk in self.links}
        # the start: a town 4-7 stops away, about 25-40 km of road
        best = None
        for s in self.sett.values():
            if s['kind'] != 'town' or s['id'] == en1['id']:
                continue
            segs, nodes = self.journey(s['id'], en1['id'])
            if not segs:
                continue
            km = sum(lm_.get((u, v), lm_.get((v, u), 0.0)) for u, v in zip(nodes[:-1], nodes[1:])) / 1000   # by the road, not the sheet
            c = abs(km - 32) + (0 if 4 <= len(nodes) <= 8 else 20)
            if best is None or c < best[0]:
                best = (c, s, segs, nodes, km)
        _, start, segs, nodes, km = best
        print(f'annotated journey: {start["name"]} -> {en1["name"]}, {len(nodes) - 1} stops, ~{km:.0f} km of road')
        route = np.vstack(segs)
        # the true end: under half a day off the road, north-east of Epicrotea (the map never knows it)
        # The truth lives in the world; everything is drawn through the sheet's mapping (wq), so on the crude sheet the
        # leg, the circle and the ticks land where this sheet draws those places, not where they are.
        B, MS = L.B, L.MS
        stw = 13 * L.mpp                    # one step of the off-road leg, metres
        lt = self.land_true

        def src_px(x, y):
            mx, my = L.w2m(x, y)
            return int(min(MS - 1, max(0, my))), int(min(MS - 1, max(0, mx)))

        def sheet_land(x, y):
            qx_, qy_ = self.wq(x, y)
            return 0 <= int(qy_ - B) < MS and 0 <= int(qx_ - B) < MS and self.landm[int(qy_ - B), int(qx_ - B)]
        best_t = None
        for deg_ in range(0, 360, 10):
            an = math.radians(deg_)
            pts_ = [(en1['x'] + math.sin(an) * k * stw, en1['y'] + math.cos(an) * k * stw) for k in range(1, 10)]
            if not all(lt[src_px(x, y)] and sheet_land(x, y) for x, y in pts_):
                continue
            # well inland (about 1 km of land around the end), close to a river, and away from the road
            iy, ix = src_px(*pts_[-1])
            if not lt[max(0, iy - 60):iy + 60:10, max(0, ix - 60):ix + 60:10].all():
                continue
            rv = self.riv_src[max(0, iy - 45):iy + 45, max(0, ix - 45):ix + 45].max()
            c = (0 if rv > 0.4 else 10) + abs(deg_ - 40) / 60
            if best_t is None or c < best_t[0]:
                best_t = (c, an, rv > 0.4)
        an = best_t[1] if best_t else math.radians(200)
        near_river = bool(best_t and best_t[2])
        tail_w = [(en1['x'], en1['y'])]
        for k in range(1, 10):
            tail_w.append((en1['x'] + math.sin(an) * k * stw + rng.normal(0, 2) * L.mpp, en1['y'] + math.cos(an) * k * stw + rng.normal(0, 2) * L.mpp))
        tail = [self.wq(x, y) for x, y in tail_w]

        def pencil(pts, w=4.0, amp=1.4, fill=215):
            ww = wobble(np.asarray(pts, np.float64), rng, amp=amp, wl=50, step=3)
            dp.line([(x * SS, y * SS) for x, y in ww], fill=fill, width=int(w * SS), joint='curve')
            return ww

        li = np.pad(self.landm.astype(np.float32), ((1, 0), (1, 0))).cumsum(0).cumsum(1)

        def land_area(r):
            x0, y0, x1, y1 = (int(min(MS, max(0, v - B))) for v in r)
            return float(li[y1, x1] - li[y0, x1] - li[y1, x0] + li[y0, x0])

        def note(im, cands, limit=0.9, around=None):
            """Place a note: the given candidates, or a ring of spots around a point; prefers open water and empty paper."""
            w_, h_ = im.width / SS, im.height / SS
            if around is not None:
                cx_, cy_, r0 = around
                cands = list(cands)
                for rr in (r0, r0 * 1.2, r0 * 1.45):
                    for a_ in np.linspace(0, 2 * math.pi, 16, endpoint=False):
                        cands.append((cx_ + rr * math.cos(a_) - w_ / 2, cy_ + rr * math.sin(a_) - h_ / 2))
            best = None
            for k, (lx, ly) in enumerate(cands):
                r = (lx, ly, lx + w_, ly + h_)
                if r[0] < B + 6 or r[2] > B + MS - 6 or r[1] < B + 6 or r[3] > B + MS - 6:
                    continue
                c = 4 * self.occ.area(r) + 0.25 * land_area(r) + k * 0.02 * w_ * h_
                if best is None or c < best[0]:
                    best = (c, lx, ly, r)
            lx, ly, r = (best[1], best[2], best[3]) if best else (cands[0][0], cands[0][1], None)
            if r:
                self.occ.add(r)
            blits.append((im, lx, ly))
            return lx, ly, r
        pencil(route, 4.2)
        pencil(route[::-1] + rng.normal(0, 1.0, route.shape), 2.0, 2.6, 170)      # gone over twice in places
        # the off-road leg, dashed: they left the road here
        tl = resample(np.array(tail), 2)
        for i in range(0, len(tl) - 6, 12):
            dp.line([(x * SS, y * SS) for x, y in tl[i:i + 7]], fill=205, width=int(4 * SS))
        # ticks at the towns and castles passed, in the owner's ink
        def tick(bx):
            tx, ty = bx[2] + 2, bx[1] + 4
            stroke = [(tx - 9, ty + 2), (tx - 3, ty + 11), (tx + 13, ty - 13)]
            line(di, wobble(np.array(stroke, np.float64), rng, amp=0.5, wl=8, step=1), OWNER_INK + (240,), 4.0)
        for sid in nodes:
            if self.sett[sid].get('box'):
                tick(self.sett[sid]['box'])
        # two places visited before, ticked too
        others = [s for s in self.shown if s['kind'] == 'town' and s['id'] not in nodes]
        others.sort(key=lambda s: math.hypot(s['x'] - start['x'], s['y'] - start['y']))
        for s in others[:2]:
            tick(s['box'])
        # ink notes
        st = self.sett[nodes[2]] if len(nodes) > 3 else start
        for s, txt in ((start, 'set out from here, 3rd of spring'), (st, 'good inn - the Red Ox')):
            im = hand_text(txt, 'ink_note', 34, OWNER_INK, rng, jitter=0.8, angle=float(rng.uniform(-6, 3)))
            w_, h_ = im.width / SS, im.height / SS
            bx = s['box']
            note(im, [(bx[0] - w_ * 0.3, bx[3] + 30), (bx[0] - w_ * 0.3, bx[1] - h_ - 34), (bx[2] + 10, bx[3] + 30),
                      (bx[0] - w_ - 10, bx[3] + 20), (bx[0] - w_ * 0.5, bx[3] + 70), (bx[0] - w_ * 0.5, bx[1] - h_ - 80)])
            # a short pen stroke from the note to the place
            line(di, [(bx[0] + 6, bx[3] + 4), (bx[0] + 2, bx[3] + 24)], OWNER_INK + (200,), 2.0)
        # Ulfr's guess: a circle sized by his error, a little off the true spot
        txp, typ = tail[-1]
        ea = an + math.radians(rng.uniform(-50, 50))
        gwx, gwy = tail_w[-1][0] + math.sin(ea) * 46 * L.mpp, tail_w[-1][1] + math.cos(ea) * 46 * L.mpp   # his error: about 0.75 km
        gx, gy = self.wq(gwx, gwy)
        # about half a day's march across: a Nord far from home, by day, just off a road; at this sheet's local scale
        R = 0.55 * DAY_M / L.mpp * self.warp.local_scale(*L.w2m(gwx, gwy))
        circ = [(gx + R * math.cos(a_) * (1 + 0.04 * math.sin(3 * a_)), gy + R * 0.93 * math.sin(a_)) for a_ in np.linspace(-0.3, 2 * math.pi + 0.25, 90)]
        pencil(circ, 4.4, 1.2)
        pencil([(gx + R * math.cos(a_), gy + R * 0.93 * math.sin(a_)) for a_ in np.linspace(2.2, 3.4, 20)], 2.0, 2.0, 160)
        im = hand_text('Ulfr reckons we are here', 'pencil', 50, GRAPHITE, rng, jitter=0.9, angle=-4)
        w_, h_ = im.width / SS, im.height / SS
        self.occ.add((gx - R, gy - R, gx + R, gy + R))
        cands = []
        for t_ in (0.0, -0.35, 0.35, -0.7, 0.7):
            cands += [(gx + R + 14 + ox_, gy - h_ / 2 + t_ * R) for ox_ in (0, 70, 140)]
            cands += [(gx - R - 14 - w_ - ox_, gy - h_ / 2 + t_ * R) for ox_ in (0, 70)]
            cands += [(gx - w_ / 2 + t_ * R, gy + R + 10), (gx - w_ / 2 + t_ * R, gy - R - 10 - h_)]
        lx, ly, _ = note(im, cands)
        # an arrow from the words to the circle's rim
        tcx, tcy = lx + w_ / 2, ly + h_ / 2
        va = math.atan2(tcy - gy, tcx - gx)
        ax, ay = gx + R * 1.02 * math.cos(va), gy + R * 0.95 * math.sin(va)
        sx_ = min(max(gx + (R * 1.3) * math.cos(va), lx), lx + w_)
        sy_ = ly + h_ + 4 if ay > ly + h_ else (ly - 4 if ay < ly else ly + h_ / 2)
        pencil([(sx_, sy_), (ax, ay)], 3.0, 0.4)
        ux, uy = (sx_ - ax), (sy_ - ay)
        ul = math.hypot(ux, uy) or 1
        ux, uy = ux / ul, uy / ul
        pencil([(ax + (ux * 0.9 - uy * 0.45) * 16, ay + (uy * 0.9 + ux * 0.45) * 16), (ax, ay),
                (ax + (ux * 0.9 + uy * 0.45) * 16, ay + (uy * 0.9 - ux * 0.45) * 16)], 3.0, 0.2)
        first = (lx, ly, w_, h_)
        # his words are about the land, not the sheet
        bearing = (math.degrees(math.atan2(gwx - en1['x'], gwy - en1['y'])) + 360) % 360
        compass = ['north', 'north-east', 'east', 'south-east', 'south', 'south-west', 'west', 'north-west'][int((bearing + 22.5) // 45) % 8]
        days = math.hypot(gwx - en1['x'], gwy - en1['y']) / DAY_M
        span = 'half a day' if days > 0.35 else 'a few hours'
        said = f'"{span} {compass} of {en1["name"]}' + (', by the river"' if near_river else '"')
        self.ulfr_said = said
        im = hand_text(said, 'pencil', 32, GRAPHITE, rng, angle=-4)
        w2, h2 = im.width / SS, im.height / SS
        lx, ly, w_, h_ = first
        note(im, [(lx + w_ / 2 - w2 / 2, ly + h_ + 6), (lx, ly + h_ + 6), (lx + w_ - w2, ly + h_ + 6), (lx + w_ / 2 - w2 / 2, ly - h2 - 6)])
        # a crossing marked doubtful, in pencil
        fords = [(lk, c) for lk in self.links for c in lk['cross'] if not c[2]]
        if fords:
            on_route = [(lk, c) for lk, c in fords if lk['a'] in nodes and lk['c'] in nodes]
            lk, c = min(on_route or fords, key=lambda fc: math.hypot(fc[1][0] - start['x'], fc[1][1] - start['y']))
            qx, qy = self.wq(c[0], c[1])
            ellipse_pts = [(qx + 26 * math.cos(a_), qy + 18 * math.sin(a_)) for a_ in np.linspace(0, 2 * math.pi * 1.1, 36)]
            pencil(ellipse_pts, 3.2, 0.8)
            im = hand_text('ford too deep after rain', 'pencil', 34, GRAPHITE, rng, angle=float(rng.uniform(-5, 5)))
            w_, h_ = im.width / SS, im.height / SS
            note(im, [], around=(qx, qy, 70))
        # assemble: ink at SS, the pencil as grainy graphite
        for im, x, y in blits:
            ink.alpha_composite(im, (int(x * SS), int(y * SS)))
        ink = ink.resize((W, W), Image.LANCZOS)
        pen = np.asarray(pen.resize((W, W), Image.LANCZOS), np.float32) / 255.0
        grain = np.random.default_rng(self.a.seed + 77).random((W, W)).astype(np.float32)
        grain = 0.45 + 0.55 * gblur(grain, 0.5)
        pa = np.clip(pen * grain * 0.95, 0, 1)
        pl = Image.new('RGBA', (W, W), GRAPHITE + (0,))
        pl.putalpha(Image.fromarray((pa * 255).astype(np.uint8), 'L'))
        # truth for the record (not drawn): the party's real position
        self.truth = (txp, typ, gx, gy, R, tail_w[-1], (gwx, gwy))
        return Image.alpha_composite(pl, ink)

    # -- output ----------------------------------------------------------------------------------------------------------
    def write(self):
        a = self.a
        L = self.L
        os.makedirs(a.out, exist_ok=True)
        pre = os.path.join(a.out, self.prefix)
        t = time.time()
        mapimg = self.render()
        sheet = self.wear(mapimg, a.seed + 9)
        if a.bake:
            self.bake_out(sheet)
            return
        p = pre + '.png'
        sheet.save(p, optimize=True)
        sheet.resize((1600, 1600), Image.LANCZOS).save(pre + '_preview.jpg', quality=90)
        print(f'wrote {p} and its preview ({time.time() - t:.0f} s)')
        ann = self.annotations(np.random.default_rng(a.seed + 2000))
        sheet2 = self.wear(Image.alpha_composite(mapimg, ann), a.seed + 9)
        p2 = pre + '_annotated_preview.jpg'
        sheet2.resize((1600, 1600), Image.LANCZOS).save(p2, quality=90)
        if a.annotated_full:
            sheet2.save(pre + '_annotated.png', optimize=True)
        print(f'wrote {p2}')
        meta = L.to_json()
        w = self.warp
        warp = dict(note='sheet pixel = map_rect.xy + p + D(p), p = (x / world_size_m * map_rect.w, (1 - y / world_size_m) * map_rect.h); '
                         'D bilinear on an n x n grid spanning [0, map_rect.w] in both axes (clamped outside); dx, dy in pixels. '
                         'Everything drawn on the sheet (annotations, a companion circle, a click) must go through it.',
                    n=w.n, dx=np.round(w.dx, 2).tolist(), dy=np.round(w.dy, 2).tolist())
        if w.inv is not None:
            warp['inverse'] = dict(note='p = q + E(q), q = sheet pixel - map_rect.xy; E bilinear on an n x n grid over [0, map_rect.w]',
                                   n=w.inv['n'], ex=np.round(w.inv['ex'], 2).tolist(), ey=np.round(w.inv['ey'], 2).tolist())
        if w.stats:
            warp['stats'] = w.stats
        tr = self.truth
        meta.update(style=a.style, crude=self.crude, scene=a.scene, map_scale=self.w.map_scale, map_origin=[self.w.ox, self.w.oy],
                    day_march_m=DAY_M, warp=warp,
                    names_as_written={k: v for k, v in self.spelled.items() if v != self.sett[k]['name'].replace(' Castle', '')},
                    sample_annotation=dict(true_position_px=[round(tr[0], 1), round(tr[1], 1)],
                                           true_position_world_m=[round(tr[5][0], 1), round(tr[5][1], 1)],
                                           companion_guess_world_m=[round(tr[6][0], 1), round(tr[6][1], 1)],
                                           companion_circle_px=[round(tr[2], 1), round(tr[3], 1), round(tr[4], 1)],
                                           companion_said=self.ulfr_said))
        with open(pre + '.json', 'w') as fh:
            json.dump(meta, fh)


    def bake_out(self, sheet):
        """The game's copy (bake.py): the sheet as DDS with mips, the warp grids as a flat binary, and the tables the
        map screen and "where are we" need, in world metres: landmarks, road links with their days, the settlements this
        sheet draws, the names as this scribe spelled them."""
        import bake
        a = self.a
        meta = self.L.to_json()
        links = []
        for lk in self.links:
            pts = resample(np.asarray(lk['world'], np.float64), 250.0) if len(lk['world']) > 1 else np.asarray(lk['world'])
            links.append(dict(a=lk['a'], c=lk['c'], days=round(lk['m'] / DAY_M, 3), m=round(lk['m'], 1), main=bool(lk.get('main', False)),
                              world=[[round(float(x), 1), round(float(y), 1)] for x, y in pts],
                              cross=[[round(c[0], 1), round(c[1], 1), bool(c[2])] for c in lk.get('cross', [])]))
        extra = dict(crude=self.crude, scene=a.scene, map_scale=self.w.map_scale, map_origin=[self.w.ox, self.w.oy], day_march_m=DAY_M,
                     landmarks=[dict(kind=o['kind'], name=o['name'], x=round(float(o['x']), 1), y=round(float(o['y']), 1)) for o in self.lms],
                     links=links, drawn=list(getattr(self, 'shown_ids', [])),
                     names_as_written={k: v for k, v in self.spelled.items() if v != self.sett[k]['name'].replace(' Castle', '')},
                     warp_stats=self.warp.stats or {})
        bake.bake(a.bake_out, 'traveller' if self.crude else 'traveller_fine', sheet, meta, size=a.bake_size, warp=self.warp, extra=extra)


def read_distance_cache(path):
    """NavalDLC settlements_distance_cache_<Default|Naval>.bin (NavigationCache.Serialize): pair distances in campaign
    map units and the neighbour list (ROADS_DESIGN.md 2.1)."""
    b = open(path, 'rb').read()

    def rstr(o):
        n = sh = 0
        while True:
            c = b[o]
            o += 1
            n |= (c & 0x7f) << sh
            sh += 7
            if c < 0x80:
                break
        return b[o:o + n].decode('utf-8'), o + n
    o = 8
    n = struct.unpack_from('<i', b, o)[0]
    o += 4
    dist = {}
    for _ in range(n):
        a, o = rstr(o)
        pa = b[o]
        o += 1
        m = struct.unpack_from('<i', b, o)[0]
        o += 4
        for _ in range(m):
            c, o = rstr(o)
            pc = b[o]
            o += 1
            d = struct.unpack_from('<f', b, o)[0]
            o += 4
            dist[(a, pa, c, pc)] = d
    k = struct.unpack_from('<i', b, o)[0]
    o += 4
    nb = []
    for _ in range(k):
        a, o = rstr(o)
        c, o = rstr(o)
        nb.append((a, c))
    return dist, nb
