#!/usr/bin/env python3
"""Build the player release of CalradiaWorldEngine: a staged module folder, Nexus archives and a Steam Workshop folder.

DRAFT (2026-10-15): written without the game, the laptop or a compiler; see tools/package/README.md for the design,
what it was tested against (a fake module tree) and what to check on the first real run.

    python tools/package/package.py --version 0.1.0 --dry-run          # what would ship, sizes, missing files
    python tools/package/package.py --version 0.1.0                    # build, stage, verify, archive
    python tools/package/package.py --version 0.1.1 --no-build --core-from <built module folder>

Run it on the machine that holds the built world (the installed Modules/CalradiaWorldEngine). Python 3.8+, stdlib
only. Output goes to dist/<version>/ in the repo (ignored by git).
"""
import argparse
import datetime
import hashlib
import json
import os
import re
import shutil
import subprocess
import sys
import xml.etree.ElementTree as ET
import zipfile
from pathlib import Path

HERE = Path(__file__).resolve().parent
REPO = HERE.parents[1]
CSPROJ = REPO / 'CalradiaWorldEngine' / 'CalradiaWorldEngine.csproj'
MODULE_ID = 'CalradiaWorldEngine'
STEAM_DEFAULT = r'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord'

# What this release is built and tested against (the native patches check NATIVE_STAMP themselves).
GAME_VERSION = 'v1.5.5.124170'
NATIVE_STAMP = '6ac88eb2'
HARMONY_VERSION = 'v2.4.2.248'

VERSION_RE = re.compile(r'^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(-(alpha|beta|rc)\.[1-9]\d*)?$')
GB = 1024 ** 3


def fail(msg):
    print(f'package: ERROR: {msg}', file=sys.stderr)
    sys.exit(1)


def warn(msg):
    print(f'package: warning: {msg}')


def human(n):
    for unit in ('B', 'KB', 'MB', 'GB'):
        if n < 1024 or unit == 'GB':
            return f'{n:.0f} {unit}' if unit == 'B' else f'{n:.1f} {unit}'
        n /= 1024


# ---------------------------------------------------------------------------------------------------------------------
# Manifest

def glob_to_regex(pat):
    """'**' spans folders, '*' and '?' stay within one name, [..] is a class. Whole-path match."""
    out, i = [], 0
    while i < len(pat):
        c = pat[i]
        if pat.startswith('**/', i):
            out.append('(?:.*/)?')
            i += 3
        elif pat.startswith('**', i):
            out.append('.*')
            i += 2
        elif c == '*':
            out.append('[^/]*')
            i += 1
        elif c == '?':
            out.append('[^/]')
            i += 1
        elif c == '[':
            j = pat.find(']', i)
            if j < 0:
                out.append(re.escape(c))
                i += 1
            else:
                out.append(pat[i:j + 1])
                i = j + 1
        else:
            out.append(re.escape(c))
            i += 1
    return re.compile('^' + ''.join(out) + '$', re.IGNORECASE)   # Windows paths are case-insensitive


class Manifest:
    def __init__(self, path, scene_override=None):
        self.keys, self.sections = {}, {}
        section = None
        for raw in Path(path).read_text(encoding='utf-8').splitlines():
            line = raw.split('#', 1)[0].strip() if not raw.lstrip().startswith('#') else ''
            if not line:
                continue
            if line.startswith('[') and line.endswith(']'):
                section = line[1:-1]
                self.sections.setdefault(section, [])
            elif section is None and '=' in line:
                k, v = line.split('=', 1)
                self.keys[k.strip()] = v.strip()
            elif section is not None:
                self.sections[section].append(line)
        self.scene = scene_override or self.keys.get('scene')
        if not self.scene:
            fail(f'{path}: no "scene = ..." line')
        self._compiled = {}
        for name, pats in self.sections.items():
            if name == 'mapbake':
                continue
            comp = []
            for p in pats:
                neg = p.startswith('!')
                p = (p[1:] if neg else p).replace('{scene}', self.scene)
                comp.append((neg, glob_to_regex(p), p))
            self._compiled[name] = comp

    def patterns(self, section):
        return self._compiled.get(section, [])

    def matches(self, section, rel):
        """Last matching pattern wins; '!' patterns un-match (gitignore style)."""
        hit = False
        for neg, rx, _ in self.patterns(section):
            if rx.match(rel):
                hit = not neg
        return hit

    def excluded(self, rel):
        return self.matches('exclude', rel)


