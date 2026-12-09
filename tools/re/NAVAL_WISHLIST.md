# Naval wishlist: portage and embarking anywhere (research, 2026-10-15)

Static research only: decompiled 1.5.5 + War Sails, game data, history sources. No game runs.
- File:line evidence for the campaign side is in `tools/re/naval/WISHLIST_CAMPAIGN_NOTES.md`, which builds on
  `NAVAL_CAMPAIGN_RESEARCH.md`.
- The world side builds on `NAVAL_OPEN_WORLD.md`: ships in our mission, the spawn freeze, and the Phase 3 specs B-D.

## Verdicts

| feature | verdict | effort | depends on |
|---|---|---|---|
| **Portage** (light ships hauled overland) | **Feasible.** No native support (a landed fleet stays parked at the coast), but it fits cleanly: our own campaign state + `AddModel` wrappers (speed, embark time) + a visual ship in the world. | ~3.5 days | Phase 3 B-C (visual ships, boarding, pool); W1 roads for portage tracks (optional); W0 rivers for river-to-river portage |
| **Embark anywhere on water** | **Feasible, small on the campaign side.** In our world the native shore test can be called directly and the party embarked with public API; no Harmony needed. Sea coasts work now; rivers after W0. | ~2.5 days | Phase 3 C (launch, boarding, landing); W0 rivers for river embarking |

Correction to `NAVAL_CAMPAIGN_RESEARCH.md`: the "Shallow Draft" speed term is not a penalty for deep-draft hulls. Only
hulls with `CanNavigateShallowWater` get it: +6.6 % of their speed on CoastalSea, River and UnderBridge faces, -6.6 %
elsewhere. Nothing blocks or slows a deep-draft ship on a river.

---

## 1. Portage: carrying ships over land

