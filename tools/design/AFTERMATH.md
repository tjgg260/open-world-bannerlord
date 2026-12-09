# R-143: battle aftermath and camp life

The user, 2026-11-29: "let's do it all now". Brief: `roadmap/BRIEF_R143_AFTERMATH.md` (relay notes). Pieces from Persistent
Bannerlord 1.8.0 (R-139's companion `companion/CalradiaWorldEnginePB`, the PB team's permission on record).

**Player moment:** "After the fight on the road the field is strewn with the fallen and dead horses, my men loot the bodies
into sacks, the wounded lie by the surgeon's tent, and the captured are marched off in a prison wagon."

**Pillars:** systems shown in the world (the campaign's own casualties, wounded and prisoners, seen as things and people), and
land with a story (the raided village's dead herd).

## What was already there (shipped, not R-143's)

`war_marks` (BattleSites, shipped 1): a battle site's dead posed from its died rosters, dead horses for fallen riders, weapon
heaps, crows on the ground and circling, graves two days on, grassed mounds six days on (`war_mounds`). The real corpses stay
while the player stands on the field. So the brief's "the dead stay as corpse props" and "dead horses become carcasses" are
already done, and their fade is out of sight (the graves come only when the site is out of view). R-143 does not touch them,
except under `aftermath_clear_ground`.

PB's corpse pack holds no human or horse body: only cow, sheep, hog, goose and chicken (`Corpse_and_carcass.tpac`). They are
used where they fit: a raided village's dead livestock.

## What R-143 adds (each behind its own switch, all 0)

| Switch | What the player sees | Pieces | Rules (`Gameplay/Aftermath/AftermathRules.cs`) |
|---|---|---|---|
| `aftermath_loot_sacks` | sacks of loot by the first weapon heap of a fresh battlefield, a purse among them on a big one; gone with the dead when the graves come | `pb_loot` (PB's prefab, native `bd_sack_b` mesh), `cwe_purse` (ours, the same native mesh, small) | 1 sack to 10 dead from 4 dead, at most 8; a purse from 20 dead |
| `aftermath_livestock` | the herd the raiders killed, lying by the burnt houses of a village in ruins | `cwe_carcass_cow/sheep/hog/goose/chicken` (ours, PB's meshes; `CalradiaWorldEngine/Prefabs/cwe_aftermath.xml`) | ruins only (hit points under 0.2): up to 10 at 0, at least 2; 6 in 10 the herd by village type (`cattle_farm`, `sheep_farm`, `swine_farm`), the rest hens and geese; seeded by the village |
| `camp_medic_tent` | in a held host's camp with 5 wounded or more: a surgeon's tent beyond the tent lines, door to the street, the wounded lying before it | `pb_medic_tent` (PB's prefab: native `tent_vlandia_b`, a blood decal, a washtub and a mead tub); the party's own wounded troops as posed visuals in native's `act_dungeon_prisoner_lay_cycle` / `_sleep_cycle` (`as_human_hideout_bandit`) | one wounded shown for four, at most 6, two rows of three, 3 m out of the door, 1.1 m apart |
| `party_prison_wagon` | a lord's party holding 10 prisoners or a lord brings a cage wagon behind its chained file and pack train, drawn by a mule, wheels turning | `pb_prisoner_wagon` (PB's prefab and meshes, `pb_prisonwagon.tpac`), native `mule_unmountable` | at most 4 in the world, the nearest columns first; a rigid tow bar (rear axle dragged towards the hitch, 5.742 m); pitched to the ground under its axles; wheel turn = distance / 0.871 m |
| `aftermath_clear_ground` | battle-site bodies, horses, heaps and crows never on a road or in water | the shipped war-marks pieces | the ground rules below |

Every R-143 piece also needs `pb_assets` (R-139's master gate). The sacks and carcasses also need `war_marks`; the medic tent
needs `party_camp`.

### The ground (the R-132 inspector's rules, applied at placement)

The inspector reads built world data; these pieces are placed at run time, so its rules are mirrored in
`AftermathRules.Spot`, checked on five terrain samples under the footprint (`AftermathGround.Check`):

| Inspector rule | At placement |
|---|---|
| R2 things on roads | not within 5 m + radius of a road's centre line (the camps' RoadClear) |
| W8 standing in water | the water's level not over 0.2 m above the lowest corner |
| S5 habitat | slope 12 degrees or less (the camps' MaxSlope); not in a settlement (carcasses: inside their own village is allowed) |
| S1 floating, S2 buried | corners within 0.3 m of each other; sat at the lowest + a third of the spread, so nothing floats or is buried by more than 0.2 m |

A refused piece tries a few spots within 4 m, then is left out and counted (`BattleSites.PiecesRefused`, `AftermathGround.Refused`).

### Nothing pops (memory `no-visible-pop-in-1127`)

- Sacks and the purse ride the battle site's queue (built a few a frame as the site comes within 500 m: under 4 px there) and
  go with the dead when the graves come, out of sight.
- Carcasses come and go with the village's ruins phase (VillageScars, within 700 m).
- The medic tent is one more camp prop: placed only out of view, struck out of view. The wounded are laid and lifted the same
  way.
- The wagon and its mule appear only where both spots are hidden (PartyPresence.Hidden), and go when unwanted and unseen, or
  after three minutes.

## Costs (estimated; to be measured by `play:aftermath_pb`)

- **Memory:** the two PB packs, about 19 MB (`pb_corpse_and_carcass.tpac`: 3 textures of 2048² DXT5, 5.3 MB each, and the
  meshes) + 6 MB (`pb_prisonwagon.tpac`, meshes only, native materials) = about 25 MB worst case, already counted in R-139's
  454 MB staging total. Sacks, purse and medic tent are native meshes: no new memory beyond instances.
- **Per piece:** a carcass, sack or purse is one static entity with no physics; a wounded man is one posed AgentVisuals, as one
  battle-site body (the word records private memory a piece over a whole site build); at most 6 wounded a camp, 6 camps.
- **Per frame:** placement is a few pieces a frame (5 terrain reads + one road look-up each); the wagons, at most 4, each one
  SetFrame on the body and two on the axles a frame, physics off (no PhysX static churn); the mule is one more agent, as
  PartyPacks' beasts (the agent cap reserve is checked).

## Tests

- **Offline:** `AftermathRulesTests` (42 cases): sacks, purse, herd by type, carcasses by hit points (monotonic, seeded, the
  herd's share), the tent and its wounded, the wounded's spacing, every ground rule on its edge, sit height inside the S1/S2
  bars, who brings a wagon, the tow bar's length and its straightening through a turn, wheel wrap, pitch; and from the files,
  the carcass prefabs' meshes, identity roots, and the wagon's hitch, axles, wheel radius and axle tags against PB's XML.
- **In game:** `play:aftermath_pb` (not `play:aftermath`, the older fights' word). It turns `pb_assets` and the five switches
  on, runs `play:warmarks` (forced raid and battle, as before) with R-143's checks, and records an unforced four-minute census
  of medic tents, wounded and wagons. Needs the PB companion staged (`tools/assets/pb/stage_pb.ps1`).

## Cut list

- **Hunting carcasses** (the brief's link to Artem's animals): cut. PB has no deer, boar or wolf carcass, and a killed animal
  already lies where it fell as a native corpse until the mission fades it (Wildlife/Hunting). A farm hog for a wild boar would
  look wrong. Revisit if a deer/boar carcass mesh appears (R-138's variety, or our own asset pack).
- **Prisoners seen in the wagon:** cut for now; the walking chained file (`prisoner_column`) already shows them. Next step:
  2-3 seated visuals inside the cage, the wagon's door entity opened at camp.
- **PB's `pb_loot_dead`:** not used: its mesh `pb_sack_dead` is in no PB pack.
- **The war wagon:** R-136's (siege works), not here.

## Risks, and the check that retires each

1. **Carcass meshes are PB's items:** scale, orientation and origin unknown (an item mesh may lie on its side or sit at its grip).
   Retired by: the world previewer or a crop in `play:aftermath_pb`'s ruins step.
2. **The tent's ambient sound** is `workshop_food` (a kitchen), odd for a surgeon's tent. Retired by: listening in the census;
   if odd, strip the emitter child in our own copy of the prefab.
3. **The tent's DestructableComponent** (PB kept native's) in an open-world mission: should be inert unless hit. Retired by:
   the census showing no errors.
4. **The wagon's look on slopes** (rigid, rear-axle pivot; the front axle doesn't steer): watch for wheels sinking on a crest.
   Retired by: a shot from eye height behind a column on the R1 ride.
5. **The wounded's pose:** native's dungeon lying cycles on `as_human_hideout_bandit`, on open ground (check for feet in the
   ground on slopes; the spot is checked to 0.3 m).

Not checked: everything in a game. No run has loaded any R-143 piece, and no frame or memory figure is measured.
