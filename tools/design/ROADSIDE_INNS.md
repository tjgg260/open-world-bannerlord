# Roadside inns and taverns (R-88): what is there, and the design

The user, 2026-11-14: "Could we have roadside inns and taverns?" Owner: things-todo-wild, with things-todo-town. Design only:
nothing below is built, and nothing has been run (the game is updating to 1.5.7; the queue is held).

## What is there today (read in code and in a real run's log; no unforced ride has been made)

- **The sites load on the shipped world.** Run 20261113_064420 (MiniHy) logs `wilderness: 718 sites (... 63 inn ... 40 relay_post ...
  15 trading_post ...)`. R-88's worry that this shares Places' empty-list bug is **no**: Places read its table during campaign
  creation, before any scene existed; `WildSites.All` first runs in the world's first poll, with `Mission.SceneName`.
- **An inn is shown within 900 m of the player** (`WildernessLife.Show`, `wilderness=1` ships): a tent, a campfire, barrels, a banner and
  a hay cart, with the owner's culture's keeper, maid, musician and two townsfolk. Relay posts get a keeper and a villager; trading
  posts a merchant.
- **The keeper talks** (`WildDialogue`): a bed for the night (the camp rest, and 10 wounded men and the heroes' wounds mended), a round
  for the men (+2 morale), news from the road (the knowledge layer's tavernkeeper answer for the owner town), and the owner town's
  mercenaries, which can be hired. Parties passing within 150 m trade news with the owner town every hour (`PassNews`).
- **Within 140 m, outdoors** (`TavernLife.SetupInn`, `alive_tavern_inns`): musicians by the door, a table, two chairs and the culture's board
  game with a host.
- **Not there:** a building to enter; food and drink for yourself (only "a round"); more than five people; dice, arm-wrestling, the bard,
  brawls and the drunk system (all of them wait for `Interiors.IsInside && LocationId == "tavern"`: `TavernExtras.InTavern`,
  `ArmWrestle.InTavern`); stabling; travellers stopping; any telling of an inn from the saddle (a rider who looks away from the smoke
  passes it); a night life.
- **Never run unforced.** THINGS_TO_DO_STATUS has "Wilderness: inns... Proof: None".

## Step 1, before any build: does a rider find and use one today? (`play:things_inn`, 1.5.7, MiniHy)

*Written 11-14 (`AutoTestThingsInn.cs`), compile-checked against 1.5.6, not run.*

Nothing forced: from a start on a road, ride the road at a canter with the camera along it; the word notes the nearest inn on or
near the way, whether it was shown, how far off (the rider's own eyes: a shot at 300 m with "thingshots"), whether a prompt came,
then down, "Talk" through the hub, the bed, a round, the news, a mercenary. Packed with a second question (the roadside finds ride).
Offline first, once the install is readable: how far each of the 63 inns lies from a road (the road graph and the sites file).

## Step 2, the design

**Yard first (recommended).** Everything in the open air at the site, in the world's own scene: no portal, no new interior.
- **Found:** a rider is told of an inn 250 m ahead, on his look, as Places does for shrines (`alive_places_saddle`'s code, pointed at
  the wilderness sites) and it is pencilled on the map. Switch `alive_inn_told`.
- **The yard** (`alive_inn_yard`): a roofed lean-to from native props, long tables and benches with real sitting points (as
  `SetupInn`'s table and chairs), a hitching rail with hay (stabling: his horse's blown state mends while he rests), a lamp and a fire
  lit at night, the keeper and maid, 3 to 6 patrons in the owner's culture, and **travellers**: a caravan or lord's party that passes
  within 150 m by day stops in the yard (its leader at a table); at night one or two sleep over.
- **Tavern things reused, not rewritten:** the round, dice, the bard, arm-wrestling at the board-game table, the brawl and the drunk
  system, from `TavernExtras`, `ArmWrestle` and `TavernBrawl`. The seam exists (town lane, 11-14, on claude/things-todo-town-aee142, not main): those
  files already key on `TavernLife.PlayerAtTavern` and `TavernLife.TavernTown` (the `alive_tavern_yard` work), true in a pocket room or at the drinkers'
  table before a shut door, but not at an inn set out by `SetupInn`. The town lane will, once R-88 goes and behind `alive_tavern_inn_extras`: make
  `PlayerAtTavern` true in an inn's yard, `TavernTown` the inn's town, the two tagged chairs the contest seats, and add `TavernLife.AdoptInnPatrons`.
  What the yard must provide: the keeper as Tavernkeeper and the maid with `Occupation.TavernWench` (the round finds her by it); patrons that pass
  `IsPatron` (dice, drink and rumour are talk only); for arm-wrestling the two tagged chairs facing across a table, a patron to sit opposite and
  about 3 m clear; for the brawl about 6 m of open floor (the patron's friends gather); for the bard a musician the use key can speak to (`SetupInn`'s are
  ours and qualify) and a deed with verses. **Their yard paths are built but unrun: treat the yard as unproven.** R-88 builds on their branch, or on main once it merges.
- **A meal and a bed:** the bed is there. A meal ("A hot meal, 6 denars") is new and needs a decision: vanilla food only matters to the
  party's stores. Proposed: eating at the inn leaves the party's food as it is and gives +1 morale and the player a day's rest
  bonus from `survival`. Switch `alive_inn_meal`.
- **Rumours:** the keeper's news, as now; a patron who has drunk with you lets one slip (the town tavern's rule, owner-town rumours).

**Rooms inside, not a pocket (rewritten for the valley, 25 Nov): see "Rooms inside the valley's inns" at the end.** The 11-14 idea (the door enters the owner
town's tavern pocket) is dropped: a town's tavern scene is 184-446 m2 of floor, bigger than any inn here (a tardis), and its cast is the town's.

## Switches, proof, cost

`alive_inn_told`, `alive_inn_yard`, `alive_inn_meal`, all default 0. Proof for each: an on/off pair in the unforced ride. Cost: the yard
is built only within 900 m of the player (as the inn's people now), at most one or two at a time; no per-tick work beyond the poll
every 2 s that is already there.

## Built so far (11-14, offline; compile-checked against 1.5.6; nothing run)

- `alive_inn_told` (`Wilderness/InnTelling.cs`): a rider is told of an inn, relay post or trading post up to 250 m ahead, on his look, with a clear line (Places' sight rule). Not yet: the site pencilled on the map (it has no wilderness layer).
- `alive_inn_yard` (`WildernessLife.Yard` / `NightYard`): two tables with chairs, two hitching rails, a trough and a sack, torches and a fire at the door while it is dark, and three more patrons (slots 5 to 7). Native prop names the code already uses elsewhere; sitting and the maid's route are not built (travellers stopping: `alive_inn_travellers`, below).
- `alive_inn_travellers` (`Wilderness/InnTravellers.cs`, 11-14 late, default 0): a caravan or lord's host that passes within 150 m of an inn stops in its yard: by day one in four for an hour, from 18:00 to 05:00 one in two sleeps over until 06:00; at most 3 at an inn (2 sleeping), 6 in the world; not hostile to the inn's owner, not in an army or siege, not the player's, not a party another system holds, at most 60 men. The campaign's hourly tick makes the stays (SetMoveGoToPoint to the inn, held with decisions off), and every stay is ended before a save (DoNotMakeNewDecisions is saved). Not built: the leader at a table, the men at the fire, the horses at the rail; no proof word (an unforced stop needs a caravan to pass at the right hour, which the test cannot ask for).
- **Rules without the game:** `Logic/InnRules.cs` holds the meal's price and gain, the telling's geometry and words and the travellers' decision and stable roll (FNV over the party id and the hour, no random numbers); `InnTelling`, `WildDialogue` and `InnTravellers` call it. `tools/tests/CalradiaWorldEngine.Tests/InnRulesTests.cs` (xUnit) holds them: 75 degrees of the look, 40 m + the radius, a side named past a 0.35 turn, paces to 10, the meal at 4 + men/3, who stops and when, the stay's hours, the roll's evenness. Written 11-14, not yet run (waits for a no-game slot).
- `alive_inn_meal` (`WildDialogue`, `SurvivalBehavior.Eat`): "A hot meal for us all" at the keeper: `4 + men / 3` denars, +1 morale, 30 points of march fatigue off (about two and a half hours of a camp's rest) and the men drink their fill. The user's "the day's rest bonus" is read as that fatigue relief; the number is open to tuning.
- Test words: `play:things_inn` (today, nothing pinned), `things_inn_on` (the three switches on, with the extra checks), `things_inn_on_off` (held off, must fail at the telling, the cast and the meal).
- The town lane's seam is merged in (their c20f404a, `alive_tavern_inn_extras`, default 0): once the game has set the inn out (`TavernLife.InnOpen` and its centre is this site), `WildernessLife.AdoptPatrons` hands slots 3 and up (the townsfolk and the yard's patrons; not the keeper, maid or musician) to `TavernLife.AdoptInnPatrons`. The seam makes `PlayerAtTavern` true within the inn's radius + 30 m, `TavernTown` the inn's town, and the two tagged chairs the arm-wrestling seats. Their word `things_innseam` checks the seam alone; `things_inn_on` (with `alive_tavern_inn_extras` pinned on) checks a yard patron passes `IsPatron`. Their yard paths are unrun.

## Decided (the user, 2026-11-14: "A) yes b) yes")

1. The open-air yard first; a pocket or indoor room for flagship inns later (it needs a catalogued door per inn in the world data).
2. The hot meal: +1 morale and the day's rest bonus (`alive_inn_meal`).
3. The town lane's seam: agreed (`TavernLife.PlayerAtTavern` / `TavernTown`, their `alive_tavern_inn_extras`); this branch builds on theirs or on main once it merges.

Built after the release fixes, behind the three switches, default 0; the first proof is the unforced ride (`play:things_inn`) on 1.5.7.

Not checked: how far the inns lie from roads (the sites file is in the game folder, held for the update); how the shown tent and props
look from 300 m; whether the maid and patrons can use native sitting points in the open; whether a rider can talk from the saddle.

## First run (the O1 omnibus, run 20261115_092233, integration 10487d01, MiniHy): things_inn_on 4 FAIL, read and fixed (2026-11-15)
What passed: the 63 inns and 1,419 road lines load; an inn stands within 150 m of a road; the caravanserai wild_inn_1ac4b8d3 (40 m off road 1063, owner Husn Fulq) is
shown from 793 m; a rider is told of it at 249 m ("An inn ahead, some 250 paces away: smoke over its roof..."); the keeper and four others stand there; the use key offers
Talk; the keeper gave the news; the meal was bought (14 denars, fatigue 49 -> 19, morale +1); no step was forced.
What failed, and why (both in the word, not the feature as far as the log shows):
1. **The yard's cast (5 people, not 8) and "a yard patron is a patron: False".** The word turns alive_inn_yard on in-process, but WildernessLife builds a site only when it first
   shows it; an inn left shown by an earlier word of the same load was built without its yard (5 people, no patrons in slots 5 to 7). Fix: the word takes the inn down
   (`WildernessLife.Refresh`, a test hook) before the ride, so the next poll shows it with the switches as they are. If the yard still fails after that, it is the feature.
2. **"A round for the men: 0 rounds" and "a bed: the rest ran (0)".** The ride's second leg stopped at "22 m from the inn", but the road passes 40 m from it, so the leg
   ran to the end of its line, 300 m past the inn; the hub offers "Talk" at any distance (offered at 288 m), the word never walked up, and the conversation's own distance
   guard ended the talk ("its partner is 288 m from the player") after the first two answers. Fix: the leg stops at the road's closest approach (+10 m) and the word always walks up to the keeper.
Rerun: things_inn_on rides the next combined load.

## Second run (O4, run 20261116_035035): things_inn_on 1 FAIL left, read and staged (2026-11-16)
The yard's cast (8 people), the patron handed to the tavern things, the walk up to the keeper, the news, the round (952 -> 937 denars, +2 morale) and the hot meal (+1) all passed.
Only "a bed for the night: the rest ran (0)" failed: `rest: refused -- Sea Raiders is too close to make camp.` (CampRest.Threat, 300 m from the inn), and the Sea Raiders then caught the player (a
map conversation that stayed open and refused every rest of the next word). The bed refusing near an enemy is the rule, not a fault. The word now stages calm (`Calm`: hostile
parties leave the player alone for its length, MobileParty.IgnoreByOtherPartiesTill, put back when it ends; a talk or menu from before is closed). Rerun: the next combined load.

## Release run B (20261116_232114, the 0.1.2 candidate): one check failed, in the word (2026-11-16)
`things_inn_on`: "the inn is shown to a rider before he is within 500 m: first shown at 209 m". The word's inn (the mansio wild_inn_de929a96) has 218 m of road behind it, so the ride
started 209 m from the inn and the check could not pass. The telling (128 m), the yard (8 people), the patron, the keeper, the round, the bed and the meal passed. The word now takes an inn with at least a kilometre of road
before it (any inn within 150 m of a road if none has that) and asserts the 500 m check only when the ride starts 650 m or more out.

## Rooms inside the valley's inns (relay, 25 Nov; phase 1 built offline, not compiled or run)

**Built (25 Nov, `claude/r-88-inn-rooms`, switch `inn_rooms` 0):** the room table `ModuleData/cwe_inn_rooms.tsv` (the coaching inn and the alehouse, with an
`only` row: of the alehouses only lp_alehouse_4); `Logic/InnRoomRules.cs` with 11 xUnit tests that also run gates 1-5 over the shipped table (both rooms
pass); the linings `tools/assets/rooms/inn_room_lining.py` -> `RuntimeAssets/cwe_room_*.json` (its own test,
with a gate 7: nothing of the house's own model stands inside the room's space);
`Wilderness/InnRooms.cs` (the navmesh written into the shipped placeholder `NavMeshPrefabs/cwe_inn_rooms.bin` and imported in AfterStart; the room set out
within 150 m, 8 pieces a frame; the door's two focus points are native `sp_npc_wait_wall` points, as the notice boards'; the muffled tavern sound at the
door; the inn's people by slot: keeper, maid and musician always, the others after dark, chairs first; each prop's real box logged against the walls; a
game loaded inside counts as inside); `InnDoorHandler`; TavernLife.SetupInn waits for the room and sets its music, board and contest chairs inside; the
word `play:things_innroom`. **The furniture is measured:** the mesh dump run 20261125_091900 (MiniHy, 12 meshes) gives each prefab's real bounds, now `size`
rows in the table. The estimates were badly out. `bd_table_b` is a 4 m table and `bd_table_a` a 7 m banquet table (estimated 2 m and 1.4 m), the
cupboard is 2.87 m tall and the hut door 3.05 m, the barrels 0.9 m across, and the wall torch hangs 0.48 m off its mount on its local -y. So the rooms are re-laid:
- the coaching inn: one long table and a small one, no cupboard, the shelf on the back wall;
- the alehouse: a small table with four stools, and the door scaled 0.74 (2.29 m);
- the board game: on the small bd_table_e;
- the brawl circle: 4.5 m across.
The gates pass on the measured sizes: 190 and 85 navmesh cells, one island each. The claim builds of that run and the two before it caught 7 compile errors before
any game started; a471010d compiled.

**What gate 7 changed (25 Nov, the house's own model surveyed: `tools/design/inn_rooms/survey.py`).** The coaching inn's model is not a shell: its
ground floor is already a closed room. Stone walls 0.6 m thick have inner faces at x ±7.40 and y 0.60 / 8.40. A stone slab's top is at 0.30, the plaster
underside of the upper storey is at 3.40, and the door and four windows are closed by timber panels. Its collision also has a chimney column (x 3.55-4.85,
y 5.05-6.15) that nothing draws. So its room is that ground floor, 14.8 x 7.8 m (115 m2), not an open hall. The lining there is collision only (walls and
ceiling, so the camera stays inside) plus a stone breast round the chimney. The floor stands at 0.35 or more over the base (`floor_min`, over the slab). The
headroom is 3.40 less the floor:
- lp_inn_3: 2.74 m
- lp_inn_6 (Wayhyll): 2.51 m
- lp_inn_9: 2.47 m
- **lp_inn_4: 1.67 m. It stays shut**, named in the log, until its ground is lowered (a builder pad: the cut list).

The alehouse's model has a plinth whose top is at 0.50, so its floor is at 0.55 or more, with the loft boards at 3.15 and beams under 3.0. The old 4.6 m
tie-beam hall would have been hidden above the 3.40 plaster. A floor on the old 0.05 rule would have shown the slab and plinth through it.

**Player moment.** I ride up to the inn by Wayhyll at dusk. Through the shut door I hear voices and a fiddle. I push it open (the door's
sound, a short fade) and I'm in a low, smoky hall the size of the house I saw outside: a fire, the keeper at his barrels, a maid between the
tables, four or five drinkers, a board game. I can drink, dice, arm-wrestle, hear the bard, start a fight, ask for a bed.
**Pillar:** people with routines. **Milestone:** the valley's first hour, item 2 (VALLEY_RPG_PLAN.md). **Scope:** the valley's 11 inns and
lp_alehouse_4. Farmhouses stay shut.

**What the buildings are [M].** No inn here is a native piece. wild_build places our own runtime assets (`custom_assets_<world>.tsv`, built
from `RuntimeAssets/*.json` by CustomAssets.cs). So we know every wall, door anchor and collision box exactly. Each house's collision is
one closed box. Its walls and roof are drawn from outside only: from inside you would see through them (`tools/design/inn_rooms/inner_faces.py`).
House sizes come from the asset JSON. Ground rise is the ground's rise inside the house over the model's base, estimated from
rm89vc6_heights.npz on a 12.7 m grid (`tools/design/inn_rooms/relief.py`, output relief_rm89vc6.txt):

| model | inns (rm89vc6) | house | floor inside | ground rise inside, max | design |
|---|---|---|---|---|---|
| `cwe_inn_vlandia` (coaching inn) | lp_inn_6 (Wayhyll, village_V1_1), lp_inn_3, _4, _9 | 16 x 9 m, 2 storeys to 6.4 m | 129 m2 | 0.6-1.7 m (lp_inn_4: 1.68) | open hall to tie-beams at 4.6 m |
| `cwe_inn_battania` (hall-inn) | lp_inn_0, _1, _2, _7, _8 | 22 x 8 m, eaves 3.0 m, roof to 5 m | 158 m2 | 0.8-1.0 m | open hall to the roof |
| `cwe_inn_empire` (mansio range) | lp_inn_5, _10 | 20 x 7 m, 2 storeys to 6 m | 124 m2 | 0.45-0.84 m | taproom, ceiling 3.2 m |
| `cwe_alehouse_vlandia` | lp_alehouse_4 (castle_village_V1_1) | 8.2 x 6.2 m, eaves 3.2 m | 43 m2 | 0.39 m | one room, a loft above |

Rough floor area for the town tavern's full cast (INTERIORS_IN_BUILDINGS.md: keeper, maid, musician, the board-game table, about four
drinkers): about 112 m2. Every inn holds it. The alehouse holds the alewife, a board game and three drinkers, but no brawl: its fight moves
out to its yard. No native tavern scene fits any of them as it is (the smallest is 184 m2), and scaling one down makes the furniture
toy-sized. So each room is **laid out new from native pieces, in place inside its own shell**: no pocket and no tardis. The inn's people are
the same people you saw outside, inside the walls you saw.

**How a room is made (all at run time; no world build).** One room design per model, held in a table (`inn_rooms.tsv`, made and checked
offline). The design is in the house's own frame, so one design serves every inn of that model. When the player comes within 150 m of an
inn whose model has a design, `InnRooms` (switch `inn_rooms`, 0) sets the room out inside the CustomAssets entity, a few pieces a frame:
- **the lining:** a runtime asset per design (`cwe_room_<model>`): inner walls, ceiling or roof underside and a plank floor, facing inward,
  in the tavern interiors' own native materials, with collision facing inward (the camera and missiles stay inside). It is made by a Python
  generator in the same JSON form CustomAssets already reads. The house's own mesh and look are not touched.
- **the floor's height** per inn = the highest ground inside the house + 5 cm (GetTerrainHeight on a 0.5 m grid, once). Nothing of the
  ground shows through it. The step at the door is hidden by the door's fade. An inn whose clear height under the beams is less than
  2.3 m stays shut and is named in the log.
- **the furniture:** native props (the tavern interiors' bar counter, tables, benches, barrels, hearth, candles, `bd_table_a`, `bd_chair_c`,
  `sp_npc_musicians_a`), each at its design spot.
- **the door:** the asset's own `passage_taproom` anchor. A native `_barrier_passage_tavern` prefab is set on it: the native focus system
  gives the "Enter" prompt, and its own ambient emitter plays the muffled tavern from 3 to 20 m outside, so the inn is not silent. The use
  is the step through (InBuildings.Step: door sound and fade), to the room's inside door spot, facing in. "Leave" is the reverse, to
  1.2 m outside the anchor, found on the world navmesh at four heights.

**Doors without a catalogue.** InteriorLoader's OutsideDoor needs a location row in the world's interiors tables, and those tables have no
run-time registration. The inns don't use them. An inn's door is the anchor of its own asset, placed where `custom_assets_<world>.tsv`
puts it (CustomAssets' entity frame, so the auto height matches). Its id and owner come from `wilderness_sites_<world>.tsv`, which every
valley build already writes. Nothing new is needed in the world data.

**Navmesh** (the npc-audit's risk: run 20261113_055115 had no navmesh in a building's room). The world's navmesh is cut round each house
(wild_build Obstacle), so a room has none of its own. Each design's floor (the room minus the furniture) is written offline as one group of
a shipped prefab, `NavMeshPrefabs/cwe_inn_rooms.bin` (the NMG9 layout of tools/navmesh/nmg.py; ids never take residue 1). Each group's
faces lie 1,000 m or more below the world. The prefab is imported **once at the mission's start** (about 1 s, a load), attached
unconnected, and parked at the identity. The room shown moves its design's group under itself (SetGlobalFrame +
UpdateAttachedNavigationMeshFaces, ~0.3 ms), as InteriorLoader does for pockets. Only one inn of a model is near the player at a time
(they lie a kilometre or more apart). The proof is a log line per room: every cast spot and the inside door spot on that group's faces.

**Cast and games** (the yard's machinery moved indoors). WildernessLife's keeper, maid, musician and patrons stand at the room's spots,
not in the yard. TavernLife.SetupInn sets its musicians, table, two tagged chairs and board game inside. `PlayerAtTavern` is true inside
the room, and `TavernTown` is the inn's owner. So these come with it, already built: the round, dice, rumours naming valley places, the
bard (musician, a deed with verses), arm-wrestling (the two tagged chairs with 3 m clear), the brawl (needs 6 m of open floor: the halls
have it, the alehouse sends it to the yard), the drunk system, and the keeper's bed, meal, news and mercenaries. The light inside is
InteriorLighting with the culture's own tavern atmosphere while the player is in, as in Sargot's room.

**Offline gates (before any game run).** `inn_rooms_check.py`, with xUnit tests for the rule logic in `Logic/InnRoomRules.cs`:
1. **The room is inside the walls:** every lining vertex, and every prop's mesh box (meshdump), lies inside the house's inner box (walls
   less 5 cm) and under its ceiling.
2. **Nothing pokes outside:** no prop box crosses an exterior wall or the roof, so the exterior is unchanged.
3. **The door is on the outward face:** the inside spot is 0.6 m or more in from the wall on the anchor's axis; the outside spot is
   1.2 m out, clear of every other collision piece of the asset (courtyard walls, stable).
4. **Every cast spot is clear:** on the design's navmesh, at least 0.45 m from furniture and walls; chairs sit at their own sitting
   points; arm-wrestling has 3 m clear; the brawl floor has a free circle 5 m across.
5. **The navmesh is sound:** it is one island, flat, its area equals the floor less the furniture, and it reads back the same through the
   nmg reader.
6. **Clear height:** the per-inn rule (2.3 m) is tested on the estimated ground. The game's own heights decide, and the log names any
   inn that fails.

**Cost.** Phase 1, the Vlandian coaching-inn design (lp_inn_3, 4, 6, 9) and the alehouse (lp_alehouse_4): about 1.5 days, target the
**26 Nov 12:00 cut-off**. Phase 2, the hall-inn and mansio designs (7 inns): about 1 day. Phase 3, cut for now: the upstairs bed (a
gallery and stair; the bed stays the keeper's talk), and the routine of a day yard and night room with people walking in by the door.
**World builds: none.** **Runs:** one per phase, inside the daily valley run (word `play:things_innroom`: ride up, enter, the cast at
their spots, a drink, dice, arm-wrestle, leave; four stills: door, hall, bar, from the hearth). **Frames:** the room is set out only
within 150 m, at most 8 pieces a frame. The navmesh import is load time. **Memory:** about 40 native props a room, the same pieces as
Sargot's tavern: estimated under 10 MB.

**Risks, and the check that retires each.**
- (a) A `_barrier_passage_tavern` made at run time may not give a focus prompt without a Location (Sargot's are scene entities). The
  run's first step logs it. Fallback: a door handler the use key reaches by distance and facing.
- (b) Sky light inside a building in the open world. InteriorLighting's switch plus the hearth and candles; the stills by eye (light-4).
- (c) The real ground under lp_inn_4 (1.7 m of rise): it may stay shut. The log says.
- (d) A save inside: on load the player is put at the door outside.
- (e) People on an island of navmesh. Their behaviours must stay in the room; the maid's walk is checked in the run.
