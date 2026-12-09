#!/usr/bin/env python3
"""Stage the alpha package: one self-contained module folder that mirrors the tested configuration.

The playtest configuration is two folders: the test module (Mini: settings, the drawn palettes and flora masks) and the
world data it points at through world_data.txt (CWEShadow: the scene, its pieces, packs, tables). The package is one
folder, so its "own" root and its "data" root are the same place (no world_data.txt).

    python -I tools/package/stage_alpha.py --dry                 what would be staged: counts, sizes, skipped names
    python -I tools/package/stage_alpha.py --stage               make the folder (and the manifest)
    python -I tools/package/stage_alpha.py --verify              staged files unchanged; what else is in the folder
    python -I tools/package/stage_alpha.py --zip <file.zip>      only after --verify passes and with no game running

Rules it keeps:
  * Files inside the data folders, and every file of 1 MiB or more, are NTFS hard links (no disk space, the source
    keeps its write time); small files in the module root are copies. A hard link shares its bytes with the source:
    --verify compares size and write time with the manifest, so a source rewritten in place is caught before a zip
    is made.
  * It never overwrites or truncates a file that is already in the destination (a link written through would change the
    source). A name that differs is reported; --replace removes the destination NAME first, then makes it again.
  * It never stages a name the project's build deploys (SubModule.xml, bin, GUI, ModuleData, ...): those come from a
    build of the release commit into the folder (dotnet build -p:ModuleName=<folder name>). The one GUI part the build
    does not write, the world map's bake (GUI/MapTextures), is staged from --map-bake: only the current bake of each
    style, and only a bake of --world. --stage refuses without one (0.1 shipped with none, so its map never opened).
  * Symbolic links and junctions are never followed. Run-time products (ShaderCache, *_rt scenes, logs, screenshots,
    Atmospheres) and development files are left out; anything unknown is left out and named.
  * Nothing is uploaded or published by this script.

Standard library only. Writes bytes; no text-mode newline changes.
"""
import argparse
import hashlib
import json
import os
import re
import shutil
import stat
import subprocess
import sys
import time
import zipfile

GAME_DEFAULT = r'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord'
HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
LINK_MIN = 1 << 20
REPARSE = getattr(stat, 'FILE_ATTRIBUTE_REPARSE_POINT', 0x400)

# From the test module's own root (what the code reads from ModulePaths.Own). {w} = the world name.
# No battle_settings.txt since the 1.5.7 release (HOTFIX rows 16 / 31): the switches the package was tested with are the DLL's
# embedded profile. A package file is read as the player's own choices: left behind by an update it pins its switches at the
# old values (0.1's own 74 lines all equal this release's profile, checked 11-14), and in 0.1 deleting it lost 52 features.
# --verify names one found in the destination.
OWN_FILES = ['node_cap.txt', 'terrain_weight_lists.txt', 'world_scene.txt',
             'terrain_flora_masks_{w}.bin', 'terrain_palettes_{w}.txt', 'interiors_in_buildings_{w}.tsv',
             # Written by the world builder, not by the code build; the engine reads each module's copy at start-up.
             # Without terrain_materials.xml the palettes switch off ("no material cwe_tb..._0"; package test p1, 11-10).
             'ModuleData/terrain_materials.xml', 'ModuleData/flora_kinds.xml']
# Of OWN_FILES, the ones taken from --settings-module (the limits the package was tested with), not from the world's own.
SETTINGS_FILES = {'node_cap.txt', 'terrain_weight_lists.txt'}
# The sight map and its stamp note, from --sight-module (release 0.1.2, coordinator-3).
SIGHT_FILES = ['sight_{w}.bin', 'sight_{w}.txt']
# Present-only switch in the test module; the package gets a neutral text.
# naval_world.txt is no longer read (ships are on by the profile, naval_world=1, since 11-15): nothing is generated.
GENERATED = {}
# No scripts in the package (the user, 2026-11-16: "Yes please" to leaving the launcher scripts out): --zip refuses any
# file with one of these endings, and any DLL but the mod's own. The code shipped is CalradiaWorldEngine.dll and (R-158, relay
# 12-01: "Second DLL: yes") CalradiaWorldEngine.AII.dll, the AI Influence glue, loaded only when AI Influence is (aii_glue_faults).
SCRIPT_SUFFIX = ('.exe', '.bat', '.cmd', '.ps1', '.vbs', '.sh', '.py')
MOD_DLL = 'bin/Win64_Shipping_Client/CalradiaWorldEngine.dll'
AII_DLL = 'bin/Win64_Shipping_Client/CalradiaWorldEngine.AII.dll'
MOD_DLLS = (MOD_DLL, AII_DLL)


def code_faults(names):
    """Names a package must not hold: scripts and executables, and any DLL but the mod's two."""
    ours = {d.lower() for d in MOD_DLLS}
    return [n for n in names if n.lower().endswith(SCRIPT_SUFFIX)
            or (n.lower().endswith('.dll') and n.lower() not in ours)]


def aii_glue_faults(main_bytes, glue_bytes):
    """R-158: the main DLL must not reference AI Influence's API (players without it load only that DLL: it must stay inert),
    and the glue must (a glue built on a machine without AI Influence is empty). Assembly references are UTF-8 names in the
    metadata's #Strings heap; AiiFacts' own literal "AIInfluence.Modding" is UTF-16 in #US, so it is not a reference."""
    ref = b'AIInfluence.Modding\x00'
    faults = []
    if ref in main_bytes:
        faults.append('CalradiaWorldEngine.dll references AIInfluence.Modding: without AI Influence it would fail to load parts of it')
    if glue_bytes is None:
        faults.append('CalradiaWorldEngine.AII.dll is missing (build CalradiaWorldEngine.AII.csproj on a machine with AI Influence)')
    elif ref not in glue_bytes or b'Bridge\x00' not in glue_bytes:
        faults.append('CalradiaWorldEngine.AII.dll is empty (built without AI Influence installed): the bridge would never start')
    return faults


# R-127: with --with-companion (OFF by default; coordinator-3, 2026-11-24: no zip may carry Artem's pack by accident) the
# companion module CalradiaWorldEngineAnimals goes in the zip beside the mod as its own folder: Artem's deer, boar, wolf
# and bear (ArtemsHunts v1.2.0, used with permission), which the profile's wildlife_artem_animals=1 uses. Its gate before
# any release carries it: Artem's own words of permission on file, the user's go to publish his pack, the double load
# (ArtemsHunts + ours) proven, and a clean-install load from a --with-companion zip (tools/design/ARTEM_ANIMALS.md). Its
# XML is the repo's generated copy (companion/CalradiaWorldEngineAnimals, from tools/assets/artem/make_artem_xml.py). His
# pack and sounds come from the durable copy outside the repo (the pack is 184 MB, over GitHub's limit), each file
# checked against that copy's SHA-256 manifest.tsv; the pack ships renamed, as stage_artem_animals.ps1 stages it. Nothing
# is staged into Modules for it: the zip reads the sources. Without it the stand-ins stay.
COMPANION_ID = 'CalradiaWorldEngineAnimals'
COMPANION_XML = os.path.join(REPO, 'companion', COMPANION_ID)
COMPANION_DURABLE = r'C:\Users\tjgg2\cwe_asset_sources\artemshunts_1.2.0'
COMPANION_PACK = 'AssetPackages/cwe_artem_animals.tpac'


