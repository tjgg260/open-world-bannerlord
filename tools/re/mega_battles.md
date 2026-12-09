# Mega battles: where the main thread goes, what can go parallel, and two patch designs

Static RE only, written 2026-10-14. No game was run for this note. The target build is TaleWorlds.Native.dll stamp
`0x6ac88eb2` (v1.5.5). All addresses are RVAs.

Inputs:
- the earlier profiles and notes in `battle_deadlock_notes.md`: *Frame cost at 10k*, *Per-agent cost*,
  *All-fighting 10k plan* and *Physics overlap*;
- disassembly of `0x5AF560`, `0x5DFC10`, `0x5E0730`, `0x679230`/`0x678F80`/`0x67A010`, the capsule world, the job
  system and the frame loop `0x344A0`;
- the decompiled managed side: `Mission`, `Agent` and the `ManagedCallbacks` generated code.

Today the open world runs about 2,000 men on the field at about 30 fps on the i9-13900HX. Each 1,000 fighters above
that costs about 12 ms of main-thread time, and the workers are about 40% idle. So the frame is bound by **serial
main-thread work inside the mission tick, plus barrier tails**, not by total CPU.

## 0. Corrections to the earlier notes (they change the picture)

1. **`0x5AF560` is `MBMission.tick` (scripting id 571), not `tick_agents_and_teams_async`.**
   - `tick_agents_and_teams_async` is **id 572 → `0x6F6A50`**.
   - It allocates an engine task (`0x54F90`, function task, 0xE8 bytes) whose body `0x6F8F70` calls the managed callback
     `Mission.TickAgentsAndTeams`.
   - It parks the task in `[[0xDA2290]+0x2C8]`.
2. **The managed per-agent tick is already off the mission tick.**
   - Order in the engine frame `0x344A0`:
     1. `0x34AF0` runs the game frame: managed `OnApplicationTick`, then `MissionState` → `Mission.Tick` (native
        `0x5AF560`), then `Mission.OnTick`, whose last line is `TickAgentsAndTeamsAsync`. That line only creates the
        task.
     2. `0x34892` submits the task (`0x447F0`).
     3. The render frame `0x7DD60` starts render preparation and **waits for the task at `0x7E1C6`** (`0x44DD0`: wait,
        helping with jobs meanwhile).
   - If `[[0xDA2270]+0xA0] == 0`, the other branch submits and waits at once (`0x348E2`/`0x3491E`).
   - So `TWParallel.For(AgentTickMT)`, the serial `foreach Agent.Tick`, `Team.Tick` and `AfterAsyncTickTick` run on a
     worker, overlapped with the main thread's render preparation.
   - They are on the critical path only when they outlast render preparation. Then the main thread sits in `0x44DD0`
     and helps; that is why managed frames showed up on the main thread in earlier profiles.
3. **Managed callback table.** `[0xDA9DB8] + 8*(index+5)` holds `CoreCallbacksGenerated.Delegates[index]`. For example:
   - `+0x60` = 7 `Agent_OnAIInputSet`
   - `+0x200` = 59 `Mission_GetClosestFleePositionForAgent`
   - `+0xC0` = 19 `Agent_OnWeaponUsageIndexChange`
   - `+0x268` = 72 `Mission_OnPreTick`
   - `+0x290` = 77 `Mission_TickAgentsAndTeams`
   - `+0x298` = 78 `Mission_UpdateMissionTimeCache`

## 1. Where the main-thread time goes per agent

`Mission.Tick` → **`0x5AF560`** (main thread). `pf(g)` = `parallel_for` `0x1D6570` with grain g; all other work is
serial on the main thread.

