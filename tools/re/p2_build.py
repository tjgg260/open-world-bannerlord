# Builds P2 (angle block) for TaleWorlds.Native.dll 6ac88eb2: hook at 0x5b7d55 + cave at 0xa25a40.
import sys, struct, keystone, capstone, pefile
CAVE = 0xa25a40
HOOK = 0x5b7d55
asm = r"""
    cmp r12d, 0x13
    je chamber
    cmp r12d, 1
    je native
    cmp r12d, 2
    je native
    test r11b, r11b
    jne native
    lea eax, [rbx-4]
    cmp eax, 4
    ja native
    cmp r14d, 3
    ja native
    mov ecx, dword ptr [r13+0x10]
    cmp ecx, dword ptr [rip+n_slot]
    jae native
    mov rax, qword ptr [rip+swing_slot]
    movss xmm0, dword ptr [rax+rcx*4]
    ucomiss xmm0, xmm0
    jp native
    mov ecx, dword ptr [r15+0x10]
    cmp ecx, dword ptr [rip+n_slot]
    jae native
    mov rax, qword ptr [rip+guard_slot]
    movss xmm1, dword ptr [rax+rcx*4]
    ucomiss xmm1, xmm1
    jp native
    call_test_1:
    movss xmm2, dword ptr [rip+c180]
    subss xmm2, xmm0
    subss xmm2, xmm1
    movaps xmm3, xmm2
    mulss xmm3, dword ptr [rip+cinv360]
    roundss xmm3, xmm3, 8
    mulss xmm3, dword ptr [rip+c360]
    subss xmm2, xmm3
    mulss xmm2, xmm2
    movss xmm3, dword ptr [rip+tol_slot]
    mulss xmm3, xmm3
    comiss xmm2, xmm3
    ja not_blocked
    mov ebx, r14d
    shr ebx, 1
    xor ebx, r14d
    add ebx, 4
native:
    jmp 0x5b7d6e
chamber:
    cmp byte ptr [rsp+0x248], 0
    je native_chamber
    test r11b, r11b
    jne native_chamber
    mov ecx, dword ptr [r13+0x10]
    cmp ecx, dword ptr [rip+n_slot]
    jae native_chamber
    mov rax, qword ptr [rip+swing_slot]
    movss xmm0, dword ptr [rax+rcx*4]
    ucomiss xmm0, xmm0
    jp native_chamber
    mov ecx, dword ptr [r15+0x10]
    cmp ecx, dword ptr [rip+n_slot]
    jae native_chamber
    movss xmm1, dword ptr [rax+rcx*4]
    ucomiss xmm1, xmm1
    jp native_chamber
    movss xmm2, dword ptr [rip+c180]
    subss xmm2, xmm0
    subss xmm2, xmm1
    movaps xmm3, xmm2
    mulss xmm3, dword ptr [rip+cinv360]
    roundss xmm3, xmm3, 8
    mulss xmm3, dword ptr [rip+c360]
    subss xmm2, xmm3
    mulss xmm2, xmm2
    movss xmm3, dword ptr [rip+tol_slot]
    mulss xmm3, xmm3
    comiss xmm2, xmm3
    ja not_blocked
    mov ebp, 3
    jmp 0x5b8737
native_chamber:
    jmp 0x5b85cc
not_blocked:
    jmp 0x5b896f
    int3
    int3
    int3
    int3
    int3
    int3
    int3
    int3
data:
"""
ks = keystone.Ks(keystone.KS_ARCH_X86, keystone.KS_MODE_64)
# two-pass: assemble code with placeholder data labels resolved after measuring
def build(data_at):
    labels = {'swing_slot': data_at, 'guard_slot': data_at+8, 'n_slot': data_at+16, 'tol_slot': data_at+20,
              'c180': data_at+24, 'c360': data_at+28, 'cinv360': data_at+32}
    src = asm
    for k, v in labels.items(): src = src.replace(f'[rip+{k}]', f'[rip+{v:#x}-$]')
    # keystone: use absolute rip-relative form "[rip + target - next]" is awkward; use explicit absolute with rel
    return labels
