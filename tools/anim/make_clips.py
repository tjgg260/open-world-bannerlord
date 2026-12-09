"""Prototype combat clips for Bannerlord's human skeleton, keyframed by script (Blender 4.4, headless).

    blender -b --factory-startup -P make_clips.py -- <human_skeleton.fbx> <out_dir> [clip ...] [--no-render]

For each clip: <out_dir>/<clip>.fbx (the native skeleton, one action, for the Modding Kit editor's import),
<out_dir>/<clip>_preview/ (rendered frames of a stand-in body) -- make_previews.ps1 turns those into MP4 / GIF.

The skeleton is the game's own (modding_resources/skeletons/human_skeleton.fbx): 31 bones, bip01_pelvis_0 the root,
armature space Y up, the character facing -Z, his right +X, 1.8 m tall, arms in an A-pose. Clips keep its bone names,
rest pose and scale (the import is made with the FBX importer's defaults and the export with the same).

Posing (no Blender constraints, so the keys are exactly what the engine gets):
  * every bone's pose is a rotation L in armature axes, relative to its parent ("as if the parent were at rest");
    the posed armature-space delta is D = D_parent * L, and Blender's local key is R_rest^-1 * L * R_rest;
  * legs by two-bone IK to world ankle targets with a forward knee pole, so a planted foot stays planted while the
    pelvis carries the root motion; the foot's own rotation is set in world space (flat, heel-strike toe-up, toe-off);
  * arms by aiming the upper arm and the forearm at directions;
  * root motion: the pelvis translates in armature space (as native clips move their root); the clip's flags in the
    editor / action set decide whether the engine drives the agent with it.
Frame rate 30 (keys at whole frames).
"""
import bpy, sys, os, math
from mathutils import Vector, Quaternion, Euler, Matrix

FPS = 30
argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
SRC = argv[0] if argv else r'C:/Program Files (x86)/Steam/steamapps/common/Mount & Blade II Bannerlord/modding_resources/skeletons/human_skeleton.fbx'
OUT = argv[1] if len(argv) > 1 else os.path.join(os.path.dirname(__file__), 'out')
ONLY = set(a for a in argv[2:] if not a.startswith('--'))
RENDER = '--no-render' not in argv

UP, FWD, RIGHT = Vector((0, 1, 0)), Vector((0, 0, -1)), Vector((1, 0, 0))

# ------------------------------------------------------------------------------------------------ skeleton

def load_skeleton():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=SRC, automatic_bone_orientation=False, ignore_leaf_bones=False)
    arm = next(o for o in bpy.context.scene.objects if o.type == 'ARMATURE')
    bpy.context.scene.render.fps = FPS
    return arm


class Rig:
    """The rest skeleton (armature space) and an FK evaluator for a pose spec."""

    def __init__(self, arm):
        self.arm = arm
        self.bones = {b.name: b for b in arm.data.bones}
        self.order = [b.name for b in arm.data.bones]   # parents before children in Blender's list
        self.rest_q = {n: b.matrix_local.to_quaternion() for n, b in self.bones.items()}
        self.head = {n: Vector(b.head_local) for n, b in self.bones.items()}
        self.parent = {n: (b.parent.name if b.parent else None) for n, b in self.bones.items()}
        g = lambda k: next(n for n in self.order if n.startswith(k))
        self.n = {k: g(k) for k in [
            'bip01_pelvis', 'bip01_spine_', 'bip01_spine1', 'bip01_spine2', 'bip01_neck', 'bip01_head_1',
            'bip01_l_thigh', 'bip01_l_calf', 'bip01_l_foot', 'bip01_l_toe0_4',
            'bip01_r_thigh', 'bip01_r_calf', 'bip01_r_foot', 'bip01_r_toe0_8',
            'bip01_l_clavicle', 'bip01_l_upperarm_twist_', 'bip01_l_upperarm_twist1', 'bip01_l_foretwist_', 'bip01_l_foretwist1', 'bip01_l_hand',
            'bip01_r_clavicle', 'bip01_r_upperarm_twist_', 'bip01_r_upperarm_twist1', 'bip01_r_foretwist_', 'bip01_r_foretwist1', 'bip01_r_hand']}
        n = self.n
        self.thigh_len = {s: (self.head[n[f'bip01_{s}_calf']] - self.head[n[f'bip01_{s}_thigh']]).length for s in 'lr'}
        self.calf_len = {s: (self.head[n[f'bip01_{s}_foot']] - self.head[n[f'bip01_{s}_calf']]).length for s in 'lr'}

    def B(self, key):
        return self.n[key]


def eul(x=0.0, y=0.0, z=0.0):
    """A rotation in armature axes, degrees, applied X then Y then Z."""
    return Euler((math.radians(x), math.radians(y), math.radians(z)), 'XYZ').to_quaternion()


def aim(from_dir, to_dir):
    return from_dir.normalized().rotation_difference(to_dir.normalized())


class Pose:
    """One frame: pelvis position (armature space), per-bone L rotations, leg ankle targets, foot rotations, arm aims."""

    def __init__(self):
        self.pelvis_pos = None
        self.L = {}
        self.ankle = {}      # side -> world ankle position
        self.foot_rot = {}   # side -> world delta rotation of the foot
        self.knee_out = {}   # side -> how much the knee points outward (0..1)
        self.arm_aim = {}    # side -> (upper arm dir, forearm dir)
        self.toe = {}        # side -> toe bend (deg)


def solve(rig, pose):
    """FK + IK -> {bone: local quaternion}, pelvis local location; also the posed heads (for checks)."""
    n = rig.n
    D, headp, Lfinal = {}, {}, {}
    # Heel up (toes pitched down) on a foot near the ground: it turns about the ball of the foot (the toe joint stays
    # at least at its rest height), so the ankle rises and moves back instead of the toes going into the ground.
    # (Feet on the ground, before the heel-up turn raises them: only these may make the pelvis sink -- a foot in the
    # air out of reach is the swing's business, not the body's.)
    grounded = {s for s in pose.ankle if pose.ankle[s].y <= rig.head[n[f'bip01_{s}_foot']].y + 0.02}
    for s in list(pose.ankle):
        if s not in pose.foot_rot:
            continue
        ball = rig.B(f'bip01_{s}_toe0_{4 if s == "l" else 8}')
        r = rig.head[ball] - rig.head[rig.B(f'bip01_{s}_foot')]
        r2 = pose.foot_rot[s] @ r
        deficit = rig.head[ball].y - (pose.ankle[s].y + r2.y)
        if deficit > 0 and r.y - r2.y > 1e-4:
            k = min(1.0, deficit / (r.y - r2.y))
            pose.ankle[s] = pose.ankle[s] + Vector(((r.x - r2.x) * k, deficit, (r.z - r2.z) * k))
    pel = n['bip01_pelvis']
    pel_rest = rig.head[pel]
    pel_pos = pose.pelvis_pos if pose.pelvis_pos is not None else pel_rest
    # The pelvis sinks just enough that each ankle target is in reach with the knee a little bent (a leg is 0.83 m
    # and nearly straight at rest, so a long stride needs the body lower at double support): pose.sank says how much.
    Dpel = pose.L.get(pel, Quaternion())
    sink = 0.0
    for s in pose.ankle:
        if s not in grounded:
            continue
        hip = pel_pos + Dpel @ (rig.head[n[f'bip01_{s}_thigh']] - pel_rest)
        reach = (rig.thigh_len[s] + rig.calf_len[s]) * 0.985
        dx = pose.ankle[s] - hip
        flat = math.hypot(dx.x, dx.z)
        if flat < reach:
            sink = max(sink, (hip.y - pose.ankle[s].y) - math.sqrt(reach * reach - flat * flat))
    if sink > 0:
        pel_pos = pel_pos - Vector((0, sink, 0))
    pose.pelvis_pos = pel_pos
    pose.sank = max(0.0, sink)

    def place(b):
        p = rig.parent[b]
        if p is None:
            headp[b] = pel_pos
        else:
            headp[b] = headp[p] + D[p] @ (rig.head[b] - rig.head[p])

    for b in rig.order:
        p = rig.parent[b]
        Dp = D[p] if p else Quaternion()
        place(b)
        L = pose.L.get(b, Quaternion())
        side = None
        for s in 'lr':
            if b == n[f'bip01_{s}_thigh'] and s in pose.ankle: side, part = s, 'thigh'
            if b == n[f'bip01_{s}_calf'] and s in pose.ankle: side, part = s, 'calf'
            if b == n[f'bip01_{s}_foot'] and s in pose.foot_rot: side, part = s, 'foot'
            if b == n[f'bip01_{s}_upperarm_twist_'] and s in pose.arm_aim: side, part = s, 'upper'
            if b == n[f'bip01_{s}_foretwist_'] and s in pose.arm_aim: side, part = s, 'fore'
        if side:
            if part == 'thigh':
                H = headp[b]
                A = pose.ankle[side]
                a, c = rig.thigh_len[side], rig.calf_len[side]
                d = min((A - H).length, a + c - 1e-4)
                u = (A - H).normalized()
                pole = FWD + RIGHT * ((-1 if side == 'l' else 1) * pose.knee_out.get(side, 0.15))
                v = (pole - u * pole.dot(u)).normalized()
                cos_al = max(-1.0, min(1.0, (a * a + d * d - c * c) / (2 * a * d)))
                K = H + (u * cos_al + v * math.sqrt(1 - cos_al * cos_al)) * a
                pose._knee = getattr(pose, '_knee', {})
                pose._knee[side] = K
                rest_vec = rig.head[n[f'bip01_{side}_calf']] - rig.head[b]
                L = Dp.inverted() @ aim(Dp @ rest_vec, K - H) @ Dp
            elif part == 'calf':
                K = headp[b]
                A = pose.ankle[side]
                rest_vec = rig.head[n[f'bip01_{side}_foot']] - rig.head[b]
                L = Dp.inverted() @ aim(Dp @ rest_vec, A - K) @ Dp
            elif part == 'foot':
                L = Dp.inverted() @ pose.foot_rot[side]
            elif part == 'upper':
                rest_vec = rig.head[n[f'bip01_{side}_foretwist_']] - rig.head[b]
                L = Dp.inverted() @ aim(Dp @ rest_vec, pose.arm_aim[side][0]) @ Dp @ pose.L.get(b, Quaternion())
            elif part == 'fore':
                rest_vec = rig.head[n[f'bip01_{side}_hand']] - rig.head[b]
                L = Dp.inverted() @ aim(Dp @ rest_vec, pose.arm_aim[side][1]) @ Dp @ pose.L.get(b, Quaternion())
        for s in 'lr':
            if b == n[f'bip01_{s}_toe0_{4 if s == "l" else 8}'] and s in pose.toe:
                L = eul(x=pose.toe[s])
        Lfinal[b] = L
        D[b] = Dp @ L
    local = {b: rig.rest_q[b].inverted() @ Lfinal[b] @ rig.rest_q[b] for b in rig.order}
    loc = rig.rest_q[pel].inverted() @ (pel_pos - pel_rest)
    return local, loc, headp


