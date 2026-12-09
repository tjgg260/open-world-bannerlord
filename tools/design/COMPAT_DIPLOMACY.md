# Diplomacy in the world (compat workstream 8; design, 2026-12-06)

Owner: living-letters (r160). Mod: **Diplomacy** v1.5.7 (`Bannerlord.Diplomacy`, which loads
`Bannerlord.Diplomacy.1.5.7.dll` through its module loader), with its War Sails patch. Code goes in
`Gameplay/Compat/Diplomacy/`. It runs only when Diplomacy is loaded. We never edit or ship its files.

## The player moment
"I send an envoy to the Vlandian king to talk peace. A rider under a white banner leaves my camp and goes down the road.
Two days later the king's column comes over the hill under the same white banner. We talk in the field and agree terms.
That week, the crier in Sargot reads out the peace. When I next walk into the king's hall, the lords who witnessed it are
standing there."

Pillars: systems shown in the world (diplomacy rides the roads and is cried in the square), and people with routines.

## What Diplomacy does (read from its 1.5.7 DLL)
- **Messengers** (`Diplomacy.Messengers.MessengerManager`, internal). These let the player talk to a distant lord:
  - Sending one shows a pop-up and adds an invisible point. Each hour the point moves straight across the map at about
    `MapDiagonal / (24 x MessengerTravelTime x 1.5)`. There is no party, no road and no risk.
  - On arrival a second pop-up appears. Then `StartDialogue` opens a separate conversation scene
    (`OpenConversationMission`, or a settlement mission through `PlayerEncounter.EnterSettlement`), and it moves
    `MobileParty.MainParty.Position` back after it.
  - The trigger is `DiplomacyEvents.MessengerSent`, fired from its encyclopedia and kingdom UI. `MessengerBehavior`
    hears it and calls `SendMessengerWithCost`.
- **Treaties:** non-aggression pacts (`DiplomaticAgreementManager`, `FormNonAggressionPactAction`), alliances through
  native's alliance system (its `DiplomacyAllianceModel`), peace with tribute (`KingdomPeaceAction`), and war exhaustion.
- **Civil war:** rebel factions (`Diplomacy.CivilWar`: abdication and secession factions, `StartRebellionAction`). Bellum
  Civile has a `DiplomacyCompatibilityBehavior` for when both are loaded.
- **Its own events:** `DiplomacyEvents` (MessengerSent, PeaceProposalSent, FiefGranted, FiefReturned, KingdomBannerChanged,
  WarExhaustion*).

## What's wrong or missing in our world
1. **Its messengers most likely never arrive while you are in the world.** `IsPlayerHeroAvailable` requires
   `GameStateManager.ActiveState is MapState` and not at a menu. Our world runs as a mission (`MissionState`; see
   `ArenaPatches.InOpenWorld`). So the messenger waits at the lord until you leave the world. If it did fire, its pop-ups
   and its separate conversation scene would break the seamless world. This is read from the code, not yet seen in play.
2. Nobody sees a treaty. Peace, alliances and pacts show only as pop-ups and panel numbers.
3. A realm's allies leave no mark on its towns.

## Design
- **D1 Treaties are cried (cheap).** `ProclamationsBehavior` already cries war, peace, rulers and new realms in every town
  of the realms involved. Add: alliance made and ended (native `OnAllianceStartedEvent` / `OnAllianceEndedEvent`), a call
  to arms (`OnCallToWarAgreementStartedEvent`), a trade pact (`OnTradeAgreementSignedEvent`), and Diplomacy's
  non-aggression pact (a Harmony postfix on `FormNonAggressionPactAction.Apply`, by type name). Each also becomes a
  knowledge fact, so townsfolk and lords (and AI Influence) know it. Native events need no Diplomacy hooks, so the first
  four work in a game without Diplomacy too: they sit behind our own crier switch.
