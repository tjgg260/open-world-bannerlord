"""The module's data files against the game, offline (no game run).

    python tools/check_data.py [--game "<Bannerlord folder>"]

1. Every XML the module ships (SubModule.xml, ModuleData, GUI, Prefabs, AnimData) is well-formed.
2. Every id they name -- "Monster.x" / "Culture.x" references, action sets, monster usages, collision classes, item
   categories, modifier groups, brushes in our GUI prefabs -- is defined in our data or in the modules a campaign loads
   (Native, SandBoxCore, SandBox, StoryMode, NavalDLC).
3. Every id the code names as a literal -- MBObjectManager GetObject<T>("id"), ActionIndexCache.Create("act_x"),
   MBActionSet.GetActionSet("as_x"), GameEntity.Instantiate(scene, "prefab"), sound events, GameTexts.FindText("str_x"),
   FaceGen.GetMonsterWithSuffix(race, "_suffix") -- is defined there too.
4. SubModule.xml: each depended module is installed under that id, each XmlNode's file exists.

Exit code 1 when anything is missing. Lookups whose id is not a literal are counted, not checked.
"""
import argparse
import glob
import os
import re
import subprocess
import sys
import xml.etree.ElementTree as ET

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
MOD = os.path.join(ROOT, 'CalradiaWorldEngine')
NATIVE_MODULES = ['Native', 'SandBoxCore', 'SandBox', 'StoryMode', 'NavalDLC']

ap = argparse.ArgumentParser()
ap.add_argument('--game', default=r'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord')
args = ap.parse_args()
GAME_MODULES = os.path.join(args.game, 'Modules')

problems = []
notes = []


def rel(p):
    return os.path.relpath(p, ROOT).replace('\\', '/')


def parse(path):
    with open(path, 'rb') as f:
        data = f.read()
    return ET.fromstring(data)


# ---------------------------------------------------------------- 1. well-formed
shipped = []
for sub in ['SubModule.xml', 'ModuleData/**/*.xml', 'GUI/**/*.xml', 'Prefabs/*.xml', 'AnimData/**/*.xml']:
    shipped += glob.glob(os.path.join(MOD, sub), recursive=True)
# R-141: the companion CalradiaWorldEnginePB's files that are on (pb_r141_*) are checked like ours; its prefabs all load
# with the module, so they count as defined (indexed below).
COMPANION = os.path.join(ROOT, 'companion', 'CalradiaWorldEnginePB')
shipped += glob.glob(os.path.join(COMPANION, 'ModuleData', '**', 'pb_r141_*.xml'), recursive=True)
ours = {}
for p in sorted(set(shipped)):
    try:
        ours[p] = parse(p)
    except ET.ParseError as e:
        problems.append(f'{rel(p)}: not well-formed: {e}')

# ---------------------------------------------------------------- the index: what is defined
defs = {}
native_uses = set()   # (attribute, value) native's own data uses


def define(kind, value):
    defs.setdefault(kind, set()).add(value)


def index(root, source_dir):
    for el in root.iter():
        tag = el.tag
        if 'id' in el.attrib:
            define(tag, el.attrib['id'])
            if tag == 'CraftedItem':
                define('Item', el.attrib['id'])
        if tag == 'action' and 'name' in el.attrib:
            define('action', el.attrib['name'])
        if tag == 'action_set':
            if 'skeleton' in el.attrib:
                define('skeleton', el.attrib['skeleton'])
        if tag == 'monster' and 'sound_and_collision_info_class' in el.attrib:
            define('collision_class', el.attrib['sound_and_collision_info_class'])
        if tag == 'event' and 'path' in el.attrib:
            define('sound', el.attrib['path'])
        if tag == 'Brush' and 'Name' in el.attrib:
            define('Brush', el.attrib['Name'])
        if source_dir != MOD:
            for k in ('item_category', 'monster_usage', 'modifier_group', 'action_set', 'sound_and_collision_info_class'):
                if k in el.attrib:
                    native_uses.add((k, el.attrib[k]))
    if root.tag == 'prefabs':
        for ge in root:
            if ge.tag == 'game_entity' and 'name' in ge.attrib:
                define('prefab', ge.attrib['name'])


