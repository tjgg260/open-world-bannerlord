"""One Water Field V1, offline proof of the shader and cache path (S5, 11-30; the Relay: "prove the shader-cache path offline").
1. Our source: WaterDryDraw.MakeShader's V1 insert, re-done here on the installed game's water_surface_macro.rs (same anchors).
2. It compiles with the game's own d3dcompiler_47 under native's path (route A), main_ps ps_5_0, for each define set; native
   compiles too (the control). Ours must differ from native and carry a discard; both must carry WaterShaderCache's marker.
3. The river's water.rs (R-133's file) pixel shader must NOT carry the marker: our AlsoForget never takes the river's cache.
4. The engine's live run-time cache (ProgramData ... CoreShaders\\D3D11), read only: which *p.sacx the clean-up would take
   (checksum list + marker), and that none of them comes from water.rs.
python -I tools/water/dry_draw_cache_proof.py"""
import glob
import os
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'sky'))
import compile_check as cc  # noqa: E402

SRC = cc.SOURCES
MARK = b'WaterSimulationParams_t'
CACHE = os.path.join(os.environ.get('ProgramData', r'C:\ProgramData'), 'Mount and Blade II Bannerlord', 'Shaders', 'CoreShaders', 'D3D11')
OUT = os.path.join(os.environ.get('TEMP', '.'), 'cwe_dry_draw_cache_proof')
FAILS = []


def check(name, ok, detail=''):
    print(('PASS ' if ok else 'FAIL ') + name + (f' -- {detail}' if detail else ''))
    if not ok:
        FAILS.append(name)


def make_ours(reach=2500.0):
    text = open(os.path.join(SRC, 'water_surface_macro.rs'), encoding='utf-8', newline='').read()
    nl = '\r\n' if '\r\n' in text else '\n'
    lines = text.split(nl)
    sig = next(i for i, l in enumerate(lines) if l.startswith('PS_OUTPUT_WATER main_ps('))
    opn = next(i for i in range(sig, len(lines)) if lines[i].strip() == '{')
    assert opn <= sig + 8 and not any('CWE_WATER_FIELD' in l for l in lines)
    block = [
        '\t// CWE_WATER_FIELD (One Water Field V1, CalradiaWorldEngine): no sea where the field is DRY.',
        '\t{',
        '\t\tconst float2 cwe_d = In.OriginalWorldPos.xy - g_camera_position.xy;',
        f'\t\tif (max(abs(cwe_d.x), abs(cwe_d.y)) < {reach:.1f}f)',
        '\t\t{',
        '\t\t\tconst float cwe_wet = texture4.SampleLevel(linear_sampler, In.OriginalWorldPos.xy * (1.0f / 8192.0f), 0).r;',
        '\t\t\tif (cwe_wet < 0.5f)',
        '\t\t\t{',
        '\t\t\t\tdiscard;',
        '\t\t\t}',
        '\t\t}',
        '\t}',
    ]
    return nl.join(lines[:opn + 1] + block + lines[opn + 1:])


BASE = [('RGL_TARGET_SYSTEM_WINDOWS', '1'), ('RGL_BUILD_SHIPPING', '1'), ('PIXEL_SHADER', '1'), ('VERTEX_SHADER', '0'),
        ('HULL_SHADER', '0'), ('DOMAIN_SHADER', '0'), ('VERTEX_DECLARATION', 'VDECL_REGULAR')]
_n = [0]


def compile_ps(text, name, defines):
    os.makedirs(OUT, exist_ok=True)
    _n[0] += 1
    out = os.path.join(OUT, f'{_n[0]:02d}_{os.path.splitext(name)[0]}_ps.dxbc')
    if os.path.exists(out):
        os.remove(out)
    hr, size, err = cc.compile_text(text, os.path.join(SRC, name), 'main_ps', 'ps_5_0', BASE + defines, out)
    code = open(out, 'rb').read() if hr == 0 and os.path.exists(out) else None
    return code, err


