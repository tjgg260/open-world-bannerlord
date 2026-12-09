# R-147 Roadside moments (things-todo-wild, 2026-12-01)

Switch `roadside_moments` (0 while built). Brief: shared notes `roadmap/BRIEF_R147_ALIVE.md`. Row: REQUESTS.md R-147.

## The player moment
"Halfway to the castle I find a carter cursing a broken wheel. I help lift it; he thanks me and tells me bandits were seen at
the ford." Riding a road, something small and human happens every one to two minutes. Each moment is different from the last,
fits the hour, the weather and the country, and can be ridden past or stopped for.

Pillars: people with routines; systems shown in the world (news, jobs, battles, deaths and bandits are met as people on the road).

## What exists (shipped on): this is an extension, not a new system
- **`Happenings`** (alive_encounters=1, ALIVE_WORLD.md 1.2) is the roadside director. It has 8 kinds:
  - Pilgrims, Refugees, BrokenWagon and Wounded;
  - Deserters, LostChild, Duel and Funeral (Happenings.More.cs).
  - The talk and choices are in RoadsideTalk*.cs, and facts go through `Knowledge.PlayerNews`.
  - Its pace is a 360 s cooldown, then a 0.35 roll per road kilometre: **about one scene per 12 minutes** at a canter
    (THINGS_TO_DO_STATUS.md, "How often a rider meets something").
  - Scenes are built 600-900 m ahead, never under 220 m (alive_roadside_hold).
- **`PhysicalIncidents`** (alive_incidents=1) stages native incidents (wedding, storyteller, old man, foragers...). The
  director already yields while one is staged.
- **`Wayside`** finds are props, about every 1.2 min. They are things, not people, so they don't count as moments.
- **`MeetingDirector`** (R-125, meetings_director=0) spaces *tellings*. It is a different job; R-147 doesn't use it.
- **`RoadLifeRules`** (P3 local travellers) is written but never built. R-147 takes its kinds (pedlar, messenger) as moments.

With `roadside_moments=0` the game is as today: the same code path and the same rolls.

## Reading of the brief against the 11-22 rule
The user on 11-22: counts along a road are measurements, never targets, and everything has a cause. On 12-01 the user said
"Just build everything" to a brief that asks for a moment every 60-120 s. Both hold if:
- **every moment has a stated cause in the campaign or the world** (below);
- **the director only chooses and spaces caused candidates.** It never makes one up.
- When nothing fits, the gap stays. It is logged, and R-152 turns it into "add the missing cause".

Ordinary life (villages, roads, markets, woods) is a cause almost everywhere, so the pace is reachable without filler.
(Producer call under full autonomy, 12-01. The relay can overturn it.)

## The scenes (12 asked for, plus the existing world-driven ones)
Every scene has at least 3 variants (cast, lines, props). A scene id is `kind:variant`.