bad_native = 0
for m in NATIVE_MODULES:
    base = os.path.join(GAME_MODULES, m)
    files = glob.glob(os.path.join(base, 'ModuleData', '**', '*.xml'), recursive=True) + glob.glob(os.path.join(base, 'Prefabs', '*.xml')) + \
        glob.glob(os.path.join(base, 'GUI', '**', '*.xml'), recursive=True)
    for p in files:
        try:
            index(parse(p), base)
        except (ET.ParseError, OSError):
            bad_native += 1
for p in glob.glob(os.path.join(COMPANION, 'Prefabs', '*.xml')):
    try:
        index(parse(p), COMPANION)
    except (ET.ParseError, OSError):
        problems.append(f'{rel(p)}: not well-formed')
native_prefabs = set(defs.get('prefab', ()))
for p, root in ours.items():
    if '/AnimData/' in p.replace('\\', '/'):
        continue   # not installed yet (the editor import)
    index(root, MOD)
# The companion modules' prefabs (R-139's CalradiaWorldEnginePB, shipped beside the module with package.py --companion):
# their names count as defined for our code that spawns them behind its own switch (R-143: pb_prisoner_wagon, pb_loot ...).
for p in glob.glob(os.path.join(ROOT, 'companion', '*', 'Prefabs', '*.xml')):
    try:
        root = parse(p)
    except (ET.ParseError, OSError):
        problems.append(f'{rel(p)}: not well-formed')
        continue
    if root.tag == 'prefabs':
        for ge in root:
            if ge.tag == 'game_entity' and 'name' in ge.attrib:
                define('prefab', ge.attrib['name'])
# Objects the game registers in code, not XML (1.5.5: grain, hides, tools ... and every item category), read from the
# decompiled registrars (ilspycmd): their Create("id") calls.
CODE_REGISTRARS = [('TaleWorlds.CampaignSystem.DefaultItems', 'TaleWorlds.CampaignSystem.dll', 'Item'),
                   ('TaleWorlds.Core.DefaultItemCategories', 'TaleWorlds.Core.dll', 'ItemCategory')]
for cls, dll, kind in CODE_REGISTRARS:
    try:
        out = subprocess.run(['ilspycmd', '-t', cls, os.path.join(args.game, 'bin', 'Win64_Shipping_Client', dll)],
                             capture_output=True, text=True, timeout=300).stdout
        found = re.findall(r'Create\("([A-Za-z0-9_]+)"', out)
        for i in found:
            define(kind, i)
        if not found:
            notes.append(f'no ids read from {cls} (ilspycmd missing?): {kind} checks may report code-registered ids')
    except (OSError, subprocess.SubprocessError) as e:
        notes.append(f'{cls} not read ({e}): {kind} checks may report code-registered ids')
installed_ids = {}
for sm in glob.glob(os.path.join(GAME_MODULES, '*', 'SubModule.xml')):
    try:
        idel = parse(sm).find('Id')
        if idel is not None:
            installed_ids[idel.attrib.get('value')] = os.path.basename(os.path.dirname(sm))
    except (ET.ParseError, OSError):
        pass


