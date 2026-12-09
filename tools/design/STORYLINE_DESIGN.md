# Our own storyline: three directions

Design only, 2026-11-01. Nothing here is built. The user asked: "We can create our own storyline and quests". This is
section 6 of `GOAL_OPEN_WORLD.md`, and the user picks the direction.

Section 1 is **fact**, read from the code and the world's data tables on 2026-11-01; nothing was run. Sections 2 to 6
are **proposal**, including every size and all the writing. Distances are on the current 1x world (`cwe_naval_full`).
The 2x map doubles them.

**In short.** I recommend direction A, *The Short Measure*: a miller's death near Sargot that opens into a grain
conspiracy across three realms. Direction B, *The Pledge*, is the most personal story. Direction C, *One Hearth*, is
the biggest, and it can't be finished until the field-battle work is.

## 1. What exists (fact)

### The written quest lines

`Alive/QuestLines.cs` holds the engine, and `QuestLineText`, `QuestLineMore`, `QuestLineChains` and `QuestLineRegions`
hold the writing. Each line is authored as C# data: a list of `LineDef` records, with `{G}`, `{HOME}`, `{WAY}`,
`{TARGET}`, `{REGION}` and similar tokens filled in at run time.

There are 98 stages making 56 lines, 8 per culture across the seven cultures. 21 of the lines are three-stage chains;
the rest are one stage. That comes to 481 strings and about 9,400 words, or about 20 words a string.

- **Seven stage kinds:** `fetch` (search a ruin), `pray` (at a shrine), `deliver` (goods to a headman), `bring` (goods
  to the giver), `carry` (word to a notable, who answers), `clear` (break bandit bands) and `hideout`.
- **How they're offered:** native issues through `OnCheckForIssueEvent`, by notables only (artisan, merchant, gang
  leader, headman), of the giver's own culture. Each notable's pick changes weekly, and the notice board's quest of
  the week pays a quarter more.
- **How they're told:** in the quest scroll, with places given as ways ("half a day's ride north-east") rather than
  markers.

They read well, but they have limits a storyline can't live with:

- **One path.** A stage has a single `Next`. The only choice is taking the job.
- **Nothing happens in the world.** The rewards are gold, relation and a little renown. "The ransom lowered to a
  tenth" is text; no knight comes home.
- **No failure but time.** `OnTimedOut` only logs. Nothing in `LineQuest` listens for a target's death, so a dead
  target leaves a stage stuck until it times out.
- **Never run.** The parity audit lists them as BUILT-UNPROVEN (`parity_audit/campaign.md` Q15).
- **A possible bug.** `Advance()` calls `SetDialogs()` again without removing the earlier flows. The old flows'
  conditions read the current stage, but their text was frozen when they were added. A chain with a `carry` stage may
  offer the same line twice, one with a stale answer. I've only read this, so the first run should check it.

### Jobs, quest scenes, scroll and talk

- **`Alive/Jobs.cs` and `JobsMore.cs`** give the shared shell: `JobIssueBase`, `JobQuestBase` and a save definer.
  Courier, bandit clearing and gate duty are proven by a run (audit Q14). Escort, bounty, hideout job and hunting are
  not. `Naval/NavalContracts.cs` and `Wildlife/HuntingJobs.cs` use the same shell.
- **`Quests/`** lets native quest scenes run in place: battle openers, street fights (`WorldFightHandler`), duels
  (`PocketDuel`), alleys, and per-visit quest hooks (`VisitMissionEvents`, for an allow list of three quests). The
  prison break uses the dungeon pocket.
- **`QuestScroll/`** draws the J screen as a scroll. `QuestScribe.Note` writes a note per quest type, so a new type
  needs a new case. It already uses `IsMainQuest` for the lord's red seal, so that flag isn't free for a main story.
  `QuestScribe` hard-codes 50 m a map unit, so its distance words will read short on the 2x map.
- **`Conversation/OpenWorldConversations.cs`** runs native dialogue in the world. It can spawn a partner in front of
  the player, and a talk ends if the partner is removed or more than 25 m away for 3 s, so story consequences must be
  applied line by line, not at the end of a talk. `Companions/Campfire.cs` already holds a two-speaker conversation.

