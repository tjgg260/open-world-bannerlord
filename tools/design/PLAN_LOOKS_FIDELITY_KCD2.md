# Open World Bannerlord: the plan for looks, native fidelity and a Kingdom Come 2 countryside

Written 2026-10-22 from the planning prompt in tools/handoff/fable-planning-prompt.md, after reading GAMEPLAY_PLAN.md,
WORLD_ARCHITECTURE_V2.md, every lane handoff, the memory notes, the runtime (CalradiaWorldEngine/src) and the builder
(tools/world), the latest run logs and the deployed module. No code was written. Dates assume the usage reset on
2026-10-24 13:00; "day 1" is 2026-10-24.

The user's priorities, in order: (1) a world that looks amazing at a steady 60 fps at the highest graphics
settings; (2) native fidelity everywhere, seamlessly; (3) a Kingdom Come 2 countryside with lots to do. Standing
decisions: physical-first, real-time, vanilla plus War Sails, realistic horse speed, Harmony allowed, engine patches
in place and switchable. New assets of our own (animals, buildings, objects) are allowed (user, 2026-10-22); the
plan still prefers native pieces where they exist, because they are what "looks like Bannerlord" means.

---

## 0. The honest assessment: what has been done wrong

The user asked for this plainly, so here it is plainly. The engineering is strong: the engine reverse-engineering,
the in-place patches (agent cap, allocators, flora, navmesh import, terrain nodes), the streaming world and the
incremental builder are real achievements, and nothing below says to throw them away. The problems are in what was
built first, what was treated as fixed, and how success was judged.

1. **Breadth before the first ten minutes.** In about two weeks the project produced ~1,400 commits, ~98,000 lines of
   C# in 360 files, 80+ branches and a 2,800-line plan, covering sieges, naval battles, portage, ambushes, a quest
   scroll, knowledge dialogue, executions, festivals, 360-degree strikes, photo mode and more. Much of it is
   "compiled, not yet run". Meanwhile the thing a player meets in the first ten minutes (the ground under the town,
   the light, buildings that flicker, crowds that stand) stayed wrong until the user said "feels kinda crap". A game's
   feel is set by its first ten minutes, and that is where the least fidelity work went. The brief asked for breadth
   ("build everything, backlog and wishlist included", "all defaults", "I like them all"), so this is as much the
   direction as the sessions, but it is the first thing to change: for two weeks, nothing new lands that the
   reference loop (section 6) does not need.

2. **Nobody measured against native.** Every lane judged itself by its own automated test passing (walkable, no
   crash, frame time). No session ever put our Epicrotea next to native's empire_town_g from the same camera at the
   same hour. The fidelity bar the user set ("identical or better up close") has never had an acceptance test. The
   lanes could not see what the user saw. Section 6 makes the side-by-side pair the acceptance test for every visual
   change, taken automatically before each playtest.

