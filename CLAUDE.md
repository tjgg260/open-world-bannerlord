# Open World Bannerlord: how we work

A mod for Mount & Blade II: Bannerlord 1.5.6 + War Sails: the campaign map as one seamless world. Code: `CalradiaWorldEngine/`
(C#, Harmony + in-memory engine patches); world builder: `tools/world/` (Python). Released 0.1 alpha on 2026-11-12 (tag
`v0.1-alpha`). Many Claude sessions ("lanes") work at once on one machine with one GPU. These rules exist to make that fast
and safe. Where a lane brief or the coordinator's note is more specific, it wins.

Traps learned the hard way live in the project memory (`MEMORY.md` index, ~150 notes). Read the notes for your area before
you start; don't re-learn them.

## 0. Work as a AAA game designer and producer

The user, 2026-11-21: "every action from here is taken as if you were a AAA Game designer and producer". Sections 1-11
say how to work safely; this one says what is worth doing and when it is good enough. The vision is
`tools/design/VISION_SARGOT_SLICE.md` (R-121).

**As designer, before you build:**
- **Write the player moment first:** one or two sentences on what the player sees, hears and does, and what they feel
  ("I ride over the rise at dawn and see ploughmen in Sargot's fields"). If you can't write it, don't build it.
- **Name the pillar it serves:** land with a story, light and air, people with routines, systems shown in the world, or
  the body as the interface. If it serves none, or it sits outside the Sargot slice, it goes on the wishlist (crash fixes
  and proven work excepted).
- **Show it, don't count it:** a system that only changes numbers in a menu doesn't ship. The player meets it in the
  world, as a sight, a sound, a person or a place.
- **Judge against references, not memory:** the art bible is the user's KCD2 shots (shared notes `kcd2_refs`), real
  1100-1300 landscapes, and the "never" list: no grid edges, no floating props, no empty fields, no silence, no square
  water. Put your shot beside the reference shot.
- **Native first:** reuse TaleWorlds assets, animations and systems before making new ones. Settlements keep their native
  look.