### The unmerged branch

`origin/claude/intelligent-fermat-qji33e` still exists. Commit 664dff74 is on it, and it isn't on main. The branch's
tip is 5aed627f (2026-10-16), 96 commits not on main, forked on 2026-10-15. Its code was written uncompiled, later
compiled in the cloud against 1.5.5, and never run in the game. Three folders matter here:

- **`Court/`** (664dff74, 4,959 lines): feasts, councils, weddings, funerals, coronations, lobbying with real effect
  on votes, promises, prisoner exchanges, honour duels and heralds, saved as JSON. The hall seating depends on the
  lord's hall pocket, which is now out of scope. Heralds, lobbying, exchanges and the duel ground don't need it.
- **`Stories/`** (about 6,900 lines, 23 templates): a director reads the simulation (hungry towns, raided villages,
  feuds, captives) and casts a quest with physical goals, such as a grain cart that keeps beside you, and endings that
  change food, loyalty and hearths. It deliberately avoids `QuestBase` so a save survives the mod's removal, which
  also means it isn't in the J screen.
- **`Scenes/`**: a kit that places layouts of native prefabs on the ground with states (`SceneKit.Place`, `SetState`,
  `Spots`).

I'd take files from it, not merge it, since it forked about 2,170 main commits ago.

### What can carry a story

Already on main, with varying proof, and all usable:

- **Places:** ruins and shrines (`Places`), wilderness sites, work sites, signposts and guides.
- **News:** the knowledge layer, whose facts can be true, distorted or false and travel with real parties; real
  couriers who can be intercepted; the town crier.
- **Roadside and town life:** the roadside director (pilgrims, refugees, deserters, funerals, duels), town weddings
  and funerals, public executions of lords and bandits, market-day crowds.
- **Conflict and law:** recognition and disguise by what you really wear, law and smuggling, hideouts with a talking
  boss.

Missing, and needed by all three directions: branches, story flags, a fixed cast who aren't notables, triggers at
places, consequences written into the world, and handling of a death mid-quest. `HeroCreator.CreateSpecialHero`
appears on main only in tests.

### Limits on any story

- **Time.** A campaign day is about 48 real minutes, a season about 17 hours, a year about 67 hours. A 25-hour story
  lasts about a third of a year, so acts can't wait for a season.
- **Seasons.** Live season change is still open (blue terrain after a switch, grass lost). Set pieces must work in any
  season and only take flavour from it.
- **Distance.** Sargot to Charas or Jaculan is about 3 km, which I estimate at 7 minutes at a canter. Crossing the 52
  km map is 2 to 3 hours. A story should stay regional and ask for a long ride rarely.
- **Interiors.** Inns, halls and jails aren't walk-in. Those scenes are conversation or menu, and everything meant to
  be seen happens in the open: squares, gates, yards, roads.
- **Sailing** is off until parity phase 6, so no main path may need it.
- **Native assets.** Only native clothes, faces and props. `Baggage/CartRig.cs` exists, but whether a laden cart can
  follow a story needs checking; mule strings are the safe fallback.
- **Crowds.** A town visit shows about 200 to 290 people. Scenes should work at that size.

The Sargot country is the natural stage. It's the most polished ground we have, and it's where three realms meet: from
Sargot, on Right Whale bay, Vlandia's Charas and Jaculan, Battania's Pen Cannoc and the Western Empire's Thractorae
Castle, Lageta and Ortysia are all within a few km. The tables list these within about 7 km of it:

- **Roadside:** a wayside cross (0.6 km), a hall inn (0.9), a relay post (2.5), a mansio (3.0).
- **Markets:** border markets (2.3, 4.0 and 5.0).
- **Work:** a mine (1.8), olive presses (3.0), fish huts at Meroc (4.8), salt works at Lysia (5.1).
- **Strongholds:** a motte and bailey at Talivel (3.4), burnt mottes (5.0 and 5.8), an old fort (6.4).
- **Holy places:** an old shrine (6.3), and the world's only standing stone (6.2).
- **Mills:** Larnac's windmill (6.0) and Arpotis's watermill (6.2). They are two of only 11 mills on the map, one on
  each side of the Vlandian-Imperial border.

