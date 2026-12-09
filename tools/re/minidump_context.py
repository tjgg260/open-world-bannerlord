# Recovers a faulting thread's call stack from a minidump written without exception info (e.g. while a crash dialog
# holds the process): finds the CONTEXT record the exception dispatcher saved on the stack (by its Rip = the fault
# address), then lists return addresses on the stack from that context's Rsp.
# Usage: minidump_context.py <dump.dmp> <module name> <fault rva hex> [stack bytes]
import mmap
import struct
import sys

_f = open(sys.argv[1], 'rb')
d = mmap.mmap(_f.fileno(), 0, access=mmap.ACCESS_READ)
module, fault = sys.argv[2], int(sys.argv[3], 16)
span = int(sys.argv[4], 0) if len(sys.argv) > 4 else 0x2000
n, dr = struct.unpack_from('<II', d, 8)
streams = {}
for i in range(n):
    t, size, rva = struct.unpack_from('<III', d, dr + 12 * i)
    streams[t] = (size, rva)


def mdstring(rva):
    k = struct.unpack_from('<I', d, rva)[0]
    return d[rva + 4:rva + 4 + k].decode('utf-16le')


mods = []
_, rva = streams[4]
for i in range(struct.unpack_from('<I', d, rva)[0]):
    base, size, _, _, name_rva = struct.unpack_from('<QIIII', d, rva + 4 + 108 * i)
    mods.append((base, size, mdstring(name_rva).replace('/', chr(92)).split(chr(92))[-1]))
ranges = []
if 5 in streams:
    _, rva = streams[5]
    for i in range(struct.unpack_from('<I', d, rva)[0]):
        start, size, data_rva = struct.unpack_from('<QII', d, rva + 4 + 16 * i)
        ranges.append((start, size, data_rva))
if 9 in streams:   # Memory64ListStream (full-memory dumps): ranges stored back to back from BaseRva
    _, rva = streams[9]
    count, base_rva = struct.unpack_from('<QQ', d, rva)
    off = base_rva
    for i in range(count):
        start, size = struct.unpack_from('<QQ', d, rva + 16 + 16 * i)
        ranges.append((start, size, off))
        off += size


def where(a):
    for b, s, name in mods:
        if b <= a < b + s:
            return f'{name}+0x{a - b:X}'
    return None


def read(addr, k):
    for s, size, r in ranges:
        if s <= addr and addr + k <= s + size:
            return d[r + addr - s:r + addr - s + k]
    return None


base = next(m[0] for m in mods if m[2].lower() == module.lower())
pat = struct.pack('<Q', base + fault)
found = 0
for s, size, r in ranges:
    i = d.find(pat, r, r + size)
    while i != -1 and found < 3:
        i -= r
        ctx = s + i - 0xF8                      # CONTEXT.Rip is at +0xF8
        regs = read(ctx + 0x78, 8 * 16)          # Rax..R15 at +0x78
        if regs:
            names = 'rax rcx rdx rbx rsp rbp rsi rdi r8 r9 r10 r11 r12 r13 r14 r15'.split()
            vals = struct.unpack('<16Q', regs)
            rsp = vals[4]
            print(f'CONTEXT at 0x{ctx:X}: ' + ' '.join(f'{nm}=0x{v:X}' for nm, v in zip(names, vals)))
            stack = read(rsp, span) or b''
            for j in range(0, len(stack) - 7, 8):
                w = where(struct.unpack_from('<Q', stack, j)[0])
                if w:
                    print(f'  [+0x{j:04X}] {w}')
            found += 1
        i = d.find(pat, r + i + 1, r + size)
if not found:
    print('no saved CONTEXT with that Rip found')
