"""Read-only: compare two AllocTrace dumps (alloc_trace_<tag>.txt): what grew between them, by allocating stack.
Usage: python -I tools/alloc_diff.py <before.txt> <after.txt> [min MB, default 8]"""
import re
import sys


def load(path):
    big, px, in_px = {}, {}, False
    for line in open(path, encoding='utf-8', errors='replace'):
        line = line.rstrip('\n')
        if line.startswith('== PhysX'):
            in_px = True
            continue
        if in_px:
            m = re.match(r'\s*(\d+) KB\s+(\d+) x\s+(.*)', line)
            if m:
                px[m.group(3)] = (int(m.group(1)) / 1024.0, int(m.group(2)))
        else:
            m = re.match(r'\s*(\d+) MB\s+(\d+) x\s+(.*)', line)
            if m:
                big[m.group(3)] = (float(m.group(1)), int(m.group(2)))
    return big, px


def show(name, a, b, least):
    rows = []
    for key in set(a) | set(b):
        mb0, n0 = a.get(key, (0.0, 0))
        mb1, n1 = b.get(key, (0.0, 0))
        if abs(mb1 - mb0) >= least:
            rows.append((mb1 - mb0, mb0, mb1, n0, n1, key))
    rows.sort(reverse=True)
    total0, total1 = sum(v[0] for v in a.values()), sum(v[0] for v in b.values())
    print(f'{name}: {total0:.0f} MB -> {total1:.0f} MB ({total1 - total0:+.0f}); {len(rows)} stacks changed by {least:g} MB or more')
    for d, mb0, mb1, n0, n1, key in rows[:40]:
        print(f'  {d:+8.0f} MB  {mb0:7.0f} -> {mb1:7.0f}  ({n0} -> {n1} blocks)  {key[:230]}')


def main():
    least = float(sys.argv[3]) if len(sys.argv) > 3 else 8.0
    a, apx = load(sys.argv[1])
    b, bpx = load(sys.argv[2])
    show('large blocks', a, b, least)
    show('PhysX', apx, bpx, max(1.0, least / 8))


if __name__ == '__main__':
    main()