## 2. The engine all three need (proposal)

Grow `LineDef` into story stages. A stage gets several exits, each with a condition and a list of world effects: food,
prosperity, loyalty, relation, crime, facts spread, props placed. Story flags live in one saved record. A fixed cast
of native heroes is created when a story starts. Places fire a stage on arrival, and every stage says what happens if
its person, place or town is gone.

Keep a thin `QuestBase` per story quest so it's in the scroll and has a scribe note, and keep the story's state as a
JSON string. That gets the J screen from main's way and the safety from `Stories/`' way.

Two rules from the start, because voicing may follow:

- **Stable string ids.** Each line is a `{=cwe_story_...}` id, not `{=!}`. That also makes it translatable.
- **No names of lords in speech.** Spoken lines say "the lord", "the baron", "the king's men". A recorded line can't
  hold a token, and lords die. Town names are safe, since settlements keep their names. Subtitles and the scroll can
  name the person when the line doesn't depend on it.

Run first: prove one existing `LineQuest` chain end to end, to settle the possible bug above.

## 3. The three directions (proposal)

All names and events below are invented. KCD2 is general inspiration only: a person's-eye view, plain stakes, more
than one way through, consequences you can go and look at. The material comes from ordinary medieval history (false
measures and bread laws; hostage-giving; peasant risings and their charters). None touches Pendraic, the Dragon Banner
or Neretzes.

---

### A. The Short Measure

**Premise.** The Empire's roads and standards once held Calradia's grain trade together. Every town's forum had a
bronze measure to settle disputes. Since the civil war each lord sets his own bushel, and most don't check it. A quiet
partnership of grain factors, known only as the Table, buys with a large measure and sells with a small one, on all
sides of every front. They store the difference and sell it dear to whichever army is hungriest. They aren't monsters.
Their head, Eudoxia Arkaia, fed Lageta through a bad winter when no lord did, and she'll tell you that's why she's
owed.

**Why it suits this world.** Grain, caravans and town food stocks are real numbers, carried by real parties on real
roads, so wars that move on their own *are* the plot. It sends you to work sites, mills, markets and relay posts, so
story and "lots to do" are the same places. Clues are told as ways and asked of people, which is how our map already
works. You can get through much of it by talking, watching or following someone.

**How it starts, for anyone.** In whichever town you're near, a baker is about to be punished in the square for short
loaves (any town works; the words are the same). He swears the sacks came short, and they bear the mark of a mill at
Larnac. You can look into it, or take the courier's fee his guild offers for a letter to the miller. It keeps being
offered, so an old save or a late start can pick it up. A lord or a beggar gets the same hook; only the way people
speak to you changes.

**Act I: The Bushel.** You find Odo the miller hanged in his own mill and called a suicide. His measure is gone, and
his daughter Hawise doesn't believe it. She can reckon anything, can't ride, and comes with you as a real party
member, because she's the only person who knows what she's looking at. You trace the false measure through Etirfurd's
wheat, the road to the inn and Sargot's weighmaster.

**Act II: The Table.** The trail spreads into four leads, taken in any order: carters at the relay post, a clerk who
keeps books at the Ortysia mansio, a smuggler at the Jaculan border market, and the salt works at Lysia, whose sacks
hide the stock. You can guard a string, turn a clerk, read a sealed letter, or be caught. They lead to the Table's
store and to a sum: the Table has bought most of a region's harvest.

**Act III: The Hungry Town.** The hunger is now real. The story picks the town with the lowest true food stocks in the
region and points the Table's prices at it. Hawise wants the grain given away. Eudoxia, met under truce at a border
market, offers you a seat. Lords would hang the Table and keep its business.

**Set pieces.**
- *Act I, the weighing.* On Sargot's market day, with the square crowded, the false bushel and a true one are filled
  in front of everyone. You might have the weighmaster's word, or a witness, or only a loud voice. A fist fight is one
  way it can end.
