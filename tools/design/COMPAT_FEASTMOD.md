# FeastMod (Feast and Gatherings v2.5.0) in the world

Compat workstream 8, with Diplomacy and Bellum Civile (`COMPAT_DIPLOMACY.md`, `COMPAT_BELLUM.md`). Code: `Gameplay/Compat/FeastMod/`.
Switch `compat_feastmod` (ON, inert without the mod). Owner: the WS8 lane. We never edit or ship FeastMod's files.

## The player moment

I tell my steward to hold a feast. That evening the crier in the square calls it out. Over the next day lords ride up the road
under their banners. When I walk into my hall it is full: the guests are at the tables, there is music and cheering, and I can
talk to each guest and raise a cup with them. They warm to me; I can see it in what they say. A funeral has the same people, but
the hall is quiet: heads bowed, nobody cheers, and what I say to them is condolence, not a toast.

Pillars: *people with routines* (lords travel and gather), *systems shown in the world* (a feast is a full hall, not a menu
line).

## What FeastMod does (read from its DLL with ilspycmd, never loaded; 3,500 lines)

- **Two behaviours with their own state:**
  - `SimpleFeastBehavior` handles plain feasts: `_activeFeasts : Dictionary<Settlement, FeastEvent>`, lasting 3 days, with a 30-day cooldown per settlement.
  - `SocialEventManager` handles weddings, funerals and birthdays: `_activeEvents : Dictionary<Settlement, SocialEvent>`.
  - Both keep `Host`, `Settlement`, `StartDate`, `DurationDays` and `Attendees : List<Hero>`. `SocialEvent` also has an `EventType` (Feast, Wedding, Funeral, Birthday).
  - Both have public `GetActiveFeastAttendees(Settlement)` and `GetActiveEventAttendees(Settlement)` methods.
- **The player starts events only from menus,** and our world never shows those menus:
  - `town` and `castle` → `*_feast_host` ("Host a feast": `StartFeast(Settlement.CurrentSettlement)`, which pays and invites).
  - `*_feast_status` → `feast_status_menu` → `feast_hall_menu`. These offer "Mingle" (+1-2 relation with 3 random guests), "Entertainment" (morale, Charm xp) and "Rest".
  - `*_feast_cooldown` shows a message.
  - `*_social_events` → `feastmod_social_menu`, which offers a birthday, wedding or memorial for a clan member.
  - `town` → `view_scheduled_events`.
- **Events also start without the player:**
  - A death, a marriage or a birthday in the player's clan triggers an **inquiry pop-up** ("advisors suggest…"). Accepting it moves to `feastmod_event_location_menu` with `GameMenu.SwitchToMenu`.
  - AI clans host their own weddings, funerals and milestone birthdays, at most 4 at once, at no cost and with no pop-up.
  - Random, victory, prosperity and diplomatic feasts also start this way.
- **Guests attend natively:**
  - `EventAttendance.DecidesToAttend` decides by relation; the player's clan always comes.
  - `RouteToEvent` calls `party.SetMoveGoToSettlement(...)` at the invitation and again every day. The parties ride on the campaign roads, so our `PartyPresence` already shows them riding.
- **The hall:** `EventKeepPresenceBehavior` listens to `LocationCharactersAreReadyToSpawnEvent`. If `Settlement.CurrentSettlement` is a **town** with an event, it adds up to 12 attendees who are in the settlement to its `lordshall` as `npc_common` indoor wanderers.
  - Our world fires that same event when it fills a visit (`SettlementPeople.Populate`), so **arrived guests already appear in our hall.** They just stand there, with no seat, no tone and no talk.
  - Castles get nothing, because the mod checks `IsTown`.
- **1.5.7:** every game call it makes exists in the installed 1.5.7 DLLs (`SetMoveGoToSettlement(.., NavigationType, isTargetingThePort)`, `LocationCharactersAreReadyToSpawnEvent`, `SetPersonalRelation`, `RecentEventsMorale`, `AddIndoorWandererBehaviors`). It depends only on Native, SandBoxCore, Sandbox and StoryMode. It uses no Harmony.

## The design

**F1. Host by talk, not menu** (data only):
- Rows go in a FeastMod table, `ModuleData/ModMenuTalk/feastmod.tsv`, which ModMenuTalk reads after its own (mod-menus-as-talk, workstream 2).
- The speaker is the new `mod_steward` kind: the player's own hall steward or a governor. If neither is present, any `lord` speaker of the player's clan.

| option | line | how |
|---|---|---|
| `town_feast_host`, `castle_feast_host` | "Make ready a feast. Send out the invitations." | run (its own condition: owner, gold, cooldown) |
| `town_feast_cooldown`, `castle_feast_cooldown` | "Could we hold another feast?" | run (it answers with the days left) |
| `town_social_events`, `castle_social_events` | "I would hold a gathering in the hall." | menu (opens `feastmod_social_menu` over the world, which offers its 3 kinds; its own "Back to town" closes it) |

- `*_feast_status`, `feast_status_menu`, `feast_hall_menu` and `view_scheduled_events` are **not offered**: the hall itself replaces them (F3, F4).
- The proposal pop-up is left to `mod_popups_as_talk`. Its "Choose Location" switches to its own location menu, which `OpenWorldMenuView` shows over the world as a non-visit menu. This is a short native fallback, logged.

**F2. Criers and roads** (`compat_feastmod_cries`):
- Each hour we read both mods' event dictionaries by reflection (a private field on its behaviour, found with `AccessTools.Field`, and one log line if not found).
- When a new event appears, the crier calls it in the host realm's towns, in a tone per kind:
  - "Lord X bids the great of the realm to a feast at Y."
  - "The house of X mourns Z. Rites will be held at Y."
  - "X and Z are wed; the feast is at Y."
  - "X keeps his birthday at Y."