```
0x5AF560 Mission::Tick
├─ managed OnPreTick (callback 72, 0x5AF6B6) and UpdateMissionTimeCache (78)
├─ PhysX main step KICK  0x5AFB8E  world vtbl+0xD0 (task on the physics thread; PhysX tasks on the engine workers)
├─ 0x5B9EA0, 0x6D1130, 0x160750, 0x5C1190 (bookkeeping)
├─ pf(16)  body 0x5CCFD0 → 0x5DF610                over list P1 (+0x103B8F8): per-agent pre-update
├─ 0x5B9C50: pf(1) bodies 0x5CC0E0 (AI movement / path planner 0x6A4900, 0x5F0600) and 0x5CBFF0
├─ SERIAL  0x5DFC10 for every agent in P2 (+0x103B920 inline / +0x103F8E0 heap), then P3 (+0x103F908 / +0x10438C8)
├─ 0x5C1190(P2, P3)
├─ pf(64)  body 0x5CBAE0 → 0x6011F0, 0x681060      over list L (rsi+0x3FC0)
├─ SERIAL  0x5F3FE0 for flagged agents of that pass (bit 14, active)
├─ pf(16)  body 0x5CC2E0 → 0x65EC00 (movement integration / ground step), 0x5F7A00
├─ SERIAL  capsule world: 0x5B00A3..0x5B019C, per agent vtbl+0x10 0x649620 (update) or +0x18 0x649BB0 (disable),
│          then 0x5B01B2 vtbl+0x20 0x649D50 → PxScene SQ flush        ← lever A
├─ pf(16)  body 0x5CC1D0 → 0x6626A0                 agent contact gather (main PxScene overlap queries)
├─ 0x679230 contact solver: build islands (0x67BC60/0x67BA50), pf over islands body 0x67BE40 → 0x679110, 0x678F80
│          (serial Gauss-Seidel inside an island)                        ← lever B
├─ 0x67B1E0, 0x67AA00 ×2 (solver results applied)
├─ pf      bodies 0x5CCE00, 0x5CCC10 (0x5F4B10/0x5F6760/0x5F7440/0x669020: per-agent movement / skeleton state)
├─ SERIAL  0x5F09A0 loop
├─ pf      0x5CCB60, 0x5CCA70, 0x5CC980 (0x5E9C70/0x5EA7C0/0x5EAAE0 → can reach agent removal 0x5E9E60),
│          0x5CC890, 0x5CC840, 0x5CC6C0 (0x5E59C0, 0x66C0D0, 0x683560)
├─ SERIAL  0x5CD9C0, 0x5CDC70, 0x5CB3D0; missiles 0x671D90 / 0x672750; 0x5CA020, 0x60F630, 0x5CA250, 0x600A10
├─ task    0x5B0ED2 (0x54F90 with bodies 0x5CC680/0x5CC660), 0x67EA50, 0x67C940, 0x5CB8D0
├─ PhysX main step WAIT  0x5B1036  world vtbl+0xD8 (_Cnd_wait)
├─ scene tick 0x1A2AC0
├─ pf      0x5CC460 (→ 0x65FC20), 0x5CC3C0 (→ 0x5F7A00)
└─ SERIAL  0x1A2E10, 0x5C3850, sound / water ambience (0x5B17E9 "WaveHeight", close_proximity_waves, Underwater)
```

**The serial per-agent pass `0x5DFC10`**, for each agent in P2, then P3. P3 is processed after P2 because an agent with
`+0x558 >= 0` copies its movement input from another agent's slot (`slot*0xC60 + 0x31EC..0x31FC`): a mount reads its
rider's freshly set input.

| Step | Code | Per-agent state | Shared state touched |
|---|---|---|---|
| input copy from the linked agent | `0x5DFC60..0x5DFCB2` | own `+0x49C/+0x4A0/+0x4A4` | reads the other agent's input (ordering P2 → P3) |
| AI tick (active and Controller AI) | `0x5E0730` (0x10CD bytes) | own AI component `+0x888`, input flags | sound events "Yell" / "Debacle" (`0x638370`); morale (`0x5D5C70` takes a `_Mtx_lock`); managed callbacks 59 (`GetClosestFleePositionForAgent`, `0x5E098E`) and 19 (`OnWeaponUsageIndexChange`, in `0x5D4050`); weapon or action changes `0x5EE490`, `0x5C0460`, `0x5EF420` |
| AI input set callback | `+0x91C` → callback 7 `Agent_OnAIInputSet` | managed component `OnAIInputSet` | managed components; arbitrary mod code |
| non-AI: horn / action, replay input | `0x5EE490`, `+0xAC0` ring | own | action system |
| burning, bone masks | `0x5F5CF0`, `+0xB80` | own | particle / effect spawns |
| **`0x5FAD60`** | skip/visibility state, **corpse removal** `0x5BC020` when dead more than 30 s | | agent lists, capsule world, network state (the whole removal is serial) |
| **movement → animation** | `0x5F0FE0` (0xDC8 bytes; `0x5EE490`, `0x669D10`, `0x600C00`) | own action channels, skeleton state | action events: sounds and voice, missiles on release |
| action-set selection (flag bit 14) | `0x5DAD00`, `0x674DF0/0x674E60`, `0x65E0F0`, `0x61A400`, `0x65DFF0` | own `+0x2E0`, `[+0xAD8]+0xF14` | read-only global action tables (`0xDB1140`, `0xDB12D0`) |