- *Act II, the night string.* You walk unlit with the mules past a real patrol to a burnt motte, and find the ruin
  stacked with sacks to the wall tops. Burn it, seize it, or leave it and tell someone who may not be honest.
- *Act III, the gate.* Hundreds wait outside a shut town gate as your string comes up the road. There isn't enough,
  and you decide who eats first with people pressing on you and the lord's men riding out.

**Endings that show.** Bronze measures stand in the markets and prices ease. Or the lord owns the trade and bread is
no cheaper. Or you're wanted and villages hide you. Or you sit at the Table, with its income and the town's memory.

**Surviving the sandbox.** No lord is a character; "the lord of the town" is whoever holds it that day, and a new
holder simply hasn't been bought yet, which opens a way in. The Table's people are our own non-noble heroes, and each
has a named successor, so killing one early costs you a witness rather than the plot. Sargot besieged or lost moves
the weighing to Charas, then Jaculan. A raided Larnac is Hawise's home burned, and she says so. If she dies, her
letters and tally sticks carry on as an item and a companion takes up the reckoning, poorly. A war closing a road is
the story working.

---

### B. The Pledge

**Premise.** On the frontiers of Calradia, small houses keep their truces by giving a child to the other side, to be
raised there and returned at eighteen. Mairenn, younger daughter of a minor Battanian house, was given at nine to an
Imperial household. Now she's eighteen, the household is ruined by the civil war, and she's on the road home with an
old steward. She has the manners of a stranger and the accent of the enemy. Her father is dead, her cousin holds the
hall, and the truce she was given to protect ends the day she arrives.

**Why it suits this world.** It's one person's view of the whole land: a long road, camps, gates, inns seen from the
yard, and a country she's seeing for the first time and you may know well. Real wars make her dangerous or worthless
from week to week. She rides in your party as a real hero and remarks on what you actually did (`Deeds`, the
campfire). She can be captured, ransomed or lost by the same rules as anyone.

**How it starts, for anyone.** A notice in a town near you asks for an honest escort, good pay, no questions. The
steward's small party is placed at least two days' ride from the frontier; if you start closer, a real courier brings
the offer and you ride out to meet them. On the first night the steward vanishes with the money, and you're left with
a young woman, a ring and a promise she can pay you at home. You can leave her there, and she'll make her own way and
turn up later.

**Act I: The Road.** The crossing. She has never been allowed out, can barely ride, and is sure she knows everything.
People are looking for the ring. You choose the roads and the company, teach her or not, and hear why a house would
give away a daughter.

**Act II: The Hill.** Her home country doesn't know her. Her cousin Cadfan is no villain; he has held the hall through
three bad years and has no wish to give it to a girl who says "the Senate". She has to earn the hills: a wake, a debt,
a cattle raid, an oath at the standing stone. The steward reappears, ashamed; his own family was held against him.
What you do with him matters to her.

**Act III: The Term.** The other pledge, a Vlandian named Joscelin held by her family for nine years, must go home or
the truce is void. A real war is about to make that matter. Both houses have men who'd rather it failed. Mairenn has
to decide what she's for.

**Set pieces.**
- *Act I, the search.* At a border market a real patrol is stopping riders. She has to pass as your kin in what she's
  actually wearing, and you dressed her. Recognition works as it does for you.
- *Act II, the raid.* A dawn cattle lift from a shieling, driving the herd over a river with riders behind, and her
  first time being any use.
- *Act III, the exchange.* Two lines of men on two banks, at a ford if the world has one there, otherwise a bridge.
  The two pledges walk toward each other at the same pace. Halfway, someone on one bank moves. It's a fight of under
  200 men, in water, with the two of them in the middle.

**Endings that show.** She founds a real clan that the AI then runs, holding a hillfort-country lordship under
whichever realm has the land, and she remembers you when she votes and when she rides past. Or she gives it up and
rides with you as a companion. Or she dies, and you carry the ring to the ford yourself.

