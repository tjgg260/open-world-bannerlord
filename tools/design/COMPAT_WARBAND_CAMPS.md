# COMPAT: Calradia at War and Custom Spawns warbands, and their camps (workstream 8, design for approval; 2026-12-06)

Owner: army-movement-build. Code home: `Gameplay/Compat/Warbands/`, active only while `CustomSpawns` is loaded (Calradia at War is its data pack),
behind `compat_warband_camps` (ON). Reads: `CustomSpawns.dll` and the Calradia at War data (`CustomDailySpawn.xml`, `PartyBehaviours.xml`, minor
factions in `CustomFactions.xml`). Never edited, never shipped. `compat_customspawns` (night spawns stepped, near-player cap, error box) stays as is.

## The player moment
"Riding at dusk I see smoke over the pines: a warband of the Forest Folk has made camp, three tents and a fire, and their riders wear the clan's green
on the road. At dawn they strike camp and go hunting a village."

## What the mod does today
- **59 daily spawn kinds** (`RegularBanditDailySpawnData`: party template, spawn clan, `MaximumOnMap`, `ChanceOfSpawn`, `DevestationLinearMultiplier`,
  spawn and death messages, priority behaviour template). Parties are **bandit-faction or minor-faction** parties **with no leader hero**.
- **Behaviours** (`PartyBehaviours.xml`, 13 `caw-*` templates): `PatrolAroundClosestLestInterruptedAndSwitch` with a **stable time** of 1-6 days
  around the closest village, castle or town, then switch; raid-and-patrol for the boss squads. A warband therefore stays near a place for days.
- **Names and colours:** `NameSignifiers.xml`, custom factions with their own banners and colours. Nothing in it is a "camp".
## What is missing in our world
- A standing warband is just men standing in the open (PartyPresence shows them where the campaign puts them): **no tents, fire or smoke**.
  Our `AiCamps` pitches camps only for **lord parties with 20 or more healthy men and a leader hero** (and caravans); a warband is neither.
- The banner and colours of a custom faction need a map faction: `Livery.Colours` uses `party.MapFaction`, which is the minor clan for CaW parties, so
  their riders do wear their colours; checked by reading, not in a game (the WS3 note).
## Design
- **Warband camp** (`warband_camps`): a CustomSpawns party (a bandit or minor-faction party with no leader hero, 12 or more men) that has stood still
  for 1 hour in the open (its patrol's "stable time") gets an `AiCamps` site: the camp **style** is small (2-4 tents or lean-tos, a fire, a banner pole
  of its faction), the men sit round the fire, and **smoke** rises (the pb_ smoke prop the farms use). Strike camp when it moves (`Striking`). It only
  appears where PartyPresence already shows the party, so nothing is built for parties out of range.
- **Eligibility is a rule** (`WarbandRules.Camps`): not a lord, not a caravan, not a villager, no hero leader, `IsBandit` or a minor-faction clan,
  12 or more healthy men, and still. Pure and tested.
- **Colours on the road** (`warband_colours`): confirm by reading that CaW's custom faction colours reach the men, and where they do not (a bandit
  faction's clan colours are dull) give the warband the faction's banner colour as its cloth colour. No game run; a log line says which.
- **No new spawn rule:** we never touch their spawn chance or caps.
## Hooks
By type name: `CustomSpawns.Spawn.SpawnBehaviour` (loaded check, as `CustomSpawnsCompat`); the party's `StringId` prefix or its `PartyTemplate` name
(`cs_*`/`caw-*`) to tell a custom warband from a native bandit party, so native hideout bands keep their own camps (`HideoutPresence`). Campaign
events: the hourly tick. Our parts: `AiCamps.Sites`, `PartyPresence`, `PlayerCamp` props.
## Switches (ON)
`compat_warband_camps` (the umbrella), `warband_camps`, `warband_colours`.
## Cost (days)
| Part | Days | Risk |
|---|---|---|
| Eligibility rule + tests, and a site for a leaderless party in `AiCamps` | 1.0 | medium: AiCamps assumes a lord's site |
| Camp style (tents, fire, smoke, banner) | 1.0 | low (props exist) |
| Colours check and fix | 0.5 | low |
| **Total** | **2.5** | |
## Decision for the relay
Camps for **only CustomSpawns/CaW** warbands (recommended), or also for **native bandit parties** (a raiders' camp would then replace the hideout
bands' look: not recommended, since hideouts have their own).
## Not checked
No game run. The camp reads the party's behaviour only through whether it moves; CaW's own patrol "stable time" is not read at run time. Frame cost:
none expected (a camp is a handful of props at most).