def main():
    ours = make_ours()
    native = open(os.path.join(SRC, 'water_surface_macro.rs'), encoding='utf-8', newline='').read()
    sets = [[], [('USE_DEPTH_BUFFER_FLIPPING', '1')], [('SYSTEM_DEPTH_PREPASS', '1')]]
    for d in sets:
        tag = ','.join(k for k, _ in d) or 'no defines'
        ro = compile_ps(ours, 'water_surface_macro.rs', d)
        rn = compile_ps(native, 'water_surface_macro.rs', d)
        print(f'  [{tag}] ours: {describe(ro)}; native: {describe(rn)}')
        bo, bn = code_of(ro), code_of(rn)
        check(f'[{tag}] our sea compiles under native\'s path', bo is not None, err_of(ro)[:300])
        check(f'[{tag}] native compiles (control)', bn is not None, err_of(rn)[:300])
        if bo is not None and bn is not None:
            check(f'[{tag}] ours differs from native (the insert is in the bytecode)', bo != bn)
            check(f'[{tag}] ours samples t4 and discards (dcl t4 + discard in the disassembly)', has_t4_discard(bo))
            check(f'[{tag}] ours and native both carry the marker (AlsoForget takes either)', MARK in bo and MARK in bn)
    river = open(os.path.join(SRC, 'water.rs'), encoding='utf-8', newline='').read()
    rr = compile_ps(river, 'water.rs', [])
    br = code_of(rr)
    print(f'  river water.rs: {describe(rr)}')
    check('the river\'s water.rs pixel shader does NOT carry the marker (our clean-up never takes it)',
          br is not None and MARK not in br, err_of(rr)[:300] if br is None else '')
    # the live cache, read only
    files = sorted(glob.glob(os.path.join(CACHE, '*p.sacx')))
    hits = []
    for f in files:
        with open(f, 'rb') as fh:
            b = fh.read()
        if b[:4] == b'DXBC' and MARK in b[32:]:
            hits.append((f, b))
    print(f'  live cache {CACHE}: {len(files)} pixel shaders, {len(hits)} carry the marker')
    for f, b in hits[:20]:
        print(f'     {os.path.basename(f)} {len(b)} B  discard-sample-t4: {has_t4_discard(b)}')
    for lst in ('water_shader_cache.txt', 'river_shader_cache.txt'):
        print(f'  checksum lists named {lst}: {glob.glob(os.path.join(cc.GAME, "Modules", "*", lst))}')
    print('ALL PASS' if not FAILS else f'{len(FAILS)} FAILED')
    return 1 if FAILS else 0


def code_of(r):
    return r[0]


def err_of(r):
    return r[1] or ''


def describe(r):
    return f'{len(r[0])} B DXBC' if r[0] else 'FAILED'


def has_t4_discard(b):
    import ctypes
    dll = ctypes.WinDLL(os.path.join(cc.GAME, 'bin', 'Win64_Shipping_Client', 'd3dcompiler_47.dll'))
    f = dll.D3DDisassemble
    f.restype = ctypes.c_long
    f.argtypes = [ctypes.c_char_p, ctypes.c_size_t, ctypes.c_uint, ctypes.c_char_p, ctypes.POINTER(ctypes.c_void_p)]
    blob = ctypes.c_void_p()
    if f(b, len(b), 0, None, ctypes.byref(blob)) != 0:
        return None
    vt = ctypes.cast(blob, ctypes.POINTER(ctypes.POINTER(ctypes.c_void_p))).contents
    ptr = ctypes.WINFUNCTYPE(ctypes.c_void_p, ctypes.c_void_p)(vt[3])(blob)
    size = ctypes.WINFUNCTYPE(ctypes.c_size_t, ctypes.c_void_p)(vt[4])(blob)
    txt = ctypes.string_at(ptr, size).decode('ascii', 'replace')
    return ('t4' in txt) and ('discard' in txt)


if __name__ == '__main__':
    sys.exit(main())
