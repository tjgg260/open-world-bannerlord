"""The 360-degree strikes' anchor clips (COMBAT.md 9.4), keyframed by script on the game's own skeleton (Blender 4.4,
headless). Built on make_clips.py (claude/combat-anims, tools/anim): its skeleton, posing, FBX export and previews.

    blender -b --factory-startup -P make_swings.py -- <make_clips.py> <human_skeleton.fbx> <out_dir> [clip ...] [--no-render] [--horseback]

Native's own clips are the anchors at 0 / 90 / 180 / 270 degrees (a cut from the right, the overhead, a cut from the
left, the thrust). These are the four between them, one-handed, on foot, right hand:

    45  a descending cut from the upper right        135 a descending cut from the upper left (backhand)
    225 a rising cut from the lower left (backhand)  315 a rising cut from the lower right

each in three animations: ready (guard -> cocked, held), release (cocked -> through the target -> follow-through) and
blocked (stopped at the contact point -> back to guard). The quick_release and quick_blocked actions play the same
animations faster (the action set's speed), and each anchor's a / b copy (its blend partner, 9.4) is a second clip entry
on the same animation, so 12 animations make the 20 actions of the one-handed set.

The swing: the hand travels a half circle in the plane through the swing's start direction d = (cos a, sin a) on the
frontal plane and forward: P(psi) = C + r (cos psi d + sin psi fwd), psi from -25 (cocked, a little behind) through 90
(in front: contact) to 205 (the far side). The trunk turns into it and back, the legs stay planted in native's
one-handed stance (left foot forward). The arm is a two-bone IK to the hand target with the elbow out and down.

--horseback makes the mounted set (cwe_<stage>_swing_<anchor>_1h_horseback; the actions act_<stage>_swing_<anchor><a|b>_1h_horseback,
which CombatMechanics asks for on a horse). The rider sits: the pelvis still, the thighs forward and out round the
horse's barrel, the knees bent, the feet in the stirrups below and a little ahead. The arc is a little longer (0.58 m) and
its centre lower and further out on the sword side, so the cuts reach down to a man on foot. The trunk turns further (44
degrees against 32). Channel 1, where the swings play, carries the upper body; the seat matters only where the engine
lets the clip's legs through.

Not yet calibrated: the wrist. The weapon hangs from the hand bone; the blade's axis in the hand's frame is native's
(the sword's item frame), not readable without the editor, so the wrist is kept neutral (the hand follows the
forearm) and the blade is taken along the swing's radius for the checks. The editor import is where that is set right.

Checks per release (in swings.txt): the hand's distance from its IK target (reach), the tip's path length and peak speed
(blade 0.85 m), the contact frame -- the four anchors should agree with each other (damage reads the swing's speed).
"""
import sys, os, math

argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
CLIPS_PY = argv[0]
# make_clips.py reads its own arguments from sys.argv after '--' (skeleton, out dir, clip names): give it ours, minus
# our first (its own path), and keep it from running its main().
sys.argv = [sys.argv[0], '--'] + argv[1:]
src = open(CLIPS_PY, encoding='utf-8').read()
src = src[:src.rindex('\nmain()')]
g = {'__name__': 'make_clips', '__file__': CLIPS_PY}
exec(compile(src, CLIPS_PY, 'exec'), g)
globals().update({k: v for k, v in g.items() if not k.startswith('__')})
OUT = os.path.abspath(OUT)   # (a relative path renders to the drive's root: Blender's paths are relative to the .blend)

