# No-menu sweep: the hail, the hunt, the board (audit 1201 item 13)

Owner: medieval-research lane. Source: the audit's item 13 (THI-4, THI-4-M1, THI-5) and the user's rule of 2026-12-01, "I don't want
any menus except dialogue menus" (memory no-menus-but-dialogue-1201). Camp stays with army-movement-build and incidents stay with
things-todo-wild. Status: designed 2026-12-02; built at 0 one piece at a time (see each switch).

## 1. The player moments
- **Hail:** I ride up to a caravan, hail its master and we talk: news of the markets, a trade, or I wish him well. When the talk ends
  the caravan rolls on and so do I. No menu comes up over the road, and the world doesn't stall for a third of a second.
- **Hunt:** I meet two huntsmen and a dog in the wood and ask, on foot, to ride along. The huntsman answers me himself. If they
  already have a deer down, he gives me a share for carrying it. If not, they lead off to look for game while I follow, and I
  hear from them when they turn for home.
- **Board:** at the gate I stop at the notice board, and a man standing by it reads me the sheets, one line each. I ask about the
  one I want, and he tells me where the giver is. It goes on my map.

Pillars: people with routines; systems shown in the world.

## 2. What is there now (native and ours, read 2026-12-02)
- **Hail** (`Party/PartyHail.Meet`): native `EncounterManager.StartPartyEncounter`, which opens the menu `encounter_meeting`. Its
  init (`EncounterGameMenuBehavior.game_menu_encounter_meeting_on_init`, decompiled 1.5.6) runs `PlayerEncounter.DoMeeting()`,
  which starts the meeting talk that `OpenWorldConversations` holds in the world. After the talk,
  `OpenWorldConversations` refreshes the menu, and the init runs again:
  - if `PlayerEncounter.LeaveEncounter` is set, the encounter is `Finish()`ed;
  - otherwise it runs `PlayerEncounter.StartBattle()` and opens the "encounter" menu, even for a party at peace.

  Native's caravan talk (`CaravansCampaignBehavior`) already holds every choice the menu offers: trade, rumours of the markets,
  "Hand over your goods, or die!" (which applies `BeHostileAction`), and "Carry on, then. Farewell.", which sets
  `LeaveEncounter`. A talk closed any other way (Escape, "Never mind", or the end of a trade) leaves the player in the
  encounter menu. That is the menu the user met (play log 22:10:54, `encounter_meeting`, then a 211.9 ms frame).
- **Hunt** (`Wildlife/Hunters.JoinHuntHandler`): "Ask to join the hunt" calls `AskToJoin`, then shows `InformationManager.ShowInquiry`
  (a popup). After that, a joined hunt behaves as before:
  - It wanders through the woods every 20 s and logs nothing.
  - It looks for game only within 300 m.
  - It shares only after a kill made after the join.
  - It says goodbye only when it turns for home.

  The user joined after the kill (22:19:15 "take a deer", 22:22:59 "joins") and saw nothing for five minutes (THI-5).
- **Board** (`Alive/NoticeBoards.Read`): `MBInformationManager.ShowMultiSelectionInquiry`, a popup listing the notices,
  proclamations and place sheets, from which one is chosen.

## 3. The change (each piece behind its own switch, default 0)
### 3.1 `hail_no_menu` (Party/PartyHail)
- While a hail of a party at peace is open, the `encounter_meeting` menu is kept unseen. This uses the existing hidden-menu hook,
  `SettlementPresence.IsHiddenVisitMenu`.
- When the talk ends, just before `OpenWorldConversations` refreshes the menu, the pure rule `HailRules.Leave` is applied. It sets
  `PlayerEncounter.LeaveEncounter = true` when all of these hold: the encounter is still open on the hailed party; no battle has
  started; the party is still at peace with the player (no hostile choice was taken); and the player is not leaving anyway. The
  init then `Finish()`es the encounter: the caravan goes on, and so does the player.
- A hostile choice in the talk ("Hand over your goods...") stays native: war or hostility, then the fight in place. Confronting a
  party at war is unchanged.