def key_clip(rig, name, frames, spec):
    """spec(t_frame) -> Pose; keys every frame (rotation quaternions; pelvis location)."""
    arm = rig.arm
    act = bpy.data.actions.new(name)
    arm.animation_data_create()
    arm.animation_data.action = act
    for pb in arm.pose.bones:
        pb.rotation_mode = 'QUATERNION'
    prev = {}
    for f in range(frames + 1):
        pose = spec(f)
        local, loc, _ = solve(rig, pose)
        for b, q in local.items():
            pb = arm.pose.bones[b]
            if b in prev and prev[b].dot(q) < 0:   # keep quaternions on one hemisphere (smooth interpolation)
                q = -q
            prev[b] = q
            pb.rotation_quaternion = q
            pb.keyframe_insert('rotation_quaternion', frame=f)
        pp = arm.pose.bones[rig.B('bip01_pelvis')]
        pp.location = loc
        pp.keyframe_insert('location', frame=f)
    bpy.context.scene.frame_start, bpy.context.scene.frame_end = 0, frames
    return act


# ------------------------------------------------------------------------------------------------ motion helpers

def smooth(x):
    x = max(0.0, min(1.0, x))
    return x * x * (3 - 2 * x)


def lerp(a, b, t):
    return a + (b - a) * t


def seg(t, keys):
    """Piecewise smooth interpolation through (time, value) keys (value: float or Vector)."""
    if t <= keys[0][0]:
        return keys[0][1]
    for (t0, v0), (t1, v1) in zip(keys, keys[1:]):
        if t <= t1:
            return lerp(v0, v1, smooth((t - t0) / (t1 - t0)))
    return keys[-1][1]


def ground_ankle(rig, side, x, z, lift=0.0):
    """An ankle target over ground point (x, z) in armature space (y up), its rest height above the ground plus lift."""
    h = rig.head[rig.B(f'bip01_{side}_foot')].y
    return Vector((x, h + lift, z))


def foot_q(pitch=0.0, yaw=0.0, roll=0.0):
    """A foot's world rotation: pitch (+ toes up), yaw (+ toes to the character's left), roll."""
    return eul(y=yaw) @ eul(x=pitch) @ eul(z=roll)


def guard_arms(pose, rig, side_raise=1.0, shield_side='l', fwd=0.0):
    """A combat guard: upper arms down-forward, forearms up-forward (fists / shield before the chest)."""
    for s, sx in (('l', -1), ('r', 1)):
        upper = (FWD * (0.35 + 0.25 * side_raise) + UP * -1.0 + RIGHT * (0.25 * sx)).normalized()
        fore = (FWD * (1.0 + fwd) + UP * (0.55 * side_raise) + RIGHT * (-0.25 * sx)).normalized()
        pose.arm_aim[s] = (upper, fore)


def spine(pose, rig, lean_fwd=0.0, lean_side=0.0, turn=0.0, head_keep=True):
    """Spread a lean (deg; + forward), a side lean (deg; + to the character's right) and a turn (deg; + to his left)
    over the three spine bones; the neck and head take most of it back so the eyes stay level and ahead."""
    n = rig.n
    q = eul(x=-lean_fwd / 3.0, z=-lean_side / 3.0, y=turn / 3.0)
    for k in ('bip01_spine_', 'bip01_spine1', 'bip01_spine2'):
        pose.L[n[k]] = q
    if head_keep:
        pose.L[n['bip01_neck']] = eul(x=lean_fwd * 0.45, z=lean_side * 0.45, y=-turn * 0.4)
        pose.L[n['bip01_head_1']] = eul(x=lean_fwd * 0.35, z=lean_side * 0.35, y=-turn * 0.3)


# ------------------------------------------------------------------------------------------------ clips

def limp_walk(rig, severe=False):
    """A limp on the left (hurt) leg: one walk cycle, 1.4 s (42 frames at 30), 1.3 m forward (~0.93 m/s against ~1.4
    for native's walk). The hurt leg: a short stance, a stiff knee, no push-off, swung round with a hip hike; the
    trunk leans over it while it bears weight (to spare it) and the pelvis drops on the sound leg's stance. The sound
    leg: a long stance, a quick step. Arms: the left hangs near the hip, the right swings shortened. Loops: frame 42 =
    frame 0 moved 1.3 m on.

    severe: the leg barely bears weight -- 1.8 s a cycle (54 frames), 1.0 m (0.56 m/s), the hurt stance shorter still
    (28 %), the trunk thrown over further, the foot dragged rather than lifted, the hand pressed to the thigh."""
    F, STRIDE, TH = (54, 1.0, 0.28) if severe else (42, 1.3, 0.36)
    kz = STRIDE / 1.3                       # (the step positions scale with the stride)
    SOUND, BACK = 0.62 * kz, 0.68 * kz      # the sound foot's landing ahead of the hurt one; where it was behind
    LEAN = 1.6 if severe else 1.0
    LIFT = 0.04 if severe else 0.07
    n = rig.n
    pel0 = rig.head[n['bip01_pelvis']]
    half = 0.11  # feet apart, each side of the line

    # Feet on the ground (armature z = -forward distance). Hurt (left) contact 0 at z=0; sound (right) contact at
    # t=0.36 at z=-0.62; next hurt contact at t=1.0 at z=-1.3.
    def l_foot(t):
        # stance 0..0.36 on z=0; swing 0.36..1.0 to z=-1.3, low clearance (stiff knee), outward arc (circumduction)
        if t <= TH:
            return ground_ankle(rig, 'l', -half, 0.0), foot_q(pitch=seg(t, [(0, 8.0), (TH / 3, 0.0), (TH, -6.0)]))
        s = (t - TH) / (1.0 - TH)
        z = lerp(0.0, -STRIDE, smooth(s))
        x = -half - 0.07 * math.sin(math.pi * s)
        lift = LIFT * math.sin(math.pi * min(1.0, s * 1.15))
        return ground_ankle(rig, 'l', x, z, lift), foot_q(pitch=seg(s, [(0, -6.0), (0.4, 2.0), (1.0, 8.0)]), yaw=-6 * math.sin(math.pi * s))

    def r_foot(t):
        # swing 0..0.36 from z=+0.68 (behind) to z=-0.62 (quick), stance 0.36..1.0 on z=-0.62 (long), then off to +0.68-1.3
        if t <= TH:
            s = t / TH
            z = lerp(BACK, -SOUND, smooth(s))
            lift = 0.12 * math.sin(math.pi * s)
            return ground_ankle(rig, 'r', half, z, lift), foot_q(pitch=seg(s, [(0, -25.0), (0.5, 5.0), (1.0, 12.0)])), seg(s, [(0, 30.0), (0.4, 0.0)])
        p = seg(t, [(TH, 12.0), (TH + 0.14, 0.0), (0.85, 0.0), (1.0, -22.0)])
        toe = seg(t, [(0.85, 0.0), (1.0, 28.0)])
        return ground_ankle(rig, 'r', half, -SOUND), foot_q(pitch=p), toe

    def spec(f):
        t = f / F
        pose = Pose()
        # Pelvis: forward with the feet (slow over the hurt stance, quicker over the sound one), a drop and a sway.
        z = seg(t, [(0.0, 0.30 * kz), (TH, -0.28 * kz), (1.0, 0.30 * kz - STRIDE)])   # midway between the feet at each contact
        y = pel0.y + LEAN * seg(t, [(0.0, -0.035), (TH / 2, -0.01), (TH, -0.045), (TH + 0.19, -0.005), (0.8, 0.0), (1.0, -0.035)])
        x = seg(t, [(0.0, -0.035), (0.3, -0.05), (0.5, 0.02), (0.8, 0.03), (1.0, -0.035)])
        pose.pelvis_pos = Vector((x, y, z))
        # The pelvis drops on the side away from the stance leg (hip hike of the hurt leg when it swings).
        pose.L[n['bip01_pelvis']] = eul(z=LEAN * seg(t, [(0.0, 2.0), (TH, -4.0), (0.7, -5.0), (1.0, 2.0)]),
                                        y=seg(t, [(0.0, 6.0), (TH, -4.0), (1.0, 6.0)]))
        # Trunk over the hurt leg while it bears weight, upright over the sound leg; a little forward all along.
        spine(pose, rig, lean_fwd=LEAN * seg(t, [(0, 9.0), (0.2, 12.0), (0.5, 7.0), (1.0, 9.0)]),
              lean_side=LEAN * seg(t, [(0.0, -7.0), (TH * 0.7, -9.0), (0.5, 2.0), (0.8, 3.0), (1.0, -7.0)]),
              turn=seg(t, [(0.0, -5.0), (TH, 4.0), (1.0, -5.0)]))
        la, lq = l_foot(t)
        ra, rq, rtoe = r_foot(t)
        pose.ankle = {'l': la, 'r': ra}
        pose.foot_rot = {'l': lq, 'r': rq}
        pose.toe = {'r': rtoe, 'l': 0.0}
        pose.knee_out = {'l': 0.35, 'r': 0.1}   # the hurt knee points out a little (swung round)
        # Arms: the left near the hip (as if favouring the thigh), the right swinging against the right leg.
        r_sw = seg(t, [(0.0, -0.15), (TH, 0.35), (1.0, -0.15)]) / LEAN
        if severe:   # the hand pressed to the front of the thigh
            pose.arm_aim['l'] = ((UP * -1 + RIGHT * -0.05 + FWD * 0.30).normalized(), (UP * -0.85 + FWD * 0.35 + RIGHT * 0.30).normalized())
        else:
            pose.arm_aim['l'] = ((UP * -1 + RIGHT * -0.18 + FWD * 0.12).normalized(), (UP * -0.6 + FWD * 0.55 + RIGHT * 0.25).normalized())
        pose.arm_aim['r'] = ((UP * -1 + RIGHT * 0.12 + FWD * r_sw).normalized(), (UP * -0.85 + FWD * (0.25 + r_sw * 0.5)).normalized())
        return pose
    return F, spec


