"""Compiles a shader source as the engine would, offline, with the game's own d3dcompiler_47.dll (tools/design/OWN_SKY.md
route A). The source is compiled as if it sat in the game's Shaders/Sources (pSourceName there), so its #includes of
native headers resolve, but nothing is written to the game folder.

    python -I tools/sky/compile_check.py tools/sky/shaders/cwe_sky.rs [--define USE_360_PANAROMA=1 ...]
    python -I tools/sky/compile_check.py --native skybox.rs            (a native source as the control)
"""
import argparse
import ctypes
import os
import sys
from ctypes import wintypes

GAME = r"C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord"
SOURCES = os.path.join(GAME, "Shaders", "Sources")


class Macro(ctypes.Structure):
    _fields_ = [("Name", ctypes.c_char_p), ("Definition", ctypes.c_char_p)]


def compile_text(text, virtual_name, entry, target, defines, out=None):
    dll = ctypes.WinDLL(os.path.join(GAME, "bin", "Win64_Shipping_Client", "d3dcompiler_47.dll"))
    f = dll.D3DCompile
    f.restype = ctypes.c_long
    f.argtypes = [ctypes.c_void_p, ctypes.c_size_t, ctypes.c_char_p, ctypes.c_void_p, ctypes.c_void_p, ctypes.c_char_p,
                  ctypes.c_char_p, wintypes.UINT, wintypes.UINT, ctypes.POINTER(ctypes.c_void_p), ctypes.POINTER(ctypes.c_void_p)]
    macros = (Macro * (len(defines) + 1))(*[Macro(k.encode(), v.encode()) for k, v in defines], Macro(None, None))
    src = text.encode("utf-8")
    code, err = ctypes.c_void_p(), ctypes.c_void_p()
    hr = f(src, len(src), virtual_name.encode("mbcs"), ctypes.cast(macros, ctypes.c_void_p), ctypes.c_void_p(1),
           entry.encode(), target.encode(), 0, 0, ctypes.byref(code), ctypes.byref(err))

    def blob_text(b):
        if not b.value:
            return ""
        vt = ctypes.cast(b, ctypes.POINTER(ctypes.POINTER(ctypes.c_void_p))).contents
        ptr = ctypes.WINFUNCTYPE(ctypes.c_void_p, ctypes.c_void_p)(vt[3])(b)
        size = ctypes.WINFUNCTYPE(ctypes.c_size_t, ctypes.c_void_p)(vt[4])(b)
        return ctypes.string_at(ptr, size).decode("utf-8", "replace")

    def blob_size(b):
        if not b.value:
            return 0
        vt = ctypes.cast(b, ctypes.POINTER(ctypes.POINTER(ctypes.c_void_p))).contents
        return ctypes.WINFUNCTYPE(ctypes.c_size_t, ctypes.c_void_p)(vt[4])(b)

    if out and code.value:   # (--out: the bytecode written, e.g. to check what the shader cache would hold)
        vt = ctypes.cast(code, ctypes.POINTER(ctypes.POINTER(ctypes.c_void_p))).contents
        ptr = ctypes.WINFUNCTYPE(ctypes.c_void_p, ctypes.c_void_p)(vt[3])(code)
        with open(out, "wb") as fh:
            fh.write(ctypes.string_at(ptr, blob_size(code)))

    return hr, blob_size(code), blob_text(err)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("source", nargs="?")
    ap.add_argument("--native", help="a file name in the game's Shaders/Sources")
    ap.add_argument("--define", action="append", default=[], help="NAME=VALUE")
    ap.add_argument("--out", help="a folder: main_vs.dxbc / main_ps.dxbc written there (never in the game folder)")
    a = ap.parse_args()
    path = os.path.join(SOURCES, a.native) if a.native else a.source
    text = open(path, encoding="utf-8", errors="replace").read()
    virtual = os.path.join(SOURCES, os.path.basename(path))
    base = [("RGL_TARGET_SYSTEM_WINDOWS", "1"), ("RGL_BUILD_SHIPPING", "1")]
    extra = [tuple(d.split("=", 1)) if "=" in d else (d, "1") for d in a.define]
    ok = True
    for stage, entry, target in (("VERTEX_SHADER", "main_vs", "vs_5_0"), ("PIXEL_SHADER", "main_ps", "ps_5_0")):
        defs = base + [(stage, "1")] + [(s, "0") for s in ("VERTEX_SHADER", "PIXEL_SHADER") if s != stage] + extra
        hr, size, err = compile_text(text, virtual, entry, target, defs, os.path.join(a.out, entry + ".dxbc") if a.out else None)
        print(f"{entry} ({target}): hr 0x{hr & 0xFFFFFFFF:08x}, {size} bytes of code")
        if err:
            print(err[:4000])
        ok &= hr == 0
    sys.exit(0 if ok else 1)


if __name__ == "__main__":
    main()
