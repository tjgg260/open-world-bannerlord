#!/usr/bin/env python3
"""Medieval / portolan-style map of the open world (prototype of the in-game map texture; design: ../MAP_UI_DESIGN.md).

Inputs (all read-only, from the game folder):
  Modules/CalradiaWorldEngine/world_meta_<cells>.txt + <cells>/h_<cx>_<cy>.bin   world heights (33x33 f32 per 128 m cell)
  Modules/CalradiaWorldEngine/native_scene_map_<scene>.txt                       map -> scene transform (scale, origin)
  Modules/CalradiaWorldEngine/native_settlements_<scene>.tsv                     placed settlement centres in the scene
  Modules/CalradiaWorldEngine/native_roads_<scene>.tsv                           road polylines (scene metres)
  Modules/NavalDLC/ModuleData/settlements.xml, clans.xml, kingdoms.xml           names, types, owners, ports, hideouts
  Modules/SandBox/ModuleData/spclans.xml, spkingdoms.xml                         the base game's clans and kingdoms
  Modules/NavalDLC/SceneObj/Main_map/navmesh.bin                                 campaign terrain types (rivers, mountains)
  Modules/NavalDLC/SceneObj/Main_map/flora.bin                                   campaign map trees (forests)

Outputs (in --out, default: this folder):
  calradia_map_prototype.png       the full map with sample dynamic layers (player, hideout, quest pin, waypoint)
  calradia_map_prototype_fog.png   the same map under fog of war, explored only around a sample travel path
  calradia_map_prototype.json      the world <-> image transform (what the in-game screen needs)
  --bake writes calradia_map_base.png instead: no dynamic layers, no fog (the texture the game ships); with
  --no-labels / --no-settlements / --no-territories the layers that change in play are left to the UI, and
  --tiles N cuts the map square into N x N zoom tiles (calradia_map_tile_<i>_<j>.png, --tile-size px each).

Example (the builder step): python render_map.py --bake --no-labels --no-settlements --no-territories --tiles 4
  --out <module>/GUI/MapTextures
The shipped hybrid world (release 0.1.1): --data CalradiaWorldEngineHyMap --scene cwe_naval_hyw --cells cells_naval_full
  --bake --bake-out <a folder of its own>, once per style; tools/package/stage_alpha.py --map-bake <that folder> ships it.
  (Modules/CalradiaWorldEngine below stands for the --data module.)

Styles: --style precise (this file, the default), --style traveller (traveller.py: a crude period itinerary map with
no player marker, topology right and geometry wrong; writes calradia_travellers_map*.png/jpg/json) or --style
traveller_fine (the same sheet with only about 2 % distortion; writes calradia_travellers_map_fine*). MAP_UI_DESIGN.md 9.

Coordinates: scene/world metres (x east, y north, origin at the south-west corner of the cell grid) map to image pixels
by px = map_x0 + x / world * map_size, py = map_y0 + (1 - y / world) * map_size (north up). Campaign map units map to
scene metres by scene = map * scale - origin (native_scene_map_<scene>.txt, the same as LivingWorld.MapToScene).

Pure numpy + Pillow; the heights (165k cell files) are cached in the temp folder after the first run.
"""
import argparse
import heapq
import json
import math
import os
import re
import struct
import sys
import tempfile
import time
import xml.etree.ElementTree as ET

import numpy as np
from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
DEFAULT_GAME = r'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord'
SS = 2                     # vector overlays are drawn at SS x and downsampled (anti-aliasing)
LEAGUE_M = 4828.0          # one (English) league: three miles

INK = (52, 36, 22)
INK_SOFT = (92, 66, 42)
PARCH = (228, 210, 168)
PARCH_LIGHT = (242, 230, 200)
SEA_WASH = (138, 168, 156)
RIVER_WASH = (120, 156, 150)
ROAD_INK = (128, 58, 36)
RED = (168, 38, 30)
GOLD = (214, 172, 64)

# Muted heraldic colours per kingdom (after the banners in kingdoms.xml, pulled towards the parchment).
KINGDOM_COLOURS = {
    'empire': (118, 62, 132), 'empire_w': (146, 52, 78), 'empire_s': (82, 66, 146), 'sturgia': (52, 86, 146),
    'aserai': (190, 132, 40), 'vlandia': (168, 46, 36), 'battania': (58, 112, 48), 'khuzait': (46, 138, 126),
    'nord': (84, 106, 128),
}
NEUTRAL = (120, 110, 96)

TT_MOUNTAIN, TT_RIVER = 7, 11   # campaign navmesh terrain types (tools/world/native_ground.py TERRAIN)


# ---------------------------------------------------------------------------------------------------------------------
# Raster helpers

def fimg(a):
    """A float32 Pillow image (fromarray misreads float64 data as 'F')."""
    return Image.fromarray(np.ascontiguousarray(a, dtype=np.float32), 'F')


def box_blur(a, r):
    r = int(r)
    if r < 1:
        return a.astype(np.float32)
    out = a.astype(np.float32)
    for axis in (0, 1):
        pad = [(0, 0), (0, 0)]
        pad[axis] = (r + 1, r)
        c = np.cumsum(np.pad(out, pad, mode='edge'), axis=axis, dtype=np.float64)
        n = out.shape[axis]
        out = ((np.take(c, np.arange(2 * r + 1, 2 * r + 1 + n), axis=axis) - np.take(c, np.arange(n), axis=axis))
               / (2 * r + 1)).astype(np.float32)
    return out


