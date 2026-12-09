# R-151 The evening at camp: your men and companions as people

- **Owner:** army-movement-build.
- **Branch:** `claude/r-151-camp-life`, on `claude/valley-combined-1201`.
- **Brief:** R-151 in the shared notes' `roadmap/BRIEF_R147_ALIVE.md`.
- **Switches:** `camp_life_fire` and `companion_requests`, both 0 until proven.

## Player moment
"I make camp as the sun goes down. My men sit round the fires; one takes out a vielle and plays, the others cheer.
Later Ulvard walks over from his fire: 'A word, captain? We're a day from Sargot, where I grew up...'"

A bad night reads differently. Two men are on their feet shouting over the last of the bread. Or the sentries drag
back a man who tried to slip away, and he is brought to you to answer for it.

**Pillar:** people with routines, and systems shown in the world. Morale, food, pay and wounds stop being numbers in a
menu: the player sees them at the fire.

## What already ships (not rebuilt)
- `camp_pitch` and `camp_life` (PlayerCamp):
  - tents, fires and bedrolls;
  - sentries with torches;
  - men sitting at the fires on native floor-sit clips.
- `campfire` (Campfire): "Sit by the fire", on the camp's wait menu, opens a talk with one or two companions. They talk
  about their backstory and the last deed.
- `banter`, `banter_more` and `alive_deeds`: companions remark on the march, and the record of deeds.

## What's new
### 1. The evening (`camp_life_fire`)
Today the camp is a wait menu: a night passes in a few seconds, so nothing at the fire can be seen.

With the switch on, pressing the rest key [T] in open country between 17:00 and 03:00 makes camp without the menu.
- **The evening:** the camp is pitched as before, time runs at its normal pace, and the evening plays out in the world.
- **[T] again:** sleep, which is the native wait menu with fast time, as before. The camp stays up.
- **Breaking camp:** riding or walking more than 60 m from the camp's middle breaks it. So does a hostile party within
  CampRest's threat range.
- **By day:** [T] does what it does today.
- **The hint:** after the evening's event, and the companion's talk if there is one, a hint names the key: "[T] sleep".

### 2. Tonight's event (`camp_life_fire`)
About 20 s after the men reach the fires, one event plays at the fire nearest the player.
- **How it is chosen:** `CampEveningRules.Pick` uses the party's morale, food, pay, wounds and last deeds.
- **No repeats:** it never repeats last night's event.

**Song**
- *When:* morale 55 or more (weight 2), +1 for a victory within 2 days.
- *Seen and heard:*
  - a man sits with an instrument of the party's culture (native tavern instrument prefab and seated play clip);
  - he plays a native tavern track;
  - the others cheer (Victory voice).
- *Outcome:* morale +3.

**Story**
- *When:* always (weight 1).
- *Seen and heard:* the veteran, the party's highest-tier man, stands at the fire. The others cheer at the end (Victory
  voice).
- *Outcome:* morale +1.

**Quarrel**
- *When:* morale under 45, food under 1.5 days, or wages unpaid (weight 2, +1 for each).
- *Seen and heard:* two men on their feet, facing each other, yelling (Yell voice). Walk within 4 m and they turn to
  you for a dialogue.
- *Outcome, by the dialogue:*
  - split the rations: morale +1;
  - extra watch for both: morale -1, and the quarrel stops;
  - left alone: morale -2.

**Deserter caught**
- *When:* morale under 30 and 8 or more men (weight 3).
- *Seen and heard:* two sentries bring a man in from the dark to the player, for a dialogue with him.
- *Outcome, by the dialogue:*
  - let him go: one man lost, morale +1;
  - flog him: morale -2, and nobody else tries for 3 nights;
  - a second chance: morale +1.

**The surgeon's night**
- *When:* a quarter or more of the party wounded (weight 2).
- *Seen and heard:*
  - the wounded lie by the fire with others kneeling by them;
  - now and then a Pain voice;
  - with `camp_medic_tent` on, R-143's medic tent.
- *Outcome:* none; it is a mood.

**At dawn:** if food is under a day and the camp is within 300 m of water, men come back with fish.
- native `fish`, one per 10 men (at least 1);
- a line naming who caught it.