def dodge(rig, side=1):
    """A sidestep dodge from a combat stance (side +1: to the right): 0.8 s (24 frames). A dip (0-3), a push off the
    far foot while the near foot steps out (3-9, lands 9), the body slung 0.85 m sideways with a lean into the move
    and the head pulled away from the line of attack (peak 7-10), the far foot following (lands 12) and the guard settled
    (24). Root motion: the pelvis 0.85 m to the side, 0.08 m back."""
    F = 24
    n = rig.n
    pel0 = rig.head[n['bip01_pelvis']]
    near, far = ('r', 'l') if side > 0 else ('l', 'r')
    sx = side
    stance_w = 0.17
    DIST = 0.85

    def spec(f):
        pose = Pose()
        # Pelvis: dip, slide, rise.
        x = sx * seg(f, [(0, 0.0), (3, -0.02), (10, DIST * 0.82), (16, DIST), (24, DIST)])
        y = pel0.y - seg(f, [(0, 0.06), (3, 0.13), (8, 0.11), (14, 0.09), (24, 0.06)])
        z = seg(f, [(0, 0.0), (10, 0.06), (24, 0.08)])
        pose.pelvis_pos = Vector((x, y, z))
        pose.L[n['bip01_pelvis']] = eul(z=-sx * seg(f, [(0, 0), (6, 6.0), (12, 3.0), (24, 0)]))
        spine(pose, rig, lean_fwd=seg(f, [(0, 10.0), (4, 16.0), (12, 8.0), (24, 10.0)]),
              lean_side=sx * seg(f, [(0, 0.0), (5, -4.0), (9, 14.0), (14, 8.0), (24, 0.0)]),
              turn=sx * seg(f, [(0, 0.0), (8, -6.0), (24, 0.0)]), head_keep=False)
        pose.L[n['bip01_neck']] = eul(x=6, z=sx * seg(f, [(0, 0), (9, 10.0), (24, 0)]))
        pose.L[n['bip01_head_1']] = eul(x=4, z=sx * seg(f, [(0, 0), (9, 6.0), (24, 0)]))
        # Feet: near steps out (lands 9), far pushes off (heel up 3-7), drags after (lands 14).
        near_x = sx * seg(f, [(0, stance_w), (3, stance_w), (9, stance_w + DIST + 0.05), (24, stance_w + DIST)])
        near_lift = 0.10 * math.sin(math.pi * max(0.0, min(1.0, (f - 3) / 6.0)))
        far_x = sx * seg(f, [(0, -stance_w), (6, -stance_w), (12, -stance_w + DIST), (24, -stance_w + DIST)])
        far_lift = 0.07 * math.sin(math.pi * max(0.0, min(1.0, (f - 6) / 6.0)))
        near_z = seg(f, [(0, -0.12), (9, -0.05), (24, -0.02)])
        far_z = seg(f, [(0, 0.16), (12, 0.20), (24, 0.18)])
        pose.ankle = {near: ground_ankle(rig, near, near_x, near_z, near_lift), far: ground_ankle(rig, far, far_x, far_z, far_lift)}
        pose.foot_rot = {near: foot_q(pitch=seg(f, [(0, 0), (5, 8.0), (9, 0)]), roll=-sx * seg(f, [(0, 0), (6, 6), (10, 0)])),
                         far: foot_q(pitch=seg(f, [(0, 0), (3, -18.0), (6, -24.0), (10, 4.0), (12, 0)]))}
        pose.toe = {far: seg(f, [(0, 0), (3, 25.0), (6, 32.0), (9, 0)]), near: 0.0}
        pose.knee_out = {'l': 0.2, 'r': 0.2}
        guard_arms(pose, rig, side_raise=seg(f, [(0, 1.0), (8, 1.25), (24, 1.0)]))
        return pose
    return F, spec


def shield_punch(rig):
    """A punch with the shield's boss (shield on the left arm, weapon in the right): 1.0 s (30 frames). Chamber
    (0-8: the shield drawn back to the chest, the shoulders turned left, weight back), drive (8-14: a short step in on
    the left foot, the hips and shoulders turning through, the left arm thrown straight out at chest height -- impact
    at 13), recovery (14-30: the arm back to guard, the feet resettled). Root motion: 0.28 m forward."""
    F = 30
    n = rig.n
    pel0 = rig.head[n['bip01_pelvis']]

    def spec(f):
        pose = Pose()
        z = -seg(f, [(0, 0.0), (6, -0.04), (13, 0.24), (22, 0.28), (30, 0.28)])
        y = pel0.y - seg(f, [(0, 0.07), (8, 0.10), (13, 0.12), (30, 0.07)])
        pose.pelvis_pos = Vector((0.0, y, z))
        turn = seg(f, [(0, 0.0), (8, 22.0), (12, -18.0), (15, -22.0), (30, 0.0)])   # + = shoulders to his left
        pose.L[n['bip01_pelvis']] = eul(y=turn * 0.4)
        spine(pose, rig, lean_fwd=seg(f, [(0, 8.0), (8, 2.0), (13, 18.0), (18, 14.0), (30, 8.0)]),
              lean_side=seg(f, [(0, 0.0), (13, 3.0), (30, 0.0)]), turn=turn * 0.6)
        # Feet: the left (front) steps in 0.3 m at 8-12; the right slides up 0.2 m at 14-22.
        lz = seg(f, [(0, -0.22), (8, -0.22), (12, -0.52), (30, -0.50)])
        llift = 0.06 * math.sin(math.pi * max(0.0, min(1.0, (f - 8) / 4.0)))
        rz = seg(f, [(0, 0.18), (14, 0.18), (22, -0.02), (30, -0.02)])
        rlift = 0.05 * math.sin(math.pi * max(0.0, min(1.0, (f - 14) / 8.0)))
        pose.ankle = {'l': ground_ankle(rig, 'l', -0.16, lz, llift), 'r': ground_ankle(rig, 'r', 0.15, rz, rlift)}
        pose.foot_rot = {'l': foot_q(pitch=seg(f, [(0, 0), (10, 10.0), (12, 0)]), yaw=10.0),
                         'r': foot_q(pitch=seg(f, [(0, 0), (10, -20.0), (14, -24.0), (20, 0)]), yaw=25.0)}
        pose.toe = {'r': seg(f, [(0, 0), (10, 24.0), (16, 24.0), (21, 0)]), 'l': 0.0}
        pose.knee_out = {'l': 0.15, 'r': 0.35}
        # Right (weapon) arm: guard, pulled in a little on the drive.
        guard_arms(pose, rig)
        # Left (shield) arm: guard -> chambered (elbow back, forearm across the chest) -> straight out at chest height.
        ext = seg(f, [(0, 0.0), (8, -1.0), (13, 1.0), (16, 1.0), (30, 0.0)])
        if ext < 0:
            k = -ext
            upper = (UP * -1.0 + FWD * lerp(0.6, -0.15, k) + RIGHT * lerp(-0.25, -0.45, k)).normalized()
            fore = (FWD * lerp(1.0, 0.25, k) + UP * lerp(0.55, 0.35, k) + RIGHT * lerp(0.25, 0.95, k)).normalized()
        else:
            k = ext
            upper = (UP * lerp(-1.0, -0.12, k) + FWD * lerp(0.6, 1.0, k) + RIGHT * lerp(-0.25, 0.05, k)).normalized()
            fore = (FWD * lerp(1.0, 1.0, k) + UP * lerp(0.55, 0.05, k) + RIGHT * lerp(0.25, 0.08, k)).normalized()
        pose.arm_aim['l'] = (upper, fore)
        return pose
    return F, spec


