# Generates the native agent-pool patch table for TaleWorlds.Native.dll (see NATIVE_FINDINGS.md "Agent pools").
# The native Mission object (0x1184B40 bytes in v1.5.5) holds its agents in fixed 2040-entry pools at fixed offsets.
# The patch grows pool A1 in place (its items stay at 0x2D50) and shifts everything behind it: A2, B, C and D are
# re-laid out for N entries right after the bigger A1, and the remaining Mission members (P1-P3 small-vectors and
# all ordinary fields, old 0x1037938..0x1184B40) move as one block behind D. Every affected immediate/displacement
# is listed with a linear rule  new = (a*N)/d + b  so NativePatcher can pick the capacity N at run time.
# N is capped at 32760: the pools link slots with int16 indices and use N+1 as the end sentinel.
# Usage: gen_agentpool.py <TaleWorlds.Native.dll> <out.txt>
import sys, re, pefile, capstone
from capstone import x86

OLD_N = 2040
MISSION_SIZE = 0x1184B40
# name: (old base, element stride) of the pools Mission keeps as items[2040] + int16 links[2040] + int count + int max.
POOLS = {'A1': (0x2D50, 0xC60), 'A2': (0x62DA50, 0xC60), 'B': (0xC58750, 0x230), 'C': (0xD705C8, 0x2C8), 'D': (0xED3F80, 0x2C8)}
TAIL_START = 0x1037938        # first member after D (P1); from here to MISSION_SIZE everything moves as one block
N_STEP = 120                  # N must be a multiple of 120: 8 (alignment), 3 and 10 (unrolled clear loops)
N_MAX = 32766 // N_STEP * N_STEP   # int16 links, sentinel N+1

def pool_size(stride):        # (a, b): bytes for N entries + int16 links + count/max + 8 pad, keeps 16-byte alignment
    return (stride + 2, 16)

# New bases as (a, b) with base = a*N + b. Pools follow each other; with N % 8 == 0 every pool size is a multiple
# of 16, so A2/B/C/D stay 16-aligned. The tail block keeps its old alignment (0x1037938 is 8 mod 16).
NEW_BASE = {}
cur = (0, POOLS['A1'][0])
for name in ('A1', 'A2', 'B', 'C', 'D'):
    NEW_BASE[name] = cur
    sa, sb = pool_size(POOLS[name][1])
    cur = (cur[0] + sa, cur[1] + sb)
NEW_TAIL = (cur[0], cur[1] + 8)
NEW_SIZE = (NEW_TAIL[0], NEW_TAIL[1] + MISSION_SIZE - TAIL_START)

def map_part(rel, stride, base):
    """rel = offset inside an old pool; returns (a, b) for the same spot in a pool of N entries at base=(a0,b0)."""
    a0, b0 = base
    if rel < OLD_N * stride:
        return (a0, b0 + rel)
    if rel < OLD_N * (stride + 2):
        return (a0 + stride, b0 + rel - OLD_N * stride)
    return (a0 + stride + 2, b0 + rel - OLD_N * (stride + 2))

def classify_mission(v):
    """Mission-relative constant that must move, or None. Ignores the interior of item arrays (no code indexes
    those with constant indices; values there are other objects' fields / static tables) and A1's items (A1 stays)."""
    for name, (base, stride) in POOLS.items():
        size = OLD_N * (stride + 2) + 8
        if base <= v < base + size:
            rel = v - base
            if OLD_N * stride <= rel or (name != 'A1' and rel < stride):
                return name, map_part(rel, stride, NEW_BASE[name])
    if TAIL_START <= v < MISSION_SIZE:
        return 'tail', (NEW_TAIL[0], NEW_TAIL[1] + v - TAIL_START)
    return None

# Offsets used inside pool member functions (this = pool).
INTERNAL = {}
for stride in (0xC60, 0x230, 0x2C8):
    for rel in (OLD_N * stride, OLD_N * (stride + 2), OLD_N * (stride + 2) + 4):
        INTERNAL[rel] = map_part(rel, stride, (0, 0))