ANCHORS = (45, 135, 225, 315)
BLADE = 0.85
R_SWING = 0.50
# The weapon classes (COMBAT.md 9.4): one-handed as first made; two-handed with both hands on the grip (the left 13 cm
# below the right, towards the pommel), a wider arc, a longer blade; polearm swings ("staff", native's class name): the arc
# is the hands' midpoint's (they stay before the chest and the shaft pivots on them), the right hand 25 cm behind it on
# the shaft and the left 25 cm ahead, the head 2 m beyond the right hand. frames: ready, release, blocked;
# contact: the release's contact frame; turn: the trunk's turn into the swing (deg).
CLASSES = {
    '1h': dict(R=0.50, blade=0.85, frames=(12, 10, 15), contact=5, turn=32.0, grip=None, centre_x=0.5),
    '2h': dict(R=0.58, blade=1.10, frames=(14, 12, 16), contact=6, turn=40.0, grip=-0.13, centre_x=0.2),
    'staff': dict(R=0.26, blade=2.00, frames=(14, 12, 16), contact=6, turn=36.0, grip=0.50, centre_x=0.0),
}
# --horseback (the combat lane, 92bd428): the one-handed class mounted, its arc longer and its centre lower and out on the
# sword side (centre_dx, centre_dy), the trunk turning further; the names take the suffix.
MOUNTED = '--horseback' in argv
SUFFIX = '_horseback' if MOUNTED else ''
if MOUNTED:
    CLASSES = {'1h': dict(CLASSES['1h'], R=0.58, turn=44.0, centre_dx=0.06, centre_dy=-0.15)}
CLS_ONLY = set(a for a in ONLY if a in CLASSES)


def swing_plane(a_deg):
    a = math.radians(a_deg)
    return (RIGHT * math.cos(a) + UP * math.sin(a)).normalized()


def centre(rig, cls='1h'):
    """The swing's centre: before the right shoulder (between the shoulders for the two-handers), at chest height."""
    sh = rig.head[rig.B('bip01_r_upperarm_twist_')]
    c = CLASSES[cls]
    return Vector((sh.x * c['centre_x'] + c.get('centre_dx', 0.0), sh.y + c.get('centre_dy', -0.05), sh.z - 0.22))


def hand_on_arc(rig, a_deg, psi_deg, cls='1h'):
    d = swing_plane(a_deg)
    p = math.radians(psi_deg)
    return centre(rig, cls) + (d * math.cos(p) + FWD * math.sin(p)) * CLASSES[cls]['R']


def blade_dir(a_deg, psi_deg):
    d = swing_plane(a_deg)
    p = math.radians(psi_deg)
    return (d * math.cos(p) + FWD * math.sin(p)).normalized()


def guard_hand(rig, cls='1h'):
    sh = rig.head[rig.B('bip01_r_upperarm_twist_')]
    if cls == '2h':
        return Vector((sh.x * 0.25, sh.y - 0.30, sh.z - 0.40))
    if cls == 'staff':
        return Vector((sh.x * 0.6, sh.y - 0.45, sh.z - 0.20))
    return Vector((sh.x * 0.6, sh.y - 0.25, sh.z - 0.38))


def guard_dir(cls):
    """The weapon's direction on guard: a two-hander up and forward, a polearm forward and a little across."""
    if cls == 'staff':
        return (FWD * 0.9 + UP * 0.3 + RIGHT * -0.2).normalized()
    return (UP * 0.8 + FWD * 0.6).normalized()


def arm_ik(rig, shoulder, target, side='r'):
    """Upper-arm and forearm directions reaching the target, the elbow out and down."""
    n = rig.n
    up_len = (rig.head[n[f'bip01_{side}_foretwist_']] - rig.head[n[f'bip01_{side}_upperarm_twist_']]).length
    fo_len = (rig.head[n[f'bip01_{side}_hand']] - rig.head[n[f'bip01_{side}_foretwist_']]).length
    to = target - shoulder
    d = min(to.length, (up_len + fo_len) * 0.985)
    u = to.normalized()
    pole = (UP * -1.0 + RIGHT * (0.6 if side == 'r' else -0.6) + FWD * -0.2).normalized()
    v = (pole - u * pole.dot(u)).normalized()
    cos_al = max(-1.0, min(1.0, (up_len * up_len + d * d - fo_len * fo_len) / (2 * up_len * d)))
    elbow = shoulder + (u * cos_al + v * math.sqrt(1 - cos_al * cos_al)) * up_len
    return (elbow - shoulder).normalized(), (target - elbow).normalized()


