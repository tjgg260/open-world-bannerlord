# Town idles (town_idles, R-94)

**The player moment:** I walk into Sargot's market at mid-morning. A man waits by a stall with his hands behind his back,
two women stand talking, and a beggar sits against the ground by the well. At dusk a joke goes round and someone laughs. In
the tavern a man dances while the others cheer.

**Pillar:** people with routines. Nobody stands stiff and still.

**Source:** Persistent Bannerlord's animation menu (`pb_animations_1.xml`, `pb_action_sets.xml`, taken with their permission
on 2026-11-29; credit them in releases). We take only their mapping of actions to clips. New clips are parked by the user,
so we use only clips the game already ships.

**Code:**
- Rules: `Gameplay/Alive/TownIdleRules.cs` (pure; tested by xUnit `TownIdleRulesTests`).
- Player: `Gameplay/Alive/TownIdles.cs`.
- XML: `ModuleData/action_types.xml` and `action_sets.xml` (the `act_cwe_*` entries).
- Test word: `play:town_idles`, with the off arm `play:town_idles_off` (`Gameplay/Tests/AutoTestTownIdles.cs`).

**Switch:** `town_idles`, default 0.

## 1. Their 107 menu actions, mapped (`tools/anim/town_idles/pb_menu_map.tsv`)

- **75 play native clips.** Each of them already has a native action.
- **32 need Persistent Bannerlord's own `animations*.tpac`:**
  - nine guard idles and the spear guard idle;
  - eight sitting idles, three floor sits and the beggar's sitting idle;
  - the three noble standing idles, eating, drinking and looting;
  - two of the three tavern drinks (`anim_sit_idle_tavern_drink2/3` are named by no native action);
  - the ramrod thrust and the old-age death.
- The 32 are parked with the user's new-clip decision. When that opens, the guard idles and the beggar's sitting idle are the
  first to take.

