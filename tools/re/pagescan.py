# pagescan.py <dll> <rva[:len]> ...: disassembles each function (its .pdata range, or len bytes) and prints the
# instructions a paged allocator's page arithmetic would use -- shifts by the page shift, masks of the page size, the
# page-size and page-count constants, and the struct offsets -- so every site can be listed for a patch table.
# Set PAGESCAN_SHIFT / PAGESCAN_CONSTS (comma-separated hex) to change what counts as interesting.
import os, sys, pefile, capstone

p = pefile.PE(sys.argv[1], fast_load=True)
p.parse_data_directories(directories=[pefile.DIRECTORY_ENTRY['IMAGE_DIRECTORY_ENTRY_EXCEPTION']])
pdata = sorted((e.struct.BeginAddress, e.struct.EndAddress) for e in p.DIRECTORY_ENTRY_EXCEPTION)
img = p.get_memory_mapped_image()
md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_64)
shift = int(os.environ.get('PAGESCAN_SHIFT', 'c'), 16)
consts = [int(c, 16) for c in os.environ.get('PAGESCAN_CONSTS', 'fff,1000,a0000,130000,40,208,248,23c8,23d0,2860,2868,2858,2cf0').split(',')]
words = {f'{c:#x}' for c in consts}

for arg in sys.argv[2:]:
    rva, _, n = arg.partition(':')
    rva = int(rva, 16)
    end = rva + int(n, 16) if n else next((b for a, b in pdata if a <= rva < b), rva + 0x400)
    print(f'=== {rva:#x}..{end:#x}')
    for ins in md.disasm(img[rva:end], rva):
        ops = ins.op_str.replace(' ', '').split(',')
        hit = False
        if ins.mnemonic in ('shr', 'shl', 'sar', 'shrx', 'shlx') and ops[-1] == f'{shift:#x}':
            hit = True
        elif any(w in ins.op_str for w in words) and not ins.mnemonic.startswith('j') and ins.mnemonic != 'call':
            hit = True
        if hit:
            print(f'  {ins.address:#x}: {ins.bytes.hex():<24} {ins.mnemonic} {ins.op_str}')
