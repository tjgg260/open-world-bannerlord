"""Compose the pair harness' halves: pair_<id>_<spot>_<hour>_native.png (left) and _world.png (right) into
pair_<id>_<spot>_<hour>.png with a 2 px divider and labels (Pillow).

  python -I tools/pairs/compose_pairs.py --screens <dir> [--out <dir>] [--only town_EN1:market:15;...]

Halves of different sizes are scaled to the native half's height. A missing half leaves a grey panel saying so, so
the user still sees which half failed.
"""
import argparse
import glob
import os
import re
import sys

from PIL import Image, ImageDraw, ImageFont

DIVIDER = 2
LABEL_H = 28


def label_font():
    for name in ('segoeui.ttf', 'arial.ttf', 'DejaVuSans.ttf'):
        try:
            return ImageFont.truetype(name, 18)
        except OSError:
            continue
    return ImageFont.load_default()


def compose(native_path, world_path, out_path, tag):
    font = label_font()
    native = Image.open(native_path).convert('RGB') if native_path and os.path.exists(native_path) else None
    world = Image.open(world_path).convert('RGB') if world_path and os.path.exists(world_path) else None
    ref = native or world
    if ref is None:
        return False
    w, h = ref.size
    panels = []
    for img, name in ((native, 'native'), (world, 'world')):
        if img is None:
            panel = Image.new('RGB', (w, h), (48, 48, 48))
            ImageDraw.Draw(panel).text((w // 2 - 80, h // 2), f'no {name} half', fill=(220, 220, 220), font=font)
        elif img.size != (w, h):
            panel = img.resize((round(img.width * h / img.height), h), Image.LANCZOS)
        else:
            panel = img
        panels.append(panel)
    total_w = panels[0].width + DIVIDER + panels[1].width
    out = Image.new('RGB', (total_w, h + LABEL_H), (16, 16, 16))
    out.paste(panels[0], (0, LABEL_H))
    out.paste(panels[1], (panels[0].width + DIVIDER, LABEL_H))
    draw = ImageDraw.Draw(out)
    draw.rectangle([panels[0].width, LABEL_H, panels[0].width + DIVIDER - 1, LABEL_H + h], fill=(255, 255, 255))
    draw.text((8, 5), f'native  {tag}', fill=(240, 240, 240), font=font)
    draw.text((panels[0].width + DIVIDER + 8, 5), f'open world  {tag}', fill=(240, 240, 240), font=font)
    out.save(out_path)
    return True


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--screens', required=True, help='folder holding the pair_*_native.png / _world.png halves')
    ap.add_argument('--out', default=None, help='output folder (default: the screens folder)')
    ap.add_argument('--only', default='', help="requests to compose, 'id:spot:hour;...' (default: every half found)")
    a = ap.parse_args()
    out_dir = a.out or a.screens
    os.makedirs(out_dir, exist_ok=True)
    stems = set()
    if a.only:
        for item in a.only.split(';'):
            f = item.split(':')
            if len(f) >= 3:
                stems.add(f'pair_{f[0]}_{f[1]}_{f[2]}')
    else:
        for p in glob.glob(os.path.join(a.screens, 'pair_*_native.png')) + glob.glob(os.path.join(a.screens, 'pair_*_world.png')):
            stems.add(re.sub(r'_(native|world)\.png$', '', os.path.basename(p)))
    made = 0
    for stem in sorted(stems):
        native = os.path.join(a.screens, stem + '_native.png')
        world = os.path.join(a.screens, stem + '_world.png')
        out = os.path.join(out_dir, stem + '.png')
        m = re.match(r'pair_(.+)_([^_]+)_([^_]+)$', stem)   # the settlement id may hold underscores (town_EN1)
        tag = f'{m.group(1)}  {m.group(2)}  {m.group(3)}:00' if m else stem
        if compose(native, world, out, tag):
            missing = [n for n, p in (('native', native), ('world', world)) if not os.path.exists(p)]
            print(f'{out}' + (f'  (missing: {", ".join(missing)})' if missing else ''))
            made += 1
        else:
            print(f'{stem}: neither half found', file=sys.stderr)
    print(f'{made} pair(s) composed into {out_dir}')
    return 0 if made else 1


if __name__ == '__main__':
    sys.exit(main())
