"""Before / after / reference sheet: python -I sheet.py <out.jpg> <label=image> [...] (each scaled to 960 wide, two a row)"""
import sys
from PIL import Image, ImageDraw
items = [a.split('=', 1) for a in sys.argv[2:]]
W = 960
ims = []
for label, p in items:
    im = Image.open(p).convert('RGB')
    im = im.resize((W, round(im.height * W / im.width)))
    ImageDraw.Draw(im).rectangle((0, 0, 14 + 7 * len(label), 22), fill=(0, 0, 0))
    ImageDraw.Draw(im).text((6, 5), label, fill=(255, 255, 255))
    ims.append(im)
rows = [ims[i:i + 2] for i in range(0, len(ims), 2)]
H = sum(max(i.height for i in r) for r in rows)
sheet = Image.new('RGB', (2 * W, H), (30, 30, 30))
y = 0
for r in rows:
    for k, im in enumerate(r):
        sheet.paste(im, (k * W, y))
    y += max(i.height for i in r)
sheet.save(sys.argv[1], quality=88)
