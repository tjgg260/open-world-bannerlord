"""Contact sheets of set 2's previews, by group, into the repo's previews/ folder (JPEG, captioned):

    python -I set2_sheet.py [<processed root>]
"""
import os
import sys

from PIL import Image, ImageDraw

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = sys.argv[1] if len(sys.argv) > 1 else 'C:/Users/tjgg2/cwe_asset_sources/processed_set2'
rows = [l.rstrip('\n').split('\t') for l in open(os.path.join(OUT, 'set2_manifest.tsv'), encoding='utf-8')][1:]
groups = {}
for r in rows:
    groups.setdefault(r[1], []).append(r)
os.makedirs(os.path.join(HERE, 'previews'), exist_ok=True)
W, H, COLS = 320, 240, 5
for g, items in groups.items():
    n = len(items)
    sheet = Image.new('RGB', (W * min(n, COLS), (H + 34) * ((n + COLS - 1) // COLS)), (40, 40, 40))
    dr = ImageDraw.Draw(sheet)
    for i, r in enumerate(items):
        x, y = (i % COLS) * W, (i // COLS) * (H + 34)
        p = os.path.join(OUT, r[0], r[0] + '_preview.png')
        if os.path.exists(p):
            sheet.paste(Image.open(p).convert('RGB').resize((W, H), Image.LANCZOS), (x, y))
        dr.text((x + 4, y + H + 2), r[0], fill=(255, 255, 255))
        dr.text((x + 4, y + H + 17), f'{r[3]} m  LOD0 {r[6].split("/")[0]}  {"body" if r[7] else ""}', fill=(190, 190, 190))
    sheet.save(os.path.join(HERE, 'previews', f'set2_{g}.jpg'), quality=85)
    print(f'previews/set2_{g}.jpg: {n}')