def companion_files(durable, check_hashes=True):
    """The companion's files as (name in its module folder, source path, bytes), and the faults found: a missing
    generated XML or durable copy, a durable file whose size or SHA-256 differs from its manifest, or a code file."""
    files, faults = [], []
    if not os.path.isfile(os.path.join(COMPANION_XML, 'SubModule.xml')):
        return files, ['no generated companion XML in %s (tools/assets/artem/make_artem_xml.py)' % COMPANION_XML]
    for root, dirs, names in os.walk(COMPANION_XML):
        dirs.sort()
        for n in sorted(names):
            p = os.path.join(root, n)
            files.append((os.path.relpath(p, COMPANION_XML).replace('\\', '/'), p, os.path.getsize(p)))
    manifest = os.path.join(durable, 'manifest.tsv')
    if not os.path.isfile(manifest):
        return files, faults + ['no durable copy of ArtemsHunts 1.2.0 at %s (its manifest.tsv is missing)' % durable]
    packs = 0
    with open(manifest, encoding='utf-8') as fh:
        for line in fh:
            f = line.rstrip('\r\n').split('\t')
            if len(f) < 3:
                continue
            rel = f[0][2:] if f[0].startswith('./') else f[0]
            if not (rel.startswith('AssetPackages/') or rel.startswith('ModuleSounds/')):
                continue          # his XML, DLL and the rest stay out: our generated XML replaces his
            src = os.path.join(durable, rel.replace('/', os.sep))
            name = rel
            if rel.startswith('AssetPackages/'):
                packs += 1
                name = COMPANION_PACK
            want_size, want_hash = int(f[1]), f[2].lower()
            if not os.path.isfile(src):
                faults.append('durable copy: %s is missing' % rel)
                continue
            if os.path.getsize(src) != want_size:
                faults.append('durable copy: %s is %d B, the manifest says %d B' % (rel, os.path.getsize(src), want_size))
                continue
            if check_hashes:
                h = hashlib.sha256()
                with open(src, 'rb') as b:
                    for block in iter(lambda: b.read(1 << 22), b''):
                        h.update(block)
                if h.hexdigest() != want_hash:
                    faults.append('durable copy: %s does not match its SHA-256 in the manifest' % rel)
                    continue
            files.append((name, src, want_size))
    if packs != 1:
        faults.append('durable copy: %d asset packs in the manifest, 1 expected' % packs)
    faults += ['companion: a code file %s' % n for n in code_faults([n for n, _, _ in files])]
    return files, faults


def companion_report(args):
    """Prints the companion's part of the package; True when it is whole (or left out on purpose)."""
    if not args.companion:
        print('companion %s: not in this package (--with-companion adds it): wildlife_artem_animals=1 keeps the stand-ins' % COMPANION_ID)
        return True
    files, faults = companion_files(args.companion)
    print('companion %s: %d files, %s (XML from %s; pack and sounds from %s, checked against its SHA-256 manifest)%s' % (
        COMPANION_ID, len(files), human(sum(n for _, _, n in files)), COMPANION_XML, args.companion,
        '' if not faults else '; %d FAULTS' % len(faults)))
    for f in faults[:20]:
        print('  ' + f)
    return not faults
# World-data root files without the world name in their name.
DATA_GENERIC = ['settlements.tsv', 'native_prisonbreak.tsv', 'native_ground_flags.txt', 'native_stamp_pilots.txt',
                'world_meta.txt', 'world_meta_naval.txt', 'regions.tsv', 'regions_naval.tsv', 'battle_tiles.tsv',
                'battle_tiles_naval.tsv']
# Never staged, whatever folder they are in.
BAD_SUFFIX = ('.new', '.pkl', '.py', '.pyc', '.jpg', '.jpeg', '.tmp', '.log', '.dmp', '.orig', '.lnk', '.pdb', '.zip')
#   ".bak" only as a backup's ending or before "_<date>": scene.xscene.baked is the scene's baked data and ships.
#   "<name>.<tag>_input_live": a builder's copy of a live table taken before a build (S5's batch 1, 11-12), never read.
#   "<name>.as_released_<date>": the table a release shipped, kept beside its corrected successor (HyMap, 11-13), never read.
BAD_NAME = re.compile(r'(\.bak(?:_|\d|$)|_input_live$|\.as_released_\w+$|^autotest|^cwe_log|^cwe_crash|^cwe_hang|^world_data\.txt$|^world_test_waiting|'
                      r'^alloc_trace|^native_memory|^private_map|^height_probe|^occprobe|^desktop\.ini$|^thumbs\.db$)',
                      re.I)
FLAG_SUFFIX = ('.tpac', '.dll', '.exe', '.bat', '.cmd', '.ps1')   # reported loudly if met in a source folder
# Files the launcher folder provides (tools/package/alpha), written with CRLF line ends.
LAUNCHER_DIR = os.path.join(HERE, 'alpha')
# What may appear in the destination at run time (never zipped).
RUNTIME = re.compile(r'^(cwe_log.*\.txt|cwe_crash\.txt|cwe_hang\.txt|autotest_result.*\.txt|autotest\.txt|'
                     r'engine_config_shader_cache\.orig|native_patches\.txt|screens/.*|Atmospheres/.*|'
                     r'SceneObj/[^/]+/ShaderCache/.*|SceneObj/[^/]+_rt/.*|pairs\.tsv|pair_frames\.tsv|'
                     r'[^/]*_result\.txt|battle_settings\.txt\.bak.*)$', re.I)


def human(n):
    for unit in ('B', 'KB', 'MB', 'GB'):
        if n < 1024 or unit == 'GB':
            return '%d B' % n if unit == 'B' else '%.1f %s' % (n, unit)
        n /= 1024.0


def is_link(entry):
    try:
        st = entry.stat(follow_symlinks=False)
    except OSError:
        return True
    return entry.is_symlink() or bool(getattr(st, 'st_file_attributes', 0) & REPARSE)