# Known and handled: reported as such, not as problems.
KNOWN = {('action_set', 'hare'): "native's hare action set ships commented out in 1.5.5 (Native/ModuleData/action_sets.xml); "
                                 "hares are our cwe_hare only (wildlife_hares, Wildlife/AnimalAssets.Hare), and NotSpawnable refuses "
                                 "any animal whose monster's action set is missing",
         ('Item', 'cwe_hare'): "staged in tools/assets/animals/hare until its clips are imported (one commit with the pack); "
                               "until then AnimalAssets.Hare finds no item and spawns no hare",
         # Escaped to the shipped siege camp (SiegeCampVisible, siege_camp_visible / siege_camp_works = 1): these are
         # HomesteadsReloaded's prefabs (an outside mod), not the game's, so for players they are never placed (logged
         # "not placed"). Found by the id-table check 2026-11-29 (R-136). The shaped yard (siege_works_engines) uses native
         # ones; the old path's swap is a hotfix candidate.
         ('prefab', 'camp_torch'): "HomesteadsReloaded's (an outside mod): the siege camp's edge torches are missing for players (R-136 finding)",
         ('prefab', 'lumberjack_sawbench'): "HomesteadsReloaded's: missing in the old engine yard (siege_works_engines=0) (R-136 finding)",
         ('prefab', 'lumberjack_wood_pile'): "HomesteadsReloaded's: missing in the old engine yard (siege_works_engines=0) (R-136 finding)",
         ('prefab', 'lumberjack_wood_heap_1'): "HomesteadsReloaded's: missing in the old engine yard (siege_works_engines=0) (R-136 finding)"}


def check(kind, value, where, what=None, fallback=False, probe=False):
    if value in defs.get(kind, ()):
        return True
    # FindText("str_x", "Variation") reads a string whose id is written str_x.Variation.
    if kind == 'string' and any(d.startswith(value + '.') for d in defs.get(kind, ())):
        return True
    if (kind, value) in KNOWN:
        notes.append(f'{where}: {what or kind} "{value}": known -- {KNOWN[(kind, value)]}')
        return False
    if probe:
        notes.append(f'{where}: {what or kind} "{value}" is defined nowhere; the code tests for it (IsValid)')
        return False
    if fallback:
        notes.append(f'{where}: {what or kind} "{value}" (a ?? fallback) is defined nowhere: a dead fallback')
        return False
    problems.append(f'{where}: {what or kind} "{value}" is defined nowhere (ours, {", ".join(NATIVE_MODULES)})')
    return False


# ---------------------------------------------------------------- 2. what our XML names
REF = re.compile(r'^(Monster|Culture|Item|ItemCategory|NPCCharacter|CharacterObject|ItemModifierGroup|SkeletonScale)\.([A-Za-z0-9_]+)$')
ATTR = {'action_set': 'action_set', 'monster_usage': 'monster_usage_set', 'sound_and_collision_info_class': 'collision_class',
        'item_category': 'ItemCategory', 'modifier_group': 'ItemModifierGroup'}
checked_xml = 0
for p, root in ours.items():
    if '/AnimData/' in p.replace('\\', '/'):
        continue
    for el in root.iter():
        for k, v in el.attrib.items():
            m = REF.match(v)
            if m:
                kind = 'NPCCharacter' if m.group(1) == 'CharacterObject' else m.group(1)
                check(kind, m.group(2), rel(p), f'{k}={v}:')
                checked_xml += 1
            elif k in ATTR and v:
                if (k, v) in native_uses and v not in defs.get(ATTR[k], ()):
                    notes.append(f'{rel(p)}: {k}="{v}" is registered nowhere, but native\'s own data uses it so (tolerated by the game)')
                else:
                    check(ATTR[k], v, rel(p), f'{k}:')
                checked_xml += 1
            elif k == 'Brush' and v and not v.startswith('!') and '/GUI/Prefabs/' in p.replace('\\', '/'):   # ("!X": a template parameter)
                check('Brush', v, rel(p), 'Brush')
                checked_xml += 1

# ---------------------------------------------------------------- 3. what the code names
KINDS = {'ItemObject': 'Item', 'CharacterObject': 'NPCCharacter', 'Monster': 'Monster', 'CultureObject': 'Culture',
         'ItemCategory': 'ItemCategory', 'ItemModifierGroup': 'ItemModifierGroup', 'SkeletonScale': 'SkeletonScale',
         'BasicCultureObject': 'Culture', 'BasicCharacterObject': 'NPCCharacter', 'ShipHull': 'ShipHull'}
