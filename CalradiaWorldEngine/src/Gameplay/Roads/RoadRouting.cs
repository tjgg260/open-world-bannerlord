using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Roads
{
    /// <summary>
    /// AI parties on the roads (ROADS_DESIGN.md 7.2, R6b; battle_settings.txt <c>roads_ai</c>): the walkers follow their
    /// party's campaign position, so to see parties on the roads the campaign path itself follows them. A postfix on the
    /// private MobileParty.ComputePath: for a land party heading to a point or a settlement more than 1.5 km away, with
    /// a road node within 1.5 km of both ends --
    /// <list type="number">
    /// <item>Dijkstra on the road graph by travel time (the road speed bonus counted), cached per node pair;</item>
    /// <item>taken if its time is at most the native path's x 1.15;</item>
    /// <item>simplified (Douglas-Peucker, at most 125 corners and the target: a NavigationPath holds 128) and written
    /// over the native path, ending at the native target;</item>
    /// <item>every leg checked every 20 m on the campaign navmesh -- a face, of a terrain the party may walk (the road's
    /// legs once per node pair): any failure keeps the native path. A road leg that fails is cut at the road's point farthest from
    /// it until it walks (roads_ai_split);</item>
    /// <item>a party that asked for a pair not built yet is re-pathed once it is (roads_ai_repath).</item>
    /// </list>
    /// The player's party, parties at sea or pathing over sea (navigation type not Default), fleeing ones and ones
    /// chasing a party keep the native path. Saves keep the native path serialization (the corners are plain points).
    /// <para>The postfix runs on the campaign's parallel party tick (DoAIMove), so on a worker it allocates nothing, takes no lock and
    /// writes only Interlocked counters, one lock-free slot of <see cref="OnRoadRoute"/> and the party's own path. What it reads is a
    /// snapshot the main thread publishes: the road graph (read only once loaded; <see cref="MainTick"/> loads it, a worker never does)
    /// and the node-pair legs (immutable once built, in a ConcurrentDictionary only the main thread writes). A worker that finds a pair
    /// missing asks for it through a lock-free ring and keeps the native path this time; <see cref="MainTick"/>, between the campaign's
    /// ticks, builds the asked pairs within a time budget. A re-path on the main thread builds its pair at once, as before.</para>
    /// </summary>
    public static partial class RoadRouting
    {
        public static bool On => BattleSettings.RoadsAi;

        private const float NearRoad = 1500f, MinTrip = 1500f, SampleMetres = 20f, SimplifyMetres = 12f;
        private const double BuildBudgetMs = 1.5;
        /// <summary>The road is taken if its time is at most the native path's x this (roads_ai_slack; a plain float a worker reads,
        /// set by <see cref="MainTick"/>). Offline, from the world's road graph (2026-11-01): the road between two gates is a median
        /// 1.7-2.0 x the straight line, so at 1.15 how many trips take it depends on how far native's paths wander, which only a run's
        /// <see cref="Report"/> shows.</summary>
        private static float _slack = 1.15f;
        private static bool _banditsOffRoad, _repath, _split, _detour;
        private static int _detoured, _faultLines;
        /// <summary>Road legs made walkable by a way round a stretch off walkable campaign ground (roads_ai_detour; tests and logs).</summary>
        public static int Detoured => _detoured;

        // ---- tests and logs
        // (Counted from the campaign's parallel party ticks: Interlocked.)
        private static int _considered, _routed, _longer, _invalid;
        // Why a trip near roads kept the native path (2026-11-08: run 20261108_134050 had 328 considered and 1 routed, no reason shown):
        // its pair's leg not built yet, no road between its nodes, the road leg off walkable ground, the walk onto or off the road.
        private static int _waiting, _noRoute, _badLeg, _badOnto, _badOff, _repaths;
        private static long _ticks;
        public static int Considered => _considered;
        public static int Routed => _routed;
        public static int Longer => _longer;
        public static int Invalid => _invalid;
        public static int Waiting => _waiting;
        public static int NoRoute => _noRoute;
        public static int Repaths => _repaths;
        public static double Ms => System.Threading.Interlocked.Read(ref _ticks) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

        /// <summary>Parties whose current path is a road route (a test samples their positions against the road). Lock-free and
        /// allocation-free for the worker threads: one slot a party, found by its identity hash; a party that shares its slot with another
        /// may be missed (the set only ever under-reports).</summary>
        public sealed class RouteSet
        {
            private const int Mask = 16383;
            private readonly MobileParty[] _slots = new MobileParty[Mask + 1];
            private static int Slot(MobileParty p) => RuntimeHelpers.GetHashCode(p) & Mask;

            public bool Contains(MobileParty p) => p != null && ReferenceEquals(Volatile.Read(ref _slots[Slot(p)]), p);
            internal void Add(MobileParty p) { if (p != null) Volatile.Write(ref _slots[Slot(p)], p); }
            internal void Remove(MobileParty p)
            {
                if (p == null) return;
                ref MobileParty s = ref _slots[Slot(p)];
                if (ReferenceEquals(Volatile.Read(ref s), p)) Interlocked.CompareExchange(ref s, null, p);
            }
            public void Clear() => Array.Clear(_slots, 0, _slots.Length);
        }

        public static readonly RouteSet OnRoadRoute = new RouteSet();

        private static void Count(ref int counter) => System.Threading.Interlocked.Increment(ref counter);

        private static int _mainId = -1;
        private static bool OnMain => Environment.CurrentManagedThreadId == _mainId;
        private static readonly Func<RoadNetwork.Node, bool> HasRoad = n => n.Segments.Count > 0;
        private static Exception _fault;       // (the first failure of a routing step since the last log; a worker only stores the reference)
        private static MobileParty _faultParty;
        private static int _faultsLogged;

        public static void Apply(Harmony h)
        {
            _mainId = Environment.CurrentManagedThreadId;   // (the module loads on another thread than the game loop's -- 3 at load, 38 after in a test run; MainTick takes the main one every frame, and before it the native path is kept)
            try
            {
                var target = AccessTools.Method(typeof(MobileParty), "ComputePath", new[] { typeof(CampaignVec2), typeof(MobileParty.NavigationType), typeof(bool) });
                if (target == null) throw new MissingMethodException("MobileParty.ComputePath(CampaignVec2, NavigationType, bool)");
                h.Patch(target, postfix: new HarmonyMethod(typeof(RoadRouting), nameof(ComputePathPostfix)));
                GameplayHost.Patched.Add("MobileParty.ComputePath (postfix, roads)");
                Log.Info("roads: patched MobileParty.ComputePath (parties follow the roads; on with roads_ai=1)");
            }
            catch (Exception e) { GameplayHost.PatchFailures.Add("MobileParty.ComputePath (roads)"); Log.Info($"roads: FAILED to patch MobileParty.ComputePath: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>The main thread, once a frame before the campaign's tick (LivingWorld): loads the road network where a worker may only
        /// look at it, drops the legs of another world's network, builds the node pairs the workers asked for (within
        /// <see cref="BuildBudgetMs"/> ms a frame, at least one) and logs what a worker could not.</summary>
        public static void MainTick()
        {
            ReadSwitches();
            Exception fault = Interlocked.Exchange(ref _fault, null);
            if (fault != null && _faultsLogged++ < 5) Log.Info($"roads: routing {_faultParty?.StringId} failed: {fault.GetType().Name}: {fault.Message}");
            _ = LivingWorld.Scene; _ = LivingWorld.Scale;   // (both resolve on first use: here, not on a worker)
            RoadNetwork net = RoadNetwork.Current;   // (the load, if there is one, happens here: the road speed, the weather's road checks and the floods only look)
            if (net == null) return;
            UseNetwork(net);
            _move = BattleSettings.RoadsMove;
            if (_move) { net.PrepareJoins(); net.CheckTier(); }   // (once a network)
            if (!On) return;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            long budget = (long)(BuildBudgetMs * System.Diagnostics.Stopwatch.Frequency / 1000.0);
            bool built = false;
            while (NextRequest(out long key))
            {
                if (!_legs.ContainsKey(key)) { BuildAsked(net, (int)(key >> 32), (int)(uint)key, key); built = true; }
                ClearPending(key);
                if (System.Diagnostics.Stopwatch.GetTimestamp() - t0 > budget) break;
            }
            // ai_road_warmstart: the gate pairs not built yet, behind the asked ones; the loading screen's budget while it is up.
            if (_warm && WarmLeft(net))
            {
                bool screen = LoadingScreenUp();
                if (screen) { if (!World.WorldLoadGate.Present) WarmBuild(net, RoadWarmRules.ScreenBudgetMs, System.Diagnostics.Stopwatch.GetTimestamp(), true); }   // (the gate, when there is one, builds under the screen: WarmStep)
                else if (System.Diagnostics.Stopwatch.GetTimestamp() - t0 < budget / 2) { WarmBuild(net, BuildBudgetMs, t0, false); built = true; }
            }
            if (built)
            {
                long bt = System.Diagnostics.Stopwatch.GetTimestamp() - t0;
                _buildTicks += bt;
                if (bt > _buildWorstTicks) _buildWorstTicks = bt;
                _buildFrames++;
            }
            if (_repath)
            {
                long r0 = System.Diagnostics.Stopwatch.GetTimestamp();
                if (RepathAskers(net) > 0)
                {
                    long dt = System.Diagnostics.Stopwatch.GetTimestamp() - r0;
                    _repathTicks += dt;
                    if (dt > _repathWorstTicks) _repathWorstTicks = dt;
                    _repathFrames++;
                }
            }
            // (Once a minute in the log: what the routing did and what it cost, for frame pairs such as roads_ai_repath / roads_ai_split on and off.)
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            if (now >= _nextLog)
            {
                if (_nextLog != 0) Log.Info("roads: " + Report());
                _nextLog = now + 60L * System.Diagnostics.Stopwatch.Frequency;
            }
        }

        /// <summary>Main thread: the switches the workers read as plain fields. A change of roads_ai_detour forgets the built legs (they
        /// were worked out the other way).</summary>
        private static void ReadSwitches()
        {
            _mainId = Environment.CurrentManagedThreadId;
            _slack = BattleSettings.RoadsAiSlack;
            _banditsOffRoad = BattleSettings.PartyColumn;
            _repath = BattleSettings.RoadsAiRepath;
            _split = BattleSettings.RoadsAiSplit;
            _warm = BattleSettings.AiRoadWarmstart;
            bool detour = BattleSettings.RoadsAiDetour;
            if (detour != _detour)
            {
                _detour = detour;
                _legs.Clear();
                _legCount = 0;
                _warmOf = null;   // (the gate pairs again, the new way)
            }
            if (_warm && Volatile.Read(ref _excludedLand) == null && Campaign.Current?.Models?.PartyNavigationModel != null)
                Volatile.Write(ref _excludedLand, Campaign.Current.Models.PartyNavigationModel.GetInvalidTerrainTypesForNavigationType(MobileParty.NavigationType.Default));
        }

        // ---- ai_road_warmstart (R-159 part A, tools/design/ROAD_TRAFFIC.md): every gate pair's leg built at the load, nearest first,
        // published both ways. Before, a leg was built the first time a party asked for it, so every party that pathed at the load kept
        // native's path (the user's session: 23 of 46 first trips "waiting for a leg").
        private static bool _warm;
        private static RoadNetwork _warmOf;
        private static List<(int A, int B)> _warmPairs;
        private static int _warmNext, _warmBuilt, _warmGates, _warmAtRelease = -1;
        private static long _warmTicks, _warmScreenTicks;
        private static bool _warmDoneLogged;
        /// <summary>Tests and logs: the gate pairs queued, gone through, and gone through when the loading screen went.</summary>
        public static int WarmPairs => _warmPairs?.Count ?? 0;
        public static int WarmDone => _warmNext;
        public static int WarmAtRelease => _warmAtRelease;

        /// <summary>WorldLoadGate, main thread, each frame the loading screen is up: the gate pairs built within the screen's budget.
        /// Nothing unless roads_ai and ai_road_warmstart are on.</summary>
        public static void WarmStep()
        {
            if (!BattleSettings.AiRoadWarmstart || !On) return;
            ReadSwitches();
            _ = LivingWorld.Scene; _ = LivingWorld.Scale;
            RoadNetwork net = RoadNetwork.Current;
            if (net == null) return;
            UseNetwork(net);
            if (WarmLeft(net)) WarmBuild(net, RoadWarmRules.ScreenBudgetMs, System.Diagnostics.Stopwatch.GetTimestamp(), true);
        }

        /// <summary>WorldLoadGate, once, when the loading screen goes: how far the build got under it.</summary>
        public static void WarmScreenDown()
        {
            if (!_warm || _warmPairs == null || _warmAtRelease >= 0) return;
            _warmAtRelease = _warmNext;
            Log.Info($"roads: warm start -- {_warmNext} of {_warmPairs.Count} gate pairs gone through under the loading screen " +
                     $"({_warmBuilt} built, {_warmScreenTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency:F0} ms); the rest at {BuildBudgetMs} ms a frame");
        }

        private static bool LoadingScreenUp()
        {
            try { return TaleWorlds.Engine.LoadingWindow.IsLoadingWindowActive; } catch { return false; }
        }

        /// <summary>Main thread: whether gate pairs of this network are left to build (the queue made once a network).</summary>
        private static bool WarmLeft(RoadNetwork net)
        {
            if (!ReferenceEquals(_warmOf, net))
            {
                _warmOf = net;
                _warmNext = _warmBuilt = 0;
                _warmAtRelease = -1;
                _warmTicks = _warmScreenTicks = 0;
                _warmDoneLogged = false;
                var ids = new List<int>();
                var xs = new List<float>();
                var ys = new List<float>();
                foreach (RoadNetwork.Node n in net.Nodes)
                {
                    if (n == null || n.Settlement == null || n.Segments.Count == 0 || !n.Pos.IsValid) continue;
                    ids.Add(n.Id); xs.Add(n.Pos.x); ys.Add(n.Pos.y);
                }
                _warmGates = ids.Count;
                _warmPairs = RoadWarmRules.Pairs(ids, xs, ys);
                Log.Info($"roads: warm start -- {_warmGates} gate nodes, {_warmPairs.Count} pairs to build, nearest first (ai_road_warmstart)");
            }
            return _warmNext < _warmPairs.Count;
        }

        /// <summary>Main thread: gate pairs built until the budget from t0 is spent (at least one).</summary>
        private static void WarmBuild(RoadNetwork net, double budgetMs, long t0, bool screen)
        {
            long budget = (long)(budgetMs * System.Diagnostics.Stopwatch.Frequency / 1000.0), s0 = System.Diagnostics.Stopwatch.GetTimestamp();
            while (_warmNext < _warmPairs.Count)
            {
                var (a, b) = _warmPairs[_warmNext++];
                long ab = RoadWarmRules.Key(a, b), ba = RoadWarmRules.Key(b, a);
                if (_legs.TryGetValue(ab, out RoadLeg leg)) { if (!_legs.ContainsKey(ba)) PublishReverse(ba, leg); }
                else if (_legs.TryGetValue(ba, out leg)) PublishReverse(ab, leg);
                else { PublishReverse(ba, Build(net, a, b, ab)); _warmBuilt++; }
                if (System.Diagnostics.Stopwatch.GetTimestamp() - t0 > budget) break;
            }
            long dt = System.Diagnostics.Stopwatch.GetTimestamp() - s0;
            _warmTicks += dt;
            if (screen) _warmScreenTicks += dt;
            if (_warmNext >= _warmPairs.Count && !_warmDoneLogged)
            {
                _warmDoneLogged = true;
                Log.Info($"roads: warm start -- all {_warmPairs.Count} gate pairs gone through ({_warmBuilt} built, {_warmTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency:F0} ms " +
                         $"in all, {_warmScreenTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency:F0} ms of it under the loading screen)");
            }
        }

        /// <summary>Main thread (road_traffic's villager warm start): the point at a fraction of the road between the road nodes nearest two
        /// scene points, on ground a land party may stand on. Only a leg already built (ai_road_warmstart builds the gate pairs at the load):
        /// a missing one is asked for, never built here, so an hourly tick that places many parties costs no leg builds. False when there is
        /// no built walkable road between them.</summary>
        public static bool PointAlongRoad(Vec2 from, Vec2 to, float fraction, out Vec2 at)
        {
            at = Vec2.Invalid;
            RoadNetwork net = RoadNetwork.Current;
            if (net == null) return false;
            UseNetwork(net);
            RoadNetwork.Node a = net.NearestNode(from, NearRoad, HasRoad), b = net.NearestNode(to, NearRoad, HasRoad);
            if (a == null || b == null || a == b) return false;
            long key = RoadWarmRules.Key(a.Id, b.Id);
            if (!_legs.TryGetValue(key, out RoadLeg leg)) { Request(key); return false; }
            if (leg == null || !leg.Valid || leg.Corners == null || leg.Corners.Count < 2) return false;
            var xs = new List<float>(leg.Corners.Count);
            var ys = new List<float>(leg.Corners.Count);
            foreach (Vec2 c in leg.Corners) { xs.Add(c.x); ys.Add(c.y); }
            if (!Alive.VillagerWarmRules.PointAlong(xs, ys, fraction, out float x, out float y)) return false;
            at = new Vec2(x, y);
            return Standable(at);
        }

        /// <summary>Main thread: an asked pair; with ai_road_warmstart its other way is published with it.</summary>
        private static RoadLeg BuildAsked(RoadNetwork net, int a, int b, long key)
        {
            RoadLeg leg = Build(net, a, b, key);
            if (_warm && !_legs.ContainsKey(RoadWarmRules.Key(b, a))) PublishReverse(RoadWarmRules.Key(b, a), leg);
            return leg;
        }

        /// <summary>Main thread: a built leg published for the other way (the same road reversed; null stays null: no route either way).</summary>
        private static void PublishReverse(long key, RoadLeg leg)
        {
            if (leg == null) { Publish(key, null); return; }
            Publish(key, new RoadLeg { Corners = RoadWarmRules.Reversed(leg.Corners), Time = leg.Time, Valid = leg.Valid, Fault = leg.Fault });
        }

        private static long _repathTicks, _repathWorstTicks, _buildTicks, _buildWorstTicks, _nextLog;
        private static int _repathFrames, _buildFrames;
        /// <summary>Main-thread time building the legs the workers asked for, in all and the worst frame's.</summary>
        public static double BuildMs => _buildTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        public static double BuildWorstMs => _buildWorstTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        /// <summary>Main-thread time of the re-paths (native's path search included), in all and the worst frame's.</summary>
        public static double RepathMs => _repathTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        public static double RepathWorstMs => _repathWorstTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

        // ---- the parties that asked for a pair not built yet (roads_ai_repath): re-pathed on the main thread once it is. Without
        // this a party kept the native path for its whole trip, as native re-paths only on a new decision (run 20261108_134050:
        // 273 of 328 trips near roads were waiting for a leg). A lock-free ring as the requests' (a slot a call; the main thread
        // the only reader): a party may be in it more than once, and a lost slot only means a trip on the native path, as before.
        private const int AskRing = 512, RepathsPerFrame = 4;
        private static readonly MobileParty[] _askers = new MobileParty[AskRing];
        private static readonly long[] _askerKeys = new long[AskRing];
        private static int _askWrite, _askRead;

        private static void Asked(MobileParty party, long key)
        {
            if (!_repath) return;
            int i = (Interlocked.Increment(ref _askWrite) - 1) & (AskRing - 1);
            Volatile.Write(ref _askerKeys[i], key);
            Volatile.Write(ref _askers[i], party);
        }

        /// <summary>Main thread, between the campaign's ticks: up to <see cref="RepathsPerFrame"/> parties whose pair is built now
        /// re-path (native's own RecalculateLongTermPath; the postfix then finds the leg), if they still go where they asked for.</summary>
        private static int RepathAskers(RoadNetwork net)
        {
            int write = Volatile.Read(ref _askWrite);
            if (write - _askRead > AskRing) _askRead = write - AskRing;   // overflowed: the oldest are lost
            int done = 0;
            while (done < RepathsPerFrame && _askRead < write)
            {
                int slot = _askRead & (AskRing - 1);
                MobileParty p = Volatile.Read(ref _askers[slot]);
                if (p == null) break;   // (a worker has taken the slot and not written yet: next frame)
                long key = Volatile.Read(ref _askerKeys[slot]);
                if (!_legs.ContainsKey(key) && Volatile.Read(ref _pending[PendingSlot(key)]) == key) break;   // still to be built: next frame
                Interlocked.CompareExchange(ref _askers[slot], null, p);
                _askRead++;
                if (!_legs.TryGetValue(key, out RoadLeg leg) || leg == null || !leg.Valid || !StillGoing(p, net, (int)(uint)key)) continue;
                done++;
                p.RecalculateLongTermPath();
                Count(ref _repaths);
            }
            return done;
        }

        /// <summary>Whether a party that asked for a pair still walks a land trip to that pair's end node.</summary>
        private static bool StillGoing(MobileParty p, RoadNetwork net, int endNode)
        {
            if (!p.IsActive || p.IsMainParty || p.IsCurrentlyAtSea || p.MapEvent != null || p.CurrentSettlement != null || p.AttachedTo != null || p.IsFleeing()) return false;
            if (p.DesiredAiNavigationType != MobileParty.NavigationType.Default) return false;
            if (p.DefaultBehavior != AiBehavior.GoToSettlement && p.DefaultBehavior != AiBehavior.GoToPoint) return false;
            if (p.MoveTargetParty != null && p.TargetSettlement == null) return false;
            CampaignVec2 target = p.TargetSettlement != null ? (p.IsTargetingPort ? p.TargetSettlement.PortPosition : p.TargetSettlement.GatePosition) : p.TargetPosition;
            if (!target.IsValid()) return false;
            if (_move) return true;   // (roads_move: its ends are road points, not nodes; the postfix looks again)
            RoadNetwork.Node b = net.NearestNode(LivingWorld.MapToScene(target.ToVec2()), NearRoad, HasRoad);
            return b != null && b.Id == endNode;
        }

        private static void ComputePathPostfix(MobileParty __instance, CampaignVec2 newTargetPosition, MobileParty.NavigationType navigationType, bool cacheNextLongTermPathPoint, ref bool __result)
        {
            OnRoadRoute.Remove(__instance);
            if (!On || !__result || __instance == null || __instance.IsMainParty || __instance.IsCurrentlyAtSea || navigationType != MobileParty.NavigationType.Default) return;
            if (_banditsOffRoad && __instance.IsBandit) return;   // (party_column: bandits keep off the road; a plain bool a worker reads, set by MainTick)
            if (!cacheNextLongTermPathPoint || __instance.IsFleeing()) return;   // fleeing: DoAIMove passes !IsFleeing(), but the flee AI's RecalculateLongTermPath passes true
            if (__instance.MoveTargetParty != null && __instance.TargetSettlement == null) return;   // chasing a party
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                TryRoad(__instance, newTargetPosition);
            }
            catch (Exception e)
            {
                Count(ref _invalid);
                if (Interlocked.CompareExchange(ref _fault, e, null) == null) _faultParty = __instance;   // (logged by MainTick)
            }
            finally
            {
                System.Threading.Interlocked.Add(ref _ticks, System.Diagnostics.Stopwatch.GetTimestamp() - t0);
            }
        }

        /// <summary>A node pair's road, worked out once: its simplified corners (scene metres), its travel time, and
        /// whether every leg is walkable campaign ground (the graph does not change in a run). Immutable once published.</summary>
        private sealed class RoadLeg
        {
            public List<Vec2> Corners;
            public float Time;
            public bool Valid;
            /// <summary>Why it is not valid (tests and logs).</summary>
            public string Fault;
        }

        // Written by the main thread only (a null value: the pair has no route); read by every thread.
        private static readonly ConcurrentDictionary<long, RoadLeg> _legs = new ConcurrentDictionary<long, RoadLeg>();
        private static RoadNetwork _legsOf;
        private static int _legCount;

        /// <summary>Main thread: the legs belong to this network; another one (a new world) starts afresh.</summary>
        private static void UseNetwork(RoadNetwork net)
        {
            if (ReferenceEquals(Volatile.Read(ref _legsOf), net)) return;
            _legs.Clear();
            _legCount = 0;
            Array.Clear(_pending, 0, _pending.Length);
            _requestRead = Volatile.Read(ref _requestWrite);
            Volatile.Write(ref _legsOf, net);
        }

        // ---- what a worker asks for: node pairs, in a lock-free ring (one writer slot a call, the main thread the only reader)
        private const int RequestRing = 512, PendingSlots = 4096;
        private static readonly long[] _requests = new long[RequestRing];
        private static readonly long[] _pending = new long[PendingSlots];   // direct-mapped: the pairs asked for and not built yet (a pair is asked once, not once a call)
        private static int _requestWrite, _requestRead;

        private static int PendingSlot(long key) => (int)(((ulong)key * 0x9E3779B97F4A7C15UL) >> 52);

        private static void Request(long key)
        {
            int slot = PendingSlot(key);
            if (Volatile.Read(ref _pending[slot]) == key) return;
            Volatile.Write(ref _pending[slot], key);
            int i = (Interlocked.Increment(ref _requestWrite) - 1) & (RequestRing - 1);
            Volatile.Write(ref _requests[i], key);
        }

        private static bool NextRequest(out long key)
        {
            key = 0;
            int write = Volatile.Read(ref _requestWrite);
            if (write - _requestRead > RequestRing)
            {
                _requestRead = write - RequestRing;   // overflowed: the oldest asks are gone, and so must their marks be, or they would never be asked again
                Array.Clear(_pending, 0, _pending.Length);
            }
            if (_requestRead >= write) return false;
            long k = Interlocked.Exchange(ref _requests[_requestRead & (RequestRing - 1)], 0);
            if (k == 0) return false;   // (a worker has taken the slot and not written yet: next frame)
            _requestRead++;
            key = k;
            return true;
        }

        private static void ClearPending(long key) => Interlocked.CompareExchange(ref _pending[PendingSlot(key)], 0, key);

        private static void TryRoad(MobileParty party, CampaignVec2 target)
        {
            bool main = OnMain;
            RoadNetwork net = main ? RoadNetwork.Current : RoadNetwork.Published;
            NavigationPath path = party.Path;
            if (net == null || path == null || path.Size == 0) return;
            if (!ReferenceEquals(Volatile.Read(ref _legsOf), net))
            {
                if (!main) return;   // (the main thread has not taken this network yet: the native path until it does)
                UseNetwork(net);
            }
            Answer move = TryMove(party, target, net, main);
            if (move != Answer.NotMine) return;   // (roads_move: written, or native's path kept)
            Vec2 startMap = party.Position.ToVec2(), endMap = target.ToVec2();
            Vec2 start = LivingWorld.MapToScene(startMap), end = LivingWorld.MapToScene(endMap);
            if ((end - start).Length < MinTrip) return;
            RoadNetwork.Node a = net.NearestNode(start, NearRoad, HasRoad);
            RoadNetwork.Node b = net.NearestNode(end, NearRoad, HasRoad);
            if (a == null || b == null || a == b) return;
            Count(ref _considered);
            RoadLeg leg = Leg(net, a.Id, b.Id, main, party);
            if (leg == null) return;
            if (!leg.Valid) { Count(ref _invalid); Count(ref _badLeg); return; }
            // Time on the road route against the native path's (metres at walking pace; the road's own bonus counted).
            float roadTime = (a.Pos - start).Length + (end - b.Pos).Length + leg.Time;
            float scale = LivingWorld.Scale, native = 0f;
            Vec2 prev = startMap;
            // (march_route_going: the native path's time on the going, and the slack that goes with it; off, its length and roads_ai_slack.)
            bool going = CalradiaWorldEngine.Gameplay.Party.MarchCampaign.RouteOn;
            for (int i = 0; i < path.Size; i++)
            {
                native += going ? CalradiaWorldEngine.Gameplay.Party.MarchCampaign.OffRoadTime(LivingWorld.MapToScene(prev), LivingWorld.MapToScene(path.PathPoints[i]), party) : (path.PathPoints[i] - prev).Length * scale;
                prev = path.PathPoints[i];
            }
            if (roadTime > native * (going ? CalradiaWorldEngine.Gameplay.Party.MarchCampaign.RoadSlack(party) : _slack)) { Count(ref _longer); return; }
            // The two legs of this trip: onto the road, and off it to the target.
            if (!Walkable(start, leg.Corners[0])) { Count(ref _invalid); Count(ref _badOnto); return; }
            if (!Walkable(leg.Corners[leg.Corners.Count - 1], end)) { Count(ref _invalid); Count(ref _badOff); return; }
            int count = leg.Corners.Count + 1;
            for (int i = 0; i < leg.Corners.Count; i++) path.OverridePathPointAtIndex(i, LivingWorld.SceneToMap(leg.Corners[i]));
            path.OverridePathPointAtIndex(count - 1, endMap);   // exactly the native target
            path.Size = count;
            party.NextLongTermPathPoint = new CampaignVec2(path.PathPoints[0], true);
            Count(ref _routed);
            OnRoadRoute.Add(party);
        }

        private static int _builtAt = -1, _builtThisTick;

        /// <summary>The leg of a node pair: from the published ones; a missing one is asked for (a worker) or built now (the main thread).</summary>
        private static RoadLeg Leg(RoadNetwork net, int a, int b, bool main, MobileParty party)
        {
            long key = ((long)a << 32) | (uint)b;
            if (_legs.TryGetValue(key, out RoadLeg leg))
            {
                if (leg == null) Count(ref _noRoute);
                return leg;
            }
            if (!main) { Count(ref _waiting); Request(key); Asked(party, key); return null; }   // the native path this time (re-pathed once built: roads_ai_repath)
            // A few new pairs a campaign tick: after a load many parties re-path at once.
            int tick = Campaign.Current?.CurrentTickCount ?? 0;
            if (tick != _builtAt) { _builtAt = tick; _builtThisTick = 0; }
            if (++_builtThisTick > 4) { Count(ref _waiting); Request(key); Asked(party, key); return null; }   // the native path this time; the pair is built by MainTick
            leg = Build(net, a, b, key);
            if (leg == null) Count(ref _noRoute);
            return leg;
        }

        private const int MaxCorners = 125;   // a NavigationPath holds 128: the corners and the target

        /// <summary>Main thread only: works a pair out and publishes it (a pair without a route is published as null).</summary>
        private static RoadLeg Build(RoadNetwork net, int a, int b, long key)
        {
            List<int> route = net.Route(a, b);
            if (route == null || route.Count == 0) { Publish(key, null); return null; }
            var leg = new RoadLeg();
            foreach (int si in route) leg.Time += net.Segments[si].Length / RoadNetwork.SpeedFactor(net.Segments[si].Tier);
            List<Vec2> pts = net.RoutePoints(a, route);
            leg.Corners = RoadCorners(pts, out leg.Fault);
            if (leg.Corners == null && _detour)
            {
                // The road itself crosses ground the campaign lets no land party walk (a pass over Mountain faces, a village's
                // RuralArea): the party leaves the road there and takes native's own way round to where the road is walkable again.
                List<Vec2> round = null;
                float extra = 0f;
                string why = null;
                for (float tol = SimplifyMetres * 2f; tol < 4000f && round == null; tol *= 2f)
                {
                    round = WayRound(pts, tol, out extra, out why, out bool tooMany);
                    if (round == null && !tooMany) break;
                }
                if (round != null)
                {
                    leg.Corners = round;
                    leg.Time += extra;
                    leg.Fault = null;
                    _detoured++;
                }
                else leg.Fault = leg.Fault + "; " + why;
            }
            leg.Valid = leg.Corners != null;
            if (!leg.Valid && _faultLines++ < 80)
                Log.Info($"roads: no road leg from {net.Nodes[a].Kind} to {net.Nodes[b].Kind} ({pts.Count} road points): {leg.Fault}");
            if (leg.Corners == null) leg.Corners = new List<Vec2> { pts[0], pts[pts.Count - 1] };
            Publish(key, leg);
            return leg;
        }

        /// <summary>
        /// The road's corners for a campaign path: Douglas-Peucker at 12 m, coarser while there are more than <see cref="MaxCorners"/>;
        /// every straight leg between two corners walkable campaign ground. roads_ai_split (default 1): a leg that is not is cut at the
        /// road's point farthest from it, down to the road's own points, and a coarser cut is tried if that makes too many corners;
        /// null when the road itself leaves walkable ground. Before (roads_ai_split 0) one leg off walkable ground made the whole road
        /// invalid: a long trip's coarse cut crosses the bends' insides (run 20261108_134050, every staged trip to Baltakhand).
        /// </summary>
        private static List<Vec2> RoadCorners(List<Vec2> pts, out string fault)
        {
            fault = null;
            for (float tol = SimplifyMetres; tol < 4000f; tol *= 2f)
            {
                List<int> keep = SimplifyIndices(pts, tol);
                if (keep.Count > MaxCorners) continue;
                if (!_split)
                {
                    for (int i = 1; i < keep.Count; i++)
                    {
                        if (!Walkable(pts[keep[i - 1]], pts[keep[i]]))
                        {
                            Vec2 at = pts[keep[i]];
                            fault = $"a leg off walkable ground at ({at.x:F0},{at.y:F0}), cut at {tol:F0} m";
                            return null;
                        }
                    }
                    return keep.ConvertAll(i => pts[i]);
                }
                List<int> walk = SplitUnwalkable(pts, keep, out fault);
                if (walk == null) return null;   // the road itself: no cut helps
                if (walk.Count <= MaxCorners) return walk.ConvertAll(i => pts[i]);
                fault = $"{walk.Count} corners once split at {tol:F0} m";
            }
            fault = fault ?? "too many corners";
            return null;
        }

        /// <summary>A point a land party may stand on (a face of a terrain it may walk).</summary>
        private static bool Standable(Vec2 world)
        {
            var cv = new CampaignVec2(LivingWorld.SceneToMap(world), true);
            return cv.IsValid() && Campaign.Current.Models.PartyNavigationModel.IsTerrainTypeValidForNavigationType(
                Campaign.Current.MapSceneWrapper.GetFaceTerrainType(cv.Face), MobileParty.NavigationType.Default);
        }

        /// <summary>roads_ai_detour, main thread: the road's corners where the road itself leaves walkable campaign ground. Each run
        /// of road a party can walk keeps its corners (cut at tolerance, every leg walkable); between two runs go the points of
        /// native's own path from the last walkable road point to the next. extra: the time the ways round add over the road they
        /// replace. Null with why when a gap has no way round, or (tooMany) when the corners do not fit a campaign path.</summary>
        private static List<Vec2> WayRound(List<Vec2> pts, float tolerance, out float extra, out string fault, out bool tooMany)
        {
            extra = 0f;
            fault = null;
            tooMany = false;
            int n = pts.Count, i = 0, gaps = 0;
            while (i < n && !Standable(pts[i])) i++;
            if (i >= n) { fault = "no road point on walkable campaign ground"; return null; }
            var corners = new List<Vec2>();
            int[] excluded = Campaign.Current.Models.PartyNavigationModel.GetInvalidTerrainTypesForNavigationType(MobileParty.NavigationType.Default);
            while (i < n)
            {
                int e = i;
                while (e + 1 < n && Walkable(pts[e], pts[e + 1])) e++;
                List<Vec2> run = pts.GetRange(i, e - i + 1);
                List<int> walk = SplitUnwalkable(run, SimplifyIndices(run, tolerance), out string f);
                if (walk == null) { fault = "its way round: " + f; return null; }
                foreach (int k in walk) corners.Add(run[k]);
                if (corners.Count > MaxCorners) { fault = $"{corners.Count} corners with its ways round, cut at {tolerance:F0} m"; tooMany = true; return null; }
                if (e >= n - 1) break;
                int j = e + 1;
                while (j < n && !Standable(pts[j])) j++;
                if (j >= n) break;   // (the road ends off walkable ground: the party leaves it here; TryRoad checks that walk)
                if (++gaps > 32) { fault = "more than 32 stretches off walkable campaign ground"; return null; }   // (16 left 5 of 160 trips without a leg in run 20261115_235627)
                var gapStart = new CampaignVec2(LivingWorld.SceneToMap(pts[e]), true);
                var gapEnd = new CampaignVec2(LivingWorld.SceneToMap(pts[j]), true);
                var path = new NavigationPath();
                if (!gapStart.IsValid() || !gapEnd.IsValid() || gapStart.Face.FaceIslandIndex != gapEnd.Face.FaceIslandIndex ||
                    !Campaign.Current.MapSceneWrapper.GetPathBetweenAIFaces(gapStart.Face, gapEnd.Face, gapStart.ToVec2(), gapEnd.ToVec2(), 0.3f, path, excluded, 2f, 0, 0) || path.Size == 0)
                {
                    fault = $"no way round the road's stretch off walkable campaign ground near ({pts[j].x:F0},{pts[j].y:F0})";
                    return null;
                }
                float round = 0f, road = 0f;
                Vec2 prev = pts[e];
                for (int k = 0; k < path.Size; k++)
                {
                    Vec2 w = LivingWorld.MapToScene(path.PathPoints[k]);
                    round += (w - prev).Length;
                    prev = w;
                    if (k < path.Size - 1) corners.Add(w);   // (its last point is the next run's first)
                }
                for (int k = e; k < j; k++) road += (pts[k + 1] - pts[k]).Length;
                extra += round - road / 1.1f;
                i = j;
            }
            if (corners.Count < 2) { fault = "under two road points on walkable campaign ground"; return null; }
            if (corners.Count > MaxCorners) { fault = $"{corners.Count} corners with its ways round, cut at {tolerance:F0} m"; tooMany = true; return null; }
            return corners;
        }

        /// <summary>Tests, main thread: the built legs are forgotten (a switch that changes how they are worked out).</summary>
        public static void TestForgetLegs()
        {
            _legs.Clear();
            _legCount = 0;
        }

        /// <summary>Tests, main thread: the choice for a trip between two scene points, by the rule shipped in 0.1 (the road's time
        /// against the straight line at roads_ai_slack) and by march_route_going's (against the straight way on the going, at the
        /// kind's slack). The straight line stands in for native's path, which is never shorter: a floor for the road. Builds the leg.</summary>
        public static void TestChoice(Vec2 start, Vec2 end, bool caravan, out bool road, out bool valid, out bool shipped, out bool realistic, out string why)
        {
            road = valid = shipped = realistic = false;
            why = "";
            RoadNetwork net = RoadNetwork.Current;
            if (net == null) { why = "no road network"; return; }
            UseNetwork(net);
            RoadNetwork.Node a = net.NearestNode(start, NearRoad, HasRoad), b = net.NearestNode(end, NearRoad, HasRoad);
            if (a == null || b == null || a == b) { why = "no road node near an end"; return; }
            long key = ((long)a.Id << 32) | (uint)b.Id;
            if (!_legs.TryGetValue(key, out RoadLeg leg)) leg = Build(net, a.Id, b.Id, key);
            if (leg == null) { why = "no road between its nodes"; return; }
            road = true;
            if (!leg.Valid) { why = leg.Fault; return; }
            valid = true;
            float straight = (end - start).Length;
            float roadTime = (a.Pos - start).Length + (end - b.Pos).Length + leg.Time;
            shipped = roadTime <= straight * BattleSettings.RoadsAiSlack;
            float onGoing = CalradiaWorldEngine.Gameplay.Party.MarchCampaign.OffRoadTime(start, end, null);
            realistic = roadTime <= onGoing * CalradiaWorldEngine.Gameplay.Party.MarchGoing.RoadSlack(caravan);
            why = $"road x{roadTime / straight:F2} the straight line, x{roadTime / Math.Max(1f, onGoing):F2} its time on the going";
        }

        /// <summary>The kept points with every leg off walkable ground cut at the road point farthest from it (null: two neighbouring
        /// road points without a walk between them).</summary>
        private static List<int> SplitUnwalkable(List<Vec2> pts, List<int> keep, out string fault)
        {
            fault = null;
            var outIdx = new List<int>(keep.Count + 16) { keep[0] };
            var stack = new Stack<(int, int)>();
            for (int k = 1; k < keep.Count; k++)
            {
                stack.Push((keep[k - 1], keep[k]));
                while (stack.Count > 0)
                {
                    var (i0, i1) = stack.Pop();
                    if (Walkable(pts[i0], pts[i1])) { outIdx.Add(i1); continue; }
                    if (i1 - i0 < 2)
                    {
                        fault = $"the road itself leaves walkable campaign ground near ({pts[i1].x:F0},{pts[i1].y:F0})";
                        return null;
                    }
                    if (outIdx.Count > MaxCorners * 4) { fault = "too many corners once split"; return null; }
                    int mid = Farthest(pts, i0, i1);
                    stack.Push((mid, i1));   // (the second half after the first: the corners stay in order)
                    stack.Push((i0, mid));
                }
            }
            return outIdx;
        }

        /// <summary>The point between two others farthest from the line through them (the middle one if all lie on it).</summary>
        private static int Farthest(List<Vec2> pts, int i0, int i1)
        {
            Vec2 a = pts[i0], ab = pts[i1] - a;
            float l2 = ab.LengthSquared, best = -1f;
            int bi = (i0 + i1) / 2;
            for (int i = i0 + 1; i < i1; i++)
            {
                Vec2 ap = pts[i] - a;
                float t = l2 > 1e-6f ? MathF.Clamp((ap.x * ab.x + ap.y * ab.y) / l2, 0f, 1f) : 0f;
                float d = (pts[i] - (a + ab * t)).Length;
                if (d > best + 0.01f) { best = d; bi = i; }
            }
            return best > 0.5f ? bi : (i0 + i1) / 2;
        }

        private static void Publish(long key, RoadLeg leg)
        {
            if (_legCount > 50000) { _legs.Clear(); _legCount = 0; }
            _legs[key] = leg;
            _legCount++;
        }

        /// <summary>A straight leg sampled every 20 m on the campaign navmesh: a face of a terrain a land party may walk.</summary>
        private static bool Walkable(Vec2 from, Vec2 to)
        {
            var model = Campaign.Current.Models.PartyNavigationModel;
            var wrapper = Campaign.Current.MapSceneWrapper;
            float len = (to - from).Length;
            int steps = Math.Max(1, (int)(len / SampleMetres));
            int island = -1;   // native moves a party only within one navmesh island
            for (int k = 0; k <= steps; k++)
            {
                Vec2 w = from + (to - from) * (k / (float)steps);
                var cv = new CampaignVec2(LivingWorld.SceneToMap(w), true);
                if (!cv.IsValid() || !model.IsTerrainTypeValidForNavigationType(wrapper.GetFaceTerrainType(cv.Face), MobileParty.NavigationType.Default)) return false;
                if (island < 0) island = cv.Face.FaceIslandIndex; else if (cv.Face.FaceIslandIndex != island) return false;
            }
            return true;
        }

        /// <summary>Douglas-Peucker in world metres: the indices of the points kept, in order.</summary>
        private static List<int> SimplifyIndices(List<Vec2> pts, float tolerance)
        {
            var all = new List<int>(pts.Count);
            if (pts.Count <= 2) { for (int i = 0; i < pts.Count; i++) all.Add(i); return all; }
            var keep = new bool[pts.Count];
            keep[0] = keep[pts.Count - 1] = true;
            var stack = new Stack<(int, int)>();
            stack.Push((0, pts.Count - 1));
            while (stack.Count > 0)
            {
                var (i0, i1) = stack.Pop();
                Vec2 a = pts[i0], b = pts[i1];
                Vec2 ab = b - a;
                float l2 = ab.LengthSquared;
                float best = -1f;
                int bi = -1;
                for (int i = i0 + 1; i < i1; i++)
                {
                    Vec2 ap = pts[i] - a;
                    float t = l2 > 1e-6f ? MathF.Clamp((ap.x * ab.x + ap.y * ab.y) / l2, 0f, 1f) : 0f;
                    float d = (pts[i] - (a + ab * t)).Length;
                    if (d > best) { best = d; bi = i; }
                }
                if (best > tolerance && bi > 0)
                {
                    keep[bi] = true;
                    stack.Push((i0, bi));
                    stack.Push((bi, i1));
                }
            }
            for (int i = 0; i < pts.Count; i++) if (keep[i]) all.Add(i);
            return all;
        }

        /// <summary>Tests, main thread: whether a land trip of this party to a map point would take the road at this slack, measured
        /// against the straight line (native's path is never shorter, so a yes here is a yes in the postfix), and why not, as
        /// "reason: detail". Builds the pair's leg if it is not built yet.</summary>
        public static bool Explain(MobileParty party, Vec2 targetMap, float slack, out string why)
        {
            RoadNetwork net = RoadNetwork.Current;
            if (net == null || party == null) { why = "no road network: -"; return false; }
            UseNetwork(net);
            Vec2 start = LivingWorld.MapToScene(party.Position.ToVec2()), end = LivingWorld.MapToScene(targetMap);
            float straight = (end - start).Length;
            if (straight < MinTrip) { why = $"a short trip: {straight:F0} m"; return false; }
            RoadNetwork.Node a = net.NearestNode(start, NearRoad, HasRoad), b = net.NearestNode(end, NearRoad, HasRoad);
            if (a == null) { why = "no road node near the party: -"; return false; }
            if (b == null) { why = "no road node near the target: -"; return false; }
            if (a == b) { why = $"one road node at both ends: {a.Kind}"; return false; }
            long key = ((long)a.Id << 32) | (uint)b.Id;
            if (!_legs.TryGetValue(key, out RoadLeg leg)) leg = Build(net, a.Id, b.Id, key);
            if (leg == null) { why = $"no road between its nodes: {a.Kind} to {b.Kind}"; return false; }
            if (!leg.Valid) { why = $"the road leg off walkable ground: {leg.Fault}"; return false; }
            float roadTime = (a.Pos - start).Length + (end - b.Pos).Length + leg.Time;
            if (!Walkable(start, leg.Corners[0])) { why = $"the walk onto the road off walkable ground: {(a.Pos - start).Length:F0} m to {a.Kind}"; return false; }
            if (!Walkable(leg.Corners[leg.Corners.Count - 1], end)) { why = $"the walk off the road off walkable ground: {(end - b.Pos).Length:F0} m from {b.Kind}"; return false; }
            if (roadTime > straight * slack) { why = $"the road too long: x{roadTime / straight:F2} the straight line, over x{slack}"; return false; }
            why = $"the road: {leg.Corners.Count} corners, x{roadTime / straight:F2} the straight line, {straight / 1000f:F1} km";
            return true;
        }

        public static string Report() =>
            $"road routing: {Considered} considered, {Routed} on roads, {Longer} longer than native x{_slack}, {Invalid} invalid (native kept: {_badLeg} road legs, " +
            $"{_badOnto} onto the road, {_badOff} off it), {Waiting} waiting for a leg, {NoRoute} no road between, {Repaths} re-pathed once built " +
            $"(main thread {RepathMs:F1} ms in all over {_repathFrames} frames, worst frame {RepathWorstMs:F2} ms); legs built on the main thread {BuildMs:F1} ms over " +
            $"{_buildFrames} frames, worst frame {BuildWorstMs:F2} ms; repath {(_repath ? 1 : 0)}, split {(_split ? 1 : 0)}; {Ms:F0} ms in all" +
            (_move ? $"; roads_move: {Moved} written ({MovedShort} under 1.5 km, {MovedOut} out of the graph), {_tooMany} with too many points" : "") +
            (_warm ? $"; warm start: {WarmDone} of {WarmPairs} gate pairs gone through ({_warmBuilt} built, {_warmTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency:F0} ms; " +
                     $"{(_warmAtRelease >= 0 ? _warmAtRelease.ToString() : "-")} when the screen went), {Spliced} walked onto or off the road by native's path" : "");
    }
}
