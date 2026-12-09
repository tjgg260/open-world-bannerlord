"""Is the shipped agent-pool table (CalradiaWorldEngine/native_agentpool.txt, canon v1.5.5 RVAs) complete and right for
another build? Maps every canon site through an engine table and compares with a fresh scan of that build
(tools/re/gen_agentpool.py <dll> <out> --engine-map <table>): the same sites, field offsets, sizes, old values and rules.
A scan site the table lacks would leave a Mission access un-relaid (memory corruption at a raised cap); a table site the
scan lacks, or a value that differs, would make NativePatcher skip the patch (vanilla cap) or write the wrong place.
Usage: python -I check_agentpool.py <native_agentpool.txt> <EngineMaps .bin> <scan.txt>
"""
import os, sys
sys.path.insert(0, os.path.dirname(__file__))
from emap import EngineTable


def read(p):
    out = {}
    for ln in open(p):
        if not ln.startswith('site '): continue
        f = ln.split(';')[0].split()
        rva, off, size, v, a, d, b = int(f[1], 16), int(f[2]), int(f[3]), int(f[4], 16), int(f[5]), int(f[6]), int(f[7])
        out[(rva, off)] = (size, v, a, d, b, ln.split(';', 2)[-1].strip())
    return out


canon, table, scan = sys.argv[1:4]
t = EngineTable(table)
c, s = read(canon), read(scan)
mapped, unmapped = {}, []
for (rva, off), rest in c.items():
    n = t.rva(rva, strict=True)
    if n is None: unmapped.append(rva)
    else: mapped[(n, off)] = rest + (rva,)
missing = sorted(k for k in s if k not in mapped)          # in the build, not in our table
extra = sorted(k for k in mapped if k not in s)            # in our table, not found by the scan
differ = sorted(k for k in mapped if k in s and mapped[k][:5] != s[k][:5])
print(f'build {t.stamp:08x}: table {len(c)} sites ({len(unmapped)} unmapped), scan {len(s)} sites; '
      f'{len(mapped) - len(extra) - len(differ)} agree, {len(missing)} only in the scan, {len(extra)} only in the table, '
      f'{len(differ)} differ')
for r in unmapped[:20]: print(f'  unmapped canon {r:#x}')
for k in missing[:40]: print(f'  ONLY SCAN  {k[0]:#x}+{k[1]}  {s[k]}')
for k in extra[:40]: print(f'  ONLY TABLE {k[0]:#x}+{k[1]} (canon {mapped[k][-1]:#x})  {mapped[k][:6]}')
for k in differ[:40]: print(f'  DIFFER     {k[0]:#x}+{k[1]}  table {mapped[k][:5]} scan {s[k][:5]}')
sys.exit(1 if (unmapped or missing or extra or differ) else 0)
