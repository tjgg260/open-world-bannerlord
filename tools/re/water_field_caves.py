"""One Water Field S1 (s5_region1/WATER_SYSTEM_REPORT.md 2.4-2.5): the shared lookup WL and caves A v2 / B v2 for
TaleWorlds.Native.dll, assembled like r4b_build.py (fake base 0xEE0000, engine exits as canon 6ac88eb2 RVAs, re-aimed by
WaterFieldPatch.cs through EngineMap), checked against the live DLL, and emulated (unicorn) on a synthetic field.

Both caves first compare rcx (the scene; [rcx+0x4314] is its level) with data +0x20: another scene runs native at once.
Flags are dead at both hooks and at every exit (each next instruction sets them before any read) [V live disassembly].

Page (AllocNear, 0x2000; code page made RX, data page RW): code at +0 (never written after the copy), data at +0x1000:
  data +0x00 u64 pub       the published CWWF v2 block (0 = every lookup misses: native everywhere)
  data +0x08 u64 surf_ret  live address of the surf listener's return (0x5b2507 live, canon 0x5b1657); 0 = no filter
  data +0x10 u32 cnt_on    nonzero: the caves count their hits (water_field_counters), plain increments, no lock
  data +0x14 u32 cnt_a     cave A hits (a level from the field)
  data +0x18 u32 cnt_b     cave B hits
  data +0x30 u32 cnt_c     cave C's armed passes (always counted: S5 16-11, the underwater gate never skipped on 1.5.7 --
                           chain4h -- so the cave keeps its input and answer: c_res the last WL result, c_xy the last
                           camera xy it read)
  data +0x40 f32 x, y cam_xy the camera's xy, written by WaterDryDraw each tick: cave C looks the field up there. (chain4i, 16-11:
                           [rsi + 0x158], the old build's context camera, reads (0, 0) on 1.5.7 in every pass -- the gate never
                           skipped)
  data +0x20 u64 scene     the mission scene the field belongs to: a query on any other scene (the campaign map, a
                           native mission) runs native without a lookup

WL (in: rax -> (f32 x, f32 y); out: eax = class | S << 8 | 0x10000 when a level is returned, edx = the level's f32 bits;
every other register is preserved, flags are not; any stack alignment: movups only, no movaps; no lock):
  tools/world/water_field.py Reader.at exactly, in doubles, the result rounded to f32 once: SEA / outside -> eax 0
  (a miss), DRY -> 0x10004 / -10000, else the bilinear (nearest corner across the step bit); a NO_LEVEL corner ->
  class without 0x10000 (a miss). The published pointer is read once per call.
wl_test (Win64 ABI): int wl_test(void* block, const float* xy, float* level) -> eax: WL's core on a given block (the
  self-test, before anything is published).
Cave A v2, hook canon 0x1B1EDA (live 0x1b1e1a, f30f10b114430000 movss xmm6,[rcx+0x4314]) in 0x1B1EA0 (live 0x1b1de0):
  WL at [rdx]. Miss: the original + resume canon 0x1B1EE2. DRY / L / VISUAL: xmm6 = level, resume canon 0x1B1EFF
  (live 0x1b1e3f, after native's wave add: no wave). G: xmm6 = L, and when r8b (the wave flag) and [rcx+0x628] are set,
  calls the wave function canon 0x2F75B0 (live 0x2f7d00) the way native does (rcx = [scene+0x628], rdx = [xy]),
  adds S/255 of it, resume canon 0x1B1EFF. Surf filter: when the return address ([rbp+0x38]) is surf_ret, perched classes
  run native (the sea); DRY stays dry.
Cave B v2, hook canon 0x1B2309 (live 0x1b2249, f30f109914430000 movss xmm3,[rcx+0x4314]) in 0x1B22F0 (live 0x1b2230):
  WL at the hull origin ([r9+0x30], [r9+0x34]). Miss: the original + resume canon 0x1B2311. DRY while the sea is still drawn\n  there (gate_on 0: no water_dry_draw) and dry_sea set (data +0x2C, water_field_ships_dry_sea=1, the 0.1.1 hotfix) runs native too, so a hull over a dry hollow floats on the sea it is seen on. DRY / L / VISUAL / G with
  S = 0: xmm3 = level, the flat branch canon 0x1B23CD (live 0x1b230d). G with S > 0: xmm3 = L, resume canon 0x1B2311
  (native's per-floater wave job at L; S is all-or-nothing here).

Usage: python -I water_field_caves.py [--dll <TaleWorlds.Native.dll>] [--map <EngineMaps/6aeb01c6.bin>]
                                      [--check <WaterFieldPatch.cs>] [--emulate <scratch dir>] [--csharp]
"""
import argparse
import bisect
import os
import re
import struct
import sys

import capstone
import keystone

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
BASE = 0xEE0000
DATA = 0x1000
GAME_DLL = r'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\bin\Win64_Shipping_Client\TaleWorlds.Native.dll'

# canon (6ac88eb2) RVAs
HOOK_A, ORIG_A = 0x1B1EDA, 'f30f10b114430000'
HOOK_B, ORIG_B = 0x1B2309, 'f30f109914430000'
A_RESUME, A_NOWAVE, WAVE_FN, SURF_RET = 0x1B1EE2, 0x1B1EFF, 0x2F75B0, 0x5B1657
B_RESUME, B_FLAT = 0x1B2311, 0x1B23CD
# Cave C (One Water Field V1, water_dry_draw): the underwater volume's only CPU gate, in the water pass 0xCB390 (live 0xcb370):
# cmp byte ptr [rsi + 0xea48], dil (ctx+0xEA48 = a probe view) / jne C_SKIP (live 0xcce9f: past the underwater volume).
# rsi = the render context. Its camera at [rsi + 0x158] (NativeRiverWater's CtxCamera, R5a) reads (0, 0) on 1.5.7 (chain4i): cave C reads data cam_xy.
HOOK_C, ORIG_C = 0xCC678, '4038be48ea0000'
C_RESUME, C_SKIP = 0xCC67F, 0xCCEBF
ENGINE_TARGETS = {A_RESUME, A_NOWAVE, WAVE_FN, B_RESUME, B_FLAT, C_RESUME, C_SKIP}
# what each canon address must hold in the running build (live disassembly, first instruction)
EXPECT_LIVE = {
    HOOK_A: 'movss xmm6, dword ptr [rcx + 0x4314]',
    A_RESUME: 'test r8b, r8b',
    A_NOWAVE: 'test sil, sil',
    WAVE_FN: 'mov rax, rsp',
    HOOK_B: 'movss xmm3, dword ptr [rcx + 0x4314]',
    B_RESUME: 'mov rax, qword ptr [rcx + 0x628]',
    B_FLAT: 'mov rdx, rbx',
    SURF_RET: 'movaps xmm7, xmm0',
    HOOK_C: 'cmp byte ptr [rsi + 0xea48], dil',
    C_RESUME: 'jne 0xcce9f',
    C_SKIP: 'lea r14, [rip + 0xa601e2]',
}

