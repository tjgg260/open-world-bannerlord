# R-157 The virtual playtest

**The user, 2026-12-01 ~23:4x:** "is there any way for you to spot all of this without playtesting?"

**Goal:** catch what a player would notice before the user plays. The test is tonight's vc14 playtest. Replayed on vc14, this
should find at least 8 of the user's 10 notes, with only a few false alarms.

**Owners:**
- faster-builds-2: the rides, the shots, and the in-run counters (this doc);
- R-140: the design-rule gates on the plan data;
- the relay: the review rubric.

## What it is

The virtual playtest is three layers, run over one build:

| Layer | Where it runs | Who |
|---|---|---|
| 1. Design rules: offline gates on the plan data | no game | R-140 (and R-156 / R-154 owners) |
| 2. In-run counters: read-only, on the ride | game, R1 route | faster-builds-2 |
| 3. Player-eye review: shots at eye height, judged against native and KCD2 | game shots, then review agents | faster-builds-2 (shots), relay (rubric) |

## Layer 2 and 3: the game side (this lane)

### Two rides, not one

The R1 frame ride must stay clean. Shot words cost frames (memory note shot-words-cost-frames), and a ride that stops for shots
no longer measures streaming at riding speed. So the game side is two runs of the same R1 route (town_V1 → village_V6_2 →
village_V1_1 → town_V1), back to back on the same DLL and world:

- **R1 frame ride:** as today, plus the read-only counters below. It gives the frames per 360 m window, the boredom gaps, the
  pop-in events, the idle share and the popups. It takes no shots.
- **Playeye ride:** the same route, with the word `playeye`.
  - Every ~20 s of riding (240 m at 12 m/s) the rider stops and takes three eye-height shots: dawn (6:00), noon (12:00) and
    dusk (19:00).
  - Each shot faces the way he rides.
  - The hour is forced, with the director easing it over 2 s and the environment probe refreshed, as the pair shots do.
  - Each stop also writes the shot's census, as the referee does today, so a shot can be checked against the placements.

### The counters (both rides; all read-only, no switch)

| Counter | What it logs | Source | Catches |
|---|---|---|---|
| boredom (R-152) | interesting things met, gaps (longest, p90, share over 90 s), map PNG | BoredomCount.cs (built) | empty world |
| pop-in | each visible spawn or despawn per kind, POP count | PopLog via pop_gate_log=1 (built for parties, people, animals); **add flora and crop tiles** (wheat) as a kind | wheat pop-in |
| idle share | share of the people within 100 m who stand with no action, no use point and no walk, sampled every 5 s; per settlement | new: IdleCount in BoredomCount's sample | idle people |
| popups and menus | each inquiry, multi-select inquiry, game menu and pushed screen opened while riding, with its title and caller | new: postfixes on InformationManager.ShowInquiry, MBInformationManager.ShowMultiSelectionInquiry, the game menu opening, ScreenManager.PushScreen | popups as menus |
| voices | pace (lines a minute within earshot) and speaker/voice mismatch (gender, culture) | R-94's own logs; this ride only carries the words | odd voices |

### Native reference shots

- The pair system's native half already loads a native scene as a custom battle (AutoTestPair, "pair" mode, `run_pairs
  -BattleNative`), but only one scene and one hour per launch.
- The reference set is four Vlandian battle scenes (meadow, forest edge, hills, riverbank) at the playeye heights:
  - noon first: 4 launches of ~4-5 min each, one queue chain;
  - dawn and dusk later: 8 more launches, only if the review needs them.
- "One load" for all of them needs a new word that loads the next scene after the shots; that is a day of work and not worth it
  at first.
- The references are kept by land type and hour, and reused for every build after this one.

### Review (layer 3)

- The shots are grouped into contact sheets, six shots to a sheet, with their names and ride metres.
- Review agents judge each sheet against the native reference of the same land type and hour, with the relay's rubric
  ("would I screenshot this? what's strange? empty? purpose of each building? road readable?").
- Each finding is then checked by a second agent that tries to disprove it against the shot's census.
- **Output:** a ranked defect list with pictures, each defect naming its place (world x,y) and the counter or gate that agrees.

## The user's notes from tonight, and what catches each

| # | Note | Layer that should catch it |
|---|---|---|
| 1 | empty world | boredom gaps over 90 s (L2) + review "empty?" (L3) |
| 2 | stray buildings in the middle of nowhere | R-156 gate: building tied to a settlement and a road (L1) + review "purpose?" (L3) |
| 3 | no clear road system | R-154 road visible share at 50/120/250 m (L1) + review "road readable?" (L3) |
| 4 | a building with no door | R-140 gate: doors reachable (L1) |
| 5 | idle people | idle share (L2) + R-140 P7 work at each hour (L1) |
| 6 | wheat pop-in | pop-in counter with the flora/crop kind (L2) |
| 7 | looks worse than native battle scenes | native reference pairs in review (L3) |
| 8 | odd voices | R-94 voice pace and mismatch (L2) |
| 9 | popups as menus | popup/menu counter (L2) + R-140 D153 gate (L1) |
| 10 | ~340 ms stall closing any screen (D120) | screen open/close timing: play:screenframes (exists) on the things run (L2) |

R-153 (whistle for the horse) is a missing feature, not a defect a ride can see. It belongs on a "features a player expects"
checklist in the rubric.

## Cost

| Item | Work | Game time | Other |
|---|---|---|---|
| playeye word (stops, 3 hours, shots + census) | ~0.5 lane-day | | |
| idle share + popup/menu counters | ~0.5 lane-day | | |
| flora/crop kind in PopLog | ~0.5 lane-day (needs the flora streamer's hook; owner check with the flora lane) | | |
| R1 frame ride with counters | | ~30 min | |
| playeye ride | | ~55 min | ~80 stops × 3 = ~240 shots + census, ~0.6 GB disk |
| native references, noon | | ~20 min (4 launches) | reused for later builds |
| review | | | ~40 sheets; Sonnet subagents, one pass + one adversarial pass, a few hundred k tokens per build |

**Total:** about 1.5 lane-days of build, about 1 h 45 min of game queue per build, and one review pass.

**Frames:** the counters sample once a second (people and popups every 5 s), only with the test words. They are not in play,
so they cost nothing for a player. The R1 frame pair still shows any cost.

## Order

1. R-152 first: its compile slot after the play, then the word on vc14 run 1.
2. Build the idle and popup counters on this branch, then the playeye word, with offline tests for the rules (idle state from
   a sample, popup tally, stop spacing).
3. Native references at noon: 4 launches.
4. The playeye ride on vc14, then the review, scored against the table above.

## Not settled

- The tenth note.
- Whether PopLog already reports flora and crop tiles; it needs checking with the flora lane.
- Whether the voice counters are R-94's to add.