**Surviving the sandbox.** Her house is invented and stands on a wild site, not a settlement, so no siege can take it
from the story. If she's captured, native ransom or a rescue is the next quest. If Battania falls, the house has to
bow to whoever holds Pen Cannoc, and Act III's stakes change but its scene doesn't. If you're a lord there or at war
with them, she petitions you or meets you in the field. There's no romance with her while the story runs. She's the
single point of failure in the writing: if she isn't loved, nothing else holds it up.

---

### C. One Hearth

**Premise.** Three claimants, each with an army and a tax. Veterans of the western legions, promised land, got a tally
stick. In Vlandia's valleys, peasants of old Calradian stock pay a baron as well as whoever is passing with a warrant.
Vettius, a discharged legion clerk, starts reading an old Imperial charter on village greens: one hearth, one lord,
one levy, one tithe. It may be genuine. He may have written it. Within a season villages are refusing the levy, and it
no longer matters.

**Why it suits this world.** A charter is a physical thing carried by hand. Copies spread as news spreads here, on
real feet at real speed, and you can watch it reach a place before you do. Villagers already work the real fields, and
lords already march. It ends with thousands on a real field, which is what our battles are for. You aren't its leader.
You're someone who knows roads and can fight, which they badly need.

**How it starts, for anyone.** A headman near you, whose village has lost every grown man to a levy, asks you to carry
a copy to the next village along. You needn't believe it. If you hold land in the region, it's read on your land, and
you play the story from the other side: steward's reports, hard men offering to deal with it, and Vettius asking for
one honest talk.

**Act I: The Reading.** Carrying copies by night to shrines, folds and crosses, hiding from tax men, and learning who
can be trusted. Vettius, the village headwoman Gunnora and a tired sergeant called Ruald.

**Act II: The Refusal.** Villages refuse. Tax barns burn. Lords answer, some with rope and some with reasonable
offers. Someone you know is taken. You can arm people, hold them back, or sell them out, and all three look reasonable
at the time.

**Act III: The Host.** Thousands on the road with scythes, veterans at the front. They march on a real town held by
whoever holds it. Vettius wants terms, Ruald wants the walls, and a real army is coming.

**Set pieces.**
- *Act I, the night reading.* Three hundred people and a few torches at the old shrine. Riders on the road. You choose
  who puts the torches out, and what you do when the riders stop.
- *Act II, the square.* Your friend is to die at a public execution at nine in the morning, staged like any other. Cut
  him down, buy him, or stand and watch with everyone looking at you.
- *Act III, the field.* Peasants in a line against a lord's formed army, at the field the march has reached. Hold the
  line and it may become a real town charter. Break, and the road home has gibbets on it for a season.

**Endings that show.** A town held by a rebel clan under a charter. Or graves, mounds and gibbets along a road you
know. Or a fief for you, and people who won't speak to you in it.

**Surviving the sandbox.** Lords are offices, and the host's target is chosen when it marches. A town changing hands
gives Act III a fresh enemy. Vettius may die at any point; his death is written as the turn into Act III. A kingdom at
war elsewhere is the host's chance. The risk runs the other way: a rising that can really take a town can knock over
the campaign's balance, so its reach has to be capped.

---

## 4. Rough size (proposal)

These are estimates, good to about 40 %. Lane time is in session-days of Claude work and overlaps with parallel lanes.
Writing is at 1.5 days per 100 lines, between `WISHLIST_SOCIETY_WAR.md`'s figures for hand-written and AI-drafted
lines, since story lines want more review than templates. Words are at 19 a line, close to today's lines. For scale,
the same document counts about 1,400 dialogue lines registered by native. The shared engine in section 2 is about 10
lane-days more, counted once.

