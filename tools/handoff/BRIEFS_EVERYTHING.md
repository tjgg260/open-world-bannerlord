# Briefs: build the whole wishlist and plan (user, 2026-10-24 23:24)

"Build everything on my entire wishlist and plan for this mod." "No testing. I'll just playtest when it's done."
Rules: as tools/handoff/BRIEFS_LIVING_WORLD.md "Change, 21:25": no game runs, compile-check into a scratch module, read
against the decompiled native code (ilspycmd), every feature behind its own switch set ON in
battle_settings.shipping.txt and its accessor default (tools/check_settings_profile.py passing), merge origin/main
before sending a merge commit, one "what the user should try" line per feature. Before building anything, git grep
origin/main for it: much is already built (see PLAYTEST_LIVING_WORLD.md and STATE.md). Engine patches only in place or
in memory we allocate, stamp- and byte-checked, switchable (VISION.md standards); never write into the engine's own
code section; never route around a safety check.
Sources: GAMEPLAY_PLAN.md (Wishlist; the vanilla audit's "missing" rows; Phases 2-4 open items),
tools/design/PLAN_LOOKS_FIDELITY_KCD2.md, tools/design/*.md (COMBAT, SIEGES_ROUND3, HIDEOUTS_GAMEPLAY,
WISHLIST_*, ALIVE_WORLD, NEW_ASSETS*), tools/re/SIEGE_WISHLIST.md, tools/re/NAVAL_WISHLIST.md, the G2 inventory.

| Lane | Model | Owns |
|---|---|---|
| Sieges (new) | Opus | reliable ladders and the inner gate, the town's fate after the hall, defend from inside, sally out, siege camp life, stealth sieges, player-chosen breach points, destructible walls everywhere, naval blockade of a port town |
| Naval (new) | Opus | sea battles with crews boarding and fighting, ferries, the fleet screen and shipyard check, moored ships at river ports, boarding prompt, AI fleets visible at sea |
| Combat and battles (new) | Opus | combat tiers 4+ (COMBAT.md), permanent-injury visuals, single-soldier orders, 360-degree strikes with the anchor clips once the editor import works, mega battles by gameplay means (cheaper distant soldiers, no engine caves) |
| Looks (S2, Fable) | Fable | the plates' projection, culture light curves on by a native pair, far shells on the skyline, flicker leftovers, the rest of PLAN_LOOKS_FIDELITY_KCD2 Phases 1-3 |
| Performance (Fable) | Fable | the see-through floor, part 4 loading off the main thread, the ring crash, frame budget for everything switched on |
| World (S1, Fable) | Fable | world builds (42 with floods first), the bigger map as a SEPARATE scene (cwe_naval_x15, chosen by world_scene.txt; the default world stays), map atlas re-bake |
| Countryside (S5, Fable) | Fable | the bigger map's builder side with S1, roads and countryside for it |
| World systems (G2, Sonnet) | Sonnet | floods runtime, seasons live (season_path, the engine's live re-season call), photo mode / first person / free camera with a key that does not clash with the torch, the G2 inventory's remainder |
| Assets (G3, Opus) | Opus | the editor import (animals, then the 360 anchor clips and new buildings from NEW_ASSETS), hares' crash, new buildings and objects |
| Things to do (S6, Sonnet) | Sonnet | quest scroll per-quest wording and seals by giver, written quest lines per region (drafted from native issues), remaining tavern/contest extras |
| Towns (G4, Sonnet) | Sonnet | interiors and casts for all seven cultures, your own properties as real places (workshop, house, hall with court and family), prison management, the vanilla audit's town rows still missing |

## Save type definer ids (claimed; a new SaveableTypeDefiner takes the next free base and is added here)
| Base | Definer | File |
|---|---|---|
| 3_141_000 | JobsTypeDefiner (jobs, quest lines: ids 11, 12) | Gameplay/Alive/Jobs.cs |
| 3_142_000 | HuntingJobsTypeDefiner | Gameplay/Wildlife/HuntingJobs.cs |
| 3_143_000 | NavalJobsTypeDefiner (sea contracts, smuggling) | Gameplay/Naval/NavalContracts.cs |
Reserved 2026-10-26 00:30 for the night's offline round (one base per lane; a lane takes its own and moves the row up
to the table when it lands): 3_144_000 Naval, 3_145_000 Towns (properties), 3_146_000 Countryside (wilderness),
3_147_000 Things to do (looting), 3_148_000 Sieges, 3_149_000 Combat, 3_150_000 World systems (G2).
Next free: 3_151_000.