# Pool member functions (and their unwind funclets) whose 2040-based loop bounds / sentinels must follow N.
POOL_FUNCS = {0x5BA220, 0x5BADA0, 0x5C3D90, 0x5C3FC0, 0x5C4002, 0x5C412E, 0x5C4180, 0x5C41C0, 0x5C4330, 0x5C46E0,
              0x5C4770, 0x5C5190, 0x5C52F0, 0x5C5440, 0xA1D290, 0xA1D5E0, 0xA1D610}
CONSTS = {0x7F8: (1, 1, 0), 0x7F9: (1, 1, 1)}                    # value: (a, d, b)
UNROLLED = {(0x5C4330, 0xCC): (1, 10, 0), (0x5C4770, 0x2A8): (1, 3, 0)}

# Per-frame matrix scratch allocator at engine+0xC28 (alloc 0x6B3F0): two buffers of {int cursor; void* pages[32];
# byte pageNotReady[32]}, pages of 8192 64-byte matrices (index >> 13), filled lock-free with no bounds check. About 27
# matrices per agent, so near 9,500 agents the cursor passes page 31 and every thread spins forever on a flag byte
# that lies in the next buffer. Fix: pages of 65536 matrices (index >> 16, 4 MB, still allocated on demand), 8x room.
# These are all instructions doing that page math (found as the functions with shr/shl 13 that read pages[idx]).
SCRATCH_SHIFT_SITES = [0x63951, 0x63956, 0x6B358, 0x6B362, 0x6B370, 0x6B3AF, 0x6B3CA, 0x6B423, 0x6B42B,
                       0x341E81, 0x341E88, 0x341E97, 0x341E9A, 0x341EAD, 0x341EC7, 0x341EF6, 0x341EFB, 0x341F24, 0x341F29,
                       0x346376, 0x34637B, 0x34843C, 0x34843F, 0x348459, 0x348487, 0x348492,
                       0x49FA9B, 0x49FAA6, 0x49FAD4, 0x49FAE1, 0x49FB11, 0x49FB1F, 0x49FB41, 0x49FB51,
                       0x6CF7DA, 0x6CF7E6, 0x6CF8C1, 0x6CF8CD, 0x6CF99B, 0x6CF9A7, 0x6CFA6B, 0x6CFA74,
                       0x1C391F, 0x1C3927]   # GPU upload 0x1C3880 (called with engine+0xB8, so +0xB70 = this buffer): buffer size
SCRATCH_SHIFT = 14                       # 2x: pages of 16384 matrices (1 MB); 16 crashed the renderer at battle start
SCRATCH_PAGE_BYTES = 64 << SCRATCH_SHIFT
# Immediates that are the page size / shift as data: allocation in 0x6B3F0, and the upload job's page stride + shift.
# (0x1C3A41's 0xD is the render-thread message id "upload bone matrices", not a shift: patching it to 14 sent the upload
# to "Unknown render thread message". Left alone.)
SCRATCH_IMM_SITES = {0x6B472: (0x80000, SCRATCH_PAGE_BYTES), 0x1C3A59: (0x80000, SCRATCH_PAGE_BYTES)}

# Per-frame bone-mapping allocator at engine+0x9D0 (alloc 0x69F60, uploaded as "global_bone_mapping_buffer"): the same
# unchecked shape, pages of 2048 uint32 (index >> 11), 32 pages = 65,536 entries a frame. With the matrix allocator
# doubled this one fills first: ~8,400 fighting agents overran it and every worker spun forever at 0x6A264
# (tools/re/battle_deadlock_notes.md). Fix: index >> 14 (16384 entries, 64 KB pages, on demand), as the matrices.
BONEMAP_SHIFT_SITES = [0x6A1E8, 0x6A1F1, 0x6A298, 0x6A29B, 0x6A2B2, 0x6A2FB, 0x6A302,
                       0x1C3FF1, 0x1C3FF6]   # GPU upload: buffer size
BONEMAP_SHIFT = 14
BONEMAP_PAGE_BYTES = 4 << BONEMAP_SHIFT
BONEMAP_IMM_SITES = {0x6A22A: (0x2000, BONEMAP_PAGE_BYTES), 0x1C4144: (0x2000, BONEMAP_PAGE_BYTES)}   # page alloc, upload stride