PATTERNS = [
    (re.compile(r'GetObject<([A-Za-z]+)>\(\s*"([^"]+)"\s*\)'), None),
    (re.compile(r'ActionIndexCache\.Create\(\s*"([^"]+)"\s*\)'), 'action'),
    (re.compile(r'GetActionSet\(\s*"([^"]+)"\s*\)'), 'action_set'),
    (re.compile(r'GameEntity\.Instantiate\(\s*[^,()]+,\s*"([^"]+)"\s*[,)]'), 'prefab'),
    (re.compile(r'(?:GetEventIdFromString|CreateEventFromString|PlaySound2D|MakeSound)\(\s*"([^"]+)"\s*[,)]'), 'sound'),
    (re.compile(r'GameTexts\.FindText\(\s*"([^"]+)"\s*[,)]'), 'string'),
    (re.compile(r'\bItem\s*=\s*"([a-z_0-9]+)"'), 'Item'),   # the quest-line tables (Alive/QuestLineRegions)
]
SUFFIX = re.compile(r'GetMonsterWithSuffix\([^,]+,\s*"([^"]+)"\s*\)')
DYNAMIC = re.compile(r'GetObject<(ItemObject|CharacterObject|Monster|CultureObject|ItemCategory)>\(\s*[A-Za-z_(]')
checked_code = 0
dynamic = 0
unknown_kinds = {}
for p in glob.glob(os.path.join(MOD, 'src', '**', '*.cs'), recursive=True):
    with open(p, encoding='utf-8', errors='replace') as f:
        lines = f.read().split('\n')
    for n, line in enumerate(lines, 1):
        code = line.split('//')[0] if '"' not in line.split('//')[0][-1:] else line
        where = f'{rel(p)}:{n}'
        for rx, kind in PATTERNS:
            for m in rx.finditer(code):
                if kind is None:
                    t, value = m.group(1), m.group(2)
                    if t not in KINDS:
                        unknown_kinds.setdefault(t, []).append(f'{where} "{value}"')
                        continue
                    check(KINDS[t], value, where, f'GetObject<{t}>', fallback='??' in code[:m.start()])
                else:
                    value = m.group(1)
                    if kind == 'sound' and not value.startswith('event:/'):
                        continue
                    check(kind, value, where, probe='IsValid' in code)
                checked_code += 1
        for m in SUFFIX.finditer(code):
            check('Monster', 'human' + m.group(1), where, 'GetMonsterWithSuffix (human)')
            checked_code += 1
        dynamic += len(DYNAMIC.findall(code))