class Plan:
    def __init__(self):
        self.items = {}      # rel -> (src, size, mtime, how, origin)
        self.skips = []      # (where, name, reason)
        self.flags = []

    def add(self, rel, src, size, mtime, origin):
        low = os.path.basename(rel).lower()
        if low.endswith(BAD_SUFFIX) or BAD_NAME.search(low):
            self.skips.append((origin, rel, 'development or test file'))
            return
        if low.endswith(FLAG_SUFFIX):
            self.flags.append('%s: %s' % (origin, rel))
            self.skips.append((origin, rel, 'FLAGGED type, never staged'))
            return
        if rel in self.items:
            self.skips.append((origin, rel, 'already staged from ' + self.items[rel][4]))
            return
        # Loose settings and tables in the module root are copies (they are the files people and tools edit);
        # everything inside a data folder, and every big file, is a hard link.
        how = 'copy' if ('/' not in rel and size < LINK_MIN) else 'link'
        self.items[rel] = (src, size, mtime, how, origin)

    def walk(self, top, rel, origin):
        try:
            entries = sorted(os.scandir(top), key=lambda e: e.name.lower())
        except OSError as e:
            self.skips.append((origin, rel, 'unreadable: %s' % e))
            return
        for e in entries:
            r = rel + '/' + e.name
            if is_link(e):
                self.skips.append((origin, r, 'symbolic link or junction'))
            elif e.is_dir(follow_symlinks=False):
                if e.name.lower() == 'shadercache':
                    self.skips.append((origin, r, 'engine shader cache (rebuilt on the first load)'))
                else:
                    self.walk(e.path, r, origin)
            else:
                st = e.stat(follow_symlinks=False)
                self.add(r, e.path, st.st_size, int(st.st_mtime), origin)


def deployed_names(tree):
    """Module-relative names the project's build writes (CalradiaWorldEngine.csproj: OutputPath + CopyModuleFiles)."""
    src = os.path.join(tree, 'CalradiaWorldEngine')
    names = {'SubModule.xml', 'native_agentpool.txt', 'bin/Win64_Shipping_Client/CalradiaWorldEngine.dll',
             'bin/Win64_Shipping_Client/CalradiaWorldEngine.pdb',
             'bin/Win64_Shipping_Client/CalradiaWorldEngine.AII.dll', 'bin/Win64_Shipping_Client/CalradiaWorldEngine.AII.pdb'}
    for folder, ext, deep in (('NavMeshPrefabs', '.bin', False), ('GUI', '', True), ('ModuleData', '', True),
                              ('DoorStills', '.png', False), ('RuntimeAssets', '.json', False), ('Prefabs', '.xml', False),
                              (os.path.join('RuntimeAssets', 'sky'), '.dds', False), (os.path.join('RuntimeAssets', 'sky'), '.json', False)):
        top = os.path.join(src, folder)
        if not os.path.isdir(top):
            continue
        for root, dirs, files in os.walk(top):
            if not deep:
                dirs[:] = []
            for f in files:
                if ext and not f.lower().endswith(ext):
                    continue
                names.add(os.path.relpath(os.path.join(root, f), src).replace('\\', '/'))
    # Own sky (release 0.1): the csproj copies tools/sky/shaders/*.rs to <module>/Shaders/ (SkyShaderHook reads it there).
    sky = os.path.join(tree, 'tools', 'sky', 'shaders')
    if os.path.isdir(sky):
        for f in sorted(os.listdir(sky)):
            if f.lower().endswith('.rs'):
                names.add('Shaders/' + f)
    # R-133: the river shader the csproj generates there from the game's water_surface.rs (tools/water/make_river_shader.py),
    # and its debug variant (water_river_shader_debug)
    names.add('Shaders/cwe_river_water_surface.rs')
    names.add('Shaders/cwe_river_water_surface_debug.rs')
    return names


def pack_entries(root, w):
    """Scene folder names that the game unpacks from the world's stream packs at run time.

    NativeSettlementLoader / InteriorLoader write each pack entry out as SceneObj/<name>/scene.xscene when a settlement
    or interior loads, and merged runs as SceneObj/<first>_m (stream_piece_merge), then delete them again. These
    folders are run-time products: the package ships the packs, not the unpacked folders (package test p1, 11-10: the
    run rewrote them in place). Pack format: "name\\nlength\\n" + scene bytes, repeated."""
    names = set()
    sp = os.path.join(root, 'StreamPacks')
    if not os.path.isdir(sp):
        return names
    for s in os.scandir(sp):
        if not (s.is_dir(follow_symlinks=False) and (s.name == w or s.name.startswith(w + '_'))):
            continue
        for dirpath, _dirs, files in os.walk(s.path):
            for f in files:
                if not f.lower().endswith('.pack'):
                    continue
                with open(os.path.join(dirpath, f), 'rb') as fh:
                    while True:
                        name = fh.readline()
                        if not name:
                            break
                        length = fh.readline()
                        try:
                            n = int(length.strip())
                        except ValueError:
                            break
                        names.add(name.rstrip(b'\r\n').decode('utf-8', 'replace'))
                        fh.seek(n, 1)
    return names


def is_unpacked(folder, entries, w):
    # Pack entries and their merged runs (settlements, interiors), and the flora cells FloraRegions inflates from the
    # region files as <world>__tile_fn_* / <world>__tile_ff_* (FloraRegions.cs, "{world}__{id}__{season key}"), and the
    # siege layers' pieces SiegeLayer.cs writes from SiegeLayers/<world>/<id>.pack as <world>_siege__<id>__NNNN.
    return (folder in entries or (folder.endswith('_m') and folder[:-2] in entries)
            or folder.startswith(w + '__tile_fn_') or folder.startswith(w + '__tile_ff_')
            or folder.startswith(w + '_siege__'))


