# R-160 Living letters: a companion carries your letter (design, 2026-12-02)

Owner: r160-living-letters (designed by r137-route-a). Switch `living_letters` (0). Branch `claude/r-160-living-letters`.

## State (2026-12-02)
Built, behind the switch; not yet run in the game.
- **In:** giving the letter by talk (to whom, what it says, the cost and the days she expects to be away); her own party with up
  to two of your mounted men; the ride after a moving recipient; the five letters (goodwill, news, ride with me, meet me,
  home); the answer decided at the reading and told only when you ask her; meeting her on the road (ride on, or give it
  back); falling in again; capture by the native battle, with news that names her and her captor; walking back if she got
  away; the load rules.
- **First run (20261202_202214, vc17 things, FAIL):** the talk gave the letter and she led her party with two escorts, but
  she never rode. Two causes, both fixed since: she was sent to the gate of a port town she already stood at and "arrival"
  was measured to the town's centre 6 units away; and her riders were spawned the no-pop-in way, out of sight only. Now she
  arrives at the gate, her own rider and her escort's go over from your column to hers where they stand
  (`PartyPresence.HandOver`) and back again when she falls in, a letter is never handed over within an hour of setting
  out, and she no longer joins a passing fight (`Witnesses`).
- **From Nuntius 0.1.3's source (the user's upload, 12-02; FrannCC's permission):**
  - Taken: its pairing of native's reading clip (`anim_reader`, action `act_reader`) and native's `carry_scroll` prop for a
    letter. She holds the scroll in her off hand while she tells the answer (`LetterDialogue.ShowScroll`), put away when the
    talk ends. Done with the agent's own calls, as the town crier's book, not Nuntius's raw-skeleton method: the engine
    drives agent skeletons itself (memory anim-clip-traps), and Nuntius re-applies the clip every tick to hold it.
  - Open: native has `act_reader` only in the action set `as_human_hideout_bandit`, so the pose does not play for a
    companion yet. It needs the action added to our people's action sets (the animation lane's file).
  - Not taken: its escort picker (the party screen is a menu; ours picks up to two mounted men by rule), and its
    `LordPartyComponent` courier party (ours leads a `CustomPartyComponent` party, which run 20261202_202214 showed works
    and which takes no clan party slot).
  - Already ours in another form: escort losses and survivors (her party's roster, wounded included, comes back with her).
  - Its regression list maps to `play:things_letters`: delivery outside and inside a settlement (the test's lord is where
    he is; both paths share one arrival rule), the scroll shown and put away, escort and saving.
- **Cut for now (the cut list's first item):** the visible reading within 300 m of the player.
- **Not built:** the AI Influence letter branch (section 6), and a walk-up on foot. She rides up and keeps beside your party,
  and a corner line says she waits to speak with you.
- **Code:** `Knowledge/Couriers.Bearer.cs` (the errand), `Knowledge/Bearers.cs` (her party), `Knowledge/LetterDialogue.cs`
  (the talk), `Knowledge/LetterRules.cs` (pure rules; `LetterRulesTests`), `Tests/AutoTestThingsLetters.cs` (the run word).

The concept is from Nuntius: Living Letters (Nexus 13463) by FrannCC. The user, 12-02: "Shall we just incorporate this
concept - we have permission". We build the concept on our own systems and use no Nuntius code or assets. FrannCC is
credited in the README and the credits.

## Delta 2026-12-06: anyone can carry it

The user, 12-06: "I want to be able to send anyone as a nuntius". The relay's brief adds: own people, hired locals, and a lord's
or notable's man. The bearer you choose sets the cost, the speed and the risk. You choose by talking to the person, never through
a menu. Everyone you send is seen leaving and arriving on the roads. Each kind of bearer has its own way of being lost.

**Player moment:** "In Sargot's tavern I give a boy three denars to run my letter to the reeve at Ortysia. He is gone before
I finish my cup. Another time, with war on the roads, I hand it to my oldest spearman, Hardred. He takes a comrade, and two
days later the pair walk back into camp with the answer. A Battanian runner I hired once sold my letter at the first
crossroads: the lord's answer was that he had heard my plans from someone else."

**The bearers.** All of them go through one errand: `Errand.Bearer` for a hero, and the new `BearerKind`, `BearerName` and
`BearerTroop` fields for the rest, saved with the knowledge store. They are picked in one place, `LetterRules.Bearer(kind, ...)`,
which gives the cost, pace, risk and loss for each kind.

| Bearer | Asked where (hub) | On the road | Cost | Pace | Risk | When lost |
|---|---|---|---|---|---|---|
| Companion (shipped) | `hero_main_options` | she leads, with up to 2 of your riders | LetterCost | mounted | the shipped intercept rule | native captivity of her; ransom or rescue; the news names her |
| Your soldier | talking to the man himself if our column's men can be addressed, else "Pick a man to carry a letter" to any companion | he and one comrade, taken from your roster; named for the trip (the culture's name list) and the name kept on the errand | half LetterCost (his provisions) | his troop's own: a footman is slow | intercept chance halved (armed men) | the pair are beaten and taken into the captor's prisoner roster (native); the news names "Hardred, your spearman"; if freed, they come back to your roster |
| A runner | a young townsman, or the innkeeper ("I can find you a runner"), in `town_or_village_player` / `tavernkeeper_talk` | one rider of the town's culture (a townsman on a horse) | 3 denars plus 1 per day away | fastest: x1.3 | robbed: the shipped intercept chance, but bandits too; **bribed:** 8% base, 20% when the recipient's realm is at war with a realm the road crosses | robbed: the letter is lost and the runner is not seen again. Bribed: it arrives late, with the answer "I heard it already, from another" (no relation gain), and a fact for the enemy realm |
| A village boy | `town_or_village_player` in a village (a young villager) | on foot, alone | 1-2 denars | slow; **local only:** recipients within 2 days | rarely stopped: a quarter of the intercept chance; never bribed | runs home: the letter is lost; the news is "the boy came back crying" |
| A pilgrim or monk | `cwe_alive_pilgrim` | on foot, alone | alms, 5 denars | slow; **to a settlement only,** on his way | bandits only: lords let pilgrims pass | robbed; he walks on, and the letter is lost |
| A caravan | `caravan_talk` | no new party: the letter rides with the caravan | 10 denars | the caravan's own; **only to a recipient in or bound for that caravan's next town** | the caravan's own (native raids) | lost with the caravan; the news names the raider |
| A lord's or notable's man | `hero_main_options` (a lord, relation 5 or more), or a notable | one mounted troop of his culture under **his** banner | a favour: -1 relation with a lord, a notable's goodwill spent (relation -2) | mounted | stopped only by **his** enemies, not yours | native captivity of the troop; the lord hears of it (no relation change) |

- **Arrival and the answer:**
  - A hired bearer, a soldier or a lord's man rides back up to the player, the way the companion does now.
  - You talk to the rider himself: a `start` line on an agent whose party is the bearer party ("My lord, an answer from
    Garios."). The answer is the shipped `LetterRules.Answer`.
  - After that, a soldier goes back to the roster, and a runner or a lord's man rides off home and is removed out of sight.
  - Caravans, pilgrims and boys don't come back. The answer returns by the shipped nameless rider, the existing `messengers`
    path.
- **Shown on the roads:** every new bearer except the caravan is a real party, which `PartyPresence` spawns. The runner, the
  boy and the pilgrim go on foot or as single riders, and the lord's man rides under his lord's banner. The caravan already
  shows.
- **The pool for Diplomacy envoys (D2):** `Couriers.SendEnvoy` takes its bearer from the same rules. The default is a lord's
  man of the player's realm, or else a soldier, both under the white banner. It never takes a companion unasked.
- **Rules (pure, tested):** for each kind, the cost, pace and intercept factor, the bribe chance, the reach limits (the boy's
  two days, the pilgrim's and the caravan's settlement-only reach), and each kind's loss outcome and news text.
- **Switch:** `living_letters_any_bearer` (1; it needs `living_letters`). At 0, only companions carry, as now.
- **Cost:** about 2.5 days.
  - Rules and tests: 0.5.
  - The heroless bearer party and its soldier hand-over and return: 1.
  - The six dialogue entry points and the talk with the rider on return: 0.5.
  - The caravan carry and the envoy pool: 0.5.
- **Risks:**
  - Talking to the soldiers of our column may not exist. If so, a companion picks the man, which is still talk with a person.
  - A heroless bearer's own talk on return needs the rider's agent to be found by its party. PartyPresence knows its riders.
  - Bribery must read as a story, not as a random loss: the answer always says so.
- **Cut order:** the caravan carry first, then the pilgrim, then the boy's crying news.
- **State (built 12-06, branch claude/ws8-diplomacy-bellum; ON with `living_letters` itself turned ON):**
  - Code: `LetterRules.Bearers.cs` (the rules), `Couriers.Hired.cs` (the errand), `Bearers.RaiseHired`, the five talk entries
    in `LetterDialogue` (a companion's "Pick one of the men", a lord's or notable's "lend me one of your men", the
    innkeeper's runner, a townsman or a villager's boy at `town_or_village_player`, a pilgrim on the road).
  - A heroless bearer back with the answer is hailed like any party; the talk opens with his answer (a `start` line on
    his encounter party). He falls in (soldiers) or rides off home two hours later, once the encounter is over.
  - **Cut:** the caravan carry, as the cut order said. Talking to a soldier of the column himself: a companion picks the
    man. The envoy pool names Diplomacy's envoy as a friendly lord's man of the player's realm (no favour asked), else
    "one of your men"; it does not take soldiers from the roster.
  - Not checked: any game run (the user, 12-05: no test runs). `NameGenerator.GenerateFirstNameForPlayer` for a soldier's
    name, the hail's encounter talk with a heroless party of the player's own clan, and pilgrims' cover against bandits only
    are unproven in play.

### AI Influence's letters carried (the relay, 12-06; switch `living_letters_aii`, 1; only when AI Influence is loaded)

The user, 12-06: "I've already had approval". AI Influence's author agreed to our deeper integration, so we may hook its own
letter path, not only the public API (v7). Each hook is found at run time, and each has a fallback.

**How AI Influence 7.1.3 handles letters.**
- `AIInfluence.dll` is obfuscated: ilspycmd fails ("Illegal tables in compressed metadata stream"). The .NET runtime reads it,
  though. `Assembly.ReflectionOnlyLoadFrom` executes nothing and reads every type, signature and method body.
- **Type names are kept; member names are scrambled.** `NPCInitiativeSystem`, `PendingPlayerLetter`, `PlayerMessengerRequest`,
  `NPCInitiativeRequest`, `AIInfluenceBehavior` and `NpcLetterMapNotification` are readable. Methods and fields are runs of
  invisible Unicode characters.
- The scripts are `tools/re/aii_letters_scan.ps1` and `tools/re/aii_letters_shape.ps1` (strings per method, then fields, calls
  and callers). They were run 12-06 on 7.1.3. This is what they show.

| Step | Where (`NPCInitiativeSystem`, instance) | Found by |
|---|---|---|
| The player writes (tavern messenger) | `(PlayerMessengerRequest, String)` | "[NPC_MESSENGER] Player sent message to {0}. Cost: ..."; it charges gold and adds a `PendingPlayerLetter` to a list |
| **H1** The letter reaches the NPC | `(PendingPlayerLetter)`, called by `CheckPendingLetters()` (public) when `ExpectedArrivalTime` passes | "[NPC_MESSENGER] Delivering player's letter to {0}"; calls `(Hero, PendingPlayerLetter)`, which starts the AI request |
| The AI's reply comes back | `(Hero, String, Single)`: adds the reply to the NPC's context (`NPCContext.AddMessage`, `SaveNPCContext`), then calls H2 | no string of its own; it is H2's only caller |
| **H2** The reply is scheduled | `(Hero, String, Single)` | "[NPC_MESSENGER] Scheduled response from {0} for delivery at {1:F1} hours" |
| The reply falls due | `CheckPendingNPCResponses()` (public), then `(Hero, String)` | "[NPC_MESSENGER] Posted letter response notice from " |
| **H3** The letter notice is posted | `(Hero, String)` | "{=AIInfluence_Letter_NoticeDescription}Letter from {NPC_NAME}"; makes `NpcLetterMapNotification` and calls `CampaignInformationManager.NewMapNoticeAdded` |
| An NPC writes of his own accord | `(Hero, String)`, then an `NPCInitiativeRequest` | "{0} writes to the player by own decision after a meeting"; its messenger **comes in person** and opens a talk ("Conversation opened with {0}") |

- **The instance:** `Campaign.Current.GetCampaignBehavior<AIInfluenceBehavior>()` (the type by name), then its one field of type
  `NPCInitiativeSystem`.
- **`PendingPlayerLetter`** has readable public properties: `TargetNPCStringId`, `PlayerMessage`, `SentTime`,
  `ExpectedArrivalTime` and `Distance`.
- **Re-finding after an AI Influence update:** run the two scripts again. Each hook is identified by three things together: its
  declaring type name, its parameter types, and the marker string in its IL. `AiiLetterHooks` finds them the same way at run
  time, from `MethodBody.GetILAsByteArray` and `Module.ResolveString`. A hook not found is one log line, and that piece falls
  back.

**Outgoing: the recipient's AI-written reply, carried home.**
1. **At the bearer's arrival** (`Deliver`), never before, we build a `PendingPlayerLetter`: the recipient's id, our letter's
   text in words (kind and gist, from `LetterRules`), and `SentTime` and `ExpectedArrivalTime` set to now. We call **H1** on it
   directly.
   - This is AI Influence's own delivery: the hero reads it, it enters his memory, and the AI writes his reply.
   - It skips AI Influence's gold charge and its travel delay, because our bearer was the journey.
   - The errand records `AiiAsked` (saved), so H1 is never called twice for one letter.
2. **H2 prefix:** when a reply is scheduled from a hero whose errand waits for one, the text goes onto the errand
   (`AiiReply`) and the prefix returns false, so AI Influence posts no notice of its own. The hero's context already holds
   the reply.
   - The reply may come on another thread, so the prefix only queues it. The courier hour attaches it on the main thread.
3. **The bearer waits at the recipient** up to 4 campaign hours for the reply, then rides home.
   - With a reply, it rides as the answer and our `Answer` effect still applies (goodwill and the rest).
   - Without one (AI Influence is slow, offline, or the request failed), our template answer is used.
   - A reply that comes later, while the bearer is still on the road, replaces the template. One that comes after the
     hand-over is dropped (the H2 prefix returns false), because the hero remembers it anyway. **Never two answers.**
4. **Hand-over:** the bearer says "From Garios, my lord", and the answer is **H3** called with the hero and the reply. That
   is AI Influence's own letter notice and reading, shown once. Our talk then names the effect in words.
5. **Fallback** (H1, H2 or H3 not found, or the switch off): our template answer, plus `Npcs.AddHistoryNote` on the recipient
   ("[Event: received a letter from {player} by {bearer}: ...]"). A "meet me" letter that he accepts also calls
   `Npcs.RequestMeeting`, so he answers it in person. One log line.

**Incoming: AI Influence's letter notices carried.**
- **H3 prefix:** a letter notice (hero and text) that we didn't release ourselves is held on a new errand (`Kind = "aii_in"`,
  sender id and text, saved).
  - These come from replies to AI Influence's own tavern messenger, and from submods' `SendLetter`.
  - A bearer rides it in from the sender's side: his man, or a runner from his town. He is spawned out of sight about one
    ride-hour away and hands it over in talk.
  - The hand-over calls H3 with the held hero and text, passing through, so it is shown once.
  - Hero and text are plain data, so a hold survives a save. Nothing is released before saving.
- **Released at once** (H3 passes through) when no bearer can reach the player: at sea, in a siege or a battle, a prisoner,
  the sender in the player's party or army, or the switch off. Also released when the bearer is lost on the road, and at
  most 18 hours after it was held. **Never lost, never doubled:** only H3 shows a letter, and each held one is released
  exactly once (the errand's `Released` flag).
- **An NPC's own-initiative letters** already come in person: AI Influence's messenger opens a talk with the player. Its
  messenger is not on the map, though. **Later:** show that messenger as a rider on our roads (the `NPCInitiativeRequest`
  queue). It is not in this build.

**Checks:**
- **Offline:** `LetterRules` gains `AiiWait` (the 4-hour wait), `AiiAnswerWins` (the AI reply versus the template, and late
  replies) and `ReleaseWhy` (the at-sea, siege, prisoner, in-party, lost and 18-hour releases), with xUnit tests.
  `AiiLetterHooks.Find` is checked against the installed AIInfluence.dll by the scan script. Its result is copied into this
  doc as the table above.
- **In game:** the user's play, or a later run, should show in AI Influence's log "Delivering player's letter to {0}" at our
  bearer's arrival, our "aii reply carried", and one "Posted letter response notice" at the hand-over.

**Risks:**
- An AI Influence update renames the hooks. Each piece falls back, and the scripts re-find them.
- H1 skips the travel AI Influence would have charged. That is intended: our bearer did the travelling.
- If AI Influence later checks the letter's gold, H1 might refuse it. Then the fallback applies, with one log line.

**State (built 12-06, same branch):** `Compat/AiiLetterHooks.cs` (the locator, H2 and H3 prefixes, H1 and H3 calls) and
`Knowledge/Couriers.Aii.cs` (the ask at the arrival, the 4-hour wait, replies drained on the main thread, the hand-over, the
incoming hold and its releases). A bearer lost with a reply in hand still delivers it ("reaches you by another hand"); one lost
before the reply came lets AI Influence show it itself. Fallback built: `AddHistoryNote` through the bridge. **Not built:**
`Npcs.RequestMeeting` for an accepted "meet me" letter (the bridge has no such call yet; our own summon already brings him).
Not checked: any game run; whether `PendingPlayerLetter`'s properties have setters (if not, its backing fields are tried, then
the fallback); whether H2 runs off the main thread (the prefix is safe either way).

**Cost:** +1.5 days on top of the 2.5, so about 4 days with "anyone as nuntius":
- the locator and the three hooks: 0.75;
- the wait, the late replies and the incoming hold: 0.5;
- the tests and doc: 0.25.

## The player moment
"By the fire I ask Ilona to carry a letter to Lord Garios. At dawn she rides out of camp alone and I watch her go down the
road. Two days later, on the Sargot road, she rides back up to me. I ask her what he said: he read it in his hall, he thanks
me, and he will ride with me against the Battanians. Another time she never comes back, and a carter tells me bandits took a
woman rider near Rodetan."

Pillars: people with routines (the courier is someone you know) and systems shown in the world (diplomacy rides, it doesn't
pop up).

## Most of it already ships
`Knowledge/Couriers.cs` (`messengers=1`, shipped) already:
- sends letters by dialogue (AskDialogue: come / follow / meet / home);
- puts a real two-rider party on the map, which PartyPresence shows as riders;
- steers it to a moving recipient (TargetParty / Steer);
- lets enemies intercept it (InterceptChance; OnPartyDestroyed makes the loss news);
- brings the answer back, and saves errands with the knowledge store.

R-160 adds exactly four things:

| Gap | Now | R-160 |
|---|---|---|
| Who carries it | a hired, nameless rider | a companion you choose, away from the party for the journey |
| Who you can write to | your companions, clan parties, home | any lord or lady you have met, with letters that do something |
| How the answer arrives | a yellow corner line | a conversation: she rides up, you ask what was said (dialogue only) |
| When it goes wrong | a nameless rider dies | she is taken prisoner (native captivity); the news names her and her captor; native ransom or rescue |

## Design
1. **Giving the letter (dialogue only).** A companion line, "I need you to carry a letter", leads to a pick of the
   recipient (met heroes, alive and free; AskDialogue's repeat-object pattern), then of the kind:
   - **Goodwill:** relation +2 to +6, scaled by the bearer's Charm, once per recipient per 30 days.
   - **Ask for news:** the recipient's facts come back (the home-letter Reply pattern).
   - **Ride with me / meet me:** the shipped follow and meet effects, now open to lords. A lord agrees only with relation
     10 or more, at peace with the player and not leading an army; otherwise he gives a polite no.
   - **Home:** as now.

   The cost is the shipped LetterCost, spent on her provisions.
2. **The ride.**
   - She rides as a party of the companion plus two of the player's mounted troops (alone if none can be spared). It uses
     a CustomPartyComponent with her as leader, plus Couriers' Speed and Steer.
   - In the world PartyPresence spawns her own character, so you watch her ride out.
   - Roads come from R-159's road routing, which applies to every party; she needs no new pathing.
   - Interception is the shipped rule. If she loses an encounter, native captivity takes her, and the news names her.
3. **The reading.** At the recipient's party or settlement, his answer comes from native relation and diplomacy, with no
   LLM. The effect applies at once and the words are kept on the errand. Within 300 m of the player it is visible: she
   dismounts, and the two stand in R-94's native talk pose for about 20 s.
4. **The return.**
   - She rides back to where the player was believed to be, then after him (the shipped Searching logic), and walks up
     as Kingdom Couriers do.
   - The companion line "What answer do you bring?" plays the answer in 1-3 of her lines. She then rejoins, and the
     troops go back to the roster.
   - If you never ask, she rejoins after a day and the answer goes into the log.
5. **Save-safe.**
   - Errand gains Bearer (hero id), Escorts and Kind2, saved with the knowledge store.
   - On load, an errand whose party is gone hands its bearer back. A captive bearer stays native.
   - With the switch off, the hired-rider path covers every kind; a journey already under way finishes under the old
     rules.
6. **AI Influence (R-158 tie).** AI Influence's API has `PromptTurn.Kind == Letter`. With the bridge on, a letter branch
   in TurnFor feeds the errand's facts (sender, kind, what the recipient knows), so AI Influence's own letters name
   real things.

   Open question: API v7 has no call that asks AI Influence to write the answer we carry. That is phase 2, through the
   bridge only, with no LLM calls of our own.

## How we'll know it works
- **Offline:** LetterRules (pure) with xUnit tests covering who may be written to, goodwill limits, which lords agree,
  bearer hand-back on load, and escorts returned.
- **One run,** `livingnew town_V1 1 set:living_letters=1 play:things_letters` on MiniHy. The player talks to a companion and
  gives a goodwill letter to the nearest lord at peace through the dialogue lines themselves. The run checks:
  - she leaves when the talk ends, leads her own party, and her own character is seen riding in it;
  - a save while she rides goes through;
  - the letter arrives and the relation changes;
  - she rides back, keeps beside the player, and "What answer do you bring?" plays her answer;
  - she falls in and the troops come back;
  - a second letter is attacked on the road (the attack is forced; the battle and the captivity are native's): her party is
    beaten, and the news names her.
- **Still to check after that run:** a load in mid-journey (a second run), the ride-with-me and meet-me letters with a
  lord, and the unasked rejoin after a day.

## Cost
- About 3.5 days of code:
  - dialogue and LetterRules with tests: 1 day;
  - the bearer party, the hand-back and save: 1 day;
  - the reading, the return and the answer talk: 1 day;
  - the run word and fixes: 0.5 day.
- 1-2 game runs.
- No new per-tick work: Couriers.Tick already runs every 0.5 s. Memory cost is negligible.

## Risks, and the check that retires each
1. A companion leading a CustomPartyComponent party may hit clan party limits, or may not show as a hero rider.
   The first test step retires it.
2. Native captivity may drop a companion from a custom party. The hand-back covers that, and the intercept arm checks it.
3. A lord ordered to "ride with me" must not upset native army logic. The shipped HoldUntil release covers this; the run
   checks it with a lord.
4. The walk-up may compete with Kingdom Couriers or ambushes. Only one walk-up happens at a time, behind the quiet-world gate.

## Cut list
If time runs short, cut in this order: the visible reading, then lords' "meet me", then the escort troops.
