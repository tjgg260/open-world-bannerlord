"""R-139: make the companion module CalradiaWorldEnginePB from Persistent Bannerlord 1.8.0 (used with the PB team's
permission, 2026-11-29: "yes please take as much as you want"; the user: "Take everything").

    python -I tools/assets/pb/pb_catalogue.py      (first: writes pb_catalogue.json)
    python -I tools/assets/pb/pb_module.py

Writes companion/CalradiaWorldEnginePB (text only: prefabs, data, README, the binaries list). The packs, sounds and
music stay in the durable copy (CWE_PB_SRC, with its SHA-256 manifest) and stage_pb.ps1 copies them beside the text.

Every piece is inert ("at 0"):
- Prefabs load with the module but nothing spawns them: an owner spawns a pb_ prefab by rule, behind its own switch.
- No SubModule XmlNode and no project.mbproj file entry is on, so no PB item, crafting piece, action, sound, monster or
  set reaches the game. An owner turns one on by adding its line (README).
- Prefabs whose names native uses are renamed (pb_ / pb_x_), so nothing replaces native's; PB code components
  (PBCannon, PBRepairableComponent ...) are stripped, since their DLL is never loaded; R-136's five are left out.
- Packs that would replace a native asset, and PB's multiplayer UI packs, are not staged.
"""
import json
import os
import re
import shutil
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pb_common as C  # noqa: E402

OUT = os.path.join(C.REPO, 'companion', 'CalradiaWorldEnginePB')
MOD_ID = 'CalradiaWorldEnginePB'
# PB ModuleData files we carry (not the multiplayer-only ones: heroes, classes, spawn kits, strings, class prices)
DATA = ['pb_action_sets.xml', 'pb_action_types.xml', 'pb_crafting_pieces.xml', 'pb_crafting_template.xml',
        'pb_item_holsters.xml', 'pb_item_usage_sets.xml', 'pb_item_usages.xml', 'pb_monster_usage_sets.xml', 'pb_monsters.xml',
        'pb_movement_sets.xml', 'pb_sounds.xml', 'pb_weapon_descriptions.xml', 'Items', 'Animals', 'Animations', 'Crafting',
        'Markets', 'Serfing']
MBPROJ_CANDIDATES = [  # (file, engine type, why it is off)
    ('pb_action_types.xml', 'action_type', 'new pb_act_ names only: safe to turn on with the sets that use them'),
    ('pb_monsters.xml', 'monster', 'new pb_ monsters only'),
    ('pb_item_holsters.xml', 'item_holster', 'new pb_ holsters only'),
    ('pb_item_usage_sets.xml', 'item_usage_set', 'four of its sets have native ids: native handling would change'),
    ('pb_sounds.xml', 'module_sound', 'new pb sound names; paths need stage_pb.ps1 -Sounds'),
    ('pb_action_sets.xml', 'action_set', 'adds actions to native sets (as_human_warrior ...): changes native'),
    ('pb_movement_sets.xml', 'movement_set', 'all 100 sets have native ids: replaces native movement'),
]
XML_CANDIDATES = [('CraftingPieces', 'pb_crafting_pieces'), ('CraftingTemplates', 'pb_crafting_template'),
                  ('WeaponDescriptions', 'pb_weapon_descriptions')] + \
                 [('Items', 'Items/' + f[:-4]) for f in sorted(os.listdir(os.path.join(C.PB, 'ModuleData', 'Items')))] + \
                 [('Items', 'Animals/pb_animals'), ('Items', 'Animals/pb_mounts')]


def tpac_plan(cat):
    """(source rel path, staged name or None, why) for every PB pack."""
    ex = cat['extra']
    plan = []
    for stem, v in sorted(ex['tpacs'].items()):
        if stem in ('gauntlet_ui_sandbox', 'pb_identity', 'pb_mapbackground_1', 'pb_mapicons'):
            why = 'not staged: PB multiplayer UI art' + (' that replaces native UI sheets' if v['clashes'] else '')
            plan.append(('AssetPackages/%s.tpac' % stem, None, why))
        elif stem in ex['native_replacing_tpacs']:
            plan.append(('AssetPackages/%s.tpac' % stem, None, 'not staged: replaces native ' + ', '.join(v['clashes'])))
        else:
            name = 'pb_' + re.sub(r'[^a-z0-9]+', '_', stem.lower()).strip('_')
            name = name if not name.startswith('pb_pb_') else name[3:]
            plan.append(('AssetPackages/%s.tpac' % stem, 'AssetPackages/%s.tpac' % name, 'staged'))
    return plan


