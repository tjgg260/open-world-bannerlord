"""The town idles' fixture (town_idles, R-94; TOWN_IDLES.md): for each town action set, the clip each idle action resolves to,
walking base_set, with native's action_sets.xml and our module's merged into it (ours adds to as_human_warrior, as the engine
merges a module's set of the same id). xUnit's TownIdleRulesTests reads the table: every action the rules can play must have a
clip in the sets of the people it is played on, and every clip must be one native already plays (no new clip).

    python -I tools/anim/town_idles/native_actions.py [<game>/Modules/Native/ModuleData/action_sets.xml]
"""
import os
import re
import sys
import xml.etree.ElementTree as ET

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, '..', '..', '..'))
NATIVE = (sys.argv[1] if len(sys.argv) > 1 else
          r'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\Modules\Native\ModuleData\action_sets.xml')
OURS = os.path.join(REPO, 'CalradiaWorldEngine', 'ModuleData', 'action_sets.xml')
OUT = os.path.join(HERE, 'native_town_actions.tsv')

# The sets of the people the idles are played on (TownIdleRules.RoleOf), men's and women's.
SETS = [
    'as_human_villager', 'as_human_female_villager', 'as_human_villager_2', 'as_human_villager_3', 'as_human_female_villager_2',
    'as_human_villager_with_backpack', 'as_human_guard', 'as_human_female_guard', 'as_human_unarmed_guard',
    'as_human_gangleader_bodyguard', 'as_human_beggar', 'as_human_female_beggar', 'as_human_villager_in_tavern',
    'as_human_female_villager_in_tavern', 'as_human_warrior_in_tavern', 'as_human_villager_in_aserai_tavern', 'as_human_warrior',
]
WANT = re.compile(r'^act_(stand_\d+|cwe_\w+|talk_to_\d|gossip(_2)?|listen_1|sit_down_on_floor_\d|sit_idle_on_floor_\d|'
                  r'stand_up_floor_\d|taunt_15|cheering_high_0\d|main_story_become_king_female_crowd_\d)$')


def load(path, sets):
    for s in ET.parse(path).getroot().iter('action_set'):
        d = sets.setdefault(s.get('id'), {'base': None, 'acts': {}})
        d['base'] = s.get('base_set') or d['base']
        for a in s.iter('action'):
            if a.get('type') and a.get('animation'):
                d['acts'].setdefault(a.get('type'), a.get('animation'))   # (the first entry of an alternative group)


def main():
    native = {}
    load(NATIVE, native)
    native_clips = {c for d in native.values() for c in d['acts'].values()}
    merged = {k: {'base': v['base'], 'acts': dict(v['acts'])} for k, v in native.items()}
    ours = {}
    load(OURS, ours)
    for sid, d in ours.items():
        m = merged.setdefault(sid, {'base': d['base'], 'acts': {}})
        for act, clip in d['acts'].items():
            m['acts'].setdefault(act, clip)

    def resolve(sid, act, n=0):
        d = merged.get(sid)
        if not d or n > 16:
            return None
        return d['acts'].get(act) or (resolve(d['base'], act, n + 1) if d['base'] else None)

    acts = sorted({a for d in merged.values() for a in d['acts'] if WANT.match(a)})
    rows = []
    for sid in SETS:
        if sid not in merged:
            sys.exit(f'no set {sid} in {NATIVE}')
        for act in acts:
            clip = resolve(sid, act)
            if clip:
                rows.append((sid, act, clip, 'native' if clip in native_clips else 'new'))
    with open(OUT, 'w', encoding='utf-8', newline='\n') as w:
        w.write('# set\taction\tclip\tclip_source (native: a clip native action_sets.xml already plays)\n')
        for r in rows:
            w.write('\t'.join(r) + '\n')
    print(f'{len(rows)} rows, {len(SETS)} sets, {len(acts)} actions -> {OUT}; clips not native: {sum(r[3] != "native" for r in rows)}')


if __name__ == '__main__':
    main()