### 3. A companion comes to talk (`companion_requests`)
**How often:** at most once a night, and each companion at most once in 5 days.

**How it plays:** one companion gets up from the fire, walks to the player and opens a conversation. If the player
walks more than 15 m away, or 25 s pass, the talk is dropped.

**Choosing the topic:** `CompanionRequestRules.Pick` picks it from the companion's traits and history and from the
party's state.

**Pay**
- *When:* wages unpaid. A companion with Generosity under 0 or Calculating over 0 asks first.
- *Line:* "The men haven't seen their pay."
- *Answers:*
  - pay him now: 100 denars, relation +1;
  - "soon": a promise. If wages are still unpaid in 3 days, relation -2.

**Food**
- *When:* under a day of food.
- *Line:* "We're on the last of it."
- *Answers:*
  - "we'll buy at the next market": a promise, 3 days;
  - "tighten belts": relation -1 if his Generosity is over 0.

**A deed he disliked**
- *When:* a raid or execution within 3 days, and Mercy over 0 or Honor over 0.
- *Line:* "I didn't like what we did at {PLACE}."
- *Answers:*
  - "it had to be done": relation -1;
  - "you're right": relation +1.

**Thanks**
- *When:* a victory within 2 days, and Valor over 0 or relation 20 or more.
- *Line:* "That was a fight. Glad I rode with you."
- *Outcome:* relation +1.

**Home**
- *When:* the companion's birthplace is within about a day's ride, and he hasn't visited it with the player in 30
  days.
- *Line:* "We're near {TOWN}, where I grew up. Could we pass through?"
- *Answers:*
  - yes: a promise. Entering the town within 3 days gives relation +3 and a line there; breaking it gives relation -1;
  - "not now".

Every exchange is native conversation lines, added the way Campfire adds its own: dialogue only, no menus.

### 4. Native incidents at the fire (`camp_incidents`, built, not yet run)
The user, 12-01 21:1x: native's random events, which are popups, are to be made real in the world. This is the R-151
share: 30 incidents of things-todo-wild's `roadmap/R147_INCIDENTS_TABLE.md` ("The split"). It needs `camp_life_fire`
(the evening) and `incidents_in_world` (the router) on.

**How native does it** (decompiled, 1.5.6, `IncidentManager`):
- An incident's **type** (`TypeId`) is separate from its **trigger** (LeavingVillage, LeavingBattle, a wait...).
- `TryInvokeIncident(trigger)` needs the global cooldown past (`_lastGlobalIncidentCooldown`, 8-15 days, and 8-15 days
  into a new game), then picks at random among incidents off their own cooldown, with the trigger, whose
  `CanIncidentBeInvoked()` holds (it also sets the text variables). The private `InvokeIncident` sets
  `MapState.NextIncident`.
- `InvokeOption(i)` runs an option's effects and consequence, then `IncidentResolved`, which starts the incident's own
  cooldown and the global one. **Only resolving starts the global cooldown.**

**The design (as built):**
1. **Routing is things-todo-wild's router** (`PhysicalIncidents.Route`, branch `claude/r-147-incident-router`).
   `CampIncidents` (a campaign behaviour) registers the 30 ids **by id**, never by type: by type it would catch R-147's
   rows (swaggering_shield_brothers, DreamsSongsAndSigns, love_marriage), and spoiled_food_supplies is FoodConsumption.
   Routes are cleared at every campaign start, so it registers at session launch (and on the hourly tick if the switch was
   turned on in play). The handler takes an incident only with `camp_life_fire` on too.
2. **The hold:** one incident at a time (`IncidentHold`); a newer one displaces it, and the displaced one is resolved
   unseen (`resolve(-1)`: its cooldown, no effect). One held 2 days without an evening is resolved unseen. While one is
   held, the router keeps native's global cooldown 2.1 days ahead for every taker (`Logic.IncidentHold`, 3dd12b01):
   otherwise native, which starts it only on resolution, would roll again at every village left. Resolving sets native's own 8-15 days. Nothing is saved; a hold
   lost to a load is never resolved, and native may roll it again.