def seat(pose, rig):
    """In the saddle: the pelvis at rest, the thighs forward and out round the barrel, the knees bent and out, the
    feet in the stirrups 0.60 m below the hips and a little ahead, toes out and up."""
    pel0 = rig.head[rig.n['bip01_pelvis']]
    pose.pelvis_pos = Vector((0.0, pel0.y, 0.0))
    pose.ankle = {'l': Vector((-0.24, pel0.y - 0.60, -0.06)), 'r': Vector((0.24, pel0.y - 0.60, -0.06))}
    pose.foot_rot = {'l': foot_q(pitch=12.0, yaw=15.0), 'r': foot_q(pitch=12.0, yaw=-15.0)}
    pose.knee_out = {'l': 0.45, 'r': 0.45}


def stance(pose, rig, f_weight=0.0):
    """Native's one-handed stance: the left foot ahead, the right back and turned out; weight moving forward with
    f_weight (0..1). Mounted: the seat."""
    if MOUNTED:
        seat(pose, rig)
        return
    n = rig.n
    pel0 = rig.head[n['bip01_pelvis']]
    pose.pelvis_pos = Vector((0.0, pel0.y - 0.06, -0.06 * f_weight))
    pose.ankle = {'l': ground_ankle(rig, 'l', -0.13, -0.22), 'r': ground_ankle(rig, 'r', 0.16, 0.20)}
    pose.foot_rot = {'l': foot_q(yaw=8.0), 'r': foot_q(yaw=35.0)}
    pose.knee_out = {'l': 0.15, 'r': 0.35}


def pose_at(rig, a_deg, hand_target, turn, lean, weight, cls='1h', bdir=None):
    pose = Pose()
    mid = None
    if cls == 'staff' and bdir is not None:
        mid, hand_target = hand_target, hand_target - bdir.normalized() * (CLASSES[cls]['grip'] / 2)
    stance(pose, rig, weight)
    spine(pose, rig, lean_fwd=lean, turn=turn)
    guard_arms(pose, rig)   # the left arm (shield or free hand) on guard; the right is set below
    # The shoulder where the turned spine puts it: solve once without the right arm's aim.
    _, _, heads = solve(rig, pose)
    shoulder = heads[rig.B('bip01_r_upperarm_twist_')]
    # Into reach: the arc is drawn for the blade, and where it passes beyond the arm (far across the body) the hand
    # stops at the arm's length on the line to it -- the shortfall is reported.
    n = rig.n
    reach = ((rig.head[n['bip01_r_foretwist_']] - rig.head[n['bip01_r_upperarm_twist_']]).length +
             (rig.head[n['bip01_r_hand']] - rig.head[n['bip01_r_foretwist_']]).length) * 0.97
    to = hand_target - shoulder
    pose._short = max(0.0, to.length - reach)
    if to.length > reach:
        hand_target = shoulder + to.normalized() * reach
    pose.arm_aim['r'] = arm_ik(rig, shoulder, hand_target)
    pose._target = hand_target
    pose._target_l, pose._short_l = None, 0.0
    grip = CLASSES[cls]['grip']
    if grip is not None and bdir is not None:
        # the left hand on the weapon: down the grip (two-hander) or up the shaft (polearm), into its reach
        sl = heads[rig.B('bip01_l_upperarm_twist_')]
        reach_l = ((rig.head[n['bip01_l_foretwist_']] - rig.head[n['bip01_l_upperarm_twist_']]).length +
                   (rig.head[n['bip01_l_hand']] - rig.head[n['bip01_l_foretwist_']]).length) * 0.97
        lt = (mid + bdir.normalized() * (grip / 2)) if mid is not None else (hand_target + bdir.normalized() * grip)
        tl = lt - sl
        pose._short_l = max(0.0, tl.length - reach_l)
        if tl.length > reach_l:
            lt = sl + tl.normalized() * reach_l
        pose.arm_aim['l'] = arm_ik(rig, sl, lt, side='l')
        pose._target_l = lt
    return pose


def trunk(a_deg, k, cls='1h'):
    """The trunk's turn and lean for a swing from a_deg at k (-1 cocked .. 0 contact .. 1 follow-through): it turns
    towards the side the cut comes from, then through; it leans back for a high start, forward for a low one."""
    c, s = math.cos(math.radians(a_deg)), math.sin(math.radians(a_deg))
    turn = CLASSES[cls]['turn'] * c * k   # + = shoulders to his left: cocked (k -1) towards the side the cut comes from, then through
    lean = 6.0 + (-6.0 * s if k < 0 else 10.0 * k)
    return turn, lean


