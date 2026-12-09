# Looting bodies and terrain ambushes: design note (2026-11-13)

The user's two ideas (11-13, via the relay):
- "a loot system where you actually loot bodies for items like KCD2 rather than automatically getting them";
- "an ambush system where parties use the terrain to ambush others".

Owner: the things-todo-wild lane (Gameplay/Looting, Gameplay/Ambush). Built after the current proofs (the battle-menu fix's pair,
hunting, the ambush ride). Every part behind a switch, default 0, proven by an unforced test word. Native assets only.

**Built 11-14 (offline, compile-checked against 1.5.6, not run yet: the game is mid-update to 1.5.7).** Only the recommended
first steps, which come first whatever the user picks below:
- `loot_bodies=1` (a3920c46): native's loot laid on the man who wore each piece (the same item, else his kind, else the
  least-laden body); the log says how many found their wearer. Test pair `things_loot` / `things_loot_off` (the camp raid that
  already passed on the shipped world, plus the wearer check and the searched body's kit written down).
- `loot_bodies=2` (the KCD2 way, choice 1 A): every dead man carries all he wore, 7 in 10 pieces worn (one of the item's own
  native price-lowering modifiers); native's weapons and armour kept only for the knocked-out's share; goods as native. Test
  `things_loot2`. Fieldcraft's ammunition: `LootField.LeaveOffBodies` is a seam for its army_supplies (null = all on the bodies).
- `ambush_parties=1` (`Ambush/PartyAmbushes.cs`, road sites on every road in `AmbushSites.BuildRoads`): bandit bands lie in
  wait for caravans and villagers they outmatch, spring when the quarry passes, are seen first by chance; men crouched in
  cover near the player; the fight shown by OpenWorldBattles. Test pair `things_watchambush` / `_off`. Level 2 (11-14 late, `ambush_parties=2`, built, unrun): calculating lords at war lie in wait for enemy lords' hosts, two at once at most (`Logic/AmbushRules`, xUnit `AmbushRulesTests`). Not yet:
  fords, bridges and forest edges (the road graph and the far terrain give no crossing or forest data offline), and whether native's simulation reads the quarry's disorganization (the run records it).

## What ships in 0.1

- **Looting** (`physical_loot=1`, `Looting/LootField.cs`). The battle's native loot is laid on the field instead of the loot
  screen: horses and harness on the riderless horses, everything else spread over the enemy dead **round-robin by value**
  (not by who wore it), native's plundered gold in purses on some bodies, a piece of each of the player's own fallen's kit.
  The use key on a body opens the native loot screen on that body's share. The player's men strip bodies two at a time; 400 m
  away or 8 minutes on (or a save), they bring in the rest. Totals are exactly native's.
- **Native's loot (v1.5.6, `MapEvent.LootCasualtyCharacter`)**: for the player's party, each enemy casualty, killed **or**
  wounded, yields about one item (the player's share of the casualty, rounded), drawn by `GetLootedItemFromTroop` from that
  troop's own kit with a condition modifier; never two of one type from one man. AI winners get gold for it, not items. The
  beaten party's own goods (`LootDefeatedPartyItems`) and prisoners are separate steps. So native already loots "per body",
  about one piece a man.
- **Ambushes** (`ambushes=1`, `Ambush/*.cs`). Road sites are found at start from the road graph and the terrain (a 3 m bank or a
  35-degree blind bend), only within 6 km of a hideout: 11 sites on the old whole map. Bandit patrols are sent to them;
  a band lies in wait for **the player** only and springs when he is near (or is spotted first: `Detection.cs`). The player can
  lay one with his own men (the ambush key, O). On the branch, off: `ambush_lure_ahead` (a band can be in cover before a
  cantering rider arrives) and `battle_rout_ends_encounter` (a won fight whose survivors ran ends the encounter).
- **Other parties' battles near the player** are shown in place (`OpenWorldBattles`, within 450 m, 15 a side); the campaign's
  simulation decides them unless the player joins.

## 1. Looting bodies (`loot_bodies`: 0 off, 1 the right body, 2 everything he wore)

**Level 1, the right body (no economy change).** When an enemy falls, his own kit is kept with his body (`SpawnEquipment` at
death: armour pieces, the weapons and shield he carried, the ammunition left). Native's items for the field are laid on a man
who wore that piece: the same item first, else the same kind, else anyone. You find the sword on the swordsman and the
mail on the man in mail; the amount and the money are native's.

**Level 2, everything he wore (the KCD2 way).** For the player's party, native's per-casualty draw is replaced (a prefix on
`LootCasualtyCharacter` for the main party only; AI winners keep their gold). Each **dead** man's body carries his whole kit,
each piece with a condition rolled from the item's own native modifier group, weighted towards worn (battered, rusty,
cracked, bent). The **wounded** are taken prisoner as now and keep their kit (they are still troops), giving native's one
piece each. The beaten party's goods (food, trade goods) lie at one spot, its pack or cart, to search too. Purses as now.
Expect several times native's loot per fight (native takes about one piece a man; a man wears four to eight), less the
worn condition: the choice below.

**Searching** (both levels). The use key at a body: the player kneels, a few seconds (longer for a richer body), then the
native loot screen on that body, take what you want; what you leave stays on him. Interrupted by a threat. Bodies of the
player's own men: their kit, as now.

**Limits.** Time: a few seconds a body and the 8 minutes the field stays open. Weight: the user's choice below. Every body
is kept (cap 200 a field, as now); past the cap the rest go to native's amount.

**What's left.** As now, the player's men bring in the rest when he leaves; or (choice below) scavengers take it and the
bodies go to the battle site's crows and graves (`WarMarks`), picked clean.

**AI looters.** After a battle near the player between other parties, the winners' men kneel at bodies for a while (looks
only; native still pays them gold). Looter bands visit fresh battle sites as they visit villages (later, with WarMarks).

