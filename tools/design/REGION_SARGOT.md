# Region one: Sargot finished

The goal (user, 2026-11-06): *Finish Sargot and ~10 km around it: 2-hour playtest with no crash, user signs off a
native side-by-side photo sheet, agreed frame-time limit on fixed routes, and every listed activity and AI behaviour
proven by an on/off test pair; no new systems or regions until then.*

Done = all five boxes below ticked. Nothing outside this file gets built until then: no new systems, no other region.
The rest of the map stays live as it is.

| # | Box | State 2026-11-08 07:00 |
|---|-----|------------------|
| 1 | 2-hour playtest by the user, no crash | not played (plan below). Save -> menu -> load passes (run 20261105_183650, main a4bae0c1) |
| 2 | Photo sheet signed off by the user | lighting signed off 11-05; **hybrid outside approved 11-07 except the ponds' square water** -- pond fix hy4 built 11-08 00:36 (14 one-vertex ponds, 784 belt reeds), its shots next in the queue; inside the walls with S2 |
| 3 | Frame-time limit agreed, met on the fixed routes | 30 fps agreed (mean 25, p95 33, none over 100). R1: 40.6 -> 35.1 (hitch fixes) -> **30.4 ms with stream_piece_merge=3** (p95 51.5, 30 over 100); **merge=3 is the default on main since 11-08 (a689371c)** after clean interiors and siege smokes; R2 32.3 / 49.1; R4 settled 2x100 38.2 / p95 50.5 without mover parking, 23.0 / 45.1 with it (bar 40); **mover parking back on in shipping 11-09 (a2d99e56)** after the crash fix and the sweep fix (fight 41.5 -> 33.1, ride within noise, tails better); **scratch_skip_oninit on 11-09 (e9f5a9f5, piece reads -20 %); far-statics parking on 11-09 (39ce7f8e): fights 38 -> 25 ms, R4F settled 37.5 -> 27.8 / p95 47.8 (movers off), R1 p95 51.0 -> 44.8**. **Shipping baseline 11-09 (main 7a91b7d1, every lever on): R4F settled 2x100 25.6 / p95 32.0 / 0 over 100 -- the battle bar (p95 < 40) is MET** (run 20261109_121932); R1 28.7 / p95 47.4 / 20 over 100 (run 20261109_125735) -- the ride bar is missed: a broad slow body, 2,822 frames over 33 ms. Open: R1 (S2 piece reads, G3 per-frame engine costs and FarShells), R2 recheck, R3 queued |
| 4 | Every listed activity: on passes, off fails | **9 of 12** rows (11-08 15:30; barter is on-only by the user's call): camp; arena (tournament + arenawatch); hideout (+ hideoutboss); tavern; brawls; road encounters (roadside + things_road; ambushes queued); day jobs (jobs; worksites fix queued); trading (barter); fishing. Open: hunting (things_hunt, strikekill clean; the pair reruns), gathering (G3 fix), quests (two combat stages, with S5) |
| 5 | Every listed AI behaviour: on passes, off fails | **4 of 12** with live settings: broken armies rout, enemies chase, lords visit, townsfolk day and night routines (11-08). The other 8 queued (the 11-05 passes ran with Mini's old settings) |

**The world plan (user, 2026-11-06/07):** the region is built on the **hybrid plan** -- native settlement cores (inside the
walls, castles, village centres, interiors) kept, everything outside them designed by us (`tools/design/HYBRID_WORLD.md`,
branch `claude/hybrid-world`, session hybrid-world-fork-native). It is a fork: the current builder path stays and can be
switched back. The user, 11-07: "Continue doing our region with the hybrid plan". So box 2's sheet judges inside the walls
against native's scenes, and outside them against the user's reference shots (side-session notes `hybrid_world_refs/`).
AI walking into rocks (user, 11-07): the builder cuts navmesh only round wilderness buildings -- the fix (every solid
countryside prop an obstacle) is with the hybrid session, for both builder paths. **Level ground proven 11-08** (hybrid
session, rock_new_green r 1.60 m at window (2232.1, 2407.1), a 50 m line towards Sargot, walk-tree DLL with the guard fix):
before, twin hy0 with no holes: walked in 14 s, 1.06 m from the rock's centre, so through its edge (its physics dome is smaller
than the mesh), FAIL as expected. After, hy0n with the rock's navmesh hole: 14 s, 3.06 m (1.46 m clear of the edge), stuck 0 s,
PASS. Still queued: the hillside rock on hy0 / hy0n (the guard's proof) and both lines on hy4 (the outline cut).
**The outline cut passes too** (hy4, same level-ground line): 14 s, 3.07 m from the centre, stuck 0 s -- the clearance of hy0n's
rects (3.06 m) with ~6x fewer faces round the obstacles (38,938 against 236,948). Ready to go with the rock fix.
Hillside on hy0 (run 20261108_073756): the guard still held the walker ("had no path to (5271,2551)") although its own path
query found 50 m. The 32 m quad there rises 45.1 -> 55.8 m along one side, so the +-2/5/8 m face retries miss it. **Fix 0dd4cfde
(main):** the face under the target in plan with height ignored, and no face at all = not held (logged). A face on another island
still holds. The hybrid session's queued hill walks run its own tree, so they need main merged in first.
On 0dd4cfde (run 20261108_074706) still held, and no "no face" line, so the target's face was found. The walker's own end was the
fault: a bare 3D lookup at his feet on the same slope. **Fix 21fa4f6d:** his face from the engine's own WorldPosition, else the
same lookups; no face at either end = not held; every hold logs both islands. The hill walks are to be requeued on a tree with
21fa4f6d.
**Crash from my guard change, fixed in df4c292b.** The questlines + barter run (20261108_080822, main with 21fa4f6d) crashed at
Native+0x4CB50B (read 0x1, worker thread) right after a quest giver was put back on the navmesh and talked to. The function
reads the navmesh's region map (navmesh +0x5a8, the navmesh at scene +0x2da0) for the Vec2 `GetNavMeshFaceIndex(.., isRegion1, .., ignoreHeight)` that
0dd4cfde added. Our worlds never set that map, so it is null. df4c292b drops that lookup: ±12 m retries, then the engine's
WorldPosition placement. Never in the live module. The hybrid session's walk3 tree still has it; its hy0 hill walk ran that lookup
without crashing, so its walks run on. questlines + barter got to empire_eagle1 played to the end (21 ok, 0 FAIL) and is
requeued.
**Hill walks on 21fa4f6d (hybrid walk3): the guard is proven.** hy0 is no longer held; it walks the line in 20 s, 0.89 m from the
rock's centre (r 1.40), so through it, as on level ground. hy0n (rects, run 20261108_082007) and hy4 (outline, _082240) are not
held either. Both go round the rock (~4.5 m off at t+10 s), then jitter 7.6 m past it at (5277, 2533-2534) until the walker is
lost. The cause is the ground, not the holes: the fine slope there is 35 degrees at the point and up to 57 within 6 m, but the 32 m
grid quad calls it walkable (it knows only its ~21 degree mean). The detour leads onto ground too steep to climb; the straight
line crosses only ~28 degrees. **Coordinator: go** on the hybrid session's follow-up: in the rebuilt quads (the obstacles' 1 m
raster), also block cells whose fine slope tops ~35 degrees, then rerun this hill walk. A slope pass over the whole grid is a
builder change of its own, priced and paired separately later. (The final guard code, df4c292b, still needs one hill walk.)
**Slope diagnosis withdrawn (hybrid session, 11-08 ~10:00):** on the coarse terrain hy0's straight track crosses 37-42 degrees,
and its walker climbed the same 41-43 degree band 1 m from the jitter spot; nothing solid stands there. Both cut styles jitter at
the same place, 4-5 m past the hole's corner, with an N-S reversal at 1-2 m/s: path reversal, not a block. A 35-degree cut would
take 30-55 % of the rebuilt quads and pass only by detouring, so the slope block is held. The lead now: the rebuilt faces take
their heights from the 32 m grid, so their planes sit 1.4-2 m off the hillside and the walker may flip between faces. Next, with no
build: the hy4 hill walk on dev 7f9fe7c8 (df4c292b in, so also the guard's final hill proof), logging the walker's engine face
each second and the path corners. If faces flip, the fix is rebuilt faces taking terrain heights at their 1 m lattice points.
**Found (walks 20261108_101803 hy4, _102042 hy0, DLL f7830cb3 with df4c292b): the engine drops an agent's navmesh face once he
stands ~1.5 m above its plane, and it's map-wide.** The final guard code is proven on the hill: no reachability lines, no crash.
hy4 lost face 559030 at +1.52 m (kept at +1.47): a 30 m triangle from the hole's corner to grid corners, with the convex hill
1.7 m over it. Off the mesh, the walker turned back onto the face over and over, which is the jitter. hy0's plain grid also lost
the mesh, from +1.79 m on quad 9227, for 3 s and 9 m, and found it again by luck. (Below: see the correction under (b).) Offline on
the twin with live's flags: in **28.9 % of dry quads the ground rises more than 1.5 m above the plane somewhere** (41.9 % over 1 m;
worst 19.9 m), so live AI on convex hills anywhere can lose the navmesh and stall or jitter. Fix options priced by the hybrid
session: adaptive split into 16/8/4 m cells (~+740k faces on the window, heavy, A* explores more); a zero-face lift of grid points
(overshoots); and refining only the faces round holes (+60k on hy4). **Coordinator:**
(a) go on refining the faces round holes now, since 255 of 257 big rocks sit on slopes;
(b) first price an engine fix: find the ~1.5 m above-plane tolerance and see whether it's patchable under the engine-patch rule
(behind a switch, default 0), checked against layered places such as bridges and wall walks;
(c) the map-wide grid item goes to the hybrid session after (a): the engine fix if it holds, else a split + lift pilot on the
window, with frames and path-query timing. (Memory: navmesh-grid-gap.)
**(b) done: the window is patchable** (hybrid session, TaleWorlds.Native 1.5.6, read-only RE with the key bytes re-checked).
*Correction:* the window is |dz| < 1.5 m **both ways** (0x3fce40: andps abs, comiss), so "2.4 m under kept" above was the 2D
nearest-edge fallback (0x403e00). When that picks the neighbour, the agent steers back to it, which is the jitter. The 1.5f
constant (0xB2FDFC) is shared by 275 instructions, so the patch hooks the two agent-only call sites instead: keeping his face
(A1 at 0x3fce72, 13 bytes) and the 2-hop neighbour search (A3 at 0x40481a, 12 bytes, still ranked by |dz|), with caves and
cave-held windows. Scene lookups (0x4cb540) and the fallback (shared with AI code at 0x698731) stay at 1.5. Offline on the twin,
dry quads where an agent on the ground leaves the window somewhere: 48.1 % at ±1.5, 17.5 % at ±3, 9.6 % at ±4. Layer risk at
±3: no new snap-up; snap-down only where his own layer has no face in reach (a low bridge deck, a ship deck over a pier); siege
walls out of range. **Coordinator: go**, default 0, windows as switch values, ±3 first. Proof: the hy4 hill walk on against off;
layered smokes (a bridge crossing, ship boarding at a pier, a siege wall walk, a town interior); and R4f with the patch on. The
default flips only after all are clean, plus a playtest line. hy7 was rebuilt at fit tolerance 1.0/1.0 (the 2 m under was
unsafe), ticket 37016 in the same slot.
**The patch's final form** (claude/nav-face-window: origin/main 59390cc0 plus the walk line mode, the patch, and world arming;
default 0): the windows are in force only inside the world and go back to 1.5/1.5 when it ends, by either route. No byte restore:
at 1.5/1.5 the caves run the original instructions, which is safer than rewriting code under ticking workers. **Proof queued,
all at ±3 m:**
- the hy4 hill walk, on against off (front slots);
- Mini smokes, on main plus the patch only: siegespike (against SIEGE_m3), interiors, navalplay at town_EN1 (crew on deck beside
  the quay and sailing out), and R4f (against 20261108_062109);
- a walk over stone_bridge_wide at native site 49 (35 m span, 3.1 km from Sargot), on against off.
**hy7 built 11:19** (fit 1.0/1.0): 75,167 faces round obstacles against hy5's 38,845, so the navmesh grows 568k -> 605k (+6 %);
splits 815 at 16 m, 496 at 8 m, 241 at 4 m. Still over tolerance: 195 rebuilt faces (steep even at 4 m) and 8,864 neighbour
faces, kept whole. Its hill and level walks (patch off) are queued behind the hy4 pair.
**The hy4 hill pair passes at ±4 m.** ±3 (run 20261108_114444) worked as designed but fell short on this face: kept to +2.96 m,
lost at +3.0. OFF (13:04): FAIL, stalled at the original jitter spot (5277, 2534), a clean baseline. **±4 (13:08): PASS**, the
line walked in 18 s on a 41.0 m planned path, stuck 0.0 s, 2.79 m from the rock's centre (r 1.40, the hole's clearance held).
The engine face never went to -1; the largest gap over the face plane was +3.27 m on the 30 m triangle 559030.
**Plain grid, the map-wide proof (hy0 ±4, 13:11): holds.** The line walked in 19 s on a 40.4 m path, stuck 0.0 s, and the engine
face never went to -1. At the stock window, walk4's hy0 run was off the navmesh ~3 s on quad 9227 at the same spot. (The verdict
reads FAIL only on the rock-clearance clause, 0.90 m; hy0 has no holes, so that clause can't pass there.) So ±4 holds on both face
kinds. Next: hy7's walks (the fit, patch off), then the Mini ±4 smokes (bridge, naval, siege, interiors, R4f with face census).
**hy7 (the fit, 1.0 / 1.0, patch OFF) passes both walks: the rock-on-a-hill case is fixed on the hybrid path.** Hill (13:14):
27 s, 41.4 m planned, stuck 0.0 s, 3.05 m from the rock's centre (r 1.40), face never -1. It went round the east side and climbed
the 40-degree slope at 0.9-1.6 m/s for ~12 s without stalling; hy4 stalled there. Level (13:18): 14 s, 42.7 m, stuck 0.0 s,
3.00 m (r 1.60). Cost: +36k faces round obstacles, the window's navmesh 605k against 568k (+6 %), 83 s of a 445 s build.
**Coordinator:** -NavFit 1.0,1.0 is the hybrid pilot's default. Follow-up planned, not run yet: port nav obstacles + fit to
main's builder path (the user's complaint was about the live world), with its cost, a whole-map build and the same walks.
**The ±4 patch smokes on Mini (navface-r2, with face census), so far:**
- **Siege:** as the three stock runs (ram at the gate, gate held, ladders unreached, undecided at 180 s).
- **Interiors:** the four stock runs line for line.
- **Patch-off references:**
  - R4f: mean 52.2, p95 74.8; 1.94 % of 48,206 human samples off their face's window (up to 21 at once), none faceless or under
    water.
  - navalbattle: 14.2 % of crew samples off their window.
Bridge, navalplay, R4f ±4 and navalbattle ±4 are still to come.
**Faults these smokes turned up in the live world, patch off (not the patch):**
1. **Bridge at native site 49** (stone_bridge_wide, 3.1 km from Sargot): the walker never set foot on it; the planned path went 88
   m round against 65 m straight. The deck looks unjoined to the bank navmesh, and he fell 38 m into the gorge.
2. **Sea battle:** nobody killed in 240 s, though the boarding bridges connected and both teams got naval AI; crews off the
   navmesh may not reach each other.
3. **Siege:** attackers never reach the ladders in any run.
Owners to be decided once the ±4 arms are in.
**±4 verdict (hybrid session, shared notes navface_smokes_and_port_plan.md): no smoke got worse.**
- R4f: mean 52.0, p95 74.5, against 52.2 / 74.8; soldiers off their face's window 0.67 % against 1.94 %.
- navalbattle, bridge, siege, interiors: the same as stock.
- The navalplay off control is still queued. The default waits for it and for the user's playtest line ("AI on hills, no
  back-and-forth jitter").
**Owners now:**
1. **Bridge (hybrid session):** build_native_scene.py's navmesh step (2484-2498) gives every grid point within 24 m of a
   bridge's road line the deck height. The stone deck is a few metres wide, so walkable faces probably span air beside it. A
   `navprofile` run and two deck walks (claude/walk-deck-spawn) confirm it; then the fix behind a switch.
2. **Siege ladders (S5): the test's parameter, not a join fault.** att100 trips native's one-lane "shock assault"
   (TacticBreachWalls needs more than 100 men for all lanes), so only the ram goes, at ~0.8 m/s, barely reaching the gate in
   180 s. "foot -> top False" was measured while the ladders' faces were off (LadderFaceGate). S5 made the load-time join check
   test each climb alone (two had "joined" by 57 and 66 m detours). Proof: att150 secs360, queued. SIEGE uses att150 from now on.
3. **Sea battle with no kills:** unowned for now.
4. **See-through far rocks over Sargot's trees (S2):** the user's screenshot of the closein run,
   `user_reports/20261108_1731_seethrough_rocks_closein.webp`. They are castle_village_V7_2's tall rock and cliff pieces,
   600-800 m from Sargot's gate at bearings 321-337°: ROCKB's bisect shows hiding the streamed settlement pieces removes both, and
   nothing else does. They are not shells, stand-ins or fades (ROCK_a). The user confirmed the target ("Yeah it's those 2").
   The likely cause: the native scene sits them on its own hill, our ground is lower, so they float, and the haze dissolves their
   open bases. ROCKC_a measures the float. If confirmed, the fix is the current builder's ground under native pieces (S5), never
   hiding the cliffs.
   **ROCKC: not floating** (0 entities over 5 m above our ground; the masses are embedded and rise 59-71 m to z 112-128). They are
   vlandia_village_i's own backdrop cliffs, 135-250 m from the village centre, in the band where the builder lays world ground,
   standing as bare spires on flatter land with sky through their arches. **With S5** (handover `s2_region1/ROCKS_FOR_S5.md`):
   native's ground there against ours, then either native's relief under and behind them, or the right open-world treatment
   if they are pure backdrop. Behind a builder switch, with gate shots, plus a census of other villages' backdrop cliffs.
   **S5 found it (s5_region1/ROCKS_FIX.md):** the village sits in a bowl and native sets these east-rim cliffs (rock_cliff_a/b)
   into the bowl wall. Our own ground stops at the steep bank, so behind the cliffs native stands 16-54 m (median 34 m) above
   ours, and the one-sided cliff shells show their open backs from outside. Fix c02fce93, `--cliff-backing M` (default 0,
   byte-identical off): behind each kept cliff whose native ground rises 5 m within 20 m, own ground runs on to the bank's crest
   within M m; the settlement's level is unchanged; towns, castles and villages only. **Map-wide:** 1,877 cliffs in 293 of 506
   settlements have native ground over 15 m above ours behind them (villages 1,314; castle_village_V7_1 near Sargot has 63).
   Proof: twin builds cb0 / cb1 of Sargot's window (fronted), then shots from the gate at 335° and from 300 m.
**Port of the rock fix to main (hybrid session):** go on steps 1-3: a byte-identical off check, a scratch whole-map build, and
walks on / off. Cost: +12 % faces (5.25M -> ~5.9M), +~20 min of build, ~12 GB at the navmesh stage.

## The region

Sargot = town_V1 (vlandia_town_e), on cwe_naval_g2 at scene (15779, 20706) (campaign x 50; NavalDLC
settlements.xml). Census script: the coordinator's scratchpad `region_census.py <km>`.

**Region size (user, 2026-11-06: "3 km core"):** At this map's scale 10 km round Sargot holds 163 settlements: 18 towns, 69
castles and castle villages, 54 villages, 21 hideouts (west Vlandia, south Battania, the western Empire, Quyaz) -- about
a third of the map, not one region. The **3 km core** below is region one; the 3-10 km ring is region two.

The 3 km core (24 places):
- Towns: Sargot, Charas (town_V7, 1.9 km S).
- Castles: Talivel (castle_V7), Usanc (castle_V1), Veron (castle_EW5), Ab Comer (castle_B1), Thractorae (castle_EW4).
- Villages: Echarfurd, Savinth, Calioc, Chornad, Mot (Vlandian); Rodetan, Talivel, Usanc (castle villages);
  Ab Comer, Inveth, Fenon Etir (Battanian); Gamardan, Veron (imperial); 15 in all.
