"""R-139 offline check for the companion module CalradiaWorldEnginePB (no game):

    python -I tools/assets/pb/check_pb_module.py

Fails (exit 1) when:
- an XML file in the companion does not parse;
- a prefab name is defined twice, or shadows a native one or one in our modules (it would replace it);
- a SubModule XmlNode or a project.mbproj file line is on that the switch list below does not name (PB data reaching
  the game without its owner's switch);
- a staged pack (pb_binaries.tsv) holds an asset with a native asset's name and kind.
When an owner turns a PB data file on, they add it to ALLOWED_ON with the switch that guards it.
"""
import csv
import json
import os
import re
import sys
import xml.etree.ElementTree as ET

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pb_common as C  # noqa: E402

MOD = os.path.join(C.REPO, 'companion', 'CalradiaWorldEnginePB')
ALLOWED_ON = {   # each on line in SubModule.xml / project.mbproj, and the switch whose code is the only thing that uses it
    'ModuleData/Items/pb_r141_guns.xml': 'pb_gun_company, pb_late_era (R-141)',
    'ModuleData/pb_r141_troops.xml': 'pb_gun_company, pb_late_era (R-141)',
    'ModuleData/pb_r141_gun_action_types.xml': 'pb_gun_company, pb_late_era (R-141)',
    'ModuleData/pb_r141_gun_action_sets.xml': 'pb_gun_company, pb_late_era (R-141)',
    'ModuleData/pb_r141_gun_usage_sets.xml': 'pb_gun_company, pb_late_era (R-141)',
    'ModuleData/pb_sounds.xml': 'pb_gun_company, pb_late_era, pb_bombard (R-141; new pb names only)',
    'ModuleData/pb_r141_music_sounds.xml': 'pb_music (R-141)',
    'Music/soundtrack.xml': 'pb_music (R-141; PbMusic drops these themes at load when it is 0)',
    # R-144: new act_cwe_pb_ names only, for PB's clips in animations_2.tpac (tools/anim/town_idles/gen_pb_idles.py)
    'ModuleData/cwe_pb_idle_types.xml': 'town_idles_pb',
    'ModuleData/cwe_pb_idle_sets.xml': 'town_idles_pb',
}


def main():
    bad = []
    ix = C.native_index()
    names = {}
    for dp, dn, fn in os.walk(MOD):
        for f in fn:
            if f.endswith(('.xml', '.mbproj')):
                p = os.path.join(dp, f)
                try:
                    root = ET.parse(p).getroot()
                except ET.ParseError as e:
                    bad.append('does not parse: %s (%s)' % (os.path.relpath(p, MOD), e))
                    continue
                if os.path.basename(dp) == 'Prefabs':
                    for e in root.findall('game_entity'):
                        n = e.get('name')
                        if n in names:
                            bad.append('prefab %s defined twice (%s, %s)' % (n, names[n], f))
                        names[n] = f
                        if n in ix.get('prefab', {}):
                            bad.append('prefab %s (%s) shadows %s\'s' % (n, f, ix['prefab'][n]))
    with open(os.path.join(MOD, 'SubModule.xml'), encoding='utf-8') as fh:
        sub = re.sub(r'<!--.*?-->', '', fh.read(), flags=re.S)
    for path in re.findall(r'<XmlName\s+id="[^"]+"\s+path="([^"]+)"', sub):
        if 'ModuleData/%s.xml' % path not in ALLOWED_ON:
            bad.append('SubModule.xml loads %s with no switch named in ALLOWED_ON' % path)
    with open(os.path.join(MOD, 'ModuleData', 'project.mbproj'), encoding='utf-8') as fh:
        mb = re.sub(r'<!--.*?-->', '', fh.read(), flags=re.S)
    for name in re.findall(r'<file\s[^>]*name="([^"]+)"', mb):
        if name not in ALLOWED_ON:
            bad.append('project.mbproj loads %s with no switch named in ALLOWED_ON' % name)
    with open(os.path.join(MOD, 'pb_binaries.tsv'), encoding='utf-8') as fh:
        for r in csv.DictReader(fh, delimiter='\t'):
            if r['staged_as'] != '-' and r['source'].endswith('.tpac'):
                for a in C.tpac_assets(os.path.join(C.PB, r['source']))[0]:
                    if a['name'] in ix.get('asset:' + a['kind'], {}):
                        bad.append('staged %s holds %s %s, a native name: it would replace native\'s' % (r['staged_as'], a['kind'], a['name']))
    bad += check_idle_sets()
    for b in bad:
        print('FAIL', b)
    print('%d prefabs, %d problems' % (len(names), len(bad)))
    return 1 if bad else 0


def check_idle_sets():
    """R-144: every action our cwe_pb_idle files add is a new act_cwe_pb_ name declared in the types file, and every clip it
    names is in a staged pack (a clip in an unstaged pack, such as animations.tpac, would leave the action empty)."""
    bad = []
    md = os.path.join(MOD, 'ModuleData')
    types = {e.get('name') for e in ET.parse(os.path.join(md, 'cwe_pb_idle_types.xml')).getroot().iter('action')}
    staged = b''
    with open(os.path.join(MOD, 'pb_binaries.tsv'), encoding='utf-8') as fh:
        for r in csv.DictReader(fh, delimiter='\t'):
            if r['staged_as'] != '-' and r['source'].endswith('.tpac'):
                with open(os.path.join(C.PB, r['source']), 'rb') as t:
                    staged += t.read()
    for e in ET.parse(os.path.join(md, 'cwe_pb_idle_sets.xml')).getroot().iter('action'):
        a, clip = e.get('type'), e.get('animation')
        if not a.startswith('act_cwe_pb_') or a not in types:
            bad.append('cwe_pb_idle_sets.xml: %s is not a declared act_cwe_pb_ name' % a)
        if clip.encode() not in staged:
            bad.append('cwe_pb_idle_sets.xml: clip %s (%s) is in no staged pack' % (clip, a))
    return bad


if __name__ == '__main__':
    sys.exit(main())