| | A. The Short Measure | B. The Pledge | C. One Hearth |
|---|---:|---:|---:|
| Main quests | 18 | 16 | 20 |
| Optional leads | 8 | 6 | 8 |
| Spoken NPC lines | about 1,900 | about 2,300 | about 2,600 |
| Words | about 36,000 | about 44,000 | about 50,000 |
| Audio if voiced, at 150 words a minute | about 4 h | about 5 h | about 5.5 h |
| Named new characters | 14 | 11 | 16 |
| New scene files | none | none | none |
| Staged places (native props on existing ground) | 9 | 7 | 10 |
| Writing, lane-days | 28 | 35 | 39 |
| Code beyond the engine, lane-days | 14 | 12 | 26 |
| Runs and fixes, lane-days | 8 | 8 | 14 |
| **Total with engine, lane-days** | **about 60** | **about 65** | **about 90** |
| Depends on | Save and quests (parity phase 1) | Phase 1; a hero reliably riding with the player; river crossings | Phases 1, 3 and 4; formations up to 1,000 a side; native rebellions |
| Play time, main path | 20 to 25 h | 20 to 25 h | 25 to 30 h |

Every direction is walkable with no new scene file. "Staged places" means native props and people placed at existing
sites, with the `Scenes/` kit if it survives its first run. Nothing here needs a walk-in inn, hall or jail: where the
plot goes indoors, it's a conversation at the door or a menu.

**If it's voiced.** Native's recordings can't say our lines, so any voice means new recording, human or synthetic; our
own banter is unvoiced subtitles today. Cost follows words and speakers. B has the fewest speakers and half its load
is one performer, which makes her the make-or-break hire. A has a spread cast and a useful chorus of market voices. C
needs crowds, which are the hardest to fake. Player lines stay silent in all three. Keeping spoken lines under about
25 words and free of tokens costs nothing now and saves a rewrite later.

**A shorter first step.** Each direction has a first act that can ship alone. For A, that's about 6 quests, 600 lines
and about 25 lane-days including the engine. It's a complete tale about a miller's death, and it's enough to judge the
writing.

## 5. Side quests for any storyline (proposal)

Fifteen, each with several steps, more than one way through and something you can go and see afterward. **Cheap**
means systems on main could carry most of it once the section 2 engine exists; it still needs writing and a run. Many
of those systems haven't been proven themselves, as noted in section 1.

1. **The Widow's Venison. Cheap: hunting, reserves, law.** A poacher was hanged for a deer from the lord's chase, and
   his family is hungry. Hunt the chase by night, pay off the warden, or find who informed and why. The warden
   changes, or the family leaves and their house stands empty.
2. **Salt on the Fish. Cheap: fishing, smuggling, work sites.** Fishers at the huts can't sell because the salt toll
   doubled. Catch and salt it yourself, run salt past the gate, or lean on the toll keeper. Fish appears on the town's
   stalls, or the huts go quiet.
3. **The Last Courier. Cheap: couriers, letter seals, knowledge.** A dead rider with three unopened letters. Deliver,
   read, or sell each one. A betrothal breaks, a debt falls due, and the rumours you let loose are later repeated to
   you, slightly wrong.
4. **Down Tools. Cheap: work sites, fist fights, hideouts.** Miners stopped work because their pay chest never came.
   Find it, settle it, break the strike, or bring your own men. The site is busy or empty when you ride past; the
   town's building project slows or doesn't.
5. **The Cook at the Camp. Cheap: hideouts, boss talk.** A village boy was taken to cook for a band. Storm the camp,
   slip in by night, buy him from the boss, or talk the band into leaving. Later there's a cleared camp, or the same
   men burning charcoal nearby.
6. **Whose Wolf. Cheap: wolves, hunting contract, roadside deserters.** A shepherd at a fold is losing sheep to
   something that takes the fleece. Track it to a starving deserter. Kill him, hire him, hand him in, or feed him. He
   ends up tending that fold, or on a gibbet.
7. **Three Shrines. Cheap: places, pilgrims.** An old man pays you to pray at three shrines on his behalf, and you
   learn he sells false relics. Expose him, take a cut, or stay silent because they comfort the dying he sells them
   to. Pilgrims thicken or thin on that road.
8. **The Beacon Unlit. Cheap: beacon chain, frontier forts.** A watchman has been paid to look away. Stand the night
   watch, find who paid, or light it early on purpose. The chain lights for real, and real garrisons answer. A false
   alarm costs you with their lord.
