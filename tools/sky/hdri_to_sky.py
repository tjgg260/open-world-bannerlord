"""A 360 HDRI (Radiance .hdr, e.g. a Poly Haven "puresky") made into a skybox panorama of ours (tools/design/OWN_SKY.md).

    python -I tools/sky/hdri_to_sky.py --hdr <file.hdr> --out CalradiaWorldEngine/RuntimeAssets/sky --name cwe_sky_k48

1. Reads the .hdr (RGBE, run-length rows) into linear float RGB.
2. Remaps it to the skybox shader's layout: engine column u_e samples the source (Blender/Poly Haven convention) at
   (1.5 - u_e) mod 1, zenith on the top row in both. Without this the sky shows mirrored.
3. Finds the sun (the brightest blob) and removes its disc: pixels above --sun-clip x the glow ring round it are replaced by
   that ring's level, so only the glow stays. The engine draws the disc itself at the live sun direction (skybox.rsh); a
   panorama with its own would show two suns.
4. Scales the sky so its mean over the upper hemisphere is --mean (the level native's photo sky is drawn at; measured by
   the spike, OWN_SKY.md), resizes to --width, writes <name>.dds (RGBA16F) and <name>.json beside it:
   {"sun_angle_deg": the sun's math angle (atan2(y, x), x east, y north) at skybox rotation 0, "sun_elevation_deg"}, which
   OwnSky reads to turn the panorama so its glow sits on the engine's sun (sky_own_follow_sun).
"""
import argparse
import json
import os
import re

import numpy as np
from PIL import Image

import sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))   # (python -I leaves the script folder off the path)
import make_sky  # noqa: E402


def read_hdr(path):
    with open(path, "rb") as f:
        data = f.read()
    end = data.index(b"\n\n")
    header = data[:end].decode("latin-1")
    rest = data[end + 2:]
    nl = rest.index(b"\n")
    m = re.match(r"-Y (\d+) \+X (\d+)", rest[:nl].decode("latin-1"))
    if not m:
        raise ValueError(f"unsupported resolution line {rest[:nl]!r}")
    h, w = int(m.group(1)), int(m.group(2))
    buf = np.frombuffer(rest[nl + 1:], dtype=np.uint8)
    out = np.empty((h, w, 4), dtype=np.uint8)
    pos = 0
    for y in range(h):
        if buf[pos] == 2 and buf[pos + 1] == 2 and (int(buf[pos + 2]) << 8 | int(buf[pos + 3])) == w:
            pos += 4
            for c in range(4):
                x = 0
                row = out[y, :, c]
                while x < w:
                    n = int(buf[pos]); pos += 1
                    if n > 128:
                        n -= 128
                        row[x:x + n] = buf[pos]; pos += 1
                    else:
                        row[x:x + n] = buf[pos:pos + n]; pos += n
                    x += n
        else:   # flat (old) format
            out[y] = buf[pos:pos + w * 4].reshape(w, 4); pos += w * 4
    e = out[..., 3].astype(np.int32)
    scale = np.where(e > 0, np.ldexp(1.0, e - 136), 0.0)
    rgb = out[..., :3].astype(np.float64) * scale[..., None]
    if "exposure" in header.lower():
        pass   # Radiance EXPOSURE lines only describe the data; Poly Haven's are 1
    return rgb.astype(np.float32)


def to_engine_layout(src):
    h, w, _ = src.shape
    cols = (np.floor(((1.5 - (np.arange(w) + 0.5) / w) % 1.0) * w)).astype(np.int64) % w
    return src[:, cols, :]


def luminance(c):
    return 0.2126 * c[..., 0] + 0.7152 * c[..., 1] + 0.0722 * c[..., 2]


