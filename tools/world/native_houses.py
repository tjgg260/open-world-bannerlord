"""How many houses each settlement's native scene shows (R-122, the households cause): the harvested boxes (native_boxes_cwe_world.tsv), a
house mesh 4.5-35 m across and over 3 m high, parts within 6 m one building. A settlement that was not harvested has no row.

    python -I native_houses.py <native_boxes_cwe_world.tsv> <out native_houses.tsv> [settlement ids file]"""
import collections
import re
import sys

NAME = re.compile(r'house|hut_|_hut|longhouse|yurt|cottage|villa(?!ge)')


def count(path):
    B = collections.defaultdict(list)
    for l in open(path, encoding='utf-8', errors='replace'):
        q = l.rstrip('\n').split('\t')
        if len(q) < 8 or not NAME.search(q[1]):
            continue
        try:
            x0, y0, z0, x1, y1, z1 = (float(v) for v in q[2:8])
        except ValueError:
            continue
        if 4.5 < x1 - x0 < 35 and 4.5 < y1 - y0 < 35 and z1 - z0 > 3.0:
            B[q[0]].append(((x1 - x0) * (y1 - y0), (x0 + x1) / 2, (y0 + y1) / 2))
    out = {}
    for s, v in B.items():
        keep = []
        for a, x, y in sorted(v, reverse=True):
            if all((x - u) ** 2 + (y - w) ** 2 > 36.0 for u, w in keep):
                keep.append((x, y))
        out[s] = len(keep)
    return out


def read(path):
    return {c[0]: int(c[1]) for c in (l.rstrip('\n').split('\t') for l in open(path, encoding='utf-8')) if len(c) > 1 and not c[0].startswith('#')}


if __name__ == '__main__':
    n = count(sys.argv[1])
    with open(sys.argv[2], 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('# settlement\thouses its native scene shows (native_houses.py)\n' + ''.join(f'{s}\t{k}\n' for s, k in sorted(n.items())))
    print(len(n), 'settlements')