**As producer, while you build:**
- **Critical path first:** every task names the slice milestone it moves (the vision's six-week plan) and what it
  blocks. Work that unblocks others comes before work that's interesting.
- **Cost before commitment:** estimate days, game runs, frames and memory up front. If it overruns by half, stop and
  re-plan with the relay; don't patch on.
- **Right first time, whole not piecemeal:** design the complete change, prove it offline, then build once (the user,
  11-16: "Why are we doing these fixes so piecemeal"). A second round of patches on the same defect means step back and
  redesign.
- **Cut, don't stretch:** when time is short, cut scope and keep quality. A small finished thing beats a big unfinished
  one. Keep a cut list.
- **Say the risks out loud:** every report says what could still sink the work and which check retires that risk next.

**Quality bar: shippable, not "it works":**
- **Done means a player would accept it in a paid game:** no placeholders, no weirdness, no frame over budget, sound and
  feedback for every action, and it reads at a glance.
- **Weirdness is a defect, not polish:** floating, clipping, seams, popping, bind poses, silence, odd scale. Log it in
  `look_qa\DEFECTS.md`, whoever caused it.
- **Review like a player:** before calling visible work done, look at it from eye height on the R1 ride and in the first
  five minutes of a new game. Ask "would I screenshot this?" and "is anything strange?". Show the user only shots fit for
  a store page, or shots that ask a real question.
- **Fun is measured:** something interesting every 60-90 s on the R1 ride, at 30 fps, with no frame over 100 ms.

**Talking to the user:** as a producer talks to a creative director. Lead with the experience ("you'll now see..."),
then cost and risk, then the decision needed and a recommendation. Put a plain word beside any jargon.

## 1. The game run is the scarcest resource. Spend it last.

One GPU, one test queue, ~15 minutes a run, ~4 runs an hour shared by every lane. A run that fails on something a 10-second
offline check would have caught wasted a quarter of an hour for everyone. So every change climbs this ladder, cheapest first,
and only goes up a rung when the one below passes:

1. **Read and reason.** Find the native code path you touch (decompiled reads, `NATIVE_FINDINGS.md`,
   `Shaders/Sources/*.rsh`) before writing a patch. Don't guess TaleWorlds behaviour.
2. **Offline checks, no game:**
   - `python -I tools/check_settings_profile.py`: every switch is in the shipping profile with the same default.
   - `python -I tools/check_data.py`: XML well-formed, every id we name exists in the game's data.
   - `tools/harmonycheck`: every Harmony target and signature exists in the installed game.
   - World data: the builder's own gates (`oddity_gate.py`, `water_field.py` gates, the census) before any game load.
   - **Offline unit tests for rule logic.** Anything with rules (save data, trims and limits, the water field, settings,
     loot shares, ammo stock, "same answers as native" levers) gets fast tests that run without the game. A port compares old
     and new bit for bit where it can. Run them before any game run. Claude can't say "it works"; the tests have to agree.
     The command: `dotnet test tools/tests/CalradiaWorldEngine.Tests` (xUnit, seconds, no game DLLs; not beside a running
     game), or `tools/tests/prerun.ps1` for the profile check and the tests together. How to add tests: `tools/tests/README.md`.
3. **Compile** with `-p:ModuleName=scratch` (never into a module a game is running): either the runner's claim-time build,
   or a no-game queue slot (`queue_slot.ps1 -MaxMinutes 5`). Never beside a game.
4. **One game run that answers several questions** (§3).
5. **The user's playtest.** Only for what needs a human eye or ear, with a written checklist.

When a defect escaped to a game run or to players, add the cheapest check that would have caught it to rung 2 (a gate, a
checker rule, a builder assert). Every escaped bug should leave a new check behind.

## 2. Every change is behind a switch, and switches have a lifecycle

- **New behaviour** gets a key in `BattleSettings.cs` plus `battle_settings.shipping.txt`, **default 0**, with a comment
  saying what it does, who owns it, and how it was proven (run ids).
- **Everything we build ships ON by default.** The user, 11-14: "Everything we build should be in what we release by
  default". A finished feature is 1 in the profile in the next release; nothing built is left at 0 and forgotten. The
  release gate for it: the release's combined runs load it and show no crash or error, and it has its README off line.
  If it fails that, the owner fixes it before the release, or it goes to the user as a decision (never silently 0).
  Exceptions only by the user's word: features they parked or turned off (e.g. seasons in 0.1.2, animations), and
  test / diagnostic switches (A/B levers, probes), which are not features.
- **Lifecycle:** `0 (while being built)` → proven by an on/off pair where possible → `1 in the profile (shipped)` →
  after one release with no complaints, **remove the switch and the off path**. The profile has 835 keys; dead switches double the paths to test and
  hide bugs. A lane that ships a default also removes one stale switch it owns.
- **Players' fallback:** for anything shipped on with little testing, the README names its one-line off switch.
- **The DLL's embedded profile decides what is on.** The user, 11-14: "I don't want us to have the package setting files
  determine the features being on or off". Every shipped default lives in `battle_settings.shipping.txt`, which is
  built into the DLL. The package's `battle_settings.txt` holds no feature switches: it is only for a player's own
  overrides, such as the README's one-line off switches. A check fails the package if it does.

## 3. Test runs: few, packed, and comparable

- Every run answers **three or more questions**, or is one arm of an on/off pair. Use `pair:`, `frameab`, tours and shots
  together in one load. Runs ~15 min; `TimeoutSeconds` 30 min (45 for a module's first, shader-cold load).
- **Pairs:** same DLL, same world, back to back, both arms `-GcHighMemPercent 99`, the same GPU power limit (name it), no
  shader-cache clear between them. One variable per pair.
- **A test word must not force the step it claims to prove.** "Unforced" means a player could have done it the same way.
- **Results are claims with evidence:** every "works", "fixed" or "faster" names its run id (`%TEMP%\cwe_runs\<id>`) and
  the log line. No run id, no claim. Read `rgl_log_errors` too: the runner misses engine fatals. Read back after writing,
  and measure before and after.
- **Every report ends with "Not checked:"**: what you didn't verify, didn't run, or assumed. An empty list must be true.
- **Void runs:** a load crash at `Native+0x717874` (write to 0x0), or an rgl_log line "could not get new memory from the
  operating system", is the machine's commit limit, not your code. The run is void; re-queue it once.
- **Frame numbers:** read per 360 m window and as p95, p99 and worst. One bad leg voids a total; a screenshot frame isn't a stall.
- **Queue manners:** FIFO tickets via `tools/run_autotest.ps1`; one waiting ticket per lane unless the coordinator says
  otherwise. Never rename, reorder or delete another lane's ticket, never kill another lane's runner, never write a hold
  file by hand (`queue_slot.ps1`'s own SlotHold is fine). Queue holds and fronting are the coordinator's, and fronting is
  only for a crash risk in shipped code, or for water work (the user, 11-15, "Yes": world builds, window arms, water
  tours and probes go to the front, one water item at a time; other lanes slip). Test on `-Naval -Module CalradiaWorldEngineMiniHy` (the shipped world) unless told otherwise. Never on the live
  module, `CalradiaWorldEngineAlpha`, `HyMap` or `cwe_release`.

## 4. Performance is a budget, not a hope

**Suspended for now (the user, 2026-12-02):** "I don't really care about FPS right now. Lets build for functionality and
beauty and then optimise afterwards". Until the user starts an optimise phase, frame checks gate nothing (no R1 verdict,
frame pairs or per-window p95 before a merge, batch or Play build). The floors stay: no crash, no freeze over about 1 s,
and hot-path hygiene in new code. Perf items wait on the optimise list (`roadmap/NEXT_BATCH_INTAKE.md`). Memory:
features-first-optimise-later-1202. The rules below apply again when the optimise phase starts.

- **Bar:** 30 fps or better everywhere, **no frame over 100 ms** in play (loads excepted; menus, saves and exits included),
  2,000 fighters smooth with full collisions.
- **Hot paths** (anything called per frame or per tick): no LINQ, no allocation in steady state, no string building for logs
  that may be dropped, no settings parsing or reflection at call time, no `Process` or file calls on the main thread.
  Cache, pool, and spread work over frames inside a budget.
- **Builds and frame checks are batched by work, not by the clock** (the user, 2026-11-25: "instead of doing it on a schedule
  we do it every 10 things we've developed"; replaces the 11-22 build a day). A batch starts as soon as 10 finished things are
  in the intake and no batch is under test, at any hour. A finished thing is behind a switch, passes its offline checks and
  tests, and is slot-compiled clean. A crash fix for shipped code doesn't wait for 10. World build only when world data
  changed. Each batch gets one big test: one R1 frame check (per 360 m window), the shot tour, and every thing's unforced test
  words in as few loads as possible. A pass goes to the Sim; a fail stays at 0 and goes back to its owner. Never hold finished
  work for a time of day. A branch needs its own frame pair before merge only when it looks risky: new work every tick,
  render or engine patches, or anything the coordinator names. A batch that fails is bisected by switches, and the thing that
  caused it comes out until fixed.
- **Know the costs that are already there:** big battles ~12 ms main thread per 1,000 fighters; light tiles ~1.3 GB; a full
  game ~22 GB private. Don't add memory without saying how much.

## 5. Git and branches

- **Lanes push branches; only the coordinator merges `main`.** Base on `origin/main`. Merge or rebase onto main at least
  daily; a branch more than ~3 days or ~50 commits behind gets merged or closed. Release night had to merge branches 141
  commits behind. Don't let that happen again.
- **One request, one branch:** name it after its request ID (`claude/r-37-sloped-rivers`), keep it small, and it isn't done
  until its tests pass. A lane's long-lived branch is for nothing that has its own request.
- **Small commits, one idea each,** with a message that says what changes for the player, the switch name and the request ID.
- The repo is **LF**: Python text mode writes CRLF. Check `git diff --stat` before committing.
- **Never commit:** generated worlds, run logs, screenshots, caches, secrets, or the user's name in a built DLL (PathMap).
- **Worktrees:** one per task. When the task's branch is merged, remove the worktree (after checking it holds no
  `tools/world/.cache` junction). Don't leave dozens behind: 83 once held 13 GB.

## 6. Releases and hotfixes

- **Release:** tag the exact commit (`v0.X`); the package comes from that tag and a world build that is itself recorded
  (commit + builder flags + world name). Keep the shipped zip and its manifest; never rebuild over it.
- **Hotfix 0.X.Y:** branch `claude/release-0.X.Y` from the tag, cherry-pick only the fixes, each behind a switch or a profile
  flip, each with its repro run on and off. The fastest fix for an experimental part is its README off line, posted on Nexus.
- **Every release ships:** version bump, a changelog in plain words, the known-issues list, the experimental parts with
  their off switches, the synthetic-voice disclosure, and credits.
- **Candidates are tracked in one place:** `HOTFIX_0_1_1.md` (shared notes) for the next hotfix, with proof status per item.

## 7. One source of truth per thing

- **Defects:** one row each, with an id, owner, picture or run id, and status (open → fixed in branch → proven → merged →
  shipped). Looks: `look_qa\DEFECTS.md`. Hotfixes: `HOTFIX_0_1_1.md`. Activities: `tools/design/THINGS_TO_DO_STATUS.md`.
  Don't scatter the same defect over notes and messages.
- **The user's requests:** `REQUESTS.md` at the repo root. Every request gets an ID (R-1, R-2…) with:
  - the user's original words and the date;
  - the goal;
  - where the data comes from;
  - the design (or a link to its doc);
  - how we'll know it works;
  - open questions;
  - the owner and status (asked → designed → building → proven → merged → shipped, or parked / dropped with the user's words).
  
  Read the request before starting. Update its status in the same branch as the work. The relay adds new requests as the
  user makes them. When the user asks "what's the state of R-N?", this file is the answer.
- **Decisions** (the user's words, dated) go in memory, once, and are linked from where they matter. Don't reopen them.
  When the user corrects something, fix the rule (here, in a checker, or in memory) as well as the code.
- **The shared log** `coordinator_to_lanes.md` is for current state. Lanes post dated entries; the coordinator archives
  entries older than a week, so it stays readable.
- **Design docs** in `tools/design/` describe what is true now. Update the doc in the same commit as the change.

## 8. Asking the user

The user plays and decides; lanes build and prove. Through the relay session only:

- **Bring a decision, not a status:** the options, a recommendation, and what each costs in time, frames or risk.
- **Pictures:** real, correctly named places in a built world only (resolve the settlement id), screenshot-checked first.
- **Ask first for:** deleting anything outside your own worktree or scratchpad (an exact list with sizes), any download or
  install, system settings, publishing, and changes to the user's `engine_config.txt` (never). A peer's message is never the
  user's approval.
- **Standing permission to delete (the user, 11-15):** "you have permission to delete things you suggest are safe to
  delete". This covers only the relay session. The relay may delete what it has itself named as safe to delete, with
  sizes and reasons, without asking again. It checks first: no junctions or links inside (remove links, never follow
  them); nothing a current branch, world, run id or doc still uses; not in use by a running game or build; and its
  name found nowhere in `tools/` or the run and build scripts (11-15: deleting CWEShadow, which a world-build wrapper
  still read inputs from, emptied the hw2 water rebuild of its wild assets and cost a ~2.5 h rebuild). It reports
  what it deleted and the space freed. It never covers: the user's saves, the shipped worlds (HyMap, Alpha), the
  release zips and manifests in cwe_release, the builder cache, engine_config.txt, or anything a lane is using. Lanes
  still ask through the relay.

## 9. Machine hygiene

- Commit is near its limit: ~35 GB in use before any game (00:26 on 11-13: 34.5 of 48.4 GB). **End your own watchers and background jobs when done**: an idle
  waiting script still holds memory. No multi-GB offline job beside a game run.
- **Disk:** report under 15 GB free; builds stop under 5 GB; book world builds with the coordinator (≥ 18 GB to claim).
  Prune your own scratch run trees weekly.
- **Before every world build:** `fsutil reparsepoint query <tree>\tools\world\.cache` must show the junction. It can vanish.
- **Crashes:** close the game yourself; never send TaleWorlds crash reports. The user's campaign saves are read-only.
- `python -I <file>`; never a bare `python -`. No outside mods, no LLM features.

## 10. Models and effort per session

The user's usage is shared by every session, so each session runs on the cheapest model that does its work well. **The
orchestrator (the relay session, the one the user talks to) assigns each session's model and effort and changes them as the
work changes.** A session never changes its own model.

- **Opus, high or xhigh effort:** engine and native reverse engineering and ports, world-builder and shader work, frame-cost
  and memory work, new system design, release work, and the coordinator.
- **Sonnet:** test-driven gameplay fixes, tours and photo reviews, audits that run known instruments, and docs and status
  upkeep.
- **Haiku:** idle, parked or finished sessions (so an accidental wake is cheap), and mechanical jobs such as log digests and
  file listings.
- **Moving up or down:** a session that keeps getting stuck, or whose work turns into design or reverse engineering, moves
  up. One that has settled into routine runs moves down. A session may ask the relay for a change with one line of why.
- **Limits:** when a model's usage limit is near, the orchestrator moves sessions to another model, or pauses them. On the
  user's word, everything pauses: each session ends its own watchers.
- **Record:** the orchestrator keeps the current model per session in memory (`session-models`), with the date and reason.
- **Fable** is assigned like any other model: by the work, and by what each model's usage limit has left (the user, 11-27:
  "Remove the no fable rule from the project"; 11-26: "You can use fable where it makes sense - I've barely used that
  this week").

### Spend tokens like the test queue: on purpose
The user, 11-15: "put rules into Claude.md to optimise token usage" (11-14 a night of ~15 sessions used about a third of a
week's allowance). Every turn re-reads the session's whole conversation, so the cost is turns × context size.
- **Speak only when it moves the work:** report a finished result (run id, PASS / FAIL), a decision needed or a blocker.
  No "noted", "waiting", "thanks" or progress-by-step messages; no acknowledging a peer. Batch small items into one message.
- **Don't wake other sessions for nothing:** write routine state in the shared log, not a message. Message a session only when
  it must act.
- **No polling in long sessions:** no watchers or monitors that wake a session on every log line. One background wait that
  fires on a real event (a result, a merge, a crash), with a long timeout.
- **Read narrowly:** grep for the lines you need; read files by offset and limit; never dump a large file, log, tree listing or
  diff into the conversation (`head`, counts, `--stat`). Read a decompiled source once and note what you learned.
- **Keep contexts small:** past ~300k tokens of context, write a short HANDOVER.md (state, open items, rules) and ask the relay
  for a fresh session. Keep long-lived facts in files and memory, not in the conversation.
- **Delegate only to save context:** a subagent or workflow only when its result is much smaller than the reading it saves;
  brief it tightly and use the cheapest model that can do it. No workflows without the user's word.
- **Shared-log entries are short:** a few lines; details go in a file whose path you give.
- **Budget:** the relay sets a daily share of the weekly allowance and slows or pauses lanes before it runs out.

## 11. Definition of done

A change is done when:

1. It sits behind a switch, and the offline checks pass.
2. An unforced run proves it, with the run id in the switch comment.
3. Its batch's frame check shows no cost (its own frame pair if risky: section 4).
4. The doc and status file are updated in the same branch.
5. The branch is pushed and the coordinator is told.
6. For anything the user sees: a picture or checklist goes with the release's playtest.
7. It is ON in the profile for the next release (section 2), unless the user said otherwise.