| # | Scene | Kind | Cause (what is true) | Fits | Native parts | Choices -> outcome |
|---|---|---|---|---|---|---|
| 1 | Broken cart | BrokenWagon (exists) | traffic to a town | day; x2 in rain | bd_cartbroken_a/b, sacks, mule, act_repair | help (20 s loop) -> relation +2 town merchant **and news: the nearest real bandit party ("seen at the ford/bridge/<place>")**; buy; rob; ride on |
| 2 | Wounded traveller | Traveller (new; Wounded's build) | a bandit party within 6 km or a hideout within 4 km | any | villager/townsman sitting (act_dungeon_prisoner_sitting_ground_cycle) | bandage (Medicine) -> relation, news of the real bandits; water; ask -> bounty job (alive_jobs_bounty) if that party is near |
| 3 | Pilgrims asking the way | Pilgrims (exists) + ask-way variant | a shrine or holy day (alive_places_pilgrimage) or a town | day | 3-8 villagers walking | point true (Generosity, relation) / point wrong (Honor -) / alms / news |
| 4 | Lost sheep and shepherd | Sheep (new) | a village within 1.5 km that keeps sheep | day, not heavy rain | shepherd + 2-4 native sheep; one strayed 20-40 m | drive it back (it shies from the rider toward the flock) -> relation +1 village, food or news; ride on |
| 5 | Two peasants fighting | Brawl (new) | a village within 2 km | day | 2 villagers in a FistFights bout + 1-2 onlookers | part them -> relation +1; bet (coin +/-); let them be; news of the quarrel |
| 6 | Pedlar | Pedlar (new) | a town within 6 km; x3 on its market day | day | townsman with a mule, walking | trade (the wagon's trade screen, small goods); his town's news (as the pilgrims'); ride on |
| 7 | Dead horse with crows | DeadHorse (new) | a battle within 5 km under 4 days old, or bandits near | day (crows) | a regional horse killed out of sight (native ragdoll) + 4-8 `crow` props (native Bird script lifts them) | search the saddlebag (once) -> 10-40 coin or a trade good, a line about whose it was |
| 8 | Hunter with a deer | Hunter (new) | woods within 300 m | dawn, morning, evening | hunter with a bow; a deer killed out of sight at his feet | buy venison (food); "where's the game?" -> news (real wildlife sightings); work -> hunting job (HuntingJobs) |
| 9 | Messenger riding hard | Messenger (new) | a war, peace, battle or siege in the realm in the last 2 days (the campaign log) | any, night too | a mounted courier galloping toward the player | hail him (talk within 15 m) -> news of the real event; otherwise he gallops by |
| 10 | Funeral walk | Funeral (exists, lords) + village variant | a hero's death (exists), or a village within 1.5 km (rare, weight 0.3) | day | mourners, the bier cart (CartRig), shroud | stand aside; walk with them (relation +1); coin for the widow (relation +2) |
| 11 | Children by a ford | Ford (new) | the road crosses water within 1.2 km of a village | day, warm, dry | 2-4 children wandering at the water's edge, maybe a dog | talk -> a rumour (the village's knowledge); toss a coin (relation +1); warn them off |
| 12 | Deserter begging | Beggar (new; Deserters' build) | the realm is at war | any | one soldier, no weapon, sitting | alms (Mercy); hire (1 troop); hand him over (relation with the realm's lord); news of his army (its real place) |
| - | Refugees, Wounded (battle), Deserters (band), LostChild, Duel, native incidents | existing | as today | as today | as today | as today |

Asset ids (the sheep, deer and horse items, the child characters, the courier) are checked with `tools/check_data.py` before
any run. If one is missing, its scene goes on the cut list.

## The director's spacing rule (`MomentRules`, pure, xUnit)
- **Riding clock.** It runs at real time while the player rides at 8 m/s or faster, slower in proportion below that, and not
  at all standing still. A walker meets a moment about every 0.5-1 km, and nothing piles up while you stand.
- **Gap.** When the last moment is met or passed, the next gap is drawn on the riding clock:
  - day (morning, afternoon): 60-120 s;
  - dawn and evening: 75-150 s;
  - night: 180-360 s. Fewer people travel at night; RoadLife has the same shape.
- **Staging.** The next moment is put on the road ahead at D = (mean speed) x (gap left), clamped to 450-1600 m. The mean
  speed is along the road, averaged over 20 s. One moment is staged ahead, and at most one more is being met.
- **No repeat.**
  - No scene id twice in 3,600 s of play.
  - No kind within 480 s of itself.
  - Among the scenes that fit, a kind's weight grows with the time since it was last met, x(1 + since/600), capped at x3.
    So the least recent comes forward.
- **Fit.** Each scene has a phase mask, a weather mask (dry, rain, snow) and the cause flags in the table. The cast comes from
  the nearest settlement's culture, which gives each region its own look.
- **Priority.** The world-driven kinds (Refugees, Funeral, the battle kinds) keep their big weights. A pending native incident
  still holds the director back.
- **Missed.** If the player leaves the road or takes another branch, the staged moment is torn down once out of sight. The
  clock is not reset, so the next one comes soon.

## No pop-in
- The point is found by walking D along the road. From there, every 40 m out to D + 500, the first point is taken that:
  - is 250 m or more from a settlement and 40 m or more from a junction;
  - is on the navmesh;
  - is `PartyPresence.Hidden(p, 2.6 m)` (pop_view: behind a rise or past a bend).
- Props are placed only where that point is hidden.
- **Passing scenes** (messenger, pedlar, pilgrims) are people only. With no hidden point they may build 450 m or more out
  with `Agent.FadeIn`.
- **Prop scenes** wait and retry 2 s later from further ahead.
- **Teardown:** the player is 300 m or more past and the scene is hidden. Otherwise people `FadeOut` past 500 m, and props go
  only when hidden. An unvisited scene goes after 10 riding-minutes, out of sight.
- **Build cost:** one agent or prop per frame, so a scene never builds in one frame.

## Budget
- Director: one look a second; plain arithmetic, a fixed history ring, no LINQ and no allocation in the steady state.
  Under 0.05 ms a second.
- Scenes: at most 8 agents and 6 props each, and at most 2 scenes alive.
- Perf names: `moments.look`, `moments.build`.

## Proof
- **Offline:** xUnit on `MomentRules`:
  - gap bands by phase; the riding clock;
  - the staging clamp;
  - no repeat in an hour; the same-kind gap; least-recent weighting;
  - fit masks.
  - A simulated 60-minute ride at 9 m/s gives every gap within its band and no scene id twice.
- **One game load with three or more questions:** the word `things:moments`, an unforced ride on R1 with roadside_moments=1.
  - It logs each moment met: kind, variant, gap, build distance, hidden at build.
  - It checks: built in view = 0; gaps on the riding clock within the band; no repeat.
  - It reads frames per 360 m.
  - Its pair is the same ride at 0.
  - A shot of each new kind goes with it (forced, for pictures only).
- R-152's `play:boredom`, once built, is the final judge (no gap over 90 s on R1).

## Cost and cut list
- Rules and tests: 0.5 day.
- Wiring into Happenings: 0.5-1 day.
- 7 new kinds and 4 variants: about 2.5 days.
- Lines: 0.3 day.
- **About 4 lane-days** (the relay estimated 2-4); 2 game runs.
- Cut first if it overruns: Ford (needs ford points from the water field), then DeadHorse (the corpse's teardown), then Brawl.

## Risks
- **Repetition:** the variants and the hour rule cover it.
- **Pop-in at junctions:** the hidden test plus the missed-moment teardown.
- **Spawn spikes:** builds are spread over frames; the frame pair checks it.
- **Too busy at a gallop on a road with many causes:** the 60 s floor.
- **The 11-22 cause rule:** see the reading above.

## Status
- 2026-12-01 24a22943: design, MomentRules and xUnit, and the director's pacing (Happenings.Moments.cs) behind roadside_moments=0.
- 2026-12-01 next commit: four new kinds built, people only: Traveller, Pedlar, Messenger (mounted) and Beggar
  (RoadsideTalk.Moments.cs: lines, choices, facts).
- Not built yet: Sheep, Brawl, DeadHorse, Hunter and Ford; the village funeral and pilgrims-ask-the-way variants; the broken
  cart's bandit news; variant greetings for the old kinds. The test word `things:moments` is not written.
- Not compiled and not tested: a game held the machine the whole time.
- Risk to check first in a game: talking to a mounted messenger (native conversation with a rider).
