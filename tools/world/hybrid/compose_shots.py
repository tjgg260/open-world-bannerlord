r"""The hybrid pilot's screenshot sheets: per hour, one row per spot, today's approach (the twin, the second request line of
shots_<scene>.txt) on the left and the hybrid (the first) on the right, captioned with the spot and its note. Missing shots
are left grey.

    python -I compose_shots.py <module dir> <hybrid scene> <out dir>       -> hybrid_shots_<hour>.jpg
    python -I compose_shots.py <module dir> <hybrid scene> <out dir> <before scene> <spot,spot,...>
        -> before_after_<scene>.jpg: those spots at every hour, the earlier build's hybrid shot (shots_<before scene>.txt)
           on the left and this one's on the right"""
import os
import sys

from PIL import Image, ImageDraw

W, H = 960, 540


def _read(M, scene):
    lines = open(os.path.join(M, f'shots_{scene}.txt'), encoding='utf-8').read().splitlines()
    notes = {l.split(':', 1)[0]: l.split(':', 1)[1].strip() for l in lines[2:] if ':' in l}
    # Each spot's pair id per request line (shots_sargot.py: '<settlement>@<tag>'): line 0 the hybrid, line 1 the twin.
    ids = [{s: i for i, s, _ in (r.split(':') for r in lines[k].split(';') if r)} for k in (0, 1)]
    reqs = [r.split(':') for r in lines[0].split(';') if r]
    hours = sorted({int(float(h)) for _, _, h in reqs})
    spots = list(dict.fromkeys(s for _, s, _ in reqs))
    return notes, ids, hours, spots


def _paste(sheet, d, M, pid, s, h, x, y):
    p = os.path.join(M, 'screens', f'pair_{pid}_{s}_{h}_world.png')
    if os.path.exists(p):
        im = Image.open(p).convert('RGB')
        im.thumbnail((W, H))
        sheet.paste(im, (x, y))
    else:
        d.rectangle([x, y, x + W, y + H], fill=(80, 80, 80))
        d.text((x + 10, y + 12), f'missing: {os.path.basename(p)}', fill=(255, 200, 200))


def main(M, scene, out, before=None, only=None):
    notes, ids, hours, spots = _read(M, scene)
    os.makedirs(out, exist_ok=True)
    if before:
        b_notes, b_ids, _, _ = _read(M, before)
        want = [s for s in (only.split(',') if only else spots) if s in spots]
        rows = [(s, h) for s in want for h in hours]
        sheet = Image.new('RGB', (2 * W + 30, len(rows) * (H + 34) + 40), (24, 24, 24))
        d = ImageDraw.Draw(sheet)
        d.text((10, 10), f'Before / after -- left: {before}; right: {scene}', fill=(240, 240, 240))
        for r, (s, h) in enumerate(rows):
            y = 40 + r * (H + 34)
            d.text((10, y), f'{s} at {h:02d}:00 -- before: {b_notes.get(s, "")} | after: {notes.get(s, "")}', fill=(230, 230, 230))
            _paste(sheet, d, M, b_ids[0].get(s, '?'), s, h, 10, y + 18)
            _paste(sheet, d, M, ids[0].get(s, '?'), s, h, 20 + W, y + 18)
        path = os.path.join(out, f'before_after_{scene}.jpg')
        sheet.save(path, quality=86)
        print(path, sheet.size)
        return
    for h in hours:
        sheet = Image.new('RGB', (2 * W + 30, len(spots) * (H + 34) + 40), (24, 24, 24))
        d = ImageDraw.Draw(sheet)
        d.text((10, 10), f'Sargot pilot at {h:02d}:00 -- left: today\'s world (the twin); right: the hybrid ({scene})', fill=(240, 240, 240))
        for r, s in enumerate(spots):
            y = 40 + r * (H + 34)
            d.text((10, y), f'{s}: {notes.get(s, "")}', fill=(230, 230, 230))
            _paste(sheet, d, M, ids[1].get(s, '?'), s, h, 10, y + 18)
            _paste(sheet, d, M, ids[0].get(s, '?'), s, h, 20 + W, y + 18)
        path = os.path.join(out, f'hybrid_shots_{scene}_{h:02d}.jpg')
        sheet.save(path, quality=86)
        print(path, sheet.size)


if __name__ == '__main__':
    main(*sys.argv[1:6])