# ---------------------------------------------------------------- 3a. id tables: native ids named in rule files' tables
# Rule files keep their native ids in tables, not in the calls above (R-136 Logic/SiegeWorksPlan.cs: the engine yard's
# pieces, the work spots and their loops, the foley events, the engine types). Each table form is checked by kind; the
# camp's Queue(camp, list, "prefab", ...) calls (SiegeCampVisible) too.
ID_TABLE_FILES = ['src/Gameplay/Logic/SiegeWorksPlan.cs', 'src/Gameplay/Sieges/SiegeCampVisible.cs']
ID_TABLE_PATTERNS = [
    (re.compile(r'\bP\(\s*"([a-z0-9_]+)"'), 'prefab'),
    (re.compile(r'\bPrefab\s*=\s*"([a-z0-9_]+)"'), 'prefab'),
    (re.compile(r'\b(?:Scaffold|Pb[A-Za-z]+)\s*=\s*"([a-z0-9_]+)"'), 'prefab'),   # const string Scaffold; PbTowerFrame, PbKit, PbPavise
    (re.compile(r'\breturn\s+"([a-z0-9_]+)"\s*;'), 'prefab'),
    (re.compile(r'\bLoop\s*=\s*"([a-z0-9_]+)"'), 'action'),
    (re.compile(r'"(event:/[^"]+)"'), 'sound'),
    (re.compile(r'\bcase\s+"([a-z0-9_]+)"\s*:'), 'SiegeEngineType'),
    (re.compile(r'\bQueue\(\s*camp\s*,\s*[^,]+,\s*"([a-z0-9_]+)"(?!\s*\+)'), 'prefab'),   # not a name's stem ("bed_ground_" + ...)
]
ARRAY_OF_PREFABS = re.compile(r'string\[\]\s+(?:Palisade|kinds|goods|PbGabions)\s*=\s*\{([^}]*)\}')
checked_tables = 0
for relp in ID_TABLE_FILES:
    p = os.path.join(MOD, *relp.split('/'))
    if not os.path.exists(p):
        problems.append(f'{relp}: the id-table file is gone (tools/check_data.py ID_TABLE_FILES)')
        continue
    with open(p, encoding='utf-8', errors='replace') as f:
        lines = f.read().split('\n')
    for n, line in enumerate(lines, 1):
        code = line.split('//')[0]
        where = f'{rel(p)}:{n}'
        for rx, kind in ID_TABLE_PATTERNS:
            for m in rx.finditer(code):
                check(kind, m.group(1), where, 'id table')
                checked_tables += 1
        for m in ARRAY_OF_PREFABS.finditer(code):
            for v in re.findall(r'"([a-z0-9_]+)"', m.group(1)):
                check('prefab', v, where, 'id table (prefab array)')
                checked_tables += 1
notes.append(f'{checked_tables} ids named in rule tables checked ({", ".join(os.path.basename(x) for x in ID_TABLE_FILES)})')

# ---------------------------------------------------------------- 3b. animals die to a sane number of arrows
# Every Type="Animal" item in our module and in the companion (companion/CalradiaWorldEngineAnimals): health = its
# monster's hit_points (through base_monster, native monsters included) + the Horse component's extra_health, inside its
# kind's bounds. A hunting-bow arrow hits for 33-55 (run 20261125_014037), so "a boar drops to 2-3 good arrows, a wolf to
# 1-2" (relay, 2026-11-25). Escaped once: Artem's boar, wolf and bear shipped at 500 (things_hunt FAIL, vc6 night run).
# Wolf at most 45: native's missile model hits a non-human body x0.8, ~23-26 from the hunting bow (vc7 run
# 20261125_094441, a wolf 60 -> 34 -> 9), and two good body hits must kill a wolf (relay, 2026-11-25): every wolf is 40.
# Boar at most 110 (native hog 100).
ANIMAL_HP = {'deer': (20, 80), 'boar': (60, 110), 'wolf': (30, 45), 'bear': (120, 300), 'hare': (5, 30)}
ANIMAL_HP_ANY = (5, 300)
COMPANION = os.path.join(ROOT, 'companion', 'CalradiaWorldEngineAnimals')
monster_attrs = {}
for base in [os.path.join(GAME_MODULES, m) for m in NATIVE_MODULES] + [MOD, COMPANION]:
    for p in glob.glob(os.path.join(base, 'ModuleData', '**', '*.xml'), recursive=True):
        try:
            with open(p, 'rb') as fh:
                data = fh.read()
            if b'<Monster' not in data:
                continue
            for mo in ET.fromstring(data).iter('Monster'):
                if mo.attrib.get('id'):
                    monster_attrs[mo.attrib['id']] = mo.attrib
        except (ET.ParseError, OSError):
            continue


def monster_attr(mid, key, depth=0):
    """A monster's attribute through its base_monster chain (Monster.Deserialize copies the base's values first)."""
    a = monster_attrs.get(mid)
    if a is None or depth > 8:
        return None
    if a.get(key):
        return float(a[key])
    return monster_attr(a.get('base_monster', ''), key, depth + 1) if a.get('base_monster') else None


def monster_hp(mid):
    v = monster_attr(mid, 'hit_points')
    return None if v is None else int(v)