def build_plan(args):
    w = args.world
    token = re.compile(re.escape(w) + r'(?![A-Za-z0-9])')
    own, data = args.own, args.data
    plan = Plan()
    deployed = deployed_names(args.tree)
    deployed_low = {n.lower() for n in deployed}

    # 1. The test module's own root: named files only; everything else there is listed, not taken.
    taken = set()
    for pat in OWN_FILES:
        name = pat.format(w=w)
        p = os.path.join(args.settings if name in SETTINGS_FILES else own, name)
        if not os.path.isfile(p) or os.path.islink(p):
            plan.skips.append(('own', name, 'MISSING (required)'))
            plan.flags.append('own: required file missing: ' + name)
            continue
        st = os.stat(p)
        plan.add(name, p, st.st_size, int(st.st_mtime), 'own')
        taken.add(name.lower())
    # 1b. The sight map (R-92, line_of_sight=1): without sight_<world>.bin beside the world, line of sight does nothing.
    #     Taken from --sight-module (where sight_raster.py wrote it; check it first with tools/world/sight_gate.py).
    for pat in SIGHT_FILES:
        name = pat.format(w=w)
        if not args.sight_module:
            plan.flags.append('sight: no --sight-module, %s not staged (line of sight would do nothing)' % name)
            continue
        p = os.path.join(args.sight, name)
        if not os.path.isfile(p) or os.path.islink(p):
            plan.flags.append('sight: required file missing: ' + p)
            continue
        st = os.stat(p)
        plan.add(name, p, st.st_size, int(st.st_mtime), 'own')
        taken.add(name.lower())
    for e in sorted(os.scandir(own), key=lambda e: e.name.lower()):
        if e.name.lower() not in taken:
            plan.skips.append(('own', e.name + ('/' if e.is_dir(follow_symlinks=False) else ''), 'not part of the package'))

    # 2. The world data.
    entries = pack_entries(data, w)
    for e in sorted(os.scandir(data), key=lambda e: e.name.lower()):
        name, low = e.name, e.name.lower()
        if is_link(e):
            plan.skips.append(('data', name, 'symbolic link or junction'))
            continue
        if e.is_dir(follow_symlinks=False):
            if low == 'sceneobj':
                for s in sorted(os.scandir(e.path), key=lambda x: x.name.lower()):
                    if is_link(s) or not s.is_dir(follow_symlinks=False):
                        plan.skips.append(('data', 'SceneObj/' + s.name, 'link or loose file'))
                    elif not (s.name == w or s.name.startswith(w + '_')):
                        plan.skips.append(('data', 'SceneObj/' + s.name + '/', 'another world'))
                    elif s.name.endswith('_rt'):
                        plan.skips.append(('data', 'SceneObj/' + s.name + '/', 'run-time copy'))
                    elif is_unpacked(s.name, entries, w):
                        plan.skips.append(('data', 'SceneObj/' + s.name + '/', 'unpacked from a stream pack at run time'))
                    else:
                        plan.walk(s.path, 'SceneObj/' + s.name, 'data')
            elif low in ('streampacks', 'siegelayers'):
                for s in sorted(os.scandir(e.path), key=lambda x: x.name.lower()):
                    if is_link(s):
                        plan.skips.append(('data', name + '/' + s.name, 'symbolic link or junction'))
                    elif s.is_dir(follow_symlinks=False) and (s.name == w or s.name.startswith(w + '_')):
                        plan.walk(s.path, name + '/' + s.name, 'data')
                    else:
                        plan.skips.append(('data', name + '/' + s.name, 'another world'))
            elif low == 'navmeshprefabs':
                for s in sorted(os.scandir(e.path), key=lambda x: x.name.lower()):
                    r = 'NavMeshPrefabs/' + s.name
                    if is_link(s) or s.is_dir(follow_symlinks=False):
                        plan.skips.append(('data', r, 'link or folder'))
                    elif r.lower() in deployed_low:
                        plan.skips.append(('data', r, 'deployed by the build'))
                    else:
                        st = s.stat(follow_symlinks=False)
                        plan.add(r, s.path, st.st_size, int(st.st_mtime), 'data')
            elif token.search(name):
                plan.walk(e.path, name, 'data')
            else:
                plan.skips.append(('data', name + '/', 'not part of the package'))
            continue
        if low in taken:
            plan.skips.append(('data', name, "the test module's own copy is the one read"))
        elif low in deployed_low:
            plan.skips.append(('data', name, 'deployed by the build'))
        elif token.search(name) or name in DATA_GENERIC:
            st = e.stat(follow_symlinks=False)
            plan.add(name, e.path, st.st_size, int(st.st_mtime), 'data')
        else:
            plan.skips.append(('data', name, 'not part of the package'))
    for g in DATA_GENERIC:
        if g not in plan.items:
            plan.skips.append(('data', g, 'MISSING (generic table)'))

    # 3. The world map's bake (the M key's sheet). Not in the repo and not written by the build, so the build's GUI
    #    folder never has it: 0.1 shipped without one and its map never opened (the relay's audit, 11-12).
    map_bake(plan, args)

    # 3b. The compiled terrain shaders, one folder per game build (terrain_shader_pack=1).
    shader_packs(plan, args)

    # 3c. The valley voice pack beyond the repo's own clips (R-94; tools/voice/valley_pack.py, valley_pack_manifest.tsv).
    valley_voice_pack(plan, args)

    # 4. A staged name the build would write is a fault of this script.
    for rel in list(plan.items):
        if rel.lower() in deployed_low:
            plan.flags.append('staged name is build-deployed (dropped): ' + rel)
            del plan.items[rel]
    return plan, deployed


def valley_voice_pack(plan, args):
    """R-94: stage the files the valley voice pack's manifest names that the build does not deploy (the pack is generated, never in git)."""
    sys.path.insert(0, os.path.join(REPO, 'tools', 'voice'))
    import valley_pack
    pack = args.voice_pack or valley_pack.PACK_DEFAULT
    _, rows = valley_pack.read_manifest()
    if not os.path.isdir(pack):
        plan.flags.append('valley voice pack folder missing: %s (talk would be silent)' % pack)
        return
    for rel, _size, _h in rows:
        src = os.path.join(pack, rel.replace('/', os.sep))
        if not os.path.isfile(src):
            plan.flags.append('valley voice pack file missing: ' + rel)
            continue
        st = os.stat(src)
        plan.add(valley_pack.VOICE + '/' + rel, src, st.st_size, int(st.st_mtime), 'valley voice pack')


MAP_STYLES = ('traveller', 'precise')


def shader_packs(plan, args):
    """--shader-pack-module: its TerrainShaderPack/<world>/<game changeset>/ folders (pack_id.txt + D3D11: the engine's own
    compiled terrain shaders; TerrainShaderCache seeds the game's cache from the folder of the running build, so a first start
    takes about 3 minutes, not 15-20). A pack is only used when its pack_id.txt matches the world's files; the package run
    shows it ("seeded ... from the shipped pack")."""
    rel = 'TerrainShaderPack/' + args.world
    if not args.shader_pack_module:
        plan.skips.append(('pack', rel + '/', 'NOT STAGED (no --shader-pack-module): the first start compiles the terrain shaders'))
        return
    top = os.path.join(args.game, 'Modules', args.shader_pack_module, 'TerrainShaderPack', args.world)
    builds = []
    if os.path.isdir(top):
        for e in sorted(os.scandir(top), key=lambda e: e.name):
            if (e.name.isdigit() and not is_link(e) and e.is_dir(follow_symlinks=False)
                    and os.path.isfile(os.path.join(e.path, 'pack_id.txt'))
                    and os.path.isfile(os.path.join(e.path, 'D3D11', 'shader_mapping.bin'))):
                builds.append(e.name)
                plan.walk(e.path, rel + '/' + e.name, 'pack')
            else:
                plan.skips.append(('pack', rel + '/' + e.name, 'not a complete game-build pack folder'))
    if not builds:
        plan.flags.append('shader pack: required pack missing under ' + top)
    else:
        print('terrain shader packs staged for game builds: ' + ', '.join(builds))


def map_bake_folder(args):
    """--map-bake, else the data module's own bake (GUI/MapTextures/<world>, then GUI/MapTextures: WorldMapSheet.FolderFor)."""
    if args.map_bake:
        return args.map_bake
    base = os.path.join(args.data, 'GUI', 'MapTextures')
    own = os.path.join(base, args.world)
    return own if os.path.isdir(own) else base


