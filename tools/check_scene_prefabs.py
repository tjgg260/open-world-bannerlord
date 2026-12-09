"""Every prefab a built world scene names is defined where the game will look for it (D063, R-127, 2026-11-25).

A scene that names a prefab no loaded module defines is a load risk (at best the piece is silently missing). The
valley builds name our own prefabs: cwe_vineyard_a1..b3 with --land-growth-vine-tinted (CalradiaWorldEngine/Prefabs/
cwe_vines.xml), cwe_water, cwe_rocks_*. A module whose world is copied in by hand (the daily Sim swap) can carry the
world without the Prefabs folder: vc7's Sim deploy copied NavMeshPrefabs but not Prefabs. Run this on the module the
world will be played in, after the copy and before any game load:

    python -I tools/check_scene_prefabs.py "<game>/Modules/CalradiaWorldEngineSim" cwe_naval_rm89vc7

The scene: <module>/SceneObj/<scene>/scene.xscene.baked if present (what the game loads), else scene.xscene.
Defined: <module>/Prefabs/*.xml, the native modules' Prefabs and ModuleData (Native, SandBoxCore, SandBox, StoryMode,
NavalDLC), and each --also module's Prefabs (e.g. --also CalradiaWorldEngineAnimals). Prints one MISSING line per
undefined name with its count and exits 1; exits 0 with a one-line summary otherwise. Offline, a few seconds."""
import argparse
import glob
import os
import re
import sys
import xml.etree.ElementTree as ET

NATIVE_MODULES = ['Native', 'SandBoxCore', 'SandBox', 'StoryMode', 'NavalDLC']
PREFAB_REF = re.compile(r'<game_entity\b[^>]*?\bprefab="([^"]+)"')


def defined_in(module_dir, with_module_data=False):
    """Prefab names defined at the top level of a module's prefab files ({name: file})."""
    files = glob.glob(os.path.join(module_dir, 'Prefabs', '*.xml'))
    if with_module_data:
        files += glob.glob(os.path.join(module_dir, 'ModuleData', '**', '*.xml'), recursive=True)
    out = {}
    for f in sorted(files):
        try:
            root = ET.parse(f).getroot()
        except (ET.ParseError, OSError):
            continue
        if root.tag != 'prefabs':
            continue
        for ge in root:
            if ge.tag == 'game_entity' and 'name' in ge.attrib:
                out.setdefault(ge.attrib['name'], f)
    return out


def scene_refs(module_dir, scene):
    """(scene file, {prefab name: count}) for the scene the game would load."""
    d = os.path.join(module_dir, 'SceneObj', scene)
    for name in ('scene.xscene.baked', 'scene.xscene'):
        p = os.path.join(d, name)
        if os.path.exists(p):
            counts = {}
            with open(p, encoding='utf-8', errors='replace') as fh:
                for m in PREFAB_REF.finditer(fh.read()):
                    counts[m.group(1)] = counts.get(m.group(1), 0) + 1
            return p, counts
    return None, {}


def check(module_dir, scene, game_modules, also=()):
    """Returns (scene file, refs, missing {name: count}, defined count)."""
    path, refs = scene_refs(module_dir, scene)
    have = set(defined_in(module_dir))
    for m in NATIVE_MODULES:
        have |= set(defined_in(os.path.join(game_modules, m), with_module_data=True))
    for m in also:
        have |= set(defined_in(os.path.join(game_modules, m)))
    missing = {n: c for n, c in refs.items() if n not in have}
    return path, refs, missing, len(have)


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__.split('\n\n')[0])
    ap.add_argument('module', help='the module folder the world is played in (…/Modules/CalradiaWorldEngineSim)')
    ap.add_argument('scene', help='the world scene name (cwe_naval_rm89vc7)')
    ap.add_argument('--also', action='append', default=[], help='another loaded module whose Prefabs count (repeatable)')
    ap.add_argument('--modules', help="the game's Modules folder (default: the module's parent)")
    a = ap.parse_args(argv)
    module = os.path.abspath(a.module)
    game_modules = os.path.abspath(a.modules) if a.modules else os.path.dirname(module)
    path, refs, missing, n_have = check(module, a.scene, game_modules, a.also)
    if path is None:
        print(f'MISSING scene: no SceneObj/{a.scene}/scene.xscene(.baked) in {module}')
        return 1
    ours = sorted(n for n in refs if n.startswith('cwe_'))
    for n in sorted(missing, key=lambda k: (-missing[k], k)):
        print(f'MISSING prefab "{n}" named {missing[n]} time(s) in {os.path.basename(path)}: defined in no loaded module '
              f'(the module\'s Prefabs, {", ".join(NATIVE_MODULES)}{", " + ", ".join(a.also) if a.also else ""})')
    print(f'{os.path.basename(module)}/{a.scene}: {sum(refs.values())} prefab references, {len(refs)} names '
          f'({len(ours)} ours: {", ".join(ours[:8])}{" ..." if len(ours) > 8 else ""}); {n_have} prefabs defined; '
          f'{len(missing)} undefined')
    return 1 if missing else 0


if __name__ == '__main__':
    sys.exit(main())
