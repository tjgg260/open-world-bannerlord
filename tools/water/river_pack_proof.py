"""R-133 step 5, offline proof of the river shader's path, re-targeted at water_surface (2026-12-01). No game, no GPU: the
game's own d3dcompiler_47, the installed sources and asset package, and the engine's run-time cache read only.

The first design patched water.rs; three runs found no create or compile of it, and vc13 run 20261130_234355 logged why:
"cwe_ribbon_2 from wat_canal_clear_2 (shader water_surface): shader flags 0x2ec -> 0x22ec with use_flowmap". So this proof names
the ribbon material and its engine shader, and derives everything from them, so a wrong file can't pass again:
 1. the ribbon material's flags 0x22ec read as names from core.tpac's own flag list for the water_surface shader (bit order),
    and use_flowmap is the bit the run saw added (0x2000); RiverShaderRules holds the same list.
 2. control A: the pack = native source compiled with flags 0 and reflection-stripped: skybox.rs gives the pack's 5032:d2dce717.
 3. the ribbons' permutation (water_surface.rs, those flags as defines) in the pack's form equals RiverShaderRules.PackSums, the
    create vc13 run 2's probe saw 0.45 s after the first ribbon mesh (25608:b31b92f2, 21:44:20.024), and its input signature
    PackSignature; the canal's (0x2ec) is the same bytes (why the target fails repeats, MaxHits).
 4. the sea's file (water_surface_macro.rs) with the same flags is different bytes with SV_IsFrontFace: S5's list never holds ours.
 5. ours (make_river_shader.generate) compiles under the ribbons' defines, differs from native, binds texture14 (the flow).
 6. the claim: RiverShaderRules' file and defines rule (re-implemented here from the .cs constants) takes the ribbons, not a plain
    canal, not the sea's file, not water.rs.
 7. S5's cache marker (WaterSimulationParams_t) in ours: reported (S5 skips files on our list, agreed 2026-11-30).
 8. the run-time cache (read only): no native compile of the ribbons' permutation waiting to be served instead (warning only).
python -I tools/water/river_pack_proof.py"""
import ctypes
import glob
import os
import re
import struct
import sys
from ctypes import wintypes

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..', 'sky'))
sys.path.insert(0, HERE)
import compile_check as cc  # noqa: E402
import make_river_shader as mrs  # noqa: E402

RULES = os.path.join(HERE, '..', '..', 'CalradiaWorldEngine', 'src', 'Gameplay', 'World', 'RiverShaderRules.cs')
CORE = os.path.join(cc.GAME, 'Modules', 'Native', 'AssetPackages', 'core.tpac')
CACHE = os.path.join(os.environ.get('ProgramData', r'C:\ProgramData'), 'Mount and Blade II Bannerlord', 'Shaders', 'CoreShaders', 'D3D11')
SKY_PACK = '5032:d2dce717a22c94032e035b6903e567c6'
RUN2_PROBE = '25608:b31b92f2a575522f53fd4180d2ead865'   # vc13 run 2 (20261130_220208), created at 21:44:20.024
RUN_FLAGS = (0x2ec, 0x22ec)                             # vc13 run 20261130_234355: wat_canal_clear_2 -> with use_flowmap
BASE = [('USE_DIRECTX11', '1'), ('RGL_USE_VIRTUAL_TEXTURING', '1'), ('SHADER_MODEL_5', '1'), ('PIXEL_SHADER', '1')]
FAILS = []

_dll = ctypes.WinDLL(os.path.join(cc.GAME, 'bin', 'Win64_Shipping_Client', 'd3dcompiler_47.dll'))
_compile = _dll.D3DCompile
_compile.restype = ctypes.c_long
_compile.argtypes = [ctypes.c_void_p, ctypes.c_size_t, ctypes.c_char_p, ctypes.c_void_p, ctypes.c_void_p, ctypes.c_char_p,
                     ctypes.c_char_p, wintypes.UINT, wintypes.UINT, ctypes.POINTER(ctypes.c_void_p), ctypes.POINTER(ctypes.c_void_p)]
_strip = _dll.D3DStripShader
_strip.restype = ctypes.c_long
_strip.argtypes = [ctypes.c_void_p, ctypes.c_size_t, wintypes.UINT, ctypes.POINTER(ctypes.c_void_p)]