- Hideouts: hideout_seaside_11 (2.6 km S), hideout_forest_6 (2.8 km NE).
- Right Whale bay coast (Sargot has no port in NavalDLC's settlements).
- **A campaign-navigable river** (checked 11-07 in live's native_ship_lanes_cwe_naval_g2.tsv): its mouths (lines 116, 117)
  meet the bay 2.85 km north-west of Sargot, at (14340, 23167), on the core's edge; its channel (line 410, about 2.1 km in
  the world, 230-320 m wide, 5-13 m deep) runs west-north-west out to 5.3 km, into region two. Already built by the
  river stages. The streams 1.7 km from Sargot (reaches 611-616, water at 52-58 m) are not sailable.

## Box 1: the 2-hour playtest (plan)

When the pairs are in, the user plays 2 hours with `Play Sargot (all on).lnk` (repo root: a new quick-start campaign at
Sargot's gate on Mini, live's settings, battle_morale on). Nothing else runs meanwhile (the test queue waits on any game).
Passes if there is no crash, no freeze over 10 s, and nothing the user calls broken that a pair calls proven.

A route through the region's lists, about 15 minutes each:
1. Sargot inside: the market, the tavern (drink, a board game, hire), a brawl, the keep and the hall, the dungeon stair.
2. The arena: practice, then a tournament if one is on.
3. Out of the gate: a lord's camp outside it if one visits; the road to Charas, its travellers, and roadside happenings.
4. A village (Echarfurd): a day job, a notice-board job, a notable's quest.
5. The countryside: hunt a deer or boar, butcher it; fish at the bay; gather herbs; camp for the night.
6. Night: torches, the town's curfew gate, the watch.
7. A fight: a bandit party near hideout_forest_6 or on the road -- your army breaks or theirs; their pursuit if you run.
8. The hideout: clear it.

How to report: say "screenshot" in a message to have the moment captured (tools/snap.ps1), and "finish" at the end;
every report goes to the lane that owns it (Lanes, below).

**Ready-to-playtest checklist (the user's /goal 11-09 19:15: "keep going until region 1 is fully ready to play test").** The
playtest runs Mini (cwe_naval_g2) with main's DLL; the shipping profile is embedded in the DLL, so Mini's settings file (which
names none of the frame levers) gets every shipping flip.
1. Box 4 open rows, all queued after the frame sets: worksites (122a), questscenes + ambushes (122b), hunting (122g, G3's
   r1-wildlife), gathering (122h, the same branch), questlines + hideoutboss (122j, S5's 9c7f50c6 once pushed).
2. Box 5 rows on live's settings: permanent + witnesses (122c), callhelp + haillords (122d), formations + marchcolumn (122e),
   arrivals + roadsnap (122f, G3's r1-arrivals-roadsnap), closein (122i, main e5efb48e; the 11-08 run expired unrun).
3. Merges after their pairs pass: claude/r1-wildlife-onmain (e2f751f2), claude/r1-arrivals-roadsnap-onmain (f0314b89),
   S5's questline fix; S2's editor_list_skip + far_shell_scratch_weight flip.
4. The playtest build itself, on final main: one Mini run started the shortcut's way (new quick-start at Sargot's gate) with
   gate shots checked by eye before the user sees it, and play:saveload (save -> menu -> load).
5. The user's machine for the 2 hours: lanes idle, the queue empty, AWCC / OneDrive quiet.
Frames (box 3) and the photo sheet (box 2) carry on, but the playtest's own pass is no crash, no freeze over 10 s, and nothing
the user calls broken that a pair calls proven.

**Focus (user, 2026-11-09 21:00): "Let's focus our work on 2 things: - maximising FPS across the entire game - ensuring the
world looks perfect".** From here every lane and the game queue work on those two: frames in every play context (rides,
towns, interiors, battles, sieges, sea, the whole map, not only R1-R4) and the look (water, banks, cliffs, lighting, seams),
which are boxes 3 and 2 widened to the whole game. The behaviour pairs of boxes 4 and 5 are **parked**, not failed:
- Ran before the park: worksites PASS pair (20261109_201249). questscenes + ambushes **FAIL, clean** (run 20261109_205858,
  main f1823819's DLL, no crash file, 0 "tick failed"). What failed, for whoever picks it up:
  - the census check doesn't know the mod's own issue types (BanditsJobIssue, BountyJobIssue, CourierJobIssue, HuntJobIssue,
    LineIssue, PirateHuntIssue, SmugglingIssue, SeaEscortIssue): a stale test list, not a game fault;
  - after a capped quest fight is won ("victory: Looters -- 0 killed, 5 wounded", the encounter takes the result) a second
    field battle starts one second later with the party's other 15 ("player battle FieldBattle ... 0 vs 15; native aftermath"),
    so "the fight ended" reads false at 60 s; the same shape in ambushes ("Looters beaten (11 standing)" after a victory with
    3 casualties, the menu offering "Try to get away"). This one is a game question: does a won fight end the encounter;
  - Epicrotea's visit wasn't ready when the test asked: the alley handler entered the world 34 s after the alley step
    ("Epicrotea's alleys -- MissionAlleyHandler in the world" at 20:36:05, the step at 20:35:31), and the prison break's
    dungeon "did not load in 60 s". Machine memory was at 97-99 % during the run; the steps want a wait on the visit.
  - the off arms FAIL as they should (street-fight team 1 vs 4; 0 patrols, 0 props, 0 hidden men).
- Not run: permanent + witnesses, callhelp + haillords, formations + marchcolumn, closein (mine, runners stopped 21:05 to
  give their commit back), arrivals + roadsnap, hunting, gathering (G3's) and questlines + hideoutboss (S5's), whose tickets
  sit at the back of the queue as `20261110000000b_f/g/h/j` and run only if the queue is otherwise empty.
- Unmerged while parked: claude/r1-wildlife-onmain (e2f751f2), claude/r1-arrivals-roadsnap-onmain (f0314b89),
  claude/s5-questline-fights (cf148485).

## Box 2: the photo sheet

Each spot shot in our world and in the matching native scene, same camera, same hour, the five light switches on (see
the countryside-lighting memory), named for the real place. Base: SARGOT_ROUTE.md's 13 spots (`pairs.tsv`, 7 in town:
gate_out, gate_in, main_street, market, hall_door, alley, walls_out; 6 outside: road_in, coast, hill_view, field,
forest_edge, village). Added for the region:
- Charas gate and market (town_V7, vlandia_town_g)
- Talivel Castle gate (castle_V7)
- Echarfurd centre (village_V1_2)
- the road Sargot -> Charas at mid-way
- hideout_forest_6's camp
- dusk and night at Sargot's market (torches, the light switcher)

That is 20 pairs, and one sheet for the user. A spot fails if it isn't native's look in the user's eye; numbers
(luma, shade ratio, as S2's 11-05 sheet) go alongside but don't sign it off.

## Box 3: frame-time limit (agreed 2026-11-06: 30 fps)

Measured in play, never loads. The user, 2026-11-06: "let's do 30 fps" (after the 60 fps risks: the main thread, not the GPU, sets the frame):
- riding the routes: p95 under 33 ms (30 fps), mean under 25 ms
- town walk: p95 under 33 ms
- a field battle of 2 x 100 men: p95 under 40 ms
- no frame over 100 ms outside a load, on any route

**The rule for every frame lever (the user, 2026-11-08):** "I don't want to lose any functionality to make fps better. Like
battles should work as expected with collisions." A lever must keep behaviour the same: removing exact duplicates, merging reads
of the same content, moving work off the main thread, or skipping work nobody can see or touch. Every pair shows the behaviour
unchanged, not just the frames. Fewer contacts, reduced AI, lower physics rates and hidden features are out. The three old
battle-speed trades (the crowd contact solver's 3 passes instead of 9-10, the physics substep cap of 2, no AI remount of loose
horses) were restored to the engine's own by the user's choice ("restore all three"): `battle_fidelity_trades`, default 0. The
R4 bar is re-measured with them off. `battle_ai_far` (far AI re-plans half as often in 800+ agent missions, default 1) is a trade
of the same kind, put to the user.

**Machine state for the box's own figures (11-09, G3's GC traces):** with every lane's session and ~40 queued runners up, a
ride sits at 97 % memory load. Available RAM falls from 12.4 GB at game start to 0.65 GB mid-ride, and the CLR then makes
blocking gen2s of 320-485 ms; a native job-wait on main waits out the pause. The user's own play has ~10 GB free, so these pauses
are a test-bench artefact. Lever pairs compare adjacent arms under the same load. The box's acceptance runs (R1-R4) are made on
a quiet machine: lanes idle, no queued runners beyond the run itself, AWCC / OneDrive quiet, and available RAM noted at ride
start and minimum.

Routes (fixed, so runs compare):
- **R1 ring ride** round Sargot, ~4.3 km (S2's n_ride, 4,263 m round town_V1), realistic horse speed
- **R2 town walk**: gate_in -> main_street -> market -> hall_door -> alley -> gate_out
- **R3 road ride**: Sargot -> Charas -> Talivel Castle -> back
- **R4 battle**: 100 v 100 at the route's field spot (town_V1@field in pairs.tsv)

Today: at (15563, 20925) facing 136, everything on: mean 32.8 ms, p50 33.5, p90 41.8, renderer 106 fps, so the main
thread sets the frame (perf run 20261105_174710). The lighting adds 2.8 ms riding and 60 % more frames over 50 ms (S2,
11-05). Occlusion culling saves ~4 ms (26.0 -> 21.9 ms). The limit is not met yet; the perf lane's tree-cost lever
(flora_cells_trees_native trees) is the first lead.

## Box 4: activities (the KCD2 list, in this region)

Each needs a play: test that passes with its switch on and a twin that must fail with it off, run on Mini with live's settings (synced 2026-11-06; every verdict before that ran with the lighting, occlusion and ~50 gameplay switches off, so none counts as proof). "Latest" is the newest
retained run (%TEMP%\cwe_runs, kept since 10-31); "none" = no run there since.

| Activity | Test | Off twin | Latest |
|----------|------|----------|--------|
| Hunting deer and boar | hunting, things_hunt | hunting_off (11-06, wildlife held off) | **things_hunt PASS, clean** (G3 run 20261108_093021, 909589aa export; one word, no off twin: deer found by themselves at 405 m, stalked 36 s, 3 of 8 real arrows hit, killed, butchered -- meat 0 -> 4, hides 0 -> 2, xp 0 -> 68; boar at 209 m, 3 of 10, meat 4 -> 8; no step forced). hunting FAIL on one check (G3 run 20261108_063900: the deer fled 20 m in 6 s -- never passed; a riderless-horse stand-in on a plain scripted position, ~3 m/s); fix 90c48e5e on claude/r1-wildlife (NeverSlowDown for fleeing herds, wolves, packs; `wildlife_run_never_slow`, default 1), rerun queued. **The rerun (G3 run 20261108_082847, 90c48e5e) CRASHED**: Native+0x5EDE99,
an index -1 read in Horse_anim_system on a worker's frame move, 80 ms after a wolf's first bite. That was the first time the strike
clip ever played on a wolf: as_dog names dog_strike_front for it, while as_hog's hog_get_hit_front went through 20 kills clean. The
flight fix itself works (the deer fled at 5.9 m/s mean, 9.2 top, 67 -> 95 m; every check before the wolves passed). Fix 909589aa:
`wildlife_strike_clip` default 1 = the clip only on proven sets (as_hog), so wolves bite with no clip as before today; rerun queued.
Not on main (claude/r1-wildlife), so never live. The branch merges only after a clean hunting pair. **Rerun on eb4e0452 (G3 run 20261108_140846, clean, off FAILs): one on-check fails**: "no fire: the wolves go in: 0 bites", as the second pack (5 wolves, spawned 139 m out) never went in within 60 s (it did in ~30 s in earlier runs). The deer fled at 5.8 m/s mean (8.6 top); the boar strike clip, poaching, the fire pack, wolf shooting and skinning all pass. Likely cause: some wolves spawned on navmesh with no walk to the player. G3's fix: spawn packs only where a path reaches the player (behind a switch), plus a stall log; rerun to follow. **strikekill a clean pair** (G3 run 20261108_081425 on 90c48e5e: strikekill PASS, strikekill_guard PASS, no crash file, no tick failure; the clip resolved at the first strike, act_horse_strike_front index 3354, as_hog has it; guard off: 6 of 6 kills landed mid-clip, 3 by Die and 3 by a real blow, all dead and the game running; every one at progress 0.00, i.e. the clip's first frames) -> `wildlife_strike_guard` stays default 0, out of the shipping profile (e3af0168) |
| Tavern: drink, games, hire | tavern | tavern_off (11-06, alive_tavern) | **tavern PASS pair, clean** (S5 run 20261107_203043, claude/s5-tavern-building 90e7c0ce, merged to main 6cd11492: 2 musicians at their points, a track plays, seated; off FAIL). The musicians' re-seat watchdog puts them back within 1 s. Cause named: UsablePoints.IndexInto -> native MissionAgentHandler.DisableUnavailableWaypoints deactivates the music points (its navmesh lookup misses in-building rooms). S5's clean fix, skipping that call for in-building rooms, comes with its own pair |
| Arena practice and tournament | tournament, arenawatch | tournament_off, arenawatch_off (S5, world_tournaments) | **tournament PASS pair, clean** (S5 run 20261107_163733, in Sargot's own ring: join, bet, match, leave, practice); **arenawatch PASS pair, clean** (S5 run 20261107_192339, main ee30884d) |
| Clearing a hideout | hideout, hideoutboss | hideout_off (hideouts) | **hideout PASS pair, clean** (S5 run 20261107_164512, hideout_forest_6: 15 of 15 men shown, spotted at 340 m by its smoke, takedown, raid in place, cleared, flee, respawn); **hideoutboss PASS, clean** (S5 run 20261107_192339: walk-out, talk, duel won, the camp surrenders, cleared 24 -> 0) |
| Road encounters, ambushes | ambush, roadside, things_road | roadside_off (11-06, alive_encounters) | **roadside PASS pair, clean** (run 20261107_220948: pilgrims came by themselves in 11.3 min; off: none); **things_road PASS pair, clean** (G3 run 20261108_092040, 909589aa export: an 11.4 min mounted ride on the town roads, 15 signs, worst 1.3 min between them against the 3-min bar (6.1 before the fix); 9 wayside finds told (7 placed), 5 patches, the Pilgrims scene 551 m off out of view; off: only the BrokenWagon at 5.0 min, FAIL as it should; fix ef00aa03 `alive_wayside_told_cover` default 1, in the shipping profile, on claude/r1-wildlife); ambushes queued |
| Day jobs and work sites | jobs, worksites | jobs_off, worksites_off (11-06, alive_jobs, alive_work) | **jobs PASS pair, clean** (run 20261107_223109: the notables offer jobs by their own check; off: none); worksites FAIL again with the re-send fix (run 20261108_071314, clean: workers still 45-220 m off mine 124, vines 175 and quarry 263 after 150 s, and the 6 s "stood ... sent again" never logged -- so they are not standing still, or are new each time); per-worker state lines added (b3b9873c: age, walk, velocity, scripted flags, sent / lost). **The state lines name two faults**
(run 20261108_084959, clean): (1) mine and vines workers walk at 1.3 m/s the whole time, but set off from the village itself,
309-342 m out -- with the player 45 m away nearly every point on the village line is in view -- so four minutes of walking
against the test's 150 s; (2) the quarry's two walk at 1.3 m/s yet sit 42 m off for two minutes, off the navmesh: pressed against
ground the grid navmesh calls walkable (as the hill walks found). Fix 8db99055: an unseen spot is worked already; else start at the
nearest unseen navmesh point 50-200 m round the spot, any side, before the village; no 2 m of headway in 15 s, him and his spot
unseen (or 45 s anyway) = put at his point. **The fix works** (run 20261108_142606, clean): mine 1 of 2 spots worked, vines 2 of 2, quarry 2 of 2, all in their loops; the quarry's two were put at their points after no headway; day's end, tear-down and no fade in view pass; off FAILs. The one FAIL was the test: a vines worker at work, 0 m from his point, read off the navmesh (a hillside quad over the 1.5 m face window, the grid gap). The check now counts workers on their way (762fc089). **worksites PASS pair, clean** (run 20261109_201249, main 3c12d812: mine 1 of 2 worked, vines 2 of 2, quarry 2 of 2, all in their loops, the day ends at 17 h, gone beyond 500 m, nobody faded in view; off FAILs; 0 "tick failed", no crash file; the only hang file is the 12 s quit stall leaving the world) |
| Fishing | fishing | fishing_off (11-06, alive_fishing) | on PASS / off FAIL, but not clean (G3 run 20261108_092506: 3 bites struck, fish 0 -> 3, a missed bite gets away, walking off ends it, the men fish in camp; no tick failure, but a cwe_crash.txt from the off test's own code -- a managed NullReferenceException reading f.Point.GameEntity with no fishing point); test fix eb4e0452 (G3). **PASS pair, clean** (G3 run 20261108_152334, eb4e0452: no crash file, no tick failure; off fails on quality, bites, the getaway and the men's fishing) |
| Trading at the market | barter | none: native's own feature, accepted by the user 11-07 ("BARter accept as own feature") -- an on run only | **barter PASS, clean** (run 20261108_135952, main) |
| Notables' quests | questscenes, questlines | questlines_off | questlines FAIL on two combat stages (run 20261108_135952, main, clean): empire_eagle 1-3 played to Success; sturgia_tribute3 [clear] "2 bands broken near Sargot (0)"; khuzait_mares2 [hideout] raid ends "winner none, camp 25 -> 4". S5's causes and fix (claude/s5-questline-fights 9c7f50c6): tribute3's fight starts only after the 46 s deployment window, and the test gave up at 20 s, so the test now orders the Charge as a player would; at mares2's sea-cliff camp (hideout_seaside_11) the reserve defenders were placed 45 m+ out toward their party, on water or rock face ("no ground for its ranks in any direction"), a **game fix** in OpenWorldBattles.SpawnPoint: a raid's defenders spawn on navmesh points in their own camp (HideoutPresence.RaidSpot). Rerun queued with hideoutboss at forest_6 as a regression check. questscenes queued |
| Camping out | camp | camp_off (11-06, camp_pitch) | **PASS pair, clean** (run 20261107_141554: 5 tents, 2 fires, 19 bedrolls, 2 sentries, 39 of 39 men placed, struck clean; off: nothing pitched) |
| Brawls and fist fights | brawl | brawl_off (11-06, alive_tavern) | **brawl PASS pair, clean** (S5 run 20261107_203043, merged 6cd11492: the patron's whole side, 4 townsmen, downed; he lives; weapons and team back; off FAIL) |
| Gathering | things_gather | things_gather_off (G3) | FAIL two checks, clean otherwise (G3 run 20261108_094910: a told patch gathered by the key, food 0 -> 4; a fish landed on foot; off FAILs as it should). (1) "a fisher's pitch by the water ahead": 0 pitches, as in both 11-05 runs. A real bug in Fishing.Saddle: one look 110 m ahead every 4 s, 24 m round it, so a canter's 32 m between looks skips water. Fix: each look samples 70-140 m in 10 m steps. (2) the berries' key press landed in a lord's hail (Wayside.Busy). Fix (test): settle, walk back, press again. **Rerun (G3 run 20261108_154613, 26a6340d, clean): the berries now pass**, using the settle and then the key. One FAIL is left: no pitch on the canter to the sea, though pitches were laid twice earlier on the ride. The likely cause is the test: Remount returned as the mount began, the rider was teleported 1.7 km mid-mount, and he sat in the saddle 1.5 s later. Fix a988d951: the test waits for the saddle and any hail, and Fishing counts why a look found no pitch. Pair requeued, and hunting re-exported to the same tip |

## Box 5: AI behaviours

| Behaviour | Test | Off twin | Latest |
|-----------|------|----------|--------|
| Parties stay in the world, never pop | permanent | yes | PASS pair 11-05 |
| Witnesses report crimes | witnesses | yes | PASS pair 11-05 |
| Folk call for help | callhelp | yes | PASS pair 11-05 |
| Lords hail the player | haillords | yes | PASS pair 11-05 |
| Lords visit, their men camp outside | visitcamps | yes | **PASS pair, clean**: on run 20261107_162756 (everything, budget included: the camp 0.5 ms, 31.3 -> 31.8 with the same 163-man party; its fires or props hidden change nothing measurable), off run 20261106_220940. The earlier "5 ms" compared a 125-man party with 157 after recruits joined |
| Broken armies rout | fieldmorale | yes | **PASS pair, clean** (run 20261106_212110: no crash file, no tick failure; Looters broke at 32 of 120; his army at 31 of 50, 23 of the 24 he did not lose ran) |
| Enemies chase and catch the player | pursuit | yes | **PASS pair, clean** (run 20261107_140403: 4.6 m/s against the rule's 4.6, caught 25 m off by the riders, 36 parties held). Not yet reliable: clean run 20261106_184159 from another spot failed (riders engaged, 0.1 m/s); the 5 s trace is in for the next failure |
| Armies march in formation | formations, marchcolumn | yes | none |
| Fights close in, not stand off | closein | yes | half proven (run 20261108_174232, main, clean): **the player's own fight passes**, with 70 % of the men in reach in 7 s against 10 s off, none out of reach, and the fight clears. The shown AI-vs-AI fight failed on the test's staging: off fell on 15 villagers, on on a caravan of ~8 men against 30 bandits, so "half in reach" couldn't pass. The test now tops the victims up to 30 (committed in the next run gap), rerun queued |
| Parties arrive by road, not appear | arrivals | yes | first run FAIL on both arms (run 20261108_134050, clean): the shown caravan never counts as in Sargot on the campaign, 0 of 29 past the gate. G3: the test's staging was at fault. Sargot's campaign gate stands 112 m outside the world's gate, so the caravan was set 62 m inside the campaign gate and never went in. It now starts 50-160 m out from the campaign gate, with a 150 s walk-in window and the reason logged if it never enters (claude/r1-arrivals-roadsnap 4f5672ae, queued) |
| Parties keep to the roads | roadsnap | yes | first run FAIL (same run): road routing finds almost none ("328 considered, 1 on roads, 38 invalid"); every party to Baltakhand "no road route". G3: the graph is fine (1500 segments, one connected piece, Sargot's gate node 12 m from its campaign gate). **Two real routing faults:** 273 of 328 trips waited for a leg only the main thread builds and never re-pathed (`roads_ai_repath`, at most 4 a frame); and on long roads the coarse simplification cut across unwalkable ground, so the legs were marked invalid (`roads_ai_split` cuts them again until every piece walks). Both default 1 and touch the campaign's per-tick routing, so **a per-tick frame check is needed before merge**. **Frame check passed** (R1 pair 119/120, clean): off 30.1 / p95 53.4, on 29.7 / 53.1; the re-paths cost 3.3 ms over 18 frames (worst 1.01 ms). The functional pair is queued with arrivals; merge after it passes |
| Townsfolk day and night routines | routines, night | routines_off, night_off | **PASS pairs, clean** (run 20261108_065207, main: routines on PASS / off FAIL -- 14:00 shift, dusk recast, fewer out at night, gates shut after dark; night on PASS / off FAIL -- torchlight, lit parties seen farther; no crash file, no tick failure) |

## Lanes (coordinator, 2026-11-07; the user's /goal: "keep going until you've finalised Region 1")

| Lane | Session | Takes |
|------|---------|-------|
| Coordinator | region one (this checklist's owner) | box 5 pairs; box 4's tavern, brawl, camp, jobs, worksites, roadside, quests, barter, road encounters; merges every lane's branch to main |
| Hybrid world | hybrid-world-fork-native `local_1ac87c27` | the world outside the walls (HYBRID_WORLD.md): builds, the rocks/props navmesh fix, ponds, moats, farmsteads; the outside half of box 2's sheet |
| G3 | g3-wildlife-hunting `local_b21f29e0` | hunting, things_hunt, fishing, gathering pairs; box 5's arrivals and roadsnap; **big-battle engine work (11-08, the user: "serious engine work to ... maximise FPS even in big big battles")**: a fixedfight scaling curve from 2x100 to 2x2500 with battlewalkall, then behaviour-identical levers under the no-lost-functionality rule (notes `g3_battles/BATTLE_SCALING.md`) |
| S5 | s5-countryside `local_6871578b` | arena in Sargot's ring, tournament and arenawatch, hideouts (hideout, hideoutboss), the interiors look |
| S2 | s2-light-render `local_d45da698` | box 3 (R1-R4 at 30 fps, the camp's cost) and box 2's pairs inside the walls |
| Assets | assets-hunt `local_ec343856` | countryside pieces for the hybrid world (branch claude/vigorous-noyce-49da73) |

Rules for every lane: a fresh branch off origin/main, pushed, merged by the coordinator; Mini only, one pair per run, one game at
a time; a pair counts only with on PASS, off FAIL, no cwe_crash.txt and no "tick failed".

Off twins written 11-07 (f765b1f5): questlines_off, things_gather_off, routines_off, night_off, hideout_off. Barter is
native's own (no switch of ours): it can only show "on" -- to be put to the user as native completeness.

**Mini's interiors were pockets until 11-07 ~14:40 (S5):** Mini reads its world data from CWEShadow, and
interiors_in_buildings_cwe_naval_g2.tsv was only in live, so every Mini run of the tavern, hall, dungeon and arena -- and the
user's `Play Sargot (all on)` game -- had sky-pocket rooms. S5 copied it into CWEShadow; every *_cwe_naval_g2 data file is now
identical to live's. Earlier interiors results count as pocket results (S5's tournament PASS, run 20261107_143711, ran in a pocket).

**S5's interiors sweep, run 20261107_151833** (Sargot + Talivel, clean): Sargot's tavern, hall and dungeon enter fine in
their real buildings; the sweep's own faults (inside check, the ring arena treated as a room, waits on closed rooms) are fixed on
claude/s5-region1-arena. (a) **all three Sargot rooms badly overexposed** -- the baked probe grid lit them with outdoor light
(the dungeon, outside the grid, fell back to open sky). **Fixed** by S2 (light_window_indoor: a one-probe grid of the room's own
ambient while inside), verified run 20261107_165415 (hall 60 vs 61 on 11-04, dungeon 86 vs 83, brazier lit), merged bf918812;
(b) a Prison Guard 1.63 m under the
terrain at Sargot's prison door: with S5; (c) Talivel Castle's rooms (and every castle's, and Charas's) are shut by design --
only Sargot's are placed in their buildings. Not in region one's lists; put to the user as a follow-up.

**CRASH RISK, hunting (G3, run 20261107_153352):** 0xC0000005 at Native+0x5EEBDC in a native worker's agent tick, reading a
killed agent (state 4, strike-target index -1): the test killed a boar with Die() 1 ms after its tusk blow (act_horse_strike_front,
native's horse kick, with its own collision step). Likely a beast killed during its strike -- reachable in play (wildlife=1 live).
G3: a repro (mid-strike against after) and a play-side guard behind a switch (end the strike before the death), both for real
blows and Die(). Must be settled before box 1.
**Settled 11-07 (G3, repro run 20261107_171202): the TEST, not play.** The crash came from the test helper's own Shoot: an
arrow-missile blow (FillAsMissileBlow) with missile index -1, which native's blow handler looks up out of bounds in its missile
pool. Every live kill (Hunters.Shot, Executions, CombatTier2, DuelMercy) uses a melee blow, and real arrows carry real indices:
no live risk. Shoot now uses the melee blow; the strike guard goes to default 0 if strikekill gets its 6 mid-strike kills clean.

**Hybrid pilot, step 2 (11-07, claude/hybrid-world f4d9da73, module CalradiaWorldEngineHybrid):** three 9.8 km builds round
Sargot, all gates clean, every settlement joined: hy0 (the twin, 536,924 navmesh faces), hy0n (twin + the rock/prop holes:
7,137 obstacles, +7.4 % faces), hy1 (the hybrid: village cores 5.3-5.7 ha against 9-37 ha today, 3,122 croft and 1,889
fence pieces, 563 crag rocks). Next: the walk pair past a rock (hy0 vs hy0n), hy2 (ponds, farmsteads, all obstacles), the
screenshot set for the user.

**R1 hitches and costs (S2, run 20261107_173024; s2_region1/R1_HITCHES.md):** that run 35.9 ms mean, p95 56.9, 36 over 100 ms
(~5 ms spread between runs: only pairs count). Hitches: settlement piece loads 8 (engine read/copy), engine-only 6, FarShells 4
(main-thread chunk reads -- the best worker candidate), village casts 3, sea-raider camps 2, CustomAssets 2; the light window's
buffer swaps followed by 8 long frames. Mean: our managed systems ~10 ms (NativeSettlementLoader 6.5, campaign ticks 1.5), the
engine ~26 ms. Order (coordinator, 11-07): FarShells to a worker, smaller light-window swaps, spawns spread over frames,
CustomAssets at load, a per-frame piece cap; then engine-side pairs (trees, grass, shown agents, shadows/LODs, maxThreadCount).
The hybrid world's cut cores should lighten the loader (an R1 on cwe_naval_hy1 to come).
**Engine threads (the user, 11-07: "Let's do the max thread work now"):** /maxThreadCount 16 made R1 worse (mean 39.4 vs 35.9,
43 hitches vs 36, 5.8 cores busy vs 7.4): the engine's default already uses every logical thread; a cap only removes workers.
The main thread is the limit with the CPU two-thirds idle, so thread work = moving main-thread work to workers
(stream_read_ahead first, its pair queued). **Settled (S2, 11-07):** default 35.3 ms / p95 57.5 / 37 over 100 (run 20261107_181706), 24 threads 36.2 / 56.9 / 34 (182653), 16 threads 39.4 / 60.6 / 43 (174021): no count beats the default. The engine patch (tools/re/ENGINE_PIECE_LOADS.md) moves main-thread work instead.

**Hybrid R1 pair (11-07, 9.8 km window, same DLL):** twin hy0 (run 20261107_190607) mean 21.9 ms, p95 34.6, 38 over 100 ms
(worst 1552); hybrid hy1 (run 20261107_184614) mean 20.1, p95 31.2, 14 over 100 (worst 212): the cut cores take 1.8 ms and most
big hitches. **And the window itself rides at ~22 ms against 35-36 on the whole map**: about 13 ms a frame scales with the loaded
world's size -- the biggest lever found. S2's split: managed +3.5 ms (the loader), engine +9.6 ms (far trees 1.1 M, terrain, 312 far stand-ins, water suspected). **Target world for box 3 = the whole map** (the user plays one seamless world; coordinator, 11-07): the whole-map cost is S2's main target.

**Frame pricing on the whole map (S2, run 20261107_211746; s2_region1/AB_PRICING.md):** standing, loader idle: ~22 / ~27 ms
at two spots, no group big (settlement pieces +1.0/+2.5, far stand-ins +0.4/+1.4, tick children +0.7/+1.3, campaign every frame
+1.1/+1.5, agents +0.8/0, near trees +0.5/+0.2; far trees, grass, water, shadows, physics within ~0.4). **The loader at work
costs +8 / +11 ms** (managed ~5-6, engine ~3-5) -- **in both worlds alike** (S2's correction: the same 5,200 pieces at the same per-piece cost). **The whole-map gap is the standing frame: ~22 ms against ~14-15 on the twin**, from per-entity engine work that runs whether drawn or not (114,072 entity slots walked a frame at spot 1, the 0x1CC4A0 list; 1024 terrain nodes). S2 next: removal pairs (far stand-ins, road segments, flora units) with the slot count. Levers: fewer entities on the whole map, the engine's per-frame entity walk (engine patch), less
loading per metre without visible pop-in (S2); the loader's engine side -- Scene.Read internals, first render (engine patch).
Hitch fixes on by default (af410be0): worst R1 frame 918 -> 361.

**The user on the hybrid sheets (2026-11-07, hybrid_shots_10/_17: twin hy0 left, hybrid hy2 right, 11 spots):** "Yeah
everything looks good except for the weird square of water". The hybrid direction is approved for region one; the ponds' flat
square water sheets are the fix (with the hybrid session), then pond_2's stones and the Talivel/Usanc/gate-road camera spots.
**Pond fix hy4 (11-08 00:36, before/after hybrid_shots/before_after_cwe_naval_hy4.jpg): not fixed.** Reeds stand round the
water and the white boulders are now small stone piles, but the whole 25 m plane still shows as a sharp rectangle -- over ground
the data puts 2-3 m above the water (one vertex 1.2 m under it, ring 0.3-3.3 m over; in-game GetTerrainHeight agrees with the
fine heights). Either the plane sits higher in game than written or the ground is drawn lower. Coordinator, 11-08: ponds off in
the pilot build now; one probe run (the plane's z and bounding box against the builder's, terrain heights at its corners and
edges, a top-down shot) before any more pond work -- if the ground is drawn lower, it matters for river shores too.
**Probe (run 20261108_011943):** the plane sits at the written z and is flat; the ground equals the files (corners and edges 0.3-3.3 m
over the water); from 60 degrees down only the true patch shows, at eye height the whole rectangle. The water type is not it (Canal
Clean and Muddy Puddle identical, A/B 01:32-01:35); the shader has no depth offset (water.rs, watermap.rsh). Open: is the ground
drawn lower than its heights at eye-level distances (terrain LOD)? hy6 tests it with flagpoles planted at GetTerrainHeight on the
banks, plus shore-cut strip water (--hybrid-ponds, off by default).
**hy5 sheet (ponds off, 11-08 01:56, hybrid_shots_cwe_naval_hy5_10/_17.jpg, 9 spots x 2 hours) sent to the user.** The gate road
shows Sargot; Usanc stays hidden by woods in both worlds; at Talivel the twin shows the castle across its native lake, the hybrid
has birch wood there (the lake went with the cut core) -- the user's call.
**hy6 marker test (run 20261108_023812): the ground is drawn at its data** -- 8 flagpoles planted at GetTerrainHeight on the banks
(0.3-3.3 m over the water) stand on the visible ground. So hy2-hy4's squares were the water pass drawing a full plane over higher
banks at eye-level angles (no depth offset in the shader, so the mechanism is still unnamed). Shore-cut strip planes fix the
outline (pond_2 reads as water in a hollow) but 0.5 m rows staircase on diagonal shores and the grid's ~17 m diamond still reads
flat from close. **Coordinator, 11-08: ponds parked, off for region one** (the user's one complaint goes with them); the finding
goes to HYBRID_WORLD.md for the river work -- river planes are cell rectangles over their banks too.
**Water look, 11-09 (the user asked "Is all our water fixed?"; S2's six real spots in cwe_naval_g2 at 10:00, run
20261109_190203, s2_region1/water_1109): not fixed.** One spot looks right (Enoisa's river). Aeoria's river has straight,
terraced canal banks. Three are broken beyond the eye-level plane edge: the "8 m falls" near Ataconia (castle_village_EN6_1)
shows square water blocks and no falls; the falls near Danara (village_K6_3) leave a water patch on the slope and a thin line on
the hill top; the navigable river near Mareiven (village_V2_1) has a tree standing in it. Two shots had a bad eye height
(Mareiven at the waterline, Mabwaz's lake from under the water). S5 diagnoses offline from the build data (plane cells and z
against fine heights, the falls' plan, the flora water mask) and brings a fix plan; no rebuild before the user's OK.

**stream_piece_merge=3 (S2, R1 pair back to back, branch e3c498ae):** mean 35.1 -> **30.4 ms**, p50 33.2 -> 25.6, p95 55.1 ->
51.5, over 100 ms 43 -> 30 (without the screenshot frames); settlement loading 42.5 s -> 20.4 s (5212 -> 1939 reads, 9.0 ms
a merged read). No visible change (s2_region1/merge3_onoff.jpg, sent to the user). Merged after the interiors and siege smokes on
the merged build. Still over the bar: the rest is the whole map's standing frame (removal pricing next).
**Interiors smoke on merge=3 (run 20261108_002639): FAIL** -- "town_V1: interiors not ready after 60 s (tavern True,
lordshall False, prison True)"; all three still entered fine (inside ok, worst frame after an entry 122 ms against 98). The same
mode without merge (run 20261107_172018) was ready at 53.6 s, so the check is near its limit, but with merge the settlement was
in at once and the hall lagged behind. **S2's reading (checked against both logs): the test's clock, not the merge.** The clock starts
at "settlement in", which merge brings ~14 s earlier (base: test began 17:15:05, Sargot in 17:15:19; merge: Sargot in before the
test began). From the interiors' own load start the rooms are ready at the same pace (hall 86.2 s vs 93.6, within run noise):
they have their own governor slice, one forced start per 5 over-target frames, merge or not. Coordinator, 11-08: no regression
on the entries; merge=3 goes to main once SIEGE_m3 is clean. The test's clock moves to the test's start (60 s bar kept). The
real lever: merge the interiors' pieces too (fixed per-read cost: 324 pieces -> ~110 reads, ~3x sooner, no extra cost a frame),
behind its own switch, paired on the INT sweep with town-walk frames (S2).
**SIEGE_m3 (run 20261108_004403): clean** -- Sargot 386 -> 129 pieces, siege layer 17 groups / 606 mission objects / 0 failed,
100 v 60 to "time, undecided", attackers inside from t=125 s, no exceptions, empty rgl error log; frames t=95-180 s mean 26-32,
p95 33-48. Swap counts "292 of 292 replaced peacetime roots found and hidden", "322 of 339 prefab roots found": no no-merge run
of this mode retained, so SIEGE_m1 is queued for the baseline. **Merged to main a96a294e** (stream_piece_merge and
interiors_piece_merge both default off); the default goes to 3 when SIEGE_m1's counts match.
**R1_m6 (S2): keep 3.** k=6: mean 29.5 (30.4), p95 53.5 (51.5), p99 79.0 (72.5), over 100 ms 53 (34); 1060 reads at 14.7 ms
(worst 151): past ~3 a read stops being a fixed cost. **Split by frames that read a piece (8 %, mean 56.2, p95 87.6) and those
that read none (92 %, mean 27.2, p95 42.7):** with every read removed riding still misses the p95 bar -- the no-read frames near
Sargot and the villages are the next target (~50 % over 33 near towns, 7 % in open country). A read frame costs ~29 ms more,
~15 of it inside our read+copy timers; R1_m3ra carries the loader's whole-step split. Next (S2): frameab near the walls and
a village with town-only removal groups (agents, drawn pieces, light cycles, particles, light-window swaps, tick children).
**TOWN (S2, run 20261108_023153): no town-only group is a lever standing.** Standing means: outside the walls 21.6-24.8 ms, inside
the gate (823 agents, 677 people) 27.0 / p90 29.6, at village_V6_2's gate 24.8. Top deltas: drawn settlement pieces 2.3 ms at the
village (0.7 walls, -1.2 inside), agents' render 1.2 at the walls, tick children 1.2 at the walls; agents' AI and physics, 171-201
lights, 102-126 particle entities, the light window: all within +-0.6 (noise +-0.7). **So standing in Sargot meets the bar; the
near-town frames over 33 ms come with moving** -- streaming, spawns and catch-ups, late physics, objects coming into view. Next:
"ridewalk" (a main-thread profile per 30 s window with 150+ frames over 33 ms) on R2 and R1_m3ra, both moved up the queue.
**R2_split ridewalk (S2): the slow moving frames wait on physics.** The main thread's share of samples in the physics join
(0x28ECE <- 0x3683FE <- 0x5B1EEC: the mission tick's join on the PhysX step) grows with the window's slowness: 26.3 % at 0-45 m
(472 of 853 frames over 33), 23.4 %, 12.7 %, 5.4 %; 9.9 % standing; 4-8 % inside Sargot with 823 agents (so agent count alone
doesn't do it). The worst windows had 24 battle tiles, three castle/village loads, 17 light-window swaps and 825 party catch-ups.
Suspects: static bodies added while moving (pieces' and tiles' SetPhysicsState / CreateVariableRatePhysics -- the broadphase
insert lands in the next step on the physics thread, outside our timers, which fits read frames costing ~14 ms more than timed)
and agents spawned/teleported. Proposed: pricing pairs (no var-rate bodies on pieces; static body adds deferred to N a frame,
behind a switch; party catch-ups thinned). The run ran out at 720 of 784 m; R2 now 11 min.
**Hybrid R1 repeat (11-08, 9.8 km window, same DLL, live settings): confirmed.** hy5 (the pilot, run 20261108_034409): mean
18.3 ms, p50 16.4, **p95 28.4**, p99 42.4, over 100 ms 17, worst 640; twin hy0 (03:52): 20.2 / 17.5 / 32.7 / 51.0 / 47 / 3010. With
the first pair (hy1 20.1 / p95 31.2 / 14 against hy0 21.9 / 34.6 / 38): the cut cores take ~1.9 ms off the mean, 3.4-4.3 off
p95 and ~60-65 % of the frames over 100 ms; the twin's 1.5-3 s frames don't occur. **The hybrid window meets R1's p95 bar.** The
whole map (the user's world) is still ~30 ms mean: the window's lead is world size (S2's ~13 ms) plus the cut cores.
**R1_m3ra (S2): read-ahead dropped** -- 21.0 s of loading against merge 3's 20.4 (the merged files are warm already). Its frames
don't count: the ridewalk sampler suspended the main thread (a 3089 ms frame after a handled AV in its unwind) -- **rule: no ridewalk
on a pair arm**. The split with the loader's whole step: read frames 15 %, mean 47.8, loader step 16.2 ms (read+copy 11.2, ~5 ms
other: deferred bodies -- PhysicsLaterStep and a read stack on one frame); no-read frames mean 28.2, p95 43.0. Physics join 8-30 %
of the profiled windows, highest leaving Sargot. **Pair queued, moved up: R1_bo0 / R1_bo2** (stream_bodies_own_frame=2: a frame
whose deferred bodies took >= 2 ms reads no piece; 97d31671, default off).
**R1_bo0 (run 20261108_040332, merge 3, clean baseline): mean 28.6, p50 24.6, p95 48.7, p99 70.7, over 100 ms 28 (4 shots).**
Against R1_m3's 30.4 / 51.5: the run-to-run noise is ~2 ms mean, ~3 p95. Deferred bodies 0.0 ms on R1 (nothing queued for
settlements), so the pacing switch can't act -- bo2 withdrawn. Read frames 14 % (mean 44.7, loader 16.3 ms); no-read frames
mean 25.9, p95 39.1. **The gap to the bar is whole-map work:** the windowed twin hy0 rides R1 at p50 17.5 / p95 32.7 with no merge
and more loading (46.2 s), the whole map at 33.2 / 55.1 (merge 1). The twin frameab rerun splits it: standing (terrain nodes,
far stand-ins, render) or moving (PhysX broadphase over the whole map's statics -- then far statics' physics off beyond N km).
**Twin frameab (hy0, run 20261108_053627, window spots): standing explains 5-10 of the ~15 ms.** Spot 1: twin 14.9 mean (p50
14.4) against the whole map's 19.8 (PROF, settled) to ~22; spot 2: ~16.8 against ~27. No group explains the gap in either world
(twin groups within +-0.4 ms, apart from agents 0.3-1.1 and pieces ~0.4; far physics is noise on both), and entity count is ruled out
(42-80k slots against 149k, but 28k removed priced < 0.03 ms per 1000). What is left grows with the world itself and has no switch:
terrain nodes (1024 against 36) and the physics scene's statics (the PhysX join is 8-13 % standing, 23-26 % in R2's moving windows).
Next (S2): PROF on the twin at window spot 1 (3164,4085,255), the same words as Mini's PROF, for a function-level diff. Terrain
work -> engine-side far-node culling; the physics join -> fewer far statics in the physics scene, paired on R1. (Notes:
s2_region1/AB_PRICING.md, "Twin frameab".) Queue: stalled 04:03-05:16 on the withdrawn bo2's leftover autotest.txt; cleared.
**R4 baseline (S2, run 20261108_054743, merge 3, big100 at town_V1@field, 81 v 78 standing at the start): mean 29.8, p50 23.1,
p95 51.7, p99 66.2, worst 151, over 100 ms 4 (at 9, 33, 43, 67 s) -- misses the battle bar (p95 < 40) by ~12 ms.** It
under-measures the fight: the defenders were gone within ~40 s, so most of the 120 s window is the survivors walking the aftermath.
**R4f queued (coordinator, behind the twin PROF):** the same 100 v 100, battleframes:35 -- only the fighting third, still the agreed
2 x 100 bar (big200 would be a harder bar than agreed). One hang sample: CustomAssets.Read parsing an asset's JSON inside a mission
tick (lazy first use; `assets_build_at_load=1` front-loads it -- a 0 s sample, not a slow frame).
**R4f (run 20261108_062109, main 5c40f6d2, the fight itself): 843 frames, mean 41.6 ms, p50 40.3, p90 52.7, p95 59.1, p99
72.7, worst 142, over 100 ms 1 -- the battle bar (p95 < 40) is missed by ~19 ms.** 79 v 84 fighting at 25 s (163 active
humans), 6 v 67 by 55 s (68 fled). Our world systems are small in the long frames (OpenWorldBattles 32-301 ms only at the fill and
the end menu); the fight's cost is engine-side, ~15-20 ms over standing here. Clean: no crash, no tick failure. -> S2's battle
hunt (a PROF inside the fight window), together with the scene-object lever (the mission tick grows with both).
**BHUNT (S2, R4f's words + battlewalk; the sampler adds ~1.5 ms): the fight waits on physics.** 820 frames, mean 43.2, p95
62.6, worst 213, 5 over 100 ms; 222 agents active, falling to 180. In all four 10 s windows the main thread waits on the PhysX
step (0x28ECE <- 0x3683FE <- 0x5B1EEC) for 35-40 % of samples: ~16-17 ms of every 43 ms frame, against 1.6 ms standing at spot 1.
Scene tick 9-10 % (~4 ms), render chain ~14 %. Next: BHUNTA (`battlewalkall`, 316ea0d7: every thread's stack every ~25 ms) to
name what the step does, fronted after the im2 pair. Levers, cheapest first: (1) the physics tick rate in battle, a switch
priced by an R4f on/off pair; (2) fewer static bodies in the fight's broadphase, which waits on ROOTS; (3) agent-vs-agent
contact settings.
**BHUNTA (S2, every thread sampled; a bigger fight, 363 -> 260 agents; its frames don't count): the physics wait is a serial chain,
not a full CPU.** The main thread spends 41.9 % in the join, on the event at physics-world +0x318 (0x28E70 <- 0x3683E0). The PhysX
step's own job (0x46FB0 -> 0x4A1530 -> 0x371050) sits 45.8 % in a condition-variable wait (0x3714E9) for the world's "simulate
done" byte (+0x98). The ~12 job threads with physics on their stacks are each 8-11 % busy, about 1.2 cores in all, and the
process otherwise idles. So the 16-17 ms is the latency of a mostly serial PhysX chain hopping between workers: more threads
won't help, less physics work a frame will. With up to 2 substeps a frame, halving the rate should roughly halve it, and
hp0/hp30 prices exactly that. If hp30 falls short, the next step is what keeps the chain serial: one big contact island of
fighters, or the broadphase over the whole map's statics (the duplicated hideout bodies).
**hp0 / hp30 void:** hp30 logged "PhysX at 30 Hz (configured ? = ? Hz) -- NOT applied" on every frame, 9,103 lines. On 1.5.6
PhysicsTickRate's site check included two rip displacements that moved, and it read the config global from an unmapped
address. So the rate never changed, and frameab's "physics 30 Hz" group had been dead since the port. No live feature uses it
(only FrameBudgetAb), and the start-up patch table is all ok. Fix bd858f8b (S2): a masked search finds the site (canon 0x365E0B =
0x36655B on 6aeb01c6, in EngineMapOverrides), the global comes from the site's own mov, and there is one log line per edge.
hp0b / hp30b are queued together (014 / 015). **The fight's size varies:** big100 doesn't stop other parties joining (R4f ~160
agents, BHUNT 222, BHUNTA 363, hp0 299 at the end; hp0 itself ran mean 58.7 / p95 91.3). So every R4 number now carries the
agent count (start, mean, peak, end), and only pairs of matching size count.
**hp0b / hp30b: no verdict.** The switch applied, once per fight: "PhysX at 30 Hz (configured 26.52 = 26.5 Hz)". The configured
rate is already 26.5 Hz, so 30 Hz raised the step rate instead of halving it. (The "2 substeps at 60.8 Hz" premise came from a
code comment, not this config.) The two fights differed 1.65x in size: hp0b 393 agents at the start (mean 359) ran mean 51.2,
p95 75.5; hp30b 248 (mean 217) ran mean 50.3, p95 71.6. **Next:** hp0c / hp20 (20 Hz, the engine's own value-0 rate), both
with `set:party_witnesses=0` for the measurement only (joiners may come through Witnesses), counted only if their start counts
match within ~10 %. Queued after worksites. If 20 Hz wins, the default waits for a playtest line on ragdoll, horse and collision
feel.
**hp0c / hp20 void too:** the fights started at 248 against 388 agents, so witnesses off didn't hold the size (cause unproven).
hp0c (configured rate): 248 / 223 mean, mean 55.1, p95 77.3, 8 over 100. hp20 ("configured 24.27 = 24.3 Hz", applied once):
388 / 354 mean, mean 52.0, p95 70.6, 2 over 100. hp20 is lower on every line while carrying 1.56x the agents, which is
suggestive only. The configured rate read 24.27 here against 26.52 before, so it isn't a constant (adaptive?), and a fixed 20 Hz
is a smaller cut than assumed. **Next:** a fixed-roster R4 behind a test word (no joiners, exactly 2x100, the bar's own
definition), which R4f's words use from now on. Then hp0 / hp20 on it, both arms at once, FIFO. And find what drives the
configured rate.
**Answered (S2):**
- **The sizes:** both rosters were filled to exactly 100 and the fight held ~200 fighters in both runs. hp20's extra ~140 agents
  were a passing lord's party (Ovagos', 121 men, 310 m off), counted because "agents" meant every agent in the mission. So every
  R4 figure so far includes bystanders.
- **`fixedfight`** (90fbdb4d, test-only, now in R4 / R4F / BHUNT / BHUNTA): from t=8 s it hides other parties' men, freezes
  parties within 3 km, forces witnesses off and cuts each roster to exactly 100. The frames line reports the fight's own fighters
  and the PhysX rate (mean / min / max).
- **The PhysX rate is frame-adaptive** (RE, 1.5.6): every mission tick (0x5B0497-0x5B0512) the step period moves 1 % toward the
  frame time, rate = clamp(1/P, 20, 90). So 26.52 and 24.27 Hz were just the fights' start frame rates (37.7 and 41.2 ms
  frames). At 50+ ms battle frames the rate already sits at the 20 Hz floor, so lever (1) is most likely already spent. Going
  below 20 Hz means overriding the floor (0xB30194), which changes physics feel: the user's call, not taken.
- R4F_ff0 / ff20 on fixedfight are queued (FIFO); both should read ~20 Hz.
**ff0 / ff20 (trades off, sr1 on, fixedfight 199 fighters, 2 parties only): lever (1) closed.** ff0 (configured rate) read PhysX
21.0 Hz (20.0-24.6). ff20 read 27.0 Hz (24.7-31.0): the engine's per-tick retune overrode the write at ff20's faster frames. The
12 ms gap between them (ff0 mean 50.9 / p95 70.5, ff20 38.8 / 56.5) came from the enemy, not physics: Sea Raiders against
Forest Bandits, since each culture fills its own troop line. fixedfight now always takes a looters band (S2 8196926c, test-only).
**The 2x100 battle bar's baseline in the user's game: ff0, mean 50.9, p95 70.5 (bar p95 40).**
**R1H_a (ENGINE_PIECE_LOADS step 2A; merge 3, sr1 on): ride mean 24.5, p95 45.0, 28 over 100.** Where the piece read's time goes
(91 samples): Scene.Read's script pass 27 %; CopyFrom 23 % (the scripts' OnInit again, plus physics resources); our managed
code and the CLR 23 %; parse + create 20 % (half of it mimalloc). Every piece's scripts run OnInit twice: once on the scratch
scene's throwaway instances, once on the world copy. The main callee is PhysicsShape.process_preload_queue, for every barrel,
crate and fence's destroyed state. **Coordinator: go** on skipping the scratch pass. It's duplicate work, and the world copy keeps
one OnInit per entity, as native does. Behind a switch, proven by mission-object and siege-layer counts, the interiors and siege
smokes, destructibles and ladders working, and R1 on / off. Plus the managed-overhead fixes (the DeadScratchSlots walk, a bulk
copy), timed by R1_steps. Parse + create on a worker (C1) shrinks to ~20 % and is parked behind these; resource read-ahead (C2)
is parked too, since file I/O is ~4-5 %.
**scratch_skip_oninit** (S2, 956099ca, default 0): a Harmony prefix on the engine's OnInit route, active only during
ReadAndCopyPiece's scratch read (far-shell chunks excepted). Proofs fronted in order: R1C_so0 / so1 with a mission-object census,
SIEGE_so0 / so1, INT_so1, R1C_so1b / so1c (the crash check).
**G3's 2x100 curve point (run 20261108_192950, clean, 197 fighters, mean 47.4, p95 67.4, PhysX 22.8 Hz): the serial phase is
the ABP broadphase.** When PhysX runs, exactly one thread runs it 91-95 % of the time: 80 % ABP (PhysX_64+0x168070 / +0x168B60),
10-16 % the scene-query tree build. The main thread waits on it 43 % of the frame, so ~16 of 47 ms is one core sorting boxes.
ABP's hot loop merges two sorted box lists over a whole box manager whenever anything in it moves. **Levers:**
- **(b), identical results, first:** stop the churn. Lead: every streamed piece gets variable-rate physics for agent collision,
  so it may sit in a moving manager and be merged each battle frame.
- **(a), second:** a broadphase whose cost follows moving objects (SAP, or MBP over the map). It finds the same pairs, but the
  solver order can differ, so the proof is the battle outcome over seeds, missiles, ragdolls and siege engines.
**G3's PhysX stats (2x100, run 20261108_195356, clean): the stepped world (scene+0x588) holds 630,196 static actors with
1,031,649 capsule shapes**, plus 69k trimeshes and 1,024 heightfields; only 17-46 dynamic and ~1,250 kinematic. ABP's static manager
holds ~1.1 M boxes. During the fight ~8 trimesh statics are added a frame (630,196 -> 636,434 in 30 s, 0 removes), and each frame
with an add makes one thread merge all 1.1 M boxes: the ~16 ms. The variable-rate world (+0x590) is query-only and never
stepped. **2x500 (run 20261108_194214, clean, 1,046 agents): mean 57.9, p95 80.4**, with the same absolute PhysX time. ABP is a
fixed ~16-20 ms in every battle frame, whatever the fight's size: the battle's biggest single lever. Next: the `physxchurn` tracer
names who adds the statics, then (b1) the adds batched so ABP merges once instead of every frame (the same bodies), or (b2) no-op
poses skipped; then (a) MBP regions.
**G3's scaling curve (fixedfight, looters, trades off, sr1 on; walk runs, all clean; g3_battles/BATTLE_SCALING.md):**

| fight | agents | mean (walk on) | without the walk |
|---|---|---|---|
| 2x100 | 236 | 47.4 ms | ~40-41 |
| 2x500 | 1,051 | 57.9 | |
| 2x1000 | 1,976 | 57.8 | 56.1 |
| 2x2500 | 2,461 (the fill is the limit in 35 s) | 56.0 | |

The frame barely grows from 500 to 2,500 a side. At every size PhysX is one thread for 80-96 % of its time, in ABP's static
merge (BoxManager::prepareData), because statics are added (~9 a frame, from the world's body-creation call) and moved (~24-35
pose sets a frame) every frame. The main thread waits on it 39-45 % of the time at 2x100 and 18-29 % at 2x1000-2500. Next on the
main thread at 2x1000: the parallel_for spin 16-25 %, the scene tick 8-9 %, 0x7DD40 and 0x1B8670 ~10-12 % each. **Ranked levers,
all behaviour-identical:**
1. Stop the per-frame static churn: ~16 ms at every size. Tracer 108a names the source.
2. MBP regions.
3. Skip the 1,330 no-op poses in the variable-rate world.
4. Core placement and spin (pricing 111-116 next).
5. The agent-update tail.
6. The scene-query tree build.
**The movers named (113a, run 20261108_213752):** five `sturgia_windmill_fan_a_open` (WindMill script, static body) under
cwe_wild, 9-25 km out, and `bd_bucket_a` (WaveFloater) at castle_village_EW5_1/_2. They really move every frame, and each move
makes ABP merge all 1.1 M boxes. In a native scene that merge is over a few thousand statics; in our world it is over the map.
**Pose skip pair (113b/c, clean):** 49 % of static setGlobalPose calls were exact no-ops and are skipped, but the frame is within
noise (42.4 against 41.7), since the movers still force the merge.
**The ceiling (113d/e, test-only, clean): the battle frame halves.** Plain: 41.8 ms mean, p95 61.3, 846 frames. Movers frozen,
loader held, pose skip on: **21.7 ms, p95 38.4, 1,616 frames**, with PhysX retuning to 45 Hz. The fight played normally. That is
~20 ms, mostly the ABP merge. **Lever chosen (G3, coordinator go): "mover bodies parked"** (default 0). A mover's stepped-world body
stays off while no agent, ship, missile, siege engine or dynamic actor is within 300 m; the sail keeps turning and the bucket
keeps bobbing, and the body comes back on at its current pose before anything comes within reach. Proof: a 2x100 pair over 3
seeds per arm, an assertion log (0 parked bodies with anything inside R), a ride and a fight beside a windmill (a horse and a
missile against the sail), and a census line for any new class of static mover.
**Built:** `physx_park_movers` (d5299719, R 300 m; it parks beyond 1.15 R and unparks within R, checking every 0.5 s against
agents, missiles in flight, siege weapons and stepped-world dynamic or kinematic actors; if those can't be read, nothing parks).
Proof queued: the 3-seed outcome set (116a-f, off/on pairs) and `play:moversail` (116g/h): rays, three real arrows and a horse at
the sail.
**Scheduling levers priced (111-116, all clean): both dropped.**
- **Job spin** (spin2000) is harmful: 2x500 68.2 against 51.9 ms, 2x1000 72.9 against 54.6, and the fill itself slower. Spinning
  workers steal cores from the real work, so battle_job_spin stays 0.
- **P-core placement** (place2) is within noise: 49.3 against 51.9 at 2x500, 56.0 against 54.6 at 2x1000. It stays 0; worth
  re-pricing once the ABP merge is gone and the main thread is the critical path.
**Parking + pose skip, outcome set (116a-f, 3 fresh campaigns per arm, all clean): mean -5.4 ms in every seed (-13 %).**
- **Frames:** off 41.5 / 40.5 / 41.7 (p95 61.0 / 58.7 / 60.1); on 35.5 / 36.2 / 35.6 (p95 61.0 / 62.3 / 61.8); frames over 33 ms
  ~760 -> ~530.
- **p95 unchanged:** the frames where settlements 1-4 km out add statics still pay the full merge. That is S2's half, the
  deferred bodies batched; the ceiling was 21.7 / 38.4.
- **Parking:** 8 movers parked, 0 unparks; the closest anything came to a parked body was 912 m against R 300.
- **Outcome:** within seed variance. When Eren's Party wins, the casualties match (plain 31-44 killed over 6 runs, on 36-44); the
  winner split fits a near coin-flip fight. Accepted without more pairs.
Next: moversail (116g/h), then a battlewalkall with parking on, then the flip proposal.
**moversail (116g PASS / 116h FAIL, clean):**
- **Parked far away:** the sail's stepped-world body is off (rays 0/40, against 16/40 off).
- **Back in time:** on 0.1 s after the mounted player arrives 42 m away.
- **Arrows:** they stop at the turning sail the same in both arms (10.8 / 11.2 / 9.7 m against 10.6 / 11.0 / 10.9 of 15).
- **The horse:** pathed round the fan the same way (closest 4.9 against 5.1 m).
- **Soldiers' collision:** the agents'-world body is never removed (rays hit 16/40 while parked), so walkers and riders always
  meet the sail.
**Census (116hz):** the stepped world's continuous static movers are exactly the 8 registered ones, all parked, with 0
unregistered. Parked actors stay in the scene with simulation disabled, so they have no broadphase box, and their pose sets only
refresh the scene-query tree. The PhysX-busy share fell from 0.45-0.48 threads a pass to 0.31-0.33.
**Flip approved (coordinator):** physx_park_movers=1 and physx_static_pose_skip=1 in the shipping profile. G3 rebases and adds
the profile commit; the coordinator merges with harmonycheck. The scheduling levers stay 0.
**S2's half, `physics_adds_window`** (5ae45f58, default 0): deferred settlement bodies are released together once the oldest has
waited F frames, within an 8 ms cap, so the bodies are the same, only up to ~1 s later. The 2x100 pair over 3 seeds per arm (F 0
against 30, with parking + skip on) is fronted at 116i-n. Guard required before any flip: hold a piece's bodies only while
nothing (agent, missile, stepped-world dynamic) is within reach.
**Merged: G3's battle branch on main as 28511f03** (fast-forward, in a run gap at 00:46: compiled, harmonycheck clean with 1,522
patches and 0 errors). **physx_park_movers=1 and physx_static_pose_skip=1 are now the shipping default.** The scheduling levers stay
0, and the tracers are test words.
**The adds window doesn't move p95 (S2):** aw0a (F 0) ran 34.3 / p95 63.4; aw30a (F 30) 35.0 / 63.9, with add frames 73 -> 14 in
the fight. Frames on or after an add aren't the slow ones (aw0a 31.3 / p95 49.6 against the rest at 34.8 / 63.8). The switch
stays 0 with no flip, and aw0b-aw30c are withdrawn. Next: a p95 diagnostic (physxchurn with parking on, both add-frame splits,
hangms:60 for every frame over 60 ms with its main-thread stack). fixedfight leaked a third party (Achios', 299) in aw30a; S2 is
closing it.
**Closed:** native's encounter start pulls nearby parties in (PlayerEncounter.FindAllNpcPartiesWhoWillJoinEvent). Under fixedfight
only, a postfix now keeps the principals and their attached parties and drops third parties (45ffa5f4).
**ffsr pair (sr1 off / on, 2x100, no parking):** 42.9 / p95 61.7 against 38.6 / 59.5, so sr1 doesn't hurt battles and leans better.
**The p95 diagnostic (118a, parking + skip on, 198 fighters): the slow battle frames are our settlement loader streaming during
the fight.** 14 of the 15 slowest frames (78-108 ms) have a piece read on that very frame, with 3-31 static adds (one caller,
Native+0x3674E5, the world's body creation) and 23-103 pose sets, against 0 adds and 10 poses on the frames either side (p ≈
0.0005 by chance). 502 reads in ~1,000 frames (castle_village_B2_1 / B2_2 / B1_2, village_V1_2, town_V7, town_EW1 and dozens of
battle tiles) at ~7 ms each on the main thread, worst 20-26 ms. Our deferred adds are faster than the rest (p95 52.7), and GC is
minor. Caveat: R4F's fight starts ~70 s after load, while the initial ring is still coming in. **Next (coordinator):**
1. A confirm run with the read / no-read split.
2. A settled-world R4F (the loader idle before the fight), which becomes the R4 bar; the unsettled run stays as a second "riding
   into a fight" number.
3. Battle-time read pacing for settlements beyond ~1 km, with a look proof and the reach rule.
Meanwhile scratch_skip_oninit and the managed-overhead fixes cut each read's cost, in fights and rides alike.
**One cause for three stutters (coordinator, 11-09 ~02:30):**
- **Battle p95 (118a):** piece-copy frames add statics.
- **Interior entry spike (INTW_b):** 3/3 entries OK, worst 123 / 65 / 64 ms; the tavern's second after Enter is 45 % kernel
  waits, 23 % in the PhysX step wait after the room's statics are added.
- **Ride p95:** probably the same.
Every stepped-world static add costs an ABP merge over 1.1 M boxes, and ~94 % of those are engine flora trees over 4 km from
anything. Asked of G3, approved in principle under the user's rule ("work nobody can touch"): **park the far static trees** the
way movers are parked. Simulation is disabled, so they keep scene queries (arrows' raycasts, the agents' world untouched) while
no stepped-world dynamic is within reach, and every static add then merges over a few thousand boxes. First G3 prices the
toggle and checks whether the engine re-creates them. Proof as for parking, plus trees hit by arrows, ragdolls and a horse. S2's
whitelist and pacing levers are held until then. Fixed copies (S2's census): 12 % of the 131,357 pieces carry a script and copy
with their bodies at once (AmbientSoundEmitter 7,144, mesh_bender 5,353, DestructableComponent 2,787, LightCycle 1,435, ...).
**Mover parking crashed, so it is reverted (main 11019c07).** Run 20261109_022353 hit 0xC0000005 at 0x0 in
GameEntity.CreateFromWeakEntity <- MoverBodies.OnMissionTick. The WindMill / WaveFloater tick prefix (a worker) stored a
WeakGameEntity, and the main thread made a GameEntity from it after the entity's piece had unloaded (castle_village_B2_2's
torches carry a WindMill script). Six earlier runs missed the race. physx_park_movers and physx_static_pose_skip are back to 0 in
the shipping profile. G3's fix: register movers on the main thread only (a scene scan at start, an OnInit postfix for streamed
copies, a held GameEntity), then the 3-seed re-proof plus a long ride through streaming villages before flipping again. It was
never in the live module.
**Phase 0, far statics parked (120zb, test-only, clean):** mean 28.3 ms, p50 23.0, p95 53.1 (the shipping arm ~35.8 / ~61).
601k of 610k stepped statics parked, at 0.46 µs an actor (278 ms over 31 frames, worst 27 ms). A 20k re-park mid-fight cost
3.5 ms unpark + 2.8 ms re-park; private memory -32 MB; 0 flags changed by anyone else; 973 unparked as reach came near. One 1.16 s
hitch came from the one-shot census at the start. Worth phase 1, after the crash fix.
**R4F_settled (121b1, the new battle bar's run; parking + skip on, clean): mean 23.0, p50 20.4, p95 45.1, p99 57.5, worst 94, 0
over 100.** The fight waited 90 s for the loader to go quiet (1,570 piece reads before it), with 197 fighters, none kept out, and
PhysX at 43.9 Hz. Against the unsettled run (35.2 / p95 63.6), a settled world removes ~12 ms of mean and ~18.5 of p95. What's
left at p95 is fight work, not the loader: 0 reads, copies or deferred adds in the fight; dynamic adds / removes (ragdolls,
missiles) in 49 % of the slow frames against 33 % of the rest; gen-0 GC 19 % against 16 %. Pacing "riding into a fight" therefore
ranks below the ride p95. The parking-off settled number (settled0) and the riding pair are next; parking is reverted until G3's
fix.
**R4F_settled0 (121b2, today's shipping, parking off): mean 38.2, p50 37.5, p95 50.5, p99 62.9, worst 99, 0 over 100** (199
fighters, PhysX 29.1 Hz). So parking is worth **-15.2 ms of mean and -5.4 of p95** in a settled fight: with the loader quiet, the
windmill and bucket static moves are the only thing re-merging ABP every frame, while in the unsettled 116 set the reads' merges
hid half of it. **Battle bar ladder, settled 2x100:**
- shipping now: 38.2 / 50.5;
- with parking (G3's crash fix and re-proof queued at 121b3a-i): 23.0 / 45.1;
- the bar: p95 < 40. The last ~5 ms is the dynamics tail: dynamic adds / removes (ragdolls, missiles) appear in 72 % of the
  slowest 5 % against 46 % of the rest; GC is even.
**R4F_riding0 (121b3, parking off, no settle): mean 41.9, p95 62.7, 5 over 100**, 426 piece reads in the fight.
- One-step (scripted) copies are the slow read frames: 353 frames at mean 48.6 with ~20 static adds a frame.
- Plain reads: 72 frames at mean 43.9; no read: 426 frames at mean 35.9.
- 95 % of the slowest 5 % carry a one-step copy, and all of the 15 slowest do.
- 83 % of reads are one-step, though only 17 % of the pack XML has a script: prefabs bring scripts in once the scene is read.
Decision: S2's class whitelist is held. Far-tree parking (G3 phase 1) makes every static add's merge small, for reads, rides and
room entries alike; S2 cuts the read's own cost instead (scratch_skip_oninit, managed overhead). The whitelist returns only if
read frames still merge after phase 1.
**Mover crash fix re-proven (G3, 121b3a-i, origin/claude/g3-battle-fps 06785565): 9 runs, 0 crashes.** The frames are mixed:
- fights: mean -5.4 to -7.9 ms, but p95 no better;
- rides: 30.5 and 31.1 ms against 30.2 off, slightly worse.

The cause is the parking reach scan. Every 0.5 s it walks all ~630k PhysX actors, giving 20-49 ms frames. G3's fix keeps a
shadow of NpScene::mRigidActors and reads only the changed slots.

The 4 runs that decide the flip are tickets 121dk-dn: a fight off/on pair, then a ride off/on pair. They run after S2's R1C
so0/so1 pair, not between its arms. The shipping re-flip is held until all four hold:
- ride on ≤ ride off;
- a better fight p95;
- no crash and no "tick failed";
- the same kills and casualties as the off arm.

**Sweep fix 37a0e521, fight pair 121b3k / 121b3l (2x100 fixedfight).**

| arm | run | mean | p95 | over 100 ms |
|---|---|---|---|---|
| off | 20261109_053559 | 41.5 | 63.5 | 4 |
| on | 20261109_054649 | 33.1 | 60.2 | 2 |

The parking check now costs 1.2-1.7 ms mean (worst 6.6), against ~30 ms before. No crash file and no "tick failed" in either arm.

**Outcomes across 25 single-party 2x100 runs since 11-08 22:00** (11 off, 14 on). One seed can't decide this: the off arms
disagree among themselves.

| measure | off | on | p |
|---|---|---|---|
| Eren wins | 5 of 11 | 9 of 14 | 0.43 (Fisher) |
| killed | 49.4 | 45.2 | 0.19 |
| fled | 56.3 | 59.6 | 0.39 |
| wounded | 28.5 | 22.6 | 0.025 nominal, ~0.10 corrected for four tests |

**Coordinator's call: check 4 passes.**
- The lever touches nothing near the fight: the parked bodies are windmills more than 8 km out, and the skipped poses are
  ones the actor already had.
- What remains is frame rate: PhysX steps at 25.8 against 30.3 Hz, and the AI ticks per frame. A faster PC does the same.
- A test-only frame-pad control (parking on, main thread padded to the off arm's 41 ms) is queued at the back as
  confirmation. If its wounded counts stay at the on arm's level, the flip is reverted.

**Ride pair 121dm / 121dn (8.7 km through castle_village_B2_2, EW5_1 and EW5_2).**

| arm | run | mean | p95 | p99 | over 100 ms | worst |
|---|---|---|---|---|---|---|
| off | 20261109_061331 | 29.5 | 55.3 | 78.9 | 85 | 407 |
| on | 20261109_063001 | 29.9 | 54.7 | 77.0 | 79 | 372 |

- The +0.4 ms mean is inside today's off-to-off spread on this route (30.2 against 29.5), and every tail is better.
- The check costs ~0.1-0.15 ms a frame.
- 3,835 movers registered, 2,963 gone with their entity; the closest approach to a parked body was 912 m.

**Flipped.** Main 77520244 merges G3's branch up to 37a0e521, and a2d99e56 sets physx_park_movers=1 and
physx_static_pose_skip=1 in the shipping profile.

**R1C so0 / so1 (S2, scratch_skip_oninit 0 / 1; runs 20261109_052451 and 121d): clean, but the flip is held on two census
classes.**
- Patch applied: 96,705 scratch OnInits skipped.
- Same 2,533 reads: 8.14 -> 6.52 ms a read (-20 %). Copy time unchanged (2,961 / 2,975 ms).
- Read frames: mean 46.9 -> 45.3, p95 71.2 -> 70.7, worst 946 -> 238, over 100 ms 18 -> 12.
- No-read frames were slower (23.4 -> 26.5 ms). so1 had three world battles near Sargot and a ship spawn; so0 had none, so
  the ride totals (26.5 / 48.8 against 29.2 / 52.9) are not a fair pair.
- Loading identical: 4 live settlements, 2,146 pieces in both.
- Census rises are explained by those battles (SpawnedItemEntity 224) and the ship.
- WindMill -63 and LightCycle -20 are not explained yet. S2 diffs them per piece, and checks whether so0's scratch pass was
  over-counting (a duplicate removed) before the flip. so1b, so1c and a second so0 give the run-to-run spread.

**Cliff backing (S5, the user's see-through rocks): the pair is clean, on is right, and one edge needs work.**
- Runs: cb0 off 20261109_104146, cb1 on 20261109_104711. The build covers 40 settlements, 1,870 directions, up to 115 m.
- Gate, heading 335: off, grey rocks float over the treeline; on, they sit on a grassy hill shoulder.
- 300 m out: off, a thin rock arch stands against the sky; on, the hill runs on behind it.
- Inside the village: S5 profiled five headings against native's scene heights. On matches within ±1 m out to 240-260 m;
  off was 20-38 m too low on the bowl wall.
- To fix: a mesa-like edge on the gate shot's left shoulder, where the carried ground stops at the 60 m cap. S5 tapers it
  before any map-wide build.
- The user has the sheets; their look decides the map-wide build.
- **The mesa edge is native's own ridge** (castle_village_V7_2's south ridge, within 2-5 m and 51-58° against native's
  53-59°).
- **What reads as artificial is the paint.** Native paints that flank 69 % rock_cliff_b_d; ours draws it 69 % grass. Node
  (2,2)'s palette lost the rock because four plowed-field slots took the room. The bowl walls lost theirs the same way: native
  rock 51 %, ours ground 81 %. This is a map-wide fidelity bug, older than the backing.
- Fix `--palette-own-rock K` (S5, 07cd4b59): the settlements' own rock textures get slots first.
- (c) CLIFF_BACKING 100 (native relief past the crest) is priced clean:
  - set_surroundings costs the same;
  - 0 crossings into a neighbour's own ground; 3 villages touch a neighbour's ring;
  - no ring drops under 100 m.
- Pair queued: off (cb1) / a (cb2, own rock 2) / a+c (cb3, backing 100), at the gate, 300 m, inside and the SE road gap,
  plus a K9_2 join shot.
- **Held, then re-run: a DLL bug drew the wrong world's palettes in multi-world modules** (S5, 11-09).
  - TerrainPalettes.Apply and TerrainFloraMasks load the alphabetically first terrain_palettes / flora_masks / flora_palette
    file in the module, whatever world is loaded. So Hybrid runs drew cb0's files today, and very likely hy0's for every
    hy1-hy7 run on 11-07/08.
  - Single-world modules (Mini, live) are unaffected; the retained g2 runs loaded their own.
  - **Box 2 caveat:** the 11-07 Hybrid approval was looked at with hy0's palettes and masks. The shapes stand. Exact
    colours and flora on later builds need fresh shots.
  - The cb sheets are re-run with the other worlds' files parked (121myr1-4).
  - S5 writes the fix: pick the file named for the loaded world, and log which.
- **The palette-file fix** (S5 f17a14f7, merged as 5e154724). Proven:
  - Mini g2 picked its own files (run 20261109_124108);
  - Hybrid with 14 worlds picked cb2's (run 20261109_133519).
  The shader-cache key is the same where a module holds one world (live and Mini).
- **Corrected sheets (S5 pair3):**
  - (a) own rock puts native rock on the ridge end (road gap) and rock streaks down the gate flank.
  - The 300 m "furrows" and the green inner slopes were the palette bug.
  - (c)'s "blotch" was a passing party.
- **K9_2 at backing 100 pushed a straight-edged mound into a river face, and backing 60 did too (13 directions).** S5's water
  guard (0d6a676a, default on with --cliff-backing) stops the backing 15 m short of campaign water faces. It trims 49
  settlements and 1,063 of 10,599 directions at 60, and leaves castle_village_V7_2's spots unchanged.
  - castle_village_V7_1 (near Sargot) keeps 45 water-side directions open-backed. A far-bank shot checks whether the cliffs'
    backs show.
- Set 4 queued (121na-nd):
  - K9_2 from the water with the guard and own rock;
  - the dry_grass -> black_terrain look check by town_V3_port.
- **The candidate for the map-wide build:** backing 60 + guard + `--palette-own-rock 2`, after the user's OK on the sheets.

**INT_so1 (121g, switch on): clean.** INTERIORS PASS: three rooms entered through their doors, 0 failures, 62,642 scratch
OnInits skipped. Entries: tavern 24.6 ms, lord's hall 12.9, prison 3.0. Worst frame within 1 s of an entry 70 ms; worst after
an exit 190 ms (the tavern). Lights and people match the off runs. The prison guard 1.63 m under the floor shows in every INT
run since INT_m3.

**SIEGE_so1 (121f) crashed: a world battle shown next to an in-place siege.**
- What happened (run 20261109_064519): FieldBattle Romund's Party vs Looters started 24 m from the siege's player spot.
  Half a second after it spawned 134 men, native AmmoSupplyLogic.OnMissionTick threw a NullReferenceException and the game
  quit.
- Why: native walks every Defender-side team in the mission. In our one mission that includes the world battles' neutral
  teams, so their men were also being refilled by the siege.
- Not the scratch switch: SIEGE_so0 had no world battle.
- **Fix, main 9a46f26d:** `siege_ammo_scoped` (default 1). SiegeAmmoSupply walks only the assault's Defenders team, with
  native's refill rule, and skips and counts an agent that throws. Compiled and harmonycheck clean.
- **Both arms ran; the crash's trigger came up in neither, so the fix stands on its mechanism, not on a pair.**
  - On (run 20261109_153249, 150 v 60, 5.5 min of assault): "siege ammo (scoped): 106 checks, 518 refills, 0 agents
    skipped"; ran to the end, no crash file, 0 "tick failed".
  - Off, native AmmoSupplyLogic (run 20261110_021224, main 3a4208fc, 6.9 min of assault): ran to the end, no crash
    file, 0 "tick failed"; the 23 defending archers fired 808 arrows and all 23 still had arrows at the end, so
    native's refill works the same when it has only the siege to walk.
  - Neither run had a world battle start beside the siege (0 FieldBattle lines in both logs). The arms are 10.5 hours
    and several mains apart, so their fights are not compared.
  - What is shown: the scoped supply refills the siege's defenders as native does. What is not shown by a run: that a
    battle beside the siege no longer throws. That rests on the walk covering the assault's Defenders team only. A
    strict proof needs a battle forced next to a running siege (siegespike with an encounter placed at the player
    spot); parked with the other behaviour pairs.
- S2's rerun 121gy stands for the scratch flip.

**scratch_skip_oninit census: settlement pieces identical with the switch on.**

| pair | arms | pieces compared | WindMill under pieces (off / on) | LightCycle under pieces (off / on) |
|---|---|---|---|---|
| SIEGE | so0 / so1r (121gy) | 700 | 786 / 786 | 1,069 / 1,069 |
| R1C | so0b (121gz) / so1b (121h) | 965 | 948 / 948 | 1,309 / 1,309 |

- DestructableComponent and Chair also match per piece in both pairs.
- Content outside the settlement pieces (baked cores, interiors, the siege layer, camps, ships, battle props) swings both
  ways between runs:
  - between the two off rides: WindMill -38, LightCycle -42;
  - so0 -> so1 (switch on): -63 / -20;
  - so0b -> so1b (switch on): +86 / +268.
  So it is run-to-run variation, not the switch. Native LightCycle.OnInit strips a torch by day, so the counts follow the
  hour at each copy.
- Reads: 7.61 -> 6.15 ms a read in so0b / so1b (-19 %); so0 / so1 gave -20 %.
- Read frames: mean 42.4 -> 41.8, p95 66.1 -> 65.3, worst 398 -> 229.
- Two off rides of R1C differ by ~3 ms mean and ~5 p95 (so0 26.5 / 48.8, so0b 23.7 / 43.6), so ride totals don't decide this.
- SIEGE_so1's crash was the siege bug above, not the switch.
- **so1c (121i): clean, and its 965 pieces match so0b piece for piece.** Across the three on rides, reads cost 6.52 / 6.15 /
  6.36 ms against 8.14 / 7.61 off, and copy time is flat (1.17-1.19 against 1.08-1.17).
- **R1H_so1 (after the flip, sampler on): 28.7 / p95 46.6.**
  - Read frames: 1,746 at 38.4 / p95 64.3. No-read frames: 10,704 at 27.2 / p95 43.3. So the ride's body is mostly
    per-frame cost, not reads.
  - Stalled reads (134 samples of 30 ms or more): the scratch scene's ClearAll 44 (was 15), parse+create 53 (half in
    mimalloc), CopyFrom 20, the scratch script pass 6 (was 25).
  - ClearAll is slow because ManagedScriptHolder's editor-only tick list (_toTickForEditor) takes every script and is
    flushed only in the editor, so in a game it grows for ever and every removal scans it linearly. It may also keep
    removed scripts alive (gen2 GC).
  - The traced ride is 121n2. Fix in principle: don't add to the editor list in a game. Before it, S2 lists every reader,
    then proves it with an R1 pair, the census, INT / SIEGE and GC counts.
- **R1's broad body (G3, ridebody run 20261109_133045, 28.8 / p95 46.6).** A typical 33-50 ms frame (39.2) against a
  20-25 ms one (22.5), +16.7 ms:
  - +9.6 ms is the main thread waiting on the renderer (0x2C8CB). So body frames are render-bound.
  - +3.4 ms physics join.
  - +3.4 ms our timed systems.
  - Scene tick, the object-array copy and the job-wait spin are flat across bands.
  - **FarShells:** 74 of 189 chunk reads re-read shells that had dropped and come back (2.5 s of its 4.2 s), at 40-87 ms a
    chunk. Lever approved: keep a dropped shell's copies hidden (capped) and swap them back.
  - **GC:** not a ride cost (0.15 ms a frame; the blocking gen2s are at world exit).
  - Next: sample the render thread(s) for GPU against render-CPU, and for the content that grows in body frames.
- **The read's stalls, traced (S2, R1_slt 201ac77a):**
  - The scratch scenes' tick lists are small (48 ms over 424 drops). The editor-list theory is wrong for them.
  - ClearAll's 5.7 s is Mission.OnMissionObjectRemoved scanning the world's two mission-object lists for objects
    PurgeMissionObjects already took out.
  - Since XmlPoolPatch, each Scene.Read mallocs and frees a 512 MB xml pool and a 64 MB list pool (mimalloc huge blocks:
    VirtualAlloc / VirtualFree every read). That's 39 of 134 stalled samples.
  - Two exact levers, both default 0:
    - `scratch_drop_skip_unlist`: return the same false without the scans;
    - `read_pool_reuse`: one-slot pool cache, zeroed to its bump offset, byte-identical.
  - Census rides 121n3-n5.
  - Also approved: spreading SettlementPeople's visit steps over consecutive frames (Calioc's 156 ms visit frame), under
    two conditions: the people census is identical, and nothing interactive arrives late.
  - Later: the world holder's 20,547 never-flushed editor entries (574 ms in unload frames), and a read-ahead that only
    warms the file cache (a cold first piece read took 1.5 s).
- **First look at the read levers (121n3-n5, R1C, adjacent, f2ab0063): census identical, 0 "tick failed".**

  | arm | ms a read | read frames mean | read frames p95 | read frames over 100 ms | loader ms a frame |
  |---|---|---|---|---|---|
  | rp0 off | 7.95 | 39.7 | 70.9 | 16 | 18.1 |
  | rp1 read_pool_reuse | 4.31 | 34.5 | 60.6 | 10 | 13.6 |
  | ul1 scratch_drop_skip_unlist | 7.44 | 37.1 | 57.8 | 5 | 16.2 |

  - rp1: pools reused on 2,593 of 2,594 reads, and zeroing came to ~14 KB a read.
  - ul1: 21,779 unlists skipped.
  - Ride totals within the spread (27.5 / 46.0, 27.7 / 45.2, 29.1 / 47.1).
  - rp1's worst frame (745 ms) was the first frame after a PRT light-window swap, at the same moment town_V1's 7 interiors
    were unloading. No read and no GC were in the frame, so it isn't the pool. Each swap makes 13-35 MB of immutable
    buffers, about 121 swaps a ride, and ~8 are followed by a frame over 100 ms. S2 owns the fix: buffers written in place,
    with the same light on the same frames.
  - The user, 11-09: "I don't want lighting that looks shitty". So the swap fix may change only how data reaches the GPU,
    proven pixel for pixel on the swap frame and the frame after.
  - Step one: `light_window_release_after` (old buffers released 2-3 frames later; held VRAM logged).
- **Second set (121n6-n9, R1C dd1c863c, census identical, 0 "tick failed"):**
  - `editor_list_skip`: the world editor list stays 0 (off: 20,513 waiting); a small, exact gain.
  - `far_shell_scratch_weight=4`: shell chunks 23.6 -> 15.7 ms; ride frames over 100 ms 27 -> 17.
  - `people_spread_steps`: Calioc's 204 ms visit frame is gone, and points, spots and populate are identical. The crowd
    extras differed (7 against 2), and a cast-census trio with an off / off control settles whether that's normal spread.
- **Read levers flipped (11-09, main 90b5656e merges S2's 8ff87808; bdcf073d sets `read_pool_reuse=1` and
  `scratch_drop_skip_unlist=1` in shipping).** Flip set 121n9a-f, every arm built from 8ff87808, against the adjacent off
  control R1C_fl0 (20261109_163141):

  | run | id | reads ms | read frames mean / p95 | no-read frames | ride over 100 ms |
  |---|---|---|---|---|---|
  | fl0 (off) | 20261109_163141 | 8.75 | 42.6 / 72.4 | 29.4 | 30 |
  | fla | 20261109_154904 | 3.95 | 37.3-38.5 / 67.4-69.1 | 28.0 | 20 |
  | flb | 20261109_155954 | 3.82 | (range over the three) | 29.9 | 24 |
  | flc | 20261109_161032 | 3.75 | | 29.4 | 31 |

  - Reads -56 %. No-read frames flat: the afternoon's slower body came with the off control too, so it isn't the levers.
  - Census: flb and flc identical to off (2,146 pieces); fla misses 2 pieces of tile_c34_38 that began loading 0.05 s after
    its census. 0 crash, 0 "tick failed".
  - SIEGE_fl (20261109_153249): ladders OnWall, tower arrived, ram AfterHit, outer gate destroyed; the unlist self-check passed
    over 8 drops (379 objects); pools reused on 1,541 reads. INT_fl (20261109_153858): INTERIORS PASS 3/3.
  - Cost: private memory +~600 MB (the parked pools); working set unchanged.
  - **Machine load (found 17:19):** an orphaned `find /` (S2's, 13:36-17:19, ~1 core, 2.8 M handles) ran through every
    arm of this set and the off control alike, and memory load was 98-99 % (blocking gen2s of 190-420 ms, G3's ETW). So
    the comparison holds (same conditions), but the afternoon's absolute ride figures (no-read frames 25.5 -> 30.7 ms) are
    not the game's. Runner working sets trimmed (load 98 -> 91 %), aab53577.
  - Harmonycheck on the merge: 0 entry errors and 0 misfit patches, but one own patch failure. EditorListSkip.Patch threw an
    NRE offline. It reads MBEditor.EditModeEnabled, a native call with no engine behind it in the checker. In game the same
    patch installs ("editor_list_skip on: ... 839 waiting adds cleared", 20261109_145609), and the switch is 0 in shipping.
    So it was pushed on that evidence, and S2 makes the check offline-safe before the el flip.
  - `light_window_release_after` stays 0. Old-buffer releases cost ~0.1 ms, and swap-follow frames over 100 ms are 0-1 a ride
    (~130 swaps), so no lighting change ships and the swapshots look pair is dropped. The HangSampler stopped watching after
    one start-up stall (fixed in 7c4b0f5d), so the 330-490 ms ride frames get their stacks in the next set.
  - el + sw4 R1 set (121n9j-m, against the adjacent off control R1C_es0): shell chunks 21.3 -> 11.9-12.6 ms (-43 %),
    FarShells frames over 100 ms 12 -> 3-4, the editor list 20,512 waiting -> 0, censuses identical, 0 crash. SIEGE_es2 /
    es0 the same (ram AfterHit, gate down); INT_es2 / es0 3/3 rooms in both, both over the 100 ms entry bar at 0.6-0.9 GB
    available (105 / 118 ms, the off arm worse: machine memory). **Flipped 11-09: main 6b8d59cb** (S2's 0512dcb3 with the
    offline-safe edit-mode read cd7bf4ae; 412fa458 sets `editor_list_skip=1` and `far_shell_scratch_weight=4`); harmonycheck
    0 own failures, 1,539 patches applied.
  - **people_spread_steps stays 0:** the castcensus trio on R2 (pc0a / pc0b off, pc1 on) changes who finds a spot --
    entries 216 / 214 / 234, "no agent" 79 / 79 / 97, npc_common 42 / 43 / 35 -- beyond the off / off spread, so it is
    not the same work later. Sargot's opening spikes (248-347 ms in SettlementPeople) are S2's next people lead.
  - **R3 pair (box 3's road ride, Sargot -> Charas -> Talivel -> back, 5,824 m; sh1 shipping, sh0 rp + ul off, adjacent):**
    reads 8.23 -> 4.26 ms (-48 %, 2,600 a ride), so the read gain holds off the Sargot loop. Read frames 42.3 / p95 71.3 ->
    40.2 / 70.4, over 100 ms 14 both. **No-read frames 26.1 -> 29.1 (on worse by 3 ms)**; the ride 27.7 / p95 46.8 / 42 over
    100 ms (off) against 30.3 / 49.9 / 45 (on). Both arms ran near the commit cap (available 2.0 -> 0.54 GB and 1.3 -> 0.46
    GB). Earlier pairs read +0 (fl0), +1.1 (rp1), +2.2 (ul1). Likely mechanism: the parked pools hold 576 MB of commit for
    the session (only ~40 KB resident), which at 58/59 GB commit pushes more trimming and low-memory GCs.
    **Coordinator:** rp + ul stay shipped. S2 makes the park exact and commit-free -- decommit the untouched tail past the
    bump offset at park, recommit on reuse (`read_pool_decommit`, default 0, its own pair) -- and box 3's quiet-machine
    acceptance re-pairs R1 + R3 with rp on / off, judged on no-read frames.
  - **people_doomed_budget_ms=8 flipped 11-09** (S2's 35f724ae; this commit sets it in the shipping profile). A left
    visit's usable points are removed 3 s after the visit; Sargot's 263 went in one frame. R2 street walk with
    `people_trace_ms=30`, adjacent arms (s2_region1/runs R2_pd0 / R2_pd8, tickets 121n9za / 121n9zb):
    - off: "people trace: 301 ms at no visit -- doomed points 300.8" 3.3 s after "left Sargot ... 263 queued"; the last
      leg 353 frames, 1 over 100 ms, worst 342 ms.
    - on (8 ms): no people-trace line after leaving and no long frame; the last leg 394 frames, 0 over 100 ms, worst 76 ms.
    - No crash file and 0 "tick failed" in both. Behaviour by construction: `UsablePoints.Clear` takes the points out of
      every index when the visit ends, so nothing uses one while it waits; the order is unchanged and each frame with due
      points removes at least one. The queue reaching 0 isn't in a log yet: the "people: left" line prints "removed so
      far N over M frames, K queued" at the next leave, so the next ride past two settlements on this build shows it.
    - **The whole-ride figures of this pair are not the lever's** (41.6 mean / p95 72.0 / 124 over 100 ms off against
      31.7 / 47.7 / 17 on). The off arm has 67 long frames with 60 ms or more outside the game's world systems, 53 of
      them at 21:07-21:09 -- the minutes after the coordinator's four lane messages of 21:06 and its process censuses,
      so the machine was busy; the on arm has 7 (21:17-21:21), and the Alienware helper was suspended from 21:18:43,
      mid on-arm (coordinator/MACHINE_STATE_1109.md). Only the traced frame is read. Lead for the frame map: count
      "long frames with 60 ms or more outside the world systems" per ride as the machine-noise figure.
    - Follow-up, done (S2's 0533e6c7, merged with this line): the static doomed list outlived a mission, so points queued
      in the last 3 s of one mission would have been removed by time in the next. `SettlementPeople.AfterStart` now calls
      `UsablePoints.ResetDoomed` (list and counters start empty). Compiled and harmonycheck clean; no run of its own.
    - On main: 882f0bda (merge 750f9c48), harmonycheck 0 entry errors / 0 own patch failures / 0 misfits.
    - First read of the Alienware helper's suspend (S2's count, FPS_MAP.md): the noise figure was 8-20 a ride before it
      (R1C x3, R3, interior entry) and 2-6 after (R2_pd8, desert 25.8 / 38.4 / 5, steppe 25.9 / 39.3 / 11). Available RAM
      was unchanged (0.4-2.2 GB), so the suspend took away CPU contention, not memory pressure.
- **The machine's mode changed at 22:05 on 11-09, so frame figures before and after are two series.** The user switched
  the laptop to its performance mode ("Yeah turn g mode on"; the switch is theirs, the coordinator changes no system
  setting). The GPU's power limit went from 45 W to 110-115 W.
  - R1 ring ride on shipping levers, mean / p95 / frames over 100 ms: 31.9 / 51.1 / 26, 33.2 / 54.6 / 48 and
    32.8 / 52.6 / 28 at 45 W (17:12-17:33) -> **25.7 / 40.0 / 9** in the new mode (run 20261109_221248). Against box 3's
    bar (25 / 33 / none): the mean is 0.7 ms over, p95 7 ms over, and nine frames are over 100 ms.
  - Other rides in the new mode (S2, s2_region1/FPS_MAP.md): coast 27.0 / 44.2 / 3, hideout visit 24.6 / - / 19. At 45 W:
    desert 25.8 / 38.4 / 5, steppe 25.9 / 39.3 / 11, snow 22.1 / 35.7 / 6, empire heartland 21.9 / 31.4 / 7.
  - **The limit is now heat, not power.** Under load the GPU sits at ~87 C with the software thermal slowdown set in most
    samples, at 2.04-2.1 GHz and ~68-75 W of 115; at 84 C and below it runs 2.45 GHz. No hardware slowdown and no WHEA
    event since the switch. A run after a gap starts cool and reads faster, so a pair's arms stay adjacent and a row
    carries its mode, GPU clock and temperature (coordinator/MACHINE_STATE_1109.md, "23:05").
  - A figure from one mode is never compared with one from the other. Box 3's acceptance runs are taken in the mode the
    user plays in.
  - Battles in the new mode (G3, sampler arms, so indicative; plain arms queued): 1,000 fighters 28.9 in the measured
    window / ~27.0 in the steady fight, p95 44.5, one frame over 100 ms; 2,000 fighters 33.7 / ~29.5, p95 49.4, one over
    100 ms; siege assault 150 v 60 in Sargot 30.6, p95 42.1.
  - **Every full run is at the machine's commit limit** (MACHINE_STATE_1109.md, "23:45" and "00:03"; ten runs of ten,
    21:55-23:39, then two more under three samplers). 35-36 GB is committed outside the game (the Claude sessions 9.8 GB
    and the queued runners' shells 5.8 GB of it) and the game adds 22-23.6 GB against a 54 GB limit. At the first limit
    hit in the load Windows allocates 10.4-11.8 GB of C: to the pagefile in one step; the file's size then grows
    5-7.5 GB inside that, and all of it returns within 2 s of the game's exit. Free RAM is 0.2-0.9 GB at each run's low
    point -- the state in which mid-ride gen2 collections block.
    - C:'s free space reads 10-12 GB lower while the game is on (46.8 GB at rest from 00:15 on 11-10, after G3 pruned
      8.6 GB of traces and S5 removed 13.9 GB of stray builder-cache copies; ~35 GB in a run). A world build must not
      overlap a game run.
    - The "2.7 GB free" reading at 23:25 on 11-09 was not a run: a 6 x 6 world build wrote 10.8 GB of builder cache
      into a worktree whose `tools\world\.cache` junction had gone (S5, s5_region1/DISK_1109.md). Before every build
      `fsutil reparsepoint query <worktree>\tools\world\.cache` must name a mount point; no world is built from the
      shared checkout itself (its `.cache` is a real directory, 5.7 GB, last written 11-04).
    - The growth steps themselves stall no frame: nine steps set beside a 1000-fighter fight's long-frame lines give one
      coincidence in the load and none in the fight. The frames to remove are the blocking gen2s at ~1 GB available.
    - The user's own play has no queue behind it, so acceptance runs want the same: box 3's quiet-machine rule now also
      means commit well under the limit at the ride's start, written beside the row.
  - **First ring rides under the 25 ms mean (G3, 00:31-00:51 on 11-10; tree 2c156b26, plain arms, sampler off).**
    `far_shells_cache` 0: **23.6 / 37.0 / 9** (15,081 frames, p50 21.3, p99 55.1; run 20261110_003135); 1:
    **23.8 / 37.0 / 8** (14,957 frames, p50 21.5, p99 53.7; run 20261110_004148). The lever moves nothing in a ride's
    totals; it stays off.
    - Both arms read ~2 ms under main's 25.7 / 40.0 / 9 and under G3's own sampler ride on main's code
      (25.6 / 39.5 / 13, run 20261110_000628). The machine was in the same state in all five new-mode rides (GPU
      85.4-86.9 C, ~2.19-2.20 GHz, 72-76 W, software thermal slowdown in 70-91 % of samples; CPU load 61-75 %), so the
      gain is in the build.
    - G3's candidate, by mechanism and not yet by a pair: b5716b30. `MoverBodies` tested "is this entity gone" with
      `entity.Scene == null`, and the `Scene` getter builds a finalizable managed wrapper on every call (~1,660 a
      second on the ride). `GetScenePointer() == UIntPtr.Zero` gives the same answer with no object. One file, five
      lines; cherry-picked to main with this entry. The next ring ride on main says whether main now reads 23.6-23.8.
    - Against box 3's bar on R1: mean under (23.6 vs 25), p95 4 ms over (37.0 vs 33), 8-9 frames over 100 ms (worst
      335 and 374 ms).
  - **`settings_parsed_cache` at 2 x 1000 (G3, adjacent arms, tree 9a9af693, 00:53 and 01:04 on 11-10):** off
    32.3 / 47.0 / 4 (run 20261110_005301), on 30.2 / 43.6 / 3 (run 20261110_010409); frames in which no streamed piece
    arrived read 30.9 -> 29.2. G3's sampler priced the settings reads at 1.1-1.4 ms a frame, so the rest of the 2 ms
    is run-to-run noise. Both arms ran to the end, no crash file, 0 "tick failed".
    - **On main and on in the shipping profile** (50145948 cherry-picked; `settings_parsed_cache=1`). Same values by
      construction: the settings table is written only by the load and by a test's override, both drop the kept
      numbers, and every read passes a literal key. Mini runs get it too, so every later run exercises it.
  - A test-side cost to keep out of comparisons: before G3's 653432c7 the test hooks read autotest.txt on every
    `AutoTest.Enabled / Mode / Arguments` call (243 call sites, game code among them), 0.6-0.9 ms on every livingnew
    figure. **653432c7 is on main with this entry** (the file is read at most every 250 ms). Rows from trees with it
    read that much lower, so a pair's arms stay on one tree, and a row is compared with the bar only beside its
    tree's id.
    - The ring pair's tree 2c156b26 has neither 653432c7 nor 50145948 (ancestry checked), so its ~2 ms under main is
      b5716b30 and / or the lever-off side of d4e86d39's far-shell refactor. The ring ride queued on main 3a4208fc
      (ticket 20261110012912087) carries b5716b30 alone; main is held at 3a4208fc in the shared checkout until that
      ride has built.
  - **The GPU's limit fell back to 45 W at 02:38:38 on 11-10, by itself; rows from then on belong to the 45 W series.**
    5 s samples: 02:38:35 limit 115 W, 77.5 W drawn, 89 C, software thermal slowdown set; 02:38:40 limit 45 W, 45.8 W,
    83 C, software power cap set; afterwards 44.8-44.9 W, 76-79 C, ~1.5 GHz. The charger was in and the battery at
    100 % throughout; no System event in 02:36:30-02:40:00; the Alienware helpers were not restarted (running since
    11-06 10:56); the power plan is unchanged. **Cause not found.** Heat does not single the moment out: the GPU had
    stood at 88-89 C for the 3.5 minutes before it, but it read 89 C in 290 samples since 22:05 (90 C once, at
    00:52) without a drop, and the hardware slowdown was never set. The coordinator changes no system setting; the
    switch back is the user's key.
    - A look run was in the game (hybrid lane, a native half); no frame run was cut by it.
    - Everything queued behind it runs at 45 W unless the mode returns: S2's rides, G3's 2 x 1000 block, the proof
      ride. A pair with both arms after 02:38:38 stays valid as a pair; its figures join the 45 W series, where a
      ride waits on the GPU for more of its frames and a main-thread saving shows less.
    - The proof ride is therefore a pair now: the same ride on 932ada11 (main minus 7ada0149 and one doc commit, built
      from a scratch worktree with main's runner script) is queued right behind it (ticket 20261110012912088, ahead of
      G3's block: one run of delay for it). A null result at 45 W does not disprove the fix; it is then re-run when
      the mode is back.
  - **R1's frames over 100 ms, by cause, in the five ring rides of the 115 W series (11-09 22:06 to 11-10 00:42).**
    Read from each saved log's "long frame" lines inside the ride window, with the machine's free memory beside them
    (gpu_watch.csv, 5 s samples). A frame with a gen2 collection in it counts as the collection, whatever system it
    landed in.

    | ride (saved) | mean / p95 / over 100 | free memory, mean / min | blocking gen2, ms | our systems, no collection in the frame, ms | neither |
    |---|---|---|---|---|---|
    | 1109_221248 | 25.7 / 40.0 / 9 | 0.7 / 0.3 GB | 398, 335 | FarShells 134, campaign.Tick 194, SettlementPeople 218 | 223 |
    | 1109_222308 | 24.8 / 39.7 / 17 | 1.6 / 0.5 GB | 455, 317 | FarShells 115, SeaRaiderCamps 169, campaign.Tick 124, SettlementPeople 178 | ten: 101-224, 346, 565 |
    | 1110_000628 | 25.6 / 39.5 / 13 | 1.1 / 0.3 GB | 335, 328, 189 | FarShells 113 and 102, SeaRaiderCamps 159, campaign.Tick 147, SettlementPeople 180 | 111, 129 |
    | 1110_003135 | 23.6 / 37.0 / 9 | 0.8 / 0.4 GB | 324, 179, 187 | campaign.Tick 169, FarShells 121, SettlementPeople 196 | 123, 217 |
    | 1110_004148 | 23.8 / 37.0 / 8 | 1.1 / 0.5 GB | 360, 315 | campaign.Tick 122, SettlementPeople 164 | 102, 195 |

    - **Every ride ran with about 1 GB of the machine's 31.7 GB free, and every ride has 2-3 blocking gen2 frames of
      180-455 ms.** The game holds ~22 GB in a full-world run; the rest was the queue's own load (a census at 02:55
      with a small look run in the game: 25 claude processes 3.7 GB of working set, 72 PowerShells 2.6 GB). The
      game already runs SustainedLowLatency, which does not stop these: above 90 % of physical memory in use the
      runtime prefers blocking, compacting full collections to background ones.
    - **Three of our own systems put one frame over 100 ms into every ride, at the same places:** campaign.Tick once
      per ride (122-194 ms; its mean is 0.1-0.4 ms a frame), SettlementPeople at the arrival in Calioc (164-218 ms:
      alleys, usable points and the first spawn in one frame), FarShells' first read of a far chunk (102-134 ms, four
      rides of five); SeaRaiderCamps 159-169 ms in two.
    - "Neither" = no collection and none of our timed systems at 50 ms or more: the engine's side, or a page-in on a
      full machine. Not split further yet.
    - So "nothing over 100 ms" on R1 needs both: those bursts sliced (asked of S2 and G3 in the lanes' note), and a
      ride that is not at 97-99 % memory -- or a runtime that does not answer it with blocking collections.
    - **Queued for the second: a threshold pair.** The runtime is .NET Framework; `COMPlus_GCHighMemPercent` (hex,
      read once at process start from the process's environment; the name is in this machine's clr.dll) moves the
      90 % line. Three ring rides on one tree (c054fe5f = a189a326 + a log line naming what the process started
      with), A1 at 99 % / B default / A2 at 99 %, tickets 20261110025957660 / 030003671 / 030009693, plain, at the
      back. Read: blocking gen2 frames per ride and frames over 100 ms, with free memory beside each. Untested; no
      figure is claimed for it.
    - **The threshold pair ran (11-10 06:00-06:30): at 99 % no ride has a blocking gen2 frame; the default ride
      between them has two.** Three adjacent rides on c054fe5f, limit 114-115 W throughout, 86 C mean / 89 max, the
      Alienware helper suspended; no "tick failed", no cwe_crash.txt, each with the usual quit hang. Each log names
      its arm ("gc: high-memory threshold ...").

      | ride (saved) | arm | frames | mean / p50 / p95 / over 100 | worst | free memory, mean / min | gen2 in the ride | frames with a blocking gen2 |
      |---|---|---|---|---|---|---|---|
      | 1110_061011 | A1: 99 % | 15,444 | 23.0 / 21.1 / 36.0 / 6 | 190 ms | 1.2 / 0.8 GB | 3 | **0** |
      | 1110_062018 | B: default (90 %) | 15,547 | 22.9 / 20.5 / 35.9 / 11 | 391 ms | 0.9 / 0.4 GB | 7 | **2** (386, 305 ms) |
      | 1110_063028 | A2: 99 % | 16,236 | 21.9 / 19.6 / 34.6 / 5 | 181 ms | 1.0 / 0.5 GB | 3 | **0** |

      Frames per 360 m window, no leg out of line: A1 1374 1505 1458 1334 1469 1201 1325 1349 1152 1124 1174; B 1296
      1358 1411 1335 1428 1312 1446 1443 1153 1107 1232; A2 1373 1518 1467 1426 1504 1360 1498 1458 1157 1085 1294.
      - Means and p95 do not move: the lever removes the 300-450 ms frames and nothing else.
      - Cost seen once: the managed heap reached 2,154 MB in A2 against 1,201-1,202 MB in A1 and B (fewer full
        collections hold more). The game's private memory rose by run order in all three (22.0-22.6, 22.4-22.8,
        22.5-23.1 GB), so the extra gigabyte sits inside a figure that was rising anyway.
      - Left in every arm, and now the whole of "over 100 ms" on R1: campaign.Tick once (116-175 ms), FarShells'
        first read (106-123 ms), SettlementPeople at the arrival (165-187 ms), SeaRaiderCamps once (143 ms), and
        2-3 frames of 100-200 ms a ride with no collection and no system of ours named.
      - **How it ships:** the variable is read once when the game's process starts, so the mod cannot set it; the
        launcher does. `tools/explore.ps1` (the "Play Sargot" shortcuts) sets it to 99 % for its own process, which
        the game inherits (`-GcHighMemPercent 0` leaves the runtime alone); `tools/run_autotest.ps1
        -GcHighMemPercent 99` does the same for a test run and is off by default, so pairs stay plain unless both
        arms ask for it. A game started from Steam or the game's own launcher does not get it. Nothing on the
        machine is changed.
  - **The GPU's limit came back by itself at 03:36:49 on 11-10 (45 -> 110 W), 58 minutes after it fell.** It rose on
    the 5 s sample after the GPU first read 60 C in the low window (idle while a look run quit). No key was pressed
    and the Alienware helper was suspended at both changes. The low window (02:38:40-03:36:49) held only look runs:
    no frame row is in it. One case: a reading, not a rule. A row's mode is the limit sampled at its own time.
  - **The proof pair for 7ada0149 (11-10 04:45-05:02, limit 114-115 W in all 232 samples): no frame difference
    shown, and the control's totals are void.** Adjacent rides, each wrote its result, no cwe_crash.txt, no "tick
    failed". Frames are counted per 360 m window from the `ridetour: N m` lines.

    | ride (saved) | tree | mean / p95 / over 100 | first 2,881 m: frames (ms) | next 1,081 m, the return to Sargot: frames (ms) | free memory, mean / min | blocking gen2 |
    |---|---|---|---|---|---|---|
    | 1110_045252 proof | 3a4208fc (main, with the fix) | 23.4 / 37.0 / 7 | 10,965 (21.9) | 3,285 (27.4) | 1.1 / 0.3 GB | 385, 293 |
    | 1110_050312 control | 932ada11 (before it) | 26.5 / 49.6 / 8 | 10,681 (22.5) | **2,055 (43.8)** | 0.7 / 0.3 GB | 172, 313, 300 |

    - **The gap in the totals is the control's last leg, and that leg is not the old tree's behaviour.** Over the
      same three windows the six earlier rides of the 115 W series (S2's and G3's trees, with and without G3's
      MoverBodies refactor, two with read_pool_decommit=1) made 3,240 / 3,260 / 3,218 / 3,316 / 3,193 / 3,337
      frames; the proof 3,285; this control alone 2,055. 26.5 / 49.6 is not "before the fix".
    - **The control's last leg (05:00:07-05:02:35):** GPU 100 % in every 5 s sample at full clock (2,445-2,460 MHz,
      software thermal slowdown not set, 81-87 C) drawing only 57-83 W; CPU load down to 44-66 %; our systems
      ~4.5 ms a frame as in the proof; fewer men in view (one 136-man party against ~650 men in five parties over
      the proof's leg); free memory 0.4-0.5 GB at its onset. The proof's same leg: GPU 100 % for its first minute
      at 2,010-2,070 MHz with the slowdown set, 80-89 W, 27 ms. A pegged GPU drawing less power at a higher clock
      for 60 % of the frames waits on something other than shading. **Cause not found**; one case in eight rides.
      The amount of video memory on the card does not tell the two legs apart: 6,437-6,481 MiB of 8,188 through
      this leg against 6,444-6,486 through the proof's. With no game up the card holds 98-154 MiB (687 samples;
      Windows counts 173 MB over 37 processes), so no desktop app takes the card's memory; the "3.07 GB with no
      game up" first written here was the next run's load stage. In a fight the game holds 5.7 GB on the card and
      0.3 GB of video memory in system memory. Whether that split moved in the slow leg is not known: from 05:17
      a logger writes it every 30 s (scratch `vram_game.csv`), so a repeat will show it.
    - **On the first 2,881 m the pair differs by 2.7 %**, inside the spread of repeats on one tree (9,760 / 10,771 /
      10,788 frames on G3's tree). Frames over 100 ms 7 against 8; MoverBodies' own cost 0.10-0.19 ms in both. The
      fix stays on main on its mechanism (no finalizable Scene wrapper per check); its frame effect on R1 is not
      resolved by a ride. Main's five-line fix reads as G3's tree with the refactor did (23.6 / 37.0 / 9, 23.8 /
      37.0 / 8), so d4e86d39 is not needed on main for frames.
    - **The return to Sargot is the slow part of R1 on every tree:** 27-28 ms a frame over the last 1,081 m against
      22 ms before it, in seven rides on main's, S2's and G3's trees, with the GPU at 100 % and thermally slowed in the proof. That
      leg holds 510 of the proof's 1,361 frames over 33 ms on 22 % of its frames. Main-thread savings do not move
      it; what is drawn on the approach does, and the GPU's clock (2.0-2.07 GHz slowed, 2.46 cool). Asked of S2: a
      reading of what the GPU draws there.
    - Reading rule: a ride's totals are printed with its frames per window; a leg out of line with the other rides
      voids the totals.
- **Flipped:** main cb037409 merges claude/s2-region1-frames up to ed1a3864. The three conflicts were both-sides additions,
  kept both; compiled and harmonycheck clean. e9f5a9f5 sets `scratch_skip_oninit=1` in the shipping profile.

**Phase 1 fights (121dc-dh, physx_park_far_statics off / on, movers off in both): battle frames 38 -> 25 ms.**

| pair | mean off / on | p95 off / on | winner | killed | wounded | fled |
|---|---|---|---|---|---|---|
| 1 | 38.5 / 24.9 | 57.2 / 41.3 | same (defenders) | 45 / 44 | 30 / 13 | 62 / 71 |
| 2 | 37.3 / 24.6 | 55.8 / 41.7 | same (Looters) | 58 / 45 | 27 / 15 | 58 / 42 |
| 3 | 38.5 / 25.1 | 62.0 / 44.1 | same (Looters) | 61 / 64 | 31 / 38 | 50 / 57 |

- 0 crash and 0 "tick failed" in all 8 runs.
- Guards: 590,207 parked, 0 within R in 109 checks; 0 records lost; the world lock held ~40k times, 0 given up, worst wait
  47 µs.
- Cost: 2.9-3.1 ms a frame, mostly VirtualQuery. A follow-up after the proofs.
- **Wounded again lower with the lever on** (29.3 against 22.0), the same way as the movers (28 against 22-23). The two levers
  share only the frame rate. The frame-pad fights (fronted, 121iya-iyd) must show it.
- **The treeproof pair (121da / db) was blind on arrows and ragdolls:** arrows read Missile.Entity.GlobalPosition, which never
  moves, and the bone list was empty. Rays and the near trunk were the same in both arms. A fixed pair (MBMissile.GetPosition;
  bones read alive first; an empty read FAILS) is fronted at 121iw / ix.
**Phase 1 flip pairs (121iq-iv, off / on, movers 0 in both):**

| pair | runs | mean | p95 | p99 | over 100 ms |
|---|---|---|---|---|---|
| R1 ring, 4.3 km | 20261109_085304 / 090319 | 25.7 / 26.4 | 46.8 / 42.6 | 67.6 / 61.4 | 29 / 25 |
| R4F settled | 20261109_091407 / 092457 | 37.5 / 27.8 | 57.4 / 47.8 | | 3 / 0 |

- R1: p50 21.7 -> 23.9; over 50 ms 531 -> 323.
- R1's mean is +0.7 ms because of the lever's own upkeep: 3.15 ms a frame on the main thread, mostly VirtualQuery liveness
  checks (3.5 M). It saves ~2.5 ms of static merge a frame. So the median pays and the tail wins.
- R4F: PhysX 27.9 -> 35.3 Hz.
- INT (093042 / 093623): functionally identical (3/3 entered by door, 0 failures, 595 pieces, the same spots and walkers).
  The off arm fails only on its frame rule: worst frame after entry 106 ms, against 74 ms on.
- Guards on the ride: 4,584 gone with their actor, 42 found cleared, 483 reused addresses caught, 0 records lost, 0 within R
  in 702 checks.
- **Next (approved):** G3 replaces the VirtualQuery liveness check with PhysX's own pool ranges, logging any fallback.
  Behaviour is unchanged. Then on the final build: an R1 off/on pair and a treeproof on arm.
- **The pad fights are cancelled by the user** (11-09, to G3: "Dont do this test. It's a waste."). Both levers' casualty check
  is met on the mechanism:
  - neither touches anything an agent, missile or dynamic can reach;
  - the same winners;
  - the wounded shift is recorded as a frame-rate effect.
- **121iw / ix void as proof.** Both arms read the same, but two checks still measured nothing:
  - the arrows were fired from below the ground and hit the terrain;
  - the ragdoll's visuals go invalid after death.
  The test is fixed:
  - arrows go 1.5 m up, along a ray that meets the trunk first;
  - the ragdoll is read every frame for 3 s, bones and then new stepped-world dynamics within 4 m;
  - an empty read FAILS.
- **Final build** (upkeep fix + test fix): 121ka / kb R1 off / on, 121kc / kd treeproof on / off. Clean, but neither bar met:
  - R1 (20261109_101841 / 102855): mean 23.7 -> 25.7, p95 43.7 -> 41.9, p99 63.3 -> 61.3, over 50 ms 431 -> 318.
  - The pool path never engaged: 0 slabs, 23.1 M reads outside them. PhysX's Pool2 slabs are 4096 bytes holding
    4096 / sizeof(T) elements, and the check wanted an exact fit. The audit's liveness reads are the whole upkeep (2.7 ms a
    frame).
  - Treeproof (103247 / 103635): arrows and ragdoll now read, the same in both arms (arrows stop 7-10 m out, no bone past
    the trunk's axis, PhysX bodies seen). Both arms failed, because the marks used the trunk's box half-width and the
    collision is far narrower.
  - Fixes:
    - pools sized by slab bytes, with a page set and a self-check that marks the model BROKEN on any change;
    - the treeproof judged against the surface measured by stepped-world rays, and where each arrow stuck.
  - Rerun as 121ma-md (moved behind S5's rock shots, which the user was waiting for).
- **121ma-md: bars 2-4 met; treeproof arrows pass; the ragdoll needs one more pair.**
  - Pool path engaged: 54,352 static and 565 dynamic slabs, 0 reads outside them, 0 VirtualQuery, 29,201 slab entries
    checked unchanged (not BROKEN). The slab array grew 49k -> 54k during the ride, all appends.
  - Upkeep 3.1 -> 1.0 ms a frame (audit 0.55-0.59, check 0.21-0.26, tail and moves 0.12-0.15).
  - R1 (20261109_105734 / 110803):

    | arm | mean | p95 | p99 | over 50 ms | over 100 ms | worst |
    |---|---|---|---|---|---|---|
    | off | 27.0 | 51.0 | 74.8 | 707 | 38 | 799 |
    | on | 27.1 | 44.8 | 67.3 | 433 | 32 | 451 |

    The off arm is 3.3 ms slower than 121ka's off, so +0.1 is noise.
  - Treeproof (111235 / 111658): arrows PASS in both arms, all 6 stuck at 11.2 m on the line (the surface is at 12.2).
    The ragdoll failed both arms on test geometry: the trunk's collision is narrow and off its box's centre, so rays from
    the man's spot missed it. In both arms bones and bodies stayed short of it.
  - Fix: the man stands on the arrows' line, 0.9 m short of the measured surface, and is pushed. He must reach the trunk,
    and nothing in its shadow may sit more than 0.5 m past the surface. Pair 121mf / mg.
  - 0 crash, 0 "tick failed" in all 4. **Phase 1 flips when 121mf / mg pass.**
- **121mf / mg: treeproof pair rule PASS.**
  - On (20261109_113021): all pass; 4/4 trunks parked; arrows 3/3 stuck at 11.2 m; the ragdoll stopped at the trunk.
  - Off (113403): fails only "every trunk parked".
  - Both arms clean.
- **Flipped.** Main e396522a merges claude/g3-battle-fps up to 7a5cfe74 (merged clean; compiled; harmonycheck 0 errors), and
  39ce7f8e sets `physx_park_far_statics=1` in the shipping profile, pushed.
- **Phase 1's shipping flip waits for:**
  - the treeproof pair;
  - R1 on <= off;
  - the fallback count near 0;
  - no crash and no "tick failed".

**Phase 1 (far statics, physx_park_far_statics, build 0f927a9c)** is queued after S2's set:
- 121ia/ib: tree proof on/off (rays, arrows, ragdoll, a horse through a trunk);
- 121ic-ih: three 2x100 off/on pairs;
- 121iq-iv: R1, R4F settled (movers 0 in both arms, against 121b2) and INT, each off then on.
**SIEGE sr1 = SIEGE_m3:** every siege-layer line identical with timings stripped (292/292 peacetime roots hidden, 322/339 prefab
roots, 17 piece groups, 606 mission objects with the same classes, 7+7 engines, 0 failures), and the same end state (undecided
at 180 s). Only private memory differs: 20,622 against 21,679 MB before the layer. INT sr1 and LOOKH next.
**INT sr1 = im3 / im3b functionally:** 3 interiors entered through their doors, 0 failures, 595 pieces, exits and walker distances
the same, and the interiors take 11 / 21 / 27 MB against 17 / 25 / 28. The worst frame after an entry was 111 ms against 176 /
193; whole-test mean 40.8 against 39.7, p95 68.8 against 69.0. One 377 ms piece read (keep_a_l2_interior__0012_m) came in a
cluster of slow reads the switch can't touch (323-377 ms reads, a 350 ms copy elsewhere), which is a file-open stall, so no
rerun. LOOKH is the last gate before the flip.
**LOOKH inconclusive, no flip yet:** the counts are right (roots 40,696 -> 14,895 at spot 1, 41,293 -> 15,486 at spot 2, cwe_piece
the same), but the gate spot faces heading 0, so the shots show a rock face and a dark cliff. In sr1 a campaign event also
covered both: the party landed on hideout_seaside_8, entered its native visit and was taken prisoner. A replacement look pair,
HV_look0 / look1 (hideoutvisit 120 m out facing the camp, abandoned at 45 s and occupied at 75 s), is queued. **S2's branch is
merged to main as 1af5d423**: every switch default off or test-only (siege_rows_skip_streamed, battle_physics_hz,
stream_bodies_own_frame), plus the HangSampler native snapshot, fixedfight and the diagnostic words. It compiled and
harmonycheck is clean. The flip comes as one small commit after HV_look.
**HV_look0 / look1: images identical where the scene is visible** (mean pixel difference ~2/255, the horse and pose), but a rise
hides the camp from 120 m. **Flipped: `siege_rows_skip_streamed=1` in the shipping profile, main 6fcb58e9** (the accessor
default stays 0). This was the coordinator's call on the exact mechanism, the identical counts and R1's -5.0 / -9.1, after the user
put fps first. HVC_sr0 / sr1 at 60 m (shots at 75 s occupied and 105 s abandoned) are fronted as the confirmation; any visible
difference flips it back the same day.
**Twin PROF (S2, hy0 window spot 1): the standing gap is the engine's mission tick.** Mini 19.8 ms against the twin's 16.3;
mission tick root 0x5B0410 8.1 against 4.4 ms (the whole gap): scene tick 0x1A0000 3.6 against 1.6 (its first call 0x4076C0
copies the scene's object array every frame, reading +0x2d4 on each object -- 0.8 ms exclusive on Mini, not in the twin's top
list) and the physics join 2.0 against 0.5. Render-side equal (5.5 / 5.7 ms). Census: Mini 148.8k entities in 45,226 roots,
twin 62.9k in 2,659 -- Mini's tail is ~40k loose one-entity roots (empty_object 3,098, adam 1,577, stealth_box 1,511, cave
rocks, torches, sack heaps). **The 11-07 "entity count ruled out" verdict is withdrawn:** its removals never shrank the walked
list (148,832 slots both ways). Caveat: Mini's PROF ran merge 1, the twin merge 3 -- **PROF_m3** (Mini, same tree 97d31671,
merge 3) queued and moved up behind R4f. **Coordinator's call (if PROF_m3 holds):** RE whether 0x4076C0's array is roots or every
entity, then a switch at unpack (default 0) to adopt loose props as children of their piece root or skip untagged scriptless
markers (empty_object / adam are often native spawn points -- keep tagged ones); proven like merge 3 (R1 pair, interiors and
siege smokes, townsfolk and spawn counts unchanged).
**PROF_m3 (S2, Mini on 97d31671, merge 3, spot 1): the gap holds on the same DLL.** 148,645 entities in 44,760 roots (cwe_piece
roots 1,043, like the twin's 1,111), so the extra ~42k roots are loose one-entity props from the whole map, not Sargot's:
empty_object 2,559, adam 1,649, stealth_box 1,329, rock_desert_cliff_d 1,027, torches, sack heaps. Frame 24.3 ms (arms
22.2-23.6) against the twin's 16.3; main thread: mission tick 8.8 against 4.4, scene tick 3.9 against 1.6 (copy 0x4076C0 0.95),
physics join 1.6 against 0.5, job-wait spin 0x1D6490 3.7 against 2.1. Removals at run time change nothing again (the walked array
stays at 148,646: the engine never shortens it), so only not creating them at load can test it. **Coordinator: GO (06:40)** on
a switch (default 0) that drops untagged, scriptless, childless markers at load and streams real props by a size-scaled radius
(no visible loss), proven by an R1 pair + PROF, interiors / siege / hideout smokes, unchanged townsfolk and spawn counts, and an
on/off shot pair at real spots (s2_region1/COORDINATOR_GO_loose_roots.md). Expected ~3-5 ms a frame everywhere.
**Where the roots come from: not the baked world file.** S2 traced them to bake_entities.py and proposed a builder switch, but
Mini's `cwe_naval_g2/scene.xscene` (9 MB) holds only 467 roots / 18,186 xml entities: 440 cwe_far_*, one each of cwe_baked /
roadside / bridges / wild / falls, and 22 native markers. The settlements are cut into 10,676 piece folders. The loader, interiors
and siege layers copy whole groups, and no runtime code detaches children. So the ~42k roots are either made at runtime by
something not yet named, or a census artefact (Parent null inside prefab instances). To attribute before any build: positions
against the nearest cwe_piece, growth over the ride, and RemoveTree leaving children alive.
**ROOTS (S2): the ~40k loose roots are the 40 occupied hideouts' props, spawned twice.** The count holds at 40,430-40,453 over the
whole ride, so no growth and RemoveTree is clean. None are under a piece, none are agents. 38.9k sit within 300 m of a hideout
gate, and 35.9k are over 10 km from the camera. The cause is NativeSettlementLoader.SetSiege: at start HideoutPresence makes 40
"SIEGE" swaps (the occupied camps), each sets s.Next = 0, and the row pass spawns every row of the new state as its own root.
In the streamed world the pieces already hold the 'c'/'cs' rows (bake_entities makes a hideout's group the abandoned camp), so
those come in twice. For example, hideout_seaside_8's 2,698 loose roots are exactly its 1,855 cs + 843 s rows. A campaign siege
of a streamed town doubles its cs rows the same way. **Fix b21ea906 (S2): `siege_rows_skip_streamed`** (default 0, logged): a
streamed settlement spawns only rows without 'c' (occupied- and siege-only props: fires, tents, barricades). Expected ~30k fewer
roots (99 hideouts: 73,708 cs against 33,627 s; ~13k occupied-only stay; an s-row distance gate is a later step). Proof, fronted
after BHUNTA: HV_sr0/sr1 (hideoutvisit with the abandoned and occupied shots), R1_sr0/sr1, PROF_sr1; then the SIEGE and INT
smokes. It fixes doubled props and bodies, so it becomes default 1 once they're clean.
**HV_sr0 / sr1 (hideout_forest_6, from 120 m): the fix behaves as designed; no crash.** Both arms: 927 piece entities; the state's
rows go 581 (c) -> 927 (s) -> 581; "SIEGE -- 0 props removed", then "peace -- 348 props removed". sr0 spawned all 927 occupied
rows and at peace removed only the 348 occupied-only ones, so the 579 cs rows stay live on top of the pieces for good: the
duplicate. sr1 skipped those 579 and spawned and removed the same 348 (fires, tents, loot), so the occupied look is unchanged. The
shots don't count as the look check: a hill hides the camp from 120 m, and sr1's shots overwrote sr0's (now kept per run). The
look pair at the camp's gate (frameab spot, sr0 / sr1, shots) joins the SIEGE / INT step, before the default flips.
**R1_sr0 / sr1 (back to back, 11:30 / 11:40, merge 3): -5.0 ms mean, -9.1 p95, the look unchanged.**

| R1 | sr0 (off) | sr1 (on) |
|---|---|---|
| all frames | mean 33.7, p50 28.2, p95 60.6, p99 86.6, >100 63 | mean 28.7, p50 23.8, p95 51.5, p99 73.7, >100 43 |
| read frames | mean 51.6, p95 80.1 (loader 16.6 ms) | mean 45.5, p95 73.6 (loader 17.0 ms) |
| no-read frames | mean 30.1, p95 49.9 | mean 25.9, p95 42.8 |

The loader costs the same per read, so the gain is in the frame underneath, where the twin pointed. Both runs clean, with the
start-up lines at 0 and 1. The ride shots at 1400 / 2800 / 4200 m are identical apart from the rider's pose
(s2_region1/photos/sr_*.jpg). One pair, but 5 / 9 ms is beyond merge 3's ~2 / 3 ms run-to-run spread. Note the day's drift:
sr0's 33.7 is slower than the 04:03 baseline's 28.6 on the same code, so read the delta, not the level. PROF_sr1 (010) prices
the census and profile next. The physics-rate pair (hp0 / hp30) now queues both arms at once (011 / 012), so no gap can split it.
**PROF_sr1b (S2, 12:31-12:41): no hang (the sampler fix afab3270 holds), and the census confirms the dedupe.** 112,937 entities
in 15,065 roots, against 148,645 in 44,760 (PROF_m3). 13,418 loose roots are left (~13k predicted), and 30,121 siege rows were
skipped as already in pieces. Main thread at spot 1: scene tick 2.2 ms against 3.9, per-object copy 0.4 against 0.95, mission tick
7.6 against 8.8; physics join 2.05 against 1.6, unchanged within noise. The standing frame barely moved (23.3 against 24.3)
because this run was render-bound: the renderer ran at 51 fps against 104. Nothing heavy was running then; the only event was
Kernel-Power 105 (the power source changed at 12:08:52 and back at 12:09:26). Watch the renderer fps on the next runs. The R1
pair stays the frame proof. Next, before the default flips: SIEGE on sr1, INT, and LOOKH (sr0 / sr1 at the camp gates), queued
after hp0b / hp30b.
**INT_im0 / im3 (S2, interiors_piece_merge 0 against 3): both FAIL, not called yet.** im3's three core rooms are ready in 22.4 s
(im0: the lord's hall not ready at 60 s); room pieces 595 against 1239, worst piece 32 against 66 ms (tavern 46 -> 16, keep 54
-> 18). But im3's worst frame in the second after an entry is 176 ms (the tavern, +379 ms), over the 100 ms bar, against
im0's 98; and its town frames are worse: whole test mean 39.7 / p95 69.0 / 40 over 100 against 32.7 / 58.3 / 30. Merging
shouldn't touch the town once the rooms are in, and memory sat 1 GB higher, so it may be noise. Entering three rooms works on both
arms. **Repeat queued (im3b, then im0b, back to back).** If im3b repeats the entry spike and the town frames, keep it off and try
merge 2; if the frames come out equal, take merge 3 for the readiness and chase the entry spike on its own.
**Repeat (im3b / im0b) confirms it:** merge 3 has the core rooms ready in 22.4 / 27.5 s (unmerged: the lord's hall not ready at
60 s, both runs) and about halves total loading (629 frames x 44.6 ms ~ 28 s against 1476 x 41.3 ~ 61 s), but each frame carries
more: frames while rooms stream are mean 40.8 / 44.6 and p95 65.6 / 75.9, against 37.5 / 41.3 and 60.6 / 65.0. The worst frame
in the second after an entry is 176 / 193 ms, against 98 / 150 ms. The entry spike exists unmerged too, so it is partly the
world's own hitch, and it breaks the nothing-over-100 bar either way. **Decision: interiors_piece_merge stays default 0.** An
im2 pair (merge 2) is queued after ROOTS; the entry frame goes on S2's box 3 hitch list.
Caveat on INT's whole-test lines: the test makes some of its own slow frames. Each screenshot takes 1.0-1.1 s (6 of im3b's long
frames) and the memory step's gen2 GCs 370-420 ms, so INT's over-100 counts and worst frames overstate play. The entry window
starts before the inside shot, so the entry spike is genuine. Its diagnostic, INTW (`entrywalk`, 17be6a6c: the main thread
sampled from each Enter through its first second, no shots, not a pair arm), is queued at the back.
**im0c / im2 settle it, and the decision above is reversed: interiors_piece_merge default 3 (c92565e5).** Three unmerged runs never
had the core rooms ready at 60 s; merge 2 had them at 42.8 s, merge 3 at 22-28 s. The entry spike ran 98-204 ms unmerged, so it
belongs to entering, not to merging. Loading frames (unmerged 37.5-43.3 mean; merge 2 45.3; merge 3 40.8-44.6) can't be told
apart at the day's ~6 ms drift in the unmerged arm. All eight INT runs were clean (no crash file, no tick failure). Merge 2's
loading p95 was no better, so there is no frames case for it. The entry spike stays on the hitch list (INTW).
**SIEGE_m1 (run 20261108_011532): every siege-layer count identical** (292 of 292, 322 of 339 -- the 17 are scene borders and envmap probes the builder never puts in pieces, S2's offline check) -> **default 3 on main, a689371c.**

## Order of work

1. Agreed 2026-11-06: the 3 km core, both lists as they stand. The frame limit: 30 fps.
2. Fixes already found: fieldmorale's stall and own-side count, pursuit's test speed, the visit gate stall.
3. Run every row above once at Sargot, on Mini, one batch per queue slot; write the missing off twins.
4. Shoot the photo sheet; fix by the user's notes, one batch of world changes per build (offline gate and preview first).
5. Frames to the limit on R1-R4.
6. The user's 2-hour playtest; route the reports; repeat 2-6 until it is clean.

## Findings, 2026-11-06 (branch claude/coord-region1-fixes; all four runs still had Mini's old settings, baked_gi 0)
- **fieldmorale** (run 20261106_135535): with the leave-field fix the fight ends 2 min after the break (13:52:00 ->
  13:53:59), no stall, team probe silent; the test allows 90 s. "Men left it alive: 0": no routed man left by
  LeaveField -- the winners chase within 12 m (RoutedLeaveClear), so none is ever let go. Next: let a routed man go
  after RoutedLeaveSeconds whatever is near, or count the stragglers' rule as leaving. Own side passes now (10 of 13).
- **fieldmorale_off** (run 20261106_140119): fails as it must.
- **pursuit** at Sargot (run 20261106_141011): the test's looters flee (FleeToPoint) from Berican's and Derthert's
  parties near Sargot instead of engaging: the test must pick bandits with no lord near, or clear the lords first.
- **visitcamps** at Sargot (run 20261106_141941): Yalyr never walked in through the gate (as Andros at Epicrotea on
  11-05); the camp cost 6.3 ms a frame (27.6 -> 33.9), over its 3 ms budget.
- Next batch: the same four with live's settings (Mini synced after these runs), then the 12 activities.

## Findings with live's settings, 2026-11-06 14:20-15:00 (baked_gi 1, everything as the user plays)
- **CRASH, first after the reset** (run 20261106_144043, fieldmorale_off): the test's KillAgentCheat -> HandleBlow ->
  Mission.OnAgentHit -> Agent.CheckToDropFlaggedItem: IndexOutOfRangeException, then the same in Mission.OnTick, and the
  game went down. G3 saw the cheat-blow throw x8 on 11-05 with the old settings, without a crash. Unknown yet whether a
  real blow can reach it: read CheckToDropFlaggedItem (ilspycmd, the scratchpad's Agent.cs) and what of ours edits an
  agent's equipment or flags (combat_wound_hand_visual, disarms, pick-ups) before blaming the test. Read 11-06:
  native runs it on EVERY hit, after all behaviours' OnAgentHit (Mission.cs ~5678), indexing Equipment[] by the
  wielded index -- so a real blow reaches it too if one of our OnAgentHit handlers drops, unequips, kills or removes the
  victim first. Listed 11-06: ours that touch the victim are joust, tournament, siege-assault and hall-fight FadeOuts
  and the wounded-hand sheathing (heroes only) -- none in an open field fight. Likelier: StrikeDownEnemies (AutoTestProof.cs
  275) cheat-kills a man already fading out or leaving the field (a removed agent's wielded index is garbage). First:
  skip agents with IsFadingOut()/not IsActive() in StrikeDownEnemies and rerun fieldmorale_off; a crash then = real.
- **fieldmorale** (run 20261106_143106): no morale break -- the 4:1 rule routed the Looters first (1 rout), so nothing
  after it was tested. With live's switches (fight_close_in, enemy_formations, battle_orders...) the fight runs faster;
  the test must hold the 4:1 rule off or start the break before it.
- **pursuit** (run 20261106_145121): the Looters flee to Morcon's party (FleeToPoint) -- the same test-setup fault.
- **visitcamps** (run 20261106_150054): Romund walked in through the gate (passes now); only "came back to his men
  while all was seen" fails. visitcamps_off fails as it must.
- **Crash settled, 15:14** (run 20261106_151424): with no cheat blow on a fading man (c212953d) fieldmorale_off ran to
  the end with live's settings -- no crash file, no failed cheat blows, fails as an off twin must. It was the test, not
  a risk in the user's fights.
- **fieldmorale with live's settings, 15:15** (run 20261106_152539, after 1e "morale decides routs" + 30 s leave):
  the Looters broke on morale (not 4:1), 36 of 39 ran, victory 32 s after the break, 37 left alive. Two test faults
  left: (1) more Looters started a second fight before the check -- fixed in c71f2906 (the fight's own outcome),
  not run yet; (2) own side: Sargot's parties joined the player (162 against 45), so the enemy broke, not his army
  ("his men run: 0 of 48"). Next: stage the own-side half where nobody joins him, or 2 km out of Sargot.
  fieldmorale_off (run 20261106_153558) fails as it must.
- **pursuit at Sargot, live settings, 16:20-16:43** (runs 20261106_162022, 163134, 164327): when the riders were Sea
  Raiders (sea-going bandits: native's always-engage radius is 10 encounter distances) every check passed but the
  galloping one, which native can't pass inside that radius (test fixed, 36605388). With Looters (5 distances) the
  chase ends 1 s in: "the AI let go (GoToPoint, target none)" -- native re-decides away from a walking player 300 m off,
  and the engage score is the same walking or galloping (3.1), so the patched seen speed doesn't reach the score.
  Next: find which native call re-decides (DoNotMakeNewDecisions is cleared for the chase?) and why the seen speed
  misses CalculateInitiativeScoresForEnemy's num8 (LastCalculatedBaseSpeed getter inlined?). Test-side: the spot now
  avoids lords, armies, castles and towns (5d480a43); the Looters engage.
- **pursuit, 16:45-17:08** (runs 20261106_165651, 170820), after d085e6f7 (the player counts as moving for native's
  question): native's decision now reads speed -- walking EngageParty 6.8-7.4, galloping FleeToPoint 0.1. 165651:
  the party rode at 4.7 m/s against the rule's 4.5 and caught the player; the one failure was Looters fleeing to
  Rodarac's party passing by. 170820: no lord near (1275 m), but the riders' campaign party never moved (0.0 m/s,
  chases started 2, no chase end) -- its men moved 1.3 m/s. Next: log the riders' campaign path and behaviour when they
  stand, and pin one known-good spot instead of picking a fresh one each run.
- **pursuit, 17:20** (run 20261106_172035): the riders were EngageParty on the player, IsMoving true, yet moved 0.3
  m/s: riders at map (301.76, 457.61), the player at (301.76, 465.53), straight south of him, 396 m. They engage but
  make no ground -- most likely no campaign path between the two at that spot (the test picks its spot and the
  riders' side by the scene's navmesh, not the campaign's). Next: place the riders where the campaign path to the
  player is short (MapSceneWrapper path length, or spawn them on the road he came by), then rerun the pair.
- **pursuit, 17:32** (run 20261106_173220): the riders now start with a 300 m campaign way to the player (8b9a8537),
  but another Looters party, not the test's, ran him down at 17:26 (110 m off at its start) during the wind steps;
  the riders' phase began with him in that encounter, so it ended at 0 s and "caught" passed on someone else's
  encounter. Next: before the riders come, hold every other hostile party within ~3 km (their decisions held, or sent
  off) for the test's length, and require that the encounter is with the riders.
- **pursuit isolated, 17:38-18:00**: the test now holds every other party within 3 km (decisions held, Hold or kept in their
  settlement; 38-43 at Sargot) from the moment he stands at the spot, checks nobody met him before the riders, and counts
  only an encounter with the riders. Run 20261106_174934: the riders were held too, so their default was Hold and native
  let go of the chase 1 s in -- the riders now get a bandit's PatrolAroundPoint back. Run **20261106_180049: pursuit PASS**
  (4.6 m/s against the rule's 4.6, caught 25 m off, the encounter with the riders), **pursuit_off FAIL** as it must.
  Its cwe_crash.txt: a caught first-chance NullReferenceException in NavalDLC's NavalAgentsLogic.OnAgentRemoved
  (affectedAgent.Team.TeamSide) when PartyPresence faded a teamless leaver -- the game went on; the behaviours after it
  missed that removal. Guarded (NavalBattlePatches: no team, NavalAgentsLogic skipped); rerun in b3. Read 18:10: NOT caught
  by native -- it unwound through the engine's FadeOut into PartyPresence's own catch ("parties: tick failed", the rest of
  that tick skipped), the class of throw behind this week's two crashes. Who: a Looters man walking on after the
  campaign ended a fight (OpenWorldBattles.cs 1988/2040 set such men back to no team), faded once unseen 1.5 s later. Only
  ships' crews are in NavalAgentsLogic's lists (AddAgentToShip), so the guard also takes a teamless man out of every
  team's crew list (no stale crewman). First seen in all retained runs since 11-05. b3 carries the skip only. "its men ride with it"
  passed in the off twin at 0.0 m/s: it now needs a rule speed above 0.
- **visitcamps, the last check**: run 20261106_150054's lord, inside, never came out by the gate while all was seen: the
  long stay's camp stands past the settlement's ground (150 m out at Sargot), the column marches off, and the gate's way
  out (party_arrivals' DepartureSpot) only serves a party within 150 m of the gate. For 90 s after a stay it now serves
  450 m (PartyPresence StayOverAt). Rerun in b3.
- **fieldmorale own side**: the check now follows his party's men in the fight from the start (not only those still standing
  at the break: run 155505 broke at 2 of 50 left and read 1 man): of those the test did not strike down and the enemy did
  not kill, at least 8 must be left and 7 in 10 of them run, alone or with the break. Rerun in b3.
- **Off twins for 8 activities** written (not run): camp_off, tavern_off, brawl_off, fishing_off, jobs_off, worksites_off,
  hunting_off, roadside_off -- each test now turns its switch on with Pin(TurnOn(..)) (put back after the word); every one
  of those switches is read live by its system. Still to write: tournament/arenawatch, hideout, barter, quests, gathering.
- **Run b3 = 20261106_182954** (visitcamps, fieldmorale, pursuit pairs in one run, set:battle_morale=1): **counts for
  nothing** -- every on word failed and it has a crash file. Lesson: one pair per run; the fights and held parties of one
  word spoil the next (Tanir, the visit lord, and Morcon joined the own-side fight: 43 of his 49 struck down, his army
  never broke; pursuit's riders then "let go (GoToPoint)" at 0.3 m/s). visitcamps had Tanir, not Romund: "walked in
  through the gate" failed, the camp cost 5.5 ms (27.3 -> 32.8), and he still did not come back while all was seen.
- **CRASH RISK, open (b3, 18:21:57)**: FieldFinish's StrikeDownEnemies (AutoTestProof.cs 277) cheat-blow ->
  Agent.CheckToDropFlaggedItem IndexOutOfRangeException again (c212953d's skip of fading men did not cover it), then our
  combat tick threw IndexOutOfRange in SandboxAgentStatCalculateModel.UpdateHumanStats (via NavalAgentStatCalculateModel)
  every second for 5 s: one agent's wielded index was garbage, so a real blow on him would throw in native's OnAgentHit
  too. Lead: the fight had just taken in men "as they stand" from Tanir's party, which had sat in a visit camp
  (AiCamps posed men: sitting, on watch, props) -- check what the poses do to a man's equipment/wielded slots, and log
  the agent (index, troop, WieldedWeapon indices, party) in StrikeDownEnemies' catch before guessing further.
- **Run p3 = 20261106_184159** (pursuit pair alone, full naval guard): crash-free (no crash file, no tick failures; the
  guard took 2 teamless removals, #51 and #141, at 18:33:57). pursuit_off fails as it must, but **pursuit FAILS**: spot
  1800 m out (180049's was another), 30 parties held, a 301 m campaign way, native engaging (walking 7.1, galloping
  FleeToPoint 0.1), the chase on at 5.5 m/s -- and the party moved 0.1 m/s ("EngageParty, moving True", 400 m off at the
  end), as run 172035's 0.3 m/s. So the way is not the cause. Next: log the riders each 5 s of the chase (Position, its
  Path/next point, TargetPosition, MoveTargetPoint, Speed, IsMoving, the speed PartyPursuit hands the model) and pin
  180049's spot and bearing to see whether the spot decides it.
- 18:55 the user: "don't stop at 98%" -- work goes on.
- **wield_index_guard** (new, default 1; Gameplay/WieldIndexGuard.cs): native's CheckToDropFlaggedItem (every hit) and our
  combat stat refresh skip a man whose wielded slot reads outside the five weapon slots, and log him (the first ten) with
  his troop, slots, team, party and action -- for the IndexOutOfRange of runs 144043 and 182954. StrikeDownEnemies' catch
  logs the same. The pursuit test also traces the riders every 5 s of the chase (position, target, next point, path,
  speed, raft, face).
- **fieldmorale pair alone, run 20261106_190759**: the original IndexOutOfRange did not recur (no failed cheat blow, no
  tick failure). Its crash file was the guard's own first-chance NRE: it read a horse's wielded slots (horses throw;
  native returns before reading them) -- fixed, it now skips any agent that can't wield, as native. fieldmorale FAILS on
  staging: Sargot's parties joined through party_witnesses (226 on his side): the Looters broke only at 1 of 120 left,
  "4 of 7 run"; his own army never broke with 138 beside him (42 of his 49 struck down, 1 of 7 spared ran).
  fieldmorale_off fails as it must. Fix: the word pins party_witnesses=0 (joining is that switch's own pair).
- **fieldmorale, run 20261106_192333** (witnesses pinned off; no crash file, no tick failure): **the enemy half passes**
  (Sea Raiders broke on morale at 37 of 120, 40 of 40 ran, 39 left alive, not by 4:1). The own half fails: its
  FieldBand took the same Sea Raiders the first half broke (70 men "as they stand", still panicked), so no enemy counted
  as standing, his side was never outnumbered, and nothing broke while the test struck down 34 of his 48. (Between the
  halves those Sea Raiders also met him again and his army did break, 19:14:49, "25 of 82 left, against 37" -- no check
  read it.) Fix: the second half avoids the first half's band (BringBandits overload with a party to avoid).
- **fieldmorale, run 20261106_194410: PASS, both halves** (enemy: Looters broke at 26 of 120, 39 of 41 ran, 45 left
  alive; own: his army broke at 3 of 50, his men run 7 of 8, of the 9 he did not lose 8 ran). fieldmorale_off fails as it
  must. Not yet a proven pair: the run has a crash file and 6 combat tick failures, from **men dead to native but active
  to us**: looters of PartyGroupAgentOrigin with no team, health 0, State Active, their wielded slots reading garbage
  (-718832056/32766: a pointer's two halves -- freed native memory) or a held empty slot. Every cheat blow on them threw
  (NRE in CheckToDropFlaggedItem), and our combat refresh threw in UpdateHumanStats each second. This is the likely root
  of the IndexOutOfRange of runs 144043 and 182954. Native's own blows can't reach a freed man (no body left), but our
  calls through a stale reference can, and UpdateAgentProperties writes through it. Guarded (WieldIndexGuard.Gone:
  active and health <= 0): no drop check, no stat refresh, no test cheat blow. **Open:** how a man dies natively while
  Mission.OnAgentRemoved (which sets State first) never runs for him -- the next lead is the death path of a teamless
  walker (a party walker hit inside a fight) and whose list still holds him (OpenWorldBattles' fighters, our refresh queue).
  Rerun queued (run fm4).
- **fieldmorale, run 20261106_200437** (with the Gone guard): no tick failure, no guard hit; the enemy half passed
  (Looters broke at 35 of 120) and his men ran 7 of 7, but "his army runs" failed its bar of 8 (7 spared: the army broke at
  3 of 50, the test striking 6 a second and the break not read before the fight's 20th second) -> 2 a second now.
  Its crash file: LootField.OnAgentRemoved threw (Team.Invalid's IsEnemyOf, a man of no side killed) and the **system
  guard turned looting off for the session** -- in the user's game too. Fixed (Team.Invalid skipped). Across the retained
  runs since 11-05 the guard stopped LootField twice and **PartyOrders** once (194410): native's
  Formation.SetMovementOrder -> set_Defensiveness -> UpdateAgentProperties threw in UpdateHumanStats on such a dead-but-
  active man still in his formation. So native code reaches them too: the guard now also skips Agent.UpdateAgentProperties
  for a man active at no health (prefix; needs the per-tick frame check before it goes live). Rerun queued (fm5).
- **fieldmorale, run 20261106_204042: PASS** -- the own half at last reads an army breaking: his army broke at 32 of 50,
  24 of the 28 he did not lose ran (the test struck down 4); the Looters broke at 17 of 120. fieldmorale_off fails as it
  must. Still not clean: its crash file is UpdateHumanStats' IndexOutOfRange through UpdateAgentProperties at 20:40:01 (the
  off twin), from a man with health left but a wielded slot out of range; PartyOrders went off again. The guard skipped
  #158/#177 battanian_volunteer (his own men the test struck: health 0, team Defender, wielded -1/-1 and 71/70, slots
  empty) -- so cheat-killed men too stay active with their native side gone. The guard now also skips a man whose wielded
  slot is out of range or held empty (both the drop check and the stat update). Rerun queued (fm6).
- **fieldmorale, run 20261106_212110: the proven pair** -- PASS / FAIL, no crash file, no tick failure, no system stopped.
  The guard still skipped 5 stat updates, all at 21:13:08 as the first fight ended: **his own battanian scouts (#67-#75),
  health 0, team Defender, SimpleAgentOrigin** -- the origin PartyPresence.ReturnPlayerMen hands men walking on from the
  fight. **Root cause found:** the fight's end takes back men killed in its last moments (health 0, their removal still
  to come): ReturnPlayerMen (the player's men) and OpenWorldBattles.StandDown (everyone else: Unbind, FadeOut, or walk on
  with SetTeam(null) -- run 194410's looters at health 0 with no team) checked IsActive() only. A dying man was handed a
  new origin, team and orders and kept in the column, his native side gone. Both now skip a man at no health.
- **Verified, run 20261106_214520** (195c7d85): fieldmorale PASS (Looters broke at 35 of 120; his army at 33 of 50, 27 of
  the 30 he did not lose ran), fieldmorale_off FAIL; no crash file, no tick failure, no system stopped, **and the guard
  logged nothing** -- no half-removed man left. A second clean pair. (The game did not quit by itself after it; the
  runner closed it -- watch the quit in the next runs.) The guard stays as a net.
- **visitcamps alone, run 20261106_220110** (Morcon, live settings; clean: no crash file, no tick failure): 2 checks fail.
  (1) "came back to his men while all was seen": the stay ended with the column 150 m out (inside the new 450 m reach), Morcon
  pending for 30 s, never sent out -- DepartureSpot's DepartureOpen probed one spot 30 m straight in towards the middle,
  which at Sargot finds no walk to the gate or no navmesh. Now: distances 30/20/40/12/55 m x bearings 0/+-20/+-40/+-65 deg,
  the first on the navmesh with a walk to the gate and out of sight; a refusal is logged once with its reason. Rerun queued.
  (2) the camp costs 5.5 ms (28.1 -> 33.6; budget 3): the party grew 125 -> 157 by recruits (~0.4 ms of it); the rest is
  the camp -- 34 props, 4 fires, 147 men posed. Real cost, for the frames work (R1-R4), not a test fault.
- **visitcamps, run 20261106_220940** (a2cf9a81; Derthert; clean): **every behaviour check passes** -- in by the gate, the
  men camped outside, tents when the stay runs long, struck on leaving, and "Derthert back with his men while all was seen;
  1 out by the gate's way" (the gate's way out found at 30 m in). visitcamps_off fails as it must. The word still FAILS on
  one check: **the camp costs 5.1 ms a frame** (27.5 -> 32.6; budget 3). So the behaviour is proven, the budget is not:
  next is the camp's cost (fires' lights and particles, 34 props, ~150 posed men) -- or the user moves that check to box 3.
- **Stopped at 99 % weekly usage, 22:12** (the hard stop is 100 %; resets 2026-11-07 12:00). Next, one pair per run:
  pursuit (with the new 5 s rider trace) -> the 8 activity off-twin pairs -> the camp's frame cost.
- **State of the pursuit work**: every rule now works when nothing else intrudes (165651: engage, real speed, the
  galloping let-off, the rule's pace, the catch). What fails is test isolation in Sargot's busy country: lords,
  garrisons, other bandits, and the campaign way. The fixes above are test-only; nothing in the game changes.