def root_spans(text):
    """[(start, end, name)] of each depth-1 game_entity in a prefabs file."""
    spans, depth, start, name = [], 0, None, None
    for m in re.finditer(r'<(/?)game_entity\b([^>]*?)(/?)>', text):
        close, attrs, selfclose = m.group(1), m.group(2), m.group(3)
        if close:
            depth -= 1
            if depth == 0:
                spans.append((start, m.end(), name))
            continue
        if depth == 0:
            start = m.start()
            n = re.search(r'\sname="([^"]*)"', ' ' + attrs)
            name = n.group(1) if n else ''
            if selfclose:
                spans.append((start, m.end(), name))
                continue
        if not selfclose:
            depth += 1
    return spans


def make_prefabs(cat, stats):
    renames = cat['extra']['prefab_renames']
    native_scripts = set(C.native_index().get('script', {}))
    from pb_catalogue import TAKEN_BY_R136
    src = os.path.join(C.PB, 'Prefabs')
    dst = os.path.join(OUT, 'Prefabs')
    os.makedirs(dst, exist_ok=True)
    script_rx = re.compile(r'[ \t]*<script\s+name="([^"]+)"(?:\s*/>|>.*?</script>)[ \t]*\r?\n?', re.S)
    for f in sorted(os.listdir(src)):
        if not f.endswith('.xml'):
            continue
        with open(os.path.join(src, f), encoding='utf-8-sig') as fh:
            text = fh.read()
        spans = root_spans(text)
        parts, last = [], 0
        for s, e, name in spans:
            parts.append(text[last:s])
            body = text[s:e]
            last = e
            if name in TAKEN_BY_R136:
                stats['r136_left_out'] += 1
                parts.append('<!-- %s: taken by R-136 into CalradiaWorldEngine/Prefabs/pb_siege_works.xml -->' % name)
                continue
            key = f[:-4] + '|' + name
            if key in renames:
                body = body.replace('name="%s"' % name, 'name="%s"' % renames[key], 1)
                stats['renamed'] += 1

            def strip(m):
                if m.group(1) in native_scripts:
                    return m.group(0)
                stats['scripts_stripped'] += 1
                return ''
            body = script_rx.sub(strip, body)
            body = re.sub(r'<scripts>\s*</scripts>\s*', '', body)
            parts.append(body)
            stats['prefabs'] += 1
        parts.append(text[last:])
        out = ''.join(parts).replace('\r\n', '\n')
        head = '<!-- Persistent Bannerlord 1.8.0 (%s), used with permission; made by tools/assets/pb/pb_module.py (R-139). -->\n' % f
        with open(os.path.join(dst, f), 'w', encoding='utf-8', newline='\n') as fh:
            fh.write(head + out)


def copy_data(stats):
    md = os.path.join(C.PB, 'ModuleData')
    for d in DATA:
        s = os.path.join(md, d)
        t = os.path.join(OUT, 'ModuleData', d)
        files = [(os.path.join(s, f), os.path.join(t, f)) for f in sorted(os.listdir(s))] if os.path.isdir(s) else [(s, t)]
        for a, b in files:
            if not a.lower().endswith(('.xml', '.txt')):
                continue
            os.makedirs(os.path.dirname(b), exist_ok=True)
            with open(a, encoding='utf-8-sig', errors='strict') as fh:
                text = fh.read().replace('\r\n', '\n')
            with open(b, 'w', encoding='utf-8', newline='\n') as fh:
                fh.write(text)
            stats['data_files'] += 1
    a = os.path.join(C.PB, 'Atmospheres', 'pb_scene_atmosphere.xml')
    os.makedirs(os.path.join(OUT, 'Atmospheres'), exist_ok=True)
    with open(a, encoding='utf-8-sig') as fh:
        text = fh.read().replace('\r\n', '\n')
    with open(os.path.join(OUT, 'Atmospheres', 'pb_scene_atmosphere.xml'), 'w', encoding='utf-8', newline='\n') as fh:
        fh.write(text)