Measured shares (10k profile, before the log-flood fix; same source as *All-fighting 10k plan*):
- `0x5E0730` 4.2% of main;
- `0x5DFC10` remainder about 2-4%;
- corpse removal about 5% late in a battle;
- contact solver 6.7% (before the 3-pass cap);
- barrier spin 7.5%;
- PhysX on main 11.1% (substeps since capped at 2).

At 2-5k the split is unknown. Re-measure with the timers in §5 before building anything.

## 2. What can run in parallel

| Work | Safe to parallelise? | Why |
|---|---|---|
| `parallel_for` stages above | already parallel | per-agent records (A1 `+0x2D50+slot*0xC60`, B `+0xC58750+i*0x230`, C `+0xD70740+i*0x2C8`) |
| PhysX main step | already async | kick `0x5AFB8E`, wait `0x5B1036`; the step runs on the physics thread and the engine workers |
| managed `Agent.Tick` / `Team.Tick` | already async | task overlapping render preparation (§0.2) |
| **capsule world update** (`0x649620` per agent, then flush) | **not in parallel with itself**: PxScene writes must be serialised | **can run as one task concurrently with other stages** that don't touch the capsule world |
| **contact solver, one giant island** | **yes, by colouring** | `0x67A010` makes no calls; it writes the contact (`+0x50/+0x54`) and per-agent solver working copies indexed by the contact's two agent slots (`+0x34`, `+0x36`; lazy copy guarded by the per-agent flag `[work+i*0x2C8+8]`). Contacts that share no agent are independent. |
| `0x5DFC10` AI tick / animation | **no, not as is** | sound events, morale under `_Mtx_lock`, managed callbacks into arbitrary component and mod code, weapon/action changes, corpse removal editing agent lists and the capsule world, P2 → P3 ordering |
| `0x5BC020` corpse removal | serial | agent lists, capsule world, network encoder |

**Job system (reuse it):**
- **Scheduler** `[0xD9A130]`: worker vector at `+8/+0x10`. `0x441F0` makes `max(3, min(CPUs-1, /maxThreadCount))` workers.
- **`parallel_for` `0x1D6570`:**
  - arguments: `edx` = begin, `r8d` = end, `r9d` = grain, `[rsp+0x28]` = pointer to a function object `F`;
  - `F` holds the closure storage at `+0`, the manager at `+0x10` and the invoker at `+0x18`, which is called as
    `invoker(begin, end, F)`;
  - it runs inline when `end - begin < grain`, or when `[[0xDA2298]+0x310]` is set;
  - otherwise it submits up to one job per worker, the caller runs chunks too, then the caller spins until every chunk
    is done;
  - chunks are claimed dynamically (`min(n/workers, grain)`). Nested calls from a worker are safe: the caller
    completes chunks itself.
- **Tasks:**
  - `0x54F90` builds a function task from a `std::function`-like object (vtable `0xAE6E18`);
  - task `vtbl+0x28` = AddRef, `+0x38` = Release;
  - `0x447F0(scheduler, &task)` submits;
  - `0x44DD0(scheduler, &task, 0)` waits while running other jobs.

## 3. Patch designs

### Lever A: capsule-world update as an overlapped task (a moderate, safe win)

**What it saves.** The serial loop `0x5B00A3..0x5B019C` and the flush at `0x5B01B2`: one `0x649620` per moving agent
(hash lookup, shape resize, `setGlobalPose`), then the PxScene scene-query flush (pruner refit, O(moved)). The 4,000
profile put "PhysX ← `0x5AF560`" at 2-4 ms. All of it is off the main thread if a worker does it while the main thread
runs the contact gather and the solver.

**Who touches the capsule world** (`mission+0x1184388`, vtable `0xB252A0`; slots `+0x08` add, `+0x10` update, `+0x18`
disable, `+0x20` flush, `+0x28`/`+0x30` queries, `+0x40`…). These are all the code references to the field:
- ctor / dtor: `0x5ACBB0`, `0x5BA220`, `0x5BB1F0`;
- this loop;
- per-agent writes: `0x5FAD60` (in `0x5DFC10`), corpse removal `0x5BC020`, agent removal `0x5E9E60` (from `0x5B2CD0`);
- managed API: `0x5D78A0`, `0x6F35F0`;
- **queries**:
  - `0x692C50` (AI "agents near", reached from AI behaviours `0x68A260`, `0x697092`, `0x69F0F1`, `0x69F590` →
    `0x6922A0`), which runs in the AI stages *before* this loop;
  - `0x60DE60` (`0x60E050`/`0x60E400`; caller not resolved statically, probably missiles).

