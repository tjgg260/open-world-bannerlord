# Coordinator handover (2026-10-19)

## Role
Run the lane sessions in parallel, keep the shared test queue moving, merge passing work through
`claude/integration-features` into `main`, deploy main's DLL to the game module, push to GitHub, and keep the user
informed in plain English. The user is often on the phone: no session cards there, so talk to sessions with
SendMessage (`to` = the `local_…` id) and report results in chat.

## User decisions in force
- Goal (/goal, 2026-10-17): keep building and testing until the whole project is complete, backlog and wishlist
  included; resume automatically after a usage limit (13:01).
- **Priority now (2026-10-19):** only work that makes the open world fully work (GAMEPLAY_PLAN.md, "Priority now").
  Wishlist waits: alive-world waves, combat tiers, 360-degree strikes, new assets, animals and animations,
  big-battle tuning, the bigger map. Finished wishlist branches may still merge if their runs pass.
- Realistic horse speeds: playtests launch without -FastHorse.
- Bigger map paused until the user rides the world at normal speed (claude/bigger-map 37b9a12, unbuilt).
- Executions shown (done). Permanent injuries designed (COMBAT.md 7.5). 360 degrees on the right stick is a standing
  combat preference.
- Pending user decisions: very large battles (keep ~2,000, or "cheaper distant soldiers"); the one-time editor import
  (tools/assets/EDITOR_IMPORT_GUIDE.md: 50 movement clips, dodge, shield punch, animal skeletons).

## Standing rules
- Never send TaleWorlds crash reports. Close crashed games yourself (answer No). The csrss "*_*" hard-error box
  ignores clicks and WM_COMMAND, so leave it if it isn't blocking.
- The user's campaign saves are read-only. Launch the game only through tools/run_autotest.ps1 or tools/explore.ps1.
- Engine edits only in the in-place NativePatcher pattern: image-stamp and original-byte checks, switchable. Never
  route around the safety classifier.
- Downloads need the user's explicit permission. Don't install outside mods. "Limitless" was reviewed and its ideas
  re-implemented natively instead (claude/battle-perf).
- Commit trailer: "Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>".

## Test queue (single game slot)
- tools/run_autotest.ps1 on main is first come, first served (a6def92): tickets in
  `Modules\CalradiaWorldEngineQueue.tickets\<yyyyMMddHHmmssfff>_<pid>.txt`. To move a run to the front, rename its
  ticket to an earlier stamp (e.g. `20261018000000001_<pid>.txt`). Dead runners' tickets are harmless; delete them to
  tidy up.
- Hold the queue for a user playtest: `Modules\CalradiaWorldEngine\world_test_waiting.txt` (runners and the world
  build wait; explore.ps1 ignores it). Remove it when the user finishes.
- Runs are saved under `%TEMP%\cwe_runs\<stamp>_<mode>`, with autotest_result.txt and cwe_log.txt. Check frame times
  with the "campaign: … frame N ms (wall clock)" lines.

## Branches
- main: e2ef0e9 (deployed 2026-10-19 ~16:20). It has the horse remount fix, RenderAllocPatch (freeze) with shrink,
  WaterStreamer (the water slowdown), the floating-grass fix, the shader-cache fix and the layer gate.
- claude/integration-features: a0c4f06+ (phase0 drives it). It has combat (623f51b), movement (4a1828b), alive-worklife,
  the people fixes and MountToggle. Not on main yet: it waits for one clean combined run without horse=4.
- Waiting to integrate: claude/playtest2-check (people fixes; conflicts in SettlementPeople/Townsfolk, its owner
  merging), claude/alive-roadside (merged on 4a1828b, run pending), claude/vanilla-audit.

## Lanes (new sessions; notes in tools/handoff/)
world.md, performance.md, sieges.md, integration.md, naval.md, towns-people.md (+ combat-paused.md),
vanilla-audit.md.

## Recent findings worth remembering
- The ~110 ms frames were the water-fill world's 48,778 water planes. WaterStreamer (1,500 m) fixed it.
- Frames are main-thread bound (~20 ms countryside, ~24 ms gate). The engine walks all ~180k whole-map entities every
  frame (entity tick ~3.6 ms, slot copy ~2 ms). Plan: DontTickChildren on far static roots (runtime), and build-time
  entity cuts (world lane).
- Red ground = a stale per-module terrain shader cache in test copies. Fixed (0422900); the builder clears all
  copies' caches.
- First-frames freeze = render pool overflow (render-alloc-freeze memory).
- The tests' faded-horse dismount caused silent deaths and talk crashes; MountToggle is the real dismount everywhere.

## Decisions 2026-10-19 (evening)
- World Architecture v2 approved, all five parts: stream everything but terrain; finer terrain near the player (node promotion); physics near the player only; settlement/pack loading off the main thread; an incremental multi-core builder. The world lane leads tools/design/WORLD_ARCHITECTURE_V2.md with the performance lane. Fidelity rule: up close identical or better, the skyline kept.
- Queue rules: bundle checks per run; at most one queued run per lane; front only short gating runs. Wait limit is 24 h (dc961f2).
- Rivers narrower and deeper (40-60 m). Villagers at work ON by default. Town fights ON (town_fights). Real-time pacing ON (the user's battle_settings fixed; template d3017c8).