def find_and_remove_sun(img, clip):
    h, w, _ = img.shape
    lum = luminance(img)
    j, i = np.unravel_index(np.argmax(lum[: h // 2]), (h // 2, w))   # above the horizon (a pure sky mirrors the sun below)
    peak = float(lum[j, i])
    # Direction of every pixel (engine layout, rotation 0): math angle a = 2 pi u - pi, polar = pi v.
    v = (np.arange(h) + 0.5) / h
    u = (np.arange(w) + 0.5) / w
    pol = np.pi * v[:, None]
    a = 2 * np.pi * u[None, :] - np.pi
    d = np.stack([np.cos(a) * np.sin(pol), np.sin(a) * np.sin(pol), np.cos(pol) * np.ones_like(a)], axis=-1)
    s = d[j, i]
    cosang = d @ s
    ang = np.degrees(np.arccos(np.clip(cosang, -1, 1)))
    ring = (ang > 3.0) & (ang < 5.0)
    ring_level = float(np.median(lum[ring])) if ring.any() else peak
    # The disc and its blooming core: everything within 3 degrees brighter than clip x the ring, flattened to a smooth
    # cone that meets the ring (keeps the glow's shape, drops the disc).
    core = (ang <= 3.0) & (lum > ring_level * clip)
    if core.any():
        target = ring_level * (1.0 + (clip - 1.0) * np.clip(1.0 - ang / 3.0, 0, 1))
        k = np.where(core, target / np.maximum(lum, 1e-9), 1.0)
        img = img * k[..., None]
    angle = float(np.degrees(np.arctan2(s[1], s[0])))
    elev = float(np.degrees(np.arcsin(np.clip(s[2], -1, 1))))
    return img, angle, elev, peak, ring_level, int(core.sum())


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--hdr", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--name", required=True)
    ap.add_argument("--width", type=int, default=4096)
    ap.add_argument("--mean", type=float, default=0.45, help="mean linear value over the upper hemisphere after scaling")
    ap.add_argument("--sun-clip", type=float, default=2.0)
    ap.add_argument("--keep-below", action="store_true", help="keep the source's lower hemisphere (default: the horizon row repeated)")
    a = ap.parse_args()
    src = read_hdr(a.hdr)
    img = to_engine_layout(src)
    img, angle, elev, peak, ring, n = find_and_remove_sun(img, a.sun_clip)
    h, w, _ = img.shape
    if not a.keep_below:
        # Below the horizon: the horizon row repeated, as native's dome skies do (skybox.rsh clamps type 0 there). A pure
        # sky's lower half is a blurred mirror of the sky with the sun's reflection in it.
        img[h // 2:] = img[h // 2 - 1][None, :, :]
    upper = img[: h // 2]
    m = float(luminance(upper).mean())
    img = img * (a.mean / max(m, 1e-9))
    if w != a.width:
        chans = [np.asarray(Image.fromarray(img[..., c].astype(np.float32), mode="F").resize((a.width, a.width // 2), Image.LANCZOS)) for c in range(3)]
        img = np.stack(chans, axis=-1)
    img = np.maximum(img, 0)
    hh, ww, _ = img.shape
    rgba = np.concatenate([img, np.ones((hh, ww, 1), np.float32)], axis=2)
    os.makedirs(a.out, exist_ok=True)
    make_sky.write_dds(os.path.join(a.out, a.name + ".dds"), rgba, 10)
    meta = {"source": os.path.basename(a.hdr), "sun_angle_deg": round(angle, 3), "sun_elevation_deg": round(elev, 3),
            "scale": a.mean / max(m, 1e-9), "sun_peak": peak, "sun_ring": ring, "sun_pixels_flattened": n, "width": ww}
    with open(os.path.join(a.out, a.name + ".json"), "w", newline="\n") as f:
        json.dump(meta, f, indent=1)
    prev = np.clip(img / (1 + img) * 1.6, 0, 1) ** (1 / 2.2)
    Image.fromarray((prev * 255 + 0.5).astype(np.uint8)).resize((1024, 512)).save(os.path.join(a.out, a.name + ".png"))
    print(json.dumps(meta))


if __name__ == "__main__":
    main()