3. **The world terrain was asked to carry the towns' ground, and it never could.** The engine has one terrain per
   scene, equal-size nodes, heights at one level per node and all layer weights in a single D3D11 texture array of at
   most 2,048 equal slices. On 52 km that means 12.7 m heights (3.2 m in the promoted ring) and 6.4 m material texels
   with a 16-role palette, against native towns' 1 m heights, ~1.6 m texels and dozens of hand-painted layers. This
   limit was found on 2026-10-12 (memory terrain-scale-limits: "detail near the player comes from props, flora and
   decals"), yet weeks then went into stamping, despiking, clutter lifts, slope cones and 34 world builds to make
   the terrain approximate what it cannot hold. The fine-height ring (built, data deployed, proven in game on
   2026-10-21, still off) fixes the heights. It does not touch the materials, and the materials are the larger half of
   "the ground looks wrong". Section 2 proposes the route around the limit: each settlement's own ground as streamed
   decal plates over the fine terrain, the way native scenes already lay road decals and outer meshes.

4. **The light is the strategic map's.** The AtmosphereDirector samples the campaign_map interpolated atmosphere,
   the curves tuned for the top-down strategic view. A native town visit uses the campaign weather plus the
   culture's semicloudy_<culture> curves and the scene's own fog and colour grade. The measured saturation gap
   (0.24 against native's 0.37, NATIVE_GROUND_DESIGN section 8) is this. It is cheap to fix and nobody owned it.

5. **Seven lanes queued on one game.** Runs of 20-75 minutes, queues 3-4 hours deep, 276-commit integration
   branches, merge conflicts, world re-cuts under running tests, measurements invalidated by stale module copies and
   machine noise. Most of the fortnight's wall-clock went to waiting and reruns, not to the game. The user's switch
   to playtest-driven work on 2026-10-21 was right. Section 6 keeps it, and gives every session a visible outcome to
   own instead of a subsystem.

6. **The deployed game is a patchwork of switches nobody tuned as a whole.** Dozens of battle_settings flags, many
   off by default (terrain_ring, fades, occlusion, atmosphere pieces S2-S6, wildlife, roadside life), decided one lane
   at a time. There is no single "this is the game" profile. Phase 0 makes one.

7. **The plan document is a changelog.** GAMEPLAY_PLAN.md is where history goes; a new session cannot tell from it
   what is deployed, what is on, and what the user has judged. A short STATE.md (what is deployed, what is on, what
   passed the user's eye, what is next) fixes that in an hour.

What is right and should not change: the one-scene architecture (the only way to no loading screens), the
streaming design (World Architecture v2 parts 1, 4 and 5), the in-place engine patch discipline, the incremental
builder, the physical-first and real-time decisions, and the move to the user's eyes as the judge.

---

## 1. Gap analysis per pillar, ranked by how much it hurts the feel

### Pillar 1: looks and fps

| # | Gap | What native has | What we have | Hurts |
|---|---|---|---|---|
| 1 | Town and village ground materials | per-scene hand-painted layers, ~1.6 m texels, a dozen textures, worn paths | 6.4 m texels, 16 shared roles, one "settlement soil" inside walls | most: visible in every step of every town |
| 2 | Ground heights under settlements | 1 m heights | 12.7 m grid stamped (fine ring at 3.2 m built, off) | sunk buildings, bridge steps, floating props |
| 3 | Light, fog, colour grade | culture curves at the hour, scene fog start, colour grade by weather and season, baked GI (prt_data.bin) | campaign_map curves, one global fog, no colour grade outdoors, no GI | the washed, hazy look in every shot |
| 4 | Flicker and pop | none | buildings and walls flicker in towns (cause not yet bisected), alpha-tested materials pop at the fade's end, stand-ins at 28x | breaks the illusion at once |
| 5 | Stale baked light | per-scene probes and static shadows match the scene's hour | envmap and static terrain shadows from the load hour under a moving sun | wrong at dusk and dawn |
| 6 | Frame | native town scenes on this laptop: to be measured (the ceiling) | gate 17-18 ms GPU-bound by grass, countryside 10-12 ms, 30 fps dips while a big town streams, 60-95 ms grass rebuilds over 6-8 frames | the "not smooth" feel |
| 7 | Water | authored water bodies, flow maps, shore foam | flat Clear Puddle planes in carved trenches, faceted 12.7 m banks, white sea at ships | rivers read as fake |
| 8 | Skyline | n/a (one scene) | the campaign map's model at 28x as the far stand-in | blobby towns at 1.5-2.5 km |

### Pillar 2: native fidelity, seamlessly

| # | Gap | Hurts |
|---|---|---|
| 1 | Nobody works: the bake dropped AnimationPoint, UsablePlace and Chair scripts, so the cast stands or strolls (6,982 work spots in the world's spot table carry their own animations) | crowds look staged |
| 2 | Guards stand instead of patrolling; door guards and bribes now native (done 2026-10-21) | fixed in part |
| 3 | Battles fight on the bland world ground, not on hand-made battle terrains | every battle |
| 4 | Doorways: stills by default; the live view works opt-in (2026-10-22) | each door |
| 5 | No per-region ambient sound and music (built on claude/sound-camera, off) | quiet world |
| 6 | Sieges rough (ladders trickle, inner gate); sea battles' crews not yet seen fighting | the set pieces |
| 7 | Interiors: pockets work; lighting and casts spot-checked only in Epicrotea | other cultures unknown |

### Pillar 3: the Kingdom Come 2 countryside

Scale first, because it decides the method: Calradia's walkable world is ~52 x 52 km, about a hundred times the area
of Kingdom Come 2's maps, which are hand-dressed. Our countryside can only be procedural, built from native scenes,
with hand-picked set pieces at the few hundred spots players actually pass. That is the honest ceiling, and it is
enough if the procedural rules are good.

| # | Gap | What we have | Hurts |
|---|---|---|---|
| 1 | Relief | the campaign map's heightmap at 20x: smooth, no banks, gullies, hollows or outcrops | the land feels like a golf course |
| 2 | Forests | near tier at native density of our painted forest (coarse blobs from Main_map flora.bin), far tier at 18% density; no undergrowth, clearings, edge structure | not walkable forests, thin horizons |
| 3 | Rivers | carved 40-60 m channels with flat planes; reeds and bank stones in the pilot only; 25 bridges; fords as causeways | pretty from afar, wrong up close |
| 4 | Roads | painted wear corridors at 6.4 m, native road decals only within 350 m of towns, no verges, signposts, fences, milestones | the hierarchy exists in data, not in the eye |
| 5 | Work sites and scenery | 2 pilot sites; 780 wilderness sites sited (inns, towers, ruins, shrines) but mostly unbuilt | nothing to stop for |
| 6 | Things to do | built and off: roadside happenings, jobs and notice boards, fishing, tavern games, festivals, wildlife (native tier), hideouts occupied; working: crime and law, recognition, camps and rest, hunting of nothing (no deer, boar or wolf in native) | the road is empty between fights |
| 7 | Travellers and reactions | parties at full size near the player (done); no pilgrims, carters, messengers on the road unless a happening | few people met |

---

## 2. The fidelity strategy

The question is how to get native-identical ground, light, atmosphere, LOD and detail at every settlement and battle
while staying one seamless scene. The four options from the prompt, weighed against the engine facts:

**(a) The fine-height ring.** Built (TerrainRing.cs, TerrainLod.cs), data deployed for all 206 land nodes
(terrain_fine_cwe_naval_full, level 10, 3.18 m), proven in run 20261021_175404: 9 nodes promoted at 10 + 25 ms over 3
frames each, ground within 0.28 m max and 0.02 m mean of the data. Off by default (terrain_ring=0). It fixes heights,
not materials. Risks: the 25-32 ms swap frame (use terrain_ring_physics_level 9 and spread the heightfield over 2 more
frames: target under 12 ms per frame); agents walk a navmesh baked from the coarse grid between settlements (inside
them the authored navmesh is at scene heights, so the fine data matches it better than the coarse did); the fine data
has no rivers or roads yet ("next" in fine_heights.py), so river banks stay faceted until it does. Verdict: turn on in
Phase 0; it is a prerequisite for everything else, not the answer.

**(b) Streaming each settlement's native terrain patch.** As terrain: not in this engine without rewriting the terrain
renderer (one rglTerrain per scene at scene+0x994f0, equal node sizes, one weight array). As **decal plates**: yes,
and it is the recommendation. The idea: for each settlement, bake its own ground from its native layer weights and
layer textures into plates at 0.5-1 m, and lay them over the fine terrain as deferred decals streamed with the
settlement's pack. Why decals and not meshes: a decal projects onto whatever terrain is under it, so there is no
z-fight, no seam at the rim (fade the plate's alpha over the blend ring), and it is lit and shadowed as terrain. Why
it is within the rules and the toolchain: native scenes already lay road_part decals on terrain (we bake 31,197 of
them, cost unmeasurable); the shipped shader sources include decal.rs and deferred_decal_outermesh.rs; runtime
textures from module PNG files and runtime materials already work (the door stills, the custom-asset watchtower),
so no editor import is needed; the textures are composites of native textures, which is native art re-packed.
Grass: the engine grows flora from the world terrain's weights, so paint those weights flora-free where native ground
is paved or bare and with the grass role where native has grass flora (the walled_interior rule already decides this
per texture); grass then pokes through the plate where it should. Two variants, in order of certainty:
- **composite plates** (certain): one albedo (plus optional normal) per plate, native layers blended by the scene's
  weights at 1 m (0.5 m inside walls). Softer than native within a metre of the camera, since native tiles its layer
  detail at ~1 m texels with detail normals.
- **masked layer plates** (sharper, needs facts): one decal per dominant layer with the native layer texture tiled at
  its native scale and our 1 m mask as the decal's alpha. Needs the decal material to take a separate tiling for the
  diffuse and a mask: an RE question on decal.rs and the material system, answered in the Phase 2 spike.
Unknowns to settle in the spike (days 3-5, Epicrotea only): reading layer textures out of the tpac packages
(tools/package), the decal material's inputs, the per-frame decal cost at the gate, and the plate count that the
render-object pool tolerates (the 262k-per-frame overflow is patched, but count it). Budget: textures 5-20 MB per
settlement at 1 m, three to five settlements resident, under 100 MB; GPU under 1 ms at the gate; CPU nil.

**(c) Per-scene atmosphere and post-processing blended near each settlement.** Cheap and large. Facts: the live
atmosphere block is one struct per scene and every plain setter takes effect live (NATIVE_FINDINGS); the engine's
Scene API has SetColorGradeBlend, SetSceneColorGrade, SetFog, SetFogAdvanced, SetFogAmbientColor, SetSunLight,
SetSkyBrightness and SetBloom; the director already owns the block at 0.03-0.04 ms a frame. What native does for a
town visit is not the scene's own atmosphere (that is the editor's) but the campaign weather model with the culture's
interpolated curves plus the scene's fog settings and colour grade. So the target is: (1) sample
semicloudy_<culture> (and wet, semi_rainy, dense_rainy, semi_snowy, dense_snowy by the campaign's WeatherEvent) at the
clock's hour instead of campaign_map, weighted by the cultures of the nearest settlements so borders blend over
1-2 km; (2) within each settlement's outer ring, blend in its scene properties: fog_start_distance,
scene_fog_falloff_offset, enforced or default colour grade (a 300 m crossfade through SetColorGradeBlend), vignette,
and the wind; (3) drive WorldWeather from the campaign's weather grid (today nothing drives it). Engine unknown: the
interpolated atmosphere object is loaded by MBMapScene.LoadAtmosphereData with the name "campaign_map" hard-coded;
the loader itself (0x424680) takes a name, so either call it for the culture files (a direct engine call, as
TerrainLod already makes) or parse the Interpolated/*.xml curves in managed code and write the fields the director
already writes. Residual: no baked GI (prt_data.bin is per scene and its format is undocumented), so arcades and
alleys stay lit by ambient and screen-space AO only. That is the one place "identical up close" will not be met in
two weeks; say so when judging.

**(d) Native LOD and grass settings.** The streamed pieces are the engine's own entities with their own LOD meshes, so
LOD is the user's graphics preset unless our copies lose the LOD flags or TickGate and occlusion culling interfere
with LOD switching (both are flicker suspects). Grass is already native density within 300 m. Work: verify the
copies keep every LOD and visibility flag entity by entity against the native scene (the bake already verifies
geometry this way), and put the graphics preset in the shipping profile. Low effort; do it inside Phase 0 and 3.

**Recommendation and order:** (a) now; (c) in week 1 (two to three days, the biggest change per day of work in the
whole plan); (b) spiked in week 1, rolled out in week 2 if the spike holds; (d) throughout, as part of every
side-by-side. Add two things the prompt did not list: a **far shell** per settlement (its own largest pieces at their
lowest LOD, no physics, streamed from 2.5 to 8 km) to replace the 28x campaign-map stand-ins on the skyline, and
**envmap and static-shadow refresh** (E1's S2 and S3, written, never run) so the baked light follows the sun.

For battles the same strategy applies: a battle in open country happens on the countryside ground, so battle fidelity
is countryside fidelity (section 4: relief and dressing from native battle scenes); a battle at a settlement happens
on its plates.

---

## 3. The roadmap

Highest felt impact per effort first. Each phase: goal in player terms, the concrete work, where it lives, the
risks and engine unknowns, a budget, and how the user judges it. "Pair" means a side-by-side screenshot of native's
own scene and ours at the same spot, camera and hour (section 6 builds the harness for it).

### Phase 0: one profile, one reference loop, the ring on (days 1-2)
- **Goal:** the game the user launches is one deliberate configuration, and buildings no longer sink.
- **Work:** a shipping battle_settings profile, every switch decided and commented (terrain_ring=1 with physics level
  9 and the swap spread to under 12 ms a frame; campaign_tick_every=2; fades on for pieces and stand-ins; the
  atmosphere director on; alive_work on; the graphics preset named); STATE.md; the `pair:` harness mode (open the
  native scene at a spot and hour, screenshot, then the world at the mapped spot, same camera; write the pair);
  the flicker A/B in the first playtest (Ctrl+Shift+O, P, T, F: which one stops it); the fine data's rivers and
  roads at 3.2 m queued as a builder change (fine_heights.py "next"); the ring shipped in the same build as prop
  seating and the clutter lift read from the fine heights (section 8, finding 3), the WorldReady gate and start-up
  patch status (finding 2), and the four builder afternoon fixes (finding 8).
- **Lives in:** BattleSettings.cs, TerrainRing.cs, AutoTestNative.cs/AutoTestLiving.cs (the pair mode), tools/world/
  fine_heights.py, a new STATE.md. Sessions S3 and S7.
- **Risks:** swap hitches while riding (measure with ridetour); a settlement whose fine data mismatches its authored
  navmesh by more than a metre (the ring defers near agents already); the pair mode's camera mapping through the
  settlement placement (settlements.py has the transform).
- **Budget:** ring 0 ms steady, under 12 ms on swap frames, +200 MB for an 11-node ring. Nothing else changes.
- **Judge:** the Epicrotea bridge aprons and the market's building feet in a pair; the user names the key that stops
  the flicker.

### Phase 1: native light (days 2-5)
- **Goal:** Epicrotea at three o'clock looks like native Epicrotea at three o'clock: the same colour, fog and sky.
- **Work:** culture curves instead of campaign_map, blended by region; each settlement's fog start, fog falloff,
  colour grade and vignette blended in over its outer ring; weather from the campaign's weather grid through
  WorldWeather; envmap refresh at hidden moments with the probe following the player (S2), static terrain shadows
  decided (S3); the night darkening re-tuned against native's night town (a pair at 22:00).
- **Lives in:** Gameplay/World/AtmosphereDirector.cs, AtmosphereBlock.cs, WorldWeather.cs, EnvmapPatch.cs; the scene
  properties read at build time into native_settlements_<world>.tsv (settlements.py). Session S2.
- **Risks and unknowns:** loading a second interpolated atmosphere through the engine loader (fallback: managed
  parsing of the XML curves); SetColorGradeBlend's behaviour mid-mission; envmap refresh cost (one frame, hidden);
  seasons' live switch is a native call never run (keep S4 out of the two weeks).
- **Budget:** under 0.2 ms a frame, 0 MB.
- **Judge:** pairs at Epicrotea's market and gate at 10:00, 15:00, 19:00 and 22:00, and at a Battanian village; the
  user says which of each pair is native.

### Phase 2: native ground (spike days 3-5, rollout days 6-10)
- **Goal:** the ground inside and around every town, castle and village is the scene's own ground.
- **Work:** the spike on Epicrotea: layer textures from the tpacs, the composite bake at 1 m (0.5 m inside the walls),
  decal plates as runtime entities with runtime materials, streamed in the pack, alpha faded over the blend ring,
  world weights flora-free under paving; a pair at the market; the decal material questions (tiling, mask) decide
  composite versus masked layers. If the spike holds: a build_cache stage per settlement, the clutter lift dropped,
  all 568 settlements, then the same for the 99 hideout scenes and the battle tiles' own ground (the tiles' native
  scenes have 1 m ground too: plates for the 5,895 tiles give battles native ground where a tile lies).
- **Lives in:** tools/world (a new ground_plates.py, bake_entities.py, build_cache.py, native_ground.py),
  NativeSettlementLoader.cs (plate pieces), a small PlateMaterials.cs. Session S1 (builder) with S2 (runtime).
- **Risks and unknowns:** tpac texture reading; decal count against the render-object pool and the occlusion
  culler; decal draw distance and LOD (plates must not pop at 500 m: fade by distance); per-frame decal fill cost at
  the gate; memory if 0.5 m is wanted everywhere (keep it to the walled interior).
- **Budget:** GPU under 1 ms at the gate; under 100 MB resident; builder +2-4 min per full build, seconds per
  settlement incrementally.
- **Judge:** the Epicrotea market pair at 1 m and 10 m; then one town per culture.

### Phase 3: nothing pops, 60 fps (days 2-10, alongside)
- **Goal:** riding into Epicrotea, past Marathea and through the gate holds 60 fps at the named preset, with no
  visible pop or flicker.
- **Work:** the flicker's root cause from the playtest answer (occlusion culling of copied pieces, LOD flags, or the
  fade); World Architecture v2 part 4 (pack reads and parsing on workers, read-ahead, resource warm-up: piece reads
  under 4 ms on any frame); the grass rebuild budget held under 6 ms a frame (it is, except the 17-25 ms record);
  occluder rebuilds counted and bounded; the physics join re-measured on the cut world; GPU: flora_radius and
  foliage quality decided by pair (300 against 200 looked identical; 150 shows an edge) and DLSS considered; the far
  shells for the skyline; a riding hitch budget (no frame over 33 ms except one under 50 ms per 30 s).
- **Lives in:** NativeSettlementLoader.cs, StreamFade.cs, FlickerAb.cs, TickGate.cs, FloraStream.cs, OcclusionLeakPatch,
  far_models.py and stream_settlements.py (far shells). Session S3 with S2.
- **Risks and unknowns:** the flicker may be the occlusion culler's handling of copied occluder bodies (fix in place:
  flag the pieces NoOcclusionCulling, cost measured) or LOD switching under TickGate (then DontTickChildren must spare
  LOD selection); part 4's engine reads stay on the main thread (thread-local allocator), so the gain is bounded;
  the native ceiling on this laptop is unmeasured and may be under 60 at foliage 4.
- **Budget:** at the chosen preset: gate under 15 ms, countryside under 12 ms, our systems under 2.5 ms of it
  (CampaignTicker 0.6 after tick_every 2, loaders 0.3, PartyPresence 0.2, FloraStream 0.1 average); private memory
  flat over a 20-minute ride; far shells under 4k entities within 8 km.
- **Judge:** the user rides the loop with the fps counter on; a pair of the skyline at 2 km; "did anything pop" is
  a yes or no per playtest.

### Phase 4: people with purpose (days 4-10)
- **Goal:** every town is at work: smiths hammer, women wash, farmers dig, guards patrol, nobody stands idle.
- **Work:** ALIVE_WORLD foundation A1 (WorkPoints): instantiate each work spot's native prefab at its frame near the
  player so its AnimationPoint exists again, and send the cast to them; native guard patrol sets; carried props in
  use; the countryside workers (WorkSites.cs, compiled 2026-10-22) run and tuned; a town of each culture
  spot-checked indoors and out (people:indoors and people:outdoors exist, never run).
- **Lives in:** Gameplay/People/SettlementPeople.cs, UsablePoints.cs, Townsfolk.cs, Gameplay/Alive/WorkLife.cs,
  WorkSites.cs. Session S4.
- **Risks:** instantiated prefabs' scripts in a streamed world (verified in the decompile, not in game); the walker
  cap (1,500) and the agent budget in battles; crowd density by hour must not empty the market.
- **Budget:** under 0.5 ms a frame; no new entities beyond the spot prefabs near the player (hundreds, streamed).
- **Judge:** a 60-second stand in the market: count idle people; a pair of the smithy and the well.

### Phase 5: the Kingdom Come 2 countryside, one region (days 6-14)
- **Goal:** the ride from Marathea to Epicrotea and on to the forest feels like Bohemia: relief, forest, river bank,
  a legible road, something to stop for every few hundred metres.
- **Work:** section 4, piloted in the Epicrotea region plus one Battanian forest stretch, then rolled out map-wide
  through the incremental builder. Session S5 (builder) with S1 (relief data) and S6 (life).
- **Budget and risks:** section 4.
- **Judge:** a 15-minute ride; the user names three things that looked wrong and three worth stopping for; pairs
  against native battle scenes of the same biome (forest, river, farmland) from eye height.

### Phase 6: things to do (days 8-14)
- **Goal:** the road is never empty of reasons: happenings, jobs, hunting, fishing, games, camps.
- **Work:** run and tune what is built, in this order: roadside happenings (alive-roadside, passed standalone),
  notice-board jobs as native issues (alive-wave2, never run), fishing, native tavern board games and musicians
  (one day of wiring), wildlife's native tier (hares, birds, herds, dogs), hideouts occupied by the campaign,
  festival contests last. Each goes on by default only after the user meets it in play without a report.
- **Lives in:** Gameplay/Alive, Wilderness, Wildlife, Hideouts, Festivals. Session S6.
- **Budget:** the ALIVE_WORLD caps (agents and entities near the player, given back when a battle starts); under
  1 ms a frame in all.
- **Judge:** the user plays an hour and lists what they did; anything that needed a menu to find is a fail.

### Phase 7: the set pieces (as blockers arrive, no standing lane)
- Sieges (ladders that carry men, the inner gate, the second assault) and sea battles with crews fighting: only the
  blockers the user reports, fixed by a short session each. The lanes' handoffs hold the state. Nothing new.

### After the fortnight
- Baked GI: what it would take is either the editor's GI bake on per-settlement scenes streamed as data (format RE)
  or screen-space GI tuning; park until the plates and light land.
- Seasons live (S4), the bigger map, the wishlist branches: only after the user says the reference loop is right.

---

## 4. The Kingdom Come 2 countryside design

**Method.** Everything comes from native scenes, placed by rules from campaign data, so it scales to 2,700 km². The
native battle scenes are the library: 5,895 tiles already map each one to a campaign position by biome (forest,
river, farmland, steppe, desert, snow). Today only their props are used. Use their ground relief, their flora
composition and their dressing sets too.

**What to build, in the order a player notices it:**
1. **Relief from native tiles.** High-pass each tile's 1 m heights (its relief minus its 12.7 m average) and stamp it
   into the fine-height data between settlements, scaled by slope class so hills get outcrops and valleys get banks
   and hollows. Native relief, no noise. Builder: fine_heights.py (a tile stage, cached per node). Cost: build time
   only; the ring already streams it.
2. **Forests that are forests.** Where the campaign map is forest: calibrate the near-tier density and species mix per
   biome to the native forest scenes (ground_stats already compares patterns with native at native density), add
   the understorey kinds the native forest scenes use (ferns, saplings, bushes), clearings and edge structure from
   the tile's own flora.bin, fallen logs and stumps (pilot done), forest-floor ground role. Make trees obstacles on
   the navmesh where native does (check: engine flora trees' physics; the whole-map navmesh is baked without them).
   Far tier: the horizon forest silhouettes at 800 m to 5 km from the far budget, raised where forest is dense.
3. **Rivers up close.** Banks from relief (1), reeds and stones (pilot done) map-wide, fords with pebble beds and
   stepping stones at every T3 crossing, mills at village river sites (wilderness.py already sites mills), flowing
   water: the engine's water material takes a flow map and the native scenes' river materials (wat_canal_brown_g and
   its kin) carry flow; replace Clear Puddle on the river planes by the native river material with a flow direction
   from river_data (an RE check on the water_body script's inputs). Sea foam at ships: the water strength and wind
   the world opens with (naval note).
4. **A legible road hierarchy.** Roads exist as data (943 km, three tiers, bridges). Make them visible: road decals
   on T1 and T2 everywhere, not only within 350 m of towns (decals cost nothing measurable; they stream with the
   nearest settlement already); verges (grass off the carriageway is done; add wear and ruts decals on T2, two ruts
   with a crown on T3); signposts at every junction (the native signpost meshes, culture variants, with the
   destinations as the quest-scroll font on a plank: readable from the saddle); milestones on T1; fences along fields
   near villages; bridges at every crossing (25 of 34 done); a roadside tree line on T1 in Empire lands.
5. **Work sites from production.** Each village's production (lumber, iron, silver, clay, salt, olives, vines, dates,
   sheep, cattle, horses, fish) places its site type 250-800 m out on the right ground (the pilot's quarry and lumber
   camp rules; wilderness.py's WORK table maps the rest), joined by a footpath, with workers by day (WorkSites.cs).
   Charcoal burners in forests, clay pits by rivers, mines on steep rock, fish huts on shores, folds and shielings on
   hills.
6. **Scenery worth stopping for.** The 780 sited wilderness features (shrines, standing stones, ruins, watchtowers,
   hermitages, viewpoints, inns) built from native pieces, inns and trading posts first on T1 and T2; a cairn or
   shrine at every pass; a viewpoint bench at every ridge the road crests; old battlefields where the campaign fought
   (war marks).
7. **Weather and seasons visible** (later): mud after rain on T3, snow on the roads in winter (the winter road roles
   exist), fog in river valleys at dawn.

**Gameplay systems that make it worth exploring, from Bannerlord's own where they exist:**
- Activities: hunting (deer, boar, hares and wolves at night as our own animals on native skeletons, since new
  assets are allowed; the native tier of hares, birds and herds comes first because it needs no import), fishing (built),
  foraging (built in Survival), camping and rest at night with fires and sentries (built), tavern games and music
  (native code, one day of wiring), festival contests (native archery and horse race controllers, ported later).
- Jobs: short physical jobs as native issues (escort on foot, a gate shift, a hunt, a courier run, a bounty), posted
  on notice boards and by notables (alive-wave2, built).
- Travellers: parties at real size (done), roadside happenings (built: pilgrims, refugees, deserters, a wounded man, a
  lost child, carters), messengers (built), news that travels (built).
- Events: native incidents given a physical form on the road (built), executions and weddings in towns (built).
- Reputation and crime: native relation, renown and crime rating through our recognition, law, bounties and
  disguise (built, works), poaching near royal forests (designed).
- Crafting: native smithing in the smithy (works), with the countryside's resources flowing through native trade.
- Hideouts as places (works), occupied by the campaign's bandits (built), spotted by smoke and rumour (built).

**Rollout across the whole map.** Everything above is a builder rule keyed to campaign data (production, culture,
biome, roads, rivers), so the pilot region's rules are the map's rules; the incremental builder (5 minutes for a
settlement change, 18 minutes cold) makes iteration cheap. Order: the Battanian forest stretch first for the
countryside (the user's choice; forests are the hardest case and Battania has the most), Epicrotea's farmland
second, then map-wide with gates: counts per km² against the native scenes, a float probe pass, the island census,
and three random-spot pairs per culture.

**Keeping it within budget.** Entities: everything streams with the nearest settlement or as its own tile unit (the
cut world holds ~20k baked entities; keep live slots under 60k); decals rather than meshes where possible; one
near-tier flora rebuild under 6 ms a frame; forest near tier +0.4 GB; work sites' people inside the walker cap;
happenings inside the ALIVE caps; nothing spawns in view. GPU: the forest is the risk (trees at native density within
800 m); measure a pair at a forest edge and set the near-tree view distance by the preset.

---

## 5. The performance plan: 60 fps with all of it in

Frames are main-thread bound in the countryside and GPU-bound at the gate (grass). The budget at 16.7 ms:

| Slice | Today | Target | How |
|---|---|---|---|
| Engine render prep, entity passes, list clear | ~5-6 ms (70-86k live slots) | 4 ms | keep live slots under 60k (far shells trimmed, tiles streamed, part 1 steps 2-4) |
| Physics join | 1 ms on the cut world (was 3-7) | 1 ms | re-measure after plates; part 3 only if it grows |
| Campaign tick | 1.1 ms | 0.6 ms | campaign_tick_every=2 (frameab: -1.2 to -1.7 ms) |
| Our world systems | ~0.6 ms | under 1 ms with phases 4-6 | per-system Perf budget in the log, a regression check per playtest build |
| Streaming (pieces, flora, water, interiors) | 0.1 ms average, 26-41 ms worst piece | under 4 ms any frame | part 4: reads and parsing on workers, strict headroom budget, warm-up ahead |
| GPU at the gate | 17-18 ms at foliage 4 (grass) | under 15 ms | flora_radius by pair (200 looked identical), foliage preset, DLSS if the user accepts it, plates under 1 ms |
| Hitches riding | 25-150 frames over 33 ms per 30 s passing a big town | none over 33 ms but one under 50 ms per 30 s | part 4, grass record cap, occluder rebuild bound, ring swaps under 12 ms |
| Memory | 18.2 GB private, 13.6 GB working set | under 22 GB private with battles | ring +0.2, plates +0.1, forest +0.4, agents +0.1; the PhysX triangle-mesh leak (100 MB a lap) fixed |

Rules: compare only within a run (machine noise swings 30-80% between runs); wall-clock frame counters; no screenshots
inside measured windows; a junctioned SceneObj in every module copy; the user's own graphics preset named in the
shipping profile; native's own fps in empire_town_g on this laptop at that preset measured once as the ceiling. If
native is under 60 there, the target is "native's fps or better", stated as such.

The honest hard part: a steady 60 in a town at foliage quality 4 on a laptop is not something native Bannerlord
promises either. The plan reaches it by a chosen preset, not by magic; the pair tells the user what the preset costs
in looks.

### 5.1 Epicrotea's gap to native at max settings (2026-10-24, from code and the logs in hand)

Measured: native's own town scene 14.2 ms at the gate, 13.2 at the market; ours 21.1-21.5 and 20.9-24.4 at native's
crowd. Budget run 20261024_205854 in town: 25.3 ms mean, our systems 7.07 ms of it (NativeSettlementLoader 2.29,
CampaignTicker 1.48, InteriorLoader 1.09, PartyPresence 0.30, ArmyPreload 0.21, FloraStream 0.12). frameab at the
market: streamed settlement pieces +3.7 ms (render objects 3,839 -> 7,388, GPU-bound), grass +1.7; at the gate pieces
+0.9, grass +0.9, agents +1.0, shadows and water ~0.

**A measuring fault first.** frameab's "settlement pieces" and "far stand-ins" groups showed every stand-in again when
their phase ended, a loaded town's included, so every later group (the pieces' +3.7 ms among them) was measured with
Epicrotea's map model drawn over its own pieces. Fixed (they now show exactly what they hid); the market's frameab
numbers need re-taking before they are compared with native. The pair runs do not use frameab and stand.

**What our side draws that native's town does not**, most likely costly first (read from the code):

| # | What | Where | Cost seen | Cut |
|---|---|---|---|---|
| 1 | Every settlement and battle tile within 2.5 km in full (villages, castles; road decals within 2 km packed into their pieces) | NativeSettlementLoader StreamIn 2500 (a constant) | part of the +3.7 ms | a shorter stream-in for villages only, after a run (it moves when stand-ins show) |
| 2 | Grass and near trees in a 300 m square, the whole map's stock trees to 5,000 m | FloraStream, flora_radius | grass +1.7 / +0.9 ms | **built: flora_radius=200** (the pair showed no difference from 300); far trees to 1,500 m after a run |
| 3 | Sun shadow cascades 1.3x wider whenever the sun is under 40 deg (most of the day, all of winter) | AtmosphereDirector.Slow | ~0 at noon at the gate; more at a low sun | **built: perf_native_shadow_cascades=1** (native's radius) |
| 4 | Water planes within 1.5 km | WaterStreamer, water_draw_radius | ~0 at the gate | none |
| 5 | Neighbours' map-model stand-ins drawn with their half-loaded pieces | NativeSettlementLoader (hidden once complete) | small, while neighbours fill | hide a stand-in at half its pieces, after a run |
| 6 | People: neighbours' townsfolk within 900 m, the party outside the gate, full-size parties within 350 m | Townsfolk, PartyPresence, world_walkers | agents +1.0 ms at the gate | settings only; they change the look of the world |
| 7 | Interiors 400 m+ above the town | InteriorLoader | hidden at the root while outside; a whole room shown within 25 m of its door | none blind (portal radius 0 breaks doors) |
| 8 | Torches at night: the nearest 48 lights, up to 20 carried 9 m lights | TownLights, Torches | night only, about even with native's | none |
| 9 | Placed models, roadside props, signposts, banners, doorway quads | CustomAssets, Signposts, MarketLook, PortalDoors | small | none |

Nothing on our side forces a LOD, breaks instancing (SetFactorColor only on burned villages) or leaves an alpha
fade behind. Ground plates and road patches are off, so the town stands on one terrain. The native half of the pair
loads empire_town's civilian level_3; the campaign's Epicrotea may stand at another level, with other buildings.

**Main-thread cuts built (2026-10-24, each behind its switch, on):** campaign_tick_split (the campaign's ~2.9 ms
every other frame split into ~1.1 and ~1.8 ms on alternate frames), interiors_prison_on_demand and
interiors_nearest_first (the 1.1 ms while a town's rooms load: the prison, the biggest room, only near its door; the
rest nearest door first), stream_far_pacing_m=1000 with stream_far_budget_ms=2 (the 2.3 ms while neighbours fill: a
settlement over 1 km off reads one piece every other frame within 2 ms). Together these should take 2-4 ms off the
town's worst frames and ~1.5 ms off its mean; the GPU side (items 1-2) is the rest of the gap.

**Next, with a run:** re-take frameab at the market with the fix; then villages' stream-in, far trees to 1,500 m and
hiding stand-ins earlier, each by pair against native.

### 5.2 Cities three to ten times bigger (CITIES_1200): frame budget, culling and LOD (plan only, 2026-10-25)

**One town today, Epicrotea** (558 pieces, ~4,300 entities once prefabs expand), read from code and the 2026-10-24
logs:

| | today | x3 if streamed as now | x10 if streamed as now |
|---|---|---|---|
| main-thread loading (read 3.1 s, copy 0.4 s) | 3.2 s, spread at 4 ms a frame | ~10 s | ~32 s |
| private memory while loaded | +1.1 GB (16.3 -> 17.4 GB) | +3.3 GB | +11 GB: does not fit 32 GB beside the rest |
| render objects a frame at the market (pieces on) | 3,839 -> 7,388 | ~15-20k | ~40-70k |
| GPU for the pieces, max settings | +3.7 ms (to re-take, 5.1) | ~10 ms | 30 ms+ |
| live entity slots (list clear ~2 ms per 235k) | ~4.3k for the town | ~13k | ~43k: the 60k target gone on one city |
| software occluder set (rebuilt whenever occluders come or go; ~3 MB arrays today) | one town's occluders | x3 vertices and rebuild time | x10 |
| stand-in | the campaign map's model, hidden when every piece is in | wrong silhouette for a big city | same |

So a city that size cannot stream as one unit: memory, load time and draws all scale with the whole city, while the
player sees one quarter of it at a time. How each layer would treat a dense district of a few thousand entities now:

- **Streamer (NativeSettlementLoader).** The unit is the settlement: all its pieces load (nearest first) from 2,500 m
  and stay until 3,200 m; nothing inside a loaded settlement is ever unloaded or simplified by distance. A district of
  a few thousand entities is drawn in full from the far gate.
- **Stand-ins.** One model per settlement, shown until the last piece is in, then hidden at once (StreamFade fades
  pieces, not the stand-in). Half-loaded big cities would show both for longer (stream_far_pacing reads far ones
  slower).
- **Engine culling.** Frustum culling per entity, then the scene's software occlusion culler
  (DepthBufferRasterizerScalarST) against the occluder models the pieces carry; our pieces keep native's flags
  (occlusion_culling=1). Mesh LOD is native's per-mesh chain. The culler's occluder set is rebuilt whole whenever an
  occluder enters or leaves (OcclusionLeakPatch frees the old arrays): its cost grows with every occluder in the scene,
  not only the visible ones.
- **CPU.** TickGate stops far static roots ticking their children; the list clear and flag passes still scale with
  every live slot; physics bodies are created for every piece (BODY_CAP 25 a piece).

**The plan (not built; for the world lane and this lane together):**

1. **The district is the streamed unit.** The builder cuts a city into districts of ~300-600 pieces (a quarter or ward,
   150-250 m across, split along streets and walls), each a stream unit of its own with its own stand-in. Three rings
   by distance from the player:
   - *full* (inside ~350 m, and the district the player is in): every piece, props, people, physics, interiors' doors;
   - *shell* (350 m-1.5 km): one merged, prop-free model per district (walls, roofs, towers; no physics, no scripts,
     a few hundred entities at most), built by the builder from the district's own meshes at their far LODs;
   - *skyline* (beyond 1.5 km, and the city seen from the countryside): one merged model per city (walls, gates,
     towers, the cathedral, roof mass), replacing the campaign-map stand-in.
   Swaps fade (StreamFade) and run one district at a time; at most two full districts and their neighbours' shells
   at once: ~1,200 pieces, ~2.5 GB, about today's Epicrotea plus one.
2. **Occlusion that pays for itself.** Native's culler is kept; what changes is what it is fed. The builder gives each
   city block and wall run one low-poly occluder (boxes along the facades) and strips occluder models from props and
   small buildings; shells carry their district's block occluders, the skyline none. The occluder set then changes
   only when a district swaps (a few times a minute, not every frame), and its size is bounded: budget under 100k
   occluder vertices, measured by the rebuild time (a timer on 0x54CAF0 next to the leak patch's count).
3. **Clutter by distance inside full districts.** The builder tags clutter roots in each piece (stalls, sacks,
   barrels, carts, laundry, small decals); a runtime pass hides tagged roots beyond ~100 m from the camera
   (SetVisibilityExcludeParents, a few hundred roots a frame, round-robin like TickGate), never a building or wall.
   Native's mesh LODs do the rest; nothing forces a LOD.
4. **CPU and physics.** Full districts only carry physics and tick; shells and skyline have neither. Townsfolk caps per
   district rather than per settlement; far people use the coarsest agent LOD (SetAgentLodZeroOrMax, as planned for
   big battles).
5. **Navmesh.** Settlements are already 3.55 M of the baked 4.7 M faces (546 MB). Cities x3-x10 would add 0.5-2 GB
   baked; district navmesh streamed with its district is the alternative (runtime navmesh prefabs work, but overlap is
   a silent crash: districts must not overlap and must zipper like settlements do today).
6. **Memory left open.** The PhysX triangle meshes of copied pieces are never released (~100 MB a lap today, interiors
   included): in a city of many districts swapping in and out it would grow with every swap. No safe fix found by
   reading; it needs one traced ride (AllocTrace's PhysX listener: which cooker call site, and whether the engine's
   physics-shape cache or the copy holds the reference) before districts swap often.

**Budget in a x10 city's market at max settings (16.7 ms):** render prep and entity passes 4 ms (live slots under
60k), GPU: full district + shells under 6 ms beyond native's own town cost, our systems under 3 ms (the loader under
1 ms on frames with no swap), physics join 1 ms, campaign 1 ms. **Measure first, with the first district cut:** render
objects in view with occlusion on and off (Ctrl+Shift+O), frameab of full vs shell for one district, occluder
rebuild ms, private MB per district in and out over ten swaps.

---

## 6. The playtest-driven way of working

**The reference loop** (the thing every session is judged on for two weeks): start outside Marathea; ride to
Epicrotea on the road; through the gate; the market, the smithy, the well; into the tavern and out; up to the keep;
out of the sea gate to the port; a ride into the forest north; one battle with a looter party met on the road. About
15 minutes at realistic horse speed. Every pair spot and every playtest checklist comes from it; a second loop in a
Battanian forest region joins in week 2.

**Pairs.** Before each playtest the coordinator's harness takes the pair set (eight spots, two hours each) from
native's scenes and ours and posts them together; the user judges them from the phone. A visual change merges only
with its pair attached. The pairs are the lanes' eyes between playtests.

**Playtests.** One or two 15-minute sessions a day. Each has a numbered checklist of at most six items, each a yes
or no, plus the "screenshot" protocol (snap.ps1 with location notes). Reports route to the owning session the same
hour. Automated runs only for what eyes cannot judge: crash bisects, frame numbers, memory over a ride, the builder's
gates.

**Sessions (seven, each owning an outcome):**

| Session | Owns (the outcome) | Phases | Writes in |
|---|---|---|---|
| S1 world ground | the ground is native: ring data (rivers, roads, relief from tiles), the plates' builder side | 0, 2, 5 | tools/world |
| S2 light and render | the light is native and nothing flickers: atmosphere, colour grade, envmap and shadows, flicker root cause, far shells, LOD parity, the plates' runtime side | 1, 2, 3 | Gameplay/World, NativeSettlementLoader (render flags) |
| S3 performance | 60 fps and no hitches: the shipping profile, part 4, hitch budget, GPU decisions, memory | 0, 3 | NativeSettlementLoader (loading), FloraStream, Perf |
| S4 towns and people | people with purpose: WorkPoints, patrols, countryside workers, per-culture spot-checks | 4 | Gameplay/People, Gameplay/Alive |
| S5 countryside builder | the Kingdom Come 2 countryside: forests, rivers, roads legibility, work sites, scenery, rollout | 5 | tools/world (countryside.py, wilderness.py, roads, rivers) |
| S6 things to do | the road is never empty: run and tune the built systems, switch on what passes | 6 | Gameplay/Alive, Wilderness, Wildlife, Hideouts |
| S7 coordinator | the user's game: the pair harness, STATE.md, playtest scripts and routing, merges and deploys, set-piece blockers to short fix sessions | all | main, tests |

Two writers never touch the same files; the table's last column is the rule. Sieges and naval have no standing
session for two weeks.

**The two weeks, in order:**

| Day | Date | What lands in the user's game | Playtest judges |
|---|---|---|---|
| 1 | Fri 24 | shipping profile, ring on, pair harness, STATE.md | flicker A/B keys; building feet and bridge aprons |
| 2 | Sat 25 | culture curves and settlement fog and colour grade (first cut); flicker cause named | the market at 15:00 and 19:00 against the pair |
| 3-4 | Sun 26 - Mon 27 | flicker fixed; campaign tick 2; envmap refresh; plates spike running; WorkPoints first cut | nothing pops in a town walk; people at work |
| 5 | Tue 28 | plates spike verdict and the Epicrotea market on plates (or the fallback decided); night light | the market pair at 1 m and 10 m |
| 6-7 | Wed 29 - Thu 30 | part 4 (loading off the main thread); relief from tiles in the fine data; the Battanian loop chosen and its first countryside build (forests calibrated to native Battanian scenes, roads legible, river banks, work sites by production) | a 15-minute ride in Battania with the fps counter; three things wrong, three worth stopping for |
| 8-9 | Fri 31 - Sat 1 | plates on all settlements; Battanian build 2 from the reports; happenings and jobs on | a town per culture pair; the forest ride again |
| 10-11 | Sun 2 - Mon 3 | far shells; the max-preset fps decision against native's ceiling; fishing, tavern games, wildlife native tier, the first custom animal (deer) through the editor import | the skyline at 2 km; an hour of free play |
| 12-13 | Tue 4 - Wed 5 | Epicrotea's farmland on the same rules; the whole map rebuilt; memory ride | both loops |
| 14 | Thu 6 | fixes from the week's reports; STATE.md updated; the next fortnight planned from the user's verdict | the reference loop end to end |

Sieges and sea battle blockers slot in when reported, at most one short session at a time.

---

## 7. What is hard, said plainly

- Native town ground up close needs the plates; the plates need a spike that may send us to the composite variant,
  which is softer than native within a metre. Masked layer plates close that gap if the decal material allows it.
- Baked GI will not be matched in two weeks. Alleys and arcades will be flatter than native until a route for
  per-settlement prt data exists.
- 60 fps in towns is a function of the preset. The pair shows what the preset costs; the user chooses.
- The countryside's "lots to do" is mostly built and untested. Turning it on is tuning work, not design work, and it
  will throw up bugs the user meets before the sessions do.
- The scale means procedural rules, not hand-placement, everywhere but the few hundred spots on the main roads.

## 8. Engine review: is it built the right way? (2026-10-22)

Four reviewers read the runtime and the builder in parallel (the streaming core, the engine-patch layer, the
campaign-under-mission integration, the world builder); the sharpest claims below were re-checked by hand against the
code. Sizes for scale: 360 C# files, 97,831 lines, of which 22,833 (23%) are test harness compiled into the shipping
DLL; 195 settings keys; 81 Harmony patch sites; 438 raw engine-memory reads and writes; 15 engine functions called by
address; 789 catch blocks.

### Verdict
The architecture is right and the engine work is of a high standard: a scratch-scene read and copy per piece,
budgets and hysteresis per system, the campaign ticked under one mission state with native menus hosted on the
mission screen, native encounter results through real troop suppliers, and engine patches that are stamp-checked and
byte-checked all-or-nothing with the evidence in their headers. What is wrong is discipline around that core: the
user's "no caves or detours" rule is broken in ten places (six on by default), a failed or skipped patch never stops
the world from opening, seven streaming systems each own a slice of the frame with nobody owning the frame, faults
go to a log file the player never sees, the test harness ships in the game DLL, the builder is one 1,000-line
function that rewrites the deployed module in place, and the ground model presses 1 m scenes into a 12.7 m grid and
then fights the loss with four layers of heuristics.

### Findings that change the plan
1. **The rule on caves is already broken, and the caves are load-bearing.** Verified: navmesh import (5 caves, 8
   detours), the A* cap, the occlusion leak fix, the ladder-walk depth guard (no switch at all), flora streaming (3
   caves) and the naval navmesh scan all allocate executable memory and write jumps; the 360-degree block has a 420-byte
   cave in the engine's own .text tail; the node-cap patch uses four stubs; the sieges' second NavIslandPatch is a dead
   trampoline draft. Removing them would cost the open world its incremental navmesh imports, its grass, its siege
   path cap and a 4 GB-per-lap leak fix. Recommendation (the user's decision): amend the rule to "in place where
   possible; a cave only in memory we allocate, stamp- and byte-checked, behind a switch, logged at start-up, reverted
   at mission end", move the two small ones (ladder depth, navmesh scan) to Harmony, and never write into the
   engine's .text tail again (the one exception today is the opt-in 360-degree block).
2. **A skipped patch is silent and the world opens anyway.** On a game update every patch logs "skipped" and the
   world then faults in the first streamed piece (one unstamped raw read of two scene offsets runs after every piece,
   outside any stamp check) or in the 32 MB entity pool. Fix in Phase 0: a WorldReady gate that lists every patch
   and reflection target, refuses to open the world on screen when a load-bearing one is missing, and a start-up
   status block in the log.
3. **The ring and the bake disagree about the ground.** Props are seated and clutter is lowered against the coarse
   grid while the fine ring puts the player on the 3.2 m data, and the fine residual is eased over a different ring
   than the coarse stamping. Turning the ring on without re-seating props against the fine heights re-floats exactly
   the clutter the lift fixed. Phase 0 therefore ships the ring together with a build whose prop seating and clutter
   lift read the fine heights (one builder change, cached per settlement), and the near navmesh is rebuilt from the
   fine grid when the plates land.
4. **Nobody owns the frame.** Settlement pieces (4 ms), flora (6 ms plus a spin), terrain stages (~10 ms), tick gate,
   water, roads and interiors each carry their own budget and idle rule, anchored to two different positions (player
   and camera), so they stack on the frames where the player rides fastest. Phase 3 adds one per-frame governor that
   hands out the milliseconds left in a fixed order, which is also where part 4 (loading off the main thread) belongs.
5. **Failure policy is inconsistent.** The core loader has no catch (an exception escapes to the engine); optional
   systems switch themselves off forever after one exception; the water streamer re-throws every frame after one.
   1,464 log lines against 15 on-screen messages. Fix: the core loader fails per settlement and keeps streaming;
   optional systems log once and disable; one on-screen health line at world open; tests fail on any tick error.
6. **Harmony patches without a scope check.** 71 boolean prefixes, 60 can skip native code, 33 check the open world
   first. The siege depth guard wraps fifteen native entry points with one shared counter and skips the call at depth
   32 even in native play. The "end mission" veto is scoped to the open world (that claim was checked and is fine)
   but is a blanket veto with caller heuristics inside it. Fix: a scope check as the first line of every prefix, and
   per-method counters.
7. **State and settings.** 23 static singletons, 10 never cleared across a campaign load; 195 settings keys in one
   flat file with 19 documented, defaults that encode test status, engine switches beside gameplay ones, no shipping
   profile. Four save fields write one unbounded string (the same fault that once made saves unloadable at 32 KB).
   Fix: the shipping profile (Phase 0), a reset registry on game start, one shared chunked-string save helper.
8. **The builder.** One main function with stage markers and `locals().get(...)` hand-offs; builds into the live
   module and relies on a PowerShell wrapper for rollback; the wrapper hard-codes a worktree path and the Steam
   folder (as do four side tools: gate_seal_check, port_try, road_data's CLI fallback, world_check); the island census
   hard-codes a 32 m quad against a 16 m default; navmesh id blocks come from list position, so dropping one
   settlement renumbers and un-caches every later one; eight inline bilinear samplers; no unit tests. The cache layer
   itself is well designed. Fix (one afternoon each): staging folder plus rename-swap, the wrapper path, the census
   quad, id blocks from a hash of the settlement id; then the real stage graph alongside the plates work.
9. **The ground model** is the structural weakness the builder review named independently of mine: four layers of
   compensation (despike, clutter lift, ground-cover reseat, fine residuals) over information the 12.7 m grid threw
   away. The plates (section 2) and, later, one Patch type shared by settlements and battle tiles replace all four.

### What is good and must be kept
The stamp-and-bytes discipline; verify-all-then-write and half-patch detection; the root NavIslandPatch as the model
patch (scoped, reversible, atomic stores, telemetry); native aftermath through real origins; transpilers that redirect
rather than copy native methods; the scratch-scene purge of the engine's mission-object leak; nearest-piece-first
loading with removals that finish; the per-settlement content-hash cache and the relocatable navmesh products;
fail-fast navmesh checks minutes into a build; every heuristic carrying a dated "why".

### Where this lands in the roadmap
- Phase 0 gains: the WorldReady gate and start-up status block; the ring shipped with fine-seated props; the four
  builder afternoon fixes; the patch-rule decision from the user.
- Phase 3 gains: the frame governor; the loader's failure policy; the scope check on every prefix.
- A separate hygiene day in week 2 (S7): the test harness into its own DLL loaded only with the flag file; the dead
  NavIslandPatch draft deleted; one engine-patch base class with a shared checked writer; the save-string helper;
  the singleton reset registry.

## 9. The user's answers (2026-10-22, after the first draft)

1. **New assets are allowed:** animals, buildings and objects of our own. So hunting gets deer, boar and wolf
   (skinned meshes on native skeletons: dog, hog and horse sets, through the one-time editor import, with native
   action sets and our AI from WISHLIST_WORLD section 4), and the countryside's set pieces (mills, charcoal
   clamps, quarry gear, signposts, shrines, inns) may be custom where native has no piece (NEW_ASSETS_PIPELINE: the
   runtime mesh route for rigid objects, the editor import for skinned ones). Wildlife moves from "native tier
   only" to the full design in Phase 6, animals first, since they are the most-seen new asset.
2. **60 fps at the highest graphics settings.** The shipping profile names the maximum preset, and Phase 0 measures
   native's own empire_town_g at that preset on this laptop once, so the ceiling is known before anyone promises a
   number. If native itself is under 60 there, the plan says so and the user decides between the preset and the
   number; the plan still reaches native's fps or better.
3. **The second region is Battania:** a forest stretch between a Battanian town and its villages becomes the
   countryside reference loop in week 2 (day 8 onwards: forests calibrated there first, then Epicrotea's farmland).

Assumed unless told otherwise: the wishlist freeze for two weeks (no new features, no wishlist merges), and the
reference loop as the judge of every session.