def walk(root):
    """Every file under root as (posix relative path, absolute Path)."""
    root = Path(root)
    for dirpath, dirnames, filenames in os.walk(root):
        dirnames.sort()
        for f in sorted(filenames):
            p = Path(dirpath) / f
            yield p.relative_to(root).as_posix(), p


# ---------------------------------------------------------------------------------------------------------------------
# Inputs

def resolve_world_root(source):
    """Like src/ModulePaths.cs: world_data.txt in the module folder points the world at a sibling module folder."""
    pointer = source / 'world_data.txt'
    if pointer.is_file():
        other = pointer.read_text(encoding='utf-8').strip()
        if other:
            target = (source.parent / other).resolve()
            warn(f'{pointer} points the world at {target}; reading the world from there (the pointer never ships)')
            return target
    return source


def git(*args):
    try:
        return subprocess.run(['git', '-C', str(REPO)] + list(args), capture_output=True, text=True, check=True).stdout.strip()
    except (OSError, subprocess.CalledProcessError):
        return ''


def check_git(version, allow_dirty):
    sha = git('rev-parse', '--short=10', 'HEAD') or 'unknown'
    dirty = git('status', '--porcelain', '--untracked-files=no')
    if dirty and not allow_dirty:
        fail('the working tree has uncommitted changes; commit them or pass --allow-dirty (the build would not match '
             'any commit)')
    tag = git('rev-parse', '-q', '--verify', f'refs/tags/v{version}^{{commit}}')
    head = git('rev-parse', 'HEAD')
    if tag and head and tag != head:
        fail(f'tag v{version} already exists on another commit ({tag[:10]}); pick a new version')
    return sha + ('-dirty' if dirty else '')


def build(game, stage_build, version, sha):
    """Release build straight into a staging module folder (ModuleDir is a global property, so it wins over the
    csproj's own; OutputPath and the CopyModuleFiles target follow it)."""
    if not CSPROJ.is_file():
        fail(f'{CSPROJ} not found')
    if not (Path(game) / 'bin' / 'Win64_Shipping_Client' / 'TaleWorlds.Core.dll').is_file():
        fail(f'{game} does not look like a Bannerlord install (pass --game)')
    if stage_build.exists():
        shutil.rmtree(stage_build)
    numeric = version.split('-')[0]
    cmd = ['dotnet', 'build', str(CSPROJ), '-c', 'Release', '-nologo',
           f'-p:BannerlordDir={game}', f'-p:ModuleName={MODULE_ID}', f'-p:ModuleDir={stage_build}',
           # CweRelease: compiles out the dev hooks once the gating change (README "Gating") is in; ignored before.
           '-p:CweRelease=true',
           # The csproj turns assembly info off and has no AssemblyInfo.cs; generate it here so the DLL carries the
           # version (shown in crash reports and by cwe_log's first line once the log prints it).
           '-p:GenerateAssemblyInfo=true', f'-p:Version={numeric}', f'-p:FileVersion={numeric}.0',
           f'-p:AssemblyVersion={numeric}.0', f'-p:InformationalVersion={version}+g{sha}']
    print('package: ' + ' '.join(cmd))
    r = subprocess.run(cmd)
    if r.returncode != 0:
        fail('dotnet build failed')
    return stage_build


# ---------------------------------------------------------------------------------------------------------------------
# Plan: (source file, staged relative path)

def plan_files(manifest, core_root, world_root):
    plan, skipped = {}, []
    for rel, p in walk(core_root):
        if manifest.matches('core', rel):
            if manifest.excluded(rel):
                skipped.append(rel)
            else:
                plan[rel] = p
    for rel, p in walk(world_root):
        if rel in plan or not manifest.matches('world', rel):
            continue
        if manifest.excluded(rel):
            skipped.append(rel)
        else:
            plan[rel] = p
    for rel, p in map_bake_files(manifest, world_root):
        plan.setdefault(rel, p)
    return plan, skipped


