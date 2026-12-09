# First-minute readiness check (offline, no game run)

Four checks, run against the installed game (1.5.5, War Sails), nothing launched. Build the mod into a scratch module
first (never the live one):

```
dotnet build CalradiaWorldEngine/CalradiaWorldEngine.csproj -c Release -p:ModuleName=CalradiaWorldEngineScratch -p:ModuleDir=<scratch>\mod
dotnet build tools/harmonycheck -c Release -o <scratch>\harmonycheck
<scratch>\harmonycheck\HarmonyCheck.exe <scratch>\mod\bin\Win64_Shipping_Client\CalradiaWorldEngine.dll <scratch>\harmony_report.md
<scratch>\harmonycheck\HarmonyCheck.exe <scratch>\mod\bin\Win64_Shipping_Client\CalradiaWorldEngine.dll --saves
python tools/check_data.py
```

Each exits 1 on a problem. Each was proven on planted faults before its result was trusted.

## 1. Harmony targets (`HarmonyCheck.exe`)

Every patch entry runs in its own process with the game's 0Harmony against the real assemblies: Harmony resolves each
target, matches the injected parameters and runs the transpilers, as at start-up; the checker adds the parameter
*type* checks Harmony skips. Every constant by-name reflection lookup in the mod (`typeof(X).GetMethod("Y")`,
`AccessTools.*`, `TypeByName`) is evaluated with real reflection too. The active mission models are War Sails'
(`NavalAgentStatCalculateModel`, `NavalAgentApplyDamageModel`), as in the campaign.

- 382 gameplay patches (437 with every switch that ships off turned on), 776 system-guard patches: **all resolve, no
  parameter mismatch, no ambiguous overload, no transpiler failure**. 300 constant lookups: none missing.
- Fixed: `NavmeshScanPatch` read the engine's PE header at a zero module handle when `TaleWorlds.Native.dll` is not
  loaded; it now stops there like the other engine patches.
- Left: one patch site in a test iterator (`AutoTestKeys` keys probe), read by hand; the two engine byte patches
  (navmesh scan, nav islands) need the engine loaded and are not exercised offline.

## 2. Isolation (`system_guard=1`, `Gameplay/SystemGuard.cs`)

Before: the engine called our behaviours' overrides unguarded (one throw = a crash); each start-up list (SubModule's
engine patches, ApplyPatches' 25 patch sets, the InteractionHub registrations, 39 campaign behaviours, ~95 world
behaviours, the views, the naval logics) stopped at the first throw; the application ticks had no try.

Now: every override the engine calls on our 212 mission/campaign systems, their RegisterEvents/SyncData and every
delegate they hand the game (event listeners, menu and dialogue callbacks) -- 776 methods -- has a Harmony finalizer:
the throw is logged once with its stack, shown once (WorldHealth.Fail), and that system is off for the session.
SyncData and end-of-mission clean-ups keep running; value-returning methods are caught, never skipped. Each start-up
step and each application-tick step has its own guard. Switch off = the old behaviour (exception filters rethrow).
Proven: a throwing `WorldHealth` tick is caught and the system stopped (`HARMONYCHECK_CALL`). Cost: ~3.3 s at
module load.

## 3. Data files (`tools/check_data.py`)

17 XML files well-formed. 89 references in our XML and 122 literal ids in the code resolve against our data, the
campaign modules' XML and the game's code registrars (`DefaultItems`, `DefaultItemCategories`).

- **Found: the hare crash.** `cwe_hare` stands on native's `hare` action set, which 1.5.5 ships commented out -- the
  crash ~20 ms after the first hares spawned (playtest 2026-10-24). Hares stay off; `AnimalAssets` now refuses them
  while the set is missing, even with `wildlife_hares=1`.
- Dead fallbacks: `Contests.Joust` falls back to items `lance` and `wooden_shield`, which don't exist (the first ids do).
- `item_category="animal"` is registered nowhere, but native's own items use it the same way (tolerated).
- Not checked: meshes and materials (binary resources); 41 lookups whose id is not a literal.

## 4. Save definers (`HarmonyCheck.exe --saves`)

Native's own `DefinitionContext.FillWithCurrentTypes` over every definer (1285 definitions, 22 ours: Jobs 3_141_000,
Hunting 3_142_000, Naval 3_143_000), plus: ids shared by two definitions, unmarked fields of our saved classes, saved
member types without a definition, `SyncData<T>` types without one (52 checked), and our issue/quest/party-component
subclasses that no definer registers. **No problems, no unmarked field.**

## 5. Worker-thread tripwire (`worker_tripwire=1`, `Gameplay/WorkerTripwire.cs`; `HarmonyCheck.exe --tripwire`)

