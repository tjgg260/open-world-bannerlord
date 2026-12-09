"""R-152 the boredom count: draw a ride's "boredom:" lines as a map PNG.

The ride word "boredom" (CalradiaWorldEngine/src/Gameplay/Tests/BoredomCount.cs) logs, into autotest_result.txt:
  boredom: place <settlement id> <x> <y>            settlements within 4 km of the start
  boredom: at <t> <x> <y> <ridden m>                the rider every 10 s
  boredom: ev <t> <x> <y> <kind> <what...>          an interesting thing met (person, roadside, animal, sound, crest, sight)
  boredom: gap <s> s from <t> at <x> <y> <ridden> after <kind>   each gap over 90 s
  boredom: <n> interesting things over ...           the summary
Scene metres, north up (+y). The map shows the ride (grey), the gaps over 90 s in red with their length at their start, the
events coloured by kind and the settlements.

  python -I tools/boredom_map.py <autotest_result.txt> --out boredom_map.png
Exit 0 with the map written; 2 when the file has no "boredom:" track lines.
"""
import argparse
import re
import sys

from PIL import Image, ImageDraw, ImageFont

KIND_COLOURS = {
    'person': (40, 110, 220),
    'roadside': (150, 60, 200),
    'animal': (30, 150, 60),
    'sound': (230, 150, 20),
    'crest': (120, 90, 50),
    'sight': (0, 170, 190),
}

RE_PLACE = re.compile(r'boredom: place (\S+) (-?\d+) (-?\d+)')
RE_AT = re.compile(r'boredom: at (\d+) (-?\d+) (-?\d+) (\d+)')
RE_EV = re.compile(r'boredom: ev (\d+) (-?\d+) (-?\d+) (\S+) ?(.*)$')
RE_GAP = re.compile(r'boredom: gap (\d+) s from (\d+) at (-?\d+) (-?\d+) (\d+) after (.+)$')
RE_SUM = re.compile(r'boredom: (\d+ interesting things over .*)$')


def parse(lines):
    r = {'places': [], 'track': [], 'events': [], 'gaps': [], 'summary': ''}
    for line in lines:
        if 'boredom:' not in line:
            continue
        m = RE_PLACE.search(line)
        if m:
            r['places'].append((m.group(1), float(m.group(2)), float(m.group(3))))
            continue
        m = RE_AT.search(line)
        if m:
            r['track'].append(tuple(float(v) for v in m.groups()))
            continue
        m = RE_EV.search(line)
        if m:
            r['events'].append((float(m.group(1)), float(m.group(2)), float(m.group(3)), m.group(4), m.group(5).strip()))
            continue
        m = RE_GAP.search(line)
        if m:
            r['gaps'].append((float(m.group(1)), float(m.group(2)), float(m.group(3)), float(m.group(4)), float(m.group(5)), m.group(6).strip()))
            continue
        m = RE_SUM.search(line)
        if m:
            r['summary'] = m.group(1)
    return r


def draw(r, out, width=1600, margin_m=250.0):
    xs = [p[1] for p in r['track']] + [e[1] for e in r['events']] + [p[1] for p in r['places']]
    ys = [p[2] for p in r['track']] + [e[2] for e in r['events']] + [p[2] for p in r['places']]
    x0, x1 = min(xs) - margin_m, max(xs) + margin_m
    y0, y1 = min(ys) - margin_m, max(ys) + margin_m
    scale = width / max(1.0, x1 - x0)
    head = 70
    height = int((y1 - y0) * scale) + head
    img = Image.new('RGB', (width, height), (245, 242, 232))
    d = ImageDraw.Draw(img)
    font = ImageFont.load_default()

    def px(x, y):
        return ((x - x0) * scale, head + (y1 - y) * scale)

    # 1 km grid
    k = 1000.0
    gx = (int(x0 // k) + 1) * k
    while gx < x1:
        d.line([px(gx, y0), px(gx, y1)], fill=(225, 222, 210))
        gx += k
    gy = (int(y0 // k) + 1) * k
    while gy < y1:
        d.line([px(x0, gy), px(x1, gy)], fill=(225, 222, 210))
        gy += k

    track = sorted(r['track'])
    if len(track) > 1:
        d.line([px(p[1], p[2]) for p in track], fill=(150, 150, 150), width=3)
    # the stretches inside a gap over 90 s, in red
    for g in r['gaps']:
        secs, start = g[0], g[1]
        seg = [(g[2], g[3])] + [(p[1], p[2]) for p in track if start <= p[0] <= start + secs]
        if len(seg) > 1:
            d.line([px(x, y) for x, y in seg], fill=(215, 40, 40), width=5)
    for name, x, y in r['places']:
        cx, cy = px(x, y)
        d.rectangle([cx - 5, cy - 5, cx + 5, cy + 5], fill=(60, 60, 60))
        d.text((cx + 8, cy - 6), name, fill=(40, 40, 40), font=font)
    for t, x, y, kind, what in r['events']:
        cx, cy = px(x, y)
        c = KIND_COLOURS.get(kind, (0, 0, 0))
        d.ellipse([cx - 4, cy - 4, cx + 4, cy + 4], fill=c)
    for g in r['gaps']:
        cx, cy = px(g[2], g[3])
        d.ellipse([cx - 11, cy - 11, cx + 11, cy + 11], outline=(215, 40, 40), width=3)
        d.text((cx + 14, cy + 4), f'{g[0]:.0f} s', fill=(190, 20, 20), font=font)

    d.rectangle([0, 0, width, head - 8], fill=(255, 255, 255))
    d.text((10, 8), 'R-152 boredom count: ' + (r['summary'] or f"{len(r['events'])} events"), fill=(0, 0, 0), font=font)
    lx = 10
    for kind, c in KIND_COLOURS.items():
        d.ellipse([lx, 34, lx + 10, 44], fill=c)
        d.text((lx + 14, 32), kind, fill=(0, 0, 0), font=font)
        lx += 100
    d.line([lx, 39, lx + 30, 39], fill=(215, 40, 40), width=5)
    d.text((lx + 36, 32), 'gap over 90 s (circle: where it starts)', fill=(0, 0, 0), font=font)
    d.text((width - 260, 32), f'north up; grid 1 km; x {x0:.0f}..{x1:.0f}, y {y0:.0f}..{y1:.0f}', fill=(90, 90, 90), font=font)
    img.save(out)
    return img.size


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument('result', help='autotest_result.txt (or cwe_log.txt) of a ride with the "boredom" word')
    ap.add_argument('--out', default='boredom_map.png')
    ap.add_argument('--width', type=int, default=1600)
    a = ap.parse_args(argv)
    with open(a.result, encoding='utf-8', errors='replace') as f:
        r = parse(f)
    if not r['track']:
        print(f'{a.result}: no "boredom: at" lines (was the word on the ride?)')
        return 2
    size = draw(r, a.out, a.width)
    print(f"{a.out}: {size[0]}x{size[1]}, {len(r['track'])} track points, {len(r['events'])} events, {len(r['gaps'])} gaps over 90 s")
    if r['summary']:
        print(r['summary'])
    for g in r['gaps']:
        print(f'  gap {g[0]:.0f} s from {g[1]:.0f} s at ({g[2]:.0f}, {g[3]:.0f}), {g[4]:.0f} m ridden, after {g[5]}')
    return 0


if __name__ == '__main__':
    sys.exit(main())
