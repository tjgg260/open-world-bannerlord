# clampscan.py <dll> <disp hex>...: for every instruction reading [reg + disp] as a float (movss/mulss/...), the
# instructions within 0x80 bytes after it that clamp or compare (minss/maxss/comiss/ucomiss/cmpss) and any RIP-relative
# float constants they or the surrounding loads use (value shown) -- to find a speed cap near where a field is read.
import sys, struct, pefile, capstone, bisect

p = pefile.PE(sys.argv[1], fast_load=True)
p.parse_data_directories(directories=[pefile.DIRECTORY_ENTRY['IMAGE_DIRECTORY_ENTRY_EXCEPTION']])
fns = sorted((e.struct.BeginAddress, e.struct.EndAddress) for e in p.DIRECTORY_ENTRY_EXCEPTION)
st = [f[0] for f in fns]
img = p.get_memory_mapped_image()
t = next(s for s in p.sections if s.Name.startswith(b'.text'))
d = t.get_data(); tva = t.VirtualAddress
md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_64)
md.detail = False


def fn_of(a):
    k = bisect.bisect_right(st, a) - 1
    return fns[k] if k >= 0 and a < fns[k][1] else (a, a + 0x200)


def ripval(ins):
    s = ins.op_str
    if 'rip' not in s:
        return None
    try:
        part = s[s.index('[rip') + 4:s.index(']', s.index('[rip'))].replace(' ', '')
        disp = int(part, 16) if part else 0
        a = ins.address + ins.size + disp
        return a, struct.unpack_from('<f', img, a)[0]
    except Exception:
        return None


for arg in sys.argv[2:]:
    disp = int(arg, 16)
    pat = struct.pack('<i', disp)
    print(f'=== [reg + {disp:#x}]')
    seen = set()
    i = d.find(pat)
    while i != -1:
        a = tva + i
        f0, f1 = fn_of(a)
        if f0 not in seen:
            seen.add(f0)
            lines = []
            for ins in md.disasm(d[f0 - tva:f1 - tva], f0):
                lines.append(ins)
            for k, ins in enumerate(lines):
                if f'{disp:#x}]' not in ins.op_str or not ins.mnemonic.endswith('ss'):
                    continue
                out = [f'  {ins.address:#x} {ins.mnemonic} {ins.op_str}']
                for j in lines[k + 1:k + 24]:
                    if j.mnemonic in ('minss', 'maxss', 'comiss', 'ucomiss', 'cmpss', 'minps', 'maxps') or (j.mnemonic.endswith('ss') and 'rip' in j.op_str):
                        rv = ripval(j)
                        out.append(f'      {j.address:#x} {j.mnemonic} {j.op_str}' + (f'   ; const {rv[1]:g}' if rv else ''))
                    if j.mnemonic == 'ret':
                        break
                print(f' fn {f0:#x}:'); print('\n'.join(out))
        i = d.find(pat, i + 1)