# ------------------------------------------------------------------------------------------------ running gaits

def frac(x):
    return x - math.floor(x)


# Arms that hold something while running (armature axes: x his right, y up, -z ahead): (upper arm, forearm) aims.
HELD = {
    # a one-handed weapon in the right hand, carried low, the blade forward
    'onehand': {'r': ((0.18, -1.0, -0.25), (0.12, -0.55, -0.85))},
    # a shield on the left forearm, held across the body; the weapon low in the right
    'shield': {'l': ((-0.35, -1.0, -0.55), (0.75, 0.05, -0.65)), 'r': ((0.18, -1.0, -0.25), (0.12, -0.55, -0.85))},
    # a two-handed weapon or a polearm held across the front, both hands on it
    'twohand': {'r': ((0.12, -1.0, -0.40), (-0.40, -0.15, -0.90)), 'l': ((-0.18, -1.0, -0.45), (0.50, 0.05, -0.85))},
    # a bow or crossbow in the left hand, held low and forward
    'ranged': {'l': ((-0.12, -1.0, -0.12), (-0.05, -0.70, -0.70))},
}


def run_arms(pose, swing, t, bend=82.0, out=0.12, held=None):
    """Running arms: the upper arms swinging fore and aft (swing deg) against the legs -- the right arm forward when
    the left foot lands (t = 0) -- the elbows bent (bend deg), the hands carried a little in. An arm that holds
    something (held: a HELD key) keeps its hold, with a small bob in time with the stride."""
    hold = HELD.get(held, {})
    for s, sx, sign in (('l', -1, -1.0), ('r', 1, 1.0)):
        if s in hold:
            bob = eul(x=sign * 5.0 * math.cos(2 * math.pi * t))
            u, f = hold[s]
            pose.arm_aim[s] = ((bob @ Vector(u)).normalized(), (bob @ Vector(f)).normalized())
            continue
        phi = math.radians(sign * swing * math.cos(2 * math.pi * t))
        upper = Vector((sx * out, -math.cos(phi), -math.sin(phi)))
        e = phi + math.radians(bend)
        fore = Vector((-sx * 0.18, -math.cos(e), -math.sin(e)))
        pose.arm_aim[s] = (upper.normalized(), fore.normalized())


def gait(rig, frames, travel, duty, phase=None, width=0.11, ahead=0.30, lift=0.16, heel=0.30, bounce=0.05,
         sink=0.04, lean=8.0, twist=8.0, arm_swing=35.0, arm_bend=82.0, side_lean=0.0, knee_out=0.12, held=None,
         shift=0.0):
    """A running gait, one cycle of `frames` frames moving `travel` (Vector, armature xz) at a steady pace.
    Each foot lands (at phase[side] of the cycle) `ahead` of the hip along the way of travel, stays planted for `duty`
    of the cycle while the pelvis passes over it, then swings to its next landing a whole `travel` on: the heel kicked
    up behind (`heel`), the foot carried through `lift` high, toes down on leaving, up on landing. The pelvis is lowest
    at mid-stance (`bounce`) and twists with the stride (`twist`) against the shoulders; the trunk leans into the run.
    The feet keep their rest spacing (`width` each side) and face ahead whichever way he travels. `duty` may be a
    {side: share} dict (a hobble: the hurt foot down for less of the cycle); `shift` moves the body and the feet that
    far to his right (a lean into a turn sets the feet under the leaning body)."""
    phase = phase or {'l': 0.0, 'r': 0.5}
    n = rig.n
    pel0 = rig.head[n['bip01_pelvis']]
    way = travel.normalized()
    sideways = abs(way.x) > 0.5
    rest_foot = {s: rig.head[n[f'bip01_{s}_foot']] for s in 'lr'}

    def pelvis_at(t):
        return Vector((pel0.x, 0.0, pel0.z)) + travel * t

    def landing(s, k):
        """Where foot s lands the k-th time (its contact at cycle time phase + k)."""
        base = pelvis_at(phase[s] + k)
        lat = Vector(((-width if s == 'l' else width) + shift, 0.0, rest_foot[s].z - pel0.z))
        return base + way * ahead + lat

    def spec(f):
        t = f / frames
        pose = Pose()
        stance_load = 0.0
        for s in 'lr':
            d = duty[s] if isinstance(duty, dict) else duty
            u = t - phase[s]
            k = math.floor(u)
            u -= k
            c0 = landing(s, k)
            if u < d:
                a = u / d
                pos, up = c0, 0.0
                pitch = seg(a, [(0.0, 12.0), (0.25, 0.0), (0.7, 0.0), (1.0, -28.0)])
                toe = seg(a, [(0.6, 0.0), (1.0, 30.0)])
                stance_load = max(stance_load, math.sin(math.pi * a))
            else:
                a = (u - d) / (1.0 - d)
                c1 = landing(s, k + 1)
                # The swing laid out against the moving pelvis (so it stays in the leg's reach): from where the foot
                # left the ground, up behind (the heel kicked towards the seat), forward under the hip with the knee
                # driven up, and down onto the landing.
                p_now = pelvis_at(t)
                off0 = c0 - pelvis_at(phase[s] + k + d)            # lift-off, behind the hip
                off1 = c1 - pelvis_at(phase[s] + k + 1)            # the landing, ahead of it
                behind = way * (-0.25) + (off0 - way * off0.dot(way))
                under = way * 0.05 + (off1 - way * off1.dot(way))
                keys = [(0.0, off0, 0.0), (0.3, behind, heel), (0.62, under, lift), (1.0, off1, 0.0)]
                for (a0, o0, h0), (a1, o1, h1) in zip(keys, keys[1:]):
                    if a <= a1:
                        w_ = smooth((a - a0) / (a1 - a0))
                        rel, up = o0.lerp(o1, w_), lerp(h0, h1, w_)
                        break
                pos = p_now + rel
                pitch = seg(a, [(0.0, -35.0), (0.3, -45.0), (0.7, 0.0), (1.0, 12.0)])
                toe = seg(a, [(0.0, 30.0), (0.25, 0.0)])
            if sideways:
                pitch *= 0.4   # (a side gallop lands flatter)
            pose.ankle[s] = Vector((pos.x, rest_foot[s].y + up, pos.z))
            pose.foot_rot[s] = foot_q(pitch=pitch)
            pose.toe[s] = toe
        pose.knee_out = {'l': knee_out, 'r': knee_out}
        pc = pelvis_at(t)
        pose.pelvis_pos = Vector((pc.x + shift, pel0.y - sink - bounce * stance_load, pc.z))
        tw = twist * math.cos(2 * math.pi * t)
        pose.L[n['bip01_pelvis']] = eul(x=-lean * 0.3, y=-tw)
        spine(pose, rig, lean_fwd=lean * 0.7, lean_side=side_lean, turn=2.0 * tw)
        run_arms(pose, arm_swing, t, bend=arm_bend, held=held)
        return pose
    return frames, spec


def jog(rig, held=None):
    """A jog: 0.70 s a cycle (21 frames), 2.8 m (4.0 m/s), feet down 25 % of the time, a light forward lean."""
    return gait(rig, 21, Vector((0, 0, -2.8)), duty=0.25, ahead=0.24, lift=0.14, heel=0.30, bounce=0.045, sink=0.045,
                lean=9.0, twist=8.0, arm_swing=32.0, held=held)


def sprint(rig, held=None):
    """A sprint: 0.60 s a cycle (18 frames), 3.9 m (6.5 m/s): a strong lean, the heel
    kicked high, the knee driven up, a big arm swing (feet down 18 % of the time)."""
    return gait(rig, 18, Vector((0, 0, -3.9)), duty=0.18, ahead=0.24, lift=0.26, heel=0.42, bounce=0.04, sink=0.06,
                lean=16.0, twist=10.0, arm_swing=55.0, arm_bend=88.0, held=held)


def strafe_run(rig, side=1):
    """A running strafe (side +1: to his right), facing ahead: a side gallop -- the lead foot lands, the trail foot
    lands just after beside it, then both off the ground. 0.50 s a cycle (15 frames), 1.5 m (3.0 m/s)."""
    lead, trail = ('r', 'l') if side > 0 else ('l', 'r')
    return gait(rig, 15, Vector((1.5 * side, 0, 0)), duty=0.30, phase={lead: 0.0, trail: 0.28}, width=0.14, ahead=0.18,
                lift=0.10, heel=0.06, bounce=0.04, sink=0.07, lean=6.0, twist=2.0, arm_swing=12.0, arm_bend=70.0,
                side_lean=4.0 * side, knee_out=0.25)


