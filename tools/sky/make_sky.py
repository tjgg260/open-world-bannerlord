"""Our own sky panoramas as DDS for the skybox (tools/design/OWN_SKY.md; Gameplay/World/OwnSky.cs, sky_own=2).

    python -I tools/sky/make_sky.py --out CalradiaWorldEngine/RuntimeAssets/sky --sun-bearing 180 --sun-elevation 55

Writes, in the skybox shader's 360 layout (u = (atan2(y, x) + pi) / 2pi with x east and y north at skybox rotation 0,
v = acos(z) / pi, zenith at the top row):
  cwe_sky_noon.dds      RGBA16F (DXGI 10), linear: the HDR route a Poly Haven HDRI would take
  cwe_sky_noon_u8.dds   RGBA8 UNORM (DXGI 28), linear values
  cwe_sky_noon.png      a tonemapped preview (sRGB)
The sky is the same procedural one OwnSky.Procedural makes at runtime (gradient, glow round the sun, fbm cumulus), with
the sun at --sun-bearing (degrees clockwise from north) and --sun-elevation; the panorama carries no sun disc (the
engine draws its own at the live sun direction).
"""
import argparse
import json
import os
import struct

import numpy as np
from PIL import Image


def dds_header(w, h, dxgi, bpp):
    flags = 0x1 | 0x2 | 0x4 | 0x1000 | 0x8          # caps, height, width, pixelformat, pitch
    pf = struct.pack("<II4sIIIII", 32, 0x4, b"DX10", 0, 0, 0, 0, 0)
    hdr = struct.pack("<4sIIIIIII", b"DDS ", 124, flags, h, w, w * bpp, 0, 1) + b"\0" * 44 + pf
    hdr += struct.pack("<IIIII", 0x1000, 0, 0, 0, 0)
    hdr += struct.pack("<IIIII", dxgi, 3, 0, 1, 0)   # format, TEXTURE2D, misc, array size 1, alpha mode unknown
    return hdr


def write_dds(path, rgba, dxgi):
    h, w, _ = rgba.shape
    data = rgba.astype(np.float16) if dxgi == 10 else rgba.astype(np.uint8)
    with open(path, "wb") as f:
        f.write(dds_header(w, h, dxgi, data.itemsize * 4))
        f.write(np.ascontiguousarray(data).tobytes())


def hash2(x, y):
    h = (x.astype(np.int64) * 374761393 + y.astype(np.int64) * 668265263) & 0xFFFFFFFF
    h = ((h ^ (h >> 13)) * 1274126177) & 0xFFFFFFFF
    h ^= h >> 16
    return (h & 0xFFFFFF) / 16777215.0


def noise(x, y):
    xi, yi = np.floor(x), np.floor(y)
    fx, fy = x - xi, y - yi
    fx, fy = fx * fx * (3 - 2 * fx), fy * fy * (3 - 2 * fy)
    xi, yi = xi.astype(np.int64), yi.astype(np.int64)
    a, b, c, d = hash2(xi, yi), hash2(xi + 1, yi), hash2(xi, yi + 1), hash2(xi + 1, yi + 1)
    return a + (b - a) * fx + (c - a) * fy + (a - b - c + d) * fx * fy


def fbm(x, y, octaves):
    s, amp, norm = 0.0, 0.5, 0.0
    for _ in range(octaves):
        s = s + amp * noise(x, y)
        norm += amp
        x, y = x * 2.03 + 17.1, y * 2.03 + 9.7
        amp *= 0.5
    return s / norm


def smooth(e0, e1, x):
    t = np.clip((x - e0) / (e1 - e0), 0, 1)
    return t * t * (3 - 2 * t)


def procedural(w, h, sun, cover=0.45, dome=False):
    v = (np.arange(h) + 0.5) / h
    u = (np.arange(w) + 0.5) / w
    polar = v * np.pi * (0.5 if dome else 1.0)
    dz = np.cos(polar)[:, None] * np.ones((1, w))
    ring = np.sin(polar)[:, None]
    phi = u * 2 * np.pi - np.pi
    dx = np.cos(phi)[None, :] * ring
    dy = np.sin(phi)[None, :] * ring
    zen, hor, tint = np.array([0.10, 0.22, 0.52]), np.array([0.52, 0.62, 0.76]), np.array([1.0, 0.93, 0.80])
    cos_a = dx * sun[0] + dy * sun[1] + dz * sun[2]
    up = np.maximum(dz, 0)
    t = (1 - up) ** 3
    c = zen * (1 - t)[..., None] + hor * t[..., None]
    a = np.maximum(cos_a, 0)
    glow = 0.18 * a ** 6 + 0.55 * a ** 48 + 0.04 * t
    c = c + tint * glow[..., None]
    c = c * np.where(dz < 0, 1 - 0.35 * np.minimum(1, -dz * 4), 1)[..., None]
    k = 1 / np.maximum(dz, 0.06)
    px, py = dx * k * 2.2 + 11.3, dy * k * 2.2 + 7.1
    n = fbm(px, py, 5)
    thr = 1 - cover
    d = smooth(thr, thr + 0.22, n) * smooth(0.015, 0.18, dz) * (dz > 0.015)
    shade = 0.62 + 0.38 * fbm(px * 2.3 + 3.7, py * 2.3 + 1.9, 3)
    lit = 0.70 + 0.30 * a + 0.25 * max(sun[2], 0)
    cloud = np.array([0.92, 0.92, 0.93]) * (shade * lit)[..., None] + tint * (0.35 * a ** 12 * (1 - d))[..., None]
    c = c * (1 - d)[..., None] + cloud * d[..., None]
    return c


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", required=True)
    ap.add_argument("--name", default="cwe_sky_noon")
    ap.add_argument("--width", type=int, default=2048)
    ap.add_argument("--sun-bearing", type=float, default=180.0)
    ap.add_argument("--sun-elevation", type=float, default=55.0)
    ap.add_argument("--cover", type=float, default=0.45)
    a = ap.parse_args()
    b, e = np.radians(a.sun_bearing), np.radians(a.sun_elevation)
    sun = np.array([np.sin(b) * np.cos(e), np.cos(b) * np.cos(e), np.sin(e)])
    w, h = a.width, a.width // 2
    c = procedural(w, h, sun, a.cover)
    rgba = np.concatenate([c, np.ones((h, w, 1))], axis=2)
    os.makedirs(a.out, exist_ok=True)
    write_dds(os.path.join(a.out, a.name + ".dds"), rgba, 10)
    write_dds(os.path.join(a.out, a.name + "_u8.dds"), np.clip(rgba, 0, 1) * 255 + 0.5, 28)
    with open(os.path.join(a.out, a.name + ".json"), "w", newline="\n") as f:
        json.dump({"sun_angle_deg": round(float(np.degrees(np.arctan2(sun[1], sun[0]))), 3), "sun_elevation_deg": a.sun_elevation}, f)
    prev = np.clip(c / (1 + c) * 1.6, 0, 1) ** (1 / 2.2)
    Image.fromarray((prev * 255 + 0.5).astype(np.uint8)).save(os.path.join(a.out, a.name + ".png"))
    print(f"{a.name}: {w}x{h}, sun bearing {a.sun_bearing} elevation {a.sun_elevation}, mean {c.mean(axis=(0, 1))}, max {c.max():.3f}")


if __name__ == "__main__":
    main()
