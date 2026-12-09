import sys, pefile, capstone, struct
p = pefile.PE(sys.argv[1], fast_load=True); target = int(sys.argv[2],16)
text = next(s for s in p.sections if s.Name.startswith(b'.text'))
d = text.get_data(); tva = text.VirtualAddress
md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_64)
# show the target function
for i in md.disasm(d[target-tva:target-tva+16], target): print(f'  {i.address:#x}: {i.mnemonic} {i.op_str}')
# find RIP-relative LEA / MOV with disp pointing at target (48 8D xx disp32 / 4C 8D xx disp32)
hits=[]
for off in range(len(d)-7):
    b0,b1,b2 = d[off],d[off+1],d[off+2]
    if b0 in (0x48,0x4C) and b1==0x8D and (b2 & 0xC7)==0x05:
        disp = struct.unpack_from('<i', d, off+3)[0]
        if tva+off+7+disp == target: hits.append(tva+off)
print('lea xrefs:', [hex(h) for h in hits])
for h in hits[:5]:
    s = h-0x30
    print('--- around', hex(h))
    for i in md.disasm(d[s-tva:h-tva+0x30], s): print(f'  {i.address:#x}: {i.mnemonic} {i.op_str}')
# also search pointer tables in .rdata/.data for absolute VA
va = (p.OPTIONAL_HEADER.ImageBase + target).to_bytes(8,'little')
for s in p.sections:
    sd = s.get_data(); i = sd.find(va)
    while i!=-1:
        print('abs ptr in', s.Name.rstrip(b'\0'), hex(s.VirtualAddress+i)); i = sd.find(va, i+1)
