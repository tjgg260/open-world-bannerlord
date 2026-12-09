# R-127: birds in the valley sky

**The player moment:** I ride out of Sargot's gate at noon. Over the stubble a loose flock of rooks wheels and settles
and wheels again. Over the open field ahead a buzzard turns slow circles on still wings, then gives two or three
wingbeats. (Swallows at the brook were cut 2026-11-25 until a swallow mesh exists: section 5.)

**Pillar:** light and air ("no silence, no empty sky"). Slice: the rm89 valley (Sargot +3 km).

## 1. Sources: native first, no download

The game already has birds on a rig of their own (read 2026-11-24 from `Native/Prefabs/editor_spawnpoints.xml`,
`props_other.xml`, and the decompiled `TaleWorlds.MountAndBlade.Bird`):

| asset | what it is | used for |
|---|---|---|
| `bird_skeleton` + `crow_mesh` | a crow on the bird rig (prefabs `crow`, `crow_flying`, `crow_flying_reversed`) | rooks |
| `bird_skeleton` + `hawk_mesh` | a hawk on the same rig (prefab `hawk`) | the buzzard |
| `bird_skeleton` + `seagull` | `seagull_flying` / `_reversed` | gulls (the coast; wildlife already places some) |
| `anim_bird_crowded_flying` / `_reversed` | the flying prefabs' clip: a bird wheeling in a crowd | the rooks' wheeling |
| `anim_bird_cycle`, `anim_bird_flying`, `anim_bird_idle`, `anim_bird_landing` | the `Bird` script's flap loop, take-off, perch and landing clips | the buzzard's wingbeats and glide |
| `flow_birds_a` | a "flow" mesh: a whole far flock animated by its material | already placed by WildlifeLogic |

The native `Bird` script only plays a clip per state and moves the entity along its frame's -f at 4 m/s, so it is not
used. Ours drives the same rig and clips from plain entities. Artem's pack has `hawk_mesh_test` (a falconry prop);
native's rigged hawk is better. **No swallow exists anywhere**: until one is made (a mesh skinned to `bird_skeleton`
needs the editor, which is blocked), there are no swallows: a stand-in (`crow_mesh` at 0.4 scale, flapping fast) was
tried in vc7 and cut (section 5). Smithsonian Open Access and other CC0 portals were not searched: native covers rooks and the buzzard, and a
scanned specimen would still need rigging.

Already in the world: `WildlifeLogic` places a single `crow_flying`, `flow_birds_a` or `seagull_flying` at some spawn
spots, and `AmbientEmitters` (R-94) plays native bird beds (`birds_forest`, `distant_birds`, `birds_lake`,
`birds_coastal`). This work adds flocks and the buzzard; it does not touch either.

## 2. Design (`Gameplay/Wildlife/SkyBirds.cs`, switch `sky_birds`, default 0)

- **Rooks:** up to 3 flocks of 9-14, each 14-30 m over open plain (`TerrainType.Plain`, dry) within 600 m of a
  village. That is where a village's fields are: placed by the land's data, not by hand. Each bird plays the native
  wheeling clip (alternately forward and reversed) at its own phase and speed (0.85-1.15) from a still frame, so a flock
  costs no CPU. By day (after 06:30, before 20:00, not dark) and out of heavy rain.
- **Buzzard:** one, by day, circling 45-70 m wide and 40-65 m up over open plain, placed 220-450 m from the player,
  8.5 m/s, banked 0.2 rad. It glides on held wings (the flap clip stopped at `GlidePhase` 0.32: wings out in vc7's
  zoomed shot), with 1.2-2.2 s of wingbeats every 10-22 s. Its circle drifts slowly. One `SetGlobalFrame` a tick.
  (Until 11-25: 60-90 m wide, 70-110 m up, 350-700 m out; section 5.)
- **Never in view:** placed and taken away only outside the player's forward cone (dot < 0.25) or far off. Flocks go
  past 1 km, the buzzard past 1.3 km.
