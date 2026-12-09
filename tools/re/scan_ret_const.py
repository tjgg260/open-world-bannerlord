import sys, pefile, re
p = pefile.PE(sys.argv[1], fast_load=True)
text = next(s for s in p.sections if s.Name.startswith(b'.text'))
data = text.get_data(); base = p.OPTIONAL_HEADER.ImageBase + text.VirtualAddress
# tiny functions: mov eax, imm32 ; ret
for val in (2048, 2040, 2047, 2046, 4096, 4095):
    pat = b'\xB8' + val.to_bytes(4,'little') + b'\xC3'
    hits = [m.start() for m in re.finditer(re.escape(pat), data)]
    # require previous byte to look like a function boundary (CC padding or C3)
    good = [h for h in hits if h>0 and data[h-1] in (0xCC, 0xC3, 0x90)]
    print(val, 'mov eax,imm;ret total', len(hits), 'at boundary', len(good), [hex(text.VirtualAddress+h) for h in good[:20]])
    # cmp reg/mem, imm32 occurrences (rough): 81 F? imm32 / 3D imm32
    cnt = len(re.findall(re.escape(b'\x3D'+val.to_bytes(4,'little')), data)) + len(re.findall(b'\x81[\xF8-\xFF]'+re.escape(val.to_bytes(4,'little')), data))
    print('   cmp-imm occurrences ~', cnt)