3. **The evening:** a held incident takes the place of the rules' event (`Event.Incident`, never picked by weight).
   At the fire native's `CanIncidentBeInvoked()` is checked again; one that no longer fits is resolved unseen.
4. **The scene** (`CampIncidentRules.Cast` per row): *One* (a man stands at the fire), *Two* (two men face to face,
   yelling and arguing, as the quarrel), *Group* (three men side by side), *Sick* (one man stands, the sitting men cry out
   in pain). The speaker is the highest-tier man among the six nearest the fire (the sergeant, the veteran). After 8 s he
   calls "Captain! A word" and walks to the player, the others behind him.
5. **The dialogue:** the speaker's opening line (our words, one per row, in `CampIncidentRules`); the player's lines
   are native's option texts, with native's variables set again by its own condition right before them. The choice is
   applied after the talk closes: `resolve(i)` runs native's effects and cooldowns, and up to two of the texts it
   returns are the speaker's last lines. Never heard (the player doesn't come within 150 s, the camp breaks, the mission
   ends): resolved unseen.

**Rules and tests:** `CampIncidentRules` (the 30 ids, rows, casts, the hold) in `CampIncidentRulesTests`.

**Test word:** `play:camp_evening` with `camp_incidents`. Native's roll is the one step stood in for (its global cooldown
keeps it 8-15 days away in a test): the first of the 30 whose native condition holds is offered through the router as
native's prefix does; the hold, the fire, the dialogue and native's option are the real path.

**Cut list (follow-ups):**
- The post-battle rows (K5, `Row.Field`) are played at the next evening's fire, not on the field before you ride off.
- The hermit (saint_of_the_woods) and the holy sisters (servants_of_mercy) are told of by one of your men; the
  strangers themselves wait for R-134's robed outfits.
- purebred_horse's mule, the cask, the vial and the map are not shown as props.
- The speaker is not the troop native's condition named (its text variables); it is the highest-tier man.

**Cost:** about a day. **Switch:** `camp_incidents` (0).

## Rules (game-free, xUnit)
- `CampEveningRules`: `IsEvening(hour)`, `Pick(Night)` (weights as above, seeded by the day and the party),
  `FishAtDawn` and `Outcome`.
- `CompanionRequestRules`: `Pick(Companion[], PartyState)`, the 5-day spacing, and keeping promises.

## Cost and budget
**About 4 lane-days:**
- rules and tests: 0.5
- the evening flow: 0.5
- the events: 1.5
- companion requests: 1
- the test word and look: 0.5

**Frames:** everything ticks once a second, and only while the camp is up. The target is under 0.05 ms a frame on
average, with no allocation in steady state.

**Memory:** one sound event and one instrument prefab while a song plays.

## Test (unforced)
**Test word `play:camp_evening`:**
- start at 18:00;
- ride out of town into open country;
- press [T] through the key's own path.

**What to read:**
- the camp is made without the menu;
- tonight's event, and why it was picked;
- the companion's walk and the conversation, and the first answer taken;
- the camp breaks when the party rides on.

**Pair:** `camp_life_fire` 0 vs 1, with frames.

**Pictures:** the song at the fire from eye height, and the companion walking up.

## Risks
- **Conversation with a non-hero** (the deserter, the quarrelling men). OpenWorldConversations has to accept a troop
  agent.
  - *Retired by:* reading `StartTalk` before building.
  - *Fallback:* the answers go through the companion nearest.
- **The instrument on a soldier.** Native's musicians are animation points that make an item visible.
  - *Retired by:* attaching the instrument prefab to the hand bone in the test word and looking at it.
  - *Fallback:* the song is a singer standing with no instrument. That's still a native clip and the native track.
- **Changing what [T] does in the evening** touches the camp's flow (PlayerCamp's pitched state). It sits behind the
  switch, and the off arm must show the camp exactly as today.

## Cut list
- **Gambling:** there is no native dice clip or prop.
- **Voiced camp talk:** that's R-94's lane, and `ambient_talk` is 0. A camp situation for it is a follow-up for that
  lane.
- **A brother or sister from the companion's backstory:** native backstories don't name kin, so "Home" stands in.