def map_bake_files(manifest, world_root):
    """Only the current bake of each style: the pointer, its json, and the files the json names or the stamp marks."""
    folder = world_root / 'GUI' / 'MapTextures'
    if not folder.is_dir():
        return []
    out = []
    for style in manifest.sections.get('mapbake', []):
        pointer = folder / f'cwe_map_current_{style}.txt'
        if not pointer.is_file():
            continue
        stamp = pointer.read_text(encoding='utf-8').strip()
        js = folder / f'cwe_map_{style}_{stamp}.json'
        names = {pointer.name}
        if js.is_file():
            names.add(js.name)
            try:
                meta = json.loads(js.read_text(encoding='utf-8'))
                for key in ('texture', 'atlas'):
                    if isinstance(meta.get(key), str):
                        names.add(Path(meta[key]).name)
            except ValueError:
                warn(f'{js} is not valid JSON')
        names.update(f.name for f in folder.iterdir() if f.is_file() and stamp and stamp in f.name)
        for n in sorted(names):
            if (folder / n).is_file():
                out.append((f'GUI/MapTextures/{n}', folder / n))
    return out


# ---------------------------------------------------------------------------------------------------------------------
# Release files

def release_submodule_xml(text, version, require_naval):
    """The dev SubModule.xml with the release version and the release dependencies (idempotent). The launcher parses
    Version as v<int>.<int>.<int>[.<int>], so a pre-release label (-alpha.1) stays out of it (VERSIONING.md)."""
    text = re.sub(r'<Version value="[^"]*"\s*/>', f'<Version value="{submodule_version(version)}"/>', text, count=1)
    if require_naval and 'Id="NavalDLC"' not in text:
        # War Sails is required in a release: the shipping scene is the War Sails map and LivingWorld only picks it
        # when NavalDLC is loaded. NavalDLC itself depends on StoryMode, so the launcher pulls that in.
        text = re.sub(r'(\s*)(<DependedModule Id="Sandbox"\s*/>)', r'\1\2\1<DependedModule Id="NavalDLC"/>', text, count=1)
    if '<DependedModuleMetadatas>' not in text:
        # Read by the BUTR launcher (load order and version hints); the vanilla launcher ignores it.
        meta = (
            '  <DependedModuleMetadatas>\n'
            f'    <DependedModuleMetadata id="Bannerlord.Harmony" order="LoadBeforeThis" version="{HARMONY_VERSION}"/>\n'
            '    <DependedModuleMetadata id="Native" order="LoadBeforeThis" version="v1.5.5"/>\n'
            '    <DependedModuleMetadata id="SandBoxCore" order="LoadBeforeThis" version="v1.5.5"/>\n'
            '    <DependedModuleMetadata id="Sandbox" order="LoadBeforeThis" version="v1.5.5"/>\n'
            + ('    <DependedModuleMetadata id="NavalDLC" order="LoadBeforeThis" version="v1.5.5"/>\n' if require_naval else '')
            + '  </DependedModuleMetadatas>\n')
        text = text.replace('  <SubModules>', meta + '  <SubModules>', 1)
    return text


def submodule_version(version):
    return 'v' + version.split('-')[0]