def map_bake(plan, args):
    """Only the current bake of each style (cwe_map_current_<style>.txt, its json, the files the json names and the ones
    carrying its stamp), staged flat in GUI/MapTextures: the package is one world, and the game reads that folder when it
    has no GUI/MapTextures/<world> (WorldMapSheet.FolderFor). The bake must be of this world: its json names the scene."""
    folder = map_bake_folder(args)
    found = 0
    for style in MAP_STYLES:
        pointer = os.path.join(folder, 'cwe_map_current_%s.txt' % style)
        if not os.path.isfile(pointer):
            plan.skips.append(('map', 'GUI/MapTextures/cwe_map_current_%s.txt' % style, 'MISSING (no bake of this style)'))
            continue
        with open(pointer, 'rb') as fh:
            stamp = fh.read().decode('utf-8', 'replace').strip()
        js = os.path.join(folder, 'cwe_map_%s_%s.json' % (style, stamp))
        if not stamp or not os.path.isfile(js):
            plan.flags.append('map: the %s pointer names a bake that is not there (%s)' % (style, stamp or 'empty'))
            continue
        try:
            with open(js, 'rb') as fh:
                meta = json.loads(fh.read().decode('utf-8'))
        except ValueError:
            plan.flags.append('map: %s is not valid JSON' % os.path.basename(js))
            continue
        scene = meta.get('scene')
        if scene != args.world:
            plan.flags.append('map: the %s bake is of %s, not %s (render_map.py --scene %s --bake)' % (style, scene, args.world, args.world))
            continue
        names = {os.path.basename(pointer), os.path.basename(js)}
        for key in ('texture', 'atlas', 'warp_bin'):
            if isinstance(meta.get(key), str):
                names.add(os.path.basename(meta[key]))
        names.update(f for f in os.listdir(folder) if stamp in f and os.path.isfile(os.path.join(folder, f)))
        for n in sorted(names):
            p = os.path.join(folder, n)
            if not os.path.isfile(p) or os.path.islink(p):
                plan.flags.append('map: the %s bake names %s, which is missing' % (style, n))
                continue
            st = os.stat(p)
            plan.add('GUI/MapTextures/' + n, p, st.st_size, int(st.st_mtime), 'map')
        found += 1
    if not found and not args.no_map_bake:
        plan.flags.append('map: bake MISSING: none of %s in %s -- the M map will not open (tools/world/map_prototype/'
                          'render_map.py --bake --scene %s, then --map-bake <its --bake-out>; or --no-map-bake)'
                          % (args.world, folder, args.world))


def launcher_files():
    out = {}
    if os.path.isdir(LAUNCHER_DIR):
        for f in sorted(os.listdir(LAUNCHER_DIR)):
            p = os.path.join(LAUNCHER_DIR, f)
            if os.path.isfile(p):
                with open(p, 'rb') as fh:
                    out[f] = fh.read().replace(b'\r\n', b'\n').replace(b'\n', b'\r\n')
    out.update(GENERATED)
    return out


def report(plan, deployed, args, gen):
    items = plan.items
    total = sum(v[1] for v in items.values())
    links = [v for v in items.values() if v[3] == 'link']
    copies = [v for v in items.values() if v[3] == 'copy']
    print('world %s; own %s; data %s' % (args.world, args.own, args.data))
    print('staged: %d files, %s  (links %d, %s; copies %d, %s; written %d)' % (
        len(items), human(total), len(links), human(sum(v[1] for v in links)), len(copies),
        human(sum(v[1] for v in copies)), len(gen)))
    print('build-deployed names (from %s): %d' % (args.tree, len(deployed)))
    tops, exts = {}, {}
    for rel, v in items.items():
        top = rel.split('/')[0] if '/' in rel else '(root)'
        t = tops.setdefault(top, [0, 0]); t[0] += 1; t[1] += v[1]
        ext = os.path.splitext(rel)[1].lower() or '(none)'
        x = exts.setdefault(ext, [0, 0]); x[0] += 1; x[1] += v[1]
    print('by top folder:')
    for k in sorted(tops, key=lambda k: -tops[k][1]):
        print('  %-28s %7d files %12s' % (k, tops[k][0], human(tops[k][1])))
    print('by extension:')
    for k in sorted(exts, key=lambda k: -exts[k][1]):
        print('  %-28s %7d files %12s' % (k, exts[k][0], human(exts[k][1])))
    print('root files staged:')
    for rel in sorted(r for r in items if '/' not in r):
        print('  %-58s %12s %s %s' % (rel, human(items[rel][1]), items[rel][3], items[rel][4]))
    scene_dirs = sorted({r.split('/')[1] for r in items if r.startswith('SceneObj/')})
    kinds = {}
    for d in scene_dirs:
        k = re.sub(r'\d+', '#', d[len(args.world):])
        k = re.sub(r'__[A-Za-z_]*?[A-Z]#(_#)?', '__<settlement>', k)
        kinds[k] = kinds.get(k, 0) + 1
    print('scene folders: %d; shapes: %s' % (len(scene_dirs), ', '.join(
        '%s x%d' % (k or '(the world)', n) for k, n in sorted(kinds.items(), key=lambda kv: -kv[1])[:14])))
    for top in ('StreamPacks', 'SiegeLayers'):
        print('%s folders: %s' % (top, ', '.join(sorted({r.split('/')[1] for r in items if r.startswith(top + '/')}))))
    nav = sorted(os.path.basename(r) for r in items if r.startswith('NavMeshPrefabs/'))
    shapes = {}
    for n in nav:
        k = re.sub(r'\d+', '#', n)
        shapes[k] = shapes.get(k, 0) + 1
    print('navmesh prefabs staged: %d; shapes: %s' % (len(nav), ', '.join('%s x%d' % kv for kv in sorted(shapes.items(), key=lambda kv: -kv[1])[:12])))
    longest = max(items, key=len) if items else ''
    dest_len = len(args.dest) + 1 + len(longest)
    print('longest path: %d characters in the destination (%s)%s' % (dest_len, longest, '  ** OVER 240 **' if dest_len > 240 else ''))
    reasons = {}
    for where, name, why in plan.skips:
        reasons.setdefault((where, why), []).append(name)
    print('left out:')
    for (where, why), names in sorted(reasons.items()):
        show = names if len(names) <= args.names else names[:args.names] + ['... %d more' % (len(names) - args.names)]
        print('  [%s] %s (%d): %s' % (where, why, len(names), ', '.join(show)))
    print('flags: %s' % ('; '.join(plan.flags) if plan.flags else 'none'))


def write_manifest(path, plan, gen):
    lines = ['path\tbytes\tmtime\thow\torigin\tsource']
    for rel in sorted(plan.items):
        src, size, mtime, how, origin = plan.items[rel]
        lines.append('%s\t%d\t%d\t%s\t%s\t%s' % (rel, size, mtime, how, origin, src))
    for name in sorted(gen):
        lines.append('%s\t%d\t0\tgen\tscript\t' % (name, len(gen[name])))
    with open(path, 'wb') as fh:
        fh.write(('\n'.join(lines) + '\n').encode('utf-8'))


def read_manifest(path):
    rows = []
    with open(path, 'rb') as fh:
        for line in fh.read().decode('utf-8').split('\n')[1:]:
            if line:
                rel, size, mtime, how, origin, src = line.split('\t')
                rows.append((rel, int(size), int(mtime), how, origin, src))
    return rows


