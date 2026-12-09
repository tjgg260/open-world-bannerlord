# R-150 Consequences people talk about (`deeds_spoken`, 0)

Owner: medieval-research lane. Brief: shared notes `roadmap/BRIEF_R147_ALIVE.md` (R-150). Status: built 2026-12-01 at 0 (keeper, prices, guard, the R-148 API); offline tests and a clean slot compile (ca633dab, harmonycheck: the price postfix applied); no run yet.

## 1. The player moment

"The day after I cleared the bandits at the ford, the tavern keeper in the next village looks up and says 'You're the one who
cleared the ford. This one's on me', and puts a cup in front of me. A week after I robbed a merchant on the Epicrotea road, the
guard at Epicrotea's gate steps into my way and asks where I'm going and what I carry."

Pillar: **systems shown in the world** (and people with routines). The player meets the knowledge layer through a person who
speaks to them, a cup, a price and a guard in the way. Nothing new is shown in a menu.

## 2. What exists (so this is wiring, not a new system)

- `Companions/Deeds`: every player deed (fight won or lost, raid, execution, help on the road, contest, job, crime) becomes a
  Knowledge fact (`FactKind.Deed`, `AboutPlayer`) under `alive_deeds` (shipped 1). Named from renown 150, else "a stranger".
- The knowledge layer (`Knowledge/KnowledgeBehavior.Add`): a fact is held by the settlements within 25 map units that can see it
  (R-92 line of sight) and the parties in sight; it travels at the carriers' pace (110 units a day, couriers, rumours).
- `Society/Law`: a crime is a crime only when someone other than the victim sees it (30 m, clear line); only then a `Crime` deed.
- Ambient talk (R-94) already speaks deed facts in the town as voiced frames; the bard sings them (TavernExtras).
- `Society/Recognition`: whether a person knows the player's face (fame, familiarity, disguise).

What is missing is the **read-back**: nothing a person *does to the player* depends on what their town has heard.

## 3. The change

### 3.1 Deeds carry their meaning (data, save-safe)
A deed fact gets three plain JSON fields (old saves read them as empty): `Deed` (the DeedKind name), `Named` (told with the
player's name), `Against` (the faction id of the other side: the beaten party's realm, the raided village's, the victim's town's).
`Deeds.Spread` fills them under `deeds_spoken`.

**Witnesses matter.** Today `Deeds.Spread` puts the nearest settlement as the deed's place, and the store makes the place a holder,
however far it is. Under `deeds_spoken` the place is a holder only when it is within the witness range (25 units) of the deed;
otherwise the fact is held only by the parties that saw it (the bandits who fled, a caravan passing). A deed nobody saw spreads
nothing. A Law crime is already a deed only when witnessed.

### 3.2 Standing: what a place thinks of you (pure rules, `Sim/DeedStandingRules`, xUnit)
For one settlement: every deed fact it holds, each with a tone, a weight and whether it is put on *this* player.
- **Tone** by kind, seen from the place's realm: a fight won +1 (against this realm -1.5); help on the road +1; a job +1; a
  contest +0.5; a raid -2 on this realm, -0.5 elsewhere (people fear raiders); an execution -1; a crime -1.5 (-2 on this realm);
  a fight lost 0 (talked of, no tone).
- **Weight**: half-life 10 days from when the place heard it; regional news x1.3; a distorted telling x0.6.
- **Put on the player**: a named deed always; "a stranger" only when the speaker recognises them (Recognition's chance, rolled
  once per person per day, so the same person does not flip-flop).
- **Standing** = tanh(sum / 3), in -1..1. The deed it will speak of: the one with the largest |tone x weight| put on the player.

### 3.3 What the player notices
1. **What people say** (dialogue only). A tavern keeper, a merchant, an innkeeper, and on the street a townsman you talk to,
   open with your best-known deed when it is strong enough (|tone x weight| >= 0.5): good ("You're the one who cleared the
   ford. This one's on me": the keeper gives one native `beer` or `wine`, once per town per deed) or bad ("I know your face. Coin
   first, then we'll talk"). Once per person per deed; text lines in native conversation (no new voice needed). One line per
   kind and tone, about 6 to 8 variants each, period-plain, no modern turns.
2. **Prices**: buying and selling in that town shift by -4 % x standing for buying (a good name pays less) and +4 % x standing
   for selling, never past 5 %. Native trade model, a postfix; the standing is cached per town per campaign hour, so the price
   path costs one dictionary read.
3. **Guards' suspicion** (`Society/Law.WatchName`, every 10 s on a settlement's ground): a town whose standing is -0.35 or worse
   *and* that puts a crime or raid on the player sends the nearest guard who sees them (20 m) to stop them: Law's arrest walk-up
   with a new reason, Questioned, and its own lines (the town's best-known crime or raid in his mouth). The player answers:
   "only passing through" (believed at 0.3 + Charm / 300, at most 0.9; Charm XP either way; not believed = +5 crime), pays a
   20-denar toll, or says "out of my way" (+5 crime, no fight). Walking out of the talk is pushing past. Once a day a town; never
   past the arrest line (crime 30: that is the arrest's case).
4. **Greetings (R-148 reads it)**: `DeedsSpoken.Standing(settlementId)` and `DeedsSpoken.Spoken(settlementId)` (the deed a person
   there would mention) as a public API, for R-148's nods, bows, stares and children.

### 3.4 Cost
Nothing per frame. Standing is computed when a conversation starts, a trade opens or the gate check runs (one walk over the
facts the town holds, at most 800 facts, campaign tick only), and cached per town per hour. Memory: one small dictionary.

## 4. Proof plan
- xUnit: tones and realm flips, decay, attribution (named vs stranger), standing bounds, the price factor's clamp, which deed is
  spoken, once-per-deed and once-a-day rules, the witness range rule.
- The run word `play:deeds_spoken` (Tests/AutoTestThingsDeedsSpoken.cs; deeds_spoken by a battle_settings.txt run file per arm):
  a named Victory is made just outside the start town's gate as OnPlayerBattleEnd makes it (forced: the fight itself is other
  words'), the town must hear it (the witness rule), the player goes in by the tavern's door with the use key, and the keeper's
  first line is the deed; "Aye, that was me." gives a cup; a second talk does not repeat it; the town's buying price, asked of
  the game's own price model, is lower. Off arm (`deeds_spoken=0`): must fail at the town hearing it. Cut from this word: the
  gate guard's questioning (it needs a bad name and a guard in sight; the next word) and the day's ride to a far town.
- A deed made news clears every town's cached opinion (DeedsSpoken.Forget), so a fight won at the gate is known in the tavern
  the same hour.

## 5. Risks
- **Repetition:** the same keeper saying the same line each visit reads as fake; hence once per person per deed and the variants.
- **Wrong blame:** a "stranger" deed put on the player by someone who never saw them. Recognition's roll guards it.
- **Prices touch the economy:** clamp 5 %; the trade AI is untouched (only the player's trades).

## 6. Not checked
Everything in game: this is a design until the run word passes.
