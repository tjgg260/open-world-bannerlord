# Mod-made parties in the world (mod compatibility plan, workstream 3; 2026-12-06)

Owner: army-movement-roads. The plan: every party a mod makes (Custom Spawns, Calradia at War, Free Company, Diplomacy envoys, Bellum armies)
walks in the world at its real size, with troops, banner and gait, and nobody spawns bare or silent. All switches ON; unseen in a game.

## What was read (offline, no game)
- **PartyPresence shows every `MobileParty.All` entry with men on its roster** within the thin radius. A mod's party needs nothing registered:
  its size, troops, banner (`PartyBase.Banner`, null is fine), colours (`Livery.Colours`: the map faction's, else the engine default) and gait
  (`MarchRules.KindOf`: size and riders only) are read from the party, never from its type. No leader, no culture and no faction are guarded
  (`BannerItemFor` keys an empty culture, `Heraldry.ColoursFor` needs a clan, the camel caravan test is `Culture != null`). Nothing to fix there.
- **Spawning is budgeted:** `SpawnWithinBudget` stops at `party_spawn_ms` a tick, and `Allocate` gives the world's walker cap nearest first.
  What was not: the **groups** themselves, made for every party in range in one `UpdateGroups` pass. A mod that drops a crowd of parties beside
  the player (a warband wave, an army arriving) built them all in one frame.

## What changed
| Switch | What |
|---|---|
| `party_groups_spread` (`party_groups_per_update`, 4) | At most 4 new party groups each half second; the rest are taken by the next updates (`ModPartyRules.MayCreateGroup`). |
| `party_kit_fallback` | A man of a mod's party whose troop has no battle clothes gets his culture's basic (else elite, militia) troop's kit, or his own civilian clothes, with no horse (`PartyKit`, `ModPartyRules.KitFor`). Troops with a kit are untouched. |
| `voice_accent_fallback` | Native's `GetAccentClass` reads `culture.StringId`: a troop a mod made with **no culture** threw in `VoiceLines.PathFor`. Our `CweVoiceOverModel` now answers "" for a null culture. A culture native does not know (answer "") is cast in his side's accent, else the town's, else one accent of the pack chosen by his culture's id (the same every time): `ModPartyRules.AccentFor`. Before, only a town gave a fallback, so on the road a mod's person was silent. A native accent the pack lacks (bandit cultures) stays unspoken, as before. |

Cost: nothing per frame. The group cap is one integer compare per party per update; the kit and accent work runs once per man spawned and per line.

## Not done
- Custom Spawns' own bursts are `compat_customspawns`' (stepped one party a frame). Free Company, Diplomacy and Bellum make their parties on
  the campaign side; we only take them up when they come near, now at 4 groups an update.
- A mod culture's own **look** (clothes colours by culture, banners) is its troops' own equipment; we add none.
- Unproven in a game: the user's whole-world playtest is the proof (no test runs, 12-05).
