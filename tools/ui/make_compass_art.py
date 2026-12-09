"""The HUD compass's art (R-95, tools/design/COMPASS.md section 2): one 512 x 128 atlas, drawn here, our own work (no downloads).

Run:  python -I tools/ui/make_compass_art.py
Writes CalradiaWorldEngine/GUI/CompassTextures/cwe_compass_atlas_v1.png (and a .dds of the same pixels as a fallback).
Both are deployed with the module's GUI folder (the csproj copies GUI\\**), and loaded by Gameplay/Compass/CompassArt.cs.

Layout: a 8 x 2 grid of 64 x 64 cells. The cell order is also in CompassArt.cs (keep them equal).
  row 0: 0 ribbon left cap, 1 ribbon middle (tiles/stretches sideways), 2 ribbon right cap, 3 solid white (ticks are tinted quads of it),
         4 rosette, 5-7 empty
  row 1: 0 fleur-de-lis (north), 1 cross (east), 2 S, 3 W, 4 sun, 5 moon, 6 pointer (red ink, tip down), 7 needle (red north half)
Everything is drawn 4 x larger and brought down with a Lanczos filter; strokes are jittered a little so nothing is ruled straight.
"""
import math
import os
import random
import sys

from PIL import Image, ImageDraw, ImageFilter

CELL = 64
SS = 4                      # supersampling
COLS, ROWS = 8, 2
INK = (42, 32, 23, 255)     # iron-gall brown-black: the map UI's #2A2017
GOLD = (201, 164, 74, 255)
GOLD_DARK = (107, 74, 26, 255)
RED = (142, 43, 27, 255)
PARCH = (232, 214, 168, 255)
PARCH_DARK = (205, 181, 128, 255)
SILVER = (222, 220, 205, 255)

rng = random.Random(95)


def canvas():
    return Image.new("RGBA", (CELL * SS, CELL * SS), (0, 0, 0, 0))


def down(img):
    return img.resize((CELL, CELL), Image.LANCZOS)


def jit(p, a=1.6):
    return (p[0] + rng.uniform(-a, a), p[1] + rng.uniform(-a, a))


def stroke(d, pts, width, color=INK, jitter=1.4):
    """A hand-drawn line through points given in cell units (0..64): round ends, a little shake."""
    pts = [jit((x * SS, y * SS), jitter * SS / 2) for x, y in pts]
    d.line(pts, fill=color, width=int(width * SS), joint="curve")
    r = width * SS / 2
    for x, y in (pts[0], pts[-1]):
        d.ellipse((x - r, y - r, x + r, y + r), fill=color)


def poly(d, pts, fill, outline=None, owidth=1.0):
    P = [(x * SS, y * SS) for x, y in pts]
    d.polygon(P, fill=fill)
    if outline:
        d.line(P + [P[0]], fill=outline, width=int(owidth * SS), joint="curve")


def bez(p0, p1, p2, p3, n=18):
    out = []
    for i in range(n + 1):
        t = i / n
        a, b, c, e = (1 - t) ** 3, 3 * (1 - t) ** 2 * t, 3 * (1 - t) * t ** 2, t ** 3
        out.append((a * p0[0] + b * p1[0] + c * p2[0] + e * p3[0], a * p0[1] + b * p1[1] + c * p2[1] + e * p3[1]))
    return out


def mirror(pts, cx=32.0):
    return [(2 * cx - x, y) for x, y in pts]


# ---------------------------------------------------------------- ribbon

