# Medieval life, power and war: a world that makes its own stories

Asked for by the user on 2026-11-13: research into how people lived and how power, faith, diplomacy and war worked in the
centuries Calradia draws on (roughly the 6th to the 13th), turned into roadmap ideas. The same day the user set the
organising idea: *"Our vision could be truly incredible, an open world game with no set script because it has a
simulation behind it that creates emergent story lines and quests"* (relayed by the relay session).

**So this document is built around one idea.** Real medieval pressures become **simulated state**: hunger, sickness,
debts, oaths, feuds, marriages, successions, raids and sieges. When that state crosses a line, **something happens**.
What happens becomes **news that travels** and **work that people offer**. What the player does **writes back into the
state**, and the next thing happens. Nobody writes the plot. Generation is systemic: templates over world state, with no
language model (the user's rule since 2026-11-01).

**Status.** This is research and writing only. Nothing here is built or has been run in the game. Every piece would sit
behind its own switch (default 0), climb the test ladder in `CLAUDE.md` section 1, and wait its turn in the order of work
(`tools/design/GOAL_OPEN_WORLD.md`: Stage 1 first, then the Stage 2 items one at a time; the emergent story is item 5).

**How to read it.**
- Section 1 is the short version for the user.
- Section 2 is the story engine: what exists in code today, and what this plan adds.
- Section 3 is the research by theme, with sources, what Bannerlord 1.5.6 already does, and the gap.
- Section 4 has the dynamics, the roadmap proper. For each one it gives what it simulates, the events and quests it
  emits, how the player finds them, and how they chain into more story.
- Section 5 lists the sources. Numbers in square brackets, like [8], point to it.

**About the sources and native facts.** Many sources are good secondary ones (encyclopaedias, university pages, Kosto's
book on hostages, the Lieber Institute). Some are popular history, and where they disagree or are weak, I say so.
Treat the numbers as ranges for tuning, not as constants. Native facts come from this repo's design docs (which read the
v1.5.5 decompile) and from type and method names in the installed 1.5.6 `TaleWorlds.CampaignSystem.dll`. Names marked
"(name only)" were seen in the DLL but their behaviour wasn't read.

---

## 1. For the user

### The idea in one paragraph

