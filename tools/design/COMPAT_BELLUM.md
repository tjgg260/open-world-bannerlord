# Bellum Civile in the world (compat workstream 8; design, 2026-12-06)

Owner: living-letters (r160). Mod: **Bellum Civile** v1.5.5 (`BellumCivile.dll`), with its naval patch v1.0.45 and the
AII bridge v2.0.0 (both older than 1.5.5). Code goes in `Gameplay/Compat/Bellum/`. It runs only when Bellum is loaded.
We never edit or ship its files.

## The player moment
"In Sargot's square the crier calls that Lord Derthert's brother claims the crown, and names the houses who stand with
him. Over the next days I pass their columns on the road, all riding for Pravend. When I reach Pravend, their camps fill
the meadow under the walls, and inside the claimant's hall the lords are gathered at his table. A week later the crier
calls the war."

Pillars: systems shown in the world (a crisis is something you meet on the road and in the square), and people with
routines (lords go where their politics take them).

## What Bellum Civile does (read from its 1.5.5 DLL)
About 150 campaign behaviours. The ones that make crises:
- **Factions** (`Behaviors.FactionManagerBehavior`, with a public static `Instance`).
  - Each faction is a `FactionObject` with `Name`, `Type`, `Leader` (a clan), `Members` (clans), `ParentKingdom`,
    `Discontent`, `CreationDate` and `GetRebelKingdom()`.
  - `Type` is one of Independence, Abdication, InstallRuler, Royalists, Glory, Nobility, Liberty or CrownTitleClaim.
    Glory, Nobility and Liberty are ideologies, not rebellions.
  - Public methods: `RegisterNewFaction(FactionObject)`, `GetFactionsInKingdom(Kingdom)`, `GetRebelFaction(Clan)`.
- **Succession and crowns:** `SuccessionChallengeBehavior`, `CrownAccessionBehavior`, `ElectiveContestBehavior`,
  `RegencyBehavior`, and claims (`ClaimFeudBehavior`, `FeudalTitleUsurpationBehavior`).
- **Civil war:** `CivilWarConflictBehavior` and `CivilWarResolutionBehavior`. The rebel side becomes a real kingdom, so
  native's `KingdomCreatedEvent`, `OnClanChangedKingdomEvent`, `WarDeclared`, `RulingClanChanged` and `MakePeace` all
  fire.
- **Court:** `CourtAgendaBehavior`, `PrivyCouncilBehavior` and deliberations, shown in its own kingdom-screen panels and
  map notifications.
- There is no type named `BellumWorldEvents` in 1.5.5. The nearest are `BellumWorldProfile` (opening civil wars at a new
  game), `BellumCivileNotifications` and `CourtSessionEvents`. Native events plus `RegisterNewFaction` cover what we need.

## What's missing in our world
A faction forming is a panel entry and a corner notice. Lords picking sides leave no trace on the roads or in the towns. A
civil war looks like any war.

## Design
- **B1 The crier names the sides (cheap).** Bellum's facts become proclamations in the realm's towns, and knowledge facts
  (so townsfolk, lords and AI Influence talk of them):
  - **A faction formed:** a postfix on `RegisterNewFaction`, for rebellions only. "Lord X of the house of Y claims the
    crown of Z; with him stand the houses of A, B and C."
  - **A house declares:** `OnClanChangedKingdomEvent` into a Bellum rebel kingdom. "The house of A has declared for X."
    This is cried in A's own towns.
  - **The rising becomes war:** `KingdomCreatedEvent` for a Bellum rebel kingdom. It replaces the plain "a new realm"
    cry with the claim's cause.
  - **The end:** `RulingClanChanged` or `KingdomDestroyedEvent` for a rebel kingdom. "X is crowned" or "X's claim is
    broken."
- **B2 The claimant rallies his lords.** A rebellion-type faction's leader picks his rally town (the best town of his
  clan, else the realm town nearest his members). For up to 3 days, each member lord's party that is free (not in an army,
  siege or fight) rides there and stays (the shipped hold rule, as a summoned party: Couriers.Summon's pattern). So:
  - on the road you meet their columns;
  - outside the walls their camps (party_visit_camps) show their banners;
  - inside, native puts the lords present in the lord's hall, where you find them;
  - the hall is a council: `BellumCompat.HallOf` is a hall-gathering provider (shared with FeastMod, `COMPAT_FEASTMOD.md`
    F3), so RoomLife fills it in talk and listening poses, not cheering. Each rallied lord gives the player one word on the
    cause ("Your cause has my ear."), worth +1 relation, once per rally (`Alive.HallToast`, `compat_feastmod_talk`).

  Each member is gathered once per faction, never during his realm's war campaign (not if his realm's army is out), and
  released at the hold's end.
- **B3 Rival banners (later; shared with Diplomacy D4).** In a civil war, a town flies its holder's realm banner, so the
  rebel and loyal banners differ town to town. This needs the same look at settlement banner entities as D4.
- **B4 The court in uproar (later; with ambient-talk).** Lords gathered by B2 talk of the claim in the hall, through
  ambient talk lines keyed to the faction's cause. ambient-talk owns that work.

## Hooks
- **Native:** `OnClanChangedKingdomEvent`, `KingdomCreatedEvent`, `RulingClanChanged`, `KingdomDestroyedEvent`.
- **Bellum, by type name:** a postfix on `BellumCivile.Behaviors.FactionManagerBehavior.RegisterNewFaction`. Read its
  `Instance`, the `FactionObject` members above, and `GetRebelKingdom()` (all public, read by reflection, so we take no
  compile-time dependency on its DLL).
- **Detection:** `AccessTools.TypeByName("BellumCivile.Behaviors.FactionManagerBehavior") != null`.

## Switches (all 1, as the relay asked; inert without the mod)
- `compat_bellum` (the whole integration).
- `compat_bellum_cries` (B1).
- `compat_bellum_rally` (B2).

## Its AII bridge
`BellumCivileAIIBridge` v2.0.0 patches five methods by name (`ShowProxyWarDiscovered`, `ShowPlayerSuccessionOpportunity`,
`RegisterNewFaction`, `ResolveLiegeVictory`, `ResolveRebelVictory`). All five names are still in Bellum 1.5.5's metadata.
Our `RegisterNewFaction` postfix sits beside the bridge's; Harmony runs both.

## How we'll know it works
- **Offline:** `BellumRules` (pure) with xUnit tests: which faction types are rebellions, the rally town choice, who is
  gathered (free, not on campaign, once), the hold time, and the cry texts.
- **Compile:** the slot, plus harmonycheck for the one patched method.
- **Play:** no game run (the user, 12-05). The playtest checklist: start a game with Bellum's opening civil wars; the
  crier names the sides; the members' columns head for the rally town; the lords are in the hall there.

## Cost
- B1: 0.5 day.
- B2: 1 day.
- B3: shared with D4.
- B4: with ambient-talk, about 1 day.
- No per-frame work. B2 runs hourly, over the active rebellions only.

## Risks
- B2 moves lords. A lord held from his own plans must be released: the hold has a hard end (3 days). It is skipped
  for a lord in an army, a siege or a fight, and for the player's own clan.
- Bellum's internals change often (1.5.5 was just updated). Everything is by name and read by reflection; a miss turns
  that piece off with one log line.
- Both Diplomacy and Bellum have civil wars. Bellum's `DiplomacyCompatibilityBehavior` handles them together; we only
  cry what happened, so we add no conflict.