def check_submodule_xml(path, version, require_naval):
    try:
        root = ET.parse(path).getroot()
    except ET.ParseError as e:
        fail(f'{path}: not valid XML after stamping: {e}')
    get = lambda tag: (root.find(tag).get('value') if root.find(tag) is not None else None)
    if get('Id') != MODULE_ID:
        fail(f'{path}: Id is {get("Id")!r}, not {MODULE_ID!r} (a dev module copy such as CalradiaWorldEngineAgents?)')
    if get('Version') != submodule_version(version):
        fail(f'{path}: Version is {get("Version")!r}, expected {submodule_version(version)}')
    deps = {d.get('Id') for d in root.iter('DependedModule')}
    need = {'Bannerlord.Harmony', 'Native', 'SandBoxCore', 'Sandbox'} | ({'NavalDLC'} if require_naval else set())
    if need - deps:
        fail(f'{path}: missing dependencies {sorted(need - deps)}')
    for sub in root.iter('SubModule'):
        dll = sub.find('DLLName')
        if dll is not None and not (path.parent / 'bin' / 'Win64_Shipping_Client' / dll.get('value')).is_file():
            fail(f'{path}: DLL {dll.get("value")} is not in bin/Win64_Shipping_Client')


def sha256(path, buf=4 * 1024 * 1024):
    h = hashlib.sha256()
    with open(path, 'rb') as f:
        for chunk in iter(lambda: f.read(buf), b''):
            h.update(chunk)
    return h.hexdigest()


def world_fingerprint(stage, world_rels):
    """Names and sizes of every world file: changes whenever the world is rebuilt (cheap; no hashing of ~2 GB)."""
    h = hashlib.sha256()
    for rel in sorted(world_rels):
        h.update(f'{rel}\t{(stage / rel).stat().st_size}\n'.encode())
    return h.hexdigest()[:16]


# ---------------------------------------------------------------------------------------------------------------------
# Archives

def split_volumes(files, limit):
    """Greedy, in path order (so folders stay together), each volume under `limit` bytes. Every volume is a complete
    zip on its own (Nexus and players get independent archives, not a spanned set)."""
    vols, cur, size = [], [], 0
    for rel, n in files:
        if cur and size + n > limit:
            vols.append(cur)
            cur, size = [], 0
        cur.append(rel)
        size += n
    if cur:
        vols.append(cur)
    return vols


def write_zip(path, stage, rels, level, prefix):
    tmp = path.with_suffix('.zip.part')
    with zipfile.ZipFile(tmp, 'w', zipfile.ZIP_DEFLATED, allowZip64=True, compresslevel=level) as z:
        for rel in rels:
            z.write(stage / rel, f'{prefix}/{rel}')
    os.replace(tmp, path)
    return path


# ---------------------------------------------------------------------------------------------------------------------

