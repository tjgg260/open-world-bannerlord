"""The reference levels for --hybrid-sea-guard, from a build log: one line per settlement, id <TAB> level offset (m) <TAB> 1 when that
build put "its water on the sea", else 0. The reference is today's world (g2), whose levels the hybrid's level decisions may not
drown below (look-qa A01, 2026-11-13: hideout_mountain_1 a lake at -44.1 m against g2's 5.7).

    python -I tools/world/sea_guard_ref.py <build log> <out.tsv>
"""
import re
import sys

LOG, OUT = sys.argv[1], sys.argv[2]
rx = re.compile(r'^settlement (\S+) \((\w+), [^)]*\):.*?level offset (-?[\d.]+) m( \(its water on the sea\))?')
rows = {}
for line in open(LOG, encoding='utf-8', errors='replace'):
    m = rx.match(line)
    if m:
        rows[m.group(1)] = (float(m.group(3)), 1 if m.group(4) else 0)
with open(OUT, 'w', encoding='utf-8', newline='\n') as fh:
    fh.write(f'# --hybrid-sea-guard reference levels from {LOG}: id, level offset m, its water on the sea (1/0)\n')
    for k in sorted(rows):
        fh.write(f'{k}\t{rows[k][0]:.3f}\t{rows[k][1]}\n')
print(f'{len(rows)} settlement levels ({sum(v[1] for v in rows.values())} with their water on the sea) -> {OUT}')