def gblur(a, sigma):
    """Gaussian blur approximated by three box blurs; large sigmas run at a reduced resolution."""
    if sigma <= 0.3:
        return a.astype(np.float32)
    if sigma > 12:
        f = int(sigma // 6)
        h, w = a.shape
        small = np.asarray(fimg(a.astype(np.float32)).resize((max(2, w // f), max(2, h // f)), Image.BILINEAR))
        small = gblur(small, sigma / f)
        return np.asarray(fimg(small).resize((w, h), Image.BILINEAR)).astype(np.float32)
    r = max(1, int(round((math.sqrt(4 * sigma * sigma + 1) - 1) / 2)))
    out = a
    for _ in range(3):
        out = box_blur(out, r)
    return out


def noise(shape, cells, seed, octaves=4, persistence=0.5):
    """Value noise in [0, 1] (bicubic-upsampled random grids)."""
    rng = np.random.default_rng(seed)
    h, w = shape
    out = np.zeros(shape, np.float32)
    amp, tot = 1.0, 0.0
    for o in range(octaves):
        n = max(2, int(cells * 2 ** o))
        g = rng.random((n, n)).astype(np.float32)
        out += amp * np.asarray(fimg(g).resize((w, h), Image.BICUBIC))
        tot += amp
        amp *= persistence
    out /= tot
    lo, hi = np.percentile(out[::7, ::7], [1, 99])
    return np.clip((out - lo) / max(hi - lo, 1e-6), 0, 1).astype(np.float32)


def smoothstep(e0, e1, x):
    t = np.clip((x - e0) / (e1 - e0), 0, 1)
    return t * t * (3 - 2 * t)


def lerp(a, b, t):
    return a + (b - a) * t


def iso_line(field, level, half_width, grad=None):
    """Anti-aliased line along field == level, half_width in pixels."""
    if grad is None:
        gy, gx = np.gradient(field)
        grad = np.hypot(gx, gy)
    d = np.abs(field - level) / np.maximum(grad, 1e-4)
    return np.clip(half_width + 0.5 - d, 0, 1)


def norm_ppf_lut():
    """Inverse of the standard normal CDF by table (no scipy)."""
    xs = np.linspace(-6, 6, 4001)
    cdf = np.array([0.5 * (1 + math.erf(x / math.sqrt(2))) for x in xs])
    return cdf, xs


def maxfilter(m, r):
    out = m.copy()
    for dy in range(-r, r + 1):
        for dx in range(-r, r + 1):
            if dx * dx + dy * dy <= r * r and (dx or dy):
                out = np.maximum(out, np.roll(np.roll(m, dy, 0), dx, 1))
    return out


# ---------------------------------------------------------------------------------------------------------------------
# Fonts

FONT_DIR = os.path.join(os.environ.get('WINDIR', r'C:\Windows'), 'Fonts')
FONT_CHOICES = {
    'black': ['OLDENGL.TTF', 'GOTHICB.TTF', 'CENTAUR.TTF', 'GARABD.TTF', 'palab.ttf', 'georgiab.ttf', 'timesbd.ttf'],
    'serif': ['GARA.TTF', 'CENTAUR.TTF', 'BASKVILL.TTF', 'pala.ttf', 'BOOKOS.TTF', 'georgia.ttf', 'times.ttf'],
    'italic': ['GARAIT.TTF', 'palai.ttf', 'BOOKOSI.TTF', 'georgiai.ttf', 'timesi.ttf'],
    'bold': ['GARABD.TTF', 'palab.ttf', 'BOOKOSB.TTF', 'georgiab.ttf', 'timesbd.ttf'],
    'symbol': ['seguisym.ttf'],
}
_font_cache = {}


def font(kind, size):
    key = (kind, int(size))
    if key not in _font_cache:
        f = None
        for name in FONT_CHOICES[kind]:
            p = os.path.join(FONT_DIR, name)
            if os.path.exists(p):
                try:
                    f = ImageFont.truetype(p, int(size))
                    break
                except OSError:
                    pass
        if f is None:
            try:
                f = ImageFont.truetype('DejaVuSerif.ttf', int(size))
            except OSError:
                f = ImageFont.load_default()
        _font_cache[key] = f
    return _font_cache[key]


def has_font(kind):
    return any(os.path.exists(os.path.join(FONT_DIR, n)) for n in FONT_CHOICES[kind][:1])


# ---------------------------------------------------------------------------------------------------------------------
# Data

def read_kv(path):
    return dict(l.strip().split('=', 1) for l in open(path, encoding='utf-8') if '=' in l)


def clean_name(s):
    return re.sub(r'\{=[^}]*\}', '', s or '').strip()


class World:
    def __init__(self, a):
        self.game = a.game
        self.modules = os.path.join(a.game, 'Modules')
        self.M = os.path.join(self.modules, a.data)
        self.scene = a.scene
        meta = read_kv(os.path.join(self.M, f'world_meta_{a.cells}.txt'))
        self.cell = float(meta['cell'])
        self.res = int(meta['res'])
        self.ncx, self.ncy = (int(v) for v in meta['cells'].split(','))
        self.sea = float(meta.get('water', 2.5)) * float(meta.get('vscale', 8)) - float(meta.get('base', 0))
        self.world = self.ncx * self.cell
        sm = read_kv(os.path.join(self.M, f'native_scene_map_{a.scene}.txt'))
        self.map_scale = float(sm.get('scale', 50))
        self.ox, self.oy = float(sm.get('cx0', 0)), float(sm.get('cy0', 0))
        self.cells_dir = os.path.join(self.M, a.cells)
        self.stride = a.stride

    def map_to_scene(self, mx, my):
        return mx * self.map_scale - self.ox, my * self.map_scale - self.oy

    # -- heights ------------------------------------------------------------------------------------------------------
    def heights(self):
        meta_p = os.path.join(self.M, f'world_meta_{os.path.basename(self.cells_dir)}.txt')
        probe = os.path.join(self.cells_dir, f'h_{self.ncx // 2}_{self.ncy // 2}.bin')
        stamp = f'{int(os.path.getmtime(meta_p))}_{int(os.path.getmtime(probe))}'
        cp = os.path.join(tempfile.gettempdir(), f'cwe_map_heights_{self.scene}_s{self.stride}_{stamp}.npy')
        if os.path.exists(cp):
            return np.load(cp).astype(np.float32)
        t = time.time()
        k = self.res // self.stride
        H = np.zeros((self.ncy * k, self.ncx * k), np.float32)
        n = self.res + 1
        for cy in range(self.ncy):
            for cx in range(self.ncx):
                p = os.path.join(self.cells_dir, f'h_{cx}_{cy}.bin')
                if os.path.exists(p):
                    a = np.fromfile(p, '<f4').reshape(n, n)
                    H[cy * k:(cy + 1) * k, cx * k:(cx + 1) * k] = a[0:self.res:self.stride, 0:self.res:self.stride]
                else:
                    H[cy * k:(cy + 1) * k, cx * k:(cx + 1) * k] = self.sea - 50
        np.save(cp, H.astype(np.float16))
        print(f'heights: {H.shape} from {self.ncx * self.ncy} cells in {time.time() - t:.0f} s (cached {cp})')
        return H

    # -- settlements ----------------------------------------------------------------------------------------------------
    def settlements(self):
        placed, ports = {}, {}
        p = os.path.join(self.M, f'native_settlements_{self.scene}.tsv')
        if os.path.exists(p):
            for l in open(p, encoding='utf-8'):
                f = l.rstrip('\n').split('\t')
                if len(f) >= 8 and f[1] == 'port':
                    ports[f[0][:-5] if f[0].endswith('_port') else f[0]] = (float(f[2]), float(f[3]))
                elif len(f) >= 8:
                    placed[f[0]] = (float(f[2]), float(f[3]), float(f[6]), float(f[7]))
        clan_kingdom = {}
        for rel in (r'SandBox\ModuleData\spclans.xml', r'NavalDLC\ModuleData\clans.xml'):
            fp = os.path.join(self.modules, rel)
            if os.path.exists(fp):
                for c in ET.parse(fp).getroot():
                    sf = c.get('super_faction') or ''
                    if c.get('id'):
                        clan_kingdom[c.get('id')] = sf.split('.', 1)[1] if '.' in sf else None
        self.kingdom_names = {}
        for rel in (r'SandBox\ModuleData\spkingdoms.xml', r'NavalDLC\ModuleData\kingdoms.xml'):
            fp = os.path.join(self.modules, rel)
            if os.path.exists(fp):
                for k in ET.parse(fp).getroot():
                    if k.get('id'):
                        self.kingdom_names[k.get('id')] = clean_name(k.get('name'))
        root = ET.parse(os.path.join(self.modules, r'NavalDLC\ModuleData\settlements.xml')).getroot()
        out, hideouts = {}, []
        for s in root:
            sid = s.get('id')
            comp = s.find('Components')
            tags = [c for c in comp] if comp is not None else []
            if not tags or s.get('posX') is None:
                continue
            c0 = tags[0]
            if c0.tag == 'Town':
                kind = 'castle' if c0.get('is_castle') == 'true' else 'town'
            elif c0.tag == 'Village':
                kind = 'village'
            elif c0.tag == 'Hideout':
                kind = 'hideout'
            else:
                continue
            mx, my = float(s.get('posX')), float(s.get('posY'))
            x, y = self.map_to_scene(mx, my)
            r, outer = 120.0, 250.0
            if sid in placed:
                x, y, r, outer = placed[sid]
            owner = (s.get('owner') or '').split('.', 1)[-1]
            d = dict(id=sid, name=clean_name(s.get('name')), kind=kind, x=x, y=y, r=r, culture=(s.get('culture') or '').split('.')[-1],
                     owner=owner, kingdom=clan_kingdom.get(owner), bound=(c0.get('bound') or '').split('.', 1)[-1] or None, outer=outer)
            # a port: the scene's own port piece (native_settlements tsv); without a tsv, the XML port position of towns
            if sid in ports:
                d['port'] = ports[sid]
            elif s.get('port_posX') and kind == 'town' and not placed:
                d['port'] = self.map_to_scene(float(s.get('port_posX')), float(s.get('port_posY')))
            if kind == 'hideout':
                hideouts.append(d)
            else:
                out[sid] = d
        for d in out.values():
            if d['kind'] == 'village' and d['bound'] in out:
                d['kingdom'] = out[d['bound']]['kingdom']
        return out, hideouts

    # -- roads ------------------------------------------------------------------------------------------------------------
    def roads(self):
        p = os.path.join(self.M, f'native_roads_{self.scene}.tsv')
        if not os.path.exists(p):
            return []
        lines = []
        for l in open(p, encoding='utf-8'):
            pts = [tuple(map(float, q.split(','))) for q in l.split()]
            if len(pts) >= 2:
                lines.append(np.array(pts, np.float64))
        return lines

    # -- campaign terrain types (rivers, mountains) -----------------------------------------------------------------------
    def campaign_faces(self):
        sys.path.insert(0, os.path.join(HERE, '..', '..', 'navmesh'))
        try:
            import nmg
            import rnm
        except ImportError:
            print('campaign terrain: tools/navmesh not importable, no rivers or mountain faces')
            return {}
        p = os.path.join(self.modules, 'NavalDLC', 'SceneObj', 'Main_map', 'navmesh.bin')
        if not os.path.exists(p):
            return {}
        nm = nmg.read(rnm.read(p), prefixed=False)
        faces = {}
        for f in nm.faces:
            t = int(f['ints'][2]) & 255
            pts = [self.map_to_scene(nm.vertices[v][0], nm.vertices[v][1]) for v in f['verts']]
            if len(pts) >= 3:
                faces.setdefault(t, []).append(pts)
        return faces

    # -- campaign map trees -----------------------------------------------------------------------------------------------
    def trees(self):
        p = os.path.join(self.modules, 'NavalDLC', 'SceneObj', 'Main_map', 'flora.bin')
        if not os.path.exists(p):
            return {}
        b = open(p, 'rb').read()
        cnt = struct.unpack_from('<I', b, 8)[0]
        o = 12
        pos = {'conifer': [], 'broadleaf': [], 'acacia': []}
        for _ in range(cnt):
            ln = struct.unpack_from('<I', b, o)[0]
            name = b[o + 4:o + 4 + ln].decode('utf-8', 'replace')
            o += 4 + ln + 4
            f = struct.unpack_from('<20f', b, o)
            o += 80
            kind = 'conifer' if ('spruce' in name or 'pine' in name or 'fir' in name) else ('acacia' if 'acacia' in name else 'broadleaf')
            pos[kind].append(self.map_to_scene(f[12], f[13]))
        return {k: np.array(v, np.float64).reshape(-1, 2) for k, v in pos.items()}


# ---------------------------------------------------------------------------------------------------------------------
# Layout

class Layout:
    """Canvas geometry and the world <-> image transform."""

    def __init__(self, world, size, border):
        self.world = world
        self.W = self.H = size
        self.B = border
        self.MS = size - 2 * border            # map square in pixels
        self.mpp = world / self.MS             # metres per pixel

    def w2p(self, x, y):
        return self.B + x / self.world * self.MS, self.B + (1 - y / self.world) * self.MS

    def w2m(self, x, y):
        """World -> map-raster pixel (inside the map square)."""
        return x / self.world * self.MS, (1 - y / self.world) * self.MS

    def to_json(self):
        return dict(world_size_m=self.world, image_size=[self.W, self.H], map_rect=[self.B, self.B, self.MS, self.MS],
                    metres_per_pixel=self.mpp, north_up=True,
                    formula='px = map_rect.x + x / world_size_m * map_rect.w ; py = map_rect.y + (1 - y / world_size_m) * map_rect.h')


class Occupancy:
    """Rectangles already used (labels, icons, decorations): a coarse spatial hash for collision tests."""

    def __init__(self, cell=64):
        self.cell = cell
        self.grid = {}

    def _keys(self, r):
        c = self.cell
        for gy in range(int(r[1] // c), int(r[3] // c) + 1):
            for gx in range(int(r[0] // c), int(r[2] // c) + 1):
                yield gx, gy

    def hits(self, r):
        n = 0
        seen = set()
        for k in self._keys(r):
            for q in self.grid.get(k, ()):
                if id(q) in seen:
                    continue
                seen.add(id(q))
                if q[0] < r[2] and r[0] < q[2] and q[1] < r[3] and r[1] < q[3]:
                    n += 1
        return n

    def area(self, r):
        a = 0.0
        seen = set()
        for k in self._keys(r):
            for q in self.grid.get(k, ()):
                if id(q) in seen:
                    continue
                seen.add(id(q))
                w = min(q[2], r[2]) - max(q[0], r[0])
                h = min(q[3], r[3]) - max(q[1], r[1])
                if w > 0 and h > 0:
                    a += w * h
        return a

    def add(self, r):
        r = tuple(r)
        for k in self._keys(r):
            self.grid.setdefault(k, []).append(r)


# ---------------------------------------------------------------------------------------------------------------------
# Glyphs (drawn on an SS x overlay; coordinates passed in 1x canvas pixels)

def P(*xy):
    return [(v * SS) for v in xy] if len(xy) > 1 else xy[0] * SS


def poly(d, pts, fill=None, outline=None, width=1.0):
    q = [(x * SS, y * SS) for x, y in pts]
    if fill is not None:
        d.polygon(q, fill=fill)
    if outline is not None:
        d.line(q + [q[0]], fill=outline, width=max(1, int(round(width * SS))), joint='curve')


def line(d, pts, fill, width=1.0):
    d.line([(x * SS, y * SS) for x, y in pts], fill=fill, width=max(1, int(round(width * SS))), joint='curve')


def ellipse(d, cx, cy, rx, ry, fill=None, outline=None, width=1.0):
    d.ellipse([(cx - rx) * SS, (cy - ry) * SS, (cx + rx) * SS, (cy + ry) * SS], fill=fill, outline=outline,
              width=max(1, int(round(width * SS))) if outline else 0)


def draw_mountain(d, x, y, size, rng, snow=False):
    w = size
    h = size * rng.uniform(0.72, 0.95)
    ax = x + rng.uniform(-0.14, 0.14) * w
    left, right, apex = (x - w / 2, y), (x + w / 2, y), (ax, y - h)
    mid = (ax + w * rng.uniform(0.04, 0.16), y)
    poly(d, [left, apex, mid], fill=PARCH_LIGHT + (255,))
    poly(d, [apex, right, mid], fill=(196, 168, 122, 255))
    # hachures on the shaded face
    n = max(3, int(w / 3.2))
    for k in range(1, n):
        t = k / n
        px, py = apex[0] + (right[0] - apex[0]) * t, apex[1] + (right[1] - apex[1]) * t
        qx, qy = mid[0] + (right[0] - mid[0]) * t * 0.85, y - 0.6
        line(d, [(px, py + 0.8), (px + (qx - px) * 0.75, py + (qy - py) * 0.75)], INK_SOFT + (210,), 0.55)
    if snow:
        sl = 0.28
        poly(d, [(apex[0] + (left[0] - apex[0]) * sl, apex[1] + (left[1] - apex[1]) * sl), apex,
                 (apex[0] + (right[0] - apex[0]) * sl, apex[1] + (right[1] - apex[1]) * sl),
                 (apex[0] + w * 0.04, apex[1] + h * 0.2)], fill=(250, 246, 236, 255))
    line(d, [left, (left[0] + (apex[0] - left[0]) * 0.55 + rng.uniform(-1, 1), left[1] + (apex[1] - left[1]) * 0.55), apex, right],
         INK + (255,), 1.05)
    line(d, [apex, (apex[0] + (mid[0] - apex[0]) * 0.55, apex[1] + (mid[1] - apex[1]) * 0.55)], INK + (200,), 0.7)


def draw_hill(d, x, y, size, rng):
    w, h = size, size * 0.42
    pts = [(x - w / 2 + w * t, y - h * math.sin(math.pi * t) ** 0.8) for t in np.linspace(0, 1, 9)]
    poly(d, pts + [(x + w / 2, y), (x - w / 2, y)], fill=(236, 220, 186, 255))
    line(d, pts, INK + (235,), 0.95)
    for k in (0.55, 0.7, 0.85):
        px = x - w / 2 + w * k
        py = y - h * math.sin(math.pi * k) ** 0.8
        line(d, [(px, py + 1), (px - 1, y - 0.5)], INK_SOFT + (170,), 0.5)


def draw_tree(d, x, y, size, kind, rng):
    green = (104 + rng.integers(-8, 8), 122 + rng.integers(-8, 8), 72 + rng.integers(-6, 6), 255)
    dark = (70, 86, 48, 255)
    if kind == 'conifer':
        w, h = size * 0.62, size * 1.15
        line(d, [(x, y), (x, y - h * 0.25)], INK + (230,), 0.8)
        pts = [(x, y - h), (x + w / 2, y - h * 0.2), (x - w / 2, y - h * 0.2)]
        poly(d, pts, fill=green)
        poly(d, [(x, y - h), (x + w / 2, y - h * 0.2), (x + w * 0.05, y - h * 0.2)], fill=dark)
        poly(d, pts, outline=INK + (240,), width=0.7)
    elif kind == 'acacia':
        line(d, [(x, y), (x, y - size * 0.6)], INK + (230,), 0.8)
        ellipse(d, x, y - size * 0.7, size * 0.6, size * 0.22, fill=(150, 140, 80, 255), outline=INK + (240,), width=0.7)
    else:
        r = size * 0.42
        line(d, [(x, y), (x, y - size * 0.45)], INK + (230,), 0.85)
        ellipse(d, x, y - size * 0.45 - r * 0.9, r, r * 0.95, fill=green, outline=INK + (240,), width=0.7)
        ellipse(d, x + r * 0.35, y - size * 0.45 - r * 0.7, r * 0.45, r * 0.5, fill=dark)


def crenel_top(x0, x1, y, n, mh):
    """Polyline along the top of a wall from x0 to x1 at y with n merlons of height mh."""
    pts = []
    step = (x1 - x0) / (2 * n - 1)
    for i in range(2 * n - 1):
        xa, xb = x0 + i * step, x0 + (i + 1) * step
        yy = y - mh if i % 2 == 0 else y
        pts += [(xa, yy), (xb, yy)]
    return pts


def draw_town(d, x, y, tint, s=1.0):
    """Walled city: a crenellated curtain wall with gate before three towers with tinted roofs."""
    W, Hw = 34 * s, 11 * s
    base = y + 9 * s
    top = base - Hw
    roof = tint + (255,)
    for tx, tw, th in ((x - 10 * s, 7 * s, 21 * s), (x + 10 * s, 7 * s, 19 * s), (x + 0.5 * s, 8.5 * s, 28 * s)):
        poly(d, [(tx - tw / 2, top + 1), (tx - tw / 2, base - th), (tx + tw / 2, base - th), (tx + tw / 2, top + 1)],
             fill=PARCH_LIGHT + (255,), outline=INK + (255,), width=1.0)
        poly(d, [(tx - tw / 2 - 1.5 * s, base - th), (tx, base - th - tw * 1.25), (tx + tw / 2 + 1.5 * s, base - th)],
             fill=roof, outline=INK + (255,), width=1.0)
        ellipse(d, tx, base - th + 4 * s, 1.0 * s, 1.6 * s, fill=INK + (255,))
    line(d, [(x + 0.5 * s, base - 28 * s - 8.5 * s * 1.25), (x + 0.5 * s, base - 28 * s - 8.5 * s * 1.25 - 5 * s)], INK + (255,), 0.9)
    poly(d, [(x + 0.5 * s, base - 28 * s - 10.6 * s - 5 * s), (x + 6 * s, base - 28 * s - 10.6 * s - 3.5 * s),
             (x + 0.5 * s, base - 28 * s - 10.6 * s - 2 * s)], fill=roof, outline=INK + (255,), width=0.6)
    cr = crenel_top(x - W / 2, x + W / 2, top, 6, 3 * s)
    poly(d, [(x - W / 2, base)] + cr + [(x + W / 2, base)], fill=(232, 216, 180, 255), outline=INK + (255,), width=1.15)
    # gate
    gw, gh = 6 * s, 7 * s
    pts = [(x - gw / 2, base)] + [(x + gw / 2 * math.cos(a), base - gh + gw / 2 - gw / 2 * math.sin(a))
                                  for a in np.linspace(math.pi, 0, 9)] + [(x + gw / 2, base)]
    poly(d, pts, fill=INK + (255,))
    # masonry lines
    for k in (0.33, 0.66):
        line(d, [(x - W / 2 + 1, top + Hw * k), (x - gw / 2 - 1, top + Hw * k)], INK_SOFT + (150,), 0.5)
        line(d, [(x + gw / 2 + 1, top + Hw * k), (x + W / 2 - 1, top + Hw * k)], INK_SOFT + (150,), 0.5)
    return (x - W / 2 - 2, base - 40 * s, x + W / 2 + 2, base + 2)


def draw_castle(d, x, y, tint, s=1.0):
    """A keep: crenellated tower on a mound, a tinted pennant."""
    w, h = 10 * s, 17 * s
    base = y + 7 * s
    pts = [(x - w * 1.25, base + 1), (x - w * 0.6, base - 2 * s), (x + w * 0.6, base - 2 * s), (x + w * 1.25, base + 1)]
    poly(d, pts, fill=(214, 196, 150, 255), outline=INK + (230,), width=0.8)
    top = base - 2 * s - h
    cr = crenel_top(x - w / 2 - 1.2 * s, x + w / 2 + 1.2 * s, top, 3, 3 * s)
    poly(d, [(x - w / 2, base - 2 * s), (x - w / 2, top + 3 * s), (x - w / 2 - 1.2 * s, top + 1.5 * s)] + cr +
         [(x + w / 2 + 1.2 * s, top + 1.5 * s), (x + w / 2, top + 3 * s), (x + w / 2, base - 2 * s)],
         fill=PARCH_LIGHT + (255,), outline=INK + (255,), width=1.0)
    ellipse(d, x, top + 8 * s, 1.0 * s, 2.0 * s, fill=INK + (255,))
    poly(d, [(x - 2.2 * s, base - 2 * s), (x - 2.2 * s, base - 6 * s), (x + 2.2 * s, base - 6 * s), (x + 2.2 * s, base - 2 * s)], fill=INK + (255,))
    pole_top = top - 3 * s - 9 * s
    line(d, [(x, top - 3 * s), (x, pole_top)], INK + (255,), 0.8)
    poly(d, [(x, pole_top), (x + 9 * s, pole_top + 2.2 * s), (x, pole_top + 4.4 * s)], fill=tint + (255,), outline=INK + (255,), width=0.6)
    return (x - w * 1.25 - 1, pole_top - 1, x + w * 1.25 + 1, base + 2)


def draw_village(d, x, y, tint, s=1.0):
    """Two small huts with tinted roofs."""
    boxes = []
    for hx, hy, hs in ((x - 3.2 * s, y + 1.5 * s, 1.0), (x + 3.6 * s, y + 2.5 * s, 0.8)):
        w, h = 6.4 * s * hs, 4.2 * s * hs
        poly(d, [(hx - w / 2, hy + h / 2), (hx - w / 2, hy - h / 2), (hx + w / 2, hy - h / 2), (hx + w / 2, hy + h / 2)],
             fill=PARCH_LIGHT + (255,), outline=INK + (255,), width=0.75)
        poly(d, [(hx - w / 2 - 1.2 * s, hy - h / 2), (hx, hy - h / 2 - 4.2 * s * hs), (hx + w / 2 + 1.2 * s, hy - h / 2)],
             fill=tint + (255,), outline=INK + (255,), width=0.75)
        boxes.append((hx - w / 2 - 1.5, hy - h / 2 - 4.5 * s * hs, hx + w / 2 + 1.5, hy + h / 2 + 1))
    return (min(b[0] for b in boxes), min(b[1] for b in boxes), max(b[2] for b in boxes), max(b[3] for b in boxes))


def draw_anchor(d, x, y, s=1.0, col=INK):
    c = col + (255,)
    line(d, [(x, y - 7 * s), (x, y + 6 * s)], c, 1.2)
    ellipse(d, x, y - 8.3 * s, 1.6 * s, 1.6 * s, outline=c, width=0.9)
    line(d, [(x - 3.5 * s, y - 4 * s), (x + 3.5 * s, y - 4 * s)], c, 1.0)
    arc = [(x + 6 * s * math.cos(a), y + 6 * s * math.sin(a) - 1.5 * s) for a in np.linspace(0.15 * math.pi, 0.85 * math.pi, 9)]
    line(d, arc, c, 1.1)
    for ex, sgn in ((arc[0][0], 1), (arc[-1][0], -1)):
        ey = arc[0][1] if sgn == 1 else arc[-1][1]
        poly(d, [(ex, ey - 2.2 * s), (ex + sgn * 1.8 * s, ey + 0.4 * s), (ex - sgn * 0.6 * s, ey + 0.6 * s)], fill=c)
    return (x - 7 * s, y - 11 * s, x + 7 * s, y + 7 * s)


def draw_skull(d, x, y, s=1.0):
    bone, c = (240, 232, 210, 255), INK + (255,)
    for a in (1, -1):
        line(d, [(x - 9 * s, y + a * 7 * s), (x + 9 * s, y - a * 7 * s)], c, 3.2 * s)
        line(d, [(x - 9 * s, y + a * 7 * s), (x + 9 * s, y - a * 7 * s)], bone, 1.8 * s)
        for ex, ey in ((x - 9 * s, y + a * 7 * s), (x + 9 * s, y - a * 7 * s)):
            ellipse(d, ex, ey, 1.9 * s, 1.9 * s, fill=bone, outline=c, width=0.7)
    ellipse(d, x, y - 2 * s, 7 * s, 6.5 * s, fill=bone, outline=c, width=1.0)
    poly(d, [(x - 4 * s, y + 2.5 * s), (x - 4 * s, y + 7 * s), (x + 4 * s, y + 7 * s), (x + 4 * s, y + 2.5 * s)], fill=bone, outline=c, width=0.9)
    ellipse(d, x - 2.6 * s, y - 1.5 * s, 1.9 * s, 2.1 * s, fill=c)
    ellipse(d, x + 2.6 * s, y - 1.5 * s, 1.9 * s, 2.1 * s, fill=c)
    poly(d, [(x, y + 1 * s), (x - 1 * s, y + 3 * s), (x + 1 * s, y + 3 * s)], fill=c)
    for k in (-2, 0, 2):
        line(d, [(x + k * s, y + 5 * s), (x + k * s, y + 7 * s)], c, 0.5)
    return (x - 11 * s, y - 10 * s, x + 11 * s, y + 10 * s)


def draw_pin(d, x, y, s=1.0, col=RED):
    """Quest pin: a wax-red pin head on a needle; the point is at (x, y)."""
    line(d, [(x, y), (x + 3 * s, y - 13 * s)], INK + (255,), 1.2)
    hx, hy = x + 4 * s, y - 18 * s
    ellipse(d, hx + 1.2 * s, hy + 1.5 * s, 7 * s, 7 * s, fill=(30, 20, 10, 90))
    ellipse(d, hx, hy, 7 * s, 7 * s, fill=col + (255,), outline=INK + (255,), width=1.0)
    ellipse(d, hx - 2.2 * s, hy - 2.4 * s, 2.0 * s, 1.6 * s, fill=(240, 170, 150, 255))
    return (x - 4 * s, hy - 8 * s, hx + 8 * s, y + 1)


def draw_flag(d, x, y, s=1.0, col=GOLD):
    """Custom waypoint: a small gold pennant on a staff, foot at (x, y)."""
    line(d, [(x, y), (x, y - 26 * s)], INK + (255,), 1.4)
    poly(d, [(x, y - 26 * s), (x + 15 * s, y - 21 * s), (x + 9 * s, y - 18 * s), (x + 15 * s, y - 14 * s), (x, y - 14 * s)],
         fill=col + (255,), outline=INK + (255,), width=0.9)
    ellipse(d, x, y, 4 * s, 1.6 * s, outline=INK + (255,), width=0.8)
    return (x - 5 * s, y - 28 * s, x + 16 * s, y + 3)


def draw_player(d, x, y, heading_deg, s=1.0):
    """Player: a red arrowhead with a gold rim, pointing along the heading (0 = north, clockwise)."""
    a = math.radians(heading_deg)
    fx, fy = math.sin(a), -math.cos(a)
    rx, ry = -fy, fx

    def T(u, v):
        return (x + fx * u + rx * v, y + fy * u + ry * v)
    ellipse(d, x, y, 24 * s, 24 * s, outline=RED + (150,), width=1.3)
    ellipse(d, x, y, 18 * s, 18 * s, fill=(255, 240, 200, 70))
    shape = [T(20 * s, 0), T(-12 * s, 12 * s), T(-5 * s, 0), T(-12 * s, -12 * s)]
    poly(d, [(px + 1.5, py + 2) for px, py in shape], fill=(20, 10, 5, 110))
    poly(d, shape, fill=RED + (255,), outline=INK + (255,), width=2.4)
    poly(d, shape, outline=GOLD + (255,), width=1.0)
    poly(d, [T(20 * s, 0), T(-5 * s, 0), T(-12 * s, -12 * s)], fill=(200, 70, 52, 255))
    return (x - 26 * s, y - 26 * s, x + 26 * s, y + 26 * s)


def text_size(f, s):
    b = f.getbbox(s)
    return b[2] - b[0], b[3] - b[1], b[0], b[1]


def draw_text(d, x, y, s, f, fill, halo=None, halo_w=0.0, tracking=0.0):
    """Text with its top-left at (x, y) in 1x pixels; f is a font at SS x size; tracking in em."""
    if tracking <= 0:
        kw = dict(fill=fill)
        if halo:
            kw.update(stroke_width=int(round(halo_w * SS)), stroke_fill=halo)
        bx = f.getbbox(s)
        d.text((x * SS - bx[0], y * SS - bx[1]), s, font=f, **kw)
        return
    cx = x * SS
    bx = f.getbbox(s)
    for ch in s:
        kw = dict(fill=fill)
        if halo:
            kw.update(stroke_width=int(round(halo_w * SS)), stroke_fill=halo)
        d.text((cx, y * SS - bx[1]), ch, font=f, **kw)
        cx += f.getlength(ch) + tracking * f.size


def tracked_width(f, s, tracking):
    return (sum(f.getlength(ch) for ch in s) + tracking * f.size * (len(s) - 1)) / SS


# ---------------------------------------------------------------------------------------------------------------------
# Renderer

class MapRenderer:
    def __init__(self, a):
        self.a = a
        self.w = World(a)
        self.L = Layout(self.w.world, a.size, a.border)
        self.rng = np.random.default_rng(a.seed)
        self.occ = Occupancy()
        self.log = []

    # -- data at map resolution ---------------------------------------------------------------------------------------
    def load(self):
        t = time.time()
        L, w = self.L, self.w
        H = w.heights()
        self.sett, self.hideouts = w.settlements()
        self.fix_pads(H)
        MS = L.MS
        Hm = np.asarray(fimg(H[::-1].astype(np.float32)).resize((MS, MS), Image.BILINEAR)).astype(np.float32)
        self.Hm = Hm
        self.land = Hm > w.sea
        self.road_lines = w.roads()
        self.faces = w.campaign_faces()
        self.tree_pts = w.trees()
        print(f'data: heights {H.shape}, {len(self.sett)} settlements, {len(self.hideouts)} hideouts, {len(self.road_lines)} roads, '
              f'{sum(len(v) for v in self.faces.values())} campaign faces, {sum(len(v) for v in self.tree_pts.values())} map trees '
              f'({time.time() - t:.0f} s)')

    def fix_pads(self, H):
        """Settlement scenes sit on their own terrain; the cell heights under them are pads or holes. Fill each with the
        median of the ring around it so the hill-shading shows the countryside, not the cut-out."""
        sp = self.w.cell / self.w.res * self.w.stride
        n = H.shape[0]
        for s in self.sett.values():
            r = max(s.get('outer', s['r']), 120.0) * 1.05
            cx, cy = s['x'] / sp, s['y'] / sp
            R = int(r * 1.5 / sp) + 2
            i0, i1 = max(0, int(cy) - R), min(n, int(cy) + R + 1)
            j0, j1 = max(0, int(cx) - R), min(n, int(cx) + R + 1)
            if i1 <= i0 or j1 <= j0:
                continue
            yy, xx = np.mgrid[i0:i1, j0:j1]
            dd = np.hypot(yy - cy, xx - cx) * sp
            ring = H[i0:i1, j0:j1][(dd > r) & (dd < r * 1.5)]
            if ring.size:
                inner = dd <= r
                blend = smoothstep(r, r * 0.8, dd)
                sub = H[i0:i1, j0:j1]
                sub[:] = np.where(dd <= r * 1.05, lerp(sub, np.median(ring), blend), sub)

    def raster_polys(self, polys, scale=1):
        """Anti-aliased coverage of world polygons on the map square (float32 0..1)."""
        MS = self.L.MS
        im = Image.new('L', (MS * scale, MS * scale), 0)
        dr = ImageDraw.Draw(im)
        for pts in polys:
            dr.polygon([tuple(v * scale for v in self.L.w2m(x, y)) for x, y in pts], fill=255)
        if scale > 1:
            im = im.resize((MS, MS), Image.BOX)
        return np.asarray(im, np.float32) / 255.0

    # -- the raster base -------------------------------------------------------------------------------------------------
    def parchment(self, seed):
        W, H = self.L.W, self.L.H
        n1 = noise((H, W), 5, seed, 6, 0.55)
        n2 = noise((H, W), 60, seed + 1, 2, 0.5)
        grain = gblur(np.random.default_rng(seed + 2).random((H, W)).astype(np.float32), 0.6)
        base = np.array(PARCH, np.float32)
        dark = np.array((176, 146, 98), np.float32)
        light = np.array((246, 234, 204), np.float32)
        img = lerp(base, light, np.clip(0.55 - n1, 0, 1)[..., None] * 0.9)
        img = lerp(img, dark, np.clip(n1 - 0.55, 0, 1)[..., None] * 0.9)
        img *= (0.97 + 0.06 * n2[..., None]) * (0.96 + 0.08 * grain[..., None])
        # fibres: long thin streaks
        fib = noise((H // 8, W), 3, seed + 3, 3, 0.5)
        fib = np.asarray(fimg(fib).resize((W, H), Image.BICUBIC))
        img *= (0.985 + 0.03 * fib[..., None])
        # stains: a few coffee rings and blots
        rng = np.random.default_rng(seed + 4)
        yy, xx = np.mgrid[0:H, 0:W].astype(np.float32)
        for _ in range(9):
            cx, cy = rng.uniform(0.05, 0.95) * W, rng.uniform(0.05, 0.95) * H
            r = rng.uniform(0.03, 0.11) * W
            stretch = rng.uniform(0.7, 1.3)
            pad = int(r * 1.4)
            y0, y1, x0, x1 = max(0, int(cy) - pad), min(H, int(cy) + pad), max(0, int(cx) - pad), min(W, int(cx) + pad)
            if y1 <= y0 or x1 <= x0:
                continue
            nn = n2[y0:y1, x0:x1]
            dd = np.hypot((xx[y0:y1, x0:x1] - cx) * stretch, (yy[y0:y1, x0:x1] - cy) / stretch) / r + (nn - 0.5) * 0.35
            ring = np.exp(-((dd - 1.0) / 0.035) ** 2) * 0.10
            blot = np.clip(1 - dd, 0, 1) ** 0.6 * rng.uniform(0.02, 0.06)
            img[y0:y1, x0:x1] *= (1 - (ring + blot)[..., None] * np.array([0.6, 0.85, 1.25], np.float32))
        # edges: darkened, slightly burnt, irregular
        ex = np.minimum(xx, W - 1 - xx) / W
        ey = np.minimum(yy, H - 1 - yy) / H
        e = np.minimum(ex, ey) + (n1 - 0.5) * 0.025
        vign = smoothstep(0.0, 0.09, e)
        corner = np.hypot(xx / W - 0.5, yy / H - 0.5) / 0.707
        img *= (0.62 + 0.38 * vign[..., None]) * (1 - 0.14 * corner[..., None] ** 2.5)
        img = lerp(img, img * np.array([0.9, 0.78, 0.6], np.float32), (1 - smoothstep(0.0, 0.025, e))[..., None] * 0.7)
        self.n1 = n1
        return np.clip(img, 0, 255)

    def base(self):
        L, w = self.L, self.w
        B, MS = L.B, L.MS
        t = time.time()
        par = self.parchment(self.a.seed)
        self.par = par
        img = par.copy()
        m = img[B:B + MS, B:B + MS]
        Hm = self.Hm
        sea = w.sea
        land = self.land.astype(np.float32)
        landf = gblur(land, 0.8)

        # hill-shading in sepia (NW light, vertical exaggeration)
        Hs = gblur(np.maximum(Hm, sea), 1.0)
        gy, gx = np.gradient(Hs, L.mpp)
        ex = self.a.relief
        nx, ny = -gx * ex, gy * ex          # image rows run south: flip y to world north
        nz = 1.0
        nl = np.sqrt(nx * nx + ny * ny + nz * nz)
        lx, ly, lz = -0.5, 0.5, 0.7071     # from the north-west, 45 degrees up
        shade = (nx * lx + ny * ly + nz * lz) / nl
        flat = lz
        dark = np.clip((flat - shade) * 2.2, 0, 1)
        lit = np.clip((shade - flat) * 2.4, 0, 1)
        yy, xx = np.mgrid[0:MS, 0:MS]
        engr = 0.72 + 0.28 * (0.5 + 0.5 * np.sin((xx + yy) * (2 * math.pi / 3.2))).astype(np.float32)
        elev = np.clip((Hm - sea) / 220.0, 0, 1)
        landcol = m * np.array([1.0, 0.975, 0.92], np.float32)
        landcol = lerp(landcol, landcol * np.array([0.93, 0.9, 0.82], np.float32), elev[..., None] * 0.6)
        landcol = lerp(landcol, np.array((112, 78, 44), np.float32), (dark * engr * 0.62)[..., None])
        landcol = lerp(landcol, np.array(PARCH_LIGHT, np.float32), (lit * 0.45)[..., None])

        # territories: a faint wash of the owner's colour, dotted borders
        terr_col, terr_a, border = self.territories()
        if self.a.no_territories:
            terr_a, border = terr_a * 0, None
        landcol = lerp(landcol, terr_col, (terr_a * 0.22)[..., None])

        # sea: blue-green wash, deeper water a little darker
        depth = np.clip((sea - Hm) / 120.0, 0, 1)
        seacol = lerp(m, np.array(SEA_WASH, np.float32) * (0.92 + 0.12 * self.n1[B:B + MS, B:B + MS, None]), 0.55)
        seacol = lerp(seacol, seacol * np.array([0.86, 0.92, 0.95], np.float32), depth[..., None] * 0.5)
        out = lerp(seacol, landcol, landf[..., None])

        # sea distance (pixels from the coast, sea side) from a blurred land mask
        cdf, xs = norm_ppf_lut()
        sig = 13.0
        g = np.clip(gblur(land, sig), 1e-7, 1 - 1e-7)
        D = -np.interp(g, cdf, xs).astype(np.float32) * sig
        self.D = D
        # shore shadow just off the coast, then water-lines (the engraver's parallel coast lines)
        out = lerp(out, out * np.array([0.8, 0.86, 0.88], np.float32), (smoothstep(9, 0, D) * (D > 0))[..., None] * 0.45)
        brk = self.rng_noise((MS, MS), 50, 11)
        ink = np.zeros((MS, MS), np.float32)
        for k, (lev, alpha, hw) in enumerate(((4.0, 0.62, 0.55), (8.0, 0.52, 0.5), (12.5, 0.44, 0.48), (17.5, 0.36, 0.45),
                                              (23.5, 0.28, 0.42), (31.0, 0.2, 0.4), (40.0, 0.13, 0.4))):
            ln = np.clip(hw + 0.5 - np.abs(D - lev), 0, 1) * alpha
            if k >= 3:
                ln *= smoothstep(0.25 + 0.05 * k, 0.35 + 0.05 * k, brk)
            ink = np.maximum(ink, ln)
        # rivers: the campaign map's river faces, washed and inked
        riv = None
        if TT_RIVER in self.faces:
            riv = self.raster_polys(self.faces[TT_RIVER], scale=2)
            riv = np.maximum(riv, gblur((riv > 0.3).astype(np.float32), 0.5) * 0.8) * land
            out = lerp(out, np.array(RIVER_WASH, np.float32) * (0.95 + 0.08 * self.n1[B:B + MS, B:B + MS, None]), riv[..., None] * 0.85)
            edge = np.clip(gblur(maxfilter(riv, 1), 0.5) - riv * 0.9, 0, 1)
            out = lerp(out, np.array((70, 92, 96), np.float32), (edge * 0.8)[..., None])
        self.riv = riv
        # coastline ink on a lightly smoothed height field
        Hc = gblur(Hm, 1.3)
        coast = iso_line(Hc, sea, 1.05)
        self.coast = coast
        out = lerp(out, np.array(INK, np.float32), np.maximum(ink * (D > 0.5), coast)[..., None] * 0.92)
        # territory borders (dotted)
        if border is not None:
            dots = (0.5 + 0.5 * np.sin(xx * 0.9) * np.sin(yy * 0.9)) > 0.45
            out = lerp(out, np.array(terr_col_border(), np.float32), (border * dots * 0.55 * landf)[..., None])
        img[B:B + MS, B:B + MS] = out
        self.map_mask = np.zeros((L.H, L.W), np.float32)
        self.map_mask[B:B + MS, B:B + MS] = 1
        print(f'raster base: {time.time() - t:.0f} s')
        return img

    def rng_noise(self, shape, cells, seed):
        return noise(shape, cells, self.a.seed + seed, 3, 0.5)

    def territories(self):
        """Owner kingdom per land pixel (nearest settlement, at quarter resolution) -> colour, alpha, border line."""
        MS = self.L.MS
        q = 4
        n = MS // q
        pts, ks = [], []
        keys = sorted(KINGDOM_COLOURS)
        for s in self.sett.values():
            if s.get('kingdom') in KINGDOM_COLOURS:
                px, py = self.L.w2m(s['x'], s['y'])
                pts.append((px / q, py / q))
                ks.append(keys.index(s['kingdom']))
        if not pts:
            return np.zeros((MS, MS, 3), np.float32), np.zeros((MS, MS), np.float32), None
        pts = np.array(pts, np.float32)
        ks = np.array(ks)
        own = np.zeros((n, n), np.int32)
        dist = np.zeros((n, n), np.float32)
        xs = np.arange(n, dtype=np.float32) + 0.5
        for i0 in range(0, n, 32):
            ys = np.arange(i0, min(n, i0 + 32), dtype=np.float32) + 0.5
            dx = xs[None, :, None] - pts[None, None, :, 0]
            dy = ys[:, None, None] - pts[None, None, :, 1]
            d2 = dx * dx + dy * dy
            j = np.argmin(d2, axis=2)
            own[i0:i0 + len(ys)] = ks[j]
            dist[i0:i0 + len(ys)] = np.sqrt(np.take_along_axis(d2, j[..., None], 2)[..., 0])
        reach = 7000.0 / (self.L.mpp * q)
        col = np.zeros((n, n, 3), np.float32)
        border = np.zeros((MS, MS), np.float32)
        pal = np.array([KINGDOM_COLOURS[k] for k in keys], np.float32)
        for k in range(len(keys)):
            mk = gblur((own == k).astype(np.float32), 1.2)
            col += mk[..., None] * pal[k]
            if (own == k).any():
                up = np.asarray(fimg(mk).resize((MS, MS), Image.BILINEAR))
                border = np.maximum(border, iso_line(up, 0.5, 0.9))
        alpha = smoothstep(reach, reach * 0.6, dist)
        col = np.asarray(Image.fromarray(np.clip(col, 0, 255).astype(np.uint8), 'RGB').resize((MS, MS), Image.BILINEAR), np.float32)
        alpha = np.asarray(fimg(alpha.astype(np.float32)).resize((MS, MS), Image.BILINEAR)) * self.land
        border *= alpha > 0.5
        self.owner_q = own
        return col, alpha.astype(np.float32), border

    # -- placements ----------------------------------------------------------------------------------------------------
    def place_box(self, w, h, prefer, avoid_land=True):
        """A box (1x canvas pixels) mostly over sea, near a preferred point (fractions of the map square)."""
        L = self.L
        MS, B = L.MS, L.B
        landi = np.cumsum(np.cumsum(np.pad(self.land.astype(np.float32), ((1, 0), (1, 0))), 0), 1)
        best, bc = None, 1e18
        step = 24
        px, py = prefer[0] * MS, prefer[1] * MS
        for y in range(10, MS - int(h) - 10, step):
            for x in range(10, MS - int(w) - 10, step):
                x1, y1 = x + int(w), y + int(h)
                lf = (landi[y1, x1] - landi[y, x1] - landi[y1, x] + landi[y, x]) / (w * h)
                r = (x + B, y + B, x1 + B, y1 + B)
                ov = self.occ.area(r) / (w * h)
                c = lf * 40 + ov * 100 + math.hypot(x + w / 2 - px, y + h / 2 - py) / MS * 6
                if c < bc:
                    bc, best = c, r
        self.occ.add(best)
        return best

    # -- the overlay ---------------------------------------------------------------------------------------------------
    def settlement_icons_and_labels(self, d):
        L = self.L
        order = {'town': 0, 'castle': 1, 'village': 2}
        items = sorted(self.sett.values(), key=lambda s: (order[s['kind']], -s['y']))
        self.icon_boxes = {}
        # icons first reserve their place
        for s in items:
            x, y = L.w2p(s['x'], s['y'])
            s['px'], s['py'] = x, y
            r = {'town': (19, 32, 19, 12), 'castle': (13, 26, 13, 10), 'village': (8, 9, 8, 6)}[s['kind']]
            box = (x - r[0], y - r[1], x + r[2], y + r[3])
            self.icon_boxes[s['id']] = box
            self.occ.add(box)
            if 'port' in s:
                px, py = L.w2p(*s['port'])
                dx, dy = px - x, py - y
                dl = math.hypot(dx, dy) or 1
                ax, ay = x + dx / dl * 27, y + dy / dl * 22 + 4
                s['anchor'] = (ax, ay)
                self.occ.add((ax - 8, ay - 12, ax + 8, ay + 8))
        self.labels = []
        for s in items:
            kind = s['kind']
            if kind == 'town':
                f, size, col, halo_w = font('black', 33 * SS), 33, INK + (255,), 3.0
            elif kind == 'castle':
                f, size, col, halo_w = font('italic', 22 * SS), 22, (64, 40, 26, 255), 2.4
            else:
                f, size, col, halo_w = font('italic', 16 * SS), 16, (72, 52, 34, 245), 2.0
            tw, th, ox, oy = text_size(f, s['name'])
            tw, th = tw / SS, th / SS
            b = self.icon_boxes[s['id']]
            x, y = s['px'], s['py']
            g = 4
            cands = [(b[2] + g, y - th / 2 - 2), (b[0] - g - tw, y - th / 2 - 2), (x - tw / 2, b[1] - g - th),
                     (x - tw / 2, b[3] + g), (b[2] + g, b[1] - th / 2), (b[2] + g, b[3] - th / 2),
                     (b[0] - g - tw, b[1] - th / 2), (b[0] - g - tw, b[3] - th / 2)]
            best = None
            for k, (lx, ly) in enumerate(cands):
                r = (lx - 2, ly - 2, lx + tw + 2, ly + th + 2)
                if r[0] < L.B + 4 or r[2] > L.B + L.MS - 4 or r[1] < L.B + 4 or r[3] > L.B + L.MS - 4:
                    continue
                c = self.occ.area(r) + k * 4
                if best is None or c < best[0]:
                    best = (c, lx, ly, r)
            if best is None or (kind == 'village' and best[0] > tw * th * 0.06) or (kind == 'castle' and best[0] > tw * th * 0.3):
                continue
            _, lx, ly, r = best
            self.occ.add(r)
            self.labels.append((s, lx, ly, f, col, halo_w))
        print(f'labels: {len(self.labels)} of {len(items)} settlements named')

    def kingdom_names(self, d):
        """Large letter-spaced realm names near the middle of each realm's towns and castles."""
        L = self.L
        groups = {}
        for s in self.sett.values():
            if s['kind'] in ('town', 'castle') and s.get('kingdom') in KINGDOM_COLOURS:
                groups.setdefault(s['kingdom'], []).append((s['px'], s['py']))
        out = []
        for k, pts in groups.items():
            name = self.w.kingdom_names.get(k, k).upper()
            if k == 'nord':
                name = 'NORD LANDS'
            p = np.array(pts)
            cx, cy = np.median(p[:, 0]), np.median(p[:, 1])
            kidx = sorted(KINGDOM_COLOURS).index(k)
            f = font('serif', 46 * SS)
            tr = 0.42
            tw = tracked_width(f, name, tr)
            th = 40
            best = None
            for rr in range(0, 600, 25):
                for a in np.linspace(0, 2 * math.pi, 16, endpoint=False) if rr else [0]:
                    x0, y0 = cx + rr * math.cos(a) - tw / 2, cy + rr * math.sin(a) - th / 2
                    r = (x0, y0, x0 + tw, y0 + th)
                    if r[0] < L.B + 20 or r[2] > L.B + L.MS - 20 or r[1] < L.B + 20 or r[3] > L.B + L.MS - 20:
                        continue
                    mx, my = int(min(max((x0 + tw / 2 - L.B), 0), L.MS - 1)), int(min(max(y0 + th / 2 - L.B, 0), L.MS - 1))
                    # the name should lie on its own realm: the centre and both ends owned by the kingdom
                    oq = self.owner_q
                    mine = sum(1 for fx in (0.05, 0.5, 0.95)
                               if oq[min(oq.shape[0] - 1, my // 4), min(oq.shape[1] - 1, max(0, int(x0 + tw * fx - L.B)) // 4)] == kidx)
                    c = self.occ.area(r) + rr * 3 + (0 if self.land[my, mx] else 4e4) + (3 - mine) * 2e4
                    if best is None or c < best[0]:
                        best = (c, x0, y0, r)
            if best:
                _, x0, y0, r = best
                self.occ.add(r)
                col = tuple(int(v * 0.72) for v in KINGDOM_COLOURS[k]) + (165,)
                out.append((name, x0, y0, f, col, tr))
        return out

    def glyph_fields(self):
        """Mountain score and forest cover on the map square."""
        L, w = self.L, self.w
        Hm = self.Hm
        land = self.land
        gy, gx = np.gradient(gblur(Hm, 1.5), L.mpp)
        slope = np.hypot(gx, gy)
        rough = gblur(slope, 5)
        prom = Hm - gblur(Hm, 45)
        mtn_faces = self.raster_polys(self.faces.get(TT_MOUNTAIN, []), 1) if TT_MOUNTAIN in self.faces else np.zeros_like(Hm)
        mtn_faces = gblur(mtn_faces, 3)
        lf = land & (Hm > w.sea + 4)
        r95 = np.percentile(rough[lf], 95) if lf.any() else 1
        p95 = np.percentile(prom[lf], 97) if lf.any() else 1
        score = (0.55 * np.clip(rough / r95, 0, 1.6) + 0.3 * np.clip(prom / p95, -0.5, 1.5) + 0.35 * mtn_faces) * lf
        self.mscore = score.astype(np.float32)
        # forests: campaign-map trees as coverage
        q = 4
        n = L.MS // q
        cover = {}
        for kind, pts in self.tree_pts.items():
            if not len(pts):
                continue
            px = pts[:, 0] / L.world * n
            py = (1 - pts[:, 1] / L.world) * n
            h2, _, _ = np.histogram2d(py, px, bins=n, range=[[0, n], [0, n]])
            dens = gblur(h2.astype(np.float32), 1.6) / ((L.mpp * q) ** 2)
            cov = 1 - np.exp(-dens * 9000.0)
            cover[kind] = np.asarray(fimg(cov.astype(np.float32)).resize((L.MS, L.MS), Image.BILINEAR))
        self.cover = cover

    def glyphs(self):
        """Mountain, hill and tree glyph placements (1x canvas pixels), skipping settlements, labels, sea and rivers."""
        L = self.L
        MS, B = L.MS, L.B
        rng = self.rng
        res = np.zeros((L.H, L.W), bool)
        for g in self.occ.grid.values():
            for r in g:
                x0, y0, x1, y1 = (int(max(0, v)) for v in r)
                res[y0:y1, x0:x1] = True
        roadm = self.road_mask
        out = []
        sc = self.mscore
        hi = np.percentile(sc[self.land], 93)
        mid = np.percentile(sc[self.land], 84)
        step = 22
        for y in range(step, MS - 4, step):
            for x in range(step // 2, MS - 4, step):
                jx, jy = x + rng.uniform(-step * 0.45, step * 0.45), y + rng.uniform(-step * 0.35, step * 0.35)
                ix, iy = int(min(MS - 1, max(0, jx))), int(min(MS - 1, max(0, jy)))
                s = sc[iy, ix]
                if s < mid:
                    continue
                size = 15 + 17 * float(np.clip((s - mid) / (hi - mid + 1e-6) - 0.6, 0, 1.4)) if s >= hi else rng.uniform(13, 17)
                kind = 'mountain' if s >= hi else 'hill'
                cx, cy = jx + B, jy + B
                x0, x1 = int(cx - size * 0.55), int(cx + size * 0.55)
                y0, y1 = int(cy - size), int(cy + 2)
                if res[max(0, y0):y1, max(0, x0):x1].any():
                    continue
                foot = self.land[min(MS - 1, int(jy) + 1), max(0, x0 - B):min(MS, x1 - B)]
                if not foot.all():
                    continue
                if self.riv is not None and self.riv[max(0, y0 - B):min(MS, y1 - B), max(0, x0 - B):min(MS, x1 - B)].max() > 0.3:
                    continue
                out.append((cy, kind, cx, cy, size, s > hi * 1.35))
        mountain_res = np.zeros((MS, MS), bool)
        for _, kind, cx, cy, size, _ in out:
            mountain_res[max(0, int(cy - size - B)):int(cy + 3 - B), max(0, int(cx - size * 0.6 - B)):int(cx + size * 0.6 - B)] = True
        nm = len(out)
        if self.cover:
            kinds = list(self.cover)
            stack = np.stack([self.cover[k] for k in kinds])
            tot = 1 - np.prod(1 - stack, axis=0)
            fn = self.rng_noise((MS, MS), 30, 21)
            step = 10
            for y in range(step, MS - 2, step):
                for x in range(step // 2, MS - 2, step):
                    jx, jy = x + rng.uniform(-step * 0.5, step * 0.5), y + rng.uniform(-step * 0.4, step * 0.4)
                    ix, iy = int(min(MS - 1, max(0, jx))), int(min(MS - 1, max(0, jy)))
                    c = tot[iy, ix] * (0.75 + 0.5 * fn[iy, ix])
                    if c < 0.5 or rng.random() > (c - 0.35) * 1.6:
                        continue
                    if not self.land[iy, ix] or self.Hm[iy, ix] < self.w.sea + 1.5 or mountain_res[max(0, iy - 9):iy + 2, max(0, ix - 4):ix + 5].any():
                        continue
                    cx, cy = jx + B, jy + B
                    size = rng.uniform(8.0, 11.0)
                    if res[int(cy - size * 1.2):int(cy + 2), int(cx - size * 0.5):int(cx + size * 0.5)].any():
                        continue
                    if roadm[max(0, iy - 7):iy + 2, max(0, ix - 4):ix + 5].any():
                        continue
                    if self.riv is not None and self.riv[max(0, iy - 7):iy + 2, max(0, ix - 4):ix + 5].max() > 0.2:
                        continue
                    k = kinds[int(np.argmax(stack[:, iy, ix]))]
                    out.append((cy, 'tree', cx, cy, size, k))
        print(f'glyphs: {nm} mountains and hills, {len(out) - nm} trees')
        return sorted(out, key=lambda g: g[0])

    def make_road_mask(self):
        MS = self.L.MS
        im = Image.new('L', (MS, MS), 0)
        dr = ImageDraw.Draw(im)
        for pts in self.road_lines:
            q = [self.L.w2m(x, y) for x, y in pts[::3]]
            dr.line(q, fill=255, width=3)
        self.road_mask = np.asarray(im) > 0

    def draw_roads(self, d):
        """Dashed ink roads. Polylines are resampled every 1.5 px; stretches an earlier polyline already drew (shared
        trunks between settlements) are skipped so the dashes stay clean."""
        dash, gap, step = 7.0, 4.5, 1.5
        taken = set()
        n_drawn = 0
        for pts in self.road_lines:
            q = np.array([self.L.w2p(x, y) for x, y in pts])
            s_ = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(q, axis=0).T))])
            if s_[-1] < 2:
                continue
            ts = np.arange(0, s_[-1], step)
            xs, ys = np.interp(ts, s_, q[:, 0]), np.interp(ts, s_, q[:, 1])
            cells = [(int(x // 3), int(y // 3)) for x, y in zip(xs, ys)]
            dup = [any((cx + dx, cy + dy) in taken for dx in (-1, 0, 1) for dy in (-1, 0, 1)) for cx, cy in cells]
            cur = []
            for i, t in enumerate(ts):
                if (t % (dash + gap)) < dash and not dup[i]:
                    cur.append((xs[i], ys[i]))
                    continue
                if len(cur) > 1:
                    line(d, cur, ROAD_INK + (235,), 1.5)
                    n_drawn += 1
                cur = []
            if len(cur) > 1:
                line(d, cur, ROAD_INK + (235,), 1.5)
                n_drawn += 1
            taken.update(cells)
        print(f'roads: {n_drawn} dashes')

    # -- decorations ---------------------------------------------------------------------------------------------------
    def compass(self, d, cx, cy, R):
        light, dark = (246, 236, 210, 255), INK + (255,)
        red, green = (150, 48, 38, 255), (78, 104, 64, 255)
        ellipse(d, cx, cy, R * 1.04, R * 1.04, outline=INK + (255,), width=2.0)
        ellipse(d, cx, cy, R * 0.97, R * 0.97, outline=INK + (255,), width=0.9)
        for k in range(128):
            a = k / 128 * 2 * math.pi
            l1 = 0.97 if k % 4 else 0.92
            line(d, [(cx + R * l1 * math.sin(a), cy - R * l1 * math.cos(a)), (cx + R * 1.0 * math.sin(a), cy - R * 1.0 * math.cos(a))],
                 INK + (230,), 0.8 if k % 4 else 1.2)
        ellipse(d, cx, cy, R * 0.9, R * 0.9, outline=INK + (200,), width=0.7)

        def point(a_deg, length, width, ca, cb):
            a = math.radians(a_deg)
            fx, fy = math.sin(a), -math.cos(a)
            rx, ry = -fy, fx
            tip = (cx + fx * length, cy + fy * length)
            l = (cx + rx * width, cy + ry * width)
            r = (cx - rx * width, cy - ry * width)
            poly(d, [(cx, cy), tip, l], fill=ca)
            poly(d, [(cx, cy), tip, r], fill=cb)
            poly(d, [l, tip, r, (cx, cy)], outline=INK + (255,), width=0.9)
        for k in range(16):
            point(k * 22.5 + 11.25, R * 0.5, R * 0.06, green, light)
        for k in range(8):
            point(k * 45 + 22.5, R * 0.66, R * 0.085, red, light)
        for k in range(4):
            point(k * 90 + 45, R * 0.78, R * 0.11, dark, light)
        for k in range(4):
            point(k * 90, R * 0.95, R * 0.13, dark, light)
        ellipse(d, cx, cy, R * 0.1, R * 0.1, fill=(214, 172, 64, 255), outline=INK + (255,), width=1.0)
        ellipse(d, cx, cy, R * 0.04, R * 0.04, fill=INK + (255,))
        # fleur-de-lis to the north, a cross to the east, letters to the south and west
        fx, fy = cx, cy - R * 1.2
        if has_font('symbol'):
            f = font('symbol', int(R * 0.42 * SS))
            tw, th, ox, oy = text_size(f, '\u269c')
            d.text((fx * SS - tw / 2 - ox, fy * SS - th / 2 - oy), '\u269c', font=f, fill=(150, 48, 38, 255),
                   stroke_width=int(1.2 * SS), stroke_fill=INK + (255,))
        else:
            draw_text(d, fx - 10, fy - 16, 'N', font('black', 34 * SS), INK + (255,))
        ex, ey = cx + R * 1.17, cy
        line(d, [(ex, ey - 13), (ex, ey + 13)], (150, 48, 38, 255), 3.0)
        line(d, [(ex - 9, ey - 4), (ex + 9, ey - 4)], (150, 48, 38, 255), 3.0)
        for lab, (lx, ly) in (('S', (cx, cy + R * 1.18)), ('W', (cx - R * 1.18, cy))):
            f = font('serif', 30 * SS)
            tw, th, _, _ = text_size(f, lab)
            draw_text(d, lx - tw / SS / 2, ly - th / SS / 2, lab, f, INK + (255,), halo=PARCH_LIGHT + (200,), halo_w=2)

    def rhumbs(self, cx, cy):
        """Portolan rhumb lines from the rose across the sea (L mask, map square, 0..1) and per-line colours."""
        L = self.L
        layers = []
        for k in range(32):
            a = math.radians(k * 11.25)
            col = INK if k % 4 == 0 else ((78, 104, 64) if k % 2 == 0 else (150, 48, 38))
            layers.append((a, col, 0.9 if k % 4 == 0 else 0.7))
        return layers

    def cartouche(self, d, box):
        x0, y0, x1, y1 = box
        w, h = x1 - x0, y1 - y0
        cy = (y0 + y1) / 2
        roll = h * 0.16
        body = (x0 + roll, y0 + h * 0.08, x1 - roll, y1 - h * 0.08)
        # shadow
        poly(d, [(body[0] + 6, body[1] + 8), (body[2] + 6, body[1] + 8), (body[2] + 6, body[3] + 8), (body[0] + 6, body[3] + 8)],
             fill=(60, 40, 20, 50))
        # the scroll's body with wavy top and bottom edges
        n = 40
        top = [(body[0] + (body[2] - body[0]) * t, body[1] + math.sin(t * math.pi * 2) * h * 0.025) for t in np.linspace(0, 1, n)]
        bot = [(body[0] + (body[2] - body[0]) * t, body[3] + math.sin(t * math.pi * 2 + 0.6) * h * 0.025) for t in np.linspace(1, 0, n)]
        poly(d, top + bot, fill=(244, 233, 204, 255), outline=INK + (255,), width=2.0)
        # rolled ends
        for ex, sgn in ((body[0], -1), (body[2], 1)):
            ellipse(d, ex, cy, roll * 0.95, (body[3] - body[1]) / 2 + h * 0.06, fill=(222, 202, 160, 255), outline=INK + (255,), width=1.8)
            ellipse(d, ex + sgn * roll * 0.25, cy, roll * 0.5, (body[3] - body[1]) / 2 - h * 0.02, fill=(200, 176, 128, 255), outline=INK + (255,), width=1.2)
            ellipse(d, ex + sgn * roll * 0.35, cy, roll * 0.2, h * 0.08, fill=(170, 140, 96, 255), outline=INK + (255,), width=1.0)
        # inner rules
        m = 14
        poly(d, [(body[0] + m, body[1] + m), (body[2] - m, body[1] + m), (body[2] - m, body[3] - m), (body[0] + m, body[3] - m)],
             outline=INK + (200,), width=1.0)
        poly(d, [(body[0] + m + 5, body[1] + m + 5), (body[2] - m - 5, body[1] + m + 5), (body[2] - m - 5, body[3] - m - 5),
                 (body[0] + m + 5, body[3] - m - 5)], outline=(150, 48, 38, 200), width=0.8)
        f = font('black', int(h * 0.42) * SS)
        title = 'Calradia'
        tw, th, _, _ = text_size(f, title)
        draw_text(d, (x0 + x1) / 2 - tw / SS / 2, body[1] + (body[3] - body[1]) * 0.17, title, f, INK + (255,))
        # flourishes either side of the title
        for sgn in (-1, 1):
            xa = (x0 + x1) / 2 + sgn * (tw / SS / 2 + 18)
            ya = body[1] + (body[3] - body[1]) * 0.38
            pts = [(xa + sgn * t * 70, ya + math.sin(t * math.pi * 2.0) * 7) for t in np.linspace(0, 1, 20)]
            line(d, pts, INK + (220,), 1.4)
            ellipse(d, xa + sgn * 74, ya, 3, 3, fill=(150, 48, 38, 255))
        f2 = font('italic', int(h * 0.12) * SS)
        sub = 'Tabula regnorum, insularum et marium Calradiae'
        tw2, th2, _, _ = text_size(f2, sub)
        draw_text(d, (x0 + x1) / 2 - tw2 / SS / 2, body[1] + (body[3] - body[1]) * 0.68, sub, f2, (70, 46, 28, 255))
        f3 = font('serif', int(h * 0.085) * SS)
        sub2 = 'anno Calradico MLXXXIV'
        tw3, _, _, _ = text_size(f3, sub2)
        draw_text(d, (x0 + x1) / 2 - tw3 / SS / 2, body[1] + (body[3] - body[1]) * 0.83, sub2, f3, (150, 48, 38, 255))

    def scale_bar(self, d, box):
        x0, y0, x1, y1 = box
        L = self.L
        px_league = LEAGUE_M / L.mpp
        px_km = 1000.0 / L.mpp
        leagues = 3
        bw = px_league * leagues
        bx = x0 + (x1 - x0 - bw) / 2
        by = y0 + 62
        # frame
        poly(d, [(x0, y0), (x1, y0), (x1, y1), (x0, y1)], fill=(240, 228, 198, 215), outline=INK + (255,), width=1.6)
        poly(d, [(x0 + 5, y0 + 5), (x1 - 5, y0 + 5), (x1 - 5, y1 - 5), (x0 + 5, y1 - 5)], outline=INK + (180,), width=0.8)
        f = font('italic', 30 * SS)
        t = 'Scala Leucarum'
        tw, _, _, _ = text_size(f, t)
        draw_text(d, (x0 + x1) / 2 - tw / SS / 2, y0 + 14, t, f, INK + (255,))
        bh = 13
        # leagues: the first subdivided in quarters
        for i in range(leagues):
            xa = bx + i * px_league
            if i == 0:
                for q in range(4):
                    xb = xa + q * px_league / 4
                    poly(d, [(xb, by), (xb + px_league / 4, by), (xb + px_league / 4, by + bh), (xb, by + bh)],
                         fill=(INK if q % 2 == 0 else PARCH_LIGHT) + (255,))
            else:
                poly(d, [(xa, by), (xa + px_league, by), (xa + px_league, by + bh), (xa, by + bh)],
                     fill=(INK if i % 2 == 1 else PARCH_LIGHT) + (255,))
        poly(d, [(bx, by), (bx + bw, by), (bx + bw, by + bh), (bx, by + bh)], outline=INK + (255,), width=1.3)
        fs = font('serif', 22 * SS)
        for i in range(leagues + 1):
            lab = str(i)
            tw, th, _, _ = text_size(fs, lab)
            draw_text(d, bx + i * px_league - tw / SS / 2, by - 6 - th / SS, lab, fs, INK + (255,))
        draw_text(d, bx + bw + 12, by - 4, 'leagues', font('italic', 22 * SS), INK + (255,))
        # kilometres beneath
        ky = by + bh + 4
        km = int(bw / px_km)
        line(d, [(bx, ky + 6), (bx + km * px_km, ky + 6)], INK + (255,), 1.2)
        for k in range(km + 1):
            tl = 10 if k % 5 == 0 else 5
            line(d, [(bx + k * px_km, ky + 6), (bx + k * px_km, ky + 6 + tl)], INK + (255,), 1.0)
            if k % 5 == 0:
                lab = str(k)
                tw, th, _, _ = text_size(fs, lab)
                draw_text(d, bx + k * px_km - tw / SS / 2, ky + 19, lab, fs, INK + (255,))
        draw_text(d, bx + km * px_km + 12, ky + 12, 'km', font('italic', 22 * SS), INK + (255,))
        fn = font('italic', 18 * SS)
        note = f'one league = three miles = {LEAGUE_M / 1000:.2f} km'
        tw, _, _, _ = text_size(fn, note)
        draw_text(d, (x0 + x1) / 2 - tw / SS / 2, y1 - 27, note, fn, (90, 64, 40, 255))

    def frame(self, d):
        L = self.L
        W, B, MS = L.W, L.B, L.MS
        o = 26
        poly(d, [(o, o), (W - o, o), (W - o, W - o), (o, W - o)], outline=INK + (255,), width=4.0)
        o2 = o + 9
        poly(d, [(o2, o2), (W - o2, o2), (W - o2, W - o2), (o2, W - o2)], outline=INK + (255,), width=1.2)
        # graduated band (half-league blocks) around the map square
        bi, bo = B - 4, B - 22
        step = LEAGUE_M / 2 / L.mpp
        for side in range(4):
            k = 0
            t = 0.0
            while t < MS:
                t1 = min(MS, t + step)
                if k % 2 == 0:
                    if side == 0:
                        r = (B + t, bo, B + t1, bi)
                    elif side == 1:
                        r = (B + t, B + MS + 4, B + t1, B + MS + 22)
                    elif side == 2:
                        r = (bo, B + t, bi, B + t1)
                    else:
                        r = (B + MS + 4, B + t, B + MS + 22, B + t1)
                    poly(d, [(r[0], r[1]), (r[2], r[1]), (r[2], r[3]), (r[0], r[3])], fill=INK + (235,))
                t, k = t1, k + 1
        poly(d, [(bo, bo), (W - bo, bo), (W - bo, W - bo), (bo, W - bo)], outline=INK + (255,), width=1.2)
        poly(d, [(bi, bi), (W - bi, bi), (W - bi, W - bi), (bi, W - bi)], outline=INK + (255,), width=1.6)
        # corners: rosettes
        for cx, cy in ((o2 + (bo - o2) / 2 + 2, o2 + (bo - o2) / 2 + 2), (W - o2 - (bo - o2) / 2 - 2, o2 + (bo - o2) / 2 + 2),
                       (o2 + (bo - o2) / 2 + 2, W - o2 - (bo - o2) / 2 - 2), (W - o2 - (bo - o2) / 2 - 2, W - o2 - (bo - o2) / 2 - 2)):
            r = (bo - o2) / 2 - 10
            ellipse(d, cx, cy, r, r, fill=(150, 48, 38, 255), outline=INK + (255,), width=1.5)
            for k in range(8):
                a = k * math.pi / 4
                ellipse(d, cx + math.cos(a) * r * 0.55, cy + math.sin(a) * r * 0.55, r * 0.32, r * 0.32, fill=(214, 172, 64, 255), outline=INK + (255,), width=0.8)
            ellipse(d, cx, cy, r * 0.3, r * 0.3, fill=PARCH_LIGHT + (255,), outline=INK + (255,), width=1.0)
        # cardinal names in the margin
        f = font('serif', 34 * SS)
        mid = (o2 + bo) / 2
        for lab, x, y, rot in (('SEPTENTRIO', W / 2, mid, 0), ('MERIDIES', W / 2, W - mid, 0)):
            tw = tracked_width(f, lab, 0.5)
            draw_text(d, x - tw / 2, y - 14, lab, f, INK + (255,), tracking=0.5)
        self.side_labels = (('OCCIDENS', mid, 90), ('ORIENS', W - mid, -90))

    def side_label_images(self):
        out = []
        f = font('serif', 34 * SS)
        for lab, x, rot in self.side_labels:
            tw = tracked_width(f, lab, 0.5)
            im = Image.new('RGBA', (int(tw * SS) + 20, 60 * SS), (0, 0, 0, 0))
            dd = ImageDraw.Draw(im)
            cx = 10
            for ch in lab:
                dd.text((cx, 6 * SS), ch, font=f, fill=INK + (255,))
                cx += f.getlength(ch) + 0.5 * f.size
            im = im.rotate(rot, expand=True)
            out.append((im, x, self.L.H / 2))
        return out

    # -- dynamic layers (the in-game markers, sampled) -----------------------------------------------------------------
    def sample_dynamic(self):
        L = self.L
        en1 = self.sett.get('town_EN1') or next(iter(self.sett.values()))
        px, py = L.w2p(en1['x'], en1['y'])
        def on_land(h):
            mx, my = L.w2m(h['x'], h['y'])
            return 0 <= mx < L.MS and 0 <= my < L.MS and self.land[int(my), int(mx)]
        cand = [h for h in self.hideouts if on_land(h) and math.hypot(h['x'] - en1['x'], h['y'] - en1['y']) > 3000] or self.hideouts
        hide = min(cand, key=lambda h: math.hypot(h['x'] - en1['x'], h['y'] - en1['y'])) if cand else None
        vil = [s for s in self.sett.values() if s['kind'] == 'village' and 5000 < math.hypot(s['x'] - en1['x'], s['y'] - en1['y']) < 9000]
        quest = min(vil, key=lambda s: abs(math.atan2(s['y'] - en1['y'], s['x'] - en1['x']) - math.radians(-30))) if vil else en1
        return en1, hide, quest

    def travel_path(self, en1):
        """A sample road journey ending at town_EN1: Dijkstra over the road network from a town 20-35 km away."""
        nodes, adj = {}, {}

        def nid(p):
            k = (round(p[0] / 40.0), round(p[1] / 40.0))
            if k not in nodes:
                nodes[k] = len(nodes)
                adj[nodes[k]] = []
            return nodes[k]
        for i, pts in enumerate(self.road_lines):
            a, b = nid(pts[0]), nid(pts[-1])
            ln = float(np.hypot(*np.diff(pts, axis=0).T).sum())
            adj[a].append((b, ln, i, False))
            adj[b].append((a, ln, i, True))
        keys = np.array(list(nodes.keys()), np.float64) * 40.0
        ids = np.array(list(nodes.values()))

        def nearest(x, y):
            d = np.hypot(keys[:, 0] - x, keys[:, 1] - y)
            j = int(np.argmin(d))
            return ids[j], d[j]
        start, sd = nearest(en1['x'], en1['y'])
        dist, prev = {start: 0.0}, {}
        pq = [(0.0, start)]
        while pq:
            dd, u = heapq.heappop(pq)
            if dd > dist.get(u, 1e18):
                continue
            for v, ln, i, rev in adj[u]:
                nd = dd + ln
                if nd < dist.get(v, 1e18):
                    dist[v] = nd
                    prev[v] = (u, i, rev)
                    heapq.heappush(pq, (nd, v))
        best = None
        for s in self.sett.values():
            if s['kind'] != 'town' or s['id'] == en1['id']:
                continue
            n, d0 = nearest(s['x'], s['y'])
            if d0 < 900 and n in dist:
                c = abs(dist[n] - 30000)
                if best is None or c < best[0]:
                    best = (c, n, s)
        if best is None:
            return [np.array([[en1['x'], en1['y']]])], [en1]
        _, n, target = best
        segs = []
        while n != start:
            u, i, rev = prev[n]
            pts = self.road_lines[i]
            segs.append(pts if rev else pts[::-1])  # edge u -> n; we walk back from target
            n = u
        # segs are in order target -> start, each oriented n -> u (towards EN1)
        path = np.concatenate(segs)
        visited = [s for s in self.sett.values() if np.min(np.hypot(path[:, 0] - s['x'], path[:, 1] - s['y'])) < 600]
        print(f'travel path: {target["name"]} -> {en1["name"]}, {dist[best[1]] / 1000:.1f} km by road, passing {len(visited)} settlements')
        return path, visited

    # -- assembly ------------------------------------------------------------------------------------------------------
    def render(self):
        a = self.a
        L = self.L
        self.load()
        base = self.base()
        self.make_road_mask()
        self.glyph_fields()

        # decorations reserve their places first
        R = 175
        self.compass_box = self.place_box(2 * R * 1.35, 2 * R * 1.35, (0.10, 0.62))
        self.cart_box = self.place_box(1000, 270, (0.28, 0.07))
        self.scale_box = self.place_box(1080, 158, (0.30, 0.94))
        ccx, ccy = (self.compass_box[0] + self.compass_box[2]) / 2, (self.compass_box[1] + self.compass_box[3]) / 2

        # rhumb lines over the sea only
        t = time.time()
        rh = Image.new('RGBA', (L.MS * SS, L.MS * SS), (0, 0, 0, 0))
        dr = ImageDraw.Draw(rh)
        mcx, mcy = (ccx - L.B) * SS, (ccy - L.B) * SS
        for ang, col, wdt in self.rhumbs(ccx, ccy):
            ex, ey = mcx + math.sin(ang) * L.MS * 3 * SS, mcy - math.cos(ang) * L.MS * 3 * SS
            dr.line([(mcx, mcy), (ex, ey)], fill=col + (255,), width=max(1, int(wdt * SS)))
        rh = np.asarray(rh.resize((L.MS, L.MS), Image.BOX), np.float32)
        ra = rh[..., 3] / 255.0 * 0.33 * np.clip(self.D / 6.0, 0, 1) * (1 - self.land)
        yy, xx = np.mgrid[0:L.MS, 0:L.MS].astype(np.float32)
        ra *= np.hypot(xx - (ccx - L.B), yy - (ccy - L.B)) > R * 1.08
        sub = base[L.B:L.B + L.MS, L.B:L.B + L.MS]
        base[L.B:L.B + L.MS, L.B:L.B + L.MS] = lerp(sub, rh[..., :3], ra[..., None])

        # map overlay: glyphs, roads, settlements, labels, realm names
        self.settlement_icons_and_labels(None)
        kn = self.kingdom_names(None)
        gl = self.glyphs()
        ov = Image.new('RGBA', (L.W * SS, L.H * SS), (0, 0, 0, 0))
        d = ImageDraw.Draw(ov)
        rng = np.random.default_rng(a.seed + 7)
        for _, kind, cx, cy, size, extra in gl:
            if kind == 'mountain':
                draw_mountain(d, cx, cy, size, rng, snow=extra)
            elif kind == 'hill':
                draw_hill(d, cx, cy, size, rng)
            else:
                draw_tree(d, cx, cy, size, extra, rng)
        self.draw_roads(d)
        if a.no_labels or a.no_territories:
            kn = []
        if a.no_labels:
            self.labels = []
        for name, x0, y0, f, col, tr in kn:
            draw_text(d, x0, y0, name, f, col, tracking=tr)
        for s in sorted(self.sett.values(), key=lambda s: (s['kind'] != 'village', s['kind'] == 'town', s['py'])):
            if a.no_settlements:
                break
            tint = KINGDOM_COLOURS.get(s.get('kingdom'), NEUTRAL)
            if s['kind'] == 'town':
                draw_town(d, s['px'], s['py'], tint)
            elif s['kind'] == 'castle':
                draw_castle(d, s['px'], s['py'], tint)
            else:
                draw_village(d, s['px'], s['py'], tint, 0.95)
            if 'anchor' in s:
                draw_anchor(d, *s['anchor'], s=0.9, col=(40, 52, 70))
        for s, lx, ly, f, col, hw in self.labels:
            draw_text(d, lx, ly, s['name'], f, col, halo=(240, 228, 196, 205), halo_w=hw)
        t = time.time()
        ov = ov.resize((L.W, L.H), Image.LANCZOS)
        mapimg = Image.alpha_composite(Image.fromarray(base.astype(np.uint8), 'RGB').convert('RGBA'), ov)
        del ov

        # decorations
        dec = Image.new('RGBA', (L.W * SS, L.H * SS), (0, 0, 0, 0))
        d = ImageDraw.Draw(dec)
        self.compass(d, ccx, ccy, R)
        self.cartouche(d, self.cart_box)
        self.scale_bar(d, self.scale_box)
        self.frame(d)
        dec = dec.resize((L.W, L.H), Image.LANCZOS)
        for im, x, y in self.side_label_images():
            im = im.resize((im.width // SS, im.height // SS), Image.LANCZOS)
            dec.alpha_composite(im, (int(x - im.width / 2), int(y - im.height / 2)))
        self.dec = dec
        self.mapimg = mapimg
        return mapimg

    def dynamic_layer(self, en1, hide, quest, heading, trail=None, show_hideout=True):
        L = self.L
        dyn = Image.new('RGBA', (L.W * SS, L.H * SS), (0, 0, 0, 0))
        d = ImageDraw.Draw(dyn)
        px, py = L.w2p(en1['x'], en1['y'])
        if trail is not None:
            q = [L.w2p(x, y) for x, y in trail[::4]]
            # dotted red trail of the journey
            acc = 0.0
            for i in range(1, len(q)):
                acc += math.hypot(q[i][0] - q[i - 1][0], q[i][1] - q[i - 1][1])
                if acc > 9:
                    acc = 0
                    ellipse(d, q[i][0], q[i][1], 1.9, 1.9, fill=RED + (220,))
        # custom waypoint with a dotted bearing line
        wx, wy = px + 330, py - 200
        nseg = int(math.hypot(wx - px, wy - py) / 10)
        for k in range(3, nseg):
            t = k / nseg
            ellipse(d, px + (wx - px) * t, py + (wy - py) * t, 1.7, 1.7, fill=(150, 110, 30, 230))
        draw_flag(d, wx, wy, 1.2)
        draw_text(d, wx + 20, wy - 8, 'Waypoint', font('italic', 22 * SS), (110, 80, 20, 255), halo=(244, 232, 200, 220), halo_w=2.5)
        if show_hideout and hide is not None:
            hx, hy = L.w2p(hide['x'], hide['y'])
            draw_skull(d, hx, hy, 1.25)
            draw_text(d, hx + 17, hy - 10, 'Bandit hideout', font('italic', 20 * SS), (110, 26, 20, 255), halo=(244, 232, 200, 220), halo_w=2.5)
        if quest is not None:
            qx, qy = quest['px'], quest['py']
            draw_pin(d, qx + 2, qy - 6, 1.35)
            draw_text(d, qx + 18, qy - 40, 'Quest', font('italic', 21 * SS), (130, 30, 22, 255), halo=(244, 232, 200, 220), halo_w=2.5)
        draw_player(d, px, py, heading, 1.15)
        return dyn.resize((L.W, L.H), Image.LANCZOS)

    def fog(self, path, visited, en1, quest):
        """Explored mask: sight radius along the path and around visited settlements, ragged edged."""
        L = self.L
        q = 4
        n = L.W // q
        im = Image.new('L', (n, n), 0)
        dr = ImageDraw.Draw(im)
        sight = 2600.0 / L.mpp / q
        pts = [tuple(v / q for v in L.w2p(x, y)) for x, y in path[::6]]
        if len(pts) > 1:
            dr.line(pts, fill=255, width=int(sight * 2))
        for x, y in pts[::max(1, len(pts) // 60)]:
            dr.ellipse([x - sight, y - sight, x + sight, y + sight], fill=255)
        for s in visited + [en1]:
            x, y = (v / q for v in L.w2p(s['x'], s['y']))
            r = sight * 1.5
            dr.ellipse([x - r, y - r, x + r, y + r], fill=255)
        m = np.asarray(im, np.float32) / 255.0
        m = gblur(m, sight * 0.35)
        nz = noise((n, n), 18, self.a.seed + 31, 4, 0.55)
        m = smoothstep(0.35, 0.6, m + (nz - 0.5) * 0.35)
        m = np.asarray(fimg(m.astype(np.float32)).resize((L.W, L.H), Image.BICUBIC))
        return np.clip(m, 0, 1) * self.map_mask

    def write(self):
        a = self.a
        L = self.L
        os.makedirs(a.out, exist_ok=True)
        mapimg = self.render()
        if a.bake:
            out = Image.alpha_composite(mapimg, self.dec).convert('RGB')
            p = os.path.join(a.out, 'calradia_map_base.png')
            out.save(p, optimize=True)
            print(f'wrote {p}')
            # the game's copy: DDS with mips under a unique name (bake.py), and its transform
            import bake
            meta = self.L.to_json()
            meta.update(scene=self.a.scene, map_scale=self.w.map_scale, map_origin=[self.w.ox, self.w.oy], sea_level_m=self.w.sea, league_m=LEAGUE_M)
            bake.bake(a.bake_out, 'precise', out, meta, size=a.bake_size)
            if a.tiles > 1:
                # zoom tiles of the map square (the frame is not tiled), each saved at --tile-size
                n, B, MS = a.tiles, L.B, L.MS
                for j in range(n):
                    for i in range(n):
                        box = (B + MS * i // n, B + MS * j // n, B + MS * (i + 1) // n, B + MS * (j + 1) // n)
                        out.crop(box).resize((a.tile_size, a.tile_size), Image.LANCZOS).save(
                            os.path.join(a.out, f'calradia_map_tile_{i}_{j}.png'), optimize=True)
                print(f'wrote {n * n} tiles of {a.tile_size} px (column i from the west, row j from the north)')
        else:
            en1, hide, quest = self.sample_dynamic()
            dyn = self.dynamic_layer(en1, hide, quest, heading=40)
            out = Image.alpha_composite(Image.alpha_composite(mapimg, self.dec), dyn).convert('RGB')
            p = os.path.join(a.out, 'calradia_map_prototype.png')
            out.save(p, optimize=True)
            print(f'wrote {p}  (player at {en1["name"]}, hideout {hide["id"]}, quest at {quest["name"]})')
            if not a.no_fog:
                path, visited = self.travel_path(en1)
                ex = self.fog(path, visited, en1, quest)
                # unexplored: blank parchment, only a faint coastline
                par = self.par.copy()
                B, MS = L.B, L.MS
                sub = par[B:B + MS, B:B + MS]
                par[B:B + MS, B:B + MS] = lerp(sub, np.array(INK_SOFT, np.float32), (self.coast * 0.3)[..., None])
                full = np.asarray(mapimg.convert('RGB'), np.float32)
                e3 = ex[..., None]
                edge = np.clip(1 - np.abs(ex - 0.5) * 4, 0, 1) * self.map_mask
                comp = lerp(par, full, e3)
                comp = lerp(comp, comp * np.array([0.82, 0.74, 0.62], np.float32), (edge * 0.35)[..., None])
                fogimg = Image.fromarray(np.clip(comp, 0, 255).astype(np.uint8), 'RGB').convert('RGBA')
                hide_seen = ex[int(L.w2p(hide['x'], hide['y'])[1]), int(L.w2p(hide['x'], hide['y'])[0])] > 0.5
                if not hide_seen:
                    print('fog: the sample hideout lies outside the explored area; drawn anyway as "discovered by a report"')
                last = path[-min(len(path), 40):]
                heading = math.degrees(math.atan2(last[-1][0] - last[0][0], last[-1][1] - last[0][1])) if len(last) > 1 else 40
                dyn2 = self.dynamic_layer(en1, hide, quest, heading=heading, trail=path)
                out2 = Image.alpha_composite(Image.alpha_composite(fogimg, self.dec), dyn2).convert('RGB')
                p2 = os.path.join(a.out, 'calradia_map_prototype_fog.png')
                out2.save(p2, optimize=True)
                print(f'wrote {p2}  (explored {float((ex > 0.5).sum() / self.map_mask.sum()) * 100:.1f}% of the map)')
        meta = self.L.to_json()
        meta.update(scene=self.a.scene, map_scale=self.w.map_scale, map_origin=[self.w.ox, self.w.oy], sea_level_m=self.w.sea,
                    league_m=LEAGUE_M, note='scene = campaign_map * map_scale - map_origin (LivingWorld.MapToScene)')
        with open(os.path.join(a.out, 'calradia_map_prototype.json'), 'w') as fh:
            json.dump(meta, fh, indent=1)


def terr_col_border():
    return (96, 60, 40)


def main():
    sys.path.insert(0, HERE)   # bake.py / traveller.py beside this script (python -I leaves the script's folder out)
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument('--game', default=DEFAULT_GAME)
    ap.add_argument('--data', default='CalradiaWorldEngine', help="the module holding the world's tables and cells (the "
                    'shipped hybrid world cwe_naval_hyw: CalradiaWorldEngineHyMap; only read)')
    ap.add_argument('--scene', default='cwe_naval_full')
    ap.add_argument('--cells', default='cells_naval_full')
    ap.add_argument('--out', default=HERE)
    ap.add_argument('--size', type=int, default=3600, help='image width and height in pixels (square)')
    ap.add_argument('--style', choices=('precise', 'traveller', 'traveller_fine'), default='precise',
                    help="precise: the portolan-style map with the player's arrow; traveller: the crude period itinerary map "
                         "(traveller.py: topology right, geometry wrong); traveller_fine: the same sheet nearly accurate (about 2 %% distortion)")
    ap.add_argument('--border', type=int, default=None, help='frame width in pixels (default 150 precise, 220 traveller)')
    ap.add_argument('--stride', type=int, default=4, help='height samples per cell: res / stride (4 -> 16 m)')
    ap.add_argument('--relief', type=float, default=3.0, help='vertical exaggeration of the hill-shading')
    ap.add_argument('--seed', type=int, default=1084)
    ap.add_argument('--no-fog', action='store_true')
    ap.add_argument('--bake', action='store_true', help='the in-game base texture: no dynamic layers, no fog image')
    ap.add_argument('--no-labels', action='store_true', help='leave names to the UI (live, localised labels)')
    ap.add_argument('--no-settlements', action='store_true', help='leave settlement icons to the UI (owner colour updates)')
    ap.add_argument('--no-territories', action='store_true', help='no realm wash, borders or realm names (they change)')
    ap.add_argument('--tiles', type=int, default=1, help='with --bake: also cut the map square into N x N zoom tiles')
    ap.add_argument('--tile-size', type=int, default=2048)
    ap.add_argument('--annotated-full', action='store_true', help='traveller: also write the full-size annotated sheet')
    ap.add_argument('--bake-out', default=None, help='with --bake: where the game files go (default <game>/Modules/<data>/GUI/MapTextures; '
                    'for a release, a folder of its own, staged by tools/package/stage_alpha.py --map-bake)')
    ap.add_argument('--bake-size', type=int, default=4096, help='with --bake: the DDS size (a power of two)')
    a = ap.parse_args()
    if a.bake_out is None:
        a.bake_out = os.path.join(a.game, 'Modules', a.data, 'GUI', 'MapTextures')
    if a.border is None:
        a.border = 220 if a.style.startswith('traveller') else 150
    t = time.time()
    if a.style.startswith('traveller'):
        sys.path.insert(0, HERE)
        from traveller import TravellerRenderer
        TravellerRenderer(a).write()
    else:
        MapRenderer(a).write()
    print(f'done in {time.time() - t:.0f} s')


if __name__ == '__main__':
    main()