def run_start(rig):
    """From standing to the jog: 0.53 s (16 frames). A lean and a dip (0-3), the right foot pushing off while the left
    steps out (lands 7, 0.40 m on), the right through (lands 14, 1.15 m on) as the left leaves, into the jog; the pelvis from
    still to about 4 m/s (1.25 m in all)."""
    F = 16
    n = rig.n
    pel0 = rig.head[n['bip01_pelvis']]
    w = 0.11

    def spec(f):
        pose = Pose()
        z = -seg(f, [(0, 0.0), (3, 0.02), (8, 0.38), (16, 1.25)])
        pose.pelvis_pos = Vector((0.0, pel0.y - seg(f, [(0, 0.0), (3, 0.07), (8, 0.06), (16, 0.07)]), z))
        lz = -seg(f, [(0, 0.0), (2, 0.0), (7, 0.40), (11, 0.40), (16, 1.0)])
        llift = 0.12 * math.sin(math.pi * max(0.0, min(1.0, (f - 2) / 5.0))) + seg(f, [(11, 0.0), (15, 0.28), (16, 0.26)])
        rz = -seg(f, [(0, 0.0), (6, 0.0), (14, 1.15), (16, 1.15)])
        rlift = 0.20 * math.sin(math.pi * max(0.0, min(1.0, (f - 6) / 8.0)))
        pose.ankle = {'l': ground_ankle(rig, 'l', -w, lz + 0.076, llift), 'r': ground_ankle(rig, 'r', w, rz + 0.076, rlift)}
        pose.foot_rot = {'l': foot_q(pitch=seg(f, [(0, 0), (2, -10.0), (5, 5.0), (7, 10.0), (9, 0.0), (12, -28.0), (16, -40.0)])),
                         'r': foot_q(pitch=seg(f, [(0, 0), (4, -25.0), (6, -40.0), (10, -20.0), (14, 12.0), (16, 0.0)]))}
        pose.toe = {'l': seg(f, [(10, 0.0), (12, 30.0), (15, 0.0)]), 'r': seg(f, [(2, 0.0), (5, 30.0), (7, 0.0)])}
        lean = seg(f, [(0, 0.0), (4, 16.0), (16, 9.0)])
        pose.L[n['bip01_pelvis']] = eul(x=-lean * 0.3, y=seg(f, [(0, 0.0), (7, 8.0), (13, -8.0), (16, -6.0)]))
        spine(pose, rig, lean_fwd=lean * 0.7, turn=seg(f, [(0, 0.0), (7, -16.0), (13, 16.0), (16, 12.0)]))
        run_arms(pose, seg(f, [(0, 0.0), (8, 32.0)]), seg(f, [(0, 0.5), (7, 0.5), (13, 1.0), (16, 1.07)]))
        if f < 3:
            k = f / 3.0
            for s in 'lr':
                upper, fore = pose.arm_aim[s]
                rest_up = Vector((0.1 if s == 'r' else -0.1, -1, 0)).normalized()
                pose.arm_aim[s] = (rest_up.lerp(upper, k).normalized(), Vector((0, -1, -0.1)).normalized().lerp(fore, k).normalized())
        return pose
    return F, spec


def run_stop(rig):
    """From the jog to standing: 0.60 s (18 frames). The left foot lands braking (2), the body sits back and the right
    foot plants a little ahead (8), a settle in a staggered stance (8-18); the pelvis from about 3.5 m/s to still (0.78 m)."""
    F = 18
    n = rig.n
    pel0 = rig.head[n['bip01_pelvis']]
    w = 0.11

    def spec(f):
        pose = Pose()
        z = -seg(f, [(0, 0.0), (4, 0.45), (9, 0.70), (14, 0.78), (18, 0.78)])
        pose.pelvis_pos = Vector((0.0, pel0.y - seg(f, [(0, 0.06), (5, 0.12), (10, 0.08), (18, 0.0)]), z))
        lz = -seg(f, [(0, 0.15), (2, 0.55), (18, 0.55)]) + 0.076
        llift = 0.08 * math.sin(math.pi * f / 2.0) if f < 2 else 0.0
        rz = -seg(f, [(0, -0.35), (8, 0.95), (18, 0.95)]) + 0.076
        rlift = 0.16 * math.sin(math.pi * max(0.0, min(1.0, f / 8.0))) + seg(f, [(0, 0.12), (3, 0.0)])
        pose.ankle = {'l': ground_ankle(rig, 'l', -w, lz, llift), 'r': ground_ankle(rig, 'r', w, rz, rlift)}
        pose.foot_rot = {'l': foot_q(pitch=seg(f, [(0, 10.0), (2, 14.0), (6, 0.0)])),
                         'r': foot_q(pitch=seg(f, [(0, -35.0), (5, 0.0), (8, 6.0), (10, 0.0)]))}
        pose.toe = {'l': 0.0, 'r': seg(f, [(0, 30.0), (3, 0.0)])}
        lean = seg(f, [(0, 9.0), (4, -4.0), (10, 2.0), (18, 0.0)])
        pose.L[n['bip01_pelvis']] = eul(x=-lean * 0.3, y=seg(f, [(0, 8.0), (8, 0.0)]))
        spine(pose, rig, lean_fwd=lean * 0.7, turn=seg(f, [(0, 16.0), (8, 0.0)]))
        k = seg(f, [(0, 0.0), (14, 1.0)])
        run_arms(pose, 32.0 * (1 - k), 0.0, bend=lerp(82.0, 15.0, k))
        return pose
    return F, spec


def turn_in_place(rig, side=1):
    """A turn on the spot through 90 degrees (side +1: to his left): 0.80 s (24 frames). The head and shoulders lead
    (0-6), the pelvis follows; the near foot pivots (2-10), the far foot steps round (8-18), a settle (18-24)."""
    F = 24
    n = rig.n
    pel0 = rig.head[n['bip01_pelvis']]
    near, far = ('l', 'r') if side > 0 else ('r', 'l')
    rest_foot = {s: rig.head[n[f'bip01_{s}_foot']] for s in 'lr'}

    def at_angle(s, deg):
        """The foot's rest spot (relative to the pelvis) turned about +Y by deg: armature (x, z)."""
        x, z = rest_foot[s].x - pel0.x, rest_foot[s].z - pel0.z
        a = math.radians(deg)
        return x * math.cos(a) + z * math.sin(a), -x * math.sin(a) + z * math.cos(a)

    def spec(f):
        pose = Pose()
        body = side * seg(f, [(0, 0.0), (4, 8.0), (16, 84.0), (22, 90.0), (24, 90.0)])
        pose.pelvis_pos = Vector((0.0, pel0.y - seg(f, [(0, 0.0), (6, 0.04), (16, 0.04), (24, 0.0)]), 0.0))
        pose.L[n['bip01_pelvis']] = eul(y=body)
        shoulders = side * seg(f, [(0, 0.0), (6, 22.0), (16, 6.0), (24, 0.0)])
        spine(pose, rig, lean_fwd=2.0, turn=shoulders, head_keep=False)
        pose.L[n['bip01_neck']] = eul(y=side * seg(f, [(0, 0), (5, 12.0), (16, 0)]))
        pose.L[n['bip01_head_1']] = eul(y=side * seg(f, [(0, 0), (5, 10.0), (16, 0)]))
        a_near = side * seg(f, [(0, 0.0), (2, 0.0), (10, 90.0), (24, 90.0)])
        a_far = side * seg(f, [(0, 0.0), (8, 0.0), (18, 90.0), (24, 90.0)])
        nx, nz = at_angle(near, a_near)
        fx, fz = at_angle(far, a_far)
        pose.ankle = {near: ground_ankle(rig, near, nx, nz, 0.03 * math.sin(math.pi * max(0.0, min(1.0, (f - 2) / 8.0)))),
                      far: ground_ankle(rig, far, fx, fz, 0.10 * math.sin(math.pi * max(0.0, min(1.0, (f - 8) / 10.0))))}
        pose.foot_rot = {near: foot_q(yaw=a_near, pitch=seg(f, [(0, 0), (4, -8.0), (10, 0.0)])),
                         far: foot_q(yaw=a_far, pitch=seg(f, [(0, 0), (6, -15.0), (10, -10.0), (16, 4.0), (18, 0.0)]))}
        pose.toe = {near: 0.0, far: seg(f, [(4, 0.0), (8, 20.0), (11, 0.0)])}
        pose.knee_out = {'l': 0.15, 'r': 0.15}
        for s, sx in (('l', -1), ('r', 1)):
            pose.arm_aim[s] = (Vector((sx * 0.15, -1, -0.05)).normalized(), Vector((sx * 0.05, -1, -0.25)).normalized())
        return pose
    return F, spec


# ------------------------------------------------------------------------------------------------ mirrors, ramps, limps