def check(name, ok, detail=''):
    print(('PASS ' if ok else 'FAIL ') + name + (f' -- {detail}' if detail else ''))
    if not ok:
        FAILS.append(name)


def _blob(b):
    vt = ctypes.cast(b, ctypes.POINTER(ctypes.POINTER(ctypes.c_void_p))).contents
    p = ctypes.WINFUNCTYPE(ctypes.c_void_p, ctypes.c_void_p)(vt[3])(b)
    n = ctypes.WINFUNCTYPE(ctypes.c_size_t, ctypes.c_void_p)(vt[4])(b)
    return ctypes.string_at(p, n)


def compile_ps(text, name, defines):
    """-> (run-time bytes, pack bytes) or (None, None)."""
    macros = (cc.Macro * (len(defines) + 1))(*[cc.Macro(k.encode(), v.encode()) for k, v in defines], cc.Macro(None, None))
    src = text.encode('utf-8')
    code, err = ctypes.c_void_p(), ctypes.c_void_p()
    hr = _compile(src, len(src), os.path.join(cc.SOURCES, name).encode('mbcs'), ctypes.cast(macros, ctypes.c_void_p),
                  ctypes.c_void_p(1), b'main_ps', b'ps_5_0', 0, 0, ctypes.byref(code), ctypes.byref(err))
    if hr != 0 or not code.value:
        return None, None
    b = _blob(code)
    out = ctypes.c_void_p()
    buf = ctypes.create_string_buffer(b, len(b))
    if _strip(buf, len(b), 1, ctypes.byref(out)) != 0 or not out.value:
        return b, None
    return b, _blob(out)


def tag(b):
    return f'{len(b)}:{b[4:20].hex()}' if b else 'FAILED'


def isgn(b):
    n = struct.unpack_from('<I', b, 28)[0]
    for i in range(n):
        off = struct.unpack_from('<I', b, 32 + 4 * i)[0]
        if b[off:off + 4] == b'ISGN':
            base = off + 8
            cnt = struct.unpack_from('<I', b, base)[0]
            names = []
            for e in range(cnt):
                no, idx = struct.unpack_from('<II', b, base + 8 + 24 * e)
                names.append(b[base + no:b.index(b'\0', base + no)].decode() + str(idx))
            return ','.join(names)
    return '?'


def tpac_flags():
    """water_surface's material flag names in bit order, from core.tpac: the run of names that ends in use_flowmap after the
    shader's name (the list the engine's material flags index)."""
    b = open(CORE, 'rb').read()
    i = b.find(b'use_flowmap')
    seg = b[max(0, i - 800):i + len(b'use_flowmap')]
    words = re.findall(rb'[a-z][a-z_0-9]{2,40}', seg)
    j = max(k for k, w in enumerate(words) if w.startswith(b'water_surface'))
    names = [w.decode() for w in words[j + 1:] if not w.startswith(b'water_surface')]
    # (the list starts after the shader's own record words; keep the last 14 up to use_flowmap)
    return names[-14:]


def names_of(flags, lst):
    return [lst[i] for i in range(len(lst)) if flags >> i & 1]