The lead for the rare GC freeze (a GC that can't finish while native threads hold the engine allocator): our patch
code running, and allocating, on engine worker threads.

- **Evidence (in game).** Every Harmony patch of ours gets one more patch method folded into the same Harmony.Patch
  (prefix, else postfix, else finalizer: no method patched twice): a generated slot (WorkerTripwire.Slots.cs, 2048)
  that compares the managed thread id with the main thread's -- the game loop's thread, taken every application tick
  (the module loads on another: thread 3 at load, 38 after, in the 2000-man battle); when it changes, the slots whose
  first hit was the new main thread (false hits) are armed again. Off the main thread, once per method: name, thread,
  8 managed frames to the log; at world close the list ("worker tripwire: world close -- N of M ..."). Cost measured
  offline: +2 ns a call on the main thread, no allocation; the first hit per method allocates its log line.
- **Reading (static, harmonycheck report).** Roots: every method native marks callable from several threads
  (ManagedFromNativeCallback isMultiThreadCallable) and every delegate handed to TWParallel / Parallel / Task /
  ThreadPool / a new Thread; walked through calls and the game's own virtual/interface dispatch (92 roots, 3186
  methods). Patch targets reached:
  - `NavalAgentApplyDamageModel.DecideCrushedThrough` <- CombatMechanics.CrushedThroughPostfix, from the native
    multi-thread callback Mission.GetDefendCollisionResults. When the player's guard breaks it calls
    `Say(new TextObject(...))`: an allocation and a UI message on a worker.
  - `Agent.GetCurrentNavigationFaceId` <- SiegeScope.PostFaceId, from the parallel agent tick (Mission.AgentTickMT >
    CommonAIComponent.CanPanic): every agent, every tick. It returns at once unless a siege's inside override is on, and
    reads only position and statics then (InsideOverrides++ is not atomic).
  Not followed: delegates invoked by the game (events), so a handler of ours raised on a worker shows only in game.

## 6. Worker marshal (`worker_marshal=1`, `Gameplay/WorkerMarshal.cs`; `HarmonyCheck.exe --marshal`)

The tripwire's finding: native raises Mission.OnAgentRemoved (thread 63 in a 2000-man battle), OnAgentDismount and the
item-drop event on its worker threads, so our handlers ran there. Now our behaviours' OnAgentRemoved,
OnEarlyAgentRemoved, OnAgentDeleted, OnAgentMount/Dismount, OnAgentFleeing/Panicked, OnAgentBuild,
OnAgentAlarmedStateChanged (the loading thread, after world open) and our OnItemDrop / OnItemPickup handlers (41 methods) take the worker marshal's prefix in the system guard: off the main thread the call
goes into a preallocated lock-free ring (8192 cells, no allocation) and is skipped there; it is replayed on the main
thread, in order, at the start of the next mission tick (Mission.OnPreTick, after WaitTickCompletion). Native's own
behaviours are untouched. Proven offline: queued from a worker, run at once on the main thread, replayed at the
pre-tick, dropped when another mission ticks.

A handler sees the removal a frame late: Mission.MainAgent is null by then for a dead player, Formation is cleared,
and a deleted agent has lost its Team and its native side. The entry captures, on the worker, whether the agent (and
the affector) was the main agent, IsHuman, Position, Team and MountAgent; `WorkerMarshal.IsMain / IsHuman / PositionOf
/ TeamOf / MountOf` answer with them while the call replays. Every handler was read; the ones that read such state now
ask those: WorldMusicDirector, LootField, Hunting, NavalFight, WorldAlleys, WorldPrisonBreak, Law, ArenaPractice,
PocketTournament, CampaignAssault, LordsHallFight, OpenWorldBattles, OpenWorldConversations, Dogs. The rest only
remove the agent from their own collections (or read managed fields: Index, Origin, Character), which a frame later
is the same. No handler reads the agent's Formation. At world close: "worker marshal: world close -- N queued ...".

### 6b. After the marshal battle's crash (2026-10-25 20:04; `dead_agent_guard=1`, `Gameplay/DeadAgentGuard.cs`; `HarmonyCheck.exe --deadagent`)

Native+0x6A5305 in the parallel AI movement update, [agent+0xAD8] (its mission) null: the AI of an agent the mission
had let go was ticked -- something gave it AI work back. Audit of the replay path:
- The marshal now takes only the callbacks the tripwire saw off the main thread: OnAgentRemoved, OnEarlyAgentRemoved,
  OnAgentDeleted, OnAgentDismount, OnAgentAlarmedStateChanged, OnItemDrop (37 methods). OnAgentBuild, OnAgentMount,
  OnAgentFleeing/Panicked and OnItemPickup run where native calls them again.
- A replayed dismount, alarm or drop whose agent is no longer active (or out of the mission) is skipped (counted
  "skipped (agent gone)"); a replayed removal is bookkeeping and runs.
- The removal handlers' bodies: none calls a native mutator on the removed agent itself. Some act on other agents of
  theirs (SingleOrders.Release on the men whose target fell -- it checks IsActive; Scouts.Home on the dead scout's
  horse -- IsActive-checked; Hunting's flee and Law's React on the rest of a group or the bystanders), which a frame later
  may hold another agent removed in the same frame whose own replay has not run. Law.Crime/React read the victim's
  Position (a deleted agent's freed native side): now WorkerMarshal.PositionOf.
- The central net, for replays and for our ticks between a removal and its replay alike: Agent's AI / movement / team /
  controller / formation / flags / teleport / equipment / mount / use-object mutators (36) refuse, from our code on the
  main thread, an agent that is not active; logged once per method and caller ("dead agent guard: refused ..."). Native's
  own calls (its removal and deletion steps call some on the dying agent) and worker-thread calls pass. Proven offline:
  ours on a killed agent refused, the same call from outside our code let through, ours on an active agent let through.