def game_running():
    try:
        out = subprocess.run(['tasklist', '/FI', 'IMAGENAME eq Bannerlord.exe', '/NH'], capture_output=True, text=True).stdout
        return 'Bannerlord.exe' in out
    except OSError:
        return False


def scan_names(extra=()):
    """The names a staged file must not hold (audit B10, 12-03): the account name and the profile folder's name, plus
    --scan-name values. Names under 3 characters are not scanned (they would match everywhere)."""
    import getpass
    names = set()
    for n in [getpass.getuser(), os.path.basename(os.environ.get('USERPROFILE', '').rstrip('\\/'))] + list(extra):
        n = (n or '').strip()
        if len(n) >= 3:
            names.add(n)
    return sorted(names)


def name_patterns(names):
    """One bytes regex per name and encoding: UTF-8 / ASCII and UTF-16LE (Windows paths in a PDB or a .NET string
    heap), both case-insensitive."""
    pats = []
    for n in names:
        u8 = re.escape(n.encode('utf-8'))
        pats.append((n, 'utf-8', re.compile(u8, re.IGNORECASE)))
        pats.append((n, 'utf-16le', re.compile(re.escape(n.encode('utf-16-le')), re.IGNORECASE)))
    return pats


def file_name_hits(path, pats, block=1 << 22):
    """[(name, encoding, offset, context)] for each name found in the file (first hit per name and encoding), read in
    blocks with an overlap so a name across a block edge is still found."""
    longest = max((len(p.pattern) for _, _, p in pats), default=0)
    hits, seen, pos, tail = [], set(), 0, b''
    with open(path, 'rb') as fh:
        while True:
            chunk = fh.read(block)
            if not chunk:
                break
            buf = tail + chunk
            base = pos - len(tail)
            for n, enc, p in pats:
                if (n, enc) in seen:
                    continue
                m = p.search(buf)
                if m:
                    seen.add((n, enc))
                    ctx = buf[max(0, m.start() - 24):m.end() + 24]
                    hits.append((n, enc, base + m.start(), ctx.decode('utf-16-le' if enc == 'utf-16le' else 'latin-1',
                                                                      errors='replace')))
            pos += len(chunk)
            tail = buf[-longest:] if longest else b''
    return hits


def name_scan(dest, rels, names, allow=()):
    """Faults for every file under dest (module-relative names) that holds one of the names. Paths in --scan-allow are
    reported but pass (a reviewed false match in packed binary data)."""
    pats = name_patterns(names)
    faults, allowed = [], []
    allow = {a.replace('\\', '/').lower() for a in allow}
    for rel in rels:
        p = os.path.join(dest, rel.replace('/', os.sep))
        if not os.path.isfile(p):
            continue
        for n, enc, off, ctx in file_name_hits(p, pats):
            line = 'name scan: %s holds the account name (%s) at %d: %r' % (rel, enc, off, ctx)
            (allowed if rel.lower() in allow else faults).append(line)
    return faults, allowed


def version_text(version, tree, world):
    """cwe_version.txt: the mod version, the commit built, the world and when (the 0.2 label lives here and in the DLL's
    informational version; SubModule.xml carries the launcher's numeric form)."""
    try:
        sha = subprocess.run(['git', '-C', tree, 'rev-parse', 'HEAD'], capture_output=True, text=True).stdout.strip()
        dirty = subprocess.run(['git', '-C', tree, 'status', '--porcelain', '--untracked-files=no'],
                               capture_output=True, text=True).stdout.strip()
    except OSError:
        sha, dirty = '', ''
    built = time.strftime('%Y-%m-%dT%H:%M:%SZ', time.gmtime())
    return ('mod=%s\ngit=%s%s\nworld=%s\nbuilt=%s\n' % (version, sha or 'unknown', '-dirty' if dirty else '', world,
                                                        built)).encode('utf-8').replace(b'\n', b'\r\n')


def release_build_cmd(args):
    """The 0.2 release build into the destination folder (audit B10): CweRelease=true (the csproj maps the build paths
    away: PathMap, deterministic), the version in the DLL, SubModule.xml's numeric v<x.y.z>."""
    numeric = args.version.split('-')[0]
    sha = subprocess.run(['git', '-C', args.tree, 'rev-parse', '--short=8', 'HEAD'], capture_output=True,
                         text=True).stdout.strip() or 'unknown'
    return ['dotnet', 'build', os.path.join(args.tree, 'CalradiaWorldEngine', 'CalradiaWorldEngine.csproj'), '-c', 'Release',
            '-nologo', '-p:BannerlordDir=%s' % args.game, '-p:ModuleName=%s' % args.dest_module,
            '-p:ModuleVersion=v%s' % args.version, '-p:CweRelease=true', '-p:GenerateAssemblyInfo=true',
            '-p:Version=%s' % numeric, '-p:FileVersion=%s.0' % numeric, '-p:AssemblyVersion=%s.0' % numeric,
            '-p:InformationalVersion=%s+g%s' % (args.version, sha)]


def release_build(args):
    if game_running():
        sys.exit('refusing: a game is running (never build beside a game)')
    if not os.path.basename(args.dest).startswith('CalradiaWorldEngineAlpha'):
        sys.exit('refusing: the destination folder name must start with CalradiaWorldEngineAlpha')
    cmd = release_build_cmd(args)
    print('build: ' + ' '.join(cmd))
    r = subprocess.run(cmd)
    if r.returncode != 0:
        sys.exit('dotnet build failed')
    sm = os.path.join(args.dest, 'SubModule.xml')
    want = 'v' + args.version.split('-')[0]
    if os.path.isfile(sm) and ('<Version value="%s"/>' % want) not in open(sm, encoding='utf-8', errors='replace').read():
        sys.exit('SubModule.xml in %s does not carry <Version value="%s"/>' % (args.dest, want))
    print('built into %s (SubModule %s, mod %s)' % (args.dest, want, args.version))


def stage(plan, gen, args):
    dest = args.dest
    if not os.path.basename(dest).startswith('CalradiaWorldEngineAlpha'):
        sys.exit('refusing: the destination folder name must start with CalradiaWorldEngineAlpha')
    os.makedirs(dest, exist_ok=True)
    made = {'link': 0, 'copy': 0, 'gen': 0}
    same, conflicts = 0, []
    t0 = time.time()
    for rel in sorted(plan.items):
        src, size, mtime, how, origin = plan.items[rel]
        dst = os.path.join(dest, rel.replace('/', os.sep))
        if os.path.lexists(dst):
            st = os.stat(dst)
            if (how == 'link' and os.path.samefile(src, dst)) or (how == 'copy' and st.st_size == size and int(st.st_mtime) == mtime):
                same += 1
                continue
            if not args.replace:
                conflicts.append(rel)
                continue
            os.remove(dst)       # removes this name only; a linked source keeps its bytes
        os.makedirs(os.path.dirname(dst), exist_ok=True)
        if how == 'link':
            os.link(src, dst)
        else:
            shutil.copy2(src, dst)
        made[how] += 1
    for name, body in gen.items():
        dst = os.path.join(dest, name)
        if os.path.lexists(dst):
            with open(dst, 'rb') as fh:
                if fh.read() == body:
                    same += 1
                    continue
            os.remove(dst)
        with open(dst, 'wb') as fh:
            fh.write(body)
        made['gen'] += 1
    print('staged into %s in %.1f s: %d links, %d copies, %d written; %d already there; %d conflicts' % (
        dest, time.time() - t0, made['link'], made['copy'], made['gen'], same, len(conflicts)))
    for c in conflicts[:40]:
        print('  CONFLICT (left alone): ' + c)
    return not conflicts