# keystone supports 'dword ptr [rip + X]' as displacement only; so resolve by assembling with absolute addressing trick:
def assemble(data_at):
    labels = {'swing_slot': data_at, 'guard_slot': data_at+8, 'n_slot': data_at+16, 'tol_slot': data_at+20,
              'c180': data_at+24, 'c360': data_at+28, 'cinv360': data_at+32}
    lines = []
    for ln in asm.strip().splitlines():
        lines.append(ln)
    out = b''; addr = CAVE; labmap = {}
    # first pass to get label addresses (code labels) with dummy rip disp
    def asm_lines(labaddr):
        code = b''; a = CAVE; addrs = {}
        for ln in lines:
            s = ln.strip()
            if not s: continue
            if s.endswith(':'): addrs[s[:-1]] = a; continue
            for k, v in labels.items():
                if f'[rip+{k}]' in s: s = s.replace(f'[rip+{k}]', '[rip+DISP]'); tgt = v; break
            else: tgt = None
            for k, v in labaddr.items():
                import re
                s = re.sub(rf'\b{k}\b(?!:)', hex(v), s) if (s.split()[0].startswith('j')) else s
            if tgt is not None:
                # assemble once to get length, then fix disp
                enc, _ = ks.asm(s.replace('DISP', '0'), a)
                enc = bytes(enc); disp = tgt - (a + len(enc))
                enc2, _ = ks.asm(s.replace('DISP', hex(disp) if disp >= 0 else '-'+hex(-disp)), a)
                enc2 = bytes(enc2); assert len(enc2) == len(enc)
                code += enc2; a += len(enc2)
            else:
                enc, _ = ks.asm(s, a); enc = bytes(enc); code += enc; a += len(enc)
        return code, addrs
    labaddr = {k: CAVE for k in ('chamber','native','native_chamber','not_blocked','call_test_1')}
    for _ in range(4):
        code, addrs = asm_lines(labaddr)
        if addrs == {**labaddr, **addrs} and all(labaddr[k]==addrs[k] for k in labaddr): break
        labaddr = {k: addrs[k] for k in labaddr}
    return code, addrs, labels
# fixed data block offset: place data at a 16-aligned address after code
code, addrs, labels = assemble(CAVE + 0x200)
data_at = (CAVE + len(code) + 15) & ~15
code, addrs, labels = assemble(data_at)
assert CAVE + len(code) <= data_at
pad = b'\xcc' * (data_at - CAVE - len(code))
data = struct.pack('<QQIfff', 0, 0, 0, 30.0, 180.0, 360.0) + struct.pack('<f', 1.0/360.0)
blob = code + pad + data
md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_64)
for i in md.disasm(code, CAVE): print(f'{i.address:#x}: {i.bytes.hex(" "):<34} {i.mnemonic} {i.op_str}')
print('labels', {k: hex(v) for k, v in addrs.items()})
print('data at', hex(data_at), {k: hex(v) for k, v in labels.items()})
print('CAVE BLOB', hex(CAVE), len(blob))
print(blob.hex())
hook = bytes(ks.asm(f'jmp {CAVE:#x}', HOOK)[0]) + b'\xcc' * 7
print('HOOK', hex(HOOK), hook.hex(' '))
for i in md.disasm(hook[:5], HOOK): print(f'  {i.address:#x}: {i.mnemonic} {i.op_str}')
p = pefile.PE(sys.argv[1], fast_load=True); img = p.get_memory_mapped_image()
print('HOOK orig', img[HOOK:HOOK+12].hex(' '))
print('CAVE orig (must be zero)', set(img[CAVE:CAVE+len(blob)]))
open(sys.argv[2], 'w').write(blob.hex())
