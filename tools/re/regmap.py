# Maps scripting-interface IDs to native function RVAs: finds "mov ecx, id" + "lea rdx, [rip+x]" pairs before
# "call [rbx+0x108]". Usage: regmap.py <dll> [id ...]
import sys, pefile, capstone
p = pefile.PE(sys.argv[1], fast_load=True)
text = next(s for s in p.sections if s.Name.startswith(b'.text'))
d = text.get_data(); tva = text.VirtualAddress
pat = b'\xFF\x93\x08\x01\x00\x00'
md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_64)
res = {}
i = d.find(pat)
while i != -1:
    s = i - 0x20
    ecx = rdx = None
    for ins in md.disasm(d[s:i], tva + s):
        if ins.mnemonic == 'mov' and ins.op_str.startswith('ecx, '):
            try: ecx = int(ins.op_str[5:], 0)
            except ValueError: pass
        if ins.mnemonic == 'lea' and ins.op_str.startswith('rdx, [rip'):
            disp = int(ins.op_str.split('+')[-1].rstrip(']').strip(), 0) if '+' in ins.op_str else -int(ins.op_str.split('-')[-1].rstrip(']').strip(), 0)
            rdx = ins.address + ins.size + disp
    if ecx is not None and rdx is not None: res[ecx] = rdx
    i = d.find(pat, i + 1)
want = [int(a, 0) for a in sys.argv[2:]]
for k in (want or sorted(res)):
    print(k, hex(res.get(k, 0)))
print('total', len(res), file=sys.stderr)
