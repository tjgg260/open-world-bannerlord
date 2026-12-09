"""A contact sheet of preview PNGs (a folder of them, or listed files), labelled with their names, three a row.
    python -I tools/world/preview/contact.py <folder or png ...> --out sheet.jpg [--cols 3] [--width 480]
preview.py --spots calls sheet() itself (labels: the spot name and its exposed share)."""
import argparse
import glob
import os

from PIL import Image, ImageDraw


def sheet(files, out, cols=3, width=480, labels=None):
    """files -> one labelled JPEG at out. labels default to the file names without .png."""
    ims = [Image.open(f).convert('RGB') for f in files]
    if labels is None:
        labels = [os.path.splitext(os.path.basename(f))[0] for f in files]
    w = width
    h = max(int(im.height * w / im.width) for im in ims)
    rows = (len(ims) + cols - 1) // cols
    sh = Image.new('RGB', (cols * w, rows * (h + 18)), (24, 24, 24))
    d = ImageDraw.Draw(sh)
    for k, (lab, im) in enumerate(zip(labels, ims)):
        x, y = (k % cols) * w, (k // cols) * (h + 18)
        sh.paste(im.resize((w, int(im.height * w / im.width))), (x, y + 18))
        d.text((x + 4, y + 3), lab, fill=(235, 235, 235))
    os.makedirs(os.path.dirname(os.path.abspath(out)) or '.', exist_ok=True)
    sh.save(out, quality=88)
    return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('src', nargs='+'); ap.add_argument('--out', required=True)
    ap.add_argument('--cols', type=int, default=3); ap.add_argument('--width', type=int, default=480)
    a = ap.parse_args()
    files = []
    for s in a.src:
        files += sorted(glob.glob(os.path.join(s, '*.png'))) if os.path.isdir(s) else [s]
    sheet(files, a.out, a.cols, a.width)
    print(f'contact sheet: {len(files)} shots -> {a.out}')


if __name__ == '__main__':
    main()
