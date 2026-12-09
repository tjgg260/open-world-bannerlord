"""Writes CalradiaWorldEngine/AnimData/ModuleData/action_types.xml and action_sets.xml from the clip list below.

    python make_action_xml.py [<native ModuleData dir>]

Every action code our sets touch is checked against native's action_types.xml (when its folder is given), so a typo
can't name an action the game doesn't have.

The sets (CombatAnims.cs picks one for a man by priority: a limp, then the sprint or a lean, then our movement, then
his own):
  * as_human_warrior / as_human_female_warrior: each of our actions -> its clip (played from code by name);
  * *_cwe_limp / _limp_right: forward walks -> the limp cycle on that leg, forward runs -> the hobbling run;
  * *_cwe_limp_severe / _limp_severe_right: forward walks and runs -> the severe limp (he can't run);
  * *_cwe_move: forward runs -> the jog (the clip whose arms match what the man holds), runs to the side -> the running
    strafes (unarmed only), turns on the spot -> the turn (unarmed only);
  * *_cwe_sprint: as *_cwe_move, with the forward runs -> the sprint;
  * *_cwe_lean_left / _lean_right and *_cwe_sprint_lean_left / _right: as *_cwe_move / *_cwe_sprint, with the forward
    runs leaning into a turn (code switches them in while a man turns hard at a run).
Each derived set names native's base set directly (base_set), as native's own derived sets do (one level).
"""
import os, re, sys

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', 'CalradiaWorldEngine', 'AnimData', 'ModuleData')

ARMS = ('onehand', 'shield', 'twohand', 'ranged')

# Our actions (each a clip of the same name without the act_ prefix).
OURS = ['shield_punch', 'dodge_sidestep_right', 'dodge_sidestep_left',
        'limp_walk_forward', 'limp_walk_forward_right', 'limp_walk_severe', 'limp_walk_severe_right', 'limp_run', 'limp_run_right',
        'jog_forward', 'sprint_forward', 'strafe_run_right', 'strafe_run_left', 'run_start', 'run_stop',
        'turn_in_place_left', 'turn_in_place_right',
        'walk_to_jog', 'jog_to_walk', 'jog_to_sprint', 'sprint_to_jog', 'sprint_stop']
OURS += [f'{g}_forward_{h}' for g in ('jog', 'sprint') for h in ARMS]
OURS += [f'{g}_lean_{d}' + (f'_{h}' if h else '') for g in ('jog', 'sprint') for d in ('left', 'right') for h in ('',) + ARMS]

# Native's run sets by what the man holds (the movement_sets.xml suffixes), and which of our arm variants fits.
HOLDS = {
    'unarmed': None, '1h': 'onehand', 'dagger': 'onehand', 'torch': 'onehand', 'thrown': 'onehand', 'heavy_thrown': 'onehand',
    '1h_with_shield': 'shield', '1h_with_h_shld': 'shield', 'polearm_with_shield': 'shield', 'polearm_with_h_shld': 'shield',
    '2h': 'twohand', '2h_axe': 'twohand', 'polearm': 'twohand',
    'bow': 'ranged', 'crossbow': 'ranged',
}
NO_LEFT_STANCE = {'bow', 'crossbow', 'thrown', 'heavy_thrown'}

# The derived sets: name suffix -> (the key action CombatAnims checks for, the forward-walk clip, the forward-run clip
# base (arm variants added by what he holds) or a fixed clip, whether the unarmed strafes and turn come along).
LIMPS = {
    'limp': ('limp_walk_forward', 'cwe_limp_walk_forward', 'cwe_limp_run'),
    'limp_right': ('limp_walk_forward_right', 'cwe_limp_walk_forward_right', 'cwe_limp_run_right'),
    'limp_severe': ('limp_walk_severe', 'cwe_limp_walk_severe', 'cwe_limp_walk_severe'),
    'limp_severe_right': ('limp_walk_severe_right', 'cwe_limp_walk_severe_right', 'cwe_limp_walk_severe_right'),
}
RUNS = {
    'move': ('jog_forward', 'jog_forward'),
    'sprint': ('sprint_forward', 'sprint_forward'),
    'lean_left': ('jog_lean_left', 'jog_lean_left'),
    'lean_right': ('jog_lean_right', 'jog_lean_right'),
    'sprint_lean_left': ('sprint_lean_left', 'sprint_lean_left'),
    'sprint_lean_right': ('sprint_lean_right', 'sprint_lean_right'),
}


def variants(hold):
    return [hold] if hold in NO_LEFT_STANCE else [hold, hold + '_left_stance']


def held_clip(base, hold):
    arms = HOLDS[hold]
    return f'cwe_{base}' + (f'_{arms}' if arms else '')


def actions(pairs, indent='\t\t'):
    return '\n'.join(f'{indent}<action type="{a}" animation="{c}" />' for a, c in pairs)


def ours():
    return [(f'act_cwe_{n}', f'cwe_{n}') for n in OURS]


def limp_set(walk_clip, run_clip):
    out = []
    for h in HOLDS:
        for v in variants(h):
            out += [(f'act_walk_forward_{v}', walk_clip), (f'act_run_forward_{v}', run_clip)]
    return out