**Prisoners, the native screen, saves.** The order stays native's: prisoners first, then loot. The loot screen is native's,
opened on one body. Nothing new is saved: bodies live in the mission; a save while the field is open brings the rest in
(or loses it, with "scavengers"). A load never finds a field. Old saves are untouched.

**Tests.** `things_loot` (level 1 and 2): a band beaten by the player's men unaided, each body searched with the use key, the
piece found matches what that man wore, the totals match the level's rule; `things_camp` and `things_ambush` already search a
body. Pictures of a searched body.

## 2. Terrain ambushes between parties (`ambush_parties`: 0 off, 1 bandits, 2 also lords at war)

**Ground.** The sites are found from every road, not only near hideouts, once per world from its tables: a bank of 3 m or more
within 20-40 m, a blind bend, a ford or bridge (the road graph's crossings), a forest edge (forest terrain within 60 m of the
road on one side), a defile (banks on both sides). About one site every 1-2 km of road where the ground allows; logged by kind.

**Who lies in wait for whom.** Level 1: a bandit band, on a caravan, villagers or a party weaker than it. Level 2: also an enemy
lord at war who is Calculating (as `ambush_lords` does now for the player), on enemy caravans, villagers and smaller parties.
Each hour (the AI tick, as `AmbushPatches` does now), a band with a target ahead picks the site on the target's road
to its destination that it can reach first, goes there and holds, for up to 12 hours.

**The spring.** The target's party comes within 40 m of the site: the battle starts there (native's own encounter), the
target disorganized and its morale knocked down (native levers). Spotted first: the target's scouting, the light and the
ground's kind give the chance (`Detection.cs`'s formula); spotted, it turns away or fights without the surprise.

**Seen by the player.** Within 450 m it is shown in the world: the ambushers crouched in cover before it springs (`Hiding`),
the target walking in, the fight in place. The player can ride in to warn the target, join either side (native's join),
or watch. Farther off, native's simulation decides it; the surprise counts through morale and disorganization (to check
that native's simulation reads them; if not, a small bonus to the ambusher's first rounds).

**The player.** As target: as now (`ambush_lure_ahead` makes it meet a rider). As ambusher: as now (the O key, the column
hides, a party at war walks into the kill zone); new: the ground's kind shown when he looks for a spot, and the next party
on that road named (with the scouting lane: see below).

**Tests.** `things_watchambush`: a caravan and a band near the same road by themselves; the band lies in wait unprompted;
the player watching from 200 m; the hidden men, the spring, the fight shown, the result in the campaign. `things_layambush`:
the player's column hides by the key at a site, an at-war party walks in by itself, surprise, a win. Off twins. Pictures.

**Cost.** One hourly AI check per band (as now), the site table once per world.

## Overlap with other lanes

- **fieldcraft** (army inventory with limited arrows, scouting and tracking: `Party/Scouts.cs`, `Baggage/BaggageTrain.cs`;
  its design `tools/design/FIELDCRAFT.md`). Agreed 11-13, no edits in each other's files:
  - ambush spotting reads `Scouts.IsScout` (its name and meaning stay); "the next party on this road" will come from its
    read-only `Fieldcraft.Trails.Nearest(Vec2 at, float radius, out MobileParty party, out Vec2 heading, out float ageHours,
    out int men)` (false when tracking is off or no trail is near; land parties within 3 km of the player);
  - **ammunition**: with `army_supplies` on, the quivers of the fallen are gathered by the side holding the field in its own
    settlement at MapEventEnded, so the bodies here leave field ammunition out (arrows, bolts, sling stones, javelins:
    `Fieldcraft.Ammo.KindOf(item) != AmmoKind.None`, checked through `Fieldcraft.Supplies.Enabled`); otherwise they carry what
    was left (branch claude/fieldcraft-741691 4b50d181);
  - the carry choice (A) would unload at `BaggageTrain.Instance.Centre`; no hero carry weight of its own;
  - it reads `AiCampsBehavior.HeldIds` (kept public, same meaning) to leave a cold fire where a held host was let go, and may
    read `AmbushSites.All` to name ground kinds.
