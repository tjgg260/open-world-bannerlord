# Native incidents in the world: the router (incidents_in_world)

Owner: things-todo-wild (R-147 addendum, defect D153). Switch: `incidents_in_world` (0, off while built; not yet run in a game).
The per-incident table: shared notes `roadmap/R147_INCIDENTS_TABLE.md`. It covers all 101 land incidents of 1.5.6: who
stages each, where, with whom, and the cost.

## Player moment
"Leaving the village, a man runs after me shouting. One of my soldiers stands there red-faced with a hen under his arm.
I tell him to hand it back and toss the villager a few coins."

Native's choice and its effect stay; the popup over the world goes (the user, 12-01: no menus except dialogue).

## How native picks one (decompiled, TaleWorlds.CampaignSystem 1.5.6)
1. A trigger fires:
   - leaving or entering a settlement through its menu, 50%;
   - the end of an encounter's conversation, or a won field battle, 50%;
   - hourly while waiting or in your siege, 14.3%.
2. `IncidentManager.TryInvokeIncident(trigger)` then checks three things:
   - the global cooldown (`DefaultIncidentModel`, 8-15 days);
   - the incident's own cooldown (60 days, or once a game);
   - `CanIncidentBeInvoked()`, which also sets the text variables.
3. It picks one at random and calls the private `InvokeIncident`, which sets `MapState.NextIncident`.
4. Campaign.Tick starts it only while the MapState is the active state.
5. Inside an option, `Incident.InvokeOption(i)` runs its effects and consequence, then `IncidentResolved` starts both
   cooldowns.

In our world, `PhysicalIncidents` (alive_incidents=1, shipped) takes the incident off the MapState. It stages 16 of them on
the road and shows the rest at once. Either way the choice is a popup: D153.

## The router (this switch)
A prefix on `IncidentManager.InvokeIncident(Incident)` (`PhysicalIncidents.Router.cs`) offers native's pick to the lanes
that stage incidents in the world. A lane that takes it keeps it from the MapState, so it never pops up.

**The interface** (agreed with R-151 in CAMP_EVENING.md section 4):
```csharp
PhysicalIncidents.Route(string key, Func<Incident, Func<int, List<TextObject>>, bool> handler);
PhysicalIncidents.Unroute(string key, handler);
```
- **The key:**
  - It is an incident id (`incident_broken_wagon`), a trigger (`trigger:DuringSiege`) or a type (`PartyCampLife`).
  - Handlers are asked id first, then trigger, then type.
  - Within a key, they are asked in the order they registered, and each handler once.
  - The same method registered again under the same key replaces the old one.
  - Rules: `Logic/IncidentRoutes.cs`, xUnit in `IncidentRoutesTests`.
- **The handler** returns true to own the incident.
  - It runs inside native's campaign event: a menu option, the hourly tick or a battle's end. Queue the incident there and
    stage it later.
- **`resolve(i)`** runs native's `InvokeOption(i)` and returns its result texts.
  - `resolve(-1)` resolves the incident unseen: its cooldown, no effect.
  - Only the first call counts (`IncidentResolveOnce`).
  - An incident is counted in PhysicalIncidents' Taken, Resolved and Ignored.
- **While a lane holds an incident:** native starts its global cooldown only in IncidentResolved, so the router holds
  `_lastGlobalIncidentCooldown` 2.1 campaign days from the take (`Logic/IncidentHold`). It never shortens it, and it does
  nothing if the handler resolved at once. Resolving sets native's own cooldown.
- **Lifetime:** all routes are cleared at every campaign start (GameplayHost.OnGameStart, `ResetRoutes`). Register from
  your campaign behaviour, while your own switch is on.
- **Unclaimed incidents** go native's way, so PhysicalIncidents takes them as before.
- **If the prefix never runs** (a JIT that inlined the method), `PhysicalIncidents.Update` offers what it finds on the
  MapState to the same handlers, once per native roll (`IncidentManager.ActiveIncidentSeed`). The log line names the path:
  `alive: incident <id> (<type>) taken by <Class>.<Method> via prefix` or `via map screen`.