**Overlap window.** A reachability check over direct calls (depth 6) from each later stage body shows:
- no capsule-world access from:
  - the contact gather `0x5CC1D0`;
  - the solver `0x679230`, `0x67B1E0`, `0x67AA00`;
  - `0x5CCE00`, `0x5CCC10`, `0x5F09A0`, `0x5CCB60`;
- **`0x5CCA70` and `0x5CC980` (stages at `0x5B08AD` and `0x5B093A`) can reach agent removal `0x5E9E60`**.

So **kick at `0x5B00A3` and join before `0x5B0840`**, the setup of the `0x5B08AD` stage. Indirect calls (~100-400 in
those trees) are not resolved, so join defensively too: every capsule-world vtable slot joins first (see the sync
points).

**Patch:**
1. **Kick site `0x5B00A3`.** Original 8 bytes: `41 80 BD 1C B9 03 01 00` (`cmp byte [r13+0x103B91C],0`). Replace with
   `jmp caveK` + 3 × `nop`.
   - `caveK` stores `r13` (mission), `rsi` (the agent list object) and the dt float `[rsp+0x40]` into slots.
   - It sets `busy = 1` and signals the capsule worker (`SetEvent`, or a submitted engine task).
   - It then jumps to `0x5B01B5`, past the loop and the flush.
   - Live after `0x5B01B5`: `r13`, `rsi`, `r14` (= 0), `xmm12`, `[rsp+0x40]`. All are nonvolatile or stack, so they are
     untouched.
2. **Worker.** Runs the original loop and flush on the stored values: per agent in the list (count from the P1
   small-vector at `mission+0x103B8F8`, inline flag `+0x103B91C`; elements from `rsi+0x3FC0`, inline flag
   `rsi+0x3FE4`), the same tests as the original. In order:
   - B record byte `+0x1C9` (active);
   - `[B+0x1F8]+0x10 >= 0`;
   - C-record float `+0x58` against 0.
   - Then it calls `vtbl+0x10(world, A1 slot record, C record)` or `vtbl+0x18(world, A1 slot record)`, and finally
     `vtbl+0x20(world, dt)`.
   - Implementation choices:
     - (a) a C# loop (unsafe pointers) on a dedicated thread, calling the two vtable slots through unmanaged function
       pointers;
     - (b) the same loop as a native stub, run as an engine task (`0x54F90` / `0x447F0` / `0x44DD0`).
   - (a) is simpler and keeps the engine's worker count unchanged. One extra thread on a CPU that is 40% idle is fine.
3. **Join site `0x5B0840`.** Original 7 bytes: `48 8D 05 D9 C2 01 00` (`lea rax,[rip+…0x5CCB20]`). Replace with
   `jmp caveJ` + 2 × `nop`.
   - `caveJ` waits while `busy` (spin with `pause`, then `SwitchToThread`), re-executes the original `lea` and jumps to
     `0x5B0847`.
4. **Defensive joins.** Copy the vtable `0xB252A0` (14 slots) and point `*(mission+0x1184388)` at the copy on mission
   start; that is simpler than patching `.rdata`. Every slot of the copy is a stub that, unless it runs on the capsule
   worker, first waits for `busy == 0` and then jumps to the original. Any query or edit from an unexpected stage then
   serialises correctly instead of racing.

**Sync points and data:**
- The worker reads agent C records (positions) while the contact gather (read) and the solver run.
- The solver's result passes `0x67B1E0`/`0x67AA00` write agent positions or velocities inside the window. The capsule
  pose can therefore be pre- or post-correction, or torn across components; the error is centimetres.
- The capsule world is query-only (AI proximity, missile hits), so a cm-level, one-stage-old pose is harmless.
- If torn reads ever matter, join before `0x5B042D` (just after the solver) instead. The window then covers only the
  contact gather and island solving, which are the big items anyway.

**Estimate:** the loop and flush leave the critical path. 2-4 ms at 4,000 fighters; about **0.5-1 ms per 1,000 moving
agents**.

**Risk:** low to medium.
- PhysX: one writer, no concurrent queries thanks to the joins. PxScene does not care which thread writes as long as
  writes are not concurrent.