- **D2 The envoy rides.** A Harmony prefix on `MessengerManager.SendMessenger(Hero)` (by type name) takes the send.
  Diplomacy still charges its cost: its `SendMessengerWithCost` applies the cost and then calls `SendMessenger`, so the
  prefix skips only the invisible point and the pop-up. Our courier carries it instead: a hired rider party from the Couriers code, riding our roads at courier speed,
  with a white banner borne at its head (`PartyPresence`'s banner bearer, given a plain white `Banner`).
  - **At the lord:** a parley. The lord agrees if he leads a party that is not in a siege or an army, and is not your
    sworn enemy (relation above -30). His party then rides to you under the white banner, held to its errand like a
    "meet me" letter (Couriers.Summon, released at HoldUntil), and you talk in the field through our normal talk.
    Diplomacy's own dialogue lines are in that talk, because they are lines on lord conversations.
  - **If he can't come:** the envoy brings back his words ("He is besieging Ortysia and cannot leave the lines"). A
    lord or wanderer with no party of his own sends word of where he waits ("He will receive you in his hall at Sargot").
  - **While at war:** the envoy's party and the lord's are left alone until they part (`IgnoreByOtherPartiesTill`),
    as a truce of parley. Each side's bandits can still take an envoy (the shipped interception rule).
- **D3 Sealed in the hall (later; needs the halls lane).** When a peace, alliance or pact involves the realm of a hall
  the player enters within 7 days, that realm's ruler and up to four of its lords who are in the town stand in the hall as
  witnesses, with native's scroll prop on the table. This depends on our hall interiors (Interiors, R-118); I'll scope it
  with that lane before building.
- **D4 Allies' banners on the walls (later; shared with Bellum B3).** A town flies its realm's banner, and an allied
  realm's beside it. This needs one look at how settlement scenes take their owner's banner (their banner-tagged
  entities) in our stitched world. It is one piece of work for both mods.

## What is retired
Diplomacy's invisible messenger is replaced by D2. None of our systems are retired:
- Our couriers carry realm news, offers, and letters to your own people; Diplomacy has nothing for those.
- R-160's companion letters are a different thing: a companion carries goodwill, news requests or summons to lords she
  meets.

## Hooks
- **Native:** `CampaignEvents.OnAllianceStartedEvent`, `OnAllianceEndedEvent`, `OnCallToWarAgreementStartedEvent`,
  `OnTradeAgreementSignedEvent`, `MakePeace`, `WarDeclared`.
- **Diplomacy, by type name** (`AccessTools.TypeByName`): `Diplomacy.Messengers.MessengerManager` (SendMessenger) and `Diplomacy.DiplomaticAction.NonAggressionPact.FormNonAggressionPactAction` (Apply).
  If a name is missing, that piece logs once and stays off; the rest runs.
- **Detection:** `AccessTools.TypeByName("Diplomacy.SubModule") != null`, as CustomSpawnsCompat does.

## Switches (all 1, as the relay asked; inert without the mod)
- `compat_diplomacy` (the whole integration).
- `compat_diplomacy_envoys` (D2).
- `crier_treaties` (D1). This one is not Diplomacy's: the native events it uses happen in any game.

## How we'll know it works
- **Offline:** `DiplomacyRules` (pure) with xUnit tests: whether a lord can parley, the words he sends back when he
  can't, the treaty cry text for each kind, and the envoy's hold time.
- **Compile:** the slot, plus harmonycheck against the installed Diplomacy for the two patched methods.
- **Play:** no game run (the user, 12-05: "build whole, no tests"). The playtest checklist: send a messenger from the
  encyclopedia; a white-banner rider leaves; the lord's column comes; talk; the crier cries the treaty.

## Cost
- D1: 0.5 day.
- D2: 1.5 days.
- D3 and D4: scoped later, about 2 days each.
- No per-frame work. D2 ticks inside Couriers (every 0.5 s, existing).

## Risks
- Diplomacy's messenger internals are `internal` and may change between its versions. Patches are by name; a miss
  turns D2 off and leaves Diplomacy's own messenger, which already fails in our world as it is.
- A lord made to ride to the player could be pulled out of his realm's plans. The shipped HoldUntil release covers this
  (at most the ride plus 12 h).
- Skipping its pop-up must not skip its cost: the cost is charged in `SendMessengerWithCost` before `SendMessenger` is
  called. harmonycheck against the installed DLL checks the signature.