def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument('--version', required=True, help='mod version, MAJOR.MINOR.PATCH[-alpha.N|-beta.N|-rc.N]')
    ap.add_argument('--game', default=os.environ.get('BANNERLORD_DIR', STEAM_DEFAULT), help='Bannerlord install (build references)')
    ap.add_argument('--source', help='module folder holding the built world (default <game>/Modules/CalradiaWorldEngine)')
    ap.add_argument('--core-from', help='with --no-build: an already built module folder for the [core] files (default --source)')
    ap.add_argument('--no-build', action='store_true', help='do not run dotnet build')
    ap.add_argument('--manifest', default=str(HERE / 'manifest.txt'))
    ap.add_argument('--scene', help='override the manifest scene')
    ap.add_argument('--world-version', type=int, help='world data version (default: manifest world_version)')
    ap.add_argument('--out', default=str(REPO / 'dist'))
    ap.add_argument('--split-gb', type=float, default=3.9, help='largest single archive (Nexus: keep well under its per-file cap)')
    ap.add_argument('--zip-level', type=int, default=6)
    ap.add_argument('--naval-ships', action='store_true', help='ship naval_world.txt (War Sails ships in the world on by default)')
    ap.add_argument('--no-workshop', action='store_true', help='skip the Steam Workshop folder')
    ap.add_argument('--allow-dirty', action='store_true')
    ap.add_argument('--dry-run', action='store_true', help='plan, list sizes and missing files; write nothing')
    a = ap.parse_args()

    if not VERSION_RE.match(a.version):
        fail(f'version {a.version!r} is not MAJOR.MINOR.PATCH[-alpha.N|-beta.N|-rc.N] (see VERSIONING.md)')
    manifest = Manifest(a.manifest, a.scene)
    world_version = a.world_version if a.world_version is not None else int(manifest.keys.get('world_version', '1'))
    require_naval = manifest.keys.get('require_naval', 'yes').lower() in ('yes', 'true', '1')

    source = Path(a.source) if a.source else Path(a.game) / 'Modules' / MODULE_ID
    if not source.is_dir():
        fail(f'source module folder {source} not found (pass --source)')
    if source.name != MODULE_ID:
        warn(f'source folder is {source.name}, not {MODULE_ID}: a dev copy? Only its world data is used.')
    world_root = resolve_world_root(source)
    if not (world_root / 'SceneObj' / manifest.scene).is_dir():
        fail(f'{world_root} has no SceneObj/{manifest.scene}: build the world first, or pass --source')

    sha = check_git(a.version, a.allow_dirty or a.dry_run)
    out = Path(a.out) / a.version
    stage_root = out / 'stage'
    stage = stage_root / 'Modules' / MODULE_ID

    if a.no_build or a.dry_run:
        core_root = Path(a.core_from) if a.core_from else source
        if not a.dry_run:
            warn(f'--no-build: core files (DLL, SubModule.xml, GUI) taken from {core_root}; make sure that DLL is the '
                 f'Release build of {sha}')
    else:
        core_root = build(a.game, out / 'build' / MODULE_ID, a.version, sha)

    plan, skipped = plan_files(manifest, core_root, world_root)
    if a.naval_ships:
        plan['naval_world.txt'] = None   # written below
    world_rels = [r for r in plan if not manifest.matches('core', r) and r != 'naval_world.txt']

    # Report.
    sizes = {r: (p.stat().st_size if p else 0) for r, p in plan.items()}
    groups = {}
    for r, n in sizes.items():
        parts = r.split('/')
        key = '/'.join(parts[:2]) if parts[0] in ('SceneObj', 'StreamPacks', 'SiegeLayers', 'GUI', 'NavMeshPrefabs') and len(parts) > 2 else (parts[0] if len(parts) > 1 else '(module root files)')
        groups[key] = groups.get(key, 0) + n
    total = sum(sizes.values())
    print(f'\npackage: {a.version} (world {world_version}, scene {manifest.scene}, git {sha})')
    print(f'  core from  {core_root}\n  world from {world_root}\n')
    for k, n in sorted(groups.items(), key=lambda kv: -kv[1]):
        print(f'  {human(n):>10}  {k}')
    print(f'  {human(total):>10}  TOTAL, {len(plan)} files (uncompressed)')
    if skipped:
        print(f'  ({len(skipped)} matched files left out by [exclude], e.g. {", ".join(skipped[:3])})')
    big = [(r, n) for r, n in sizes.items() if n > a.split_gb * GB]
    if big:
        fail(f'files larger than one archive ({a.split_gb} GB): {big}')

    def missing_required(have):
        miss = []
        for neg, rx, pat in manifest.patterns('required'):
            if not any(rx.match(r) for r in have):
                miss.append(pat)
        return miss

    miss = missing_required(plan.keys())
    if a.dry_run:
        print('\npackage: dry run; missing required files: ' + (', '.join(miss) if miss else 'none'))
        return
    if miss:
        fail('required files missing (see manifest [required]): ' + ', '.join(miss))

    # Stage.
    if stage_root.exists():
        shutil.rmtree(stage_root)
    for rel, p in plan.items():
        dst = stage / rel
        dst.parent.mkdir(parents=True, exist_ok=True)
        if p is None:
            continue
        shutil.copy2(p, dst)
    if a.naval_ships:
        (stage / 'naval_world.txt').write_text('1\n', encoding='utf-8')

    sm = stage / 'SubModule.xml'
    sm.write_text(release_submodule_xml(sm.read_text(encoding='utf-8'), a.version, require_naval), encoding='utf-8')
    check_submodule_xml(sm, a.version, require_naval)

    fp = world_fingerprint(stage, world_rels)
    (stage / 'cwe_version.txt').write_text(
        f'mod={a.version}\nworld={world_version}\nworld_fingerprint={fp}\nscene={manifest.scene}\n'
        f'game={GAME_VERSION}\nnative_stamp={NATIVE_STAMP}\nharmony={HARMONY_VERSION}\ngit={sha}\n'
        f'built={datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")}\n', encoding='utf-8')
    readme = HERE / 'PLAYER_README.md'
    if readme.is_file():
        shutil.copy2(readme, stage / 'README.md')

    # A world rebuilt without a world_version bump would give players a world zip that silently differs.
    fps_path = Path(a.out) / 'world_fingerprints.json'
    fps = json.loads(fps_path.read_text()) if fps_path.is_file() else {}
    if fps.get(str(world_version), fp) != fp:
        fail(f'world {world_version} was released before with a different world (fingerprint {fps[str(world_version)]}, '
             f'now {fp}): bump world_version in the manifest (VERSIONING.md)')
    fps[str(world_version)] = fp

    # Verify the finished stage again: nothing excluded, everything required.
    staged = [r for r, _ in walk(stage)]
    leaked = [r for r in staged if manifest.excluded(r) and not (a.naval_ships and r == 'naval_world.txt')]
    if leaked:
        fail(f'excluded files in the stage: {leaked[:10]}')
    miss = missing_required(staged)
    if miss:
        fail('required files missing from the stage: ' + ', '.join(miss))

    # Archives: core (every release) and world (only when world_version changes; same name, so it is reused).
    core_rels = [r for r in staged if r not in world_rels]
    base = f'{MODULE_ID}-{a.version}'
    zips = [write_zip(out / f'{base}-core.zip', stage, core_rels, a.zip_level, f'Modules/{MODULE_ID}')]
    vols = split_volumes([(r, (stage / r).stat().st_size) for r in sorted(world_rels)], int(a.split_gb * GB))
    for i, vol in enumerate(vols, 1):
        part = '' if len(vols) == 1 else f'-part{i}of{len(vols)}'
        zips.append(write_zip(out / f'{MODULE_ID}-world{world_version}-{manifest.scene}{part}.zip', stage, vol,
                              a.zip_level, f'Modules/{MODULE_ID}'))

    with open(out / 'FILES.txt', 'w', encoding='utf-8') as f:
        for r in staged:
            f.write(f'{sha256(stage / r)}  {(stage / r).stat().st_size:>12}  {r}\n')
    with open(out / 'SHA256SUMS.txt', 'w', encoding='utf-8') as f:
        for z in zips:
            f.write(f'{sha256(z)}  {z.name}\n')
    fps_path.write_text(json.dumps(fps, indent=2) + '\n')

    pdbs = list((out / 'build' / MODULE_ID).rglob('*.pdb')) if (out / 'build').is_dir() else []
    if pdbs:
        sym = out / f'symbols-{a.version}'
        sym.mkdir(exist_ok=True)
        for p in pdbs:
            shutil.copy2(p, sym / p.name)

    if not a.no_workshop:
        ws = out / 'workshop' / MODULE_ID
        if ws.parent.exists():
            shutil.rmtree(ws.parent)
        shutil.copytree(stage, ws)
        tpl = (HERE / 'WorkshopUpdate.xml.template').read_text(encoding='utf-8')
        desc = (HERE / 'workshop_description.txt')
        xml_safe = lambda s: s.replace('&', '&amp;').replace('"', '&quot;').replace('<', '&lt;')
        filled = (tpl.replace('{MODULE_FOLDER}', xml_safe(str(ws.resolve())))
                     .replace('{VERSION}', a.version)
                     .replace('{DESCRIPTION}', xml_safe(desc.read_text(encoding='utf-8').strip()) if desc.is_file() else '')
                     .replace('{IMAGE}', xml_safe(str((HERE / 'workshop_preview.png').resolve()))))
        (out / 'workshop' / 'WorkshopUpdate.xml').write_text(filled, encoding='utf-8')

    print(f'\npackage: done -> {out}')
    for z in zips:
        print(f'  {human(z.stat().st_size):>10}  {z.name}')
    print('  next: install the zips into a clean game (README "Release checklist"), then tag v' + a.version)


if __name__ == '__main__':
    main()