- Failure mode: a missed path that touches the capsule world without going through the vtable. All the code references
  are listed above and all of them go through the vtable.

### Lever B: colour-parallel solve of giant contact islands (the barrier tail)

**What it saves.**
- Islands are solved in `pf` over islands (`0x679A64`, body `0x67BE40` → `0x679110` partition, then `0x678F80`
  Gauss-Seidel).
- In a melee most contacts sit in a few giant islands (hundreds to thousands of agents). Each is solved by one thread
  while the others idle at the barrier.
- With the 3-pass cap (already applied) this is still the longest chunk of the stage.

**Design:**
- Handle islands above a threshold (e.g. **≥ 256 contacts**) *before* the island `parallel_for`, on the calling thread,
  with all workers helping.
- Hide them from the `parallel_for` by setting their count to 0 for its duration (`+0x220` when inline, i.e.
  `+0x224 != 0`; otherwise `end = begin` at `+0x208`), then restore.
- Islands are disjoint in agents, so the order between islands does not matter.

**Hook site.** `0x679A64` `call 0x1D6570` (`E8 rel32`) → `call caveB`.
- `caveB` saves the volatile argument registers (`rcx`/`rdx`/`r8`/`r9`, `[rsp+0x20]`/`[rsp+0x28]`).
- It calls managed `SolveGiantIslands(solver = [rbp-0x48] closure → [closure+0], islands = [solver+0x20], count = esi)`,
  restores the registers, calls `0x1D6570`, then calls `RestoreCounts()`.
- The closure (`[rbp-0x48]` → 0x28-byte heap block) holds:
  - `+0` solver;
  - `+8` → float (`xmm2` for `0x678F80`);
  - `+0x10` → pointer (`r9`);
  - `+0x18` value (5th argument);
  - `+0x20` → pointer (6th argument).
  These are exactly what `0x67BE40` passes on.

**`SolveGiantIslands`** (managed, main thread), for each big island `i`:
1. `0x679110(solver, i)`: the engine's own partition (contacts with `+0x36 < 0` go last).
2. `0x67C4B0(solver, n, &iters, &k)`: the engine's own pass count and float, as `0x678F80` does.
3. **Greedy edge colouring:**
   - a per-agent `ulong` mask of used colours (agent slots from contact `+0x34` and `+0x36`, `+0x36 < 0` meaning
     static);
   - colour = lowest zero bit of `maskA | maskB`;
   - contacts grouped by colour;
   - O(contacts), with about 10-20 colours at melee densities.
4. Passes: `changed = true; for pass < iters while changed`, then for each colour run `pf(64)` over its contacts with
   an invoker (a managed delegate → native function pointer) that for each contact:
   - copies `+0x58→+0x50` and `+0x5C→+0x54`;
   - calls `0x67A010(solver, contact, r8 = *[closure+0x10], xmm3 = *[closure+8], [rsp+0x20] = k,
     [rsp+0x28] = [closure+0x18], [rsp+0x30] = *[closure+0x20])`. `0x67BE40` dereferences the same way; inside
     `0x678F80` these are its `r9`, `xmm2` and two stack arguments (checked at `0x67904F..0x67909C`);
   - ORs the result into `changed` (`Interlocked.Or`, or a per-chunk flag).

The calls into `0x67A010` are the engine's own pair math, unchanged. Only the order of pairs within a pass changes
(coloured Gauss-Seidel), which is as valid a Gauss-Seidel ordering as the engine's.

**Estimate.** The giant island's serial time divided by the worker count, plus colouring (about 1 µs per contact).
At 5k fighting that is roughly **2-5 ms off the solver stage tail and its barrier**. Confidence medium; it depends on
how giant the islands really are (§5 measures it).

**Risk:** medium.
- Crowd behaviour changes subtly through pair ordering.
- Managed code in a hot native stage. Mitigation: no allocation per frame (pooled arrays), and no GC-visible work in
  the invoker.
- `0x67A010` taking more than the documented arguments: verified from `0x678F80`'s call (`rcx`, `rdx`, `r8`, `xmm3`
  and three stack arguments), but confirm with the "colour equals serial" test in §5.

### Lever C (later, larger): splitting the serial pass `0x5DFC10`

The biggest serial item, but not a byte patch. A **two-phase split** would be:
1. **Parallel phase:** `pf` over P2, then over P3, running only the pure parts:
   - the action-set selection reads;
   - the movement → animation computation in `0x5F0FE0` **up to** its event emission;
   - the AI decision math in `0x5E0730` up to its side effects.