def settings_keys(path):
    """The keys a battle_settings.txt sets (lines that are not comments and hold a name before '='); [] when it has
    none or does not exist."""
    keys = []
    if os.path.isfile(path):
        with open(path, encoding='utf-8', errors='replace') as fh:
            for line in fh:
                line = line.strip()
                if line and not line.startswith('#') and line.find('=') > 0:
                    keys.append(line.split('=', 1)[0].strip())
    return keys


def verify(args, quiet=False):
    rows = read_manifest(args.manifest)
    deployed = {n.lower() for n in deployed_names(args.tree)}
    dest = args.dest
    bad, known = [], set()
    for rel, size, mtime, how, origin, src in rows:
        known.add(rel.lower())
        dst = os.path.join(dest, rel.replace('/', os.sep))
        if not os.path.isfile(dst):
            bad.append('missing: ' + rel)
            continue
        st = os.stat(dst)
        if st.st_size != size or (how != 'gen' and int(st.st_mtime) != mtime):
            bad.append('changed since staging: %s (%d B then, %d B now)' % (rel, size, st.st_size))
    # R-94: the staged voice folder lists no missing clip and holds the manifest's files, hash for hash
    sys.path.insert(0, os.path.join(REPO, 'tools', 'voice'))
    import valley_pack
    vfaults = valley_pack.verify(os.path.join(dest, valley_pack.VOICE.replace('/', os.sep)), quiet=True)
    bad.extend('valley voice pack: ' + v for v in vfaults[:40])
    build, runtime, unexpected = [], [], []
    entries = pack_entries(dest, args.world)
    for root, dirs, files in os.walk(dest):
        for f in files:
            rel = os.path.relpath(os.path.join(root, f), dest).replace('\\', '/')
            low = rel.lower()
            if low in known:
                continue
            if low in deployed:
                build.append(rel)
            elif RUNTIME.match(rel) or (low.startswith('sceneobj/') and rel.count('/') >= 2
                                        and is_unpacked(rel.split("/")[1], entries, args.world)):
                runtime.append(rel)
            else:
                unexpected.append(rel)
    missing_build = sorted(n for n in deployed if n not in {b.lower() for b in build})
    if not quiet:
        print('manifest %s: %d staged entries; %d faults' % (args.manifest, len(rows), len(bad)))
        for b in bad[:40]:
            print('  ' + b)
        print('build-deployed files present: %d of %d%s' % (len(build), len(deployed), '' if not missing_build else '; missing: ' + ', '.join(missing_build[:12])))
        print('run-time files present (never zipped): %d%s' % (len(runtime), '' if not runtime else ' -- ' + ', '.join(sorted(runtime)[:12]) + (' ...' if len(runtime) > 12 else '')))
        print('unexpected files (never zipped; look at each): %d%s' % (len(unexpected), '' if not unexpected else ' -- ' + ', '.join(sorted(unexpected)[:40])))
        if os.path.exists(os.path.join(dest, 'battle_settings.txt')) and not settings_keys(os.path.join(dest, 'battle_settings.txt')):
            print('battle_settings.txt in the folder holds comments only (the note the game makes; never zipped)')
        if os.path.exists(os.path.join(dest, 'autotest.txt')):
            print('** autotest.txt is in the folder: a waiting or stale launch line (it also holds the test queue) **')
    # The profile in the DLL decides every shipped default (the user, 2026-11-14; CLAUDE.md section 2): a settings file in
    # the staged folder, or one the launcher folder would write, may hold comments only. A file that sets a key fails here,
    # so --zip refuses, and a package run with it would not be "as shipped".
    for where, p in (('the staged folder', os.path.join(dest, 'battle_settings.txt')),
                     ('tools/package/alpha', os.path.join(LAUNCHER_DIR, 'battle_settings.txt'))):
        keys = settings_keys(p)
        if keys:
            bad.append('battle_settings.txt in %s sets %d switch(es): %s' % (where, len(keys), ', '.join(keys[:8])))
            if not quiet:
                print('  ' + bad[-1])
    # Audit B10 (12-03): no staged or build-deployed file (all that --zip can put in the package) may hold the account name:
    # a build path in the DLL or PDB, a source path in a written file. The release build maps its paths away (CweRelease).
    if getattr(args, 'name_scan', True):
        t0 = time.time()
        names = scan_names(getattr(args, 'scan_name', None) or ())
        shipped = [b for b in build if getattr(args, 'pdb', False) or not b.lower().endswith('.pdb')]   # (the zip leaves .pdb out)
        nfaults, nallowed = name_scan(dest, [r[0] for r in rows] + shipped, names, getattr(args, 'scan_allow', None) or ())
        bad.extend(nfaults)
        if not quiet:
            print('name scan: %d names, %d files, %.0f s: %d hits%s' % (len(names), len(rows) + len(build), time.time() - t0,
                                                                     len(nfaults), '' if not nallowed else ' (%d allowed: %s)'
                                                                     % (len(nallowed), '; '.join(nallowed[:5]))))
            for f in nfaults[:20]:
                print('  ' + f)
    else:
        bad.append('name scan skipped (--no-name-scan): --zip refuses')
        if not quiet:
            print(bad[-1])
    ok = not bad and not missing_build
    if not quiet:
        ok = companion_report(args) and ok
    elif args.companion:
        ok = not companion_files(args.companion)[1] and ok
    return ok, rows, build