# Another build (--engine-map EngineMaps/<stamp>.bin, a table with the hand sites baked in, e.g. from
# tools/port/compose_map.py): the hard-coded canon addresses above are mapped through it first, and the output keeps
# that build's RVAs (compare it with the canon table mapped forward: tools/port/check_agentpool.py).
if '--engine-map' in sys.argv:
    i = sys.argv.index('--engine-map'); table = sys.argv[i + 1]; del sys.argv[i:i + 2]
    sys.path.insert(0, __import__('os').path.join(__import__('os').path.dirname(__file__), '..', 'port'))
    from emap import EngineTable
    _t = EngineTable(table)
    def _m(c):
        v = _t.rva(c, strict=True)
        if v is None: raise SystemExit(f'canon {c:#x} not mapped (strict) by {table}')
        return v
    POOL_FUNCS = {_m(x) for x in POOL_FUNCS}
    UNROLLED = {(_m(f), v): r for (f, v), r in UNROLLED.items()}
    SCRATCH_SHIFT_SITES = [_m(x) for x in SCRATCH_SHIFT_SITES]
    SCRATCH_IMM_SITES = {_m(k): v for k, v in SCRATCH_IMM_SITES.items()}
    BONEMAP_SHIFT_SITES = [_m(x) for x in BONEMAP_SHIFT_SITES]
    BONEMAP_IMM_SITES = {_m(k): v for k, v in BONEMAP_IMM_SITES.items()}

pe = pefile.PE(sys.argv[1], fast_load=True)
pe.parse_data_directories(directories=[pefile.DIRECTORY_ENTRY['IMAGE_DIRECTORY_ENTRY_EXCEPTION']])
img = pe.get_memory_mapped_image()
md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_64)
md.detail = True
md.skipdata = True

# Code ranges: every .pdata function, plus the gaps between them. Leaf functions (no calls, no stack frame) and some
# unwind funclets have no .pdata entry, yet many Mission getters/setters and pool accessors are exactly that.
text = next(s for s in pe.sections if s.Name.startswith(b'.text'))
ranges = sorted({(e.struct.BeginAddress, e.struct.EndAddress) for e in pe.DIRECTORY_ENTRY_EXCEPTION})
chunks, cur = [], text.VirtualAddress
for b, e in ranges:
    if b > cur:
        g = cur
        while g < b and img[g] in (0xCC, 0x90):
            g += 1
        if g < b:
            chunks.append((g, b))
    chunks.append((b, e))
    cur = max(cur, e)

sites = []
seen = set()
for fb, fe in chunks:
    if fb in seen:
        continue
    seen.add(fb)
    for ins in md.disasm(img[fb:fe], fb):
        if ins.id == 0 or ins.mnemonic.startswith(('j', 'call', 'nop')) or 'rip' in ins.op_str:
            continue
        raw = bytes(ins.bytes)
        cand = []   # (field offset, size, old value, rule, why)
        for op in ins.operands:
            if op.type == x86.X86_OP_MEM and op.mem.disp > 0x7F and ins.disp_size in (2, 4):  # capstone says 2 under a 0x66 prefix; it is still disp32
                v = op.mem.disp
                c = classify_mission(v)
                if c:
                    cand.append((ins.disp_offset, 4, v, (c[1][0], 1, c[1][1]), c[0]))
                elif v in INTERNAL and v > 0x1000:
                    cand.append((ins.disp_offset, 4, v, (INTERNAL[v][0], 1, INTERNAL[v][1]), 'pool'))
            if op.type == x86.X86_OP_IMM and op.imm > 0:
                v = op.imm
                # base computations only (add into a register); mov/store of a constant in this range is flag data
                c = classify_mission(v) if ins.mnemonic == 'add' and ins.operands[0].type == x86.X86_OP_REG else None
                if c and ins.imm_size == 4:
                    cand.append((ins.imm_offset, 4, v, (c[1][0], 1, c[1][1]), c[0]))
                elif fb in POOL_FUNCS and v in CONSTS:
                    cand.append((ins.imm_offset, ins.imm_size, v, CONSTS[v], 'count'))
                elif (fb, v) in UNROLLED:
                    cand.append((ins.imm_offset, ins.imm_size, v, UNROLLED[(fb, v)], 'unrolled'))
                elif v == MISSION_SIZE:
                    cand.append((ins.imm_offset, 4, v, (NEW_SIZE[0], 1, NEW_SIZE[1]), 'size'))
        if len({c[0] for c in cand}) != len(cand):
            raise SystemExit(f'two rules for one field at {ins.address:#x}: {cand}')
        for off, size, v, rule, why in cand:
            assert int.from_bytes(raw[off:off + size], 'little', signed=False) == v, (hex(ins.address), ins.op_str)
            if any(x[0] == ins.address and x[1] == off for x in sites[-4:]):
                continue   # overlapping chunks
            sites.append((ins.address, off, size, v, rule, why, raw, f'{ins.mnemonic} {ins.op_str}', fb))