- **G3** (`OpenWorldBattles`): the shown AI ambush uses its shown-battle path; any change there goes through G3.

## Choices for the user

1. **How much is on a body.** (A) everything the dead man wore, worn: the KCD2 way, several times today's loot per fight;
   (B) the game's own amount, about one piece a man, but each piece on the man who wore it: today's economy. *Recommended:
   build B first, A as level 2 behind the same switch, and choose by playing both.*
2. **Carrying.** (A) only what you and your horse can carry, then unload at your baggage; (B) straight into the party's goods
   (as native: an overloaded party walks slower). *Recommended: B now; A once the fieldcraft lane's army inventory exists.*
3. **What you leave behind.** (A) your men bring it in when you go (as now); (B) it's lost: scavengers and crows. *Recommended: A.*
4. **Who ambushes whom.** (A) bandits only; (B) also enemy lords on each other's caravans and small parties, which changes how
   wars go. *Recommended: A first, B as level 2.*

## First game runs (2026-11-15 / 16): read and reworked
- **things_loot (O2, run 20261115_230228): FAIL = the word, not loot_bodies.** The raid's fight began about 0.4 s after HideoutRaid.Running turned true; the word read "no fight" at once, its aftermath step
  finished the encounter and the raid ended at 0 s with no winner and no loot. The word now waits up to 25 s for the fight to begin. Rides the next load.
- **things_watchambush (O4, run 20261116_035035): FAIL = the stage.** Sea Raiders 300 m off refused the player's rest ("too close to make camp"), caught him (a map conversation that stayed open) and every
  rest of the word was refused ("Not while talking"): 0.4 h of campaign time passed, one hourly pass, no plan. The word now stages calm (hostile parties leave the player alone, a talk closed first).
- **things_ambush (O4): FAIL = the feature's pace.** The lure reckoned a band's walk at a fixed 1.6 m/s; at the real pace a 10-man band walks 0.8 m/s on the clock ("campaign speed 2.34, 0.8 m/s"), so a band 239 m from
  cover that the lure expected in 142 s took 324 s and was in cover only 21 s before the rider passed (not 25 s ahead of him): the hidden men were not yet placed and nothing sprang. Fixed: the lure uses the
  band's pace through the clock (`Ambushes.BandPaceOf`, the fixed pace as fallback) and looks 3.5 km ahead (was 2.2); the word rides in from as far as the chosen band needs (up to 3.3 km) and checks a band can make it.

## O6 (run 20261116_155849, 2026-11-16): loot PASS, two ambush words reworked
- **things_loot PASS** (the camp raid won by the player's men, the loot on the men who wore it): `loot_bodies` level 1 is ON. Level 2 (things_loot2) is not run yet.
- **things_watchambush FAIL ("a band lies in wait by itself", 58.8 h, 58 hourly passes, 0 plans):** the calm stage worked and time passed; the planner found nothing to do. The road
  sites were 9 on 788 km of road (the hideout sites' 1,500 m clearance from every settlement and 1,500 m spacing), so almost no quarry's way passed one. Road sites now use 500 m clearance
  and 600 m spacing (`AmbushSites.RoadClearance` / `RoadSpacing`; the hideout sites are unchanged).
- **things_ambush FAIL ("the player -1 m from the site": no lure):** the band (365 m from cover at 1.61 m/s: 252 s with its 25 s) was 11 s short of the rider's straight-line 241 s, though the 1,927 m
  straight was 2,336 m of road (292 s). The lure read the straight ride. `AmbushPlan.CanMakeCover` now allows for the road's winding (x1.15; the O6 case was 1.21), xUnit-tested.
- Both ride the next combined run. Not compiled or run.

## Release run B (20261116_232114): things_loot, one check failed, in the word (2026-11-16)
The loot lay on the right men (12 of 14 pieces on the man who wore that very piece, 1 on his kind) and the rest was brought in; "a body searched with the use key (MissionState)" failed: the player's own men strip bodies
on the field at the same time, the body chosen first was taken or a man held the hub's focus, and no search was made in 4 s. The search itself (the use key on a body opens the native loot screen,
`LootField.Search`) is `physical_loot`'s, on since 0.1, not `loot_bodies`'. The word now makes up to three tries, each at the nearest body still lying with loot and no man at it, and records the hub focus when one fails.