def make_zip(args):
    if game_running():
        sys.exit('refusing: a game is running')
    ok, rows, build = verify(args)
    if not ok:
        sys.exit('refusing: --verify does not pass')
    if os.path.exists(args.zip):
        sys.exit('refusing: %s exists' % args.zip)
    module = os.path.basename(args.dest)
    names = sorted([r[0] for r in rows] + [b for b in build if args.pdb or not b.lower().endswith('.pdb')])
    faults = code_faults(names)
    if faults:
        sys.exit('refusing: code files in the package (only %s may ship): %s' % (' and '.join(MOD_DLLS), ', '.join(faults)))
    def _read(rel):
        p = os.path.join(args.dest, rel.replace('/', os.sep))
        return open(p, 'rb').read() if os.path.isfile(p) else None
    afaults = aii_glue_faults(_read(MOD_DLL) or b'', _read(AII_DLL))
    if afaults:
        sys.exit('refusing: the AI Influence bridge (R-158): ' + '; '.join(afaults))
    companion = []
    if args.companion:
        companion, cfaults = companion_files(args.companion)    # (hashed again here: the bytes zipped are the bytes checked)
        if cfaults:
            sys.exit('refusing: the companion %s is not whole: %s (or leave out --with-companion)' % (COMPANION_ID, '; '.join(cfaults[:5])))
    t0, total = time.time(), 0
    with zipfile.ZipFile(args.zip, 'w', zipfile.ZIP_DEFLATED, allowZip64=True, compresslevel=args.level) as z:
        for rel in names:
            p = os.path.join(args.dest, rel.replace('/', os.sep))
            z.write(p, 'Modules/%s/%s' % (module, rel))
            total += os.path.getsize(p)
        for rel, p, n in companion:
            z.write(p, 'Modules/%s/%s' % (COMPANION_ID, rel))
            total += n
    if companion:
        print('companion %s: %d files zipped beside the mod' % (COMPANION_ID, len(companion)))
        names = names + ['../%s/%s' % (COMPANION_ID, rel) for rel, _, _ in companion]
    h = hashlib.sha256()
    with open(args.zip, 'rb') as fh:
        for block in iter(lambda: fh.read(1 << 22), b''):
            h.update(block)
    print('%s: %d files, %s unpacked, %s zipped, %.0f s' % (args.zip, len(names), human(total), human(os.path.getsize(args.zip)), time.time() - t0))
    print('sha256 ' + h.hexdigest())


def main():
    ap = argparse.ArgumentParser(description=__doc__.split('\n')[0])
    ap.add_argument('--game', default=GAME_DEFAULT)
    ap.add_argument('--world', default='cwe_naval_g2')
    ap.add_argument('--own-module', default='CalradiaWorldEngineMini')
    ap.add_argument('--data-module', default='CWEShadow')
    ap.add_argument('--settings-module', default='', help='the module whose battle_settings.txt / node_cap.txt / '
                    'terrain_weight_lists.txt ship (default: --own-module); release 0.1 stages the hybrid world from '
                    'CalradiaWorldEngineHyMap, whose own settings file is a test profile, with Mini\'s settings')
    ap.add_argument('--map-bake', default='', help='the folder holding the world map\'s bake (render_map.py --bake '
                    '--scene <world> --bake-out <folder>, both styles); default: the data module\'s GUI/MapTextures/<world>, '
                    'else its GUI/MapTextures. Without a bake of the world --stage refuses (0.1 shipped with no map)')
    ap.add_argument('--shader-pack-module', default='', help='the module whose TerrainShaderPack/<world>/<game changeset>/ '
                    'folders are staged (the compiled terrain shaders per game build; terrain_shader_pack=1)')
    ap.add_argument('--sight-module', default='', help='the module holding sight_<world>.bin / .txt (R-92 line of sight); '
                    'without it --stage flags the sight map as missing')
    ap.add_argument('--voice-pack', default='', help='the valley voice pack folder (Voice/) the manifest tools/voice/valley_pack_manifest.tsv names '
                                                     '(default C:\\Users\\tjgg2\\cwe_voice\\pack_valley\\Voice)')
    ap.add_argument('--no-map-bake',action='store_true', help='stage without the world map (the M key shows "no baked sheet")')
    ap.add_argument('--dest-module', default='CalradiaWorldEngineAlpha')
    ap.add_argument('--tree', default=REPO, help='the checkout whose build deploys into the destination')
    ap.add_argument('--out', default=os.getcwd(), help='folder for the manifest')
    ap.add_argument('--names', type=int, default=30, help='most names printed per left-out reason')
    ap.add_argument('--replace', action='store_true')
    ap.add_argument('--pdb', action='store_true', help='--zip: include the .pdb')
    ap.add_argument('--level', type=int, default=6)
    ap.add_argument('--with-companion', action='store_true', help='put the companion module %s (Artem\'s animals, R-127) '
                    'in the zip beside the mod; off by default until its release gate is met (tools/design/ARTEM_ANIMALS.md)' % COMPANION_ID)
    ap.add_argument('--companion', default=COMPANION_DURABLE, help='with --with-companion: the durable copy of ArtemsHunts '
                    '1.2.0 (with its manifest.tsv) whose pack and sounds go in the zip')
    ap.add_argument('--version', default='0.2.0-alpha', help='the mod version: cwe_version.txt and the DLL carry it whole; '
                    'SubModule.xml gets the launcher\'s numeric v<x.y.z> (audit B10)')
    ap.add_argument('--scan-name', action='append', help='--verify / --zip: another name no file may hold (repeatable)')
    ap.add_argument('--scan-allow', action='append', help='--verify / --zip: a module-relative file whose name-scan hit was '
                    'looked at and is a false match in binary data (repeatable; reported, passes)')
    ap.add_argument('--no-name-scan', dest='name_scan', action='store_false', help='--verify without the name scan '
                    '(it then fails, so --zip refuses)')
    mode = ap.add_mutually_exclusive_group(required=True)
    mode.add_argument('--build', action='store_true', help='the release build of --tree into the destination (no game running)')
    mode.add_argument('--dry', action='store_true')
    mode.add_argument('--stage', action='store_true')
    mode.add_argument('--verify', action='store_true')
    mode.add_argument('--zip')
    args = ap.parse_args()
    try:
        sys.stdout.reconfigure(encoding='utf-8', errors='replace')
    except (AttributeError, ValueError):
        pass
    mods = os.path.join(args.game, 'Modules')
    args.own = os.path.join(mods, args.own_module)
    args.data = os.path.join(mods, args.data_module)
    args.settings = os.path.join(mods, args.settings_module or args.own_module)
    args.sight = os.path.join(mods, args.sight_module) if args.sight_module else ''
    args.dest = os.path.join(mods, args.dest_module)
    args.manifest = os.path.join(args.out, 'alpha_manifest.tsv')
    if not args.with_companion:
        args.companion = ''
    if args.build:
        release_build(args)
        return
    if args.verify:
        sys.exit(0 if verify(args)[0] else 1)
    if args.zip:
        make_zip(args)
        return
    t0 = time.time()
    plan, deployed = build_plan(args)
    gen = launcher_files()
    gen['cwe_version.txt'] = version_text(args.version, args.tree, args.world)
    report(plan, deployed, args, gen)
    companion_ok = companion_report(args)
    print('walk: %.1f s' % (time.time() - t0))
    if args.stage:
        if plan.flags and any('MISSING' in f or 'missing' in f for f in plan.flags):
            sys.exit('refusing to stage: a required file is missing')
        if not companion_ok:
            sys.exit('refusing to stage: the companion %s is not whole (or leave out --with-companion)' % COMPANION_ID)
        os.makedirs(args.out, exist_ok=True)
        ok = stage(plan, gen, args)
        write_manifest(args.manifest, plan, gen)
        print('manifest: %s' % args.manifest)
        sys.exit(0 if ok else 1)


if __name__ == '__main__':
    main()
