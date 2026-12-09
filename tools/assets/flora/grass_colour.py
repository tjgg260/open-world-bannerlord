"""The colour of native grass kinds' own textures (alpha-weighted mean sRGB of each summer variation's diffuse), brightest
yellow-green first, and the mean of named picture regions to set beside them:

    python -I tools/assets/flora/grass_colour.py <kind regex> [label=image:x0,y0,x1,y1 ...]   (a region in 0-1 of the picture)

Answers "is the dull green the light or the texture": a texture's own mean is what an albedo multiplier of 1 draws
before light; the engine's light and the terrain colour under it come on top."""
import os
import re
import sys
import tempfile

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import patch_data as pd  # noqa: E402


def main():
    pat = re.compile(sys.argv[1], re.I)
    packs, fk = pd.Packs(r'C:\Users\tjgg2\cwe_fb2\r127\flora_cache'), pd.kinds()
    rows = {}
    tmp = tempfile.mkdtemp()
    for kind, ss in fk.items():
        if not pat.search(kind):
            continue
        for parts, _ in ss.get('summer') or []:
          for mname, material in parts:
            t = packs.diffuse(material)
            if t and t not in rows:
                mean, cover = packs.texture_png(t, os.path.join(tmp, 't.png'), 512)
                rows[t] = (mean, cover, kind)
    def key(v):
        r, g, b = v[0]
        return -(g + 0.5 * r - b)          # bright and yellow-green first
    print('texture (a kind using it): mean sRGB, green over blue')
    for t, (mean, cover, kind) in sorted(rows.items(), key=lambda kv: key(kv[1])):
        print(f'  {t:34s} ({kind}): {mean[0]:.0f}, {mean[1]:.0f}, {mean[2]:.0f}   g/b {mean[1] / max(mean[2], 1):.2f}')
    for arg in sys.argv[2:]:
        label, rest = arg.split('=', 1)
        path, box = rest.rsplit(':', 1)
        x0, y0, x1, y1 = (float(v) for v in box.split(','))
        a = np.asarray(Image.open(path).convert('RGB'), np.float32)
        h, w = a.shape[:2]
        m = a[int(y0 * h):int(y1 * h), int(x0 * w):int(x1 * w)].reshape(-1, 3).mean(0)
        print(f'{label}: {m[0]:.0f}, {m[1]:.0f}, {m[2]:.0f}   g/b {m[1] / max(m[2], 1):.2f}')


if __name__ == '__main__':
    main()