**Who registers** (the table decides by who is in the scene, not by native's type):
| lane | key | incidents |
|---|---|---|
| R-151 camp_incidents (army-movement-build) | 30 incident ids (listed in the table) | your own men: the camp fire, the field after a battle |
| R-146 siege-works | `trigger:DuringSiege` | the 4 siege incidents and bloody_flux |
| R-147 things-todo-wild | its own ids, plus the generic dialogue bridge (to build) for what is left | road, travel, leaving and arriving |

## The dialogue bridge (`incidents_dialogue`, 0; D153)
Player moment: "As I ride out of Calioc a man jogs after me, waving. 'A word, friend!' He tells me what happened, and I
answer with one of the choices in a real conversation. No popup."

What it changes: wherever PhysicalIncidents would show native's popup over the world, a person speaks the incident instead
(`Alive/IncidentTalk.cs`). Rules: `Logic/IncidentTalkRules.cs`, `IncidentTalkRulesTests`.
- **Who speaks:**
  - A staged incident (the broken wagon, the mourners...): the first of its people, as you walk up (PhysicalIncidents' meet).
  - The rest: one of your own men for camp life, food, sickness, the march, after a battle, dreams and signs, a siege, or a
    DuringSiege or LeavingBattle trigger. A man already walking with you if one is within 80 m, else the best regular of
    your roster, in his armour and on foot.
  - Otherwise a local of the nearest village or town.
- **Where they come from:**
  - Walking or slow (up to 3 m/s): from behind you, 35-55 m off and out of view, jogging up at 3.2 m/s.
  - Riding: waiting ahead, 140-200 m on and out of view; they walk to you when you come within 18 m.
  - The talk opens at 3 m.
  - A speaker who can't reach you (past 260 m, or after 150 s) lets it pass unseen: native's cooldown, no effect, as a
    staged one ridden past.
- **The talk** is native's own:
  - The speaker opens with the row's own spoken words (`Logic/IncidentOpenings.cs`, all 101 rows; IncidentOpeningsTests).
    Each is short and in the speaker's voice, fitting their role ("Captain, look at this bread. Maggots."). It is never
    native's second-person narration ("As you ride off...", relay 12-02). The row also decides who brings it: one of your
    men or a local, and a woman for a woman's voice.
  - Another mod's incident with no row gets a hail ("Captain, a word." / "A word, friend!") and its title as the topic.
  - Native's choices become your lines (up to 6), each with native's hint of its effects as the line's tooltip.
  - Your choice runs `Incident.InvokeOption`: its effects and cooldowns, as the popup did. What it returns becomes the
    speaker's last line, not chat messages.
  - Then the speaker walks off and fades out of view. A staged cast leaves as before.
- **A talk left without a choice:** the speaker waits 90 s to be spoken to again (Talk, the `incident_talk` handler, which
  claims only him). After that it passes unseen.
- **While a talk is live,** PhysicalIncidents holds the next incident, as it did with the popup: native shows one at a time.
- **Proof:** to do. An unforced run word with a test-forced incident (as the existing incident word does) and
  incidents_dialogue=1. It passes when the log has `spoken by` then `resolved` and no `MultiSelectionInquiry` for it. Its
  pair arm runs at 0 (the popup).

## Not built yet
- **The openings' recordings:** the lines are text only until ambient-talk records them. The list to record, one clip a
  row with its voice, is `tools/design/INCIDENT_OPENINGS_VOICES.tsv`, generated from IncidentOpenings.cs.
- **The per-row scenes** (table waves 1-3).
- **`incidents_world_pace`** (the table's Finding 1, the relay's decision). A campaign day is about 47 real minutes, so
  native's 8-15 day global cooldown means one incident every 6-12 hours of play.

## Proof (to do)
- Compile and xUnit: in a no-game slot.
- Game: an unforced run word with a handler registered for a type that fires on leaving a village.
  - It passes when the log has `taken by ... via prefix` and `resolved (routed)`, and no `MultiSelectionInquiry` for
    that incident.
  - Its pair arm runs at `incidents_in_world=0`.