SRC = """
wl:
    push rcx
    push r8
    push r9
    push r10
    push r11
    sub rsp, 0x60
    movups xmmword ptr [rsp], xmm0
    movups xmmword ptr [rsp + 0x10], xmm1
    movups xmmword ptr [rsp + 0x20], xmm2
    movups xmmword ptr [rsp + 0x30], xmm3
    movups xmmword ptr [rsp + 0x40], xmm4
    movups xmmword ptr [rsp + 0x50], xmm5
    mov r11, qword ptr [rip + pub]
    call wl_core
    movups xmm0, xmmword ptr [rsp]
    movups xmm1, xmmword ptr [rsp + 0x10]
    movups xmm2, xmmword ptr [rsp + 0x20]
    movups xmm3, xmmword ptr [rsp + 0x30]
    movups xmm4, xmmword ptr [rsp + 0x40]
    movups xmm5, xmmword ptr [rsp + 0x50]
    add rsp, 0x60
    pop r11
    pop r10
    pop r9
    pop r8
    pop rcx
    ret

wl_test:
    push rbx
    mov rbx, r8
    mov r11, rcx
    mov rax, rdx
    call wl_core
    mov dword ptr [rbx], edx
    pop rbx
    ret

wl_core:
    test r11, r11
    jz wl_sea
    cvtss2sd xmm0, dword ptr [rax]
    cvtss2sd xmm2, dword ptr [r11 + 28]
    subsd xmm0, xmm2
    cvtss2sd xmm2, dword ptr [r11 + 12]
    divsd xmm0, xmm2
    cvtss2sd xmm1, dword ptr [rax + 4]
    cvtss2sd xmm3, dword ptr [r11 + 32]
    subsd xmm1, xmm3
    divsd xmm1, xmm2
    xorpd xmm2, xmm2
    comisd xmm0, xmm2
    jb wl_sea
    comisd xmm1, xmm2
    jb wl_sea
    cvttsd2si rcx, xmm0
    cvttsd2si rdx, xmm1
    mov r8, rcx
    shr r8, 5
    mov r9, rdx
    shr r9, 5
    mov r10d, dword ptr [r11 + 20]
    cmp r8, r10
    jae wl_sea
    mov eax, dword ptr [r11 + 24]
    cmp r9, rax
    jae wl_sea
    imul r9, r10
    add r9, r8
    shl r9, 4
    lea r9, [r11 + r9 + 64]
    cmp byte ptr [r9], 0
    jne wl_full
    cmp byte ptr [r9 + 1], 4
    je wl_dry
wl_sea:
    xor eax, eax
    mov edx, 0x7fc00000
    ret
wl_dry:
    mov eax, 0x10004
    mov edx, 0xc61c4000
    ret
wl_full:
    cvtsi2sd xmm2, rcx
    subsd xmm0, xmm2
    cvtsi2sd xmm2, rdx
    subsd xmm1, xmm2
    cvtss2sd xmm5, dword ptr [r9 + 4]
    mov r10d, dword ptr [r9 + 8]
    add r10, r11
    and ecx, 31
    and edx, 31
    movzx r8d, byte ptr [r10]
    lea r8, [r10 + r8*8 + 4]
    mov r9, rdx
    shl r9, 5
    add r9, rcx
    movzx r9d, byte ptr [r8 + r9 + 2178]
    mov eax, r9d
    and eax, 0x7f
    movzx eax, word ptr [r10 + rax*8 + 4]
    test al, al
    jz wl_sea
    cmp al, 4
    je wl_dry
    imul rdx, rdx, 33
    add rdx, rcx
    lea r8, [r8 + rdx*2]
    movzx ecx, word ptr [r8]
    movzx edx, word ptr [r8 + 2]
    movzx r10d, word ptr [r8 + 66]
    movzx r8d, word ptr [r8 + 68]
    cmp ecx, 0xffff
    je wl_nolevel
    cmp edx, 0xffff
    je wl_nolevel
    cmp r10d, 0xffff
    je wl_nolevel
    cmp r8d, 0xffff
    je wl_nolevel
    or eax, 0x10000
    test r9b, 0x80
    jnz wl_step
    cvtsi2sd xmm2, ecx
    divsd xmm2, qword ptr [rip + c100]
    addsd xmm2, xmm5
    cvtsi2sd xmm3, edx
    divsd xmm3, qword ptr [rip + c100]
    addsd xmm3, xmm5
    movsd xmm4, qword ptr [rip + one]
    subsd xmm4, xmm0
    mulsd xmm2, xmm4
    mulsd xmm3, xmm0
    addsd xmm2, xmm3
    cvtsi2sd xmm3, r10d
    divsd xmm3, qword ptr [rip + c100]
    addsd xmm3, xmm5
    mulsd xmm3, xmm4
    cvtsi2sd xmm4, r8d
    divsd xmm4, qword ptr [rip + c100]
    addsd xmm4, xmm5
    mulsd xmm4, xmm0
    addsd xmm3, xmm4
    movsd xmm4, qword ptr [rip + one]
    subsd xmm4, xmm1
    mulsd xmm2, xmm4
    mulsd xmm3, xmm1
    addsd xmm2, xmm3
    jmp wl_out
wl_step:
    comisd xmm0, qword ptr [rip + half]
    jb wl_step_left
    mov ecx, edx
    mov r10d, r8d
wl_step_left:
    comisd xmm1, qword ptr [rip + half]
    jb wl_step_top
    mov ecx, r10d
wl_step_top:
    cvtsi2sd xmm2, ecx
    divsd xmm2, qword ptr [rip + c100]
    addsd xmm2, xmm5
wl_out:
    cvtsd2ss xmm2, xmm2
    movd edx, xmm2
    ret
wl_nolevel:
    mov edx, 0x7fc00000
    ret

cave_a:
    cmp rcx, qword ptr [rip + scene]
    jne a_other
    push rax
    push rdx
    mov rax, rdx
    call wl
    bt eax, 16
    jnc a_native
    cmp dword ptr [rip + cnt_on], 0
    je a_counted
    inc dword ptr [rip + cnt_a]
a_counted:
    push rcx
    mov rcx, qword ptr [rip + surf_ret]
    cmp qword ptr [rbp + 0x38], rcx
    pop rcx
    jne a_take
    cmp al, 4
    jne a_native
a_take:
    movd xmm6, edx
    cmp al, 1
    je a_g
    pop rdx
    pop rax
    jmp {A_NOWAVE:#x}
a_g:
    movzx eax, ah
    pop rdx
    add rsp, 8
    test r8b, r8b
    jz a_g_done
    mov rcx, qword ptr [rcx + 0x628]
    test rcx, rcx
    jz a_g_done
    sub rsp, 0x30
    cvtsi2ss xmm0, eax
    divss xmm0, dword ptr [rip + f255]
    movss dword ptr [rsp + 0x20], xmm0
    mov rdx, qword ptr [rdx]
    call {WAVE_FN:#x}
    mulss xmm0, dword ptr [rsp + 0x20]
    add rsp, 0x30
    addss xmm6, xmm0
a_g_done:
    jmp {A_NOWAVE:#x}
a_native:
    pop rdx
    pop rax
a_other:
    movss xmm6, dword ptr [rcx + 0x4314]
    jmp {A_RESUME:#x}

cave_b:
    cmp rcx, qword ptr [rip + scene]
    jne b_other
    push rax
    push rdx
    lea rax, [r9 + 0x30]
    call wl
    bt eax, 16
    jnc b_native
    cmp al, 4
    jne b_take
    cmp dword ptr [rip + gate_on], 0
    jne b_take
    cmp dword ptr [rip + dry_sea], 0
    jne b_native
b_take:
    cmp dword ptr [rip + cnt_on], 0
    je b_counted
    inc dword ptr [rip + cnt_b]
b_counted:
    movd xmm3, edx
    cmp al, 1
    jne b_flat
    test ah, ah
    jz b_flat
    pop rdx
    pop rax
    jmp {B_RESUME:#x}
b_flat:
    pop rdx
    pop rax
    jmp {B_FLAT:#x}
b_native:
    pop rdx
    pop rax
b_other:
    movss xmm3, dword ptr [rcx + 0x4314]
    jmp {B_RESUME:#x}

cave_c:
    cmp dword ptr [rip + gate_on], 0
    je c_native
    push rax
    push rdx
    lea rax, [rip + cam_xy]
    mov rdx, qword ptr [rax]
    mov qword ptr [rip + c_xy], rdx
    call wl
    mov dword ptr [rip + c_res], eax
    inc dword ptr [rip + cnt_c]
    cmp eax, 0x10004
    pop rdx
    pop rax
    jne c_native
    jmp {C_SKIP:#x}
c_native:
    cmp byte ptr [rsi + 0xea48], dil
    jmp {C_RESUME:#x}

one:
    .quad 0x3ff0000000000000
half:
    .quad 0x3fe0000000000000
c100:
    .quad 0x4059000000000000
f255:
    .long 0x437f0000
code_end:
{PAD}
pub:
    .quad 0
surf_ret:
    .quad 0
cnt_on:
    .long 0
cnt_a:
    .long 0
cnt_b:
    .long 0
    .long 0
scene:
    .quad 0
gate_on:
    .long 0
dry_sea:
    .long 0
cnt_c:
    .long 0
c_res:
    .long 0
c_xy:
    .quad 0
cam_xy:
    .quad 0
"""
LABELS = ('wl', 'wl_test', 'wl_core', 'cave_a', 'cave_b', 'cave_c', 'one', 'half', 'c100', 'f255', 'code_end',
          'pub', 'surf_ret', 'cnt_on', 'cnt_a', 'cnt_b', 'scene', 'gate_on', 'dry_sea', 'cnt_c', 'c_res', 'c_xy', 'cam_xy')