def ready(rig, a_deg, cls='1h'):
    F = CLASSES[cls]['frames'][0]

    def spec(f):
        t = smooth(f / F)
        hand = guard_hand(rig, cls).lerp(hand_on_arc(rig, a_deg, -25.0, cls), t)
        bdir = guard_dir(cls).lerp(blade_dir(a_deg, -25.0), t)
        turn, lean = trunk(a_deg, -t, cls)
        return pose_at(rig, a_deg, hand, turn, lean, 0.0, cls, bdir)
    return F, spec


def release(rig, a_deg, cls='1h'):
    F = CLASSES[cls]['frames'][1]
    C = CLASSES[cls]['contact']   # contact at psi 90

    def psi(f):
        return seg(f, [(0, -25.0), (C, 90.0), (F, 205.0)])

    def spec(f):
        p = psi(f)
        k = (p - 90.0) / 115.0
        turn, lean = trunk(a_deg, k, cls)
        pose = pose_at(rig, a_deg, hand_on_arc(rig, a_deg, p, cls), turn, lean, smooth(f / F), cls, blade_dir(a_deg, p))
        pose._psi = p
        return pose
    return F, spec


def blocked(rig, a_deg, cls='1h'):
    F = CLASSES[cls]['frames'][2]

    def spec(f):
        t = smooth(f / F)
        bounce = math.sin(math.pi * min(1.0, f / 4.0)) * 0.08 * (1.0 - t)
        pp = 70.0 - 20.0 * min(1.0, f / 4.0)
        hand = hand_on_arc(rig, a_deg, pp, cls).lerp(guard_hand(rig, cls), t) + UP * bounce
        bdir = blade_dir(a_deg, pp).lerp(guard_dir(cls), t)
        turn, lean = trunk(a_deg, -0.2 * (1.0 - t), cls)
        return pose_at(rig, a_deg, hand, turn, lean, 1.0 - t, cls, bdir)
    return F, spec


SWINGS = {}
for cls in CLASSES:
    if CLS_ONLY and cls not in CLS_ONLY:
        continue
    for a in ANCHORS:
        SWINGS[f'cwe_ready_swing_{a:03d}_{cls}{SUFFIX}'] = (lambda a, c: lambda rig: ready(rig, a, c))(a, cls)
        SWINGS[f'cwe_release_swing_{a:03d}_{cls}{SUFFIX}'] = (lambda a, c: lambda rig: release(rig, a, c))(a, cls)
        SWINGS[f'cwe_blocked_swing_{a:03d}_{cls}{SUFFIX}'] = (lambda a, c: lambda rig: blocked(rig, a, c))(a, cls)
for name in SWINGS:
    VIEWS[name] = (2.6, -3.2, 1.0)   # front-right, a little above


def check_swing(rig, name, frames, spec):
    """Reach (the hand from its target, as Blender plays the keys back) and, for a release, the tip's path."""
    arm, scene = rig.arm, bpy.context.scene
    cls = name.split('_')[4]   # cwe_<stage>_swing_<anchor>_<cls>[_horseback]
    worst, tip_path, peak, prev_tip, contact, short = 0.0, 0.0, 0.0, None, None, 0.0
    worst_l, short_l = 0.0, 0.0
    for f in range(frames + 1):
        scene.frame_set(f)
        pose = spec(f)
        hand = arm.pose.bones[rig.B('bip01_r_hand')].head
        worst = max(worst, (hand - pose._target).length)
        short = max(short, pose._short)
        if getattr(pose, '_target_l', None) is not None:
            worst_l = max(worst_l, (arm.pose.bones[rig.B('bip01_l_hand')].head - pose._target_l).length)
            short_l = max(short_l, pose._short_l)
        if hasattr(pose, '_psi'):
            tip = hand + blade_dir(int(name.split('_')[3]), pose._psi) * CLASSES[cls]['blade']
            if prev_tip is not None:
                step = (tip - prev_tip).length
                tip_path += step
                peak = max(peak, step * FPS)
            prev_tip = tip
            if contact is None and pose._psi >= 90.0:
                contact = f
    scene.frame_set(0)
    s = f'hand within {worst * 100:.1f} cm of its target (the arc beyond the arm by up to {short * 100:.0f} cm)'
    if CLASSES[cls]['grip'] is not None:
        s += f'; left hand within {worst_l * 100:.1f} cm (beyond its reach by up to {short_l * 100:.0f} cm)'
    if prev_tip is not None:
        s += f'; tip path {tip_path:.2f} m, peak tip speed {peak:.1f} m/s, contact at frame {contact}'
    return s