def run_set(base):
    out = []
    for h in HOLDS:
        for v in variants(h):
            out.append((f'act_run_forward_{v}', held_clip(base, h)))
    for v in variants('unarmed'):
        out += [(f'act_run_right_{v}', 'cwe_strafe_run_right'), (f'act_run_left_{v}', 'cwe_strafe_run_left'),
                (f'act_turn_{v}', 'cwe_turn_in_place_left')]
    return out


def write(native_dir=None):
    types = ['<?xml version="1.0" encoding="utf-8"?>',
             '<!-- Our actions (tools/anim/make_action_xml.py writes this file; Gameplay/Combat/CombatAnims.cs plays them).',
             '     Merged into native\'s action types by name. No action type (actt_*): they are played from code. -->',
             '<action_types>']
    types += [f'\t<action name="{a}" />' for a, _ in ours()]
    types.append('</action_types>')

    def set_block(sid, base, pairs, note=''):
        head = f'\t<action_set\n\t\tid="{sid}"\n\t\t' + (f'base_set="{base}">' if base else 'skeleton="human_skeleton"\n\t\tmovement_system="bipedal">')
        return (f'\t<!-- {note} -->\n' if note else '') + f'{head}\n{actions(pairs)}\n\t</action_set>'

    blocks = [
        set_block('as_human_warrior', None, ours()),
        set_block('as_human_female_warrior', 'as_human_warrior', ours(),
                  'as_human_female_warrior derives from as_human_warrior; listed as well in case a merge doesn\'t reach it'),
    ]
    notes = {
        'limp': 'A hurt man (CombatAnims.SetLimp): forward walks limp on the left leg, forward runs hobble.',
        'limp_severe': 'Badly hurt: walks and runs are the severe limp.',
        'move': 'Our movement (move_anims, CombatAnims.SetMove): the jog (arms by what he holds), running strafes and the turn on\n'
                '\t     the spot unarmed. The movement sets name these same codes, so they need no change.',
        'sprint': 'Sprinting (MovementFeel with move_anims, CombatAnims.SetSprint): as _cwe_move, the forward runs sprinting.',
        'lean_left': 'Leaning into a turn at a run (MovementFeel move_lean, CombatAnims.SetLean): as _cwe_move / _cwe_sprint.',
    }
    for sex, base in (('', 'as_human_warrior'), ('female_', 'as_human_female_warrior')):
        for suffix, (key, walk, run) in LIMPS.items():
            blocks.append(set_block(f'as_human_{sex}warrior_cwe_{suffix}', base, limp_set(walk, run) + [(f'act_cwe_{key}', f'cwe_{key}')],
                                    notes.get(suffix, '') if not sex else ''))
        for suffix, (key, run_base) in RUNS.items():
            blocks.append(set_block(f'as_human_{sex}warrior_cwe_{suffix}', base, run_set(run_base) + [(f'act_cwe_{key}', f'cwe_{key}')],
                                    notes.get(suffix, '') if not sex else ''))
    sets = ['<?xml version="1.0" encoding="utf-8"?>',
            '<!-- Our clips in native\'s human action sets (tools/anim/make_action_xml.py writes this file). A module\'s',
            '     ModuleData/action_sets.xml merges into native\'s by set id; the animation names are the clips the Modding Kit',
            '     editor imports from AssetSources/cwe_anims_combat/*.fbx (one take each, named after the file).',
            '',
            '     Kept out of ModuleData until that import is done: an action naming a clip the game doesn\'t have is not',
            '     something to find out about in a running game. tools/assets/EDITOR_IMPORT_GUIDE.md, "Animations". -->',
            '<action_sets>'] + blocks + ['</action_sets>']

    clips = set(f'cwe_{n}' for n in OURS)
    used_clips = set(c for b in blocks for c in re.findall(r'animation="(cwe_[a-z0-9_]+)"', b))
    if used_clips - clips:
        raise SystemExit('clips with no action of ours: ' + ', '.join(sorted(used_clips - clips)))
    if native_dir:
        known = set(re.findall(r'name="(act_[a-z0-9_]+)"', open(os.path.join(native_dir, 'action_types.xml'), encoding='utf-8-sig').read()))
        used = set(a for b in blocks for a in re.findall(r'type="(act_[a-z0-9_]+)"', b) if not a.startswith('act_cwe_'))
        missing = sorted(used - known)
        if missing:
            raise SystemExit('not native action codes: ' + ', '.join(missing))
        print(f'{len(used)} native action codes checked')
    os.makedirs(OUT, exist_ok=True)
    for name, lines in (('action_types.xml', types), ('action_sets.xml', sets)):
        with open(os.path.join(OUT, name), 'w', encoding='utf-8', newline='\n') as fh:
            fh.write('\n'.join(lines) + '\n')
    print(f'{len(OURS)} actions, {len(blocks)} set blocks; written to {os.path.normpath(OUT)}')


write(sys.argv[1] if len(sys.argv) > 1 else None)