### 3.2 `hunt_talk` (Wildlife/Hunters + Wildlife/HuntTalk)
- "Ask to join the hunt" starts a talk with that hunter (`OpenWorldConversations.StartTalk`) instead of the popup. His opening line
  (on "start", priority 1100, only for an agent of the current hunt) is `AskToJoin`'s answer. The player's choices are:
  - "I'll ride with you." This joins: the same `AskToJoin` path, with `HuntsJoined` counted.
  - "Another time."

  When he refuses ("my lord's chase"), the only choice is to leave.
- **Joined after a kill** (`Kills >= 1` at the moment of joining): the line becomes "You're late, but there's a beast down. Help
  carry it and you'll have your share." The share is given (`Share`), and the hunt carries on looking for its second beast.
- **A joined hunt goes on visibly:**
  - It looks for game up to 600 m away (not 300).
  - It stops drifting at random and walks towards the best ground in reach.
  - If 180 s pass with no game found, the master says "The wood's empty today. We'll try the far side tomorrow." and the hunt turns
    for home (`Farewell`: thanks, relation, scouting).

  Pure rules in `HuntJoinRules` (xUnit): the opening line's kind (late, refused, welcome), the search radius, and when to give up.

### 3.3 `board_talk` (Alive/NoticeBoards + Alive/BoardTalk)
- "Read the notices" picks a reader: the nearest person within 25 m of the board who is not hostile, not the player, not in a
  talk, and not a child. The town's own people are preferred, then the gate's guards. The player talks to him.
  - His opening line: "Can't make out the hand? I'll read them for you." He then gives a short summary of what is pinned up:
    how many sheets, and the realm's proclamations told as news.
  - Each notice and each place sheet becomes one player line, "What's this one: {title}?". His answer says who gives it and where.
    Choosing it "takes it down" (`Choose` / `ChooseSheet`, so the map pin and the chime are as before).
  - At most 6 lines are offered, the freshest first, then "That's all, thanks."
- **When nobody is within 25 m** (at night, or on an empty road), the player reads the board himself. The sheets appear as plain
  lines in the message log, never a popup, and none is taken down. The last line reads "Find someone to read you the details."

  Pure rules in `BoardTalkRules` (xUnit): the reader is chosen by distance and kind; what is offered and in what order; the cap; the
  fallback.

## 4. Cost
- **Hail:** 0.5 day. No new work each frame: one check when a talk ends and one when a menu opens. It also removes the encounter
  menu's ~340 ms close (D120).
- **Hunt:** 1 day. The hunt's 0.5 s think is unchanged; the larger search radius doubles one loop over the groups, which is
  around 40.
- **Board:** 1.5 days. Choosing a reader is a nearest-agent scan, once per use.
- No new assets and no new memory.

## 5. Proof plan
- xUnit for each rules class. Then a slot compile and harmonycheck.
- One load in the next batch that answers several questions:
  - `play:hail` (step 1, with hail_no_menu): hail a peaceful party, close the talk with no choice (as Escape does). There must be no "encounter" menu afterwards, the
    encounter must be gone, and no frame over 100 ms. The off arm must land in the menu.
  - `play:things_joinhunt`: find the hunt, talk to a hunter, choose "I'll ride with you." Then check the share or the drive, and the
    farewell line.
  - `play:things_board` (with board_talk): walk to the board and use it. A reader must talk, a notice is chosen, and the pin is on the map.

## 6. Risks
- **Hail:** a quest's own encounter talk (an escort's caravan, a quest party) may rely on the menu that follows. Hence: only parties
  at peace that we hailed ourselves, and never one with a quest's map event. A caravan trade ends in `caravan_pretalk`, so it still
  returns to the talk.
- **Hunt:** hunters may be troops without a dialogue line of their own (THI-5-M1, militia crossbowmen). Our "start" line takes
  priority over theirs.
- **Board:** no reader at night, which is right for the period but is a fallback. A guard as the reader must not be inside an
  arrest talk; the reader scan skips agents in a talk.

## 7. Not checked
Everything in game. This is a design until the run words pass.