for rva in SCRATCH_SHIFT_SITES + list(SCRATCH_IMM_SITES):
    ins = next(md.disasm(img[rva:rva + 16], rva))
    raw = bytes(ins.bytes)
    if rva in SCRATCH_IMM_SITES:
        old, new = SCRATCH_IMM_SITES[rva]
        assert ins.mnemonic == 'mov' and ins.operands[-1].imm == old and ins.imm_size == 4, (hex(rva), ins.op_str)
        sites.append((rva, ins.imm_offset, 4, old, (0, 1, new), 'scratch', raw, f'{ins.mnemonic} {ins.op_str}', rva))
    else:
        assert ins.mnemonic in ('shr', 'shl') and ins.operands[1].imm == 13 and raw[-1] == 13, (hex(rva), ins.op_str)
        sites.append((rva, len(raw) - 1, 1, 13, (0, 1, SCRATCH_SHIFT), 'scratch', raw, f'{ins.mnemonic} {ins.op_str}', rva))

for rva in BONEMAP_SHIFT_SITES + list(BONEMAP_IMM_SITES):
    ins = next(md.disasm(img[rva:rva + 16], rva))
    raw = bytes(ins.bytes)
    if rva in BONEMAP_IMM_SITES:
        old, new = BONEMAP_IMM_SITES[rva]
        assert ins.mnemonic == 'mov' and ins.operands[-1].imm == old and ins.imm_size == 4, (hex(rva), ins.op_str)
        sites.append((rva, ins.imm_offset, 4, old, (0, 1, new), 'bonemap', raw, f'{ins.mnemonic} {ins.op_str}', rva))
    else:
        assert ins.mnemonic in ('shr', 'shl') and ins.operands[1].imm == 11 and raw[-1] == 11, (hex(rva), ins.op_str)
        sites.append((rva, len(raw) - 1, 1, 11, (0, 1, BONEMAP_SHIFT), 'bonemap', raw, f'{ins.mnemonic} {ins.op_str}', rva))

with open(sys.argv[2], 'w') as out:
    out.write('# CalradiaWorldEngine native agent-pool patch for TaleWorlds.Native.dll v1.5.5 (generated by tools/re/gen_agentpool.py)\n')
    out.write(f'image {pe.FILE_HEADER.TimeDateStamp:08x} {pe.OPTIONAL_HEADER.SizeOfImage:x}\n')
    out.write(f'capacity_step {N_STEP}\ncapacity_max {N_MAX}\n')
    out.write('# rva field_offset field_size old_value a d b instruction_bytes ; why ; disassembly\n')
    for a, off, size, v, (ra, rd, rb), why, raw, text, fb in sites:
        out.write(f'site {a:x} {off} {size} {v:x} {ra} {rd} {rb} {raw.hex()} ; {why} ; {text}\n')
print(len(sites), 'sites; N_MAX', N_MAX, 'new size (a,b)', NEW_SIZE, file=sys.stderr)
for name in NEW_BASE:
    print(name, NEW_BASE[name], file=sys.stderr)
print('tail', NEW_TAIL, file=sys.stderr)
for n in (2040, 4080, N_MAX):
    print(f'N={n}: Mission {(NEW_SIZE[0] * n + NEW_SIZE[1]) / 2**20:.1f} MB', file=sys.stderr)