# The chest point (standing_chest_height): unset with no base_monster it stays 0, on the ground, and whatever aims at the
# chest shoots at the feet (Artem's deer, vc6: 0 hits in 30 arrows). Natives: hog 0.65, sheep 0.46, horse 1.30, cow 1.34.
ANIMAL_CHEST = (0.3, 1.5)


animal_rows = []
for base in (MOD, COMPANION):
    for p in sorted(glob.glob(os.path.join(base, 'ModuleData', '*.xml'))):
        try:
            r = parse(p)
        except (ET.ParseError, OSError):
            continue
        for it in r.iter('Item'):
            if it.attrib.get('Type') != 'Animal':
                continue
            iid = it.attrib.get('id', '?')
            for h in it.iter('Horse'):
                mid = h.attrib.get('monster', '').split('.', 1)[-1]
                hp = monster_hp(mid)
                if hp is None:
                    problems.append(f'{rel(p)}: animal {iid}: monster "{mid}" has no hit_points (nor its base_monster)')
                    continue
                total = hp + int(float(h.attrib.get('extra_health', '0')))
                kind = next((k for k in ANIMAL_HP if iid.endswith('_' + k) or iid == k), None)
                lo, hi = ANIMAL_HP.get(kind, ANIMAL_HP_ANY)
                chest = monster_attr(mid, 'standing_chest_height') or 0.0
                animal_rows.append(f'{iid} {total} (chest {chest:.2f} m)')
                if not ANIMAL_CHEST[0] <= chest <= ANIMAL_CHEST[1]:
                    problems.append(f'{rel(p)}: animal {iid}: monster "{mid}" standing_chest_height {chest:.2f} m (nor its '
                                    f'base_monster) is outside {ANIMAL_CHEST[0]}-{ANIMAL_CHEST[1]} m: shots aimed at its chest go astray')
                if not lo <= total <= hi:
                    problems.append(f'{rel(p)}: animal {iid} has {total} health ({mid} {hp} + extra_health), outside '
                                    f'{lo}-{hi} for {kind or "an animal"}: {-(-total // 25)} hunting-bow body hits at ~25 each '
                                    '(native x0.8 for an animal body, vc7 run 20261125_094441)')
if animal_rows:
    notes.append('animal health (monster + extra_health): ' + ', '.join(animal_rows))


# ---------------------------------------------------------------- 4. SubModule.xml
sub = ours.get(os.path.join(MOD, 'SubModule.xml'))
if sub is not None:
    for dm in sub.iter('DependedModule'):
        mid = dm.attrib.get('Id')
        if mid not in installed_ids:
            problems.append(f'CalradiaWorldEngine/SubModule.xml: depended module "{mid}" is not installed under that id')
    for xn in sub.iter('XmlName'):
        path = xn.attrib.get('path')
        if not os.path.exists(os.path.join(MOD, 'ModuleData', path + '.xml')):
            problems.append(f'CalradiaWorldEngine/SubModule.xml: XmlNode {xn.attrib.get("id")} path "{path}": no ModuleData/{path}.xml')

