import sys, pefile, capstone
pe = pefile.PE(r'C:/Program Files (x86)/Steam/steamapps/common/Mount & Blade II Bannerlord/bin/Win64_Shipping_Client/TaleWorlds.Native.dll', fast_load=True)
print('stamp', hex(pe.FILE_HEADER.TimeDateStamp))
base = pe.OPTIONAL_HEADER.ImageBase
def dis(rva, n):
    data = pe.get_data(rva, n)
    md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_64)
    return list(md.disasm(data, base + rva))
start, size = int(sys.argv[1], 16), int(sys.argv[2], 16)
pat = sys.argv[3] if len(sys.argv) > 3 else None
ins = dis(start, size)
for k, i in enumerate(ins):
    line = f'{i.address - base:08x}  {i.mnemonic:8s} {i.op_str}'
    if pat is None or pat in i.op_str:
        print(line)
