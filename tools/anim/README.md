# New combat animations: clips made by script

This is how the moves in `tools/design/COMBAT.md` §3 get made without a mocap studio or downloads. The clips are keyframed
by a script on the game's own skeleton (Blender 4.4, headless). The Modding Kit editor imports them, which is the one
click the user does (`tools/assets/EDITOR_IMPORT_GUIDE.md`, "Animations"). Then they are played from code by name.

| Clip | Length | Root motion | What |
|---|---|---|---|
| `cwe_limp_walk_forward` | 1.40 s, 42 frames, a loop | 1.30 m forward (0.93 m/s) | the left leg hurt: a short, stiff-kneed stance on it, the trunk leaning over it, a hip hike to swing it round; a long stance and a quick step on the sound leg; the left hand held near the hip |
| `cwe_dodge_sidestep_right` / `_left` | 0.80 s, 24 frames | 0.85 m to the side, 0.08 m back | from a guard: a dip (0-3), the near foot out (lands 9), the body slung over it, leaning in and the head pulled off the line (7-10), the far foot following (lands 12), the guard settled (24) |
| `cwe_shield_punch` | 1.00 s, 30 frames | 0.28 m forward | shield on the left arm: chamber (0-8: the shield drawn to the chest, shoulders turned), drive (8-14: a step in on the left foot, hips and shoulders through, the arm thrown out at chest height, **impact at 13**), recovery (14-30: the back foot slides up, the guard is back) |

Movement (for `claude/movement`'s sprint and `move_anims`):

| Clip | Length | Root motion | What |
|---|---|---|---|
| `cwe_jog_forward` (+ `_onehand`, `_shield`, `_twohand`, `_ranged`) | 0.70 s, 21 frames, a loop | 2.8 m (4.0 m/s) | a jog: feet down 25 % of the time, the heel kicked up behind, a light lean, arms swinging against the legs; the variants keep the arms on what the man holds (a blade carried low, a shield across the body, a two-hander or polearm across the front, a bow low in the left hand) with a bob in time |
| `cwe_sprint_forward` (+ the same four) | 0.60 s, 18 frames, a loop | 3.9 m (6.5 m/s) | a sprint: feet down 18 % of the time, a strong lean, the heel high and the knee driven up, a big arm swing |
| `cwe_strafe_run_right` / `_left` | 0.50 s, 15 frames, a loop | 1.5 m to the side (3.0 m/s) | a running strafe facing ahead: a side gallop, the lead foot down then the trail foot beside it, then both off the ground |
| `cwe_run_start` | 0.53 s, 16 frames | 1.25 m, from still to ~4 m/s | a dip and a lean, the left foot out (lands 7), the right through (lands 14) as the left leaves: into the jog |
| `cwe_run_stop` | 0.60 s, 18 frames | 0.78 m, from ~3.5 m/s to still | a braking step (left, 2), the body sitting back, the right planted ahead (8), a settle into a staggered stance |
| `cwe_turn_in_place_left` / `_right` | 0.80 s, 24 frames | none (a 90 degree turn of the pelvis) | the head and shoulders lead, the pelvis follows, the near foot pivots (2-10), the far foot steps round (8-18) |

Changes of pace, leans and lasting wounds:

| Clip | Length | Root motion | What |
|---|---|---|---|
| `cwe_walk_to_jog`, `cwe_jog_to_walk` | 0.83 s, 25 frames | 2.2 m | one stride easing from one gait to the other: speed, cadence, time on the ground, lean and arms. They start as the cycles do (left foot down at frame 0) and end at the same point of the other gait's cycle, so they splice on both sides |
| `cwe_jog_to_sprint`, `cwe_sprint_to_jog` | 0.63 s, 19 frames | 3.3 m | the same between the jog and the sprint |
| `cwe_sprint_stop` | 0.80 s, 24 frames | 1.55 m, from 6.5 m/s to still | a hard stop: the left foot braking well ahead, the body sitting back, the right planted, the left stepping up, a settle |
| `cwe_jog_lean_left` / `_right` (+ the four held versions) | 0.70 s, a loop | 2.8 m | the jog leaning 12 degrees into a turn, the feet 6 cm to the inside (the engine turns the man; the clip leans) |
| `cwe_sprint_lean_left` / `_right` (+ the four) | 0.60 s, a loop | 3.9 m | the sprint leaning 16 degrees, the feet 8 cm in |
| `cwe_limp_walk_forward_right` | 1.40 s, a loop | 1.3 m | the limp on the right leg (the left one mirrored) |
| `cwe_limp_walk_severe` / `_right` | 1.80 s, 54 frames, a loop | 1.0 m (0.56 m/s) | the leg barely bearing weight: a shorter stance on it, the trunk thrown further over, the foot dragged, the hand pressed to the thigh |
| `cwe_limp_run` / `_right` | 0.90 s, 27 frames, a loop | 2.0 m (2.2 m/s) | a hobbling run: the hurt foot down 18 % of the cycle, the sound one 38 %, the hurt leg stiff |

The transitions come from `gait_ramp()`. It integrates a speed and a cadence that ease from one gait to the other,
scaled so the ramp holds exactly one stride. A foot stays down until the pelvis has gone the stance's length, and
that length is blended between the two gaits. A foot planted at a walk is therefore not left behind as the body
speeds up; blending duty and stride separately had made the stance longer than either gait's. `mirrored()` flips any
clip left for right: the bones swap sides with their rotations reflected, and the targets and root motion flip.

The runs come from one generator, `gait()`: a pelvis track, a contact phase per foot, the planted foot held while
the pelvis passes over it, and the swing laid out against the pelvis so it stays within the leg's reach (lift-off,
heel tucked up behind, knee drive, landing). On top of that: a bounce, the pelvis twisting against the shoulders,
and running arms or held ones (`HELD`).