def mirrored(rig, made):
    """A clip mirrored left for right (the man's x flipped): the bones' rotations swapped between the sides and
    reflected, the targets and the root motion flipped. For the right-leg limps."""
    frames, spec = made
    other = {}
    names = set(rig.order)
    for b in rig.order:
        for a, z in (('bip01_l_', 'bip01_r_'), ('bip01_r_', 'bip01_l_')):
            if b.startswith(a):
                base = b[len(a):].rsplit('_', 1)[0]
                match = [c for c in names if c.startswith(z + base + '_') and c[len(z + base) + 1:].isdigit()]
                if match:
                    other[b] = match[0]
    side = {'l': 'r', 'r': 'l'}

    def mq(q):
        return Quaternion((q.w, q.x, -q.y, -q.z))

    def mv(v):
        return Vector((-v.x, v.y, v.z))

    def spec2(f):
        p = spec(f)
        m = Pose()
        m.pelvis_pos = mv(p.pelvis_pos) if p.pelvis_pos is not None else None
        m.L = {other.get(b, b): mq(q) for b, q in p.L.items()}
        m.ankle = {side[s]: mv(v) for s, v in p.ankle.items()}
        m.foot_rot = {side[s]: mq(q) for s, q in p.foot_rot.items()}
        m.knee_out = {side[s]: v for s, v in p.knee_out.items()}
        m.toe = {side[s]: v for s, v in p.toe.items()}
        m.arm_aim = {side[s]: (mv(u), mv(fo)) for s, (u, fo) in p.arm_aim.items()}
        return m
    return frames, spec2


def limp_run(rig):
    """A hobbling run on a hurt left leg: 0.9 s a cycle (27 frames), 2.0 m (2.2 m/s). The hurt foot down only 18 % of
    the cycle and early off, the sound foot down 38 % and the step onto it long; the trunk swung over the sound side,
    the hurt leg kept stiff (little heel lift), the arms short and guarding."""
    return gait(rig, 27, Vector((0, 0, -2.0)), duty={'l': 0.18, 'r': 0.38}, phase={'l': 0.0, 'r': 0.42}, ahead=0.20,
                lift=0.08, heel=0.10, bounce=0.05, sink=0.06, lean=11.0, twist=6.0, arm_swing=18.0, arm_bend=75.0,
                side_lean=5.0, knee_out=0.2)


# The gaits a ramp moves between: (speed m/s, cycles a second, duty, ahead, lift, heel, bounce, sink, lean, twist,
# arm swing, arm bend).
GAITS = {
    'walk': (1.3, 1.0, 0.52, 0.26, 0.10, 0.08, 0.015, 0.01, 3.0, 6.0, 18.0, 15.0),   # (a short stance: the ankle stays put)
    'jog': (4.0, 1.0 / 0.70, 0.25, 0.24, 0.14, 0.30, 0.045, 0.045, 9.0, 8.0, 32.0, 82.0),
    'sprint': (6.5, 1.0 / 0.60, 0.18, 0.24, 0.26, 0.42, 0.04, 0.06, 16.0, 10.0, 55.0, 88.0),
}


def gait_ramp(rig, a, b, held=None):
    """From one gait to another in one stride (walk, jog, sprint: GAITS), the speed, the cadence, the time on the
    ground, the lean and the arms easing across. It starts as the jog and sprint cycles do (the left foot landing at
    frame 0) and ends one whole stride later at the same point of the next gait's cycle, so the cycles splice on
    either side. Its length follows from the two cadences: frames = 2 / (c0 + c1) seconds at 30 fps."""
    A, B = GAITS[a], GAITS[b]
    T = 2.0 / (A[1] + B[1])
    frames = max(8, round(T * FPS))
    T = frames / FPS
    n = rig.n
    pel0 = rig.head[n['bip01_pelvis']]
    rest_foot = {s: rig.head[n[f'bip01_{s}_foot']] for s in 'lr'}
    phase = {'l': 0.0, 'r': 0.5}
    # Speed and cadence over time, held flat before and after the ramp; integrated finely for the pelvis track P(t)
    # and the stride phase phi(t), the cadence scaled so the ramp holds exactly one stride.
    N = 2000
    t0, t1 = -1.2, T + 1.2
    ts = [t0 + (t1 - t0) * i / N for i in range(N + 1)]

    def mix(t):
        return smooth(t / T) if T > 0 else 1.0

    def param(t, i):
        return lerp(A[i], B[i], mix(t))

    raw = 0.0
    for i in range(1, N + 1):
        if 0.0 <= ts[i] <= T:
            raw += param(ts[i], 1) * (ts[i] - ts[i - 1])
    kc = 1.0 / raw
    P, PH = [0.0], [0.0]
    for i in range(1, N + 1):
        dt = ts[i] - ts[i - 1]
        P.append(P[-1] + param(ts[i], 0) * dt)
        PH.append(PH[-1] + param(ts[i], 1) * (kc if 0.0 <= ts[i] <= T else 1.0) * dt)
    i0 = min(range(N + 1), key=lambda i: abs(ts[i]))
    P0, PH0 = P[i0], PH[i0]

    def at(t, arr):
        x = (t - t0) / (t1 - t0) * N
        i = max(0, min(N - 1, int(x)))
        return lerp(arr[i] - (P0 if arr is P else PH0), arr[i + 1] - (P0 if arr is P else PH0), x - i)

    def time_of_phase(ph):
        lo, hi = 0, N
        target = ph + PH0
        while hi - lo > 1:
            mid = (lo + hi) // 2
            if PH[mid] < target:
                lo = mid
            else:
                hi = mid
        return lerp(ts[lo], ts[hi], (target - PH[lo]) / max(1e-9, PH[hi] - PH[lo]))

    def pelvis(t):
        return Vector((pel0.x, 0.0, pel0.z - at(t, P)))

    def time_of_distance(dist):
        lo, hi = 0, N
        target = dist + P0
        while hi - lo > 1:
            mid = (lo + hi) // 2
            if P[mid] < target:
                lo = mid
            else:
                hi = mid
        return lerp(ts[lo], ts[hi], (target - P[lo]) / max(1e-9, P[hi] - P[lo]))

    def stance_share(tc):
        """The share of a stride a foot that lands at tc stays down: until the pelvis has gone the stance's length on
        (duty x stride at the landing), however fast it is going by then -- a foot planted at a walk is not left
        behind as the body speeds up."""
        # (the two gaits' stance lengths blended -- blending duty and stride separately made a longer stance than either)
        length = lerp(A[2] * A[0] / A[1], B[2] * B[0] / B[1], mix(tc))
        off = time_of_distance(at(tc, P) + length)
        return max(0.08, min(0.9, at(off, PH) - at(tc, PH)))

    def landing(s, k):
        tc = time_of_phase(phase[s] + k)
        return pelvis(tc) + Vector((0, 0, -param(tc, 3))) + Vector(((-0.11 if s == 'l' else 0.11), 0.0, rest_foot[s].z - pel0.z)), tc

    def spec(f):
        t = f / FPS
        pose = Pose()
        ph = at(t, PH)
        load = 0.0
        for s in 'lr':
            u = ph - phase[s]
            k = math.floor(u)
            u -= k
            c0, tc0 = landing(s, k)
            d = stance_share(tc0)
            if u < d:
                a_ = u / d
                pos, up = c0, 0.0
                pitch = seg(a_, [(0.0, 12.0), (0.25, 0.0), (0.7, 0.0), (1.0, -28.0)])
                toe = seg(a_, [(0.6, 0.0), (1.0, 30.0)])
                load = max(load, math.sin(math.pi * a_))
            else:
                a_ = (u - d) / (1.0 - d)
                c1, tc1 = landing(s, k + 1)
                p_now = pelvis(t)
                off0 = c0 - pelvis(time_of_phase(phase[s] + k + d))
                off1 = c1 - pelvis(tc1)
                behind = Vector((off0.x, 0.0, 0.25))
                under = Vector((off1.x, 0.0, -0.05))
                hh, ll = param(t, 5), param(t, 4)
                keys = [(0.0, off0, 0.0), (0.3, behind, hh), (0.62, under, ll), (1.0, off1, 0.0)]
                for (a0, o0, h0), (a1, o1, h1) in zip(keys, keys[1:]):
                    if a_ <= a1:
                        w_ = smooth((a_ - a0) / (a1 - a0))
                        rel, up = o0.lerp(o1, w_), lerp(h0, h1, w_)
                        break
                pos = p_now + rel
                pitch = seg(a_, [(0.0, -35.0), (0.3, -45.0), (0.7, 0.0), (1.0, 12.0)])
                toe = seg(a_, [(0.0, 30.0), (0.25, 0.0)])
            pose.ankle[s] = Vector((pos.x, rest_foot[s].y + up, pos.z))
            pose.foot_rot[s] = foot_q(pitch=pitch)
            pose.toe[s] = toe
        pose.knee_out = {'l': 0.12, 'r': 0.12}
        pc = pelvis(t)
        pose.pelvis_pos = Vector((pc.x, pel0.y - param(t, 7) - param(t, 6) * load, pc.z))
        tw = param(t, 9) * math.cos(2 * math.pi * ph)
        lean = param(t, 8)
        pose.L[n['bip01_pelvis']] = eul(x=-lean * 0.3, y=-tw)
        spine(pose, rig, lean_fwd=lean * 0.7, turn=2.0 * tw)
        run_arms(pose, param(t, 10), ph, bend=param(t, 11), held=held)
        return pose
    return frames, spec