DATA_LAYOUT = {'pub': 0x00, 'surf_ret': 0x08, 'cnt_on': 0x10, 'cnt_a': 0x14, 'cnt_b': 0x18, 'scene': 0x20, 'gate_on': 0x28, 'dry_sea': 0x2C, 'cnt_c': 0x30, 'c_res': 0x34, 'c_xy': 0x38, 'cam_xy': 0x40}


def source(pad):
    return SRC.format(A_NOWAVE=A_NOWAVE, A_RESUME=A_RESUME, WAVE_FN=WAVE_FN, B_RESUME=B_RESUME, B_FLAT=B_FLAT, C_RESUME=C_RESUME, C_SKIP=C_SKIP,
                      PAD=('    .byte ' + ','.join(['0'] * pad)) if pad else '')


def asm_with_labels(ks, src):
    """(bytes, {label: address}): keystone has no symbol dump, so a '.quad label' per label is appended after the data
    and read back (they come after everything else, so nothing before them moves), then cut off."""
    probe = src + '\n' + '\n'.join(f'    .quad {n}' for n in LABELS) + '\n'
    full = bytes(ks.asm(probe, BASE)[0])
    n = 8 * len(LABELS)
    lab = dict(zip(LABELS, struct.unpack_from(f'<{len(LABELS)}Q', full, len(full) - n)))
    blob = bytes(ks.asm(src, BASE)[0])
    assert blob == full[:-n], 'the label probes moved the code'
    return blob, lab


def assemble():
    ks = keystone.Ks(keystone.KS_ARCH_X86, keystone.KS_MODE_64)
    _, lab = asm_with_labels(ks, source(0))
    code_len = lab['code_end'] - BASE
    if code_len > DATA:
        sys.exit(f'code is {code_len:#x} bytes, over the data page at +{DATA:#x}')
    blob, lab = asm_with_labels(ks, source(DATA - code_len))
    assert lab['code_end'] - BASE == code_len and lab['pub'] == BASE + DATA, hex(lab['pub'])
    for k, v in DATA_LAYOUT.items():
        assert lab[k] - BASE - DATA == v, (k, hex(lab[k]))
    assert len(blob) == DATA + 0x48, hex(len(blob))   # (+0x30 .. +0x40: cave C's record; +0x40 the camera xy WaterDryDraw writes, S5 16-11)
    return blob, code_len, lab


def verify_code(blob, code_len, lab):
    """Disassemble the code back: every instruction decodes, every RIP operand / branch lands where it should; the engine
    references (jmp / call rel32 out of the page) are the expected canon set. Returns the relocation offsets."""
    md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_64)
    md.detail = True
    code = blob[:code_len]
    ins = list(md.disasm(code[:lab['one'] - BASE], BASE))
    end = ins[-1].address + ins[-1].size
    if end != lab['one']:
        sys.exit(f'disassembly stops at {end:#x}, constants start at {lab["one"]:#x}')
    starts = {i.address for i in ins}
    relocs, problems, seen = [], [], set()
    named = {v: k for k, v in lab.items()}
    for i in ins:
        if i.mnemonic in ('movaps', 'movapd') or 'lock' in i.mnemonic or i.bytes[0] == 0xF0:
            problems.append(f'{i.address:#x}: {i.mnemonic} (movups only, no lock)')
        if i.bytes[0] in (0xE8, 0xE9) and i.size == 5:
            t = i.address + 5 + struct.unpack_from('<i', i.bytes, 1)[0]
            if BASE <= t < BASE + 0x2000:
                if t not in starts:
                    problems.append(f'{i.address:#x}: {i.mnemonic} into the middle of an instruction')
            else:
                if t not in ENGINE_TARGETS:
                    problems.append(f'{i.address:#x}: {i.mnemonic} to unexpected {t:#x}')
                relocs.append(i.address - BASE)
                seen.add(t)
        elif i.mnemonic.startswith('j') or i.mnemonic == 'call':
            t = int(i.op_str, 16)
            if t not in starts:
                problems.append(f'{i.address:#x}: {i.mnemonic} {i.op_str} not to an instruction')
        if 'rip' in i.op_str:
            disp = i.disp
            t = i.address + i.size + disp
            if t not in named or named[t] not in ('pub', 'surf_ret', 'cnt_on', 'cnt_a', 'cnt_b', 'scene', 'gate_on', 'dry_sea', 'cnt_c', 'c_res', 'c_xy', 'cam_xy', 'one', 'half', 'c100', 'f255'):
                problems.append(f'{i.address:#x}: rip operand to {t:#x}, not a data label')
    if seen != ENGINE_TARGETS:
        problems.append(f'engine targets {sorted(map(hex, seen))} != {sorted(map(hex, ENGINE_TARGETS))}')
    if problems:
        sys.exit('code check failed:\n  ' + '\n  '.join(problems))
    return relocs, ins