def ribbon(kind):
    """kind: 'L', 'M' or 'R'. Parchment with a deckled top and bottom edge, a double ink rule inside each edge, a mottled grain.
    The middle repeats sideways without a seam: its grain and edges depend only on x modulo the cell width."""
    W = CELL * SS
    img = Image.new("RGBA", (W, W), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    top, bot = 3 * SS, 61 * SS
    # deckle: the same offsets at x and x + CELL for the middle so it tiles
    off_top = [rng.uniform(-1.2, 1.2) * SS for _ in range(CELL)]
    off_bot = [rng.uniform(-1.2, 1.2) * SS for _ in range(CELL)]
    if kind == "M":
        off_top[-1] = off_top[0]
        off_bot[-1] = off_bot[0]
    for x in range(CELL):
        x0 = x * SS
        d.rectangle((x0, top + off_top[x], x0 + SS, bot + off_bot[x]), fill=PARCH)
    # grain: soft blotches, wrapped for the middle
    grain = Image.new("RGBA", (W, W), (0, 0, 0, 0))
    gd = ImageDraw.Draw(grain)
    for _ in range(90):
        cx, cy = rng.uniform(0, W), rng.uniform(top, bot)
        r = rng.uniform(2, 9) * SS
        a = rng.randint(10, 34)
        for wx in ((0, -W, W) if kind == "M" else (0,)):
            gd.ellipse((cx + wx - r, cy - r, cx + wx + r, cy + r), fill=PARCH_DARK[:3] + (a,))
    grain = grain.filter(ImageFilter.GaussianBlur(3 * SS))
    mask = Image.new("L", (W, W), 0)
    ImageDraw.Draw(mask).rectangle((0, top - 2 * SS, W, bot + 2 * SS), fill=255)
    base = img.copy()
    img.alpha_composite(grain)
    img.putalpha(Image.composite(base.getchannel("A"), Image.new("L", (W, W), 0), mask))
    d = ImageDraw.Draw(img)
    # the double rule: a fine line near each edge, a heavier one inside it (seamless: straight, same y everywhere)
    for y, w in ((8, 0.7), (10.6, 1.4), (53.4, 1.4), (56, 0.7)):
        x_from = 6 * SS if kind == "L" else 0
        x_to = (W - 6 * SS) if kind == "R" else W
        d.line((x_from, y * SS, x_to, y * SS), fill=INK, width=int(w * SS))
    # end caps: the rules turn down the end in one stroke
    if kind in ("L", "R"):
        x = 6 * SS if kind == "L" else W - 6 * SS
        d.line((x, 8 * SS, x, 56 * SS), fill=INK, width=int(0.9 * SS))
        d.line((x + (3 if kind == "L" else -3) * SS, 10.6 * SS, x + (3 if kind == "L" else -3) * SS, 53.4 * SS), fill=INK, width=int(1.4 * SS))
    return down(img)


def white_cell():
    return Image.new("RGBA", (CELL, CELL), (255, 255, 255, 255))


def rosette():
    img = canvas()
    d = ImageDraw.Draw(img)
    cx = cy = 32.0
    for k in range(8):
        a = k * math.pi / 4
        px, py = cx + 15 * math.cos(a), cy + 15 * math.sin(a)
        r = 8
        d.ellipse(((px - r) * SS, (py - r) * SS, (px + r) * SS, (py + r) * SS), fill=GOLD, outline=INK, width=int(1.2 * SS))
    d.ellipse(((cx - 8) * SS, (cy - 8) * SS, (cx + 8) * SS, (cy + 8) * SS), fill=RED, outline=INK, width=int(1.2 * SS))
    return down(img)


# ---------------------------------------------------------------- the marks

def fleur():
    """Gold fleur-de-lis with an ink outline: the middle petal, two curled side petals, a band, a foot."""
    img = canvas()
    d = ImageDraw.Draw(img)
    mid = bez((32, 4), (44, 16), (40, 34), (32, 40), 14) + bez((32, 40), (24, 34), (20, 16), (32, 4), 14)
    right = bez((33, 38), (50, 36), (60, 24), (54, 12), 14) + bez((54, 12), (52, 24), (44, 30), (33, 30), 10)
    left = mirror(right)
    for pts in (mid, right, left):
        poly(d, pts, GOLD, INK, 1.5)
    poly(d, [(22, 41), (42, 41), (42, 47), (22, 47)], GOLD, INK, 1.5)
    poly(d, [(26, 47), (38, 47), (35, 60), (29, 60)], GOLD, INK, 1.5)
    stroke(d, [(32, 8), (32, 36)], 1.0, GOLD_DARK, 0.5)
    return down(img)


def cross():
    """A cross pattee in red ink, the traditional mark for the east."""
    img = canvas()
    d = ImageDraw.Draw(img)
    arm = lambda a: [(32 + 4 * math.cos(a + math.pi / 2), 32 + 4 * math.sin(a + math.pi / 2)),
                     (32 + 26 * math.cos(a) + 11 * math.cos(a + math.pi / 2), 32 + 26 * math.sin(a) + 11 * math.sin(a + math.pi / 2)),
                     (32 + 26 * math.cos(a) - 11 * math.cos(a + math.pi / 2), 32 + 26 * math.sin(a) - 11 * math.sin(a + math.pi / 2)),
                     (32 + 4 * math.cos(a - math.pi / 2), 32 + 4 * math.sin(a - math.pi / 2))]
    for k in range(4):
        poly(d, [jit(p, 0.6) for p in arm(k * math.pi / 2)], RED, INK, 1.4)
    d.ellipse((26 * SS, 26 * SS, 38 * SS, 38 * SS), fill=GOLD, outline=INK, width=int(1.2 * SS))
    return down(img)


def letter(ch):
    img = canvas()
    d = ImageDraw.Draw(img)
    w = 5.0
    if ch == "S":
        pts = bez((46, 14), (30, 4), (14, 14), (22, 28), 12) + bez((22, 28), (30, 36), (50, 40), (42, 52), 12)[1:] + bez((42, 52), (36, 62), (18, 58), (14, 50), 8)[1:]
        stroke(d, pts, w, INK, 0.8)
    elif ch == "W":
        stroke(d, [(8, 12), (19, 54), (32, 24), (45, 54), (56, 12)], w, INK, 0.9)
    return down(img)


def sun():
    img = canvas()
    d = ImageDraw.Draw(img)
    cx = cy = 32.0
    for k in range(12):
        a = k * math.pi / 6
        r_out = 28 if k % 2 == 0 else 22
        a0, a1 = a - 0.16, a + 0.16
        poly(d, [(cx + 13 * math.cos(a0), cy + 13 * math.sin(a0)), (cx + r_out * math.cos(a), cy + r_out * math.sin(a)),
                 (cx + 13 * math.cos(a1), cy + 13 * math.sin(a1))], GOLD, INK, 1.1)
    d.ellipse(((cx - 13) * SS, (cy - 13) * SS, (cx + 13) * SS, (cy + 13) * SS), fill=GOLD, outline=INK, width=int(1.6 * SS))
    stroke(d, [(27, 29), (28, 29)], 1.8, INK, 0.2)
    stroke(d, [(36, 29), (37, 29)], 1.8, INK, 0.2)
    stroke(d, [(28, 37), (32, 39), (36, 37)], 1.1, INK, 0.3)
    return down(img)


def moon():
    img = canvas()
    d = ImageDraw.Draw(img)
    disc = Image.new("L", (CELL * SS, CELL * SS), 0)
    ImageDraw.Draw(disc).ellipse((10 * SS, 8 * SS, 54 * SS, 56 * SS), fill=255)
    bite = Image.new("L", (CELL * SS, CELL * SS), 0)
    ImageDraw.Draw(bite).ellipse((24 * SS, 2 * SS, 66 * SS, 52 * SS), fill=255)
    crescent = Image.composite(Image.new("L", disc.size, 0), disc, bite)
    fill = Image.new("RGBA", disc.size, SILVER)
    img.paste(fill, (0, 0), crescent)
    edge = crescent.filter(ImageFilter.MaxFilter(2 * SS + 1))
    outline = Image.new("RGBA", disc.size, INK)
    ring = Image.composite(edge, Image.new("L", disc.size, 0), Image.eval(crescent, lambda v: 255 - v))
    img.paste(outline, (0, 0), ring)
    return down(img)


def pointer():
    """The lubber mark: a red-ink triangle, tip down."""
    img = canvas()
    d = ImageDraw.Draw(img)
    poly(d, [(14, 8), (50, 8), (32, 58)], RED, INK, 2.0)
    stroke(d, [(32, 14), (32, 46)], 1.0, (200, 120, 96, 255), 0.3)
    return down(img)


def needle():
    img = canvas()
    d = ImageDraw.Draw(img)
    poly(d, [(32, 4), (42, 32), (22, 32)], RED, INK, 1.5)
    poly(d, [(32, 60), (42, 32), (22, 32)], SILVER, INK, 1.5)
    d.ellipse((28 * SS, 28 * SS, 36 * SS, 36 * SS), fill=GOLD, outline=INK, width=int(1.2 * SS))
    return down(img)


def build():
    atlas = Image.new("RGBA", (CELL * COLS, CELL * ROWS), (0, 0, 0, 0))
    cells = {
        (0, 0): ribbon("L"), (1, 0): ribbon("M"), (2, 0): ribbon("R"), (3, 0): white_cell(), (4, 0): rosette(),
        (0, 1): fleur(), (1, 1): cross(), (2, 1): letter("S"), (3, 1): letter("W"), (4, 1): sun(), (5, 1): moon(),
        (6, 1): pointer(), (7, 1): needle(),
    }
    for (cx, cy), im in cells.items():
        atlas.paste(im, (cx * CELL, cy * CELL))
    return atlas


def write_dds(img, path):
    """An uncompressed 32-bit BGRA DDS (the engine's own loader reads it), written by hand so the Pillow version does not matter."""
    w, h = img.size
    bgra = bytearray()
    for r, g, b, a in img.getdata():
        bgra += bytes((b, g, r, a))
    DDSD = 0x1 | 0x2 | 0x4 | 0x8 | 0x1000      # caps, height, width, pitch, pixelformat
    hdr = bytearray(b"DDS ")
    hdr += (124).to_bytes(4, "little") + DDSD.to_bytes(4, "little") + h.to_bytes(4, "little") + w.to_bytes(4, "little")
    hdr += (w * 4).to_bytes(4, "little") + (0).to_bytes(4, "little") + (1).to_bytes(4, "little") + bytes(44)
    hdr += (32).to_bytes(4, "little") + (0x41).to_bytes(4, "little") + (0).to_bytes(4, "little") + (32).to_bytes(4, "little")
    hdr += (0xFF0000).to_bytes(4, "little") + (0xFF00).to_bytes(4, "little") + (0xFF).to_bytes(4, "little") + (0xFF000000).to_bytes(4, "little")
    hdr += (0x1000).to_bytes(4, "little") + bytes(16)
    with open(path, "wb") as f:
        f.write(bytes(hdr) + bytes(bgra))


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    out_dir = os.path.normpath(os.path.join(here, "..", "..", "CalradiaWorldEngine", "GUI", "CompassTextures"))
    os.makedirs(out_dir, exist_ok=True)
    atlas = build()
    png = os.path.join(out_dir, "cwe_compass_atlas_v1.png")
    atlas.save(png, optimize=True)
    write_dds(atlas, os.path.join(out_dir, "cwe_compass_atlas_v1.dds"))
    # checks the build would otherwise hit in the game: size, an opaque white cell, a transparent empty cell, glyph cells that are not empty
    assert atlas.size == (CELL * COLS, CELL * ROWS), atlas.size
    assert atlas.getpixel((3 * CELL + 32, 32)) == (255, 255, 255, 255)
    assert atlas.getpixel((6 * CELL + 32, 32))[3] == 0, "an empty cell is not empty"
    for cx, cy in ((0, 1), (1, 1), (2, 1), (3, 1), (4, 1), (5, 1), (6, 1), (7, 1), (0, 0), (1, 0), (2, 0), (4, 0)):
        box = atlas.crop((cx * CELL, cy * CELL, (cx + 1) * CELL, (cy + 1) * CELL))
        assert box.getchannel("A").getbbox() is not None, f"cell {cx},{cy} is blank"
    print(f"wrote {png} ({os.path.getsize(png)} bytes) and the .dds")
    return 0


if __name__ == "__main__":
    sys.exit(main())