def sprint_stop(rig):
    """From the sprint to standing: 0.80 s (24 frames). The left foot lands well ahead braking (2), the body sits
    back hard, the right foot plants ahead again (9), the left steps up beside it (7-15) and he settles into a
    staggered stance; the pelvis from 6.5 m/s to still (1.55 m in all)."""
    F = 24
    n = rig.n
    pel0 = rig.head[n['bip01_pelvis']]
    w = 0.12

    def spec(f):
        pose = Pose()
        z = -seg(f, [(0, 0.0), (4, 0.72), (9, 1.25), (15, 1.52), (24, 1.55)])
        pose.pelvis_pos = Vector((0.0, pel0.y - seg(f, [(0, 0.06), (5, 0.16), (10, 0.13), (16, 0.06), (24, 0.02)]), z))
        lz = -seg(f, [(0, 0.10), (2, 0.72), (7, 0.72), (15, 1.42), (24, 1.42)]) + 0.076
        llift = (0.10 * math.sin(math.pi * f / 2.0) if f < 2 else 0.0) + 0.14 * math.sin(math.pi * max(0.0, min(1.0, (f - 7) / 8.0)))
        rz = -seg(f, [(0, -0.45), (9, 1.62), (24, 1.62)]) + 0.076
        rlift = 0.18 * math.sin(math.pi * max(0.0, min(1.0, f / 9.0))) + seg(f, [(0, 0.15), (3, 0.0)])
        pose.ankle = {'l': ground_ankle(rig, 'l', -w, lz, llift), 'r': ground_ankle(rig, 'r', w, rz, rlift)}
        pose.foot_rot = {'l': foot_q(pitch=seg(f, [(0, 12.0), (2, 18.0), (5, 0.0), (7, -20.0), (12, 5.0), (15, 0.0)])),
                         'r': foot_q(pitch=seg(f, [(0, -40.0), (6, 0.0), (9, 10.0), (13, 0.0)]))}
        pose.toe = {'l': 0.0, 'r': seg(f, [(0, 30.0), (3, 0.0)])}
        lean = seg(f, [(0, 16.0), (4, -8.0), (10, -3.0), (16, 3.0), (24, 1.0)])
        pose.L[n['bip01_pelvis']] = eul(x=-lean * 0.3, y=seg(f, [(0, 10.0), (9, 0.0)]))
        spine(pose, rig, lean_fwd=lean * 0.7, turn=seg(f, [(0, 20.0), (9, 0.0)]))
        k = seg(f, [(0, 0.0), (18, 1.0)])
        run_arms(pose, 55.0 * (1 - k), seg(f, [(0, 0.0), (6, 0.2)]), bend=lerp(88.0, 20.0, k))
        return pose
    return F, spec


def jog_lean(rig, side, held=None):
    """The jog leaning into a turn (side -1: a turn to his left, +1: to his right): the body tilted 12 degrees in, the
    feet set under it 6 cm to the inside, the head kept nearer level. The engine turns the man; the clip only leans."""
    return gait(rig, 21, Vector((0, 0, -2.8)), duty=0.25, ahead=0.24, lift=0.14, heel=0.30, bounce=0.045, sink=0.05,
                lean=9.0, twist=7.0, arm_swing=30.0, held=held, side_lean=12.0 * side, shift=0.06 * side)


def sprint_lean(rig, side, held=None):
    """The sprint leaning into a turn: 16 degrees in, the feet 8 cm to the inside."""
    return gait(rig, 18, Vector((0, 0, -3.9)), duty=0.18, ahead=0.24, lift=0.26, heel=0.42, bounce=0.04, sink=0.065,
                lean=16.0, twist=9.0, arm_swing=50.0, arm_bend=88.0, held=held, side_lean=16.0 * side, shift=0.08 * side)


# Preview camera offsets from the middle of the move (world: +Y the way he faces, +X his right, +Z up).
VIEWS = {
    'cwe_limp_walk_forward': (-4.2, 1.2, 1.3),      # from his left (the hurt side), a little ahead
    'cwe_dodge_sidestep_right': (-1.2, 4.4, 1.5),   # from in front (the attacker's view)
    'cwe_dodge_sidestep_left': (1.2, 4.4, 1.5),
    'cwe_shield_punch': (-3.6, 2.4, 1.4),           # from ahead on his left (the shield side)
    'cwe_jog_forward': (-4.4, 0.0, 1.2),            # from his left side
    'cwe_sprint_forward': (-5.0, 0.0, 1.2),
    **{f'cwe_jog_forward_{h}': (-3.2, 3.0, 1.3) for h in ('onehand', 'shield', 'twohand', 'ranged')},   # ahead on his left
    **{f'cwe_sprint_forward_{h}': (-3.6, 3.4, 1.3) for h in ('onehand', 'shield', 'twohand', 'ranged')},
    'cwe_strafe_run_right': (0.0, 5.0, 1.4),        # from in front
    'cwe_strafe_run_left': (0.0, 5.0, 1.4),
    'cwe_run_start': (-4.0, 0.5, 1.2),
    'cwe_run_stop': (-4.0, 0.5, 1.2),
    'cwe_turn_in_place_left': (-2.4, 2.8, 1.6),
    'cwe_turn_in_place_right': (2.4, 2.8, 1.6),
    'cwe_limp_walk_forward_right': (4.2, 1.2, 1.3),  # from his right (the hurt side)
    'cwe_limp_walk_severe': (-4.2, 1.2, 1.3),
    'cwe_limp_walk_severe_right': (4.2, 1.2, 1.3),
    'cwe_limp_run': (-4.6, 0.5, 1.3),
    'cwe_limp_run_right': (4.6, 0.5, 1.3),
    'cwe_walk_to_jog': (-4.4, 0.5, 1.2),
    'cwe_jog_to_walk': (-4.4, 0.5, 1.2),
    'cwe_jog_to_sprint': (-5.0, 0.5, 1.2),
    'cwe_sprint_to_jog': (-5.0, 0.5, 1.2),
    'cwe_sprint_stop': (-4.4, 1.0, 1.2),
    **{f'cwe_jog_lean_{d}{"_" + h if h else ""}': (0.0, 5.5, 1.4) for d in ('left', 'right') for h in ('', 'onehand', 'shield', 'twohand', 'ranged')},
    **{f'cwe_sprint_lean_{d}{"_" + h if h else ""}': (0.0, 6.5, 1.4) for d in ('left', 'right') for h in ('', 'onehand', 'shield', 'twohand', 'ranged')},
}

CLIPS = {
    'cwe_limp_walk_forward': lambda rig: limp_walk(rig),
    'cwe_dodge_sidestep_right': lambda rig: dodge(rig, 1),
    'cwe_dodge_sidestep_left': lambda rig: dodge(rig, -1),
    'cwe_shield_punch': lambda rig: shield_punch(rig),
    'cwe_jog_forward': lambda rig: jog(rig),
    'cwe_sprint_forward': lambda rig: sprint(rig),
    **{f'cwe_jog_forward_{h}': (lambda h: lambda rig: jog(rig, h))(h) for h in HELD},
    **{f'cwe_sprint_forward_{h}': (lambda h: lambda rig: sprint(rig, h))(h) for h in HELD},
    'cwe_strafe_run_right': lambda rig: strafe_run(rig, 1),
    'cwe_strafe_run_left': lambda rig: strafe_run(rig, -1),
    'cwe_run_start': lambda rig: run_start(rig),
    'cwe_run_stop': lambda rig: run_stop(rig),
    'cwe_turn_in_place_left': lambda rig: turn_in_place(rig, 1),
    'cwe_turn_in_place_right': lambda rig: turn_in_place(rig, -1),
    # lasting wounds: the limp on either leg, mild and severe, and the hobbling run
    'cwe_limp_walk_forward_right': lambda rig: mirrored(rig, limp_walk(rig)),
    'cwe_limp_walk_severe': lambda rig: limp_walk(rig, severe=True),
    'cwe_limp_walk_severe_right': lambda rig: mirrored(rig, limp_walk(rig, severe=True)),
    'cwe_limp_run': lambda rig: limp_run(rig),
    'cwe_limp_run_right': lambda rig: mirrored(rig, limp_run(rig)),
    # changes of pace (played from code: native has no slot for them) and the hard stop
    'cwe_walk_to_jog': lambda rig: gait_ramp(rig, 'walk', 'jog'),
    'cwe_jog_to_walk': lambda rig: gait_ramp(rig, 'jog', 'walk'),
    'cwe_jog_to_sprint': lambda rig: gait_ramp(rig, 'jog', 'sprint'),
    'cwe_sprint_to_jog': lambda rig: gait_ramp(rig, 'sprint', 'jog'),
    'cwe_sprint_stop': lambda rig: sprint_stop(rig),
    # leaning into turns, with the arms by what he holds
    **{f'cwe_jog_lean_{d}{"_" + h if h else ""}': (lambda d, h: lambda rig: jog_lean(rig, -1 if d == 'left' else 1, h or None))(d, h)
       for d in ('left', 'right') for h in ('',) + tuple(HELD)},
    **{f'cwe_sprint_lean_{d}{"_" + h if h else ""}': (lambda d, h: lambda rig: sprint_lean(rig, -1 if d == 'left' else 1, h or None))(d, h)
       for d in ('left', 'right') for h in ('',) + tuple(HELD)},
}


# ------------------------------------------------------------------------------------------------ output

