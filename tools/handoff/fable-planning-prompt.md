# Planning prompt for a Fable 5.1 session

Copy everything below the line into a new session (model: Fable 5.1, folder: this repo).

---

You are the lead designer and technical planner for **Open World Bannerlord**: a mod that turns Mount & Blade II: Bannerlord (v1.5.5, sandbox, with the War Sails DLC) into one seamless 3D open world. The whole Calradia campaign map is a single walkable scene, scene `cwe_naval_full`, about 52 x 52 km. Every town, castle, village and port is placed at its campaign position using its own native scene, and the campaign runs live underneath. There are no loading screens: battles, sieges, towns, interiors and sea travel all happen in place.

I want a plan. Don't write code. Read, think hard, and produce the best possible plan for getting from where we are to the game I describe below.

## What I want (my words, in priority order)

1. **A world that looks amazing with good fps.** A steady 60 fps on my laptop when riding, in towns and in normal battles.
2. **Native fidelity everywhere, seamlessly.** It should look like I'm standing in Bannerlord's own hand-made town, castle, village and battle scenes: the same ground, props, lighting, atmosphere and detail. But it's one open world, with no loading screens and everything seamless. Up close it must be identical to native or better, with the skyline kept.
3. **A Kingdom Come: Deliverance 2-style open world.** Large walkable forests, beautiful rivers, quarries, mines and work camps, scenery worth stopping for, and a really clear road and path system. There should be lots to do, with gameplay systems that keep it interesting, and the world should feel alive: people working, travelling, reacting.

My standing decisions:
- physical-first and real-time;
- vanilla plus War Sails only, no outside mods;
- native Bannerlord assets only, so it stays true to the art;
- realistic horse speeds;
- Harmony is allowed;
- engine patches only in place, byte-checked against the original and switchable (no code caves or detours).

## Read first (in this order)

- `GAMEPLAY_PLAN.md`: the master plan. Especially "Priority now", "Polish to a AAA feel", "The countryside: Kingdom Come 2 as the model", the vanilla audit, Phases 1-4, the wishlist, and "Running alongside all phases: engine, performance and look".
- `tools/design/WORLD_ARCHITECTURE_V2.md`: streaming, finer terrain near the player (the fine-height ring), physics near the player, background loading, and the incremental builder.
- `tools/handoff/*.md`: each work lane's state (world, performance, sieges, naval, towns-people, integration, vanilla-audit, coordinator).
- `tools/handoff/portal-brief.md`: live doorways into interiors (now working, opt-in).
- The memory notes in `C:\Users\tjgg2\.claude\projects\C--Users-tjgg2-Openworldbannerlord\memory\`, especially `true-fidelity.md`, `kcd2-world-vision.md`, `playtest-driven.md`, `nav-grid-cell-zero.md`, `terrain-scale-limits.md`, `big-battles.md`, `interiors-pockets.md` and `perf-measurement-traps.md`.
- Skim the source in `CalradiaWorldEngine/src/` (the runtime) and `tools/world/` (the world builder) to ground the plan in what exists.

## Where we are (2026-10-22)

**Working:**
- The whole map loads and streams.
- About 45-60 fps riding and 60 fps standing.
- Towns' people behave like native (points, strolling, guards, door trips, the blacksmith).
- Native entry rules, with guards and bribe dialogue.
- Castles.
- Sieges with ram, ladders and tower in place, with commanding troops.
- Ships: boarding, sailing, ports on coasts.
- The vanilla feature audit is passing.
- Incremental world builds of about 5 minutes.
- A Kingdom Come countryside pilot around Epicrotea (a quarry, a lumber camp with workers, footpaths, fallen logs, river reeds).
- Live doorways into interiors (opt-in).

**My playtest verdict:** "feels kinda crap", "doesn't feel like a AAA game". Concrete issues:
- buildings and walls flickering in and out in towns (cause being bisected with in-game keys);
- ground off by 0.3-1.4 m under towns, so buildings sink, bridge ends step and props float. Cause: the 12.7 m coarse terrain grid against each town's native 1 m ground. The fine-height ring, a 3.2 m grid within 0.2 m of native, works in game but isn't live;
- one global atmosphere and post-processing instead of each scene's own;
- crowds still a bit idle or clumsy;
- sea battles not yet seen with crews fighting;
- sieges still rough at the edges.

**Machine:** an Alienware laptop with 32 GB of RAM. The game uses about 13-18 GB, and frames are main-thread bound. The navmesh grid is capped at 1024 x 1024 cells by the engine.

## What I want from you

1. **A gap analysis per pillar** (looks/fps, native fidelity, KCD2 world): what native Bannerlord or KCD2 has that we don't, ranked by how much it hurts the feel.
2. **An ordered roadmap** of phases. Each phase gets:
   - the goal, in player terms;
   - the concrete work;
   - which part of the codebase or lane it touches;
   - the risks and engine unknowns;
   - a performance budget (ms per frame, MB of RAM);
   - how I judge it in a playtest. Wherever possible, a side-by-side against native's own scene, at the same spot and the same camera.
   Put the highest felt-impact-per-effort items first.
3. **A fidelity strategy:** how to get native-identical ground, lighting, atmosphere, LOD and detail around every settlement and battle while staying seamless. Weigh the options and recommend one, for example:
   - the fine-height ring;
   - streaming each settlement's native terrain patch;
   - per-scene atmosphere and post-processing blended near each settlement;
   - native LOD and grass settings.
4. **A KCD2 countryside design:**
   - what to build: forests, rivers, work sites, roads and paths, scenery, points of interest;
   - which gameplay systems make the world worth exploring (activities, jobs, hunting, crafting, travellers, events, reputation, crime), built from Bannerlord's own systems where they exist;
   - how to roll it out across the whole map with native assets;
   - how to keep it within the frame and memory budgets.
5. **A performance plan** to reach 60 fps with all of that in, given main-thread-bound frames.
6. **A playtest-driven way of working:** I play and report, about seven sessions fix things in parallel, and automated runs only where eyes can't judge. Suggest the session split and the order of work for the next two weeks.

Be specific and honest about what's hard. Don't call anything impossible; say what it would take. Ask me at most three questions, at the end, only if the answers would change the plan.