The world keeps **ledgers**: how good each region's harvest was, who owes whom money, who swore to whom and who broke it,
which houses are in a feud, who married whom and whether the dowry was paid, where a sickness is and which roads it
travels, which villages armies stripped bare. Every day, the ledgers move by themselves, driven by the campaign
Bannerlord already runs. When one tips over (a granary runs out, a debt falls due, a hostage's treaty is broken), the
world writes a line in its chronicle, the news sets off along the roads with real travellers, and someone near you who
has a stake in it asks for help. Whatever you do (deliver the grain or sell it dear, carry the blood money or rob it)
moves the ledgers again. Stories are chains of these: **no one wrote them, and no two campaigns tell the same one.**

### What a chain looks like

This is an illustration of the design, not output from a run:

> A wet summer in the Vlandian lowlands gives a **thin harvest** (D1). By midwinter Sargot's granary is empty and bread
> costs three times its price. The lord **borrows from the town's merchants** to buy grain (D8), but war comes and he
> can't pay his mercenaries either. At the spring peace his **free company** is let go unpaid (D12) and camps by the
> Charas road, stripping three villages (D2). A headman asks you for help. You buy the company off with your own silver,
> or you hunt it, or you point it at the lord's enemy. Meanwhile refugees carry a **fever** from the stripped villages
> into Sargot (D4). The lord's heir dies of it, the lord's younger brother **whispers a claim** (the existing claim
> layer), and the hungry, sick town listens (D14).

Every arrow above is a ledger reading another ledger's state. Each step is a news line you can hear, a scene you can
see from the road, or a job someone offers.

### The ten best dynamics

1. **Harvests and hunger.** Each region gets a good or bad year (about 7:1 against 2:1 [8]). Bad years empty granaries,
   double prices and feed riots and pretenders.
2. **Sickness that travels with trade.** Fever and plague ride the same caravans, armies and pilgrims that carry the news,
   so the rumour arrives just before the sickness does [50]. It kills notables and heirs, and empties fields.
3. **Armies that eat the land.** Foragers strip the villages along a host's road. A lord can burn on purpose to starve a
   region [43]. Raiders go home slow with loot, and you can wait for them at the pass [44].
4. **Sieges that end on terms.** "No relief by the new moon and we yield" [40]. That sets a deadline for a relief army,
   and a storm or a sack is remembered for a generation.
5. **Oaths and the broken word.** Who swore to whom, and the service owed (about 40 days a year [15]). Breaking faith is
   remembered by every lord who saw it, and the forsworn's lands become a prize.
6. **Feuds that outlive the men who started them.** Executions (native already), battle killings of kin, raids on kin's
   villages and broken betrothals start feuds. They pass to heirs and end in blood money, a duel or a marriage [26].
7. **Marriages, dowries and widows.** Alliances by marriage, dowries promised and unpaid, and widows defending their
   dower against suitors and lords [52]. This seeds the claim layer's marriage claims.
8. **Debts: what war costs and who pays.** Lords borrow from merchants to fight and to ransom kin, and peasants pay the
   aids [14][33]. A default sinks merchants [53] and leaves soldiers unpaid.
9. **Captives, ransom and hostages.** Parole on a knight's word with a kinsman left as surety, treaties guaranteed by
   hostages, and prisoner exchanges at a border ford [35][36][37]. Every war leaves loose ends to ride out to.
10. **Succession by custom, with regents.** Each culture passes its throne its own way, and a child heir needs a regent
    [17][23][25]. The existing claim layer gets realistic pretenders.

Also in the plan: envoys and treaties, free companies after a peace, the hue and cry and sanctuary, and town grievances
and risings. Later, if you want religion in the simulation: feast days, pilgrimage and shrines, and preachers and
dissent.

**Recommended first steps.**
1. **The engine pieces** (E0): ledgers in the existing world-story save, quest outcomes that write back, a director
   that favours threads touching the player, and a soak that counts chains.
2. **Then harvests** (D1), **forage and raids** (D2) and **siege terms** (D3). They are mostly campaign-side, cost no
   frames, extend code that exists, and link into a loop on their own: hunger → raids → sieges → hunger.

**Decisions only you can make** are collected at the end of section 4.

---

## 2. The story engine: how state becomes story

### 2.1 What exists today (fact: read from the code on main)

The pipe is already laid, in `CalradiaWorldEngine/src/Gameplay/WorldStory/` and `Knowledge/`, behind `world_story` and
`world_story_claims` (default 0, never run in game; WORLD_STORY.md).

1. **State to events.** `IWorldEventSource` (`WorldEvents.cs`) turns what happens into a `WorldEvent` of 47 kinds:
   deaths, successions, risings, sieges, raids, hungry towns, musters, marriages, claims, and the player's deeds.
   - `NativeWorldEvents` listens to native campaign events and polls daily for what has to be noticed rather than heard.
   - Two state models already exist: the **claim layer** (`ClaimLayer.cs`: claims that ripen under a realm's stress, then
     coups, secessions and risings) and **the rival** (`TheRival.cs`, a lord who rises near the player).
2. **Events to memory.** `Chronicle.cs` writes each weighty event as a dated line filled from the event and from what the
   ledger already holds ("the reign had lasted 3 seasons", "it had gone hungry not a month before").
3. **Events to news.** `WorldReach.Spread` makes each chronicle line a `Knowledge` fact (`Fact.cs`), which travels with
   real parties at caravan pace.
   - Facts can be **true, distorted or false** (`Truth`).
   - The **crier** proclaims realm news, and a town's **mood** line reads the ledger as you walk in.
   - **Refugees** come from a sacked town (`Happenings`), and **dust on the road** marks a host 1-3.5 km away.
4. **Events to quests.** `ArisingDirector` (`ArisingTemplates.cs`) turns an event into **openings** that lapse by
   themselves.
   - Once a day at most it casts one, nearest the player first, as a native issue on a notable. The cap is
     `world_story_quest_cap`, and it avoids repeating the last template.
   - Its rumour starts in that town.
   - `ArisingQuest` (on the `JobIssueBase` shell) **reconciles hourly**: a matter settled elsewhere ends it unpaid, and
     a dead giver or target passes to a successor.
   - Five templates are built: carry a letter, grain for a hungry town, count a host, witness a death, witness a birth.
5. **Quests back to events.** Finishing a quest emits `PlayerDeed` (`ArisingQuest.cs:273`), which is chronicled and
   spread as a rumour. Some outcomes already nudge state: delivered grain raises food and loyalty, and a sworn birth adds
   claim strength and ripeness.
6. **Pacing.** WORLD_STORY sets targets in **hours of play** (`world_story_first_crisis_hours`, `..._crisis_gap_hours` and
   more), because a game year is about 66 real hours.

Around it, more state already lives in other systems:
- **`Society`:** known arms, introductions, regional repute, sightings and bounties (`SocietyBehavior`).
- **`Knowledge`:** couriers you can intercept, and asking people about things.
- **`Companions/Deeds`.**
- **`KingdomClan`:** court by talk and couriers.
- **`Realm`.**
- **Native's campaign itself:** food, loyalty, relations, crime, prisoners, blood feuds.

### 2.2 What this plan adds (proposal)

**a. Ledgers.** Each dynamic in section 4 is a small saved state model, a ledger, kept as JSON by string id in the same
`StoryData` store the claims use. So the same rules hold: a corrupt store starts fresh, and with a switch off the data
waits (WORLD_STORY 7).
- **What a ledger stores:** only what native doesn't. That means the *why* (the cause of a feud), the *who owes whom*,
  the *dates* (a parole's term, a respite's day), and memory (the sack of 1085).
- **What it reads:** native state, never duplicating it. Food stocks, relations and clan gold stay native.
- **How it ticks:** once a campaign day, inside the guard WORLD_STORY uses, because a throw in a daily listener stops
  campaign time.

**b. New event kinds.** Each ledger adds a few `WorldEventKind`s (named per dynamic in section 4). Each kind gets:
- a weight;
- a chronicle template;
- a fact kind for `WorldReach` (most are `Rumour`; a few are `Kingdom` or `Death`);
- whether the crier proclaims it;
- its openings for quests.

**c. Outcomes that write back. This is what makes chains.** Today an arising quest has one way through, and its deed is
mostly a chronicle line.
- **Ways through:** each template gets two to four, as STORYLINE_DESIGN section 2 proposes for stage exits.
- **Typed outcomes:** each way through emits a typed outcome event, `PlayerDeed` with a machine-readable `Detail`
  ("grain:hoarded", "bloodmoney:robbed", "hostage:freed"). Ledgers listen to these exactly as they listen to native
  events.
- **The result:** your choice changes state, and that state makes the next event. A hoarded cart deepens D1's hunger
  and feeds D14's grievance. A robbed blood-money chest raises D6's feud heat.

**d. Discovery channels.** Nothing is told that nobody near the player could know (WORLD_STORY 6).

| Channel | How it reaches the player | Existing code |
|---|---|---|
| **Rumour** | A fact travels with real parties, so you hear it on entering a town, from a traveller, or by asking. It can be distorted or false | `KnowledgeBehavior`, `WorldReach.Spread`, `AskDialogue` |
| **Courier** | News of your realm, your kin and your fiefs comes by rider, and can be intercepted | `KingdomClan/Couriers.cs`, `Knowledge/Couriers.cs` |
| **Crier and herald** | Realm-wide news at the gate | `ProclamationsBehavior`, `WorldReach.Proclaim` |
| **Sight** | Scenes staged only from state: smoke over a raided village, refugees, funerals, deserters, a muster camp, a wedding procession, a preacher with listeners, a free company's camp | `Happenings` (8 kinds), `RaidPresence`, `WarMarks`, town events, `AiCamps`, `Festivals` |
| **Consequence** | Prices on the stalls, a town's mood line, a missing face (a notable dead, a successor in his place), shut gates, empty fields | `WorldReach.Mood`, `TownMarketData`, native successors |
| **The chronicle** | What is common knowledge, read in the book or at a temple | `ChronicleBook.cs` |

**e. A director that bends toward the player, without a script.** Today the director offers the nearest opening first.
Add a **salience** score:
- the stakes: the event's weight;
- distance;
- **ties to the player**: their kin, fiefs, companions' home towns, lords at high or low relation, places they've been
  lately, and their past deeds.

The world goes on everywhere, but the threads that touch you are the ones offered to you. You stay a small part of a
big world, as the user wants (WORLD_STORY intro), yet your part has continuity: the town you fed asks you again, and the
lord you robbed remembers.

**f. Memory makes it a story.** The chronicle already writes lines from what the ledger holds. Extend its templates to
read the new ledgers ("the second hungry winter since the sack", "a feud older than the men now fighting it"), and let
`WorldReach.Mood` and the ask topics read them too. Callbacks across hours of play are what make a chain feel authored.

**g. False news moves the world, if allowed.** A false rumour of famine makes merchants hoard (D1), and a false rumour of
plague shuts gates (D4). Whether false information may move AI is an open user decision (WISHLIST_SOCIETY_WAR, decision
5). Until it's answered, false facts stay talk only.

**h. Text without a language model.** Templates with tokens over ledger state, as today (173 lines in WORLD_STORY). Each
line has a stable string id, and **spoken lines don't carry lords' names** (STORYLINE_DESIGN 2), so voicing stays
possible. Variety comes from the combinations: cause × place × person × outcome × history.

**i. Proof.** Extend `story:soak` (WORLD_STORY 9). Per ledger, it counts events a year. It counts **chains**: event A
followed by event B in the same region within N days. It also counts quests offered, taken and finished, and outcomes
by kind. Targets go in hours of play, as the claim layer's do: for example, at least one chain of three links touching
the player every 10 hours. The first soak replaces every number in this document.

**j. Budgets.** Ledgers tick daily, with no per-frame work and no LINQ in any per-tick path (CLAUDE.md section 4).
Scenes appear only through the existing staging budgets (`Happenings`, the walker cap, no popping). Saved state is small:
a few hundred records of plain fields.

### 2.3 How the dynamics feed each other

| From | Feeds |
|---|---|
| D1 Harvests | D4 (hunger weakens), D8 (lords borrow for grain), D13 (hungry men turn outlaw), D14 (bread riots), claim stress ("hungry towns", built) |
| D2 Forage and raids | D1 (stripped villages harvest less), D6 (raids on kin), D14 (a lord who didn't protect), D13 (emptied villages) |
| D3 Sieges | D1 (refugees), D4 (camp fever, built), D5 (a liege who never came), D6 (a sack's memory), D9 (captives), D14 (new masters) |
| D4 Sickness | D10 (heirs and rulers die; `RulerFailing`, built), D1 (no hands at harvest), D3 (armies sicken, sieges lifted), D15 and D16 (fear) |
| D5 Oaths | D6 (feud with the old liege), claim layer (the forsworn's lands), D3 (service ends, a siege lifts) |
| D6 Feuds | Claim layer (sides lean by relation, built), D7 (a marriage ends it), D10 (a killing opens a succession) |
| D7 Marriages | Claim layer (marriage claims, built), D8 (dowry unpaid), D6 (betrothal broken) |
| D8 Debts | D12 (wages unpaid), D14 (aids levied), claim layer (creditors back a rival) |
| D9 Captives | D8 (ransom aids), D6 (parole broken), D11 (a hostage harmed breaks a treaty), D10 (a captive ruler means a regent) |
| D10 Succession | Claim layer, D6 (the losers' houses), D7 (the regent's marriage) |
| D11 Treaties | D2 (truce ending, border raids), D9 (hostages), D12 (peace lets soldiers go) |
| D12 Free companies | D2, D1, D14 |
| D13 Law | D2 (outlaw bands raid), hideouts reoccupied |
| D14 Town voices | Native risings and the claim layer's hidden-heir rising (built) |
| D15, D16 Faith | D4 (pilgrims carry sickness), D14 (preachers voice grievance), D6 (feast peace broken) |

---

## 3. What history says (research by theme)

### 3.1 Daily life: land, food, markets, law

| Topic | Specifics a simulation can use | Source |
|---|---|---|
| Labour | A villein owed **week-work**, typically about three days a week on the lord's land (more in summer), plus **boon-work**: extra days at harvest. A Frocester widow (1265) owed 3 days a week in one season, 5 in another, and 8 boon-works in autumn. **Feast days and foul weather cancelled work days.** | [1] |
| Harvests | Wheat yielded about **7:1 in a good year, 2:1 in a bad one**. In England, crops fell about 40 %, 60 % and 10 % below normal in 1315-17. **Prices doubled between spring and midsummer**, and wheat rose 320 % in Lorraine. **Seed corn was eaten, so recovery took years.** 10-25 % of many towns' people died. | [8][9] |
| Honest measure | The Assize of Bread and Ale (c. 1266) set loaf weights against the grain price. A first offence was fined; **repeated short weight meant the pillory, with no fine allowed** (in Bristol, a hurdle through the streets). In Islamic cities the **muhtasib** inspected weights and measures; the office came from the Byzantine *agoranomos*. | [2][3][4][10][11] |
| Markets | A licensed **monopoly**: Bracton held a rival market within **6⅔ miles** (a third of a day's journey) a nuisance. Historians doubt it was this crisp in practice. | [12][13] |
| Policing | **Tithings** were answerable for their members. The **hue and cry** bound everyone to chase, **and a village that didn't was fined**. From 1285 the sheriff could raise a **posse**. | [5] |
| Sanctuary | About **40 days** in a church. Then trial, or **abjure the realm**: confess, swear at the church gate, go to a named port by the shortest road, never return. About **500 a year** abjured England in the 13th-14th centuries. | [6][7] |
| Norse law | Cases went to the **thing**. Penalties were fines, **partial outlawry (3 years)** or **full outlawry**, under which anyone could kill the outlaw. The injured family enforced the sentence. | [26] |
| Sickness | The **Justinianic plague** came from Egypt (Pelusium) through the trade network and reached Constantinople in 542, **about a year after the outer provinces**. At its peak Procopius gives 5,000-10,000 deaths a day, likely exaggerated. Grain stores and rats are a later explanation. In siege camps, disease usually killed more than fighting: at least 15 % of Henry V's army at Harfleur, and most of the crusaders who died at Acre. | [50]; WISHLIST_SOCIETY_WAR 8 |

**Native and ours.**
- **Native:** village production, town food stocks, prosperity and loyalty; supply-and-demand markets with no days;
  crime as a number, with judgement and execution; snow -12.5 % speed; policies such as Hunting Rights, Serfdom, Trial by
  Jury, Bailiffs and Road Tolls (name only). No harvest variation that I know of, and no disease outside siege incidents.
- **Ours:**
  - Visible work, scenery so far (ALIVE_WORLD 2).
  - Market days (visual only) and lore-neutral feast days (`Festivals.cs`, decision D9).
  - Witnessed crime, the arrest talk and bounty hunters (`Society/Law.cs`).
  - Hunger quests (WORLD_STORY 5).
  - Siege fever (`SiegeAttrition.cs`).
  - The user's decision that hunger and thirst kill (2026-11-02).
- **The gap:** hunger has no cause beyond war, sickness lives only in siege camps, and nobody but the guards answers a
  crime.

### 3.2 Politics and power

| Topic | Specifics | Source |
|---|---|---|
| Homage and aids | A fief was held by homage and fealty. **Aids** were owed for **the lord's ransom**, knighting his eldest son, and marrying his eldest daughter (sometimes a crusade), and were often raised from peasants. | [14] |
| Service | **40 days a year in the field**, sometimes castle-guard (two months at Richmond), or **scutage** paid in place of service. Magna Carta clause 16 limited demands. | [15][16] |
| Widows and dower | Magna Carta (1215): a widow gets her **marriage portion and inheritance at once, paying nothing**, and her dower is assigned within **40 days** while she stays in the house. **She may not be forced to remarry**, but a crown tenant must give security not to marry without the king's consent. | [52] |
| Byzantine power | Emperors fell by revolt more than by age: 15 deposed or forced to abdicate, 9 deposed and mutilated, 7 killed after a revolt (byzantium.gr). **Blinding** was the recognised penalty for usurpers and traitors from 705, and losers were often shut in monasteries. | [17][18] |
| The crowd | The **Nika riot** (532): the Blues and Greens united and crowned Hypatius. The Blues' leaders were bought off, and about 30,000 died (Procopius). | [19] |
| Rus | The winter tribute round (**polyudye**). **Igor was killed in 945 for coming back to the Drevlians a second time in a month.** Olga took revenge, then appointed collectors instead. Novgorod's **veche** invited and expelled princes, mostly between 1095 and 1293, under contract. | [20][21][22] |
| Irish kingship | A **tanist** heir chosen from eligible kin in the king's lifetime (rules disputed). **Hostages** from sub-kings ("Niall of the Nine Hostages"). **Cattle raids**, **clientship** and **fosterage** as the bonds of power. | [23][24] |
| Steppe | The **quriltai** made a succession public, but candidates needed kin and commanders behind them. **Töregene was regent from 1241 to 1246.** The decimal army mixed tribes to break old loyalties. | [25] |
| War and debt | Edward III borrowed heavily from the Bardi and Peruzzi of Florence and **defaulted around 1345**; both banks failed. Historians now call "the king broke the banks" simplistic. Richard I's ransom was raised by a quarter-value levy, church plate and loans. | [53][33] |

**Native and ours.**
- **Native:**
  - A clan heir is picked by score. A realm votes among its 3 strongest clans, and blood counts for little.
  - There are no claims, and the AI never founds a realm.
  - Risings come at loyalty 25 or below, and rebels become an ordinary clan.
  - Kingdom decisions are paid for in influence, and marriage is a barter.
  - **Blood feuds** start when a hero is executed, and the kin answer with executions. A feud can be settled by a
    ransom payment or better relations (`SettleBloodFeudByRansomPayment`; name only).
  - There are no hostages, and no debts between lords that I found.
  - (WORLD_STORY 1 for the rest.)
- **Ours:**
  - The claim layer and the rival (built, unrun).
  - Court by talk (`KingdomCourt.cs`).
  - Death and retirement made physical (`DeathHandover.cs`, `RetirementPlace.cs`).
- **The gap:** succession is the same everywhere. Oaths, debts, dowries and feuds of battle carry no memory. Nothing ties a
  treaty down.

### 3.3 Religion

Calradia's faiths are almost unnamed. The mod keeps invented holy days **lore-neutral** (`Festivals.cs`; ALIVE_WORLD 5.4),
and the user approved **our own churches, mosques and minarets per culture as buildings** (CITIES_1200 decision 2,
2026-10-25). So this treats religion as institutions, customs and movements, not dogma.

| Topic | Specifics | Source |
|---|---|---|
| Peace of God | Charroux (989) protected **church property, farm stock and unarmed clerics**, on pain of excommunication. | [27][28] |
| Truce of God | From 1027: **no fighting from Saturday night to Monday**. It grew to Thursday-Sunday, then **Lent, Advent and the great feasts**. Hours vary by source. | [27][28] |
| Interdict | England **1208-14**: services, marriages and consecrated burials stopped. John seized church revenues, was excommunicated (1209), and the Pope urged France to invade. | [29] |
| Hospitality | The Rule of St Benedict, ch. 53: **every guest received as Christ, the poor and pilgrims above all**. Monasteries were the road's inns, hospitals and record-keepers. | [30] |
| Pilgrimage | **Badges and shells** marked the pilgrim and the saint. Big shrines sold **over 100,000 badges a year**. Pilgrimage was set as **penance**. | [31] |
| Dissent | The **Paulicians**, persecuted in the mid-9th century, built a fortress state at **Tephrike under the emir of Melitene's protection**, raided Anatolia beside the Arabs, and were destroyed in the 870s (Bathys Ryax, 872 or 878). Survivors were resettled in Thrace. | [51] |
| Against mercenaries | The Third Lateran Council (1179) banned hiring the Brabançons and other bands **for looting churches and attacking non-combatants**. | [32][47] |

**Native and ours.**
- **Native:** next to nothing: one shrine prop and the Sacred Majesty policy (name only).
- **Ours:**
  - Feast days (`Festivals.HolyDay`).
  - Shrines, pilgrimage and 18 hermitages (`alive_places`, `alive_pilgrimage`).
  - Pilgrims on the roads.
  - The side quest "Three Shrines".
  - Native **preacher spots**: 621 `sp_notable_preaching_with_listeners` with `act_preacher` (ALIVE_WORLD 0.2, item 9).
  - Churches and mosques to come.
- **The gap:** faith shapes nothing in the simulation.

### 3.4 Diplomacy

| Topic | Specifics | Source |
|---|---|---|
| Ransom | **Richard I's ransom (1194): 150,000 marks, about two to three times the crown's yearly income.** Hostages stayed with the emperor until it was paid. | [33] |
| Parole | A high-ranking captive could be **freed on parole** to raise his ransom, leaving kin as hostages and a date to return. Commoners were released for money unless seen as rebels. **At Agincourt only the very rich were kept.** | [37] |
| Exchange | Arab-Byzantine exchanges at the **River Lamos** (845): **two bridges, one man from each side crossing at the same time**, and a surplus ransomed. | [35] |
| Hostages | **Given, not taken**, to guarantee treaties and debts; **close kin** to bind anyone; often lived as wards or guests; **rarely executed** even when agreements broke (Kosto). Alexander II's sisters were held from 1209 under the Treaty of Norham. | [36] |
| Byzantine method | **Titles, gifts and tribute**, and playing neighbours off (*De Administrando Imperio*). | [34] |
| Paying raiders | England paid **48,000 pounds of silver in 1012**, and paying invited the next raid. | [38] |
| Protection money | **Khuwa** was paid to the dominant desert tribes, who then guided and guarded. | [39] |
| Safe conduct | The Mongol **paiza** gave a messenger horses at relay stations 20-40 miles apart. | [25] |

**Native and ours.**
- **Native 1.5.6 (names):**
  - War and peace by vote.
  - **Alliances** (`StartAllianceDecision`; breaking one costs honour), **calls to war**, **trade agreements**, and
    **tribute in daily instalments**.
  - Ransom offers for lords, brokers for commoner prisoners, escape by chance, and execution.
  - All of it is instant, with no hostages.
- **Ours:**
  - Couriers, and news that travels physically.
  - Parley before battle (`Society/Parley.cs`).
  - The player as a captive walking behind the captor (`Captivity/CaptivityPresence.cs`).
  - Prisoners in a triumph (CITIES_1200).
  - "The pledge", a hostage exchange at a ford (WORLD_STORY 5, later).
- **The gap:** diplomacy has no bodies to escort, rob, witness or break.

### 3.5 Warfare

| Topic | Specifics | Source |
|---|---|---|
| March | Large bodies of foot covered 13-19 km a day, up to 30 for a few days, and 8 in bad conditions. | ARMY_MOVEMENT 1, 7 |
| Supply | A horse ate **half grain, half hay**, about 20 lb a day by one secondary source. A soldier ate 2-3 lb a day. Armies lived off a strip of land. | [45]; ARMY_MOVEMENT 2 |
| Chevauchée | The Black Prince, 1355: **5 October to 2 December, about 684 miles, hundreds of settlements burned**, with detachments 10-30 miles wide. The aim was economic. | [43] |
| Shadowing | *De velitatione* (c. 970): **shadow the column and its camp, cut off foragers, seize the passes and water on the way home**, and strike when it's slowed by plunder. | [44] |
| Siege terms | **Stirling 1313-14:** the castle would yield unless relieved by **Midsummer Day**, so Edward II came and lost at Bannockburn. A town refusing terms after a breach lost its protection, and a storm could mean a sack. Kenilworth (1266) yielded on terms when its food ran out. | [40][41][42] |
| Tournaments | Mêlées fought to **capture for ransom**: William Marshal and a partner took **103 knights in 10 months**. | [46] |
| Mercenaries | The **Brabançons** (1166-1214); the 1179 ban. | [32][47] |
| Steppe | **Several horses per rider** (3-4, often 5, sometimes far more), and the **nerge** ring hunt as training. | [25][48] |
| Sea | Norway's **leidang**: coastal **ship districts**, each owing a manned ship; later a tax. | [49] |

**Native and ours.**
- **Native:**
  - Armies lose cohesion at 2 a day, and there are no levies. Wars run all year.
  - Food is per man per day.
  - The AI assaults after 1.5-3 days, and **a starving town never surrenders**.
  - After a capture there is a choice of **mercy, pillage or devastation** (`DefaultSiegeAftermathModel`; name only).
  - Mercenary clans, and deserter parties.
- **Ours:**
  - March option B (the user's choice), march order, camps, musters, the baggage train and scouts (ARMY_MOVEMENT).
  - Foraging marks, planned (ARMY_MOVEMENT 5, item 6).
  - Raids in place (`RaidPresence.cs`).
  - Siege fever and desertion (`SiegeAttrition.cs`), and terms for the player's siege only (`SiegeSurrender.cs`).
  - Ambush and parley, player fatigue and fodder, and War Sails ships, portage and embarking anywhere.
- **The gap:** war has no season and no supply anyone can see or cut. Raids are fights, not strategy. Peace leaves no one
  behind.

---

## 4. The dynamics: roadmap ideas

Each dynamic gives:
- **Simulates:** the ledger's state.
- **Events:** new `WorldEventKind`s, plus existing ones marked "(built)".
- **Quests:** arising templates with their ways through, all on the existing shell.
- **Found by:** the discovery channels from 2.2d.
- **Chains into:** see the table in 2.3.
- **Builds on, realism and fun, effort and risk, and whether it needs the user's decision.**
- **Overlap**, where it duplicates or extends planned work.

Effort: S is up to about 3 lane-days, M about 4-10, L more. All dynamics are campaign-side daily ticks, except where
scenes are named, and those go through the existing staging budgets.

**Order.** "Now" fits the first story steps and the next Stage 2 items (armies on the march, sieges). "Next" fits Stage 2
items 3-5 (things to do, parity, the emergent story). "Later" needs new assets, crowd scenes, or a decision about
religion.

### Now

#### E0. The engine pieces
- **What:** the ledger base (saved records in `StoryData`, a daily tick in the guard); typed outcome deeds and multi-way
  templates (2.2c); salience in `ArisingDirector` (2.2e); chronicle and mood templates that read ledgers (2.2f); chain
  counting in `story:soak` (2.2i).
- **Builds on:** everything in 2.1, and STORYLINE_DESIGN section 2's stage-exit design.
- **Effort and risk:** M. The risk is the claim layer's: none of it has run. **WORLD_STORY section 8 step 2 (the first
  168-day soak) comes first**, and E0 rides the same soak.
- **Decision:** no.

#### D1. Harvests and granaries (famine)
- **Simulates:** for each town's district (the town and its bound villages), a **harvest grade** rolled each autumn. It
  comes from the season's weather (wet summer, drought, hard winter), from summer raids and foraging on its villages
  (D2), and from sickness among the hands (D4). After a hungry winter the ledger also holds **seed owed**: the next
  harvest starts lower, as seed corn was eaten [8]. Native food stocks and prices stay native; the grade moves village
  production.
- **Events:** `HarvestGood`, `HarvestThin`, `HarvestFailed`, `SeedEaten`; `TownStarving` and `TownEased` (built).
- **Quests:**
  - **Grain for a hungry town** (built).
  - **Seed corn:** bring seed to a village before sowing, or its next year stays thin. Ways through: buy it, carry a
    lord's, or take it from a hoard.
  - **The factor** (WORLD_STORY 5, later): a merchant hoarding. Expose him, deal with him, or take a cut.
  - **Guard the grain carts:** hungry villagers may stop them. Fight them, share a sack, or go round.
  - **As a fief holder:** open your granary (loyalty), or sell dear (gold).
- **Found by:** the crier at harvest ("a thin harvest in the Vlandian lowlands"); bread prices on the stalls; beggars and
  refugees at the gates (`Happenings`); the mood line ("no bread"); rumours that run ahead with caravans, which is also a
  trader's tip.
- **Chains into:** riots and risings (D14, native rebellion, the claim layer's "hungry towns" stress, built); worse
  sickness (D4); lords borrowing for grain (D8); hungry men in the woods (D13); with D2 on top, real famine.
- **Builds on:**
  - Native: village production, food stocks, markets and rebellion.
  - Ours: WORLD_STORY's grain template and stress, the weather director, Festivals' harvest incident, and refugees.
- **Realism and fun:** strong and readable swings [8][9]. Every caravan and hungry town gets a cause.
- **Effort and risk:** S-M. With option B (+80 % food per trip) and hunger that kills, a bad year could starve armies, so
  soak it together with the march soak.
- **Decision:** no; severity is a setting.
- **Overlap:** feeds Storyline A, The Short Measure, if the user picks it.

#### D2. Forage, raids, and the road home
- **Simulates:** per village, how **stripped** it is (recovering over a season), burnt houses (WarMarks), and raids this
  year. Per raiding party: the **loot carried** and the way home. Per AI host: whether it buys or forages on the march.
- **Events:** `VillageForaged`, `RaidersHomeward` (a laden party heading home), `LootRecovered` (from a deed),
  `VillageEmptied` (hearths below a line, people leave); `VillageRaided` (built).
- **Quests:**
  - **Shadow the raiders** [44]: follow with scouts, cut off foragers, and take the pass ahead of them. Return the loot
    (relation with the village) or keep it (gold).
  - **The headman's plea:** stand guard for a week. Because the director knows real raiders are near, the raid may
    really come.
  - **The charter** (WORLD_STORY 5, later): a village raided three times.
  - **Count a host** (built).
  - **As a commander:** buy, forage (food now; relation and crime later), or **ravage on purpose** to starve a region
    and draw out its army [43].
- **Found by:** smoke columns at a distance (`RaidPresence` fires); refugees (`Happenings`); stripped fields and war
  marks; the crier or a courier for your own realm; rumour.
- **Chains into:** next year's harvest (D1); feuds when kin's villages burn (D6); grievance against a lord who didn't
  protect (D14); outlaws from emptied villages (D13).
- **Builds on:**
  - Native: raid hit points and hearths, `PartiesBuyFoodCampaignBehavior`, and the cargo speed penalty. Check that an
    AI raid's loot lands in the raider's cargo before relying on loot slowing raiders down.
  - Ours: ARMY_MOVEMENT 5 item 6, WarMarks, RaidPresence, Ambushes and Scouts.
- **Realism and fun:** close to how war worked [43][44][45], and it gives defenders something to do besides wait for a
  battle.
- **Effort and risk:** M. The economy could bleed, and AI hosts might loop. Foragers count against the walker cap near
  the player.
- **Decision: yes.** Do AI lords forage from friendly villages? Is deliberate ravaging an AI strategy, or the player's
  only?
- **Overlap:** extends ARMY_MOVEMENT item 6.

#### D3. Sieges and terms
- **Simulates:** per siege, the day count, the garrison's food days (native), sickness (`SiegeAttrition`, built), a
  **respite** (its date and the lord summoned to relieve it), terms offered or refused, and the outcome. Per town, the
  **memory** of it ("sacked by the house of X, spring 1085").
- **Events:** `RespiteAgreed`, `ReliefSummoned`, `ReliefArrived`, `ReliefFailed`, `TermsRefused`, `TownYielded`;
  `TownSacked` and `TownTaken` (built).
- **Quests:**
  - **Carry the plea:** the letter template, from the garrison to its lord.
  - **Smuggle into the besieged town** (WORLD_STORY, later).
  - **Guide the relief** by a back road.
  - **The keys:** as besieger, a parley at the gate.
  - **After the sack:** find someone lost, buy a townsman's freedom, or take refugees to kin.
- **Found by:** a courier to the relieving lord (you, if it's your liege's town); the crier ("Sargot asks respite until
  the new moon"); the camp and engines seen from the road; rumour.
- **Chains into:** a sack's memory makes feuds (D6) and grievance under new masters (D14), and its refugees feed hunger
  elsewhere (D1). A relief that never came breaks faith (D5). Captives from either side go to D9.
- **Builds on:**
  - Native: siege AI, the siege aftermath, and `ChangeOwnerOfSettlementAction.ApplyBySiege`.
  - Ours: `SiegeSurrender.cs`, `Parley.cs`, and the chronicle.
- **Realism and fun:** how many real sieges ended [40][41][42], with set-piece deadlines and races the player can join.
- **Effort and risk:** M. AI siege pacing is an open decision.
- **Decision: yes.** May AI garrisons surrender on terms, and may AI besiegers grant respites? (Open since
  WISHLIST_SOCIETY_WAR 8; `SiegeSurrender` is player-only today.)

### Next

#### D4. Sickness that travels
- **Simulates:** per settlement, a **contagion level** and recent immunity. It spreads along **carriers**: caravans,
  armies, refugees and pilgrims, the same parties `KnowledgeBehavior` uses to carry facts. Hunger, sieges, crowding and
  season make it worse; shut gates and a governor's Medicine make it better. Native food and prosperity take the effects,
  and wounded or dead troops and notables use native actions.
- **Events:** `SicknessCame`, `SicknessRaging`, `SicknessPassed`, `GatesShut`, `NotableDied` (native successor); it
  feeds `RulerFailing` (built).
- **Quests:**
  - **Herbs for the sick:** foraging, built.
  - **Bring the physician:** escort a healer, or lend your surgeon companion.
  - **Shut the gate:** the gate-duty job, built. Turn away travellers, including a family. Hold the line, or let them in.
  - **Bury the dead:** funerals, built.
- **Found by:** the rumour, which travels with the sickness and so usually arrives just before it [50]; fresh graves,
  funerals and an empty market; a successor notable where a face used to be; the crier ("the gates are shut to anyone
  from Lageta").
- **Chains into:** successions (D10, the illness-before-death the claim layer already tells); harvest labour (D1); armies
  sickening and sieges lifted (D3); fear that swells pilgrimages and preachers (D15, D16).
- **Builds on:** Knowledge's carriers, SiegeAttrition's fever model, Happenings funerals, and gate duty.
- **Realism and fun:** pandemics shaped this era [50]. Following the rumour ahead of the sickness is a strong, systemic
  scene.
- **Effort and risk:** M. Lethality must be capped. Heroes should rarely die of it, and never the player outside the
  campaign's death option.
- **Decision: yes.** How deadly, and may it kill lords?

#### D5. Oaths, service and the broken word
- **Simulates:** per lord, an **oath record**: liege, witnesses, the **service days owed and served** this year
  (about 40 [15]), and scutage paid. Also **oaths broken**: to whom, when, and who saw it. Per realm, a **muster
  calendar** (a spring summons; winter costs).
- **Events:** `MusterCalled`, `ServiceEnded`, `ServiceRefused`, `ScutagePaid`, `OathSworn`, `OathBroken` (set on native
  `ClanDefected` or `ClanLeft`, with witnesses).
- **Quests:**
  - **Carry the summons:** courier.
  - **Bring the laggard:** persuade a lord to come, or carry his scutage.
  - **The forsworn's fief:** the ruler offers an oath-breaker's castle to whoever takes it.
  - **Witness:** be present at an oath, and later testify.
- **Found by:** the herald at the gate; a courier if you're a vassal; the muster camp (`party_visit_camps`, built, off);
  lords riding home when their days are done; an army melting away.
- **Chains into:** feuds with the old liege's house (D6); claims on the forsworn's lands (the claim layer's conquest
  kind); a siege lifted when service ends (D3). Expulsion of an oath-breaker by native's `ExpelClanFromKingdomDecision`,
  which the AI never proposes today (WORLD_STORY 1).
- **Builds on:**
  - Native: cohesion, the army call, influence, honour and relations.
  - Ours: musters as camps, option B's cohesion patch, the crier and Couriers.
- **Realism and fun:** forty days and scutage are real and simple [15][16]. Wars get a rhythm and a reason to strike
  early.
- **Effort and risk:** M. This changes war's pace a second time on top of option B, so the soak must show realms still
  take towns.
- **Decision: yes.** A soft season, where winter just costs more (recommended), or a hard one, where hosts disband?

#### D6. Feuds
- **Simulates:** a **feud** between two houses, or two villages:
  - **its cause:** native's blood feud from an execution, plus ours: kin killed in battle by a named lord, a raid on
    kin's village (D2), a broken betrothal (D7), a sack (D3);
  - **its heat:** rises with each blood, cools with time;
  - **the score of blood each side;**
  - **compensation offered.**
  
  Feuds pass to heirs.
- **Events:** `FeudBegan`, `FeudBlood`, `FeudCooled`, `FeudSettled` (by payment, duel or marriage), `FeudInherited`.
- **Quests:**
  - **Carry the blood money:** a chest that a hothead of the other house may try to stop, or you may rob.
  - **Stand as champion:** Parley's binding duel, built.
  - **The peace-weaver:** escort a bride whose marriage ends it (D7).
  - **The hothead's ambush:** warn the target, or join in.
  - **The boundary stone:** between two villages, STORYLINE side quest "The Moved Stone".
- **Found by:** rumour ("the two houses won't ride together"); a duel or an ambush between their men on the road
  (`Happenings` duel, built); consequences: they won't join each other's armies, and they vote against each other.
- **Chains into:** the claim layer's sides, which lean by relation (built), toward secession; a killing opens a
  succession (D10); a settlement by marriage (D7).
- **Builds on:** native blood feud (`SettleBloodFeudByRansomPayment`; read its behaviour first), relations, Parley duels,
  Happenings duels, and the side quest.
- **Realism and fun:** wergild and the duel are attested [26]. Feuds give lords personal histories the player can learn.
- **Effort and risk:** M. Relation spirals could break realms, so cap the heat.
- **Decision:** no.

#### D7. Marriages, dowries and widows
- **Simulates:** **alliances by marriage** (who married whom, and when), **dowries** promised and paid, **betrothals**
  (children promised, with the ages they'll marry at), and **widows** with dower lands under pressure to remarry [52].
- **Events:** `Betrothal`, `BetrothalBroken`, `DowryUnpaid`, `Widowed`, `WidowPressed`, `WidowRemarried`; `RoyalMarriage`
  (built).
- **Quests:**
  - **Escort the bride's procession:** town weddings, built.
  - **Carry the dowry:** a chest.
  - **The broken betrothal:** mediate, or carry the insult home.
  - **The widow's suit:** a widow pressed to remarry seeks protection for her dower. Your honour against a lord's favour.
- **Found by:** wedding processions; the crier for great matches; rumour; a courier if it's your kin.
- **Chains into:** marriage claims (built: the claim layer seeds one on a royal marriage); unpaid dowries become debts
  (D8) and feuds (D6); a marriage ends a feud (D6); a widow's lands draw suitors with claims.
- **Builds on:** native marriage barter and AI marriages, child heroes for betrothals (ledger only), town weddings, and
  the claim layer.
- **Realism and fun:** marriage was policy, and dowries and dowers were law [52]. It gives the courtship system
  consequences.
- **Effort and risk:** M. Native marriage AI may marry a betrothed child to someone else, so the ledger should treat that
  as a broken betrothal, not fight it.
- **Decision:** no.

#### D8. Debts and the cost of war
- **Simulates:**
  - **loans:** lords borrowing from town merchants (notables) and from each other, with sums, due dates and interest;
  - **aids:** levied on villages for a ransom or a war;
  - **wage arrears** owed to mercenaries.
  
  Native clan gold and the ruler's debt (which already drives mercenaries away) stay native. The ledger only adds who is
  owed, and moves gold with native actions.
- **Events:** `LoanTaken`, `DebtDue`, `Default`, `AidLevied`, `WagesUnpaid`.
- **Quests:**
  - **Collect a debt:** for a merchant. Persuade, threaten, buy the debt, or forgive it, and the lord remembers.
  - **Carry the silver:** a loan or a ransom.
  - **The aid:** as a fief holder, levy it from the villages or pay it yourself.
  - **The pledge:** a merchant holds a lord's pledged goods. Redeem them or take them.
- **Found by:** merchants' complaints (rumour); a courier when your lord asks for an aid; merchants refusing an army
  credit; mercenaries leaving (native).
- **Chains into:** unpaid wages make free companies (D12); aids feed grievance (D14); creditors back a rival (a new stress
  term for the claim layer); a defaulting lord's merchants may lose prosperity [53].
- **Builds on:** native clan gold, ruler debt, notables' gold and power, `GiveGoldAction`, and the jobs shell.
- **Realism and fun:** war ran on credit [33][53], and money becomes story rather than a number.
- **Effort and risk:** M. Gold flows could unbalance clans, so keep the sums small against native income and soak them.
- **Decision:** no.

#### D9. Captives, ransom and hostages
- **Simulates:** **captives** (who holds whom, the ransom set, the parole date and surety), **treaty hostages** (who, held
  where, under which treaty), and **exchange days**.
- **Events:** `ParoleGiven`, `ParoleBroken`, `RansomPaid`, `HostageGiven`, `HostageFreed`, `HostageEndangered`,
  `PrisonersExchanged`; `RulerCaptured` and `RulerFreed` (built).
- **Quests:**
  - **Carry the ransom:** a chest on a mule, which can be robbed.
  - **Bring back the parole-breaker.**
  - **Escort a hostage.**
  - **Rescue a hostage** when the treaty breaks.
  - **The exchange at the ford** [35]: WORLD_STORY's "pledge". Prisoners walk across one for one, and you can guard it
    or spring an ambush.
- **Found by:** a courier to the captive's kin; the crier for great captives; the exchange itself, as a scene; prisoners
  in a triumph; rumour.
- **Chains into:** ransom aids (D8, D14); a broken parole makes a feud (D6); a harmed hostage breaks a treaty (D11); a
  captive ruler needs a regent (D10).
- **Builds on:**
  - Native: ransom offers and value, prisoners, and blood feud.
  - Ours: CaptivityPresence, BaggageTrain, Ambush and Parley.
- **Realism and fun:** all of it is attested [33][35][36][37].
- **Effort and risk:** M-L. Native prisoner bookkeeping is fiddly, and ford positions are S5's data (via the
  coordinator).
- **Decision: yes, small.** Hostages are adult kin by default. Child hostages would need children as agents, which sit
  behind `property_children` (off since the first build; WISHLIST_SOCIETY_WAR "Taken for the first build").

#### D10. Succession by custom, with regents
- **Simulates:** per realm, a **custom**, an **heir line**, a **regent and council** when the heir is a child, and the
  ruler's health (built: `RulerFailing`).

  | Culture | Custom | Model |
  |---|---|---|
  | Empire | **Acclamation by the army** [17][18][19] | A general with a recent victory and a host near the capital can be proclaimed. Losers go to a monastery: out of politics, not shown maimed |
  | Vlandia | Eldest son | Primogeniture first; the vote only if there's none |
  | Sturgia | **Seniority within the family's generation** | A brother before a son, so uncle-against-nephew claims. Towns with a veche can refuse a prince [22] |
  | Battania | **The tanist** [23] | An heir named in life from his kin, so the contest starts before the death |
  | Khuzait | **The quriltai and a regent** [25] | A widow or brother rules for N days while the chiefs gather |
  | Aserai | The house's council | Brothers and sons, by consensus of the house's heads. *Lightly sourced: my general knowledge* |
  | Nords | **Acclamation at the thing** [26] | The strongest jarl of the royal kin |
- **Events:** `RegencyBegan`, `GatheringCalled`, `Acclaimed`, `SentToCloister`; `SuccessionOpened`, `SuccessionDecided`,
  `HeirOfAge` and the claim kinds (built).
- **Quests:**
  - **Witness to a death** and **Carry a letter** (built).
  - **Escort a deposed child** (WORLD_STORY, later).
  - **Ride to the gathering:** bring a chief's vote.
  - **Hide the heir.**
- **Found by:** the illness rumour days ahead (built); the crier; the mood line ("mourning"); the herald.
- **Chains into:** claims (built); feuds among the losers' houses (D6); the regent's marriage (D7).
- **Builds on:** native `KingSelectionKingdomDecision`, `GetHeirApparents` and clan strength; the claim layer.
- **Realism and fun:** successions are where medieval states broke, and different customs make each realm feel different
  with no new art.
- **Effort and risk:** M. It must follow the claim layer's first soak.
- **Decision: yes, small.** Do the deposed go to exile or a monastery (recommended), or something harsher? Is the Aserai
  custom acceptable?

#### D11. Envoys and treaties
- **Simulates:** **treaties** (truces with end dates, native tribute schedules, hostages given (D9), exchange days) and
  **envoys on the road** (party, gift, mission).
- **Events:** `EnvoySent`, `EnvoyArrived`, `EnvoyKilled`, `TruceEnding`, `TributeLate`, `TreatyBroken`; `PeaceMade` and
  `WarBegan` (built).
- **Quests:**
  - **Escort the envoy.**
  - **Carry the tribute.**
  - **Rob the tribute:** the outlaw's road.
  - **Witness the treaty** at a border place.
- **Found by:** a small party under a banner with a gift mule, recognised by its arms (`society_heraldry`); rumour ("an
  embassy rode for Lycaron"); the crier.
- **Chains into:** a killed envoy means war; a truce ending brings border raids (D2); a broken treaty endangers hostages
  (D9); peace lets soldiers go (D12).
- **Builds on:**
  - Native: `MakePeaceKingdomDecision`, `StartAllianceDecision` and tribute.
  - Ours: Couriers, Heraldry, and WISHLIST_SOCIETY_WAR 2 (messengers).
- **Realism and fun:** Byzantine gifts and titles, safe-conducts, the scandal of a murdered envoy [25][34]. Diplomacy
  goes on the road.
- **Effort and risk:**
  - **First cut, M:** native decisions apply as now, and the envoy is their visible carrier, so only harming it has
    consequences.
  - **Second cut, L:** outcomes wait for the envoy to arrive. This risks confusing the AI.
- **Decision:** only for the second cut.

#### D12. Free companies after the peace
- **Simulates:** idle soldiers: mercenary companies whose contracts ended at a peace, wages owed (D8), deserters, and each
  company's hunger and camp.
- **Events:** `CompanyLetGo`, `CompanyCamped`, `CompanyPlundered`, `CompanyHired`, `CompanyDispersed`.
- **Quests:**
  - **Buy them off** for a village.
  - **Hire them.**
  - **Hunt them** for a bounty.
  - **Point them at a war elsewhere.**
- **Found by:** rumour ("the company of X took Ryibelet's harvest"); their camp by the road; plundered villages.
- **Chains into:** raids (D2), hunger (D1) and grievance (D14). Hired again, they restart a war somewhere else.
- **Builds on:** native mercenary clans and deserter parties; OutlawPatrols, hideout and wilderness camp sites, bounty
  jobs, and Parley (they're soldiers, so they negotiate).
- **Realism and fun:** the Brabançons and routiers were every peace's scourge [32][47].
- **Effort and risk:** M. Minor clans must keep native clan logic, so spawn deserter-like parties from their roster
  rather than turn a clan bandit.
- **Decision:** no.

#### D13. Law: hue and cry, outlaws, sanctuary
- **Simulates:**
  - **outlaws:** who, the crime, where last seen (built: Society sightings);
  - **sanctuary seekers:** where, and days left;
  - **abjurers:** their road and deadline [6][7];
  - **villages** fined for not raising the cry [5].
- **Events:** `HueAndCry`, `Outlawed`, `SanctuaryTaken`, `Abjured`, `Pardoned`, `OutlawBandFormed`.
- **Quests:**
  - **Bounty** (built).
  - **Escort the abjurer** to the border.
  - **Gallows Morning** (STORYLINE side quest).
  - **Find the true thief.**
  - **The outlaw's offer:** join, or betray.
  - **For you as fugitive:** run for the temple. There you choose trial (native judgement) or abjuring. Stray from the
    given road and you're an outlaw anyone may kill [26].
- **Found by:** the wanted notice on the boards; the chase itself (villagers with tools behind a thief); an abjurer on
  the road with a cross; rumour.
- **Chains into:** outlaw bands reoccupy hideouts and raid (D2); hungry men swell them (D1); a pardoned outlaw can be
  recruited.
- **Builds on:** `Society/Law.cs` (witness, arrest talk), `OutlawPatrols.cs`, bounty hunters, Places and Townsfolk.
- **Realism and fun:** well documented [5][6][7], and crime gets a chase and an exit.
- **Effort and risk:** M. Agents chasing through markets is where NPC bumping shows (npc-audit's area), so cap chasers at
  about 6.
- **Decision:** light. Sanctuary in a lore-neutral world: yes (recommended) as "the temple's peace", unnamed.

#### D14. Town voices: grievance, riot, rising
- **Simulates:** per town, a **grievance** with its causes: hunger (D1), sickness (D4), a sack (D3), aids (D8), new
  masters, a preacher (D16). Also the balance of its notables (merchants, artisans, gang leaders). Native loyalty stays
  the number; the ledger keeps the *why*.
- **Events:** `Petition`, `FoodRiot`, `TownPacified`; `TownRestive`, `RebellionRose` and the hidden heir's rising (built).
- **Quests:**
  - **Carry the petition** to the lord.
  - **Calm the crowd:** talk, or gold.
  - **Arms for the rising:** WORLD_STORY's "Back the rising", later.
  - **Name the ringleaders:** inform on them.
- **Found by:** a crowd in the square (the crier's scene turned around); the mood line; rumour.
- **Chains into:** native risings, then the claim layer's hidden heir, then a new realm (built). A petition granted
  raises loyalty. A ringleader hanged leads to Gallows Morning.
- **Builds on:** native rebellion and loyalty, `WorldReach.Mood`, town events and Townsfolk.
- **Realism and fun:** the Nika riot and Novgorod's veche [19][22] show towns as political actors.
- **Effort and risk:** M-L. Crowd scenes and town fights are involved (`townfight` FAILED, not rerun).
- **Decision:** no.

### Later

#### D15. Feasts, fasts, pilgrimage and shrines
- **Simulates:** each culture's calendar of feasts (built) and fasts; **pilgrim flow** per road, which grows with feasts,
  sickness (D4) and penance; **shrine renown**, which grows with miracle rumours; and the stores of the **houses of
  hospitality** at the hermitages, which famine (D1) empties.
- **Events:** `FeastPeaceBroken`, `PilgrimageSwells`, `MiracleRumoured`, `RelicStolen`, `HouseOverwhelmed`.
- **Quests:**
  - **Three Shrines** (STORYLINE).
  - **Escort pilgrims.**
  - **The stolen relic.**
  - **The penance road:** clear a crime by walking unarmed to a far shrine [31].
  - **The false miracle.**
- **Found by:** bells and crowds; pilgrims on the roads (built); rumour of a miracle; a hermitage's lamp at dusk.
- **Chains into:**
  - **Sickness spreads:** pilgrims carry it (D4).
  - **Towns prosper:** a miracle draws visitors.
  - **Feuds:** breaking the feast-day peace costs honour and starts feuds (D6) [27].
  - **Outlaws:** relic thieves (D13).
- **Builds on:** `Festivals.HolyDay`, Places, pilgrims, the hermitages, the camp's rest and ChronicleBook (the chronicle
  read at a temple).
- **Effort and risk:** M. A feast-day peace touches AI war decisions.
- **Decision: yes.** How much religion? Recommended: institutions and customs, no named faiths or dogma.

#### D16. Preachers and dissent
- **Simulates:** per town, a **movement** around a wandering preacher. Followers grow with hunger, sickness, a sack, a
  harsh lord and aids, and the lord's tolerance decides the response. A persecuted movement can flee to a rival realm
  that shelters it and turn into a border war, as the Paulicians did at Tephrike [51]. The preacher's grievances are
  social (dues, lords' luxury); "heresy" is what the authorities call it.
- **Events:** `PreacherCame`, `MovementGrew`, `PreacherTaken`, `MovementFled`, `MovementArmed`.
- **Quests:**
  - **Hear him out.**
  - **Protect or betray him.**
  - **Carry his letters.**
  - **Bring him in:** the lord's job.
  - **Smuggle his people across the border.**
- **Found by:** a preacher with listeners in the square (native spots and animation, 621 `sp_notable_preaching_with_listeners`);
  rumour; the mood line.
- **Chains into:** riots and risings (D14); a sheltering realm's border war; a claimant who takes up the cause (the claim
  layer).
- **Builds on:** native preacher spots, `WorldReach.Mood`, D14 and the claim layer.
- **Effort and risk:** M. It's sensitive.
- **Decision: yes.** Religion in a world the game leaves unnamed. Recommended: unnamed beliefs, social grievances, no
  burnings shown.

#### D17. Coastal raiders and the ship levy (sailing)
- **Simulates:** per coastal district, its **raid memory**: paying raiders off makes the next raid likelier and richer
  [38]. Also the **ship levy** owed by coastal fiefs [49], and the readiness of the beacon chain.
- **Events:** `SailsSighted`, `RaidersPaid`, `ShipLevyCalled`.
- **Quests:**
  - **The Beacon Unlit** (STORYLINE side quest 8).
  - **Carry the payment** to the strand.
  - **Burn their boats.**
  - **Crew the levy ship.**
- **Found by:** sails off the coast, a lit beacon, villagers running their goods uphill.
- **Chains into:** aids (D8, D14) and hunger (D1).
- **Builds on:** War Sails naval parties and raids (to read), Naval in the world, RaidPresence and Parley.
- **Effort and risk:** M-L.
- **When:** Stage 2 item 6.
- **Decision:** no.

### Mechanics that support the stories (not generators)

These are good, but they don't make story by themselves. They are listed here so they aren't lost.

| Idea | What it is | Builds on | Effort | Decision |
|---|---|---|---|---|
| Remounts and steppe ways | Change to a spare horse when yours is blown (several per rider [48]); a Khuzait ring hunt; relay posts on Khuzait roads | Survival horse fatigue ("horse is blown" in 42 runs), Wildlife, Couriers | S-M | No |
| Tolls and protection money | A chain at a bridge; desert tribes paid as guides [39]; your own bridge toll | Wilderness's 3 tolls, `RoadRouting` | S-M | **Revisits decision 4.3** (AI caravans untolled) |
| Market days that matter | Village carts on market day: cheaper food, more supply; rival markets [12] | `Festivals.cs`, `TownMarketData`, `MarketSteer` | S-M | **Revisits D9** (visual only) |
| The labour calendar | Week-work, harvest boon-days, no fieldwork on feast days [1] | ALIVE_WORLD 2.4 (extends it) | S | No |
| Field mêlée tournaments | Teams in the open; a captured knight pays with horse and arms [46] | Contests, the joust, OpenWorldBattles | L | No |
| Court days | Votes resolve at a court day where lords gather outdoors at the keep's door (walk-in halls are out of scope); lobby in person | Native decisions, `KingdomCourt.cs` | L | Yes |
| Homage scene | Becoming a vassal before witnesses | Native vassal talk; kneeling clips (animations are parked) | M | No |
| Market inspector | Short-weight bakers in the pillory [2][10] | **Duplicates Storyline A, The Short Measure** | S in A | Part of A's pick |
| The winter round | A lord tours villages for dues in winter; squeeze twice and they rise [20][21] | Could be one of D8's quests | S | No |

### What I deliberately left out

- **Anything with a language model** (the user's decision, 2026-11-01): all text is templates over ledger state.
- **A lowborn start** (2026-11-02).
- **Story mode, and politics mods** such as Bellum Civile and Banner Kings: the claim layer is the route (WORLD_STORY 2).
- **Walk-in courts or halls:** out of scope, so scenes are set in squares, gates, yards and roads.
- **Mutilation on screen**, though true to Byzantium [17]. D10 uses exile or a monastery.
- **Named faiths, dogma, interdicts and excommunication.** See D15 and D16.
- **A fixed, written plot:** the user replaced it with the world story on 2026-11-01. STORYLINE_DESIGN's side quests are
  reused as templates with triggers (D6, D13, D15, D17).
- **Disease in siege camps, march rates, parley and ambush:** already built or decided.

### Which of these duplicate or extend existing work

| Item | Relation to existing work |
|---|---|
| E0 | Extends `WorldStory/` (events, chronicle, reach, director, quests) and STORYLINE_DESIGN 2 |
| D1 | Extends WORLD_STORY's grain quest and claim stress; feeds Storyline A |
| D2 | Extends ARMY_MOVEMENT 5 item 6 and WarMarks |
| D3 | Extends `SiegeSurrender.cs`; needs WISHLIST_SOCIETY_WAR 8's open decisions |
| D4 | Extends `SiegeAttrition.cs`'s fever to the whole map |
| D6 | Extends native blood feud; uses "The Moved Stone" |
| D7 | Extends the claim layer's marriage claims |
| D9 | Is the engine for WORLD_STORY's "pledge" |
| D10 | Extends `ClaimLayer.cs`; follows its first soak |
| D11 | Extends WISHLIST_SOCIETY_WAR 2 and Couriers |
| D13 | Extends `Society/Law.cs` (decisions 4.1, 4.4 kept) |
| D14 | Extends native rebellion and WORLD_STORY's "Back the rising" |
| D15 | Extends `Festivals.cs`, Places and pilgrims |

### Decisions for the user, in one place

1. **D2:** may AI lords forage from their own realm's villages, and may the AI ravage deliberately?
2. **D3:** may AI garrisons surrender on terms, and may AI besiegers grant a respite?
3. **D4:** how deadly is sickness, and may it kill lords?
4. **D5:** a soft war season (recommended) or a hard one?
5. **D9:** hostages are adult kin; keep children out (recommended)?
6. **D10:** do the deposed go to exile or a monastery (recommended)? Is the Aserai custom acceptable?
7. **D13, D15, D16:** religion as institutions and customs without named faiths (recommended); sanctuary yes; a dissent
   movement yes or no?
8. **2.2g:** may false rumours move AI decisions? (Open as WISHLIST_SOCIETY_WAR decision 5.)
9. **Order:** E0 with the claim layer's first soak, then D1, D2 and D3 (recommended), or another order.

---

## 5. Sources

Read in this pass unless marked. Quality varies, as noted in section 3. Where a mirror came up in search, the canonical
page is given.

**Daily life and law**
1. Historical Britain blog, "The English Manor Part 3: The Burden of the Serf" (week-work, boon-work, Frocester 1265). https://historicalbritainblog.com/the-english-manor-part-3-the-burden-of-the-serf/
2. Fordham Medieval Sourcebook, the Assize of Bread and Ale. https://sourcebooks.web.fordham.edu/source/breadbeer.asp
3. Fordham Medieval Sourcebook, the judgement of the pillory. https://sourcebooks.web.fordham.edu/source/judgepillory.asp
4. Bristol Museums, the 1347 charter (a baker punished for short weight). https://museums.bristol.gov.uk/narratives.php?irn=2658
5. Save My Exams, "Law Enforcement in Medieval England" (tithings, hue and cry, Statute of Winchester; a revision note, weak). https://savemyexams.co.uk/gcse/history/edexcel/18/revision-notes/crime-and-punishment-in-britain-c1000-present/c1000-c1500-crime-and-punishment-in-medieval-england/law-enforcement-in-medieval-england/
6. Medievalists.net, after *Law and History Review*, "Sanctuary and the Legal Topography of Pre-Reformation London". https://www.medievalists.net/2010/01/sanctuary-and-the-legal-topography-of-pre-reformation-london/
7. Atlas Obscura, "What It Was Like to Seek Asylum in Medieval England" (W. C. Jordan's ~500 abjurers a year). https://www.atlasobscura.com/articles/what-it-was-like-to-seek-asylum-in-medieval-england
8. Wikipedia, "Great Famine of 1315–1317". https://en.wikipedia.org/wiki/Great_Famine_of_1315%E2%80%931317
9. Medievalists.net, "Market failure during the Great Famine in England and Wales, 1315-7". https://www.medievalists.net/2012/11/market-failure-during-the-great-famine-in-england-and-wales-1315-7/
10. Wikipedia, "Muhtasib". https://en.wikipedia.org/wiki/Muhtasib
11. Harvard CMES, *The Muhtasib, Law, and Society in Early Mamluk Cairo and Fustat (1250-1400)*. https://cmes.fas.harvard.edu/publications/muhtasib-law-and-society-early-mamluk-cairo-and-fustat-648-8021250-1400
12. Bracton, *On the Laws and Customs of England*, vol. 3 p. 198 (Harvard Ames Foundation). https://amesfoundation.law.harvard.edu/Bracton/Unframed/English/v3/198.htm
13. *Legal Studies* (Cambridge), "Markets and the common law". https://core-cms.cambridgecore.org/core/journals/legal-studies/article/markets-and-the-common-law/35EF471AF8D76D15347ADD043243EEC6

**Politics and power**

14. Wikipedia, "Feudal aid". https://en.wikipedia.org/wiki/Feudal_aid
15. Britannica, "Knight service". https://www.britannica.com/topic/knight-service
16. The Magna Carta Project, clause 16. https://magnacarta.cmp.uea.ac.uk/read/magna_carta_1215/Clause_16?com=aca
17. Wikipedia, "Political mutilation in Byzantine culture". https://en.wikipedia.org/wiki/Political_mutilation_in_Byzantine_culture
18. byzantium.gr, "Numbers & Statistics about the Emperors". https://byzantium.gr/statage.html
19. Wikipedia, "Nika riots". https://en.wikipedia.org/wiki/Nika_riots
20. Wikipedia, "Poliudie". https://en.wikipedia.org/wiki/Poliudie
21. Wikipedia, "Igor of Kiev". https://en.wikipedia.org/wiki/Igor_of_Kiev
22. Wikipedia, "Novgorod Republic" and "Prince of Novgorod". https://en.wikipedia.org/wiki/Novgorod_Republic ; https://en.wikipedia.org/wiki/Prince_of_Novgorod
23. Library Ireland, "Tanistry". https://libraryireland.com/HistoryIreland/Tanistry.php
24. Wikipedia, "Gaelic Ireland". https://en.wikipedia.org/wiki/Gaelic_Ireland
25. Open Book Publishers, chapter on the Mongol empire (quriltai, Töregene, decimal army, nerge); Wikipedia, "Yam (route)". https://books.openbookpublishers.com/10.11647/obp.0074/ch5.xhtml ; https://en.wikipedia.org/wiki/Yam_(route)
26. Wikipedia, "Medieval Scandinavian law"; Viking Answer Lady, "Hólmganga and Einvigi". https://en.wikipedia.org/wiki/Medieval_Scandinavian_law ; https://vikinganswerlady.com/holmgang.shtml

**Religion**

27. Wikipedia, "Peace and Truce of God". https://en.wikipedia.org/wiki/Peace_and_Truce_of_God
28. Encyclopedia.com, "The Peace of God and the Truce of God". https://encyclopedia.com/history/news-wires-white-papers-and-books/peace-god-and-truce-god
29. RTÉ Brainstorm, on Innocent III's interdict; *Transactions of the Royal Historical Society*, "King John's reaction to the interdict on England". https://www.rte.ie/brainstorm/2021/0129/1193824-pope-innocent-iii-papal-interdict-church-lockdown ; https://www.cambridge.org/core/journals/transactions-of-the-royal-historical-society/article/king-johns-reaction-to-the-interdict-on-england/59BF0E0B4F4F6DB8BDB2D3E84C9F2806
30. The Rule of St Benedict, ch. 53 (OSB archive); University of Sheffield, "Cistercians in Yorkshire: hospitality". https://archive.osb.org/rb/text/rbeaad1.html ; https://cistercians.shef.ac.uk/cistercian_life/monastic_life/hospitality/index.php
31. Wikipedia, "Pilgrim badge"; London Museum, "Medieval pilgrim shell tokens and St James' Way". https://en.wikipedia.org/wiki/Pilgrim_badge ; https://londonmuseum.org.uk/blog/medieval-pilgrim-shell-tokens-and-st-james-way
32. Wikipedia, "Third Council of the Lateran". https://en.wikipedia.org/wiki/Third_Council_of_the_Lateran

**Diplomacy**

33. MoneyWeek, "4 February 1194: Richard the Lionheart is ransomed" (popular; the revenue ratio is 2-3x across sources). https://moneyweek.com/425142/4-february-1194-richard-the-lionheart-is-ransomed
34. GlobalSecurity, "Byzantine Diplomacy"; Wikipedia, "De Administrando Imperio". https://www.globalsecurity.org/military/world/europe/byz-diplomacy.htm ; https://en.wikipedia.org/wiki/De_Administrando_Imperio
35. Wikipedia, "Arab–Byzantine prisoner exchanges" (al-Tabari on the Lamos, 845). https://en.wikipedia.org/wiki/Arab%E2%80%93Byzantine_prisoner_exchanges
36. Adam J. Kosto, *Hostages in the Middle Ages* (Oxford, 2012), catalogue record; The History Jar, "Medieval hostages" (the Treaty of Norham). https://openlibrary.org/isbn/9780199651702 ; https://thehistoryjar.com/2022/09/21/medieval-hostages/
37. Helena P. Schrader, "The role of ransoms in medieval warfare" (a blog); War History Online, "What happened to prisoners of war in medieval England". https://englishhistoryauthors.blogspot.com/2015/11/the-role-of-ransoms-in-medieval-warfare.html ; https://www.warhistoryonline.com/medieval/happened-prisoners-war-medieval-england.html
38. Wikipedia, "Danegeld". https://en.wikipedia.org/wiki/Danegeld
39. eHRAF World Cultures (Yale), "Rwala Bedouin" (khuwa); Wikipedia, "Bedouin" (ghazw). https://ehrafworldcultures.yale.edu/cultures/md04/summary ; https://en.wikipedia.org/wiki/Bedouin

**Warfare**

40. Aubrey Research, "Siege of Stirling Castle 1313" (the Midsummer 1314 agreement; popular, terms vary by source). https://www.aubreyresearch.com/battlefields/b842fdf7-53c9-45e1-9c0f-d6f4f7b82862
41. Lieber Institute, West Point, "The Sack of Cities: Laws of War and Evolving Attitudes in Historical Perspective". https://lieber.westpoint.edu/sack-cities-laws-war-evolving-attitudes-historical-perspective/
42. English Heritage, "Siege warfare" (Kenilworth 1266). https://english-heritage.org.uk/learn/story-of-england/medieval/siege-warfare
43. Wikipedia, "Black Prince's chevauchée of 1355". https://en.wikipedia.org/wiki/Black_Prince%27s_chevauch%C3%A9e_of_1355
44. Wikipedia, "De velitatione bellica"; Lucas McMahon (CEU, 2016). https://en.wikipedia.org/wiki/De_velitatione_bellica ; https://ams.ceu.edu/2016/McMahon.pdf
45. Bernard S. Bachrach, "Caballus et Caballarius in Medieval Warfare" (De Re Militari); "Logistics" (Hundred Years' War site; secondary). https://deremilitari.org/?p=1266 ; https://www.macs.hw.ac.uk/~hwloidl/hundredyearswar.com/Books/History/Logistic.htm
46. World History Encyclopedia, "Sir William Marshal". https://www.worldhistory.org/Sir_William_Marshal/
47. Wikipedia, "Brabançons". https://en.wikipedia.org/wiki/Braban%C3%A7ons
48. Wikipedia, "Mongol military tactics and organization" (remounts; estimates vary). https://en.wikipedia.org/wiki/Mongol_military_tactics_and_organization
49. Wikipedia, "Leidang"; University of Bergen, Landslov jubilee, "Leidang". https://en.wikipedia.org/wiki/Leidang ; https://landslovjubileet.uib.no/en/landevernsbolken/leidang

**Added for the simulation pass**

50. TheCollector, "The Plague of Justinian"; Procopius, *History of the Wars* II.22-23, via LibreTexts *Plague Diaries* (popular and primary; the death figures are disputed). https://www.thecollector.com/plague-of-justinian-byzantine-empire/ ; https://human.libretexts.org/Bookshelves/Literature_and_Literacy/Poetry_Plays_Essays_and_other_Genres/Plague_Diaries%3A_Firsthand_Accounts_of_Epidemics_430_B.C._to_A.D._1918_(Johnson_Ulrich_and_Ulrich)/01%3A_Chapters/1.02%3A_During_these_times_there_was_a_pestilence-_History_of_the_Wars
51. Wikipedia, "Paulicianism" and "Battle of Bathys Ryax". https://en.wikipedia.org/wiki/Paulicianism ; https://en.wikipedia.org/wiki/Battle_of_Bathys_Ryax
52. The National Archives (UK), Magna Carta 1215, translation (clauses 7-8: widows, dower, remarriage). https://www.nationalarchives.gov.uk/education/resources/magna-carta/british-library-magna-carta-1215-runnymede/
53. Wikipedia, "Bardi family" and "Compagnia dei Bardi"; Britannica, "Peruzzi family" (dates and sums conflict; Hunt 1990 revises the story). https://en.wikipedia.org/wiki/Bardi_family ; https://en.wikipedia.org/wiki/Compagnia_dei_Bardi ; https://www.britannica.com/print/article/453334

**From this repo** (native facts and the mod's state):
- `CalradiaWorldEngine/src/Gameplay/WorldStory/` (`WorldEvents.cs`, `ArisingTemplates.cs`, `ArisingQuest.cs`, `WorldReach.cs`,
  `Chronicle.cs`, `WorldStoryBehavior.cs`) and `Knowledge/Fact.cs`, read for section 2.1.
- `tools/design/WORLD_STORY.md` (section 1 is native politics from the decompile), `STORYLINE_DESIGN.md`,
  `WISHLIST_SOCIETY_WAR.md`, `WISHLIST_WORLD.md`, `ALIVE_WORLD.md`, `ARMY_MOVEMENT.md`, `CITIES_1200.md`,
  `THINGS_TO_DO_STATUS.md` and `GOAL_OPEN_WORLD.md`.
- Type and method names in the installed 1.5.6 `TaleWorlds.CampaignSystem.dll`.