- When it ends: "The feast at Y is ended." This is for player-hosted events only, to keep the squares from repeating themselves.
- Guests ride on their own (FeastMod routes them). Each one rides under his own banner (`PartyPresence`), as usual. No new movement code.
- The pure rules (`FeastRules`) decide which kinds are cried, the text, and a limit of one cry per event start and one per end.

**F3. The hall gathering, shared with Bellum's B2 rally** (`compat_feastmod_hall`, using RoomLife's `town_events_feast`):
- `RoomLife` currently fills the lord's hall only for our own wedding feast. It gains a small provider list, `HallGatherings`. Each provider answers, for a settlement, with:
  - the kind (feast, wedding, funeral, birthday, rally);
  - the honoured pair at the high seat (the couple, the celebrant, or the claimant and their heir; for a funeral, no one: the high seat is left empty);
  - the extras' number and their poses.
- There are three providers:
  - our `TownEvents` wedding (unchanged);
  - FeastMod's events, read the same way as in F2;
  - **Bellum's B2 rally:** a rising whose rallied lords are in its leader's town makes that hall a council feast.
- **The real guests are in the hall already.** Native places lords who are in a settlement in its hall when the visit begins (`HeroAgentSpawnCampaignBehavior`, in castles too), and FeastMod's own listener does the same in towns. We don't touch their agents.
  - The generic extras (servants and townsfolk) make up the rest: the hall holds 14 people counting the guests (8 at a funeral, 10 at a rally), and never fewer than 4 extras (3 at a funeral), so it always reads as an occasion (`HallRules.Want`).
- **Tone:**
  - feast and wedding: cheer, applaud, listen, plus the hall's own musicians;
  - funeral: listen and bow, no cheering;
  - rally: listen and talk.
- **Castles:** FeastMod's listener skips castles, but native's hero spawn doesn't, so castle guests stand in the hall too. We add no code for castles.

**F4. Talking to a guest** (`compat_feastmod_talk`, dialogue only):
- A guest of an active event, met in the hall, offers one extra line in the native lord talk:
  - feast, wedding or birthday: "A cup with you, my lord." The guest answers by relation.
  - funeral: "My sorrow for your loss." A grave answer.
  - rally: "Your cause has my ear."
- This replaces FeastMod's "Mingle" menu: +1 relation, +2 if they share the player's culture, the same as its own numbers. It is given **once per guest per event** and saved in `KnowledgeBehavior.AskTimes` under the key `feast:{settlement}:{start}:{hero}`.
- The guest's answer line names the change in words ("You keep a generous hall."), not as a number.
- FeastMod's end-of-feast relation and renown rewards run as before. We add nothing to its numbers.

## What we don't do

- We don't hold guests in town. FeastMod re-routes them every day, and a guest who leaves early is a real outcome.
- We don't show FeastMod's status, hall or rest menus, and we don't add a time-speed jump ("Join the festivities" sets time speed 3).
- We don't patch anything. F1 is data, F2-F4 read FeastMod's state. Harmony isn't needed, so there's nothing to break when FeastMod updates.

## Switches (all 1 in the profile, inert without `FeastMod.SimpleFeastBehavior`)

`compat_feastmod` (master), `compat_feastmod_cries`, `compat_feastmod_hall`, `compat_feastmod_talk`. F1 has no switch of its own: its
rows are offered only when `mod_menus_as_talk` is on and FeastMod's options exist.

## Cost, risks, checks

- **Cost:** about 1 day. There are no new assets. There's an hourly reflection read of two small dictionaries (fewer than 10 events), off the frame path. RoomLife's hall gets one more check every 0.7 s.
- **Risk: F1 depends on mod-menus-as-talk** (branch `claude/mod-menus-as-talk`, not on main). The `feastmod.tsv` rows ship with this branch and are inert until that branch is merged. No code depends on it.
- **Risk: a guest standing in a hall that isn't loaded.** FeastMod adds the character to the location, and our hall shows it only when the pocket is loaded. RoomLife's pocket guard already covers our extras. The guests are native location characters, spawned and removed by `SettlementPeople`.
- **Risk: FeastMod's private field names change.** Each piece turns itself off with one log line, and the rest runs.
- **Checks:**
  - xUnit `FeastRulesTests`: kinds, cry texts, the cry-once rule, the toast rule, high-seat choice and tone.
  - `ModMenuTalkRulesTests` reads the new rows once that branch is merged.
  - A slot compile.
  - No game run (the user, 12-05: "build whole, no tests").

## State

Built 2026-12-06 on `claude/ws8-diplomacy-bellum`.

| Piece | Where |
|---|---|
| Pure rules | `Compat/FeastMod/FeastRules.cs`, `Alive/HallRules.cs` |
| Reading FeastMod, cries, steward speaker | `Compat/FeastMod/FeastModCompat.cs` |
| Provider registry | `Alive/HallGatherings.cs` |
| Toast dialogue | `Alive/HallToast.cs` (one switch, `compat_feastmod_talk`, for FeastMod's guests and Bellum's rally) |
| Hall providers | `RoomLife` now asks the registry. Bellum registers `BellumCompat.HallOf` for its rally. |
| Talk table | `ModuleData/ModMenuTalk/feastmod.tsv` |

Proof so far:
- xUnit `FeastRulesTests` passes, 14 tests, together with the Diplomacy and Bellum rules (48 in all).
- `check_settings_profile` reports 0 problems.

Not checked:
- No game run.
- That a castle's lord's hall is shown as an interior in our world.
- That FeastMod's private field names hold in its future versions.
