# The hare: why it crashed, what is staged, what one run must check

`wildlife_hares=0` (shipping profile and accessor default). On, today it changes nothing but a log line
(`wildlife: hare -> nothing (no cwe_hare item ...)`): there is no `cwe_hare` item until the files here are installed.
Deer and boar keep the hare's rolls whenever no hare can be shown (`Logic.HareRules`, vc14 11-30), so on is the same
as off until then. Before that fix, on with no `cwe_hare` left a third of the plain empty.

## The crash (playtest 2026-10-24 23:17:45, ~20 ms after the first hares spawned)

From `playtest_logs/playtest_20261024_2307_cwe_log.txt` (its last lines are `wildlife: hare -> cwe_hare` and the two
`hare for cell` spawns; that run's rgl log and dump are gone), the data of commit 099f2c18 and the 1.5.5 code:

1. That `cwe_hare` monster said `action_set="hare"`. 1.5.5 ships the `hare` set **commented out** in
   `Native/ModuleData/action_sets.xml` (so does Norman Armory's copy); no loaded module defines it.
2. `Mission.SpawnMonster` -> `CreateHorseAgentFromRosterElements` -> `Mission.CreateAgent(monster)` ->
   `monster.FillAnimationSystemData` takes the set from `MonsterMissionData.ActionSet`, which returns
   `MBActionSet.InvalidActionSet` (index -1) **without a check** (only `MBGlobals.GetActionSet` asserts and throws),
   and hands it to native `CreateAgentInternal`.
3. The monster's bone indices were resolved at load against that same missing set (`Monster.DeserializeBoneIndex` ->
   `MBActionSet.GetBoneIndexWithId("hare", ...)`), so every one was -1 too. The bone **names** were right: they match
   `hare_skeleton`'s 22 bones (`tools/assets/models/skeletons_dump.json`).
4. Native ticks the agent's animation the next frame on action set -1: an access violation, nothing managed can catch.

Independently, the clips that native set names (`hare_idle_1`, `hare_walk`, `hare_run`, `hare_sprint`, `hare_jump`,
`hare_death_right`, `hare_death_run`, `hare_walk_as_back`, `anim_hare_inventory`) are in no package of the game:
uncommenting native's set would not help. Native's `hare` item is commented out too (it names `Monster.hare`, which no
XML defines; such a reference is a presumed object, `IsReady` false, with no action set: the same death).

## The fix in code (`src/Gameplay/Wildlife/AnimalAssets.cs`)

- `NotSpawnable(item)`: what native's `CreateAgent` takes from the monster unchecked, checked before any animal
  spawns, native beasts included: the monster defined (`IsReady`), its action set present (the set native would get,
  from `MonsterMissionData`), its pelvis bone found on that set's skeleton. Every native animal monster names a pelvis
  bone, so no native beast is refused. `WildlifeLogic` asks it again right before `Mission.SpawnMonster`.
- `Unanimated(item)`: `NotSpawnable`, then the clips the spawn and walk need (`MBActionSet.CheckActionAnimationClipExists`
  for the stand-for-movement-data pose, stand, walk, trot, canter, fall), for our `cwe_*` animals.
- `ItemFor("hare")` is `cwe_hare` only, under `wildlife_hares`, through `Unanimated`. Never native's `hare` set or item.

So with the switch on: no `cwe_hare` -> nothing; a `cwe_hare` whose set, bones or clips are missing -> refused with a log
line, no agent. What no offline check can prove is that clips of our own play right on `hare_skeleton`: that is the run.

## Staged here (not loaded)

| File | Goes into | What |
|---|---|---|
| `action_sets.xml` | `ModuleData/action_sets.xml` | set `cwe_hare` on `hare_skeleton`, quadrupedal, laid out on native's `as_dog` (54 action types) |
| `monsters.xml` | `ModuleData/cwe_monsters.xml` | monster `cwe_hare`: the hog's full bone set on the hare's bones, heights for a 0.53 m hare |
| `items.xml` | `ModuleData/cwe_animals.xml` | item `cwe_hare`: native's `hare` mesh, `body_length=100` (native scales a mount by body_length/100) |
| `clips.tsv` | the editor import | the ten `cwe_hare_*` clips the set names |

They go in **in the same commit as the pack holding the clips**: an action set naming clips the game lacks is what
native ships commented out.

## What is left

1. **The clips.** Rebuild `hare_skeleton` from `skeletons_dump.json` the way `build_animals.py` rebuilds the hog and
   dog rigs, key the ten clips of `clips.tsv`, export engine-space FBX (axis_forward Y, axis_up Z).
2. **The editor slot.** Import as skeletal animations with Owner Skeleton `hare_skeleton` (unit m, Z-up off, meshes and
   skeletons off); make the ten clips (`makeclip.ps1`); before that, open native's `dog_walk` clip and copy how it
   stores its displacement (the quadrupedal movement system reads each pace's speed from its clip). Publish; the pack
   with the clips.
3. **Install** (one commit, with the pack): `python -I tools/anim/merge_action_xml.py tools/assets/animals/hare/action_sets.xml`,
   paste the monster into `cwe_monsters.xml` and the item into `cwe_animals.xml`; `tools/check_data.py` must report the
   ten clips' set as present.
4. **The one run** (below), then `wildlife_hares=1` in `battle_settings.shipping.txt` and the accessor default.

## The one run (wildlife_hares=1, after the install)

1. Mission start, our log: `wildlife: cwe_hare has every clip it needs` and `wildlife: hare -> cwe_hare`; no
   `is refused`. rgl log: no warning naming `cwe_hare` or a `cwe_hare_*` clip while the action sets load.
2. The first hares: ride into fields or plain at dawn (or `play:hunting`, which asks for hares among its species).
   The game is still running a minute after the first `hare for cell` lines (the 2026-10-24 crash came ~20 ms after).
3. Look at one from 10 m: it idles crouched (not frozen in the rest pose), hops when it walks, gallops when it flees and
   zigzags; about knee-high and half a metre long; feet on the ground, not floating or sunk (pelvis height, capsule).
4. Shoot one: the arrow hits (capsule), the death clip plays and the body settles; `[F]` butchers it (1 meat).
5. A lord's hunting party with hounds chases a hare (Hunters.cs); a hare runs from the player at 25 m.
6. Ride 1 km away: the hares go with their cell, no crash on removal; no long frames from them in the log.
