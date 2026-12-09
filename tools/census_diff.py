"""Read-only: compare two MemoryCensus files (memory_census_<tag>.txt): what grew between them.
Usage: python -I tools/census_diff.py <before.txt> <after.txt> [min MB, default 4]
Shows: the private total and size classes, the engine's memory categories, and reservations (by base address) that
appeared, went or changed by the floor or more. Numbers in the native / application statistics are compared line by line
where a line holds one number with a unit."""
import re
import sys


def load(path):
    sec, out = None, {'cat': {}, 'cls': {}, 'region': {}, 'stat': {}, 'total': None}
    for line in open(path, encoding='utf-8', errors='replace'):
        line = line.rstrip('\n')
        m = re.match(r'--- (\w+) ---', line)
        if m:
            sec = m.group(1)
            continue
        if sec == 'categories':
            m = re.match(r'category (\d+) (-?\d+)', line)
            if m:
                out['cat'][int(m.group(1))] = int(m.group(2))
        elif sec == 'private':
            m = re.match(r'private committed (\d+) MB in (\d+) reservations; images (\d+) MB; mapped (\d+) MB', line)
            if m:
                out['total'] = tuple(int(g) for g in m.groups())
            m = re.match(r'class (.+): (\d+) reservations, (\d+) MB', line)
            if m:
                out['cls'][m.group(1)] = (int(m.group(2)), int(m.group(3)))
            m = re.match(r'region ([0-9A-F]+) (\d+)', line)
            if m:
                out['region'][m.group(1)] = int(m.group(2))
        elif sec in ('native', 'application', 'gpu') and line.strip():
            out['stat'][f'{sec}: {re.sub(r"[-0-9.,]+", "#", line.strip())[:90]}'] = line.strip()
    return out


def main():
    if len(sys.argv) < 3:
        print(__doc__)
        return 2
    a, b = load(sys.argv[1]), load(sys.argv[2])
    least = float(sys.argv[3]) if len(sys.argv) > 3 else 4.0
    if a['total'] and b['total']:
        print(f"private committed {a['total'][0]} -> {b['total'][0]} MB ({b['total'][0] - a['total'][0]:+d}); "
              f"reservations {a['total'][1]} -> {b['total'][1]}; mapped {a['total'][3]} -> {b['total'][3]} MB")
    for k in b['cls']:
        n0, mb0 = a['cls'].get(k, (0, 0))
        n1, mb1 = b['cls'][k]
        print(f'  class {k:16s} {n0:6d} -> {n1:6d} reservations, {mb0:6d} -> {mb1:6d} MB ({mb1 - mb0:+d})')
    unit = 1 << 20
    rows = []
    for k in set(a['cat']) | set(b['cat']):
        d = b['cat'].get(k, 0) - a['cat'].get(k, 0)
        if d:
            rows.append((d, k))
    rows.sort(reverse=True)
    print(f'categories changed: {len(rows)} (raw engine units; MB if they are bytes)')
    for d, k in rows[:25]:
        print(f"  category {k:3d}: {a['cat'].get(k, 0)} -> {b['cat'].get(k, 0)} ({d:+d}; {d / unit:+.1f} MB if bytes)")
    grew = []
    for k in set(a['region']) | set(b['region']):
        d = (b['region'].get(k, 0) - a['region'].get(k, 0)) / unit
        if abs(d) >= least:
            grew.append((d, k))
    grew.sort(reverse=True)
    print(f'reservations of 1 MB+ changed by {least:g} MB or more: {len(grew)} (sum {sum(g[0] for g in grew):+.0f} MB)')
    for d, k in grew[:25]:
        print(f"  {k}: {a['region'].get(k, 0) / unit:8.1f} -> {b['region'].get(k, 0) / unit:8.1f} MB ({d:+.1f})")
    for d, k in grew[-10:] if len(grew) > 25 else []:
        print(f"  {k}: {a['region'].get(k, 0) / unit:8.1f} -> {b['region'].get(k, 0) / unit:8.1f} MB ({d:+.1f})")
    changed = [(k, a['stat'].get(k), v) for k, v in b['stat'].items() if a['stat'].get(k) != v]
    print(f'statistics lines changed: {len(changed)}')
    for k, v0, v1 in changed[:30]:
        print(f'  {v0}  ->  {v1}')
    return 0


if __name__ == '__main__':
    sys.exit(main())