9. **A Debt to the Dead. Cheap: army camps, battle graves, disguise.** A mother wants her son out of a real lord's
   levy. Buy his discharge, walk him out in other clothes, or find his grave at the battle site and decide what to
   tell her. He's in the field when you pass, or she stops coming to the well.
10. **Gallows Morning. Moderate: bandit hangings, law, new evidence props.** A man hangs in three days for a theft he
    may not have done. Find the witness, pay the gaoler by talk, or take him at the gallows. Afterward he's working,
    or he hangs anyway, and the real thief sees that you know.
11. **The Moved Stone. Moderate: night watch, shrines, feud.** Two villages each say the boundary stone moved. Watch
    it by night, check the old cairn, or take a bribe and swear at the cross. The stone stands in a new place, and the
    two headmen stay at odds or don't.
12. **The Grey Mare. Moderate: relay posts, horse ranches, recognition.** Horses vanish from inn yards. Stake out a
    yard, follow the string to a ranch, buy back or steal back, or join in. The relay post gets its horses back, or
    shuts.
13. **Right of Wreck. Moderate: shore dressing, no sailing needed.** A ship breaks on Right Whale bay. The village,
    the lord and one half-drowned sailor all claim it. Take a side, or get it away by mule at night. The village is
    richer, or there's a hanged headman, and the sailor may join you.
14. **The Fixed Joust. Moderate: contests, arena pocket.** A notable's son is meant to win. Take the dive, expose it,
    beat him honestly, or ruin the bookmaker. He appears later as a friend, or as a man with a grudge in someone's
    retinue.
15. **The Broken Span. Costly: construction sites, quarry, logging, navmesh.** A burnt bridge on a real road and an
    old mason who wants to mend it. Haul stone and timber, pay a village, or steal from an army. Scaffolding stands
    for weeks, then the bridge opens. It has to be scenery over a crossing the world already has, because adding
    runtime navmesh costs about a second a time and an overlap crashes silently.

## 6. Recommendation (proposal)

**Direction A, The Short Measure.** Reasons, in order of weight:

1. **The simulation tells it.** Grain, prices and hungry towns are real numbers that already move on their own, and
   caravans really walk. The story doesn't have to fight the sandbox, since the wars it can't control are its best
   material.
2. **It's the hardest to break.** No lord is a character, and every important person has a successor or a fallback.
3. **It rests on what we have.** No sailing, no big battle, no walk-in interior, and nothing beyond parity phase 1. B
   needs one hero to ride reliably through everything. C can't end until formations and field battles work, and the
   parity audit found enemies without formations.
4. **It serves the rest of the goal.** Its leads run through mills, markets, relay posts and work sites, in the most
   polished country we have, so the storyline and "lots to do" reinforce each other.
5. **It can stop anywhere.** Act I alone is a whole story. We'd find out whether the writing works at about 25
   lane-days.

**The honest weakness.** A mystery about grain can turn into people telling you things, and unvoiced talk makes that
worse. The defence is Hawise and the set pieces: a real person with a stake riding beside you, and every act's turning
point happening in the open with something to weigh, follow or carry. If Act I doesn't stand up in a playtest, that's
the moment to change direction.

**What would change my mind.** If the user wants one character to carry the game and cares about that more than about
the world, B is the stronger choice and the closest to why people love a story like KCD2. If what matters most is the
mod's big fields and real walls, C is the only one of the three that uses them, and it should wait for the battle
work. Parts of B and C aren't lost either way: the exchange at the river and the night reading could each become side
quests later.

**If the user picks a direction,** the first steps would be: prove one existing `LineQuest` chain, build the section 2
engine with Act I's quests as its test, then playtest Act I before writing Act II. Writing should follow parity phase
1, because a 25-hour story needs saving to work.

**Decisions for the user:**
1. Which direction, or a different one.
2. Voiced eventually or not, and whether synthetic voices are acceptable. The rules in section 2 keep this open.
3. Whether the story is written against the 2x map. It changes ride times, not the plot.
