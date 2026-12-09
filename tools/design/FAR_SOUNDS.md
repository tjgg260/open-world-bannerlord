# Life you hear from far off (far_sounds, R-149, ambient-talk lane)

The user, 2026-12-01: "Just build everything" (relay brief `roadmap/BRIEF_R147_ALIVE.md`, R-149).

**The player moment:** "Over the rise I hear a bell and a smith's hammer before I see the village; dogs bark as I come close; at dusk
the castle's bell calls the gate shut."

**Pillar:** people with routines, and light and air. The day's hours and work are heard before they are seen. This also feeds R-152's
count: a far sound heard is "something interesting".

## What it plays (native events only)

| Sound | From | When | Heard within | Native event |
|---|---|---|---|---|
| Bells | towns, castles, one village in two (a chapel, by id) | once at 6, 12 and 18 (matins, noon, vespers) | 800 m | `ambient/detail/distant_bells` |
| Gate call | towns, castles | once at 6 and 20 | 700 m | `ambient/detail/warning_bells` |
| Forge | towns; villages working iron or tools | 7-18, every 5-14 s | 400 m | `movement/foley/blacksmith/01`-`05` |
| Woodcutting | timber villages (lumber / hardwood) | 7-17, every 6-16 s, not in rain | 350 m | `foley/villager/villager_lumberjack`, `foley/shipyard_worker/villager_sawing` |
| Dogs | villages | once as you come within 300 m; again only after you have gone 480 m off | 300 m | `ambient/shybient/distant_dogs` |

- **No horn:** native has no horn among its mission events. The castle gate uses the warning bell, which R-146 (gates close) shares. When
  R-146 owns gate hours, `FarSoundTable.GateHours` is the one place to change.
- **Raided or besieged:** no bells and no work. Only the dogs remain.
- **Mills:** these are not here. `place_sounds` already plays the windmill and watermill from the land places table.

## How a sound 600 m off is heard

A native 3D event fades over its own short range, tens of metres, so a source played where it stands would be silent. Each sound is played
at a **stand-in point** on the line from the player's ear towards the source:
- Within 20 m it plays at its true distance.
- Beyond 20 m, the rest of its reach is squeezed into 20 m to the event's own edge (`ProxyFar`, 30-70 m). It comes from the right way and
  grows louder as you near it (`FarSoundTable.Proxy`).
- **A rise in the way:** six ground heights along the line are checked. Where the ground stands above the line of sight, the stand-in moves
  up to half as far again, capped at 1.25 × the edge. A bell over a hill is faint but never gone (`Blocked`, `Muffled`).

## Limits and cost

- At most 2 far sounds alive. One new sound every 4 s at most, and a bell is never held back by a hammer.
- Rung sounds come from the nearest source in reach only, after that source's own 0-30 s delay, so two towns are not in step.
- Checked once a second. The settlements are read once a minute (their raided or besieged state). Each sound plays 6 terrain height
  reads.
- Allocation: no allocation per second beyond the native event itself.
- Closed, like `place_sounds`, indoors, in a fight and at sea (`PlaceSoundGate`).

**Switch:** `far_sounds`, default 0.

**Code:**
- `Gameplay/Audio/FarSoundRules.cs` (pure; xUnit `FarSoundRulesTests`, 14 tests, including every event checked against the native fixture)
- `Gameplay/Audio/FarSounds.cs` (the mission logic)

## Proof

- **Offline:** `FarSoundRulesTests`.
- **In game:** `play:far_sounds` and `play:far_sounds_off`, one load, Sargot by day.
  - The sources load.
  - Within two minutes out of doors, work or dogs are heard from 100-800 m.
  - The player rests (native camp wait) past the next bell or gate hour, and a bell or gate call is heard.
  - Every stand-in is nearer than its source.
  - No event is dropped.
  - The off arm hears nothing.
- **For the user's ear:** the R1 ride at noon, past Sargot's villages. Is the bell clear from the right way? Does the forge read as a forge at
  300 m?

## Cut list

- **A real horn:** our own sound only if the user wants one. R-146 may bring one.
- **Abbeys:** the world has no abbey places yet.
- **Woodcutting from inside woods:** this needs a forest query. Timber villages stand in for now.
- **Occlusion by buildings:** this is ground only.

## Not checked

- No game run.
- Whether `distant_bells` and `warning_bells` carry at the stand-in distances chosen (their FMOD ranges are unread). The run's log lines give
  the distance and stand-in for each.
- The frame cost: the cost meter logs it.