def main():
    rules = open(RULES, encoding='utf-8').read()
    r_file = re.search(r'EntryFile = "([^"]*)"', rules).group(1)
    r_shader = re.search(r'RibbonShader = "([^"]*)"', rules).group(1)
    r_flags = int(re.search(r'RibbonFlags = (0x[0-9a-fA-F]+)', rules).group(1), 16)
    r_sums = re.search(r'PackSums = "([^"]*)"', rules).group(1)
    r_sig = re.search(r'PackSignature = "([^"]*)"', rules).group(1)
    r_list = re.findall(r'"([a-z_]+)"', rules.split('WaterSurfaceFlags =', 1)[1].split('};', 1)[0])
    print(f'  rules: ribbon material wat_canal_clear_2, shader {r_shader}, file {r_file}, flags 0x{r_flags:x}, pack {r_sums}')
    # 1. the flags, from the game's own list
    lst = tpac_flags()
    print(f'  core.tpac water_surface flags: {lst}')
    check('core.tpac\'s water_surface flag list = RiverShaderRules.WaterSurfaceFlags', lst == r_list, f'{lst} vs {r_list}')
    check('the run\'s flags: use_flowmap is the bit it added (0x2000)', RUN_FLAGS[1] ^ RUN_FLAGS[0] == 1 << lst.index('use_flowmap'))
    check('RibbonFlags = the run\'s ribbon flags (0x22ec)', r_flags == RUN_FLAGS[1])
    check('the ribbon shader is water_surface and its file water_surface.rs', r_shader == 'water_surface' and r_file == 'water_surface.rs')
    ribbon = [(n.upper(), '1') for n in names_of(RUN_FLAGS[1], lst)]
    canal = [(n.upper(), '1') for n in names_of(RUN_FLAGS[0], lst)]
    print(f'  ribbon defines {[k for k, _ in ribbon]}')
    # 2. control A
    sky = BASE + [('USE_DEPTH_BUFFER_FLIPPING', '1'), ('SYSTEM_MEDIUM_QUALITY_SHADERS', '1'), ('USE_360_PANAROMA', '1'), ('USE_CUBEMAP', '1'),
                  ('VERTEX_DECLARATION', 'VDECL_REGULAR')]
    _, p = compile_ps(open(os.path.join(cc.SOURCES, 'skybox.rs'), encoding='utf-8', newline='').read(), 'skybox.rs', sky)
    check('control A: the pack\'s recipe gives the sky\'s pack shader', tag(p) == SKY_PACK, tag(p))
    # 3.-5. the ribbons' permutation
    native = open(os.path.join(cc.SOURCES, r_file), encoding='utf-8', newline='').read()
    macro = open(os.path.join(cc.SOURCES, 'water_surface_macro.rs'), encoding='utf-8', newline='').read()
    ours_text = mrs.placed(mrs.generate(cc.SOURCES, r_file)[0])   # (as WaterRiverShader.Place compiles it)
    runtime = {}
    for vd in ('VDECL_BUMP', 'VDECL_REGULAR'):
        for flip in (True, False):
            pre = BASE + ([('USE_DEPTH_BUFFER_FLIPPING', '1')] if flip else []) + [('SYSTEM_MEDIUM_QUALITY_SHADERS', '1')]
            lab = f'{vd}, flip {"on" if flip else "off"}'
            r, p = compile_ps(native, r_file, pre + ribbon + [('VERTEX_DECLARATION', vd)])
            check(f'ribbons {lab}: pack form = PackSums = run 2\'s probed create', p is not None and tag(p) == r_sums == RUN2_PROBE, tag(p))
            check(f'ribbons {lab}: input signature = PackSignature', p is not None and isgn(p) == r_sig, isgn(p) if p else '')
            _, pc = compile_ps(native, r_file, pre + canal + [('VERTEX_DECLARATION', vd)])
            check(f'canal (0x2ec) {lab}: the same pack bytes (the target must fail repeats)', pc == p)
            _, pm = compile_ps(macro, 'water_surface_macro.rs', pre + ribbon + [('VERTEX_DECLARATION', vd)])
            check(f'the sea\'s file with the ribbons\' flags {lab}: other bytes, SV_IsFrontFace in its signature (not S5\'s to take)',
                  pm is not None and pm != p and 'SV_IsFrontFace' in isgn(pm), tag(pm))
            ro, po = compile_ps(ours_text, r_file, pre + ribbon + [('VERTEX_DECLARATION', vd)])
            check(f'ours {lab}: compiles under native\'s path, differs, binds texture14',
                  ro is not None and po != p and b'texture14' in ro, tag(po))
            if r:
                runtime[r[4:20].hex()] = f'native run-time compile ({lab})'
            if ro:
                if b'WaterSimulationParams_t' in ro and vd == 'VDECL_BUMP' and flip:
                    print('  note: ours carries S5\'s cache marker WaterSimulationParams_t (S5 skips files on river_shader_cache.txt)')
    # 6. the claim, with the DLL's default defines (empty since run 20261201_003055: the engine's only water_surface.rs compiles
    # came with USE_FLOWMAP=0 -- every flag named, on or off -- so every water_surface.rs compile is ours; ours keeps native's
    # look where the flow texture has no water)
    bs = open(os.path.join(HERE, '..', '..', 'CalradiaWorldEngine', 'src', 'BattleSettings.cs'), encoding='utf-8').read()
    req = re.search(r'Str\("water_river_shader_defines", "([^"]*)"\)', bs).group(1)

    def claims(file, defines, required=req):
        name = re.split(r'[\\/]', file)[-1]
        d = {k.upper(): v for k, v in defines}
        return name.lower() == r_file.lower() and all(d.get(k.strip().upper(), '0') not in ('0', '') for k in required.split(',') if k.strip())
    seen = [(n.upper(), '1' if n in names_of(RUN_FLAGS[0], lst) else '0') for n in lst]   # as the engine passes them
    check(f'claim (defines "{req}"): the compile run 20261201_003055 saw (every flag named, USE_FLOWMAP=0)',
          claims('../../Shaders/Sources/water_surface.rs', seen))
    check('claim: the ribbons\' compile (water_surface.rs, 0x22ec)', claims('../../Shaders/Sources/water_surface.rs', ribbon))
    check('claim: not the sea\'s water_surface_macro.rs (S5\'s)', not claims('../../Shaders/Sources/water_surface_macro.rs', ribbon))
    check('claim: not water.rs (the first design\'s miss)', not claims('../../Shaders/Sources/water.rs', ribbon))
    # 7b. every water_surface.rs compile is ours now: ours must compile wherever native does, every flag named as the engine
    # passes them (run 20261201_003055: "USE_FLOWMAP=0 ... DEPTH_ONLY_INTERNAL=0"), each pass flag flipped on (PROJECTED_GRID
    # failed ours before CWE_FLOW, 12-01)
    for flip in ('', 'DEPTH_ONLY_INTERNAL', 'ENVMAP_RENDERING_INTERNAL', 'PROJECTED_GRID', 'LOW_QUALITY', 'USE_TESSELATION', 'USE_FLOWMAP'):
        d = BASE + [('USE_SSR', '1'), ('SYSTEM_HIGH_QUALITY_SHADERS', '1')] + \
            [(n.upper(), '1' if (n in names_of(RUN_FLAGS[0], lst) or n.upper() == flip) else '0') for n in lst] + [('VERTEX_DECLARATION', 'VDECL_BUMP')]
        rn, _ = compile_ps(native, r_file, d)
        ro, _ = compile_ps(ours_text, r_file, d)
        check(f'ours compiles wherever native does ({flip or "as the engine passes them"}=1)', rn is None or ro is not None,
              f'native {"ok" if rn else "fails"}, ours {"ok" if ro else "FAILS"}')
    # 8. the run-time cache, read only
    stale = []
    for f in sorted(glob.glob(os.path.join(CACHE, '*.sacx'))):
        with open(f, 'rb') as fh:
            b = fh.read(20)
        if b[:4] == b'DXBC' and b[4:20].hex() in runtime:
            stale.append(f'{os.path.basename(f)}: {runtime[b[4:20].hex()]}')
    print(f'  run-time cache: ribbon permutation files by checksum {stale or "none"}')
    # by SIGNATURE (the check that escaped, 12-01: the engine's own defines -- high quality, SSR -- gave other bytes than these, and
    # run 20261201_015925 was served 38500p.sacx, a native water_surface.rs compile from 11-23). RiverShaderRules.IsRiverCacheFile
    # takes every such file at install and world close; the sea's (SV_IsFrontFace) never.
    by_sig, sea = [], []
    for f in sorted(glob.glob(os.path.join(CACHE, '*p.sacx'))):
        with open(f, 'rb') as fh:
            b = fh.read()
        if b[:4] != b'DXBC':
            continue
        s = isgn(b)
        if s == r_sig:
            by_sig.append(f'{os.path.basename(f)} {len(b)} B')
        elif s and s.startswith(r_sig + ','):
            sea.append(os.path.basename(f))
    print(f'  run-time cache: water_surface.rs pixel shaders by signature (the river entry takes these out): {by_sig or "none"}; '
          f'the sea\'s with SV_IsFrontFace (never taken): {len(sea)}')
    print('ALL PASS' if not FAILS else f'{len(FAILS)} FAILED')
    return 1 if FAILS else 0


if __name__ == '__main__':
    sys.exit(main())