def check_clip(rig, frames, spec):
    """The keys as Blender plays them back: how far each ankle is from its target (the IK and the local-key maths),
    and how low any toe or heel goes (the ground is y = 0 in armature space)."""
    arm, scene = rig.arm, bpy.context.scene
    worst, lowest, worst_at, sank = 0.0, 9.0, '-', 0.0
    for f in range(frames + 1):
        scene.frame_set(f)
        pose = spec(f)
        solve(rig, pose)   # (the targets as solved: heel-up feet turned about the ball)
        sank = max(sank, pose.sank)
        if os.environ.get('CWE_DEBUG'):
            pel = pose.pelvis_pos
            print(f'  f{f:02d} sank {pose.sank * 100:4.1f} pelvis z {pel.z:+.2f} y {pel.y:.3f} ' +
                  ' '.join(f'{s}: dz {pose.ankle[s].z - pel.z:+.2f} y {pose.ankle[s].y:.2f}' for s in sorted(pose.ankle)), flush=True)
        for s in pose.ankle:
            head = arm.pose.bones[rig.B(f'bip01_{s}_foot')].head
            err = (head - pose.ankle[s]).length
            if err > worst:
                worst, worst_at = err, f'{s} frame {f}'
            toe = arm.pose.bones[rig.B(f'bip01_{s}_toe0_{4 if s == "l" else 8}')].head
            lowest = min(lowest, head.y, toe.y)
    scene.frame_set(0)
    rest_ankle = rig.head[rig.B('bip01_l_foot')].y
    return f'ankles within {worst * 100:.1f} cm of their targets ({worst_at}), lowest joint {lowest * 100:+.1f} cm (rest ankle {rest_ankle * 100:.1f} cm), pelvis sunk up to {sank * 100:.1f} cm to reach'


def export_fbx(rig, path, name):
    """One take named after the clip (the scene's name), frames 0..end. Blender writes each bone's default transform
    from the frame current at export, so the rest pose is keyed at frame -1 (outside the baked range) and the export made
    from there: the file's skeleton is native's rest pose, the take the clip."""
    arm = rig.arm
    scene = bpy.context.scene
    for pb in arm.pose.bones:
        pb.rotation_quaternion = (1, 0, 0, 0)
        pb.keyframe_insert('rotation_quaternion', frame=-1)
        if pb.parent is None:
            pb.location = (0, 0, 0)
            pb.keyframe_insert('location', frame=-1)
    scene.name = name
    scene.frame_set(-1)
    for o in scene.objects:
        o.select_set(False)
    arm.select_set(True)
    bpy.context.view_layer.objects.active = arm
    bpy.ops.export_scene.fbx(filepath=path, use_selection=True, object_types={'ARMATURE'}, add_leaf_bones=False,
                             bake_anim=True, bake_anim_use_all_actions=False, bake_anim_use_nla_strips=False,
                             bake_anim_force_startend_keying=True, bake_anim_step=1.0, bake_anim_simplify_factor=0.0,
                             primary_bone_axis='Y', secondary_bone_axis='X', armature_nodetype='NULL')


def stand_in_body(rig):
    """Capsules from each bone's head to its child's head (a body to judge the motion on), parented to the bones."""
    arm = rig.arm
    mat = bpy.data.materials.new('body')
    mat.diffuse_color = (0.75, 0.62, 0.48, 1.0)
    made = []
    kids = {}
    for b in rig.order:
        p = rig.parent[b]
        if p:
            kids.setdefault(p, []).append(b)
    arm.data.pose_position = 'REST'   # the pieces are laid out on the rest skeleton, then follow the pose
    bpy.context.view_layer.update()
    radius = lambda b: 0.11 if 'spine' in b or 'pelvis' in b else 0.085 if 'thigh' in b else 0.06 if 'calf' in b or 'upperarm' in b else 0.045
    for b in rig.order:
        if b.endswith('notused'):
            continue
        ends = [c for c in kids.get(b, []) if not c.endswith('notused') or 'nub' in c]
        if 'clavicle' in b:
            ends = [c for c in ends if 'upperarm' in c]
        if 'pelvis' in b:
            ends = [c for c in ends if 'spine' in c]
        if not ends:
            continue
        h0 = rig.head[b]
        h1 = rig.head[ends[0]]
        if 'head_1' in b:
            h1 = h0 + Vector((0, 0.24, 0))
        if 'foot' in b:
            h1 = rig.head[ends[0]] + Vector((0, 0, -0.06))
        length = (h1 - h0).length
        if length < 0.02:
            continue
        r = 0.11 if 'head_1' in b else radius(b)
        bpy.ops.mesh.primitive_cylinder_add(vertices=12, radius=r, depth=length)
        cyl = bpy.context.active_object
        cyl.data.materials.append(mat)
        # In armature space, then into the armature object's frame.
        direction = (h1 - h0).normalized()
        q = Vector((0, 0, 1)).rotation_difference(direction)
        mw = arm.matrix_world @ Matrix.LocRotScale((h0 + h1) * 0.5, q, (1, 1, 1))
        cyl.matrix_world = mw
        bpy.ops.object.shade_smooth()
        # Parent to the bone, keeping its place.
        cyl.parent = arm
        cyl.parent_type = 'BONE'
        cyl.parent_bone = b
        cyl.matrix_world = mw
        made.append(cyl)
    arm.data.pose_position = 'POSE'
    bpy.context.view_layer.update()
    return made


def render_preview(rig, name, frames, out_dir, travel, view):
    """Workbench frames, a fixed 3/4 camera framing the whole move, a ground grid, 640x640."""
    scene = bpy.context.scene
    scene.render.engine = 'BLENDER_WORKBENCH'
    scene.display.shading.light = 'STUDIO'
    scene.display.shading.color_type = 'MATERIAL'
    scene.display.shading.show_shadows = True
    scene.render.resolution_x = scene.render.resolution_y = 640
    scene.render.image_settings.file_format = 'PNG'
    arm = rig.arm
    world = bpy.data.worlds.new('sky')
    world.color = (0.52, 0.58, 0.64)
    scene.world = world
    # Ground: a plane with half-metre lines on it (to read the root motion and foot sliding against).
    bpy.ops.mesh.primitive_plane_add(size=40)
    plane = bpy.context.active_object
    m = bpy.data.materials.new('ground')
    m.diffuse_color = (0.42, 0.44, 0.38, 1.0)
    plane.data.materials.append(m)
    bpy.ops.mesh.primitive_grid_add(x_subdivisions=21, y_subdivisions=21, size=10, location=(0, 0, 0.004))
    grid = bpy.context.active_object
    lines = bpy.data.materials.new('lines')
    lines.diffuse_color = (0.22, 0.24, 0.2, 1.0)
    grid.data.materials.append(lines)
    bpy.ops.object.modifier_add(type='WIREFRAME')
    grid.modifiers[-1].thickness = 0.02
    # Camera: world space is the armature's frame turned (Y up -> Z up, -Z forward -> +Y forward).
    centre_arm = Vector((travel.x * 0.5, 0.9, travel.z * 0.5))
    centre = arm.matrix_world @ centre_arm
    cam_data = bpy.data.cameras.new('cam')
    cam = bpy.data.objects.new('cam', cam_data)
    scene.collection.objects.link(cam)
    cam_data.lens = 40
    offset = Vector(view)
    cam.location = centre + offset
    cam.rotation_euler = (centre - cam.location).to_track_quat('-Z', 'Y').to_euler()
    scene.camera = cam
    os.makedirs(out_dir, exist_ok=True)
    for f in range(frames + 1):
        scene.frame_set(f)
        scene.render.filepath = os.path.join(out_dir, f'{f:04d}.png')
        bpy.ops.render.render(write_still=True)
    bpy.data.objects.remove(cam)


def main():
    os.makedirs(OUT, exist_ok=True)
    report = []
    for name, make in CLIPS.items():
        if ONLY and name not in ONLY:
            continue
        arm = load_skeleton()
        rig = Rig(arm)
        frames, spec = make(rig)
        key_clip(rig, name, frames, spec)
        check = check_clip(rig, frames, spec)
        # Root motion of the clip (pelvis, armature space, first frame to last).
        p0 = spec(0).pelvis_pos or rig.head[rig.B('bip01_pelvis')]
        p1 = spec(frames).pelvis_pos or p0
        travel = p1 - p0
        export_fbx(rig, os.path.join(OUT, name + '.fbx'), name)
        # The import leaves the armature object at scale 0.01 (the file's centimetres) over bones in metres: a 1.8 cm
        # man in Blender's world. The export above keeps that as it came; the preview scales him back to 1.8 m.
        arm.scale = (1.0, 1.0, 1.0)
        bpy.context.view_layer.update()
        stand_in_body(rig)
        if RENDER:
            render_preview(rig, name, frames, os.path.join(OUT, name + '_preview'), travel, VIEWS[name])
        report.append(f'{name}: {frames} frames at {FPS} fps ({frames / FPS:.2f} s), root motion '
                      f'right {travel.x:+.2f} m, up {travel.y:+.2f} m, forward {-travel.z:+.2f} m; {check}')
        print(report[-1], flush=True)
    with open(os.path.join(OUT, 'clips.txt'), 'w') as fh:
        fh.write('\n'.join(report) + '\n')


main()