Native actions already reach almost every town person. Every town set (`as_human_villager`, `_guard`, `_beggar`,
`_villager_in_tavern` and the women's) inherits from `as_human_warrior` through `as_human_hideout_bandit`. That chain already
holds talk-to 1-5, gossip, listen, the floor sits with their sit-down and stand-up, the tavern drink, the taunts (laugh,
bow, respect, pointing), cheering, and the native work clips. They needed no XML, only someone to play them.

Two kinds needed XML of ours. Both use native clips and are added to `as_human_warrior`, the way Persistent Bannerlord and
our 360-degree swings add theirs:
- **`act_cwe_idle_m_1` to `act_cwe_idle_m_6`:** the lord's `anim_lord_idle_1` to `_6`. They are hands behind the back, a
  second stance, arms at the sides, arms crossed, hands on hips, and in thought. Natively only `as_human_lord` and the rural
  notables have them. Women use native's own `act_stand_5`, `_6`, `_7` and `_10`, which their sets map to `stand_female_*`.
- **`act_cwe_dance_norse`:** `anim_tavern_dance_norse`. Natively only dancers and musicians have it. This also fixes
  TavernExtras' dance: it asked a patron for `act_dance_norse`, found no clip, and he stood still. With `town_idles` on, it
  falls back to ours.

The fixture `tools/anim/town_idles/native_town_actions.tsv` is made by `native_actions.py` from native's `action_sets.xml`
with ours merged in. It gives each action's clip in 17 town sets. The tests check that every action the rules can play
resolves in the sets of the people it is played on, and that every clip is one native already plays.

## 2. Who, where, when

Roles come from the person's native action set and location (`TownIdleRules.RoleOf`):

| Role | Comes from |
|---|---|
| Guard | guards, unarmed guards, bodyguards |
| Beggar | the beggar sets |
| Tavern-goer | the tavern sets, or a villager whose location is the tavern |
| Townsman or townswoman | the other villager sets |
| None | sellers, smiths, artisans, keepers, barmaids, musicians, dancers, preachers, lords, notables, gang leaders, children (ChildPlay has them), anyone carrying something in their arms or holding a staff, and plain soldiers (`as_human_warrior` has no talk clips) |

The hours are dawn 5-8, day 8-17, evening 17-22 and night 22-5.

| Idle | Who | When | Needs | Time |
|---|---|---|---|---|
| stand | townsfolk, tavern-goers | all hours | | 8-16 s |
| watch | guards | all hours | | 10-20 s |
| talk (talk-to 1-5; the other listens, or gossips one time in three) | townsfolk, tavern-goers, guards | dawn to evening | a partner within 3 m | 10-20 s |
| gossip (gossip; listen) | townsfolk, tavern-goers | dawn to evening | a partner | 10-20 s |
| joke (talk, then listen; the partner listens, then laughs) | townsfolk, tavern-goers | evening | a partner | 9-13 s |
| rest (sit down on the ground, sit, stand up; weight 2) | townsfolk | evening | level, dry, out of doors | 25-60 s |
| beg_sit (the same) | beggars | dawn to evening | flat, dry | 60-180 s |
| beg_stand (the beggar set's own idles) | beggars | all hours | | 10-20 s |
| cheer (high cheers; women the crowd cheers) | tavern-goers | evening, night | 3 or more people within 7 m | 3-6 s |
| dance (Norse) | tavern-goers, men | evening, night | a crowd of 3; one dancer at a time | 15-30 s |

## 3. How it plays (`TownIdles.cs`)

- **Who gets an idle:** every 0.5 s, people who are active, within 45 m of the player, on no point, not mounted, with no
  action on channel 0, not taken by a scene, and still for 3 s.
- **Limits:** 20 s after their last idle before another. At most 8 posed at once, and at most 2 begun in a tick.
- **A pair:** the partner is the nearest such person within 3 m. They face each other, and both run the same time.
- **Held while posed (IdleHold):** native's walking moves people by the same scripted position we would hold them with
  (`AgentNavigator.SetTargetFrame` calls `SetScriptedPositionAndDirection`; `SetTarget(null)` calls `DisableScriptedMovement`),
  and it re-thinks on its own timer. So in run 20261130_071909 people walked off mid-idle: 6 of 7 idles were cut. Now a
  posed person's daily group gets our `IdleHold` behaviour, which native's own Think picks while it is held (availability
  10,000). It sets no target. Let go, its availability is 0 and the next think (within 2 s) gives back walking and strolls.
- **A floor sit:** on top of the hold, the person is held to the spot by a scripted position. If cut short, they stand up
  first. The scripted position is released only if it is still ours.
- **Level ground:** the scene's ground height under the feet and 0.6 m to each side (terrain and paving alike): all within
  0.2 m of the feet and 0.15 m of each other. The first version asked the terrain only, which refused every floor sit on
  Sargot's cobbles.
- **Drawn into a talk:** someone in a plain stand or watch, alone, may be the partner of a neighbour who stops by. Their
  stand ends as finished, and the talk begins.
- **Ending:** an idle ends at its time, or at once when the person moves (over 0.3 m/s), takes a point, or a scene takes
  them. A foreign action on their channel means a scene or conversation took them: we then touch nothing of theirs.
- **Strolling:** while an idle holds someone, UsablePoints does not send them strolling.
- **Missing clips:** a missing clip is refused and logged, at most 40 lines a visit.
- **Cost:** the loop only reads agents. A plan is allocated only when an idle begins. There is no LINQ on the tick.

## 4. Persistent Bannerlord's own clips (town_idles_pb, R-144)

**The player moment:** a gate guard shifts his weight and rolls his shoulders instead of the two native stances; a beggar
slumps by the well in his own way.

- **What plays** (`town_idles_pb`, default 0, with `town_idles` and `pb_assets`; men only):
  - "watch" takes PB's guard idles 1-9 two draws in three (`TownIdleRules.GuardActionPb`);
  - "beg_sit" takes PB's beggar sitting idle two in three;
  - "rest" takes PB's floor sit k one in two, between native's own sit-down k and stand-up k.
- **Why men only:** women's sets play the _4 floor clips, so a PB seated pose after them could jump. Women keep native's.
- **The clips:** in PB's `animations_2.tpac`, staged in the companion `CalradiaWorldEnginePB` (R-139).
- **Our actions:** our own names `act_cwe_pb_*`, in the companion's `cwe_pb_idle_types.xml` and `cwe_pb_idle_sets.xml`
  (made by `tools/anim/town_idles/gen_pb_idles.py`, added to `as_human_warrior`, new names only).
  `check_pb_module.py` fails a clip that is in no staged pack.
- **Fallback:** a plan whose clip a person's set lacks replays as the native plan for the same draw (`TownIdles.PbFellBack`).
- **Mapped, nothing plays them yet:** the noble idles (for the hall, R-118) and the spear guard idle.
- **Not taken:** eating, drinking, looting and the ramrod thrust are in `animations.tpac`, which also replaces four native
  villager clips; they wait for a repack under new names. Tavern drinks 2 and 3 are native clips already (act_sit_4-7).
- **Proof:** xUnit (4 tests: pb off unchanged, only the three idles change, all nine guard idles drawn, every action
  declared and listed). In game: `play:town_idles_pb` (stage the companion with `tools/assets/pb/stage_pb.ps1`). The off
  arm is `play:town_idles`.

## 5. Proof

- **Offline:** xUnit `TownIdleRulesTests` passes 66 tests (the full suite 808 of 808 on 11-30, with the clip-ran-out and why-not rules): roles, hours, the menu's rules, the floor sit's clip numbers, pair
  timing, who may begin and when an idle ends, and every action and clip in the fixture.
- **Run 20261130_071909 (vc12 run 4), FAIL:**
  - The XML merged: 84 set-action pairs, and no clip was missing.
  - Idles began by themselves: 3 at 10:00 and 4 at 19:00.
  - But 6 of 7 were cut short, and only "stand" was seen.
  - The causes: native's walking (above), and the terrain-only ground test.
  - The fix is in the code above; the off arm failed, as it should.
  - The word now logs why each idle was cut (moved, scene, point, scripted, far, partner, left) and counts only the kinds
    begun in the word itself.
- **Run 20261130_223601 (vc13 run 3), FAIL:**
  - At 10:00, 1 began in 90 s.
  - At 19:00, 4 began and all 4 were cut as "scene". Each cut came about 1 s after its begin: the cut lines are ~21 s
    apart, the 20 s cooldown plus one check. Only one person was posed at a time.
  - Only stand and rest were seen.
  - R-144's PB clips were on, but they change only watch, rest's sit and beg_sit. Three of the four cuts were plain
    stands, so R-144 is not the cause.
  - The likely cause: native's lord idles and floor clips don't loop. When one runs out, the engine hands the person on
    to the clip's continue-to action or to his own stand, and our check took that for a scene.
  - **The fix (vc14):**
    - a step's continue-to chain counts as ours;
    - when our clip has run out and nothing else holds him, a timed step puts its action back on (at most 30 times a
      step) and a clip-length step goes on to the next;
    - the same applies when the clip runs out to no action;
    - the tick wakes at a clip's end;
    - pure rule: `TownIdleRules.Foreign`.
  - **Diagnostics added:**
    - a scene cut now logs the action that took him, over which of ours, and how far into our clip;
    - the word records "clips put back on" and "not idled" by first reason (`TownIdleRules.WhyNot`: walking, action,
      point, rested...);
    - the log names up to 12 actions that still people carry ("still but in ...").
    - So the next run says what kept people out at 10:00 if it is still low.
- **In game, next:** `play:town_idles` (`set:town_idles=1`, started in Sargot). It checks:
  - the XML merge, in the game's own sets;
  - idles begin by themselves at 10:00 and at 19:00;
  - none is refused;
  - most run their time;
  - nobody slides;
  - nothing of ours is left behind.

  The off arm must fail.

**Not checked:**
- how the lord idles read on commoners;
- whether the floor sit's sit-down runs straight on into its sit (so we hold each step for its clip's length);
- that `IdleHold` keeps a walker put in game (native's Think picks it by weight; offline it is untestable);
- floor sits on cobbles, now allowed by the scene-ground test, which is not yet seen in game;
- a picture beside native;
- whether the vc13 cuts were clips running out (fixed) or another system's action laid over ours within a second. If it
  is the second, the new cut line names it, and the cut stays a cut;
- why few people qualify at 10:00 (the new "not idled" tally will say); no rule was loosened for it blind.

## 6. Carriers' loads (carry_loads, R-144)

- **Player moment:** in Sargot's market a woman goes by with a pitcher on her head, a man with a basket on his back, another
  with a bolt of cloth at his side. Before, every carrier was a man with the same rolled bed on his shoulder.
- **What native does:** its town carriers draw from two lists (`Helpers.SettlementHelper.StuffToCarryForMan` / `ForWoman`)
  and get the carrying walk for the load (`CommonTownsfolkCampaignBehavior.GetActionSetSuffixAndMonsterForItem`). Every walk
  has a male and a female set (`as_human[_female]_villager_carry_*`, `_with_backpack`).
- **What we do (`CarryLoads.cs`, `AlivePeople.Spawn`):**
  - Street carriers (WorkLife's carters, DistrictCrowd's one in twelve) take native's man list without its spear and axe
    (items, which would be wielded), plus the pumpkin native maps but never draws.
  - One carrier in three is a woman, as for other townsfolk. Women take native's woman list plus the pitcher on the head.
  - A workshop's carrier carries his trade: hides (tannery), cloth (weaveries), a pitcher (presses, brewery), a pot (potter).
  - The miller keeps his sack stand-in (native has no sack).
  - A load whose prefab or walk is missing keeps the rolled bed (`CarryLoads.FellBack`).
  - Spawn time only; nothing per tick.
- **Proof:** xUnit `CarryLoadsTests` (21: every load has native's walk, nothing wielded, every list drawn, no load takes
  more than a third of the street, each trade's goods). In game: `play:carry_loads` (pins carry_loads=1; start in Sargot) runs
  play:town_idles and asks besides: every load's prefab and walk exist for men and women; carriers came by themselves with
  two or more kinds of load; none kept the rolled bed. Off arm `play:carry_loads_off` (records only).
- **Not checked:** the pitcher and the pumpkin are in no native draw list (native maps their walks), so how they sit is
  unseen, the pitcher on a woman most of all; a picture beside native.

## 7. Children's bodies (D159, no switch)

The user, 12-02: "children are still being shown as adults in the game it's really weird". Native gives a child two things
(`CommonTownsfolkCampaignBehavior.CreateMaleChild`, via `LocationCharacter`): a body, `Character.GetBodyProperties(Equipment,
seed)`, and an age drawn from `AgeModel.GetAgeLimitForLocation(child, ..., "Child")`. `Mission.SpawnAgent` puts that age on that
body. `AlivePeople.Spawn` gave the child skeleton and action set but neither of these. SpawnAgent then built the body from the
template's face key, whose range is an adult's, so a child walked about grown. `AlivePeople.AsChild` now does what native does,
for every child spawned through `AlivePeople.Spawn`: DistrictCrowd, TownLife's child play, WorkLife's village children and
Triumph's crowd. The roadside lost child (`Happenings.Person`, `child: true`) now gets the child skeleton, action set, body and
age too. `ChildAges.Pick` is pure (xUnit `ChildAgesTests`): native's draw (max excluded), always under 14.

- **Proof:** `play:children` (start in Sargot). Children come by themselves; none is grown; each is shorter than the grown
  people near the player. Shots `children_square_6m` / `_4m` show a townsman between two children.
- **Not fixed:** native forces any agent under teenage to age 27 while the mission is in Battle, Duel, Tournament or Stealth
  mode (`Mission.SpawnAgent`). The world runs in StartUp, so only children spawned during a fight are hit.