# ---------------------------------------------------------------- 5. our scene prefabs reach the game and the package
# CalradiaWorldEngine/Prefabs/*.xml (cwe_water, cwe_rocks_prefabs, cwe_vines: D063) is copied into the module by the
# project's build and zipped by tools/package/stage_alpha.py as a build-deployed name. A world piece that names a prefab
# the module lacks loads without it, silently: so both copies are checked here, offline, and our names may not shadow
# a native prefab.
prefab_files = sorted(glob.glob(os.path.join(MOD, 'Prefabs', '*.xml')))
if prefab_files:
    proj = open(os.path.join(MOD, 'CalradiaWorldEngine.csproj'), encoding='utf-8').read()
    if not re.search(r'<ModulePrefabs\s+Include="Prefabs\\\*\.xml"\s*/>', proj) or \
            not re.search(r'<Copy\s+SourceFiles="@\(ModulePrefabs\)"\s+DestinationFolder="\$\(ModuleDir\)\\Prefabs"\s*/>', proj):
        problems.append('CalradiaWorldEngine/CalradiaWorldEngine.csproj: no ModulePrefabs copy of Prefabs\\*.xml into the '
                        f'module, so {len(prefab_files)} prefab file(s) never reach the game')
    sys.path.insert(0, os.path.join(ROOT, 'tools', 'package'))
    try:
        import stage_alpha
        deployed = {n.lower() for n in stage_alpha.deployed_names(ROOT)}
        for p in prefab_files:
            name = 'prefabs/' + os.path.basename(p).lower()
            if name not in deployed:
                problems.append(f'{rel(p)}: not in tools/package/stage_alpha.py deployed_names, so the package would ship without it')
    except Exception as e:   # noqa: BLE001 -- the package script must stay importable
        problems.append(f'tools/package/stage_alpha.py: deployed_names could not be read ({type(e).__name__}: {e})')
    ours_norm = {os.path.normcase(os.path.normpath(k)): v for k, v in ours.items()}
    for p in prefab_files:
        root = ours_norm.get(os.path.normcase(os.path.normpath(p)))
        if root is None:
            problems.append(f'{rel(p)}: not parsed with the module\'s XML')
        for ge in (root if root is not None else []):
            n = ge.attrib.get('name', '') if ge.tag == 'game_entity' else ''
            if n in native_prefabs:
                problems.append(f'{rel(p)}: prefab "{n}" has a native prefab\'s name (ours must be cwe_*)')
    notes.append(f'{len(prefab_files)} prefab file(s) copied by the build and named in the package: ' +
                 ', '.join(os.path.basename(p) for p in prefab_files))

# VineLook's baked pass (D063) finds the valley's vine bays under the one scene entity the land-growth builder writes them
# under; vc7 (2026-11-25) showed a piece-copy hook alone never sees baked bays. If the builder renames that root, the switch
# goes quiet again: so the two names are checked against each other when the builder is in the tree.
vine_rules = os.path.join(MOD, 'src', 'Gameplay', 'World', 'VineLookRules.cs')
lg_builder = os.path.join(ROOT, 'tools', 'world', 'land_growth_build.py')
if os.path.exists(vine_rules):
    m_root = re.search(r'BakedRoot\s*=\s*"([^"]+)"', open(vine_rules, encoding='utf-8').read())
    if not m_root:
        problems.append(f'{rel(vine_rules)}: no BakedRoot constant')
    elif os.path.exists(lg_builder):
        if f'name="{m_root.group(1)}"' not in open(lg_builder, encoding='utf-8').read():
            problems.append(f'{rel(lg_builder)}: writes no <game_entity name="{m_root.group(1)}">, the root VineLook\'s baked pass '
                            'looks for (VineLookRules.BakedRoot): the vine bays would keep their shine')
        else:
            notes.append(f'vine look: the land-growth builder writes {m_root.group(1)}, the root VineLook walks')

for t, sites in sorted(unknown_kinds.items()):
    notes.append(f'GetObject<{t}> ids not indexed (check by hand): ' + '; '.join(sites))

print(f'{len(ours)} XML files parsed ({len(shipped) - len(ours)} not well-formed); index: ' +
      ', '.join(f'{k} {len(defs.get(k, ()))}' for k in ['Item', 'Monster', 'Culture', 'NPCCharacter', 'action', 'action_set', 'prefab', 'sound', 'string', 'Brush']) +
      (f' ({bad_native} native files unreadable)' if bad_native else ''))
print(f'{checked_xml} references in our XML and {checked_code} literal ids in the code checked; {dynamic} non-literal GetObject lookups not checked')
for n in notes:
    print('note: ' + n)
for p in problems:
    print('MISSING ' + p)
print(f'{len(problems)} problems')
sys.exit(1 if problems else 0)