### 1.1 History (brief)
- **Where.** The "route from the Varangians to the Greeks" crossed from the Baltic to the Black Sea by rivers and
  overland drags (*volok*):
  - Lake Ilmen, up the Lovat, portage to the Western Dvina;
  - up the Kasplya, portage to a Dnieper tributary near Katyn;
  - down the Dnieper, where seven rapids (a 50 m drop over about 66 km) had to be bypassed on land, under threat of
    Pecheneg ambush.

  The *Primary Chronicle* names "a portage" between the upper Dnieper and the Lovat
  ([Wikipedia: Route from the Varangians to the Greeks](https://en.wikipedia.org/wiki/Route_from_the_Varangians_to_the_Greeks)).
- **Boats.** On the Dnieper the Rus did not haul seagoing longships.
  - Constantine VII (*De Administrando Imperio*, c. 950, ch. 9) describes *monoxyla*: dugout-based boats of 30-40
    people, bought each spring at Kiev, refitted with oars and tackle, and given masts, sails and rudders only at the
    river mouth ([Wikipedia](https://en.wikipedia.org/wiki/Route_from_the_Varangians_to_the_Greeks);
    [Encyclopedia.com: Route to Greeks](https://www.encyclopedia.com/history/encyclopedias-almanacs-transcripts-and-maps/route-greeks)).
  - At the worst rapid the boats were partly dragged and partly carried on the crews' shoulders, while cargo and
    captives went overland, about six miles in Jenkins' translation of ch. 9. Check the edition before quoting.
- **How, per experimental archaeology.**
  - **Log rollers are a myth**, from the novel *Röde Orm*. Replica crews found rolling "not possible", even with
    1-2 t boats ([History News Network](https://historynewsnetwork.org/article/181094)).
  - **What works:**
    - dragging over a greased track of wooden runners;
    - log-lined ("corduroy") paths;
    - carrying light boats.
  - **Figures:**
    - *Helge Ask*, a 2 t small warship, was dragged over the ~300 m Helgenæs isthmus in 15-16 min by 27 men, or 12 min
      with 4 ponies and 18 men: about 0.3-0.4 m/s, or 1.2-1.5 km/h. Rowing around the peninsula took about 9 h
      ([Viking Ship Museum: Ships over land](https://www.vikingeskibsmuseet.dk/en/professions/education/the-longships/ships-over-land)).
    - *Talja*, a replica of the 9.5 m, ~0.5 t Viks boat: about 0.8 km of winding path in an hour, by 2 adults and 7
      teenagers; 0.76 m/s on a straight log road.
    - *Fornkåre* went Mälaren → Novgorod, then about 400 km of Russian rivers and portages.
    - Radially split planking made those boats about half the weight of sawn-plank ones. Boats shorter than the Viks
      boat failed. Gokstad-size ships (about 16-18 t) were never shown to be portable
      ([History News Network](https://historynewsnetwork.org/article/181094)).
  - **Portage lengths:** from a few hundred metres (isthmuses; Danish "drag" place names) to several km (watersheds,
    rapid bypasses).

**Takeaway.** Real long portages were for boats of a few hundred kg to about 2 t, at a walking pace or slower (about
1 km/h with a full crew). Every War Sails hull weighs 18 t or more (1.2). So in-game portage is a gameplay
abstraction:
- only the lightest classes;
- slow;
- crew-hungry;
- best over short necks of land.

### 1.2 War Sails data: which ships qualify
Hulls have no campaign weight. The physical mass is `mission_ships.xml` `mass` (kg), reached through
`ShipHull.MissionShipObjectId`. The full 49-hull table is in the notes file; the non-story candidates:

| hull | class | mass t | shallow | crew total/deck/skeletal | oars |
|---|---|---:|---|---|---:|
| northern_light_ship (light longship) | light | 18 | yes | 32/32/8 | 14 |
| western_light_ship (galley) | light | 20 | yes | 32/32/8 | 14 |
| central_light_ship (Mediterranean light) | light | 20 | yes | 30/30/8 | 14 |
| battanian_light_ship (catship) | light | 24 | yes | 36/36/10 | 14 |
| northern_trade_ship (knarr) | light | 40 | yes | 18/18/6 | 12 |
| eastern_trade_ship (dhow) | light | 40 | yes | 16/16/6 | 12 |
| fishing_ship / southern_fishing_ship | light | 60 | yes | 35/35/10, 12/12/6 | 12 |
| northern_medium_ship (longship) | medium | 30 | yes | 54/54/22 | 16 |
| nord_medium_ship (drakkar) | heavy | 36 | yes | 106/106/32 | 28 |
| sturgia_heavy_ship (heavy longship) | heavy | 60 | yes | 96/70/36 | 18 |
| all medium/heavy cogs, liburnae, dromons, roundships, xebec | medium/heavy | 50-220 | no | - | - |

**Proposed gate:**
- `Type == Light && CanNavigateShallowWater && !storyline`, which gives the first 7 rows. Every storyline hull is
  flagged shallow, heavy ones included, so they must be excluded by id.
- The plain longship (`northern_medium_ship`, 30 t) as an option for short drags only: under ~1 km, at half the speed
  of a light hull.

**Hauling crew** is `max(SkeletalCrewCapacity, ceil(mass_t x 3))` men:
- 54 for the 18 t light longship, 120 for a 40 t knarr;
- about a quarter of *Helge Ask*'s 13 men a tonne, abstracting prepared tracks and teams in shifts;
- each pack animal or horse in the party counts as 4 men.

All of these are switches in `battle_settings.txt`.

### 1.3 Campaign side
**Native behaviour** (notes A.1):
- A party that owns ships keeps `HasNavalNavigationCapability` on land (its `NavigationCapability` is `All`).
- On landing, the fleet is parked at the sea-side landing point (`Anchor.Position = Position`, `MobileParty.cs:1761`)
  and **stays there**. `AnchorPoint` is pure data, and nothing moves it.
- `CallFleet` only takes a **settlement**, and travel is a timestamp (3-48 h) rather than a moving fleet.
- Ships do nothing for a land party: land speed ignores them, and holds count only at sea, so cargo can become
  "Overburdened" on landing.
- AI parties already get an abstract "the fleet comes round": embarking at any shore takes 0 h within 10 units of the
  anchor, `pow(d,0.95)/35` h (3-48) farther, and 48 h with no anchor.

**Design** (notes A.2): keep native saves and AI untouched.
1. **Hauled state in our own `CampaignBehaviorBase`.** It saves the set of hauled `Ship`s.
   - Start hauling at the anchor, or at a shore when disembarking: `Anchor.ResetPosition()`, then mark the eligible
     ships hauled. They stay in `Party.Ships`, so the party stays naval-capable.
   - Never park the anchor on land: `AnchorPoint.CheckPositionsForMapChangeAndUpdateIfNeeded` snaps it to the nearest
     naval face on load.
2. **Partial portage.** The game has one anchor per party, so ships that are not hauled need another owner: stash them
   in a port (`ChangeShipOwnerAction.ApplyByStashingShipIntoSettlement`) or give them to a hidden fleet party. Version 1
   could simply require all ships to be hauling-eligible.
3. **Re-launch** at a coast or (after W0) a river with the embark-anywhere path (2.3).
   - A wrapped `PartyTransitionModel` (added with `CampaignGameStarter.AddModel`, chaining `BaseModel`; no Harmony)
     gives hauled parties a short launch time, e.g. 1 h. Without it, an anchor-less embark costs 48 h.
4. **Speed.** A wrapped `PartySpeedModel` adds the factor `-x "Hauling ships"` on land while hauling, scaled by mass
   against the hauling crew (as the herd and cargo factors are), then calls `MobileParty.UpdateVersionNo()`.
   - Target about 1-2 km/h campaign-equivalent: 25-40 % of normal foot speed.
   - **Our player walks physically**, so the mission must slow them too: cap the hero and escort walk speed while
     hauling (`Agent.SetMaximumSpeedLimit`).
5. **Holds and cargo.** Optionally wrap `InventoryCapacityModel` to keep the hold capacity while hauling (the cargo
   rides in the hulls). Native rule otherwise.
6. Harmony fallbacks, only if the wrappers aren't enough:
   - a postfix on `FinishNavigationTransitionInternal`, so a landing with hauled ships doesn't re-anchor;
   - a prefix on `AnchorPoint.CheckPositionsForMapChangeAndUpdateIfNeeded`.

### 1.4 World side: a visible hauled ship
- **Visual.**
  - `VisualShipFactory.CreateVisualShip(prefab, scene, slots, seed, hpRatio, sails, createPhysics: false)`: the
    mesh-only ship that the port screen and the planned moored ships (Phase 3 B) use. No `MissionShip`, no navmesh,
    no physics.
  - Each frame it is set on the ground under the hauling position, pitched and rolled to the terrain (heights at bow
    and stern) and raised by its keel depth.
  - Mast and sails lowered: hide the prefab's sail and mast child entities. Check the tags in the prefab; `ShipVisual`
    drives the sail visuals.
  - Optional runners or logs under the keel, re-laid ahead every ~10 m from world props (`log_pine_*`). A greased
    runner track is the historical method; rollers are not.
- **Crew.** 8-16 agents from the roster walk along both sides on slots fixed to the hull frame (the `EscortColumn`
  slot pattern). The full hauling crew is implied: agent budget.
- **Cost.**
  - One visual ship: tens of MB of meshes, already loaded for a hull seen before.
  - 8-16 agents: about 0.2 ms.
  - No physics or navmesh: none of the 0.7-2 s live-ship setup.
- **At the water.** The visual is swapped for a live ship (Phase 3 C, with the navmesh pool and fixes) or becomes the
  parked fleet as a moored visual (Phase 3 B).

### 1.5 Gameplay
- **Vulnerability.**
  - A hauling party is slow, so AI bandits and enemies catch it naturally (campaign speed model).
  - In an encounter while hauling, the land battle spawns around the beached hull: the men start dispersed along the
    ship and need a few seconds to form up (no shield wall), and the hull is an obstacle that can be set on fire.
  - Native land battles ignore ships, so damage to hauled ships (`Ship.OnShipDamaged` on a lost fight, or burning) is
    a rule we add.
- **Routes.**
  - Precompute "portage links" from the campaign navmesh offline: pairs of points on different naval components, or
    distant points of one component, joined by a walkable land path of at most ~2 map units (100 m-4 km in our world).
  - Candidates: river-to-sea necks, river bends, and the one land-locked river system (map x 825-939, y 141-435),
    which is only reachable by portage. A nice native-data story.
  - Shown as map and world markers (a cleared drag track with log runners).
  - With roads (W1), a "drag way" road tier halves the hauling penalty.
- **AI.** AI parties never haul in version 1. Their landed fleets stay at the coast, which is natively consistent.

### 1.6 Risks
- One anchor per party: partial portage needs a second ship owner.
- Storyline, raft and ferry code caches and restores the anchor and assumes ships are either parked or at sea. Keep
  hauling off during the War Sails storyline quests.
- Land map events ignore ships: loot and burning of hauled ships are our rules.
- The physical walk speed must be slowed mission-side: the campaign speed alone only affects AI and time.
- Realism: even the lightest game hull is about 9x *Helge Ask*'s weight. Present it as short-neck hauling, not
  Dnieper-length carries.

**Effort:**
- campaign state and model wrappers: 1 day;
- visual hauled ship and crew: 1 day;
- launch and land hand-over: 0.5 day;
- portage links and markers: 1 day, better after W1.

---

## 2. Embark anywhere on water

### 2.1 Campaign: where War Sails decides
Three things independently stop the player embarking from land (notes B.1):
1. `MobileParty.CheckTransitionParallel` (`MobileParty.cs:3003`) returns early for the main party on land. AI parties
   take this path and transition at any coast edge their move crosses.
2. `NavalPartyNavigationModel.CanPlayerNavigateToPosition` (lines 175 and 192) refuses naval targets while on land and
   forces land travel, so `MapState.ProcessTravel` never issues a sea move.
3. The automatic transition needs a move target beyond the edge, which a land-only path never has.

The only native ways on board are the port menu "Set sail" and walking back to the parked fleet (`AnchorPoint`
interaction).

### 2.2 Shore suitability and rivers
- **Shores are face types only** (notes B.2).
  - An edge is valid when the last point of the current navmesh layer toward the water has a point ±0.5 map units
    across it on the other layer.
  - There is no slope, depth or shore type. Beach and Cliff faces don't exist on the War Sails map, and a coast backed
    by Mountain faces can never be used (an implicit cliff rule).
  - Physical checks in our world must be ours: the slope at the shore point, and water depth at the hull's draft a
    few metres out.
- **Rivers are navigable in the campaign** (notes B.3).
  - River (11) and UnderBridge (25) faces are naval-valid; NonNavigableRiver is valid for neither.
  - 657 of 973 river faces connect to the sea, reaching up to ~450 map units inland. 863 river faces border walkable
    land, so almost any riverbank is a valid native edge.
  - 41 of 117 ports are river ports, so AI fleets already sail up rivers.
  - Naval raids hit river villages, and there are 16 river or under-bridge naval battle scenes (`river_bt_*`).
  - Deep-draft hulls are never blocked on rivers; shallow hulls only get +6.6 % speed there. Gating rivers by hull is
    a rule we'd add, e.g. `CanNavigateShallowWater` only.
- **Our world's rivers are dry** (ROADS_DESIGN.md 2.2: 3 % of River texels are below sea level), so river embarking
  needs **W0**. What ships need (from `mission_ships.xml` and the prefabs):
  - **Width:** deploy areas are 7.7-13 m wide (hull beam plus margin). One ship needs about 15 m of clear water;
    passing or turning needs 3x the beam, about 30-40 m.
  - **Depth:** the hulls sit about 1-1.5 m deep. Measure the draft once per hull from
    `NavalPhysics.PhysicsBoundingBoxWithoutChildren` against the waterline. Ask W0 for **at least 2 m** of water in
    navigable channels, and keep NonNavigableRiver shallow (fords).
  - **Flow:** the water renderer has `GetWaterSpeedAtPosition` (current); the campaign's `river_triangles.bin` and
    `flowmap.dds` (ROADS_DESIGN 1) give the direction. Current is optional for version 1.

### 2.3 Recommended approach (our world)
Our player isn't path-moving (we write `MainParty.Position` each frame), so `CheckTransitionParallel` never runs for
us and none of 2.1 has to be patched.
1. **Shore test.** At the player's position, toward the water:
   - `NavigationHelper.GetEmbarkDisembarkDataForTick(new CampaignVec2(p, true), dirToWater)`;
   - require a valid transition with an end face that is naval-valid and not land-valid (the test at `MobileParty.cs:3014`);
   - plus our physical checks: slope under 25°, and enough water depth for the hull 10-20 m out.
2. **Prompt.** "[F] Launch the ships" through Phase 0's `InteractionHub`, when the party has ships and the test passes.
3. **Embark.**
   - Instant: `MainParty.SetSailAtPosition(endPos)`, which resets the anchor.
   - Timed and native: set `EndPositionForNavigationTransition` and `NavigationTransitionStartTime` (private setters,
     `AccessTools`). The campaign tick finishes it, and the duration comes from `GetTransitionTimeForEmbarking`: 0 h
     when the anchor is close, `pow(d,.95)/35` h when the fleet must come round, 48 h with no anchor. Freeze our
     per-frame position writes until it ends.
   - For "boats at hand", portaged ships (1.3) get the short launch time from the wrapped transition model.
4. **World.**
   - The ship is spawned live at the nearest point with enough water, heading out (the spike's `FindSea`, limited to
     ~50 m), through the pool.
   - Troops board as in Phase 3 C: the escort fades ashore and respawns at the crew frames.
   - **Horses** are kept in the roster, as natively: at sea each mount weighs 50, each horse-equipped troop adds 50 to
     the load, and horses never spawn in naval battles or raids. In the world, riders dismount, their horses fade, and
     they come back on landing. A "horses need deck space" rule for bigger ships would be a wrapped
     `InventoryCapacityModel`. Nothing native does it.
5. **Beaching and landing.**
   - Steer to shore until the hull grounds. Physics handles it: the spike's AI ship grounded and stayed upright at a
     heel of about 17°.
   - Then step off onto the world navmesh: `DisembarkToPosition` (Phase 3 C). Crew go ashore at the nearest land
     points (the DLC's naval raids use scene-authored `jumping_N` frames; ours are computed).

### 2.4 Risks
- Our per-frame position writes must pause during a timed transition.
- The shore test is face-type only, so the slope and depth checks are ours.
- The land-locked river system (no port): `GetDistance(anchor, end, Naval)` there is an estimate through the nearest
  entrance, so an AI party could "embark" into it after up to 48 h. Unverified; harmless for the player with
  portaged ships.
- With the map screen (not our world), the native path would need Harmony on `CanPlayerNavigateToPosition` and a
  transpile inside the parallel party tick (thread safety).

**Effort:**
- shore test, prompt and embark: 0.5 day;
- launching at the shore and boarding, with horses: 1 day, mostly shared with Phase 3 C;
- beaching and landing: 1 day, shared with Phase 3 C.
- Rivers need W0. The campaign already supports them.

---

## 3. Dependencies and order
- **Phase 3 naval core first:**
  - the spawn-freeze fixes (face fix done; scan patch and pool untested);
  - moored and visual ships (B);
  - boarding and landing (C).
  Both features reuse them.
- **Embark anywhere (sea)** comes right after Phase 3 C. It is the same launch path with a shore prompt instead of a berth.
- **Portage** needs Phase 3 B's visual ships and embark-anywhere for the re-launch. W1 roads are optional (drag ways).
- **W0 rivers** unlock river embarking and river-to-river portage. Size them for ships: navigable channels at least
  2 m deep and 15 m wide, 30-40 m where ships pass; NonNavigableRiver as fords.