Previews (a stand-in body on the skeleton, a half-metre grid, frame numbers burnt in) are in `previews/`: one `.mp4`
per clip (played three times) and one `.gif` (looping). `previews/clips.txt` holds the script's own checks for each
clip.

## The skeleton

`modding_resources/skeletons/human_skeleton.fbx` ships with the game, so nothing is downloaded. Blender reads it as:

- one armature, `bip01_notused`, with 31 bones; `bip01_pelvis_0` is the root.
- Each leg: `thigh → calf → foot → toe0 → nub`.
- The spine: `spine → spine1 → spine2 → neck → head → nub`.
- Each arm, off `spine2`: `clavicle → upperarm_twist → upperarm_twist1 → foretwist → foretwist1 → hand → finger0`.
- Armature space is Y up. The man faces -Z and his right is +X. He stands 1.80 m tall in an A-pose, with the pelvis at
  0.915 m and the ankles at 0.093 m. A leg is 0.83 m from hip to ankle (thigh 0.418 m, calf 0.410 m), nearly straight
  at rest.
- The armature object sits at scale 0.01 with a 90° X rotation (the file is in centimetres). The bones are in metres,
  so Blender's world shows a 1.8 cm man. The export keeps that as it came; the previews scale him to 1.8 m.

## How the clips are made (`make_clips.py`)

```
blender -b --factory-startup -P make_clips.py -- <human_skeleton.fbx> <out_dir> [clip ...] [--no-render]
python make_previews.py <out_dir> previews
```

- **Posing.** Each bone's pose is a rotation in armature axes, relative to its parent as if the parent were at rest. The
  posed delta is `D = D_parent · L`, and the key Blender stores is `R_rest⁻¹ · L · R_rest`. No constraints are used, so
  the keys are exactly what the engine gets.
- **Legs** are two-bone IK to ankle targets on the ground, with the knee pole forward:
  - a planted foot stays planted while the pelvis carries the root motion;
  - a foot pitched heel-up turns about the ball, so the ankle rises instead of the toes going under;
  - the pelvis sinks just enough for each ankle to be in reach (the leg is nearly straight at rest).
- **Arms** aim the upper arm and the forearm at directions, with the twist following the parent.
- **Root motion** is the translation of `bip01_pelvis_0`, as native clips move their root. The flag on the clip and on
  the action decides whether the engine moves the agent with it.
- **Export.** Every frame is keyed at 30 fps, frames 0..N, one take per file named after the clip. Blender writes a
  bone's default transform from the frame current at export, so the rest pose is keyed at frame -1 and the export is
  made from there. The file's skeleton is then the native rest pose exactly; re-importing the file shows the same 31
  names, the same rest and the same posed frames.