def write_actions(path, cls='1h'):
    """The class's action_types and action-set entries for these animations (COMBAT.md 9.4): ready / release /
    quick_release / blocked / quick_blocked per anchor, in the a / b copies. usage_direction = the native direction the
    sector is declared as (CombatMechanics.CardinalOf)."""
    declared = {45: {'a': 'ud_attack_right', 'b': 'ud_attack_up'}, 135: {'a': 'ud_attack_up', 'b': 'ud_attack_left'},
                225: {'a': 'ud_attack_left', 'b': 'ud_attack_down'}, 315: {'a': 'ud_attack_down', 'b': 'ud_attack_right'}}
    stages = [('ready', 'actt_ready_melee', 'as_attack_ready', 'ready'), ('release', 'actt_release_melee', 'as_attack_release', 'release'),
              ('quick_release', 'actt_release_melee', 'as_attack_release', 'release'), ('blocked', 'actt_blocked_melee', None, 'blocked'),
              ('quick_blocked', 'actt_blocked_melee', None, 'blocked')]
    types, sets = [], []
    for a in ANCHORS:
        for half in 'ab':
            for stage, actt, astage, anim in stages:
                name = f'act_{stage}_swing_{a:03d}{half}_{cls}{SUFFIX}'
                types.append(f'\t<action\n\t\tname="{name}"\n\t\ttype="{actt}"\n\t\tusage_direction="{declared[a][half]}"' +
                             (f'\n\t\taction_stage="{astage}"' if astage else '') + ' />')
                sets.append(f'\t\t<action\n\t\t\ttype="{name}"\n\t\t\tanimation="cwe_{anim}_swing_{a:03d}{half}_{cls}{SUFFIX}" />')
    with open(path, 'w', encoding='utf-8') as fh:
        fh.write('<!-- action_types.xml entries -->\n<action_types>\n' + '\n'.join(types) + '\n</action_types>\n\n')
        fh.write('<!-- action_sets.xml: into as_human_warrior (the animation names are the editor\'s clip entries:\n'
                 f'     cwe_<stage>_swing_<anchor><a|b>_{cls}, two entries per animation, blending with the native anchor below / above) -->\n'
                 '<actions>\n' + '\n'.join(sets) + '\n</actions>\n')


def main_swings():
    os.makedirs(OUT, exist_ok=True)
    report = []
    for name, make in SWINGS.items():
        if (ONLY - CLS_ONLY) and name not in ONLY:
            continue
        arm = load_skeleton()
        rig = Rig(arm)
        frames, spec = make(rig)
        key_clip(rig, name, frames, spec)
        check = check_swing(rig, name, frames, spec)
        export_fbx(rig, os.path.join(OUT, name + '.fbx'), name)
        arm.scale = (1.0, 1.0, 1.0)
        bpy.context.view_layer.update()
        stand_in_body(rig)
        if RENDER:
            render_preview(rig, name, frames, os.path.join(OUT, name + '_preview'), Vector((0, 0, 0)), VIEWS[name])
        report.append(f'{name}: {frames} frames at {FPS} fps ({frames / FPS:.2f} s); {check}')
        print(report[-1], flush=True)
    for cls in CLASSES:
        if any(n.endswith('_' + cls + SUFFIX) for n in SWINGS):
            write_actions(os.path.join(OUT, 'swing_actions.xml' if cls == '1h' else f'swing_actions_{cls}.xml'), cls)
    with open(os.path.join(OUT, 'swings.txt'), 'w') as fh:
        fh.write('\n'.join(report) + '\n')


main_swings()
