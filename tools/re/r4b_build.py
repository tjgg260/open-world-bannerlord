# Builds R4b's two caves (RIVERS_DESIGN 2.4) for TaleWorlds.Native.dll 6ac88eb2: a water level table read where the
# engine loads the sea level ([scene+0x4314]) for a position query and for a ship's buoyancy.
#   A  0x1b1eda in 0x1b1ea0 (GetWaterLevelAtPosition's native side): xmm6 = level at [rdx] (x, y); a table hit also
#      clears r8b, so the sea's waves are not added on a river.
#   B  0x1b2309 in 0x1b22f0 (GetBulkWaterLevelAtVolumes): xmm3 = level at the ship frame's origin ([r9+0x30], [r9+0x34]);
#      a table hit goes to the flat branch (0x1b23cd), not the wave job.
# Both hooks replace the 8-byte movss with a jmp rel32 + 3 nops. A miss (outside the table, or NaN) runs native's load.
# The caves are assembled at a fake base past the image; ShipLevelPatch.cs re-aims their exits (jmp rel32) for where
# they land and writes the data block's address into the movabs placeholder.
# Data block: +0 ox, +4 oy, +8 1/cell (f32), +12 nx, +16 ny (u32), +24 table (u64, f32[ny][nx], NaN = no river),
# +32 hits A, +36 hits B (u32). Usage: python r4b_build.py <TaleWorlds.Native.dll>
import sys, keystone, capstone, pefile

BASE = 0xEE0000
PLACEHOLDER = 0x1122334455667788
LOOKUP = """
    push rcx
    push rdx
    movabs rax, {ph}
    movss xmm0, dword ptr [{px}]
    subss xmm0, dword ptr [rax]
    mulss xmm0, dword ptr [rax+8]
    cvttss2si ecx, xmm0
    cmp ecx, dword ptr [rax+12]
    jae miss
    movss xmm0, dword ptr [{py}]
    subss xmm0, dword ptr [rax+4]
    mulss xmm0, dword ptr [rax+8]
    cvttss2si edx, xmm0
    cmp edx, dword ptr [rax+16]
    jae miss
    imul edx, dword ptr [rax+12]
    add edx, ecx
    mov rcx, qword ptr [rax+24]
    movss {out}, dword ptr [rcx+rdx*4]
    ucomiss {out}, {out}
    jp miss
    lock inc dword ptr [rax+{counter}]
    pop rdx
    pop rcx
"""
CAVES = {
    'A': dict(hook=0x1b1eda, orig='f30f10b114430000', src=LOOKUP.format(ph=hex(PLACEHOLDER), px='rdx', py='rdx+4', out='xmm6', counter=32) + """
    xor r8d, r8d
    jmp 0x1b1ee2
miss:
    pop rdx
    pop rcx
    movss xmm6, dword ptr [rcx+0x4314]
    jmp 0x1b1ee2
"""),
    'B': dict(hook=0x1b2309, orig='f30f109914430000', src=LOOKUP.format(ph=hex(PLACEHOLDER), px='r9+0x30', py='r9+0x34', out='xmm3', counter=36) + """
    jmp 0x1b23cd
miss:
    pop rdx
    pop rcx
    movss xmm3, dword ptr [rcx+0x4314]
    jmp 0x1b2311
"""),
}
ks = keystone.Ks(keystone.KS_ARCH_X86, keystone.KS_MODE_64)
md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_64)
img = pefile.PE(sys.argv[1], fast_load=True).get_memory_mapped_image()
for name, c in CAVES.items():
    code = bytes(ks.asm(c['src'], BASE)[0])
    ph = code.find(PLACEHOLDER.to_bytes(8, 'little'))
    exits = [i.address - BASE for i in md.disasm(code, BASE) if i.mnemonic == 'jmp' and i.bytes[0] == 0xE9]
    print(f'--- cave {name}: hook {c["hook"]:#x}, {len(code)} bytes, data placeholder at +{ph:#x}, exits {[hex(e) for e in exits]}')
    for i in md.disasm(code, BASE):
        print(f'  +{i.address - BASE:#04x}: {i.bytes.hex():<30} {i.mnemonic} {i.op_str}')
    have = img[c['hook']:c['hook'] + 8].hex()
    print(f'  hook bytes {have} ({"match" if have == c["orig"] else "DIFFER from " + c["orig"]})')
    print(f'  HEX {code.hex()}')