- **Checks**, printed per clip into `clips.txt`:
  - each ankle within 0.0 cm of its target as Blender plays the keys back;
  - the lowest joint at -0.2 cm, where native's rest toe is;
  - how far the pelvis had to sink to reach (5 cm in the limp at double support, none elsewhere);
  - the root motion.

## How they're played (`Gameplay/Combat/CombatAnims.cs`)

- `make_action_xml.py` writes `CalradiaWorldEngine/AnimData/ModuleData/action_types.xml` and `action_sets.xml`, and
  checks every native action code it names against native's `action_types.xml` (58 codes).
  - `action_types.xml` holds our 50 action codes (`act_cwe_*`). They have no action type, because they are played
    from code.
  - `action_sets.xml` adds, in `as_human_warrior` and `as_human_female_warrior`, each action and its clip. It also
    adds 10 derived sets (`base_set`, one level, as native's own derived sets do), each with a female twin:
    - `as_human_warrior_cwe_limp` and `_limp_right`: every forward walk (all held-weapon variants, both stances)
      plays the limp on that leg, and every forward run plays the hobble;
    - `_limp_severe` and `_limp_severe_right`: walks and runs both play the severe limp;
    - `as_human_warrior_cwe_move`: every forward run plays the jog whose arms match what the man holds; the unarmed
      runs to the side play the running strafes, and the unarmed turn on the spot plays the turn (native has one
      `rotate` slot, so the left turn; which way the engine plays it is still to be seen);
    - `as_human_warrior_cwe_sprint`: as `_cwe_move`, with the forward runs playing the sprint;
    - `_lean_left`, `_lean_right`, `_sprint_lean_left`, `_sprint_lean_right`: as `_cwe_move` or `_cwe_sprint`, with
      the forward runs leaning into the turn.
  - The movement sets (`movement_sets.xml`) name these same action codes, so they need no change. Native has no slot
    for starts, stops or changes of pace (its movement modes are walk, run, crouch walk/run, swim and dive), so those
    clips are for code to play (`move_transitions`).
- Both XML files stay out of the module's `ModuleData` until the editor import is done (guide, "Animations").
- `CombatAnims.Play(agent, "act_cwe_shield_punch")`:
  - plays the shield punch on channel 1, like native's weapon actions; the dodges play on channel 0, like native's
    full-body actions;
  - each action code is made once (`ActionIndexCache.Create`);
  - nothing happens (it returns false) unless `MBActionSet.CheckActionAnimationClipExists` finds the clip in the
    agent's set, so the code is safe before the import.
  - `Progress` and `ShieldPunchHit` (13/30) let combat code land its own blow at the impact frame.
- `CombatAnims.SetLimp(agent, on)` swaps the action set with `Monster.FillAnimationSystemData` +
  `Agent.SetActionSet`, the way `Mission.SpawnAgent` sets one, and restores the man's own set afterwards.
  - `CombatMechanics` calls it after each stat refresh when `combat_anims=1` and `combat_injuries=1`: a leg wound of
    0.3 or more, or health under 30 %, means the man limps.
- `play:anims` (`AutoTestAnims`):
  - records native's reference clips in the player's set (length, root motion, flags): shield bash, kick, the unarmed
    and shield walks, the staggers;
  - before the import, it checks that nothing of ours plays;
  - after it, it checks each clip's length against the table above, that each plays, the dodge's root motion, and the
    limp set going on and off.

## The 360-degree swings in the editor (2026-10-25)

The twelve swing animations (`make_swings.py`, `AssetSources/cwe_anims_swings`) are imported as skeleton animations
(owner skeleton `human_skeleton`; the files are in TaleWorlds' human_skeleton.fbx convention, so "Convert to unit: cm"
and "Convert to Z-up" on, animations only; `tools/assets/editor/README.md`) and carry the 24 clip entries COMBAT.md
9.4 asks for, `cwe_{ready,release,blocked}_swing_{045,135,225,315}{a,b}_1h`, which `swing_previews/swing_actions.xml`
names. They ship in `CalradiaWorldEngine/AssetPackages/pack0.tpac` with the animals. In the editor's Model Viewer the
human plays them in native's orientation (compared side by side with `release_slashright_1h`).

Each entry's values mirror native's one-handed anchor clips (read in the editor's clip inspector):

| stage | frames (30 fps) | duration | param 1 | priority | step X | sound | blend in / out | flags |
|---|---|---|---|---|---|---|---|---|
| ready | 0-12 | 0.40 s | 0 | 10 | -1 | | 0.30 / 0.00 | client_prediction, enforce_root_rotation, enable_hand_spring_ik, allow_head_movement, affected_by_movement |
| release | 0-10 | 0.333 s | 0.277 | 10 | 0.2 | `event:/mission/combat/swing/med` | 0.15 / 0.15 (native 0.30 / 0.20 on 1.1 s: the editor wants blend in + out within the clip) | client_prediction, enforce_root_rotation |
| blocked | 0-15 | 0.50 s | 0 | 15 | -1 | | 0.08 / 0.20 | client_prediction, enforce_root_rotation, affected_by_movement |

- **Blends with**: the a copy the native anchor below, the b copy the one above, stage for stage (`act_<stage>_<anchor>_1h`
  and the clip `<stage>_<anchor>_1h`): 045 slashright / overswing, 135 overswing / slashleft, 225 slashleft / thrust,
  315 thrust / slashright.
- **Combat parameter id**: ready `1h_others` (as native's ready clips but the overhead's `1h_up`); release and blocked
  by the cut's side, `onehanded_right` for 045 and 315, `onehanded_left` for 135 and 225 (the a and b copies the same).
- Hand poses 3 / 3 as native's. Param 1 of a native release is 0.80-1.02 s of its 1.1 s (0.73-0.93 of it); ours is
  0.277 s, 0.83 of 0.333 s. What it marks is not documented; the Combat lane tunes it, and the ready clips' cyclic flag
  (native's ready clips are loops of a long "ready continue" take; ours are one-shot guard-to-cocked, held at the end),
  in the clip inspector.
- Not imported: the 50 movement and combat clips of `AssetSources/cwe_anims_combat` (jog, sprint, dodge, limp...): the
  same route, their action XML in `AnimData/ModuleData`.

### Two-handed and polearm swings

`make_swings.py` takes a class (`1h`, `2h`, `staff`; all three if none is named) and writes 12 animations per class,
`cwe_{ready,release,blocked}_swing_{045,135,225,315}_{cls}`, with `swing_actions_{cls}.xml` naming their 40 actions
(`act_{stage}_swing_{anchor}{a|b}_{cls}`, the quick copies included). `merge_action_xml.py <dir>` adds any of those not
yet in `ModuleData/action_types.xml` and `action_sets.xml` (as_human_warrior), with the pack that has their clips.
It merges `AnimData/ModuleData` (the 50 moves and their derived sets) the same way.

| class | arc radius | blade | frames ready / release / blocked | contact | trunk turn | grip |
|---|---|---|---|---|---|---|
| 1h | 0.50 m | 0.85 m | 12 / 10 / 15 | 5 | 32 deg | right hand only |
| 2h | 0.58 m | 1.10 m | 14 / 12 / 16 | 6 | 40 deg | left hand 13 cm below the right on the hilt |
| staff | 0.26 m | 2.00 m | 14 / 12 / 16 | 6 | 36 deg | hands 50 cm apart about the arc point, the haft along the swing |

- The left hand is an IK target of its own. It reaches its grip within 9 cm on the two-hander and within 20 cm on the
  staff at the ends of the arc (`swing_previews/swings.txt`). Whether the engine's hand IK (`enable_hand_spring_ik`,
  set on native's ready clips) closes that gap is to be seen in the game.
- The editor entries mirror native's `{ready,release,blocked}_{slashright,overswing,slashleft,thrust}_{2h,staff}`, as
  the 1h ones mirror native's 1h (partners `act_<stage>_<anchor>_{2h,staff}`). The release blends are fitted to 0.4 s.

## The horseback one-handed swings (for the next editor import)

The playtest of 2026-10-25 showed the user swinging mostly from the saddle, where every 360 swing fell back to native's
(no `_horseback` clips). `make_swings.py --horseback` makes the mounted set the same way:

```
blender -b --factory-startup -P make_swings.py -- <make_clips.py> <human_skeleton.fbx> <out_dir> --horseback
python make_previews.py <out_dir> swing_previews_horseback
```

- The twelve animations are in `AssetSources/cwe_anims_swings_horseback`, `cwe_{ready,release,blocked}_swing_{045,135,225,315}_1h_horseback`.
  The previews and the script's checks (`swings.txt`) are in `swing_previews_horseback/`.
- The rider sits: the pelvis still at its rest height, the thighs forward and out, the knees bent and out, the feet
  0.60 m below the hips. The arc is 0.58 m (0.50 on foot), its centre 0.10 m lower and 0.06 m further out on the sword
  side, and the trunk turns 44 degrees (32 on foot). Channel 1, where the swings play, is the upper body.
- **Import**: the same route and the same values as the foot set above: animations only, cm, Z-up, owner skeleton
  `human_skeleton`, the same frames, durations, priorities, blends, flags and hand poses. That makes 24 clip entries,
  `cwe_{ready,release,blocked}_swing_{045,135,225,315}{a,b}_1h_horseback`, two per animation.
- **Blends with** native's mounted one-handed anchors, stage for stage (`<stage>` = ready / release / blocked):
  - 045: a with `<stage>_slash_horseback_right`, b with `<stage>_overswing_horseback`;
  - 135: a with `<stage>_overswing_horseback`, b with `<stage>_slash_horseback_left`;
  - 225: a with `<stage>_slash_horseback_left`, b with `<stage>_thrust_1h_horseback`;
  - 315: a with `<stage>_thrust_1h_horseback`, b with `<stage>_slash_horseback_right`.
- **Combat parameter ids**: as those native clips have them (read in the clip inspector), by the cut's side as on foot.
- Their 40 actions, `act_{ready,release,quick_release,blocked,quick_blocked}_swing_{anchor}{a|b}_1h_horseback`, are in
  `swing_previews_horseback/swing_actions.xml`, and on the branch `claude/combat-horseback-xml` merged into
  `ModuleData/action_types.xml` / `action_sets.xml`. That branch goes to main only once the pack carries the clips.
  `CombatMechanics` already asks for these names on a horse (`cwe_combat_clips.txt`'s `{mount}`).
- Not seen on a horse: whether the engine lets these clips' legs through on channel 1, and whether native's mounted
  rider sits with the pelvis at this height.
- Parked with the two-handed and polearm sets (the coordinator, 2026-10-25). `tools/assets/editor/makeclip.ps1 -Mount horseback`
  makes the 24 entries when they are wanted.

## Not done yet, and known limits

- **Not seen in the game.** The editor import is the user's click. The editor's labels in the guide come from its
  strings, not from a screen.
- **Root-motion flag at import.** `play:anims` checks that the dodge actually moves the man. If it doesn't, the clip's
  flag needs setting in the editor, or the play needs `AnimFlags.anf_displace_position`.
- **Held-weapon variants** exist for the forward jog and sprint and their leans only. The changes of pace, the starts
  and the stops are unarmed only. The strafes and the turn are unarmed only, so
  armed men keep native's.
- **No props in the previews.** The held variants show the arms' hold without the weapon in hand.
- **The limp's arms.** Its arm swing replaces the walk's arm pose for armed men too. In a fight the guard and attack
  actions (channel 1) hold the arms over it, but walking with a weapon out of a fight shows the limp's arms. The fix is
  per-weapon variants: the same legs, with the arms of a held pose.
- **Native timings.** The XML holds no clip lengths, and `prebaked_animations.xml` only lists key frames per bone. So
  native's real lengths come from the running game: `play:anims` records them, and `make_clips.py` gets adjusted if a
  move is off native's pace. The limp's 1.4 s cycle is set against native's walk, about 1.0-1.1 s for two steps
  judging by the toe keys of `walk_forward_unarmed` in prebaked_animations.xml (right toe frames 3-5, left 18-25).
- Next moves from COMBAT.md §3.2 use the same script: a stagger, a roll, grapples and throws (two-man clips, the pair
  aligned in code), half-swording, climbing, swimming. Each is a new function in `make_clips.py`.