# ------------------------------------------------------------------------------------------------- the live DLL (EngineMap)

def load_map(path):
    d = open(path, 'rb').read()
    magic, ver, canon, target, size, nf = struct.unpack_from('<6I', d, 0)
    o = 24
    fb, fe, fn = [], [], []
    for _ in range(nf):
        b, e, n = struct.unpack_from('<3I', d, o)
        o += 12
        fb.append(b); fe.append(e); fn.append(n)
    nd = struct.unpack_from('<I', d, o)[0]
    o += 4
    dc = [struct.unpack_from('<2I', d, o + 8 * i) for i in range(nd)]
    o += 8 * nd
    sites = {}
    if ver >= 2:
        ns = struct.unpack_from('<I', d, o)[0]
        o += 4
        for i in range(ns):
            c, t = struct.unpack_from('<2i', d, o + 8 * i)
            sites[c] = t
    return dict(target=target, size=size, fb=fb, fe=fe, fn=fn, sites=sites)


def canon_to_live(m, c):
    """EngineMap.Rva for code addresses: exact sites first, then the function table."""
    if c in m['sites']:
        return m['sites'][c]
    i = bisect.bisect_right(m['fb'], c) - 1
    if i >= 0 and c < m['fe'][i]:
        return m['fn'][i] + (c - m['fb'][i])
    return -1


