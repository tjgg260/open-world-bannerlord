# Minimal minidump reader (no debugger needed): prints the exception, then for the faulting thread (or every thread
# with --all) the RIP and the likely return addresses found on its stack (qwords that point just after a call
# instruction inside a loaded module), as module+RVA. Usage: minidump_stack.py <dump.dmp> [--all] [--depth N]
import sys, struct

path = sys.argv[1]
show_all = '--all' in sys.argv
depth = int(sys.argv[sys.argv.index('--depth') + 1]) if '--depth' in sys.argv else 40
d = open(path, 'rb').read()
assert d[:4] == b'MDMP'
nstreams, dir_rva = struct.unpack_from('<II', d, 8)
streams = {}
for i in range(nstreams):
    t, size, rva = struct.unpack_from('<III', d, dir_rva + 12 * i)
    streams[t] = (size, rva)

def mdstring(rva):
    n = struct.unpack_from('<I', d, rva)[0]
    return d[rva + 4:rva + 4 + n].decode('utf-16le')

modules = []
_, rva = streams[4]
count = struct.unpack_from('<I', d, rva)[0]
for i in range(count):
    base, size, _cs, _ts, name_rva = struct.unpack_from('<QIIII', d, rva + 4 + 108 * i)
    modules.append((base, size, mdstring(name_rva).split('\\')[-1]))

# memory ranges: Memory64List (full dumps) and MemoryList (minidumps)
ranges = []
if 9 in streams:
    _, rva = streams[9]
    n, base_rva = struct.unpack_from('<QQ', d, rva)
    off = base_rva
    for i in range(n):
        start, size = struct.unpack_from('<QQ', d, rva + 16 + 16 * i)
        ranges.append((start, size, off))
        off += size
if 5 in streams:
    _, rva = streams[5]
    n = struct.unpack_from('<I', d, rva)[0]
    for i in range(n):
        start, size, mrva = struct.unpack_from('<QII', d, rva + 4 + 16 * i)
        ranges.append((start, size, mrva))

def read(addr, n):
    for start, size, off in ranges:
        if start <= addr and addr + n <= start + size:
            return d[off + addr - start: off + addr - start + n]
    return None

def where(addr):
    for base, size, name in modules:
        if base <= addr < base + size:
            return name, addr - base
    return None, None

IMAGES = {}   # module name -> mapped image from disk (minidumps carry no code bytes)
GAME_BIN = '/'.join(['C:', 'Program Files (x86)', 'Steam', 'steamapps', 'common', 'Mount & Blade II Bannerlord', 'bin', 'Win64_Shipping_Client'])

def code_bytes(name, rva, n):
    if name not in IMAGES:
        import os, pefile
        for folder in (GAME_BIN, 'C:/Windows/System32'):
            f = os.path.join(folder, name)
            if os.path.exists(f):
                IMAGES[name] = pefile.PE(f, fast_load=True).get_memory_mapped_image()
                break
        else:
            IMAGES[name] = None
    img = IMAGES[name]
    return img[rva:rva + n] if img is not None and rva >= 0 else None

def looks_like_return(addr):
    name, rva = where(addr)
    if not name:
        return False
    b = read(addr - 7, 7) or code_bytes(name, rva - 7, 7)
    if not b or len(b) < 7:
        return False
    return b[2] == 0xE8 or (b[5] == 0xFF and (b[6] & 0x38) == 0x10) or (b[4] == 0xFF and (b[5] & 0x38) == 0x10) \
        or (b[1] == 0xFF and (b[2] & 0x38) == 0x10) or (b[0] == 0xFF and (b[1] & 0x38) == 0x10)

def fmt(addr):
    name, rva = where(addr)
    return f'{name}+0x{rva:X}' if name else f'0x{addr:X}'

def walk(ctx_rva, stack_lo=None, stack_hi=None):
    rip, = struct.unpack_from('<Q', d, ctx_rva + 0xF8)
    rsp, = struct.unpack_from('<Q', d, ctx_rva + 0x98)
    regs = {r: struct.unpack_from('<Q', d, ctx_rva + o)[0] for r, o in
            (('rax', 0x78), ('rcx', 0x80), ('rdx', 0x88), ('rbx', 0x90), ('rbp', 0xA0), ('rsi', 0xA8), ('rdi', 0xB0),
             ('r8', 0xB8), ('r9', 0xC0), ('r10', 0xC8), ('r11', 0xD0), ('r12', 0xD8), ('r13', 0xE0), ('r14', 0xE8), ('r15', 0xF0))}
    print(f'  rip {fmt(rip)}  rsp {rsp:#x}')
    print('  ' + ' '.join(f'{k}={v:#x}' for k, v in regs.items()))
    found = 0
    a = rsp
    while found < depth and (stack_hi is None or a < stack_hi):
        q = read(a, 8)
        if q is None:
            break
        v, = struct.unpack('<Q', q)
        if looks_like_return(v):
            print(f'    [{a - rsp:#06x}] {fmt(v)}')
            found += 1
        a += 8

if 6 in streams:
    _, rva = streams[6]
    tid, = struct.unpack_from('<I', d, rva)
    code, flags, _rec, addr, nparams = struct.unpack_from('<IIQQI', d, rva + 8)
    params = struct.unpack_from('<2Q', d, rva + 8 + 32)
    ctx_size, ctx_rva = struct.unpack_from('<II', d, rva + 8 + 152)
    print(f'exception {code:#x} at {fmt(addr)} in thread {tid}, params {params[0]:#x} {params[1]:#x}')
    walk(ctx_rva)
if show_all and 3 in streams:
    _, rva = streams[3]
    n = struct.unpack_from('<I', d, rva)[0]
    for i in range(n):
        tid, susp, _pc, _pr, teb, st_start, st_size, st_rva, c_size, c_rva = struct.unpack_from('<IIIIQQIIII', d, rva + 4 + 48 * i)
        print(f'thread {tid} (suspend {susp})')
        walk(c_rva, st_start, st_start + st_size)
