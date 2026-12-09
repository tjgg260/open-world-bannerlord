"""Build a release's terrain shader pack (terrain_shader_pack=1, src/TerrainShaderCache.cs SeedFromPack).

A player's first start compiles the world's terrain shaders (~15 min). The compiled cache the engine writes on our machine
(ProgramData\\Mount and Blade II Bannerlord\\Shaders\\TerrainShaders\\<module>\\<scene>\\D3D11: .sacx files of raw DXBC and
shader_mapping.bin, with no paths or machine names in them) works under another module name (proven 2026-11-12: Alpha's
cache copied to CalradiaWorldEngineMiniHy was taken whole). This tool copies that cache into the module as
TerrainShaderPack\\<scene>\\D3D11 and writes pack_id.txt: the game changeset the cache was compiled under (from
shader_mapping.bin's header) and every file the cache is keyed on (TerrainShaderCache's key files: name, size, and SHA-256
for the ones under 64 MB). At load the mod copies the pack into ProgramData only if all of that matches the player's files.

    python -I terrain_shader_pack.py --module <module dir that holds the world> --scene cwe_naval_hyw
        [--cache <ProgramData ...\\TerrainShaders\\<module>\\<scene>>] [--out <module dir to write the pack into>] [--check]

--module: the module whose SceneObj\\<scene>, terrain_palettes_<scene>.txt and ModuleData\\terrain_materials.xml the pack
is for (for the release: the staged module). --cache defaults to ProgramData's folder for that module's name. --out
defaults to --module. --check only prints what pack_id.txt would say and whether a pack already there matches.
The cache must be complete: load the world once in that module (a whole first start) before running this.
"""
import argparse
import hashlib
import os
import re
import shutil
import struct
import sys

HASH_LIMIT = 64 * 1024 * 1024


def key_files(module, scene):
    """TerrainShaderCache.DropIfStale's key files, in its order (single-world module: the palettes file named for the world)."""
    out = []
    for n in ("scene.xscene", "scene.xscene.baked", "terrain.bin"):
        p = os.path.join(module, "SceneObj", scene, n)
        if os.path.isfile(p):
            out.append(p)
    pal = os.path.join(module, f"terrain_palettes_{scene}.txt")
    if os.path.isfile(pal):
        out.append(pal)
    else:
        others = sorted(f for f in os.listdir(module) if f.startswith("terrain_palettes") and f.endswith(".txt"))
        if others:
            sys.exit(f"no terrain_palettes_{scene}.txt but {others}: the runtime would pick by its own rule; name the file for the world")
    mat = os.path.join(module, "ModuleData", "terrain_materials.xml")
    if os.path.isfile(mat):
        out.append(mat)
    return out


def sha256(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for block in iter(lambda: f.read(1 << 20), b""):
            h.update(block)
    return h.hexdigest()


def changeset(mapping):
    with open(mapping, "rb") as f:
        head = f.read(32)
    version, = struct.unpack_from("<I", head, 0)
    m = re.match(rb"(\d{4,8})", head[8:])
    if not m:
        sys.exit(f"{mapping}: no changeset after the header (version 0x{version:x}); not an engine mapping file?")
    return version, m.group(1).decode()


def main():
    a = argparse.ArgumentParser()
    a.add_argument("--module", required=True)
    a.add_argument("--scene", required=True)
    a.add_argument("--cache")
    a.add_argument("--out")
    a.add_argument("--check", action="store_true")
    o = a.parse_args()
    module = os.path.abspath(o.module)
    cache = o.cache or os.path.join(os.environ.get("ProgramData", r"C:\ProgramData"), "Mount and Blade II Bannerlord", "Shaders",
                                    "TerrainShaders", os.path.basename(module.rstrip("\\/")), o.scene)
    src = os.path.join(cache, "D3D11")
    mapping = os.path.join(src, "shader_mapping.bin")
    if not os.path.isfile(mapping):
        sys.exit(f"no compiled cache at {src} (load the world once in that module first)")
    version, cs = changeset(mapping)
    files = key_files(module, o.scene)
    if not files:
        sys.exit(f"no key files for {o.scene} in {module}")
    lines = [f"# terrain shader pack for {o.scene}: compiled cache from {cache} (mapping version 0x{version:x})", f"changeset {cs}"]
    for p in files:
        size = os.path.getsize(p)
        lines.append(f"file {os.path.basename(p)} {size}" + (f" {sha256(p)}" if size <= HASH_LIMIT else ""))
    sacx = [f for f in os.listdir(src) if f.endswith(".sacx")]
    total = sum(os.path.getsize(os.path.join(src, f)) for f in os.listdir(src))
    print("\n".join(lines))
    print(f"cache: {len(sacx)} .sacx + shader_mapping.bin, {total / 1048576:.1f} MB")
    out = os.path.join(os.path.abspath(o.out or module), "TerrainShaderPack", o.scene)
    if o.check:
        have = os.path.join(out, "pack_id.txt")
        if os.path.isfile(have):
            with open(have, encoding="utf-8") as f:
                old = [l for l in f.read().splitlines() if not l.startswith("#")]
            print("existing pack_id.txt", "MATCHES" if old == lines[1:] else "DIFFERS", f"({have})")
        return
    if os.path.isdir(out):
        shutil.rmtree(out)
    shutil.copytree(src, os.path.join(out, "D3D11"))
    with open(os.path.join(out, "pack_id.txt"), "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(lines) + "\n")
    print(f"pack written: {out}")


if __name__ == "__main__":
    main()