def verify_dll(dll, mp):
    import pefile
    pe = pefile.PE(dll, fast_load=True)
    stamp, size = pe.FILE_HEADER.TimeDateStamp, pe.OPTIONAL_HEADER.SizeOfImage
    img = pe.get_memory_mapped_image()
    m = load_map(mp)
    print(f'DLL stamp {stamp:#x} SizeOfImage {size:#x}; map for {m["target"]:#x} / {m["size"]:#x}')
    ok = stamp == m['target'] and size == m['size']
    md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_64)
    for c, want in EXPECT_LIVE.items():
        live = canon_to_live(m, c)
        if live < 0:
            print(f'  canon {c:#x}: NOT MAPPED'); ok = False; continue
        i = next(md.disasm(img[live:live + 16], live))
        got = f'{i.mnemonic} {i.op_str}'.strip()
        if c == C_RESUME:      # the branch aims at C_SKIP wherever this build put it
            want = f'jne {canon_to_live(m, C_SKIP):#x}'
        rip = lambda s: re.sub(r'rip \+ 0x[0-9a-f]+', 'rip + <disp>', s)   # rip-relative data moves between builds (1.5.7)
        good = rip(got) == rip(want)
        ok &= good
        print(f'  canon {c:#x} -> live {live:#x}: {got}{"" if good else "   EXPECTED " + want}')
    for c, orig in ((HOOK_A, ORIG_A), (HOOK_B, ORIG_B), (HOOK_C, ORIG_C)):
        live = canon_to_live(m, c)
        have = img[live:live + len(orig) // 2].hex()
        print(f'  hook {c:#x} (live {live:#x}) bytes {have}: {"match" if have == orig else "DIFFER from " + orig}')
        ok &= have == orig
    # 0x1b1de0's frame: rsp at the hook is 16-aligned, and [rbp+0x38] is the return address
    live_fn = canon_to_live(m, 0x1B1EA0)
    pro = [f'{i.mnemonic} {i.op_str}' for i in md.disasm(img[live_fn:live_fn + 0x11], live_fn)]
    want_pro = ['mov rax, rsp', 'push rbp', 'push rsi', 'push rdi', 'lea rbp, [rax - 0x38]', 'sub rsp, 0x120']
    print(f'  cave A frame ({live_fn:#x}): {"; ".join(pro)} -> {"rsp 16-aligned at the hook, [rbp+0x38] = return" if pro == want_pro else "UNEXPECTED"}')
    ok &= pro == want_pro
    call = canon_to_live(m, SURF_RET) - 5
    i = next(md.disasm(img[call:call + 5], call))
    good = i.mnemonic == 'call' and int(i.op_str, 16) == live_fn
    print(f'  surf listener: {call:#x} {i.mnemonic} {i.op_str} -> {"calls 0x1b1de0 directly" if good else "UNEXPECTED"}')
    ok &= good
    print(f'DLL check: {"PASS" if ok else "FAIL"}')
    return ok


# --------------------------------------------------------------------------------------------------------- C# block

def csharp(blob, code_len, lab, relocs):
    code = blob[:code_len].hex()
    rows = [code[i:i + 160] for i in range(0, len(code), 160)]
    body = ' +\n            '.join(f'"{r}"' for r in rows)
    off = lambda k: lab[k] - BASE
    return (
        '        // <owf-caves> generated by tools/re/water_field_caves.py --csharp; checked by its --check\n'
        f'        private const string Code =\n            {body};\n'
        f'        private const int WlAt = 0x{off("wl"):X}, WlTestAt = 0x{off("wl_test"):X}, CaveAAt = 0x{off("cave_a"):X}, CaveBAt = 0x{off("cave_b"):X}, CaveCAt = 0x{off("cave_c"):X};\n'
        f'        private static readonly int[] Relocs = {{ {", ".join(f"0x{r:X}" for r in relocs)} }};\n'
        '        // </owf-caves>\n')


def check_cs(path, text):
    src = open(path, encoding='utf-8').read().replace('\r\n', '\n')
    a, b = src.find('        // <owf-caves>'), src.find('        // </owf-caves>\n')
    if a < 0 or b < 0:
        sys.exit(f'{path}: no <owf-caves> block')
    have = src[a:b + len('        // </owf-caves>\n')]
    if have != text:
        print('C# block differs; generated:\n' + text)
        return False
    print(f'C# block in {os.path.basename(path)}: identical')
    return True


# ------------------------------------------------------------------------------------------------------------- emulation

def emulate(blob, code_len, lab, scratch):
    """WL against water_field.Reader.at on a synthetic field (every class, step bits, a NO_LEVEL corner, uniform DRY
    tiles), WL's register preservation, and both caves' exits / registers / the wave call's alignment."""
    import random
    import numpy as np
    import unicorn as U
    from unicorn import x86_const as X
    sys.path.insert(0, os.path.join(REPO, 'tools', 'world'))
    import water_field as wf

    os.makedirs(scratch, exist_ok=True)
    data, vec, extra, v1 = synthetic_field(wf, np, scratch)
    rd = wf.Reader(data)
    rd1 = wf.Reader(v1)

    FIELD, STACK, XY, SCENE, WAVEP, FRAME, ENG = 0x10000000, 0x00200000, 0x00300000, 0x00400000, 0x00500000, 0x00600000, 0x00100000
    uc = U.Uc(U.UC_ARCH_X86, U.UC_MODE_64)
    uc.mem_map(BASE, 0x2000)
    uc.mem_write(BASE, blob)
    uc.mem_map(FIELD, (len(data) + 0xFFF) & ~0xFFF)
    uc.mem_write(FIELD, data)
    for a in (STACK, XY, SCENE, WAVEP, FRAME):
        uc.mem_map(a, 0x10000)
    # the engine targets: pages of nops (the hooks stop there) and the wave function's stub
    # (each target's page and the next: a translation block from a target near a page end decodes on past it -- C_SKIP is at +0xEBF)
    for t in sorted({p for t in ENGINE_TARGETS for p in (t & ~0xFFF, (t & ~0xFFF) + 0x1000)}):
        uc.mem_map(t, 0x1000)
        uc.mem_write(t, b'\x90' * 0x1000)
    WAVE_VALUE = 0.75
    stub = bytes(keystone.Ks(keystone.KS_ARCH_X86, keystone.KS_MODE_64).asm(
        'movss xmm0, dword ptr [rip + wv]\nret\nwv:\n.long ' + hex(struct.unpack('<I', struct.pack('<f', WAVE_VALUE))[0]), WAVE_FN)[0])
    uc.mem_write(WAVE_FN, stub)
    GP = [X.UC_X86_REG_RAX, X.UC_X86_REG_RBX, X.UC_X86_REG_RCX, X.UC_X86_REG_RDX, X.UC_X86_REG_RSI, X.UC_X86_REG_RDI,
          X.UC_X86_REG_RBP, X.UC_X86_REG_RSP, X.UC_X86_REG_R8, X.UC_X86_REG_R9, X.UC_X86_REG_R10, X.UC_X86_REG_R11,
          X.UC_X86_REG_R12, X.UC_X86_REG_R13, X.UC_X86_REG_R14, X.UC_X86_REG_R15]
    GPN = ['rax', 'rbx', 'rcx', 'rdx', 'rsi', 'rdi', 'rbp', 'rsp', 'r8', 'r9', 'r10', 'r11', 'r12', 'r13', 'r14', 'r15']
    XMM = [getattr(X, f'UC_X86_REG_XMM{i}') for i in range(16)]
    rnd = random.Random(5)
    f32 = lambda v: struct.unpack('<f', struct.pack('<f', v))[0]
    bits = lambda v: struct.unpack('<I', struct.pack('<f', v))[0]

    def randomise(rsp_mod):
        for r in GP:
            uc.reg_write(r, rnd.getrandbits(64))
        for r in XMM:
            uc.reg_write(r, rnd.getrandbits(128))
        rsp = STACK + 0x8000 - rsp_mod
        uc.reg_write(X.UC_X86_REG_RSP, rsp)
        return rsp

    def snapshot():
        return [uc.reg_read(r) for r in GP], [uc.reg_read(r) for r in XMM]

    exits = {}

    def on_code(u, addr, size, _):
        exits['at'] = addr
        if addr == WAVE_FN:
            exits['wave_rsp'] = u.reg_read(X.UC_X86_REG_RSP)
            exits['wave_rcx'] = u.reg_read(X.UC_X86_REG_RCX)
            exits['wave_rdx'] = u.reg_read(X.UC_X86_REG_RDX)
            return
        u.emu_stop()

    for t in ENGINE_TARGETS:
        uc.hook_add(U.UC_HOOK_CODE, on_code, begin=t, end=t)
    RET = BASE + 0x1FF0   # a return address in our data page's unused tail: emulation stops there

    def call(entry, rsp_mod=0):
        rsp = uc.reg_read(X.UC_X86_REG_RSP) - 8
        uc.mem_write(rsp, struct.pack('<Q', RET))
        uc.reg_write(X.UC_X86_REG_RSP, rsp)
        uc.emu_start(BASE + entry, RET)

    def expect(x, y):
        c, v = rd.at(x, y)
        return c, v

    # (1) the thunk on the gates' vectors and extra points, against Reader.at bit for bit (f32)
    pts = [(x, y) for x, y, _, _ in vec] + extra
    bad = 0
    for k, (x, y) in enumerate(pts):
        x, y = f32(x), f32(y)
        randomise(rnd.choice((0, 8)))
        uc.mem_write(XY, struct.pack('<ff', x, y))
        uc.reg_write(X.UC_X86_REG_RCX, FIELD)
        uc.reg_write(X.UC_X86_REG_RDX, XY)
        uc.reg_write(X.UC_X86_REG_R8, XY + 0x100)
        call(lab['wl_test'] - BASE)
        st = uc.reg_read(X.UC_X86_REG_RAX) & 0xFFFFFFFF
        lv = struct.unpack('<f', uc.mem_read(XY + 0x100, 4))[0]
        c, v = expect(x, y)
        valid = bool(st & 0x10000)
        okc = (st & 0xFF) == (c if (v is not None or c != wf.SEA) else 0)
        okv = (v is None and not valid) or (v is not None and valid and bits(lv) == bits(f32(v)))
        if not (okc and okv):
            bad += 1
            if bad <= 10:
                print(f'  WL mismatch at ({x:.3f},{y:.3f}): status {st:#x} level {lv} vs Reader ({c}, {v})')
    print(f'WL (thunk) = Reader.at: {len(pts) - bad} of {len(pts)} bit-identical (f32)')
    ok = bad == 0
    # the C# self-test's pair: WL on the vectors' own field (v1, unedited) against their expected values. The expected
    # levels come from the builder's unquantised arrays, the file holds 1 cm steps: Python's own gate allows 1.1 cm.
    FIELD1 = 0x20000000
    uc.mem_map(FIELD1, (len(v1) + 0xFFF) & ~0xFFF)
    uc.mem_write(FIELD1, v1)
    vbad, worst = 0, 0.0
    for x, y, e, c in vec:
        randomise(0)
        uc.mem_write(XY, struct.pack('<ff', x, y))
        uc.reg_write(X.UC_X86_REG_RCX, FIELD1)
        uc.reg_write(X.UC_X86_REG_RDX, XY)
        uc.reg_write(X.UC_X86_REG_R8, XY + 0x100)
        call(lab['wl_test'] - BASE)
        st = uc.reg_read(X.UC_X86_REG_RAX) & 0xFFFFFFFF
        lv = struct.unpack('<f', uc.mem_read(XY + 0x100, 4))[0]
        rc, rv = rd1.at(x, y)
        if (st & 0xFF) != c or (st & 0xFF) != rc:
            vbad += 1
            continue
        if np.isnan(e):
            vbad += 0 if not st & 0x10000 else 1
            continue
        worst = max(worst, abs(lv - e))
        vbad += 0 if (st & 0x10000 and abs(lv - e) <= 0.011) else 1
    print(f'WL on the v1 field vs the vectors: {len(vec) - vbad} of {len(vec)} (class equal, level within 1.1 cm; worst {worst * 1000:.2f} mm)')
    ok &= vbad == 0

    # (2) WL itself (the published pointer): every register but rax / rdx preserved, any stack alignment
    uc.mem_write(BASE + DATA, struct.pack('<Q', FIELD))
    bad = 0
    for x, y in rnd.sample(pts, 400):
        x, y = f32(x), f32(y)
        randomise(rnd.choice((0, 4, 8, 12)))
        uc.mem_write(XY, struct.pack('<ff', x, y))
        uc.reg_write(X.UC_X86_REG_RAX, XY)
        g0, x0 = snapshot()
        call(lab['wl'] - BASE)
        g1, x1 = snapshot()
        diff = [GPN[i] for i in range(16) if g0[i] != g1[i] and GPN[i] not in ('rax', 'rdx')] + [f'xmm{i}' for i in range(16) if x0[i] != x1[i]]
        c, v = expect(x, y)
        st, lv = g1[0] & 0xFFFFFFFF, g1[3] & 0xFFFFFFFF
        good = not diff and ((v is None and not st & 0x10000) or (v is not None and lv == bits(f32(v))))
        if not good:
            bad += 1
            if bad <= 5:
                print(f'  WL at ({x:.2f},{y:.2f}): changed {diff}, status {st:#x}, level {lv:#x} vs {v}')
    print(f'WL registers: {400 - bad} of 400 calls preserve every register but rax / rdx, level right')
    ok &= bad == 0

    # (3) cave A and cave B on a synthetic engine context
    SEA_LEVEL = 26.9
    uc.mem_write(SCENE + 0x4314, struct.pack('<f', SEA_LEVEL))
    uc.mem_write(BASE + DATA + 0x20, struct.pack('<Q', SCENE))
    surf = 0x5B2507   # any value: the surf return address
    uc.mem_write(BASE + DATA + 8, struct.pack('<Q', surf))
    by_class = {}
    for x, y in pts:
        c, v = expect(f32(x), f32(y))
        by_class.setdefault((c, v is None), []).append((f32(x), f32(y)))
    cases = []
    for key, lst in by_class.items():
        cases += [(key, p) for p in rnd.sample(lst, min(len(lst), 60))]
    bad = 0
    for (c, none), (x, y) in cases:
        for wave_flag in (0, 1):
            for wave_ptr in (0, WAVEP):
                for at_surf in (False, True):
                    rsp = randomise(0)   # 16-aligned at the hook [V 0x1b1de0's prologue]
                    uc.mem_write(XY, struct.pack('<ff', x, y))
                    uc.mem_write(SCENE + 0x628, struct.pack('<Q', wave_ptr))
                    rbp = STACK + 0xC000
                    uc.mem_write(rbp + 0x38, struct.pack('<Q', surf if at_surf else 0x123456789))
                    uc.reg_write(X.UC_X86_REG_RBP, rbp)
                    uc.reg_write(X.UC_X86_REG_RCX, SCENE)
                    uc.reg_write(X.UC_X86_REG_RDX, XY)
                    uc.reg_write(X.UC_X86_REG_R8, (rnd.getrandbits(56) << 8) | wave_flag)
                    g0, x0 = snapshot()
                    exits.clear()
                    uc.emu_start(lab['cave_a'], 0)
                    g1, x1 = snapshot()
                    at = exits.get('at')
                    l6 = struct.unpack('<f', struct.pack('<I', x1[6] & 0xFFFFFFFF))[0]
                    v = None if none else expect(x, y)[1]
                    native = v is None or (at_surf and c != wf.DRY)
                    if native:
                        want_at, want6 = A_RESUME, f32(SEA_LEVEL)
                    elif c == wf.G:
                        S = palette_s(data, x, y)
                        w = (f32(f32(S / 255.0) * f32(WAVE_VALUE)) if (wave_flag and wave_ptr) else 0.0)
                        want_at, want6 = A_NOWAVE, f32(f32(v) + w)
                    else:
                        want_at, want6 = A_NOWAVE, f32(v)
                    # G: rax (S) and, with the wave flag, rcx ([scene+0x628], as native's 0x1b1e27) change; with the wave call
                    # every volatile register may (native calls 0x2f7d00 there too)
                    g_path = c == wf.G and not native
                    vol = ('rax', 'rcx', 'rdx', 'r8', 'r9', 'r10', 'r11') if (g_path and wave_flag and wave_ptr) else \
                          ('rax', 'rcx') if (g_path and wave_flag) else ('rax',) if g_path else ()
                    diff = [GPN[i] for i in range(16) if g0[i] != g1[i] and GPN[i] not in vol]
                    xdiff = [f'xmm{i}' for i in range(16) if i != 6 and x0[i] != x1[i] and not (len(vol) > 2 and i < 6)]
                    up6 = x1[6] >> 32
                    good = at == want_at and bits(l6) == bits(want6) and not diff and not xdiff and up6 == 0
                    if 'wave_rsp' in exits:
                        good &= exits['wave_rsp'] % 16 == 8 and exits['wave_rcx'] == WAVEP and exits['wave_rdx'] == struct.unpack('<Q', struct.pack('<ff', x, y))[0]
                    elif c == wf.G and not native and wave_flag and wave_ptr:
                        good = False
                    if not good:
                        bad += 1
                        if bad <= 8:
                            print(f'  cave A ({c}, none={none}, wave {wave_flag}/{wave_ptr:#x}, surf {at_surf}) at ({x:.2f},{y:.2f}): exit {at and hex(at)} want {want_at:#x}, '
                                  f'xmm6 {l6} want {want6}, changed {diff + xdiff}, wave call {exits.get("wave_rsp") and hex(exits["wave_rsp"])}')
    print(f'cave A: {len(cases) * 8 - bad} of {len(cases) * 8} contexts take the right exit with the right xmm6 and keep the rest')
    ok &= bad == 0
    bad = 0
    for (c, none), (x, y), (gate_b, dsea) in [(cs, p, g) for cs, p in cases for g in ((0, 0), (0, 1), (1, 0), (1, 1))]:
        uc.mem_write(BASE + DATA + 0x28, struct.pack('<I', gate_b))   # gate_on: V1 draws DRY dry (no sea there)
        uc.mem_write(BASE + DATA + 0x2C, struct.pack('<I', dsea))     # dry_sea: DRY under a hull reads the drawn sea (the hotfix)
        randomise(0)
        uc.mem_write(FRAME + 0x30, struct.pack('<ff', x, y))
        uc.reg_write(X.UC_X86_REG_R9, FRAME)
        uc.reg_write(X.UC_X86_REG_RCX, SCENE)
        g0, x0 = snapshot()
        exits.clear()
        uc.emu_start(lab['cave_b'], 0)
        g1, x1 = snapshot()
        at = exits.get('at')
        l3 = struct.unpack('<f', struct.pack('<I', x1[3] & 0xFFFFFFFF))[0]
        v = None if none else expect(x, y)[1]
        if v is None or (expect(x, y)[0] == wf.DRY and dsea and not gate_b):
            want_at, want3 = B_RESUME, f32(SEA_LEVEL)
        elif c == wf.G and palette_s(data, x, y) > 0:
            want_at, want3 = B_RESUME, f32(v)
        else:
            want_at, want3 = B_FLAT, f32(v)
        diff = [GPN[i] for i in range(16) if g0[i] != g1[i]] + [f'xmm{i}' for i in range(16) if i != 3 and x0[i] != x1[i]]
        good = at == want_at and bits(l3) == bits(want3) and not diff and (x1[3] >> 32) == 0
        if not good:
            bad += 1
            if bad <= 8:
                print(f'  cave B ({c}, none={none}) at ({x:.2f},{y:.2f}): exit {at and hex(at)} want {want_at:#x}, xmm3 {l3} want {want3}, changed {diff}')
    g_s = sorted({palette_s(data, x, y) for (c, none), (x, y) in cases if c == wf.G and not none})
    uc.mem_write(BASE + DATA + 0x28, struct.pack('<I', 0))
    uc.mem_write(BASE + DATA + 0x2C, struct.pack('<I', 0))
    print(f'cave B: {4 * len(cases) - bad} of {4 * len(cases)} contexts (gate_on x dry_sea) take the right exit with the right xmm3 and keep the rest '
          f'(G cells with S in {g_s})')
    ok &= bad == 0
    # (3c) cave C, the underwater gate: gate_on 0 -> the original compare and C_RESUME for every camera; gate_on 1 -> a camera
    # over DRY goes to C_SKIP, any other class (and an unpublished field) to the original compare and C_RESUME. Every GP and
    # xmm register kept on both exits; on C_RESUME the flags are the original cmp's (ZF = [rsi+0xea48] == dil).
    CTX = 0x00700000   # a render context of its own: [rsi + 0x158] camera xy, [rsi + 0xea48] the probe-view byte
    uc.mem_map(CTX, 0x10000)
    bad, seen_skip, seen_res = 0, 0, 0
    for gate in (0, 1):
        uc.mem_write(BASE + DATA + 0x28, struct.pack('<I', gate))
        for (c, none), (x, y) in cases:
            for probe in (0, 1):
                randomise(0)
                rdi = uc.reg_read(X.UC_X86_REG_RDI)
                uc.reg_write(X.UC_X86_REG_RSI, CTX)
                uc.mem_write(CTX + 0x158, struct.pack('<ff', 0.0, 0.0))   # (1.5.7: the old context camera reads 0, 0)
                uc.mem_write(BASE + DATA + 0x40, struct.pack('<ff', x, y))
                uc.mem_write(CTX + 0xEA48, bytes([(rdi & 0xFF) ^ probe]))   # probe 0: equal to dil (ZF 1); 1: differs
                cnt0 = struct.unpack('<I', uc.mem_read(BASE + DATA + 0x30, 4))[0]
                g0, x0 = snapshot()
                exits.clear()
                try:
                    uc.emu_start(lab['cave_c'], 0)
                except U.UcError as e:
                    print(f'  cave C emulation error {e} at rip {uc.reg_read(X.UC_X86_REG_RIP):#x}, rsp {uc.reg_read(X.UC_X86_REG_RSP):#x}, rax {uc.reg_read(X.UC_X86_REG_RAX):#x}'); raise
                g1, x1 = snapshot()
                at = exits.get('at')
                dry = (not none) and expect(x, y)[0] == wf.DRY
                want = C_SKIP if (gate and dry) else C_RESUME
                zf = (uc.reg_read(X.UC_X86_REG_EFLAGS) >> 6) & 1
                good = at == want and g0 == g1 and x0 == x1 and (want == C_SKIP or zf == (1 - probe))
                # (S5 16-11: cave C's record -- armed, each pass counted, the camera xy it read and WL's answer kept; off, untouched)
                cnt1 = struct.unpack('<I', uc.mem_read(BASE + DATA + 0x30, 4))[0]
                res1 = struct.unpack('<I', uc.mem_read(BASE + DATA + 0x34, 4))[0]
                xy1 = struct.unpack('<ff', uc.mem_read(BASE + DATA + 0x38, 8))
                if gate:
                    good &= cnt1 == cnt0 + 1 and xy1 == struct.unpack('<ff', struct.pack('<ff', x, y)) and ((res1 == 0x10004) == dry)
                else:
                    good &= cnt1 == cnt0
                seen_skip += want == C_SKIP
                seen_res += want == C_RESUME
                if not good:
                    bad += 1
                    if bad <= 8:
                        print(f'  cave C (gate {gate}, {c}, none={none}, probe {probe}) at ({x:.2f},{y:.2f}): exit {at and hex(at)} want {want:#x}, zf {zf}, '
                              f'changed {[GPN[i] for i in range(16) if g0[i] != g1[i]] + [f"xmm{i}" for i in range(16) if x0[i] != x1[i]]}')
    uc.mem_write(BASE + DATA + 0x28, struct.pack('<I', 0))
    print(f'cave C: {4 * len(cases) - bad} of {4 * len(cases)} contexts take the right exit, keep every register and the compare\'s flags '
          f'({seen_skip} skips over DRY, {seen_res} native)')
    ok &= bad == 0 and seen_skip > 0
    # (4) counters (cnt_on) and the null pointer (every lookup a miss)
    uc.mem_write(BASE + DATA + 0x10, struct.pack('<I', 1))
    (c, none), (x, y) = next(cs for cs in cases if cs[0] == (wf.L, False))
    rbp = STACK + 0xC000
    uc.mem_write(rbp + 0x38, struct.pack('<Q', 1))

    def a_context():
        randomise(0)
        uc.mem_write(XY, struct.pack('<ff', x, y))
        uc.reg_write(X.UC_X86_REG_RCX, SCENE); uc.reg_write(X.UC_X86_REG_RDX, XY); uc.reg_write(X.UC_X86_REG_RBP, rbp)
    a_context()
    uc.emu_start(lab['cave_a'], 0)
    cnt = struct.unpack('<I', uc.mem_read(BASE + DATA + 0x14, 4))[0]
    # another scene (the campaign map, a native mission): native, with that scene's own level, before any lookup
    OTHER = SCENE + 0x8000
    uc.mem_write(OTHER + 0x4314, struct.pack('<f', -100.0))
    others = []
    for entry, reg, out in ((lab['cave_a'], X.UC_X86_REG_RCX, 6), (lab['cave_b'], X.UC_X86_REG_RCX, 3)):
        a_context()
        uc.mem_write(FRAME + 0x30, struct.pack('<ff', x, y)); uc.reg_write(X.UC_X86_REG_R9, FRAME)
        uc.reg_write(reg, OTHER)
        g0, x0 = snapshot()
        exits.clear()
        uc.emu_start(entry, 0)
        g1, x1 = snapshot()
        lv = struct.unpack('<f', struct.pack('<I', x1[out] & 0xFFFFFFFF))[0]
        others.append(exits.get('at') in (A_RESUME, B_RESUME) and lv == -100.0 and g0 == g1
                      and all(x0[i] == x1[i] for i in range(16) if i != out))
    cnt2 = struct.unpack('<I', uc.mem_read(BASE + DATA + 0x14, 4))[0]
    uc.mem_write(BASE + DATA, struct.pack('<Q', 0))
    a_context()
    exits.clear()
    uc.emu_start(lab['cave_a'], 0)
    unpub = exits.get('at') == A_RESUME
    print(f'counter after one counted hit: {cnt}; another scene -> native, registers kept, not counted: {others} / {cnt2 == cnt}; '
          f'unpublished pointer -> native exit: {unpub}')
    ok &= cnt == 1 and unpub and all(others) and cnt2 == cnt
    print(f'emulation: {"PASS" if ok else "FAIL"}')
    return ok


def palette_s(data, x, y):
    """S (0..255) of the palette entry under (x, y) (Reader.at's walk, for G cells)."""
    (_, _, _, lat, tile, tx, ty, ox, oy, _) = struct.unpack_from('<4sIffIIIffI', data, 0)
    fx, fy = (x - ox) / lat, (y - oy) / lat
    ci, cj = int(fy), int(fx)
    t_i, t_j = ci // tile, cj // tile
    kind, ucls, _, base, off, _ = struct.unpack_from('<BBHfII', data, 64 + 16 * (t_i * tx + t_j))
    npal = data[off]
    b = data[off + 4 + 8 * npal + 2 * (tile + 1) ** 2 + (ci - t_i * tile) * tile + (cj - t_j * tile)]
    return data[off + 4 + 8 * (b & 0x7F) + 1]


def synthetic_field(wf, np, scratch):
    """A 6 x 6 tile field (1.5 km) through water_field.build / encode / gates, then edited to hold what field v1 never
    makes: a G body (S 128 and S 0), VISUAL, step bits, a NO_LEVEL corner. Writes field, vectors and extra points
    (x, y, Reader.at's class and level) into scratch; returns (field bytes, vectors, extra points)."""
    rng = np.random.default_rng(11)
    size = 6 * 256.0
    sp = 8.0
    nv = int(size / sp) + 1
    yy, xx = np.mgrid[0:nv, 0:nv] * sp
    H = (30.0 + 25.0 * np.sin(xx / 300.0) * np.cos(yy / 260.0) + 0.002 * xx).astype(np.float32)
    sea = 26.6
    planes = [(300.0, 400.0, 180.0, 120.0, 41.37), (330.0, 420.0, 60.0, 60.0, 43.05), (900.0, 1100.0, 300.0, 90.0, 55.512),
              (1300.0, 300.0, 70.0, 200.0, 33.3), (700.0, 700.0, 40.0, 40.0, 26.7)]
    dry = lambda X, Y: (X > 1000) & (X < 1500) & (Y > 600) & (Y < 1000)
    field = wf.build(H, sp, sea, planes, dry, size, log=lambda s: None)
    # a uniform DRY tile and the origin away from 0 (vectors stay world-local, as main() writes them: origin 0 here)
    v1 = wf.encode(field, 0.0, 0.0)
    ok, lines, vec = wf.gates(field, v1, H, sp, planes, n_vec=4000, log=lambda s: None)
    look = next(l for l in lines if 'lookup = vectors' in l)
    print(f'synthetic field v1 gate: {look} (the terrain gates do not apply to this made-up ground)')
    with open(os.path.join(scratch, 'owf_field_v1.bin'), 'wb') as fh:   # the vectors' own field (the C# self-test pair)
        fh.write(v1)
    data = bytearray(v1)
    rd = wf.Reader(bytes(data))
    # edits: in the first full tile with an L entry: that entry -> G (S 128); a second full tile's L -> G S 0; a third -> VISUAL;
    # step bits on some cells; one corner NO_LEVEL
    tx, ty = rd.tx, rd.ty
    full = []
    for k in range(tx * ty):
        kind, ucls, _, base, off, _ = struct.unpack_from('<BBHfII', data, 64 + 16 * k)
        if kind:
            npal = data[off]
            pal = [data[off + 4 + 8 * p] for p in range(npal)]
            if wf.L in pal:
                full.append((k, off, npal, pal.index(wf.L)))
    edits = [(wf.G, 128), (wf.G, 0), (wf.VISUAL, 0)]
    for (k, off, npal, p), (cls, s) in zip(full, edits):
        data[off + 4 + 8 * p] = cls
        data[off + 4 + 8 * p + 1] = s
    for k, off, npal, p in full:
        idx = off + 4 + 8 * npal + 2 * 33 * 33
        for c in range(0, 1024, 7):
            data[idx + c] |= 0x80
    k, off, npal, p = full[-1]
    lev = off + 4 + 8 * npal
    idx = lev + 2 * 33 * 33
    for c in range(1024):
        if data[idx + c] & 0x7F == p:
            r, cc = divmod(c, 32)
            struct.pack_into('<H', data, lev + 2 * (r * 33 + cc), 65535)
            break
    data = bytes(data)
    rd = wf.Reader(data)
    extra = [(float(rng.random() * size * 1.1 - 0.05 * size), float(rng.random() * size * 1.1 - 0.05 * size)) for _ in range(6000)]
    for k, off, npal, p in full:   # dense points in the edited tiles
        t_i, t_j = divmod(k, tx)
        extra += [(float((t_j * 32 + rng.random() * 32) * 8), float((t_i * 32 + rng.random() * 32) * 8)) for _ in range(800)]
    extra += [(0.0, 0.0), (-0.0, 5.0), (-1e-3, 5.0), (size - 1e-3, 5.0), (size, 5.0), (5.0, size), (8.0, 8.0), (4.0, 4.0), (12.0, 12.0)]
    classes = {}
    with open(os.path.join(scratch, 'owf_field.bin'), 'wb') as fh:
        fh.write(data)
    wf.write_vectors(os.path.join(scratch, 'owf_vectors.bin'), vec)
    with open(os.path.join(scratch, 'owf_extra.bin'), 'wb') as fh:   # x, y (f32), class u8 x3 pad, level f32 (NaN none)
        fh.write(struct.pack('<4sI', b'OWFX', len(extra)))
        for x, y in extra:
            xf, yf = struct.unpack('<ff', struct.pack('<ff', x, y))
            c, v = rd.at(xf, yf)
            classes[c] = classes.get(c, 0) + 1
            fh.write(struct.pack('<ffBxxxf', xf, yf, c, float('nan') if v is None else v))
    print(f'synthetic field: {len(data)} B, {rd.full} full tiles of {tx * ty}; {len(vec)} vectors; {len(extra)} extra points, classes {dict(sorted(classes.items()))}')
    return data, vec, extra, v1


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--dll', default=GAME_DLL)
    ap.add_argument('--map', default=os.path.join(REPO, 'CalradiaWorldEngine', 'EngineMaps', '6aeb01c6.bin'))
    ap.add_argument('--check', default=None, help='WaterFieldPatch.cs: its <owf-caves> block must equal the generated one')
    ap.add_argument('--emulate', default=None, help='scratch dir: synthetic field + unicorn emulation of WL and the caves')
    ap.add_argument('--csharp', action='store_true', help='print the C# block')
    ap.add_argument('--list', action='store_true', help='print the disassembly')
    a = ap.parse_args()
    blob, code_len, lab = assemble()
    relocs, ins = verify_code(blob, code_len, lab)
    print(f'code {code_len} B (data page at +{DATA:#x}); wl +{lab["wl"] - BASE:#x}, wl_test +{lab["wl_test"] - BASE:#x}, '
          f'cave_a +{lab["cave_a"] - BASE:#x}, cave_b +{lab["cave_b"] - BASE:#x}, cave_c +{lab["cave_c"] - BASE:#x}; engine rel32 at {[hex(r) for r in relocs]}')
    if a.list:
        named = {v: k for k, v in lab.items()}
        for i in ins:
            if i.address in named:
                print(f'{named[i.address]}:')
            print(f'  +{i.address - BASE:#05x}: {i.bytes.hex():<28} {i.mnemonic} {i.op_str}')
    ok = True
    if os.path.exists(a.dll):
        ok &= verify_dll(a.dll, a.map)
    else:
        print(f'(no DLL at {a.dll}: live checks skipped)')
    text = csharp(blob, code_len, lab, relocs)
    if a.csharp:
        print(text)
    if a.check:
        ok &= check_cs(a.check, text)
    if a.emulate:
        ok &= emulate(blob, code_len, lab, a.emulate)
    print('ALL PASS' if ok else 'FAILED')
    sys.exit(0 if ok else 1)


if __name__ == '__main__':
    main()
