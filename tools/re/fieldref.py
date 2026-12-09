# fieldref.py <dll> <disp hex> ...: every instruction using [reg + disp32] for the given struct offsets, grouped by
# containing function (.pdata; leaf functions show as fn 0x0). Use it to find readers/writers of an object field.
import sys, struct, pefile, capstone, bisect
p = pefile.PE(sys.argv[1], fast_load=True)
p.parse_data_directories(directories=[pefile.DIRECTORY_ENTRY['IMAGE_DIRECTORY_ENTRY_EXCEPTION']])
fns = sorted((e.struct.BeginAddress, e.struct.EndAddress) for e in p.DIRECTORY_ENTRY_EXCEPTION); st = [f[0] for f in fns]
t = next(s for s in p.sections if s.Name.startswith(b'.text')); d = t.get_data(); tva = t.VirtualAddress
md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_64)
for a in sys.argv[2:]:
    disp = int(a, 16); pat = struct.pack('<i', disp); hits = {}; seen = set()
    i = d.find(pat)
    while i != -1:
        best = None
        for back in range(8, 1, -1):  # prefer the longest decode (prefix + REX + opcode + modrm [+ sib])
            ins = next(md.disasm(d[i-back:i-back+16], tva+i-back), None)
            if ins and f'{disp:#x}]' in ins.op_str and ins.address + ins.size >= tva+i+4:
                best = ins; break
        if best and best.address not in seen:
            seen.add(best.address)
            k = bisect.bisect_right(st, best.address) - 1
            fn = fns[k][0] if k >= 0 and fns[k][0] <= best.address < fns[k][1] else 0
            hits.setdefault(fn, []).append(f'{best.address:#x} {best.mnemonic} {best.op_str}')
        i = d.find(pat, i+1)
    print(f'=== {disp:#x}: {sum(len(v) for v in hits.values())} refs in {len(hits)} functions')
    for fn, v in sorted(hits.items()): print(f'  fn {fn:#x}: ' + ' | '.join(v[:4]) + (' ...' if len(v) > 4 else ''))