- **Budget:** managed every 2 s (one placement a call at most). The tick is timed and logged every 60 s ("sky birds:
  ..."); the target is under 0.2 ms mean. Memory: one rig and mesh copy per bird, at most about 50 small entities.

## 3. Proof

- Offline: profile check, compile in a queue slot, unit tests.
- One run, the hunting-free word `skybirds` (`play:skybirds`, Sim rm89vc5). At noon on open plain outside Sargot's gate
  it shoots `sky_rooks`, `sky_rooks_wide`, `sky_buzzard` (zoomed, twice 3 s apart: glide and flap), `sky_buzzard_wide`
  and `sky_swallows`. It logs the clips' lengths and checks the tick under 0.2 ms over 30 s with everything flying.
  - Run 20261125_021713 (vc6) was void. The camera sat in the player's head and filmed the cloak in five shots, and
    the swallows (1,055 m off) were dropped by Manage's 450 m rule 2 s after they were placed.
  - Since then (9d082672 and the next commit):
    - the test holds its birds (`SkyBirds.Hold`);
    - each shot puts the player 6 m behind a free camera, as the pair shots do, and sets the camera again just
      before the picture;
    - each shot's step FAILS unless its bird is inside the view and no ray from the eye hits terrain or an entity first.
- Then the R1 ride with `sky_birds=1` for "something every 60-90 s" and the frame windows, batched into the daily build.

## 4. Risks and what retires them

- The wheeling clip may carry root motion whose circle is too wide or too tight for a flock: the `sky_rooks` pictures.
- Which way the rig faces, and the bank's sign (ours assumes the native rule, flying along -f): the buzzard pictures.
- The glide phase may not be wings-out: the two buzzard shots, then tune `GlidePhase`.
- The crow stand-in may not read as a swallow: it didn't (section 5), so the swallows were cut.
- Rook caws and the buzzard's mew: no native event found by name yet (the FMOD strings bank is compressed). Artem's
  pack has eagle screams (the companion's gate applies). Until then the flocks rely on the existing bird beds.

## 5. vc7's pictures (run 20261125_095515, 2026-11-25) and the one tuning round

Every shot step passed (11 of 11 rooks, the buzzard, 2 of 7 swallows in view), tick 0.015 ms mean, 0.05 ms worst over
614 frames. Pictures: fb2's `rm89vc7\birds_shots`.

- **Rooks: keep.** A loose flock of dark corvid shapes over the wheat, wings at different phases, ~6-10 px each at
  90 m in a 1600 px picture. It reads as a flock wheeling at a glance.
- **Buzzard: lowered.** Zoomed, it is a brown raptor on spread wings, banked, so the facing, bank and glide phase are
  right. hawk_mesh spans ~1.1 m (about 50 px at 12 deg, 166 m off), a buzzard's size. But at 101 m up and 166 m off,
  the wide shot showed a speck of a few pixels (0.38 deg). Now 40-65 m up, 45-70 m wide, placed 220-450 m out. The
  test's wide shot waits for the near half of the circle and FAILS under 0.4 deg (~11 px at 60 deg; a real buzzard
  150 m off spans ~0.46).
- **Swallows: cut.** The stand-in at a few metres is plainly a crow (broad fingered wings, feet hanging), and the
  ones 25 m off vanish against dark water. A stand-in that reads as the wrong bird is weirdness, not polish. The
  switch `sky_birds_swallows` and its code are removed (git history keeps them: 75b9d0c1). They return with a real
  swallow mesh on `bird_skeleton`, which needs the editor (wishlist).

Next: one `play:skybirds` in a batch for the lowered buzzard, then the R1 ride with `sky_birds=1`.

## Not checked

- The lowered buzzard in a game.
- Sound: no rook caw or buzzard mew yet (section 4).
- How far the birds' LODs hold up past ~200 m.