def write_module_files(cat, plan):
    gt = '<IncludedGameTypes><GameType value="Campaign"/><GameType value="CampaignStoryMode"/><GameType value="CustomGame"/></IncludedGameTypes>'
    off = '\n'.join('    <!-- off: <XmlNode><XmlName id="%s" path="%s"/>%s</XmlNode> -->' % (i, p, gt) for i, p in XML_CANDIDATES)
    sub = ('<?xml version="1.0" encoding="UTF-8"?>\n'
           '<!-- Generated by tools/assets/pb/pb_module.py from Persistent Bannerlord 1.8.0 (the PB team), used with permission. R-139. -->\n'
           '<Module>\n  <Name value="Calradia World Engine: Persistent Bannerlord pieces"/>\n  <Id value="%s"/>\n'
           '  <Version value="v1.8.0"/>\n  <SingleplayerModule value="true"/>\n  <MultiplayerModule value="false"/>\n'
           '  <DependedModules>\n    <DependedModule Id="Native"/>\n    <DependedModule Id="SandBoxCore"/>\n'
           '    <DependedModule Id="Sandbox"/>\n  </DependedModules>\n  <SubModules/>\n'
           '  <!-- Every PB data file is off. An owner turns one on by uncommenting its line, behind its own switch (README). -->\n'
           '  <Xmls>\n%s\n  </Xmls>\n</Module>\n') % (MOD_ID, off)
    with open(os.path.join(OUT, 'SubModule.xml'), 'w', encoding='utf-8', newline='\n') as f:
        f.write(sub)
    lines = '\n'.join('\t<!-- off (%s): <file id="soln_pb_%s" name="ModuleData/%s" type="%s" /> -->' % (why, t, f, t)
                      for f, t, why in MBPROJ_CANDIDATES)
    mb = ('<?xml version="1.0" encoding="utf-8"?>\n'
          '<base xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema" type="solution">\n'
          '\t<!-- R-139: the engine opens a module\'s engine-side files only when listed here. All PB files are off. -->\n'
          '%s\n</base>\n') % lines
    with open(os.path.join(OUT, 'ModuleData', 'project.mbproj'), 'w', encoding='utf-8', newline='\n') as f:
        f.write(mb)
    # the binaries the stage script copies from the durable copy: source path, staged path (or -), why
    man = {}
    with open(os.path.join(C.PB, 'manifest.tsv'), encoding='utf-8') as f:
        for line in f:
            p, n, h = line.rstrip('\n').split('\t')
            man[p] = (n, h)
    rows = []
    for s, t, why in plan:
        rows.append((s, t or '-', man[s][0], man[s][1], why))
    for p in sorted(man):
        if p.startswith('ModuleSounds/'):
            rows.append((p, p, man[p][0], man[p][1], 'staged with -Sounds'))
        elif p.startswith('ModuleData/Music/') and not p.endswith('.md'):
            rows.append((p, 'Music/' + p[len('ModuleData/Music/'):], man[p][0], man[p][1], 'staged with -Music'))
    with open(os.path.join(OUT, 'pb_binaries.tsv'), 'w', encoding='utf-8', newline='\n') as f:
        f.write('source\tstaged_as\tbytes\tsha256\twhy\n')
        for r in rows:
            f.write('\t'.join(str(x) for x in r) + '\n')
    return rows


def main():
    with open(os.path.join(C.HERE, 'pb_catalogue.json'), encoding='utf-8') as f:
        cat = json.load(f)
    for d in ('Prefabs', 'ModuleData', 'Atmospheres'):
        p = os.path.join(OUT, d)
        if os.path.isdir(p):
            shutil.rmtree(p)
    stats = dict(prefabs=0, renamed=0, scripts_stripped=0, r136_left_out=0, data_files=0)
    make_prefabs(cat, stats)
    copy_data(stats)
    plan = tpac_plan(cat)
    rows = write_module_files(cat, plan)
    staged = [r for r in rows if r[1] != '-' and r[0].startswith('AssetPackages/')]
    print(stats)
    print('packs staged %d (%.1f MB), not staged %d (%.1f MB)' % (
        len(staged), sum(int(r[2]) for r in staged) / 2 ** 20,
        sum(1 for r in rows if r[1] == '-'), sum(int(r[2]) for r in rows if r[1] == '-') / 2 ** 20))


if __name__ == '__main__':
    main()