2. **Serial commit:**
   - sound events ("Yell", "Debacle");
   - morale updates;
   - managed callbacks 7, 19 and 59 (`Agent_OnAIInputSet`, weapon usage, flee position);
   - weapon/action changes;
   - corpse removal.

This needs side-effect queues inside `0x5E0730` and `0x5F0FE0` (each call site of `0x638370`, `0x5D5C70`, `0x5EE490`,
`0x5C0460`, `0x5EF420` and the callback sites redirected to "record, replay in the commit"). That is several dozen hook
sites with their own register states. Estimate about 3-6% of main at 5-10k. Do it only after A and B, with real
timings. Two cheap pieces of it are worth doing first:
- **corpse-removal budget:** a cave at `0x5FAEC4` (the `jmp 0x5BC020`) allowing at most k removals per frame, the rest
  deferred to the next frame. The late-battle ~5% becomes a smooth trickle.
- **AI tick at half rate** for line infantry (the `0x5DFCFD` cave in *All-fighting 10k plan*).

### Not recommended now: moving the PhysX step

The main step is already asynchronous (kick `0x5AFB8E`, wait `0x5B1036`). Kicking at the end of the previous frame
would overlap managed `OnTick` too. But the physics write-back (ragdolls, props, missiles) then races with the scene
tick and visuals, and the gain is bounded by the time actually spent waiting at `0x5B1036`. Measure that wait first
(§5).

## 4. Expected speed-up and risks

At about 5,000 fighting (about 60 ms today):

| Change | Saving | Risk |
|---|---|---|
| A: capsule task | 2.5-5 ms | low-medium |
| B: island colouring | 2-5 ms | medium |
| corpse-removal budget | 0-3 ms late in the battle (spikes removed) | low |
| `/maxThreadCount 16`/`24` (no patch) | 1-3 ms barrier latency | low |
| **Together** | **about 6-13 ms, i.e. 10-20%** | |

That is about 1.1-1.25× the fighters at the same frame time. A 2-3× jump needs lever C and fewer per-agent costs
(the AI half rate and a distant-soldier LOD, which is the user's call).

Main risks:
- races from unresolved indirect paths (mitigated by the vtable joins in A);
- crowd-feel changes (B);
- managed code inside hot native stages (B: keep it allocation-free).

Each switch is off by default.

## 5. Experiment for a future turn

Switches in `battle_settings.txt`, default 0:
- `mega_timers=1`: rdtsc caves around:
  - the capsule loop (`0x5B00A3..0x5B01B5`);
  - the solver call `0x5B0404`, and its largest island size and contact count;
  - the P2/P3 pass (`0x5AFE11..0x5AFEAC`);
  - the PhysX wait `0x5B1036`;
  - the agent-task wait `0x7E1C6`.

  It logs per second: ms per frame for each, island stats, and the fighting count. This alone tells which lever pays
  at 2k, 5k and 10k.
- `mega_capsule_async=1`: lever A.
- `mega_island_color=<min contacts>`: lever B. `mega_island_color_check=1` additionally solves one big island both
  ways on a copy of the working state and logs the max position difference; it must be tiny.

Runs, the existing big test (unattended):

```
run_autotest.ps1 -Mode "livingnew town_EN1 0.1 encounter big5000" -RunFiles "battle_settings.txt=battle_size=5000;mega_timers=1"
```

Then the same with `mega_capsule_async=1`, then with `mega_island_color=256`, then both, and `big2000` and `big10000`
for scaling.
- Compare the frame-time median, p95 and worst, and the per-section timers.
- Check the result log's kills and casualties stay plausible (combat still resolves), and that there are no
  "teleport"/contact warnings.
- Expected: capsule time leaves the critical path in the A runs; the solver section shrinks by about the worker count
  on giant islands in the B runs.

## Confidence

**High:**
- frame order (§0);
- the job-system API;
- stage sequence and hook-site bytes;
- capsule-world access list (all direct references);
- `0x67A010` touches only the contact and the two agents' working copies.

**Medium:**
- that no indirect path touches the capsule world inside the window (hence the vtable joins);
- the size estimates (no 2-5k profile with a real unwinder exists yet).

**Unverified:**
- what `0x60DE60`'s callers are (missiles assumed);
- how giant the islands get at 2-5k;
- how long the waits at `0x5B1036` and `0x7E1C6` are.
