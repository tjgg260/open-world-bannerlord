using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.Interiors
{
    /// <summary>
    /// "livingnew town_EN1 1 interiors [castle:&lt;id&gt;] [sweep:&lt;id&gt;,...|sweep:none] [shots]": unattended interior test.
    /// For town_EN1, then a castle (default: the nearest one), then the sweep towns (default: the 4 nearest towns with a
    /// tavern scene not seen yet), each in turn: put the player at its gate, wait for the settlement and its interiors
    /// to stream in, then for every door (tavern, lord's hall, dungeon): stand outside it, Enter, check the player is
    /// inside on the interior's navmesh (and stays on its floor), that the navmesh is walkable across (a path from the
    /// entry to the farthest spot), Exit, check the player is back outside the door. Records the worst frame in the 3 s
    /// after each entry and exit, private memory as interiors load and unload, and per-interior load times. Passes when
    /// every check holds and no entry frame takes 100 ms or more.
    /// <para>"interiors doorstills [doorstills:all]": the doorway stills instead (DoorwayLooks). The fewest settlements
    /// whose doors cover every interior scene without a still (all scenes with doorstills:all), nearest first among
    /// equals; at each, for each such door: stand outside, Enter, settle, PortalDoors.CaptureStill (the street door's
    /// view of the room), Exit. Writes DoorStills/doorstill_&lt;scene&gt;.png in the data module; passes when every
    /// capture wrote its still.</para>
    /// </summary>
    public class AutoTestInteriors : MissionBehavior
    {
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        /// <summary>How long a settlement's interiors, or one room at its door, may take to be ready before it counts as a
        /// failure (a finding) and the sweep moves on. Was 180 / 300 s: a castle whose rooms never loaded held the shared queue
        /// 20+ minutes (region one, 2026-11-07).</summary>
        private const float RoomWait = 60f;

        private readonly List<string> _results = new List<string>();
        private readonly Queue<(string What, Func<bool> Step)> _steps = new Queue<(string, Func<bool>)>();
        private float _t, _stepT;
        private readonly List<float> _framesAll = new List<float>(), _framesLoading = new List<float>();
        private bool _roomsLoading;

        private static string Frames(string label, List<float> ms)
        {
            if (ms.Count == 0) return $"{label}: no frames";
            var s = ms.OrderBy(x => x).ToList();
            float P(double q) => s[Math.Min(s.Count - 1, (int)(q * s.Count))];
            return $"{label}: {s.Count} frames, mean {s.Average():F1} ms, p50 {P(0.5):F1}, p95 {P(0.95):F1}, p99 {P(0.99):F1}, worst {s[s.Count - 1]:F0} ms; " +
                   $"over 33 ms {s.Count(x => x > 33f)}, over 50 ms {s.Count(x => x > 50f)}, over 100 ms {s.Count(x => x > 100f)}";
        }
        private bool _built, _done;
        private readonly System.Diagnostics.Stopwatch _frame = new System.Diagnostics.Stopwatch();
        private double _windowWorst, _windowFirst;   // worst frame in the 3 s window / in its first second
        private bool _entryWalking;
        private float _entryWalkUntil;
        private string _entryWalkWhat;
        private float _windowUntil = -1f;
        private int _inquiries, _viaDoor;
        private float _cleanupWait;
        private readonly List<string> _windowSlow = new List<string>();
        private int _fails, _entered, _closed;
        private double _worstEntry, _worstExit, _worstEntryFirst;
        private readonly List<string> _summary = new List<string>();

        private NativeSettlementLoader Settlements => Mission.GetMissionBehavior<NativeSettlementLoader>();

        /// <summary>The test's hero walks: native doors refuse riders, and a rider can't be got off his horse from a
        /// script (the player controller rewrites the dismount flag every frame). A new, never-saved campaign.</summary>
        public override void OnBehaviorInitialize()
        {
            foreach (TaleWorlds.Core.Equipment eq in new[] { Hero.MainHero?.BattleEquipment, Hero.MainHero?.CivilianEquipment })
            {
                if (eq == null) continue;
                eq[TaleWorlds.Core.EquipmentIndex.Horse] = TaleWorlds.Core.EquipmentElement.Invalid;
                eq[TaleWorlds.Core.EquipmentIndex.HorseHarness] = TaleWorlds.Core.EquipmentElement.Invalid;
            }
        }

        public override void OnMissionTick(float dt)
        {
            double ms = _frame.IsRunning ? _frame.Elapsed.TotalMilliseconds : 0;
            _frame.Restart();
            _t += dt;
            _stepT += dt;
            // The town's frames: over the whole test, and while the core rooms stream in (the player outside, in town).
            if (ms > 0 && !_done)
            {
                _framesAll.Add((float)ms);
                if (_roomsLoading) _framesLoading.Add((float)ms);
            }
            // "entrywalk" (box 3's entry spike; a diagnostic run): the main thread sampled from the Enter call through the
            // first second inside -- what the 100-190 ms frame after an entry does.
            if (_entryWalking && _t >= _entryWalkUntil)
            {
                _entryWalking = false;
                foreach (string line in Gameplay.Naval.SpawnProfiler.End($"the main thread in the 1 s from Enter ({_entryWalkWhat}; worst frame so far {_windowFirst:F0} ms)"))
                    Record("  " + line);
            }
            if (_t < _windowUntil)
            {
                _windowWorst = Math.Max(_windowWorst, ms);
                if (_t < _windowUntil - 2f) _windowFirst = Math.Max(_windowFirst, ms);
                if (ms > 50) _windowSlow.Add($"{ms:F0} ms at +{(_t - (_windowUntil - 3f)) * 1000:F0} ms");
            }
            if (_done) return;
            HangSampler.Beat("interiors test");
            // Campaign pop-ups (e.g. the War Sails intro) would cover the screenshots: answered as a click would
            // (Tests/PopupCloser, which every test run also does from the application tick).
            string closed = Tests.PopupCloser.CloseOne();
            if (closed != null && _inquiries++ < 3) Record("  closed campaign " + closed);
            // A talk someone else started (VC4: an alley's thug walks up at night) is ended: this test never talks, and
            // in Conversation mode every door refuses -- one thug left every later door shut (integration run 2026-10-19).
            if (Campaign.Current?.ConversationManager != null && Campaign.Current.ConversationManager.IsConversationInProgress && (_talkSeen += 0.02f) > 2f)
            {
                _talkSeen = 0f;
                Record($"  (a talk someone started: {Campaign.Current.ConversationManager.OneToOneConversationCharacter?.Name} -- ended)");
                try { Campaign.Current.ConversationManager.EndConversation(); }
                catch (Exception e) { Record($"  (ending it threw {e.GetType().Name}: {e.Message})"); }
            }
            Dismount();
            if (!_built)
            {
                if (_t < 15f || Mission.MainAgent == null || Campaign.Current == null || Interiors.Loader == null) return;
                Build();
                _built = true;
            }
            if (_t > (_stills ? 7000f : 3400f)) { Fail("test ran out of time"); Finish(); return; }
            if (_steps.Count == 0) { Finish(); return; }
            (string what, Func<bool> step) = _steps.Peek();
            bool ok;
            try { ok = step(); }
            catch (Exception e) { Fail($"{what}: {e.GetType().Name}: {e.Message}"); ok = true; }
            if (ok) { _steps.Dequeue(); _stepT = 0f; }
        }

        private void Build()
        {
            // Nobody picks a fight with the test party (a bandit attack mid-sweep put the player in an in-place battle).
            TaleWorlds.CampaignSystem.Party.MobileParty.MainParty.IgnoreByOtherPartiesTill(CampaignTime.Never);
            var locs = Interiors.Loader.AllLocations.Where(l => l.HasDoor).GroupBy(l => l.Settlement).ToDictionary(g => g.Key, g => g.ToList());
            string home = AutoTest.Arguments.Length > 0 ? AutoTest.Arguments[0] : "town_EN1";
            if (AutoTest.Arguments.Any(a => a.StartsWith("doorstills")))
            {
                BuildStills(locs, home);
                return;
            }
            var targets = new List<string> { home };
            Vec3 homeDoor = locs.TryGetValue(home, out var hl) ? hl[0].Door : Mission.MainAgent.Position;
            string castle = Arg("castle:") ?? locs.Keys.Where(k => k.StartsWith("castle_") && locs[k].Count >= 2)
                .OrderBy(k => (locs[k][0].Door - homeDoor).Length).FirstOrDefault();
            if (castle != null) targets.Add(castle);
            string sweep = Arg("sweep:");
            if (sweep == null)
            {
                // 4 more towns, nearest first, each bringing a tavern scene not seen yet (so cultures vary).
                var seen = new HashSet<string>(locs.TryGetValue(home, out var h) ? h.Select(l => InteriorCatalog.SceneAt(l, 3)) : new string[0]);
                foreach (string id in locs.Keys.Where(k => k.StartsWith("town_") && k != home).OrderBy(k => (locs[k][0].Door - homeDoor).Length))
                {
                    if (targets.Count >= 6) break;
                    InteriorLocation tav = locs[id].FirstOrDefault(l => l.Location == "tavern");
                    if (tav == null || !seen.Add(InteriorCatalog.SceneAt(tav, 3))) continue;
                    targets.Add(id);
                }
            }
            else if (sweep != "none") targets.AddRange(sweep.Split(',').Where(s => s.Length > 0));
            Record($"interiors test: {string.Join(", ", targets)} (start: private {NativeSettlementLoader.PrivateMb()} MB)");
            foreach (string s in targets)
            {
                if (!locs.TryGetValue(s, out var doors)) { Record($"  {s}: no interiors with doors"); continue; }
                Plan(s, doors.OrderBy(l => InteriorLoader.OrderOf(l.Location)).ToList());
            }
            PlanMemory();
            // Entering a settlement autosaves (in tests into cwe_test_auto* saves): delete them before quitting.
            IEnumerator<float> cleanup = null;
            _steps.Enqueue(("test autosaves deleted", () =>
            {
                cleanup ??= People.AutoTestPeople.DeleteTestSaves(Record).GetEnumerator();
                if (_stepT < _cleanupWait) return false;
                if (!cleanup.MoveNext()) return true;
                _cleanupWait = _stepT + cleanup.Current;
                return false;
            }));
        }

        // ---- doorway stills ---------------------------------------------------------------------------------------

        private bool _stills;
        private int _stillsWanted, _stillsWritten;

        private void BuildStills(Dictionary<string, List<InteriorLocation>> locs, string home)
        {
            _stills = true;
            bool all = AutoTest.Arguments.Contains("doorstills:all");
            // The doors the user walks through most (the inn, the hall, the dungeon) unless doors:<list>; at most
            // stills_max:<n> settlements (default 8) so a run stays short -- the rest keep the warm gradient.
            string[] kinds = (Arg("doors:") ?? "tavern,lordshall,prison").Split(',');
            int maxStops = int.TryParse(Arg("stills_max:"), out int mx) ? mx : 8;
            InteriorLoader loader = Interiors.Loader;
            // Each settlement's doors by the scene they load, without a still yet (unless all).
            var need = new Dictionary<string, Dictionary<string, InteriorLocation>>();
            foreach (var kv in locs)
            {
                var byScene = new Dictionary<string, InteriorLocation>();
                foreach (InteriorLocation l in kv.Value.Where(l => kinds.Contains(l.Location)).OrderBy(l => InteriorLoader.OrderOf(l.Location)))
                {
                    string scene = loader.SceneOf(l);
                    if (string.IsNullOrEmpty(scene) || byScene.ContainsKey(scene)) continue;
                    if (!all && DoorwayLooks.FindStill(scene) != null) continue;
                    byScene[scene] = l;
                }
                if (byScene.Count > 0) need[kv.Key] = byScene;
            }
            var left = new HashSet<string>(need.Values.SelectMany(d => d.Keys));
            Record($"doorway stills: {left.Count} interior scenes {(all ? "" : "without a still ")}across {need.Count} settlements; writing to {DoorwayLooks.WriteDir}");
            Vec3 at = locs.TryGetValue(home, out var hl) ? hl[0].Door : Mission.MainAgent.Position;
            var route = new List<(string Settlement, List<InteriorLocation> Doors)>();
            while (left.Count > 0 && route.Count < maxStops)
            {
                // Greedy cover: the settlement bringing the most scenes still wanted, the nearest among equals.
                string best = need.Keys.OrderByDescending(k => need[k].Keys.Count(left.Contains))
                    .ThenBy(k => (need[k].Values.First().Door - at).Length).First();
                var doors = need[best].Where(d => left.Contains(d.Key)).Select(d => d.Value).ToList();
                if (doors.Count == 0) break;
                foreach (InteriorLocation l in doors) left.Remove(loader.SceneOf(l));
                route.Add((best, doors));
                at = doors[0].Door;
                need.Remove(best);
            }
            _stillsWanted = route.Sum(r => r.Doors.Count);
            if (left.Count > 0) Record($"doorway stills: {left.Count} scenes left for a later run (stills_max:{maxStops})");
            Record($"doorway stills: route {string.Join(", ", route.Select(r => $"{r.Settlement} ({string.Join("/", r.Doors.Select(d => d.Location))})"))}");
            foreach (var r in route) PlanStills(r.Settlement, r.Doors);
            IEnumerator<float> cleanup = null;
            _steps.Enqueue(("test autosaves deleted", () =>
            {
                cleanup ??= People.AutoTestPeople.DeleteTestSaves(Record).GetEnumerator();
                if (_stepT < _cleanupWait) return false;
                if (!cleanup.MoveNext()) return true;
                _cleanupWait = _stepT + cleanup.Current;
                return false;
            }));
        }

        private void PlanStills(string s, List<InteriorLocation> doors)
        {
            float loadStart = 0f;
            _steps.Enqueue(($"{s}: travel", () =>
            {
                var st = TaleWorlds.CampaignSystem.Settlements.Settlement.Find(s);
                Vec2 gate = st != null ? LivingWorld.MapToScene(st.GatePosition.ToVec2()) : doors[0].Door.AsVec2;
                if ((Mission.MainAgent.Position.AsVec2 - doors[0].Door.AsVec2).Length > 600f)
                    Mission.MainAgent.TeleportToPosition(new Vec3(gate.x, gate.y, Mission.Scene.GetTerrainHeight(gate, true) + 0.3f));
                loadStart = _t;
                return true;
            }));
            _steps.Enqueue(($"{s}: settlement streams in", () =>
            {
                NativeSettlementLoader sl = Settlements;
                bool ok = sl == null || (sl.StreamComplete(s) || !sl.Streamed) && sl.NavLoaded(s);
                if (!ok && _stepT < 240f) return false;
                if (!ok) Fail($"{s}: not streamed in after 240 s");
                else Record($"{s}: settlement in after {_t - loadStart:F0} s");
                return true;
            }));
            foreach (InteriorLocation l in doors)
            {
                string tag = $"{s} {l.Location}";
                string scene = Interiors.Loader.SceneOf(l);
                bool done = false, asked = false;
                _steps.Enqueue(($"{tag}: to the door", () =>
                {
                    if (_stepT < 0.1f) { StandOutside(l); return false; }
                    Dismount();
                    if (_stepT < 2f) return false;
                    if (!Interiors.IsReady(s, l.Location) && _stepT < RoomWait) return false;
                    if (!Interiors.IsReady(s, l.Location)) { Fail($"{tag}: not ready after {RoomWait:F0} s at its door"); done = true; }
                    return true;
                }));
                _steps.Enqueue(($"{tag}: enter", () =>
                {
                    if (done) return true;
                    EnterResult r = Interiors.Enter(s, l.Location);
                    if (r != EnterResult.Entered && r != EnterResult.Loading) { Fail($"{tag}: Enter returned {r}"); done = true; }
                    return true;
                }));
                _steps.Enqueue(($"{tag}: still of {scene}", () =>
                {
                    if (done) return true;
                    if (!Interiors.IsInside && _stepT < 60f) return false;
                    if (_stepT < 3f) return false;   // the room's lighting and people settle
                    PortalDoors pd = PortalDoors.Current;
                    if (!asked)
                    {
                        asked = true;
                        if (pd == null || !pd.CaptureStill((ok, what) =>
                            {
                                done = true;
                                if (ok) { _stillsWritten++; Record($"{tag}: {what}"); }
                                else Fail($"{tag}: {what}");
                            }))
                        {
                            Fail($"{tag}: no capture ({(pd == null ? "no portal doors" : Interiors.IsInside ? "the door has no portal" : "not inside")})");
                            done = true;
                        }
                        return false;
                    }
                    if (!done && _stepT < 40f) return false;
                    if (!done) Fail($"{tag}: the capture did not finish in 40 s");
                    return true;
                }));
                _steps.Enqueue(($"{tag}: exit", () =>
                {
                    if (_stepT < 0.1f && Interiors.IsInside) Interiors.Exit();
                    return _stepT > 2f;
                }));
            }
        }

        private string Arg(string prefix) => AutoTest.Arguments.Where(a => a.StartsWith(prefix)).Select(a => a.Substring(prefix.Length)).FirstOrDefault();

        private void Plan(string s, List<InteriorLocation> doors)
        {
            long memBefore = 0;
            float loadStart = 0f;
            // The core rooms' readiness bar (RoomWait) runs from the test's start at this settlement, not from "settlement
            // in": a settlement that streams in sooner (stream_piece_merge) must not shorten the rooms' time.
            float testStart = 0f;
            _steps.Enqueue(($"{s}: travel", () =>
            {
                var st = TaleWorlds.CampaignSystem.Settlements.Settlement.Find(s);
                Vec2 gate = st != null ? LivingWorld.MapToScene(st.GatePosition.ToVec2()) : doors[0].Door.AsVec2;
                if ((Mission.MainAgent.Position.AsVec2 - doors[0].Door.AsVec2).Length > 600f)
                {
                    Mission.MainAgent.TeleportToPosition(new Vec3(gate.x, gate.y, Mission.Scene.GetTerrainHeight(gate, true) + 0.3f));
                    Record($"{s}: player put at its gate ({gate.x:F0},{gate.y:F0})");
                }
                loadStart = testStart = _t;
                _roomsLoading = true;
                return true;
            }));
            _steps.Enqueue(($"{s}: settlement streams in", () =>
            {
                NativeSettlementLoader sl = Settlements;
                bool ok = sl == null || (sl.StreamComplete(s) || !sl.Streamed) && sl.NavLoaded(s);
                if (!ok && _stepT < 240f) return false;
                if (!ok) Fail($"{s}: not streamed in after 240 s");
                else Record($"{s}: settlement in after {_t - loadStart:F0} s");
                // Stand at its first door so its interiors load.
                StandOutside(doors[0]);
                memBefore = NativeSettlementLoader.PrivateMb();
                loadStart = _t;
                return true;
            }));
            _steps.Enqueue(($"{s}: interiors stream in", () =>
            {
                Dismount();
                // The core three load with the settlement; arena, houses and port once the player is at their door.
                // (a room shut by interiors_closed -- not placed in its building -- never loads: not waited for; PlanDoor records it)
                var core = doors.Where(l => InteriorLoader.IsCore(l.Location) && !Interiors.IsClosedRoom(s, l.Location)).ToList();
                bool ready = core.All(l => Interiors.IsReady(s, l.Location));
                if (!ready && _t - testStart < RoomWait) return false;
                if (!ready) Fail($"{s}: interiors not ready {RoomWait:F0} s after the test began ({string.Join(", ", core.Select(l => $"{l.Location} {Interiors.IsReady(s, l.Location)}"))})");
                Record($"{s}: {core.Count} interiors ready {_t - testStart:F1} s after the test began, {_t - loadStart:F1} s after the settlement was in ({doors.Count - core.Count} more load at their doors); private {memBefore} -> {NativeSettlementLoader.PrivateMb()} MB " +
                       $"(+{NativeSettlementLoader.PrivateMb() - memBefore} MB with the settlement's other streaming)");
                _roomsLoading = false;
                return true;
            }));
            foreach (InteriorLocation l in doors)
            {
                // A house the player does not own is for sale (Properties: its door offers the purchase, not the way in).
                var props = Properties.PropertiesBehavior.Instance;
                if (l.Location.StartsWith("house_") && props != null && !props.Houses.Any(h => h.Town?.StringId == s && h.House == l.Location))
                {
                    Record($"{s} {l.Location}: for sale, not the player's -- its door offers the purchase (properties); not entered");
                    continue;
                }
                // "rooms:tavern,prison": only these doors (a lighting bisect needs the core rooms, not the arena or houses).
                string rooms = Arg("rooms:");
                if (rooms != null && !rooms.Split(',').Contains(l.Location)) continue;
                PlanDoor(s, l);
            }
        }

        /// <summary>
        /// "lightbisect:light_window,light_tiles,...": inside each room, after the room's own shot, each switch is set to 0 for
        /// this run (BattleSettings.Override, the file untouched), a shot "&lt;room&gt;_&lt;switch&gt;0" taken after 4 s, then
        /// put back and 4 s given before the next. Only switches read every frame show here; load-time ones need their own launch.
        /// </summary>
        // Indoors the atmosphere director returns before its 2 Hz poll and frame step, so the bisect drives the probe window's
        // own poll and frame step here (what the director does outdoors); a switch the window reads then takes effect in the room.
        private float _lightPollAt;
        private void PollLight()
        {
            Scene scene = Mission.Scene;
            if (scene == null) return;
            if (CalradiaWorldEngine.Gameplay.World.PrtWindow.Active) CalradiaWorldEngine.Gameplay.World.PrtWindow.Frame(scene);
            if (_t - _lightPollAt < 0.5f) return;
            _lightPollAt = _t;
            CalradiaWorldEngine.Gameplay.World.PrtWindow.Poll(scene);
        }

        private void PlanLightBisect(string s, string location)
        {
            string keys = Arg("lightbisect:");
            if (string.IsNullOrEmpty(keys)) return;
            string tag = $"{s} {location}";
            foreach (string item in keys.Split(',').Where(k => k.Length > 0))
            {
                // "key" sets 0; "key=value" sets that value.
                string key = item.Split('=')[0], value = item.Contains("=") ? item.Substring(item.IndexOf('=') + 1) : "0";
                string was = null;
                bool set = false, back = false;   // flags, not _stepT: a step's first call already counts its frame (often > 50 ms)
                _steps.Enqueue(($"{tag}: {key}={value}", () =>
                {
                    if (Interiors.Current == null) { Fail($"{tag}: left the room before the {key} bisect"); return true; }
                    if (!set)
                    {
                        set = true;
                        _stepT = 0f;
                        was = BattleSettings.Raw(key);
                        BattleSettings.Override(key, value);
                        Vec3 p = Mission.MainAgent.Position;
                        Record($"{tag}: lightbisect {key}={value} (was {was ?? "default"}); player at ({p.x:F0},{p.y:F0},{p.z:F1}), ground below {Mission.Scene.GetTerrainHeight(p.AsVec2, true):F1}, " +
                               $"prt window active {CalradiaWorldEngine.Gameplay.World.PrtWindow.Active}, indoor grid {CalradiaWorldEngine.Gameplay.World.PrtWindow.IndoorOn}");
                        return false;
                    }
                    PollLight();
                    if (_stepT < 4f) return false;
                    Shot($"{s}_{location}_{key}{value}");
                    return true;
                }));
                _steps.Enqueue(($"{tag}: {key} back", () =>
                {
                    if (!back) { back = true; _stepT = 0f; BattleSettings.Override(key, was); return false; }
                    PollLight();
                    return _stepT >= 4f;
                }));
            }
        }

        private void PlanDoor(string s, InteriorLocation l)
        {
            string tag = $"{s} {l.Location}";
            if (Interiors.IsClosedRoom(s, l.Location))
            {
                // (interiors_closed with interiors_in_buildings: a room not placed in its own building stays shut -- Talivel Castle's
                // hall and prison, region one 2026-11-07, waited 180 + 300 s for a room that never loads. A finding, not a wait.)
                _steps.Enqueue(($"{tag}: closed", () =>
                {
                    Record($"{tag}: CLOSED (interiors_closed: not placed in its building -- no room behind the door; to open it, place it in interiors_in_buildings)");
                    _closed++;
                    return true;
                }));
                return;
            }
            float enterAt = 0f;
            Vec3 outside = Vec3.Zero;
            double enterMs = 0, enterWorst = 0, enterFirst = 0;
            bool insideOk = false;
            Agent walker = null;
            Vec3 walkFrom = Vec3.Zero, walkTo = Vec3.Zero;
            long memDoor = 0;
            // (a ring arena -- the town's own grandstands, arena_in_ring: there is no room to be inside or door out of; the door's
            // use puts the player on the ring's floor. The sweep checks that and shoots it; the tournament test proves the rest.
            // Region one 2026-11-07: Sargot's arena failed "not inside" and every exit check after it.)
            bool ring = BattleSettings.ArenaInRing && InBuildings.RingOf(s, l.Location) != null;
            _steps.Enqueue(($"{tag}: to the door", () =>
            {
                if (_stepT < 0.1f) { StandOutside(l); memDoor = NativeSettlementLoader.PrivateMb(); return false; }
                Dismount();
                if (_stepT < 2f) return false;
                // Arena, houses and port start loading now (the player is at their door).
                if (!Interiors.IsReady(s, l.Location) && _stepT < RoomWait) return false;
                if (!Interiors.IsReady(s, l.Location)) Fail($"{tag}: not ready after {RoomWait:F0} s at its door");
                else if (_stepT > 3f) Record($"{tag}: loaded at its door in {_stepT - 2f:F0} s; private {memDoor} -> {NativeSettlementLoader.PrivateMb()} MB");
                outside = Mission.MainAgent.Position;
                if (_shots.Count == 0) Shot("outside_before");
                return true;
            }));
            _steps.Enqueue(($"{tag}: enter", () =>
            {
                long mem = NativeSettlementLoader.PrivateMb();
                if (AutoTest.Arguments.Contains("entrywalk") && !_entryWalking)
                {
                    _entryWalking = true;
                    _entryWalkUntil = _t + 1f;
                    _entryWalkWhat = tag;
                    Gameplay.Naval.SpawnProfiler.Begin();
                }
                var w = System.Diagnostics.Stopwatch.StartNew();
                EnterResult r;
                // Through the door itself when the interaction framework is up: its PassageUsePoint, the "Enter" prompt
                // and the door handler -- what the use key does on a focused door.
                var hub = Interaction.InteractionHub.Instance;
                UsableMissionObject door = hub != null ? UsePointNear(l.Door) : null;
                if (door != null)
                {
                    string prompt = hub.Prompt(door);
                    bool done = hub.TryInteract(door);
                    enterMs = w.Elapsed.TotalMilliseconds;
                    r = Interiors.IsInside ? EnterResult.Entered : done ? EnterResult.Loading : EnterResult.Unavailable;
                    _viaDoor++;
                    Record($"{tag}: door use point {(door.GameEntity.GlobalPosition - l.Door).Length:F1} m from the passage, prompt \"{prompt}\", interaction {(done ? "done" : "REFUSED")}");
                    if (prompt == null || !done) Fail($"{tag}: the door offered no Enter");
                }
                else
                {
                    if (hub != null) Fail($"{tag}: no PassageUsePoint found at the door");
                    r = Interiors.Enter(s, l.Location);
                    enterMs = w.Elapsed.TotalMilliseconds;
                }
                if (r == EnterResult.Loading)
                {
                    Record($"{tag}: entering while it still loads");
                }
                else if (r != EnterResult.Entered) { Fail($"{tag}: Enter returned {r}"); return true; }
                OpenWindow();
                enterAt = _t;
                return true;
            }));
            _steps.Enqueue(($"{tag}: inside", () =>
            {
                if (ring)
                {
                    InteriorInfo ra = Interiors.RingArena(s);
                    if (ra == null && _stepT < 20f) return false;
                    Vec3 at = Mission.MainAgent.Position;
                    if (ra == null) Fail($"{tag}: not on the ring arena's floor after {_stepT:F0} s (the player at ({at.x:F0},{at.y:F0},{at.z:F1}))");
                    else
                    {
                        _entered++;
                        Record($"{tag}: ON THE RING ARENA's floor ({ra.Scene}) after {_stepT:F1} s at ({at.x:F0},{at.y:F0},{at.z:F1}), {(at - ra.Entry).Length:F1} m from its entry; " +
                               $"{ra.Spots.Count} spots, {ra.SpotsNamed("sp_arena").Count()} sp_arena");
                        Shot($"{s}_{l.Location}_ring");
                    }
                    return true;
                }
                if (!Interiors.IsInside && _stepT < 60f) return false;
                if (_t < enterAt + 3.2f) return false;
                enterWorst = _windowWorst;
                enterFirst = _windowFirst;
                _worstEntryFirst = Math.Max(_worstEntryFirst, enterFirst);
                string slowAfterEntry = _windowSlow.Count > 0 ? $" (frames over 50 ms: {string.Join(", ", _windowSlow)})" : "";
                _worstEntry = Math.Max(_worstEntry, enterWorst);
                InteriorInfo i = Interiors.Current;
                if (i == null) { Fail($"{tag}: not inside"); return true; }
                _entered++;
                Agent me = Mission.MainAgent;
                Vec3 p = me.Position;
                var face = PathFaceRecord.NullFaceRecord;
                Mission.Scene.GetNavMeshFaceIndex(ref face, p + new Vec3(0f, 0f, 0.3f), true);
                // (look 1 of the in-building pilot, 2026-11-04: every room "on its navmesh False", the arena's pocket too, while its AI
                // walker walked: the face is there but the lookup that skips disabled faces misses it. Asked again without that.)
                bool faceEnabled = face.IsValid();
                if (!faceEnabled) Mission.Scene.GetNavMeshFaceIndex(ref face, p + new Vec3(0f, 0f, 0.3f), false);
                if (!faceEnabled && face.IsValid()) Record($"{tag}: the player's navmesh face is found only counting disabled faces");
                // (region one 2026-11-07, every in-building room: both lookups at the position missed while the path across the room
                // was found and its walker walked. The face the player's agent stands on is the one that counts.)
                int agentFace = -1;
                try { agentFace = me.GetCurrentNavigationFaceId(); } catch (Exception) { }
                if (!face.IsValid() && agentFace >= 0) Record($"{tag}: the player's agent stands on navmesh face {agentFace} (the position lookup missed it)");
                float fromEntry = (p - i.Entry).Length;
                // Walkable across: a path from the entry to the farthest spot that has navmesh.
                var a = new WorldPosition(Mission.Scene, i.Entry + new Vec3(0f, 0f, 0.3f));
                float farthest = 0f, path = -1f;
                Vec3 farAt = Vec3.Invalid;
                string far = "";
                foreach (InteriorSpot sp in i.Spots.OrderByDescending(x => (x.Frame.origin - i.Entry).Length))
                {
                    var b = new WorldPosition(Mission.Scene, sp.Frame.origin + new Vec3(0f, 0f, 0.3f));
                    if (!Mission.Scene.GetPathDistanceBetweenPositions(ref a, ref b, 0.3f, out float dist) || dist <= 0f) continue;
                    if (dist > path) { path = dist; farthest = (sp.Frame.origin - i.Entry).Length; far = sp.Name; farAt = sp.Frame.origin; }
                    if (path > 0f) break;
                }
                insideOk = (face.IsValid() || agentFace >= 0) && fromEntry < 3f && path > 0f;
                InteriorLoader.Pocket pk = Interiors.Loader.Inside;
                Record($"{tag}: lighting {(InteriorLighting.Active ? $"switched to the interior's in {InteriorLighting.LastApplyMs:F2} ms (part of Enter)" : "kept (outdoor scene)")}, {pk?.Lights ?? 0} lights in the interior; " +
                       $"scene indoor {Mission.Scene.IsAtmosphereIndoor}, time of day {Mission.Scene.TimeOfDay:F1}");
                if (pk != null && pk.Scene.IsIndoor && !InteriorLighting.Active && !NativeSettlementLoader.StreamOption("interiorlight=off")) Fail($"{tag}: the interior's lighting is not on");
                Record($"{tag}: INSIDE {i.Scene} -- Enter {enterMs:F1} ms, worst frame in the 1 s after {enterFirst:F0} ms, in the 3 s after {enterWorst:F0} ms{slowAfterEntry}; player {fromEntry:F1} m from the entry, " +
                       $"on its navmesh {face.IsValid()} (face id {i.NavFaceId}), z {p.z - i.Entry.z:+0.0;-0.0} m vs entry; path entry -> {far} {path:F1} m ({farthest:F0} m straight); " +
                       $"{i.Entities.Count} pieces, {i.Spots.Count} spots ({i.SpotsNamed("sp_player").Count()} sp_player); private {NativeSettlementLoader.PrivateMb()} MB");
                if (!insideOk) Fail($"{tag}: inside check failed");
                Record($"{tag}: the room's people: {Sunk(p, 40f)}");
                // An AI townsman walks from the entry towards the farthest spot: the pocket's navmesh carries AI.
                InteriorSpot target = i.Spots.Where(x => x.Name == far).Select(x => x).FirstOrDefault();
                if (path > 0f) (walker, walkFrom, walkTo) = SpawnWalker(i.Entry, target.Frame.origin);
                // (the room, not the wall by its entry: the player turned toward its farthest walkable spot first -- the lord's hall
                // shot showed the keep interior's inner door, 11-04 and 11-07)
                if (farAt.IsValid && AutoTest.Arguments.Contains("shots"))
                {
                    Vec2 look = (farAt - me.Position).AsVec2;
                    if (look.Length > 0.5f) me.LookDirection = new Vec3(look.Normalized(), 0f);
                }
                Shot($"{s}_{l.Location}");
                return true;
            }));
            _steps.Enqueue(($"{tag}: still on the floor", () =>
            {
                if (ring) return true;
                if (_stepT < 8f) return false;
                InteriorInfo i = Interiors.Current;
                if (i == null) { Fail($"{tag}: left the interior by itself"); return true; }
                float dz = Mission.MainAgent.Position.z - i.Entry.z;
                if (Math.Abs(dz) > 3f) Fail($"{tag}: player fell / rose {dz:F1} m in 8 s");
                if (walker != null)
                {
                    Vec3 w = walker.Position;
                    float moved = (w - walkFrom).Length, left = (w - walkTo).Length, start = (walkTo - walkFrom).Length;
                    Record($"{tag}: AI walker moved {moved:F1} m in 8 s, {left:F1} of {start:F1} m left to its target, z {w.z - i.Entry.z:+0.0;-0.0} m vs entry");
                    if (moved < 2f && start > 3f) Fail($"{tag}: the AI walker did not walk");
                    walker.FadeOut(true, false);
                    walker = null;
                }
                return true;
            }));
            PlanLightBisect(s, l.Location);
            _steps.Enqueue(($"{tag}: exit", () =>
            {
                if (ring) return true;
                var hub = Interaction.InteractionHub.Instance;
                InteriorInfo inside = Interiors.Current;
                UsableMissionObject exit = hub != null && inside != null ? UsePointNear(inside.ExitDoor) : null;
                if (exit != null)
                {
                    string prompt = hub.Prompt(exit);
                    bool done = hub.TryInteract(exit);
                    Record($"{tag}: exit door prompt \"{prompt}\", interaction {(done ? "done" : "REFUSED")}");
                    if (!done) { Fail($"{tag}: the exit door offered no Leave"); Interiors.Exit(); }
                }
                else
                {
                    if (hub != null) Fail($"{tag}: no PassageUsePoint found at the interior's exit");
                    if (!Interiors.Exit()) { Fail($"{tag}: Exit returned false"); return true; }
                }
                OpenWindow();
                return true;
            }));
            _steps.Enqueue(($"{tag}: outside", () =>
            {
                if (ring) { StandOutside(l); return true; }   // (walked out of the ring: the player back at the door for the next one)
                if (_stepT < 3.2f) return false;
                _worstExit = Math.Max(_worstExit, _windowWorst);
                Vec3 p = Mission.MainAgent.Position;
                var face = PathFaceRecord.NullFaceRecord;
                Mission.Scene.GetNavMeshFaceIndex(ref face, p + new Vec3(0f, 0f, 0.3f), true);
                float fromDoor = (p.AsVec2 - l.Door.AsVec2).Length;
                bool ok = !Interiors.IsInside && fromDoor < 6.8f && Math.Abs(p.z - l.Door.z) < 4f && face.IsValid();
                if (InteriorLighting.Active) Fail($"{tag}: the interior's lighting stayed on outside");
                if (!_shots.Contains("outside_after")) Shot("outside_after");
                Record($"{tag}: OUTSIDE {fromDoor:F1} m from the door (dz {p.z - l.Door.z:+0.0;-0.0}), on navmesh {face.IsValid()}, Exit {Interiors.Loader.LastExitMs:F1} ms (lighting restore {InteriorLighting.LastRestoreMs:F2} ms), " +
                       $"worst frame in the 3 s after {_windowWorst:F0} ms{(_windowSlow.Count > 0 ? $" (frames over 50 ms: {string.Join(", ", _windowSlow)})" : "")}");
                if (!ok) Fail($"{tag}: not back outside the door");
                Record($"{tag}: at the door outside (its guards): {Sunk(l.Door, 6f)}");
                _summary.Add($"{tag}: enter {enterMs:F1} ms / worst frame {enterFirst:F0} ms in the 1 s after ({enterWorst:F0} ms in 3 s), inside {(insideOk ? "ok" : "FAIL")}, exit worst frame {_windowWorst:F0} ms");
                return true;
            }));
        }

        /// <summary>The usable point (a passage's PassageUsePoint, tagged "Pilot") nearest to a door, within 3 m.</summary>
        private UsableMissionObject UsePointNear(Vec3 at)
        {
            UsableMissionObject best = null;
            float bd = 3f;
            foreach (GameEntity e in Mission.Scene.FindEntitiesWithTag("Pilot"))
            {
                float d = (e.GlobalPosition - at).Length;
                if (d >= bd) continue;
                UsableMissionObject u = e.GetFirstScriptOfType<UsableMissionObject>();
                if (u == null) continue;
                bd = d;
                best = u;
            }
            return best;
        }

        private void OpenWindow()
        {
            _windowWorst = 0;
            _windowFirst = 0;
            _windowUntil = _t + 3f;
            _windowSlow.Clear();
        }

        private void StandOutside(InteriorLocation l)
        {
            Vec2 outward = -l.DoorForward.AsVec2.Normalized();
            Vec2 xy = l.Door.AsVec2 + outward * 2f;
            var wp = new WorldPosition(Mission.Scene, new Vec3(xy.x, xy.y, l.Door.z + 0.5f));
            Mission.MainAgent.TeleportToPosition(new Vec3(xy.x, xy.y, wp.GetGroundZ() + 0.05f));
        }

        /// <summary>A townsman of the player's culture at from, sent walking to to.</summary>
        private (Agent, Vec3, Vec3) SpawnWalker(Vec3 from, Vec3 to)
        {
            try
            {
                BasicCharacterObject c = (BasicCharacterObject)Hero.MainHero?.Culture?.Townsman ?? Mission.MainAgent.Character;
                Vec3 pos = from + new Vec3(0.6f, 0.6f, 0.1f);
                Vec2 dir = (to - from).AsVec2.Normalized();
                var data = new AgentBuildData(c).Team(Mission.PlayerTeam).TroopOrigin(new SideOrigin(c)).InitialPosition(in pos)
                    .InitialDirection(in dir).Controller(AgentControllerType.AI).NoHorses(true).CivilianEquipment(true);
                Agent a = Mission.SpawnAgent(data);
                var wp = new WorldPosition(Mission.Scene, to + new Vec3(0f, 0f, 0.3f));
                a.SetScriptedPosition(ref wp, false);
                return (a, a.Position, to);
            }
            catch (Exception e)
            {
                Record($"  walker spawn failed: {e.GetType().Name}: {e.Message}");
                return (null, from, to);
            }
        }

        private float _dismountTried;
        private float _talkSeen;
        private Agent _horseGone;
        private bool _poseReset;

        /// <summary>Interiors refuse riders (as native doors do): the player gets off the way Agent.Mount toggles it
        /// (the Dismount control flag) -- for a while under AI control, since the player controller rewrites the flags
        /// from input every frame -- and only failing that loses the horse.</summary>
        private void Dismount()
        {
            Agent me = Mission.MainAgent;
            if (me == null) return;
            if (!me.HasMount)
            {
                if (_poseReset)
                {
                    // The rider stays in the saddle pose when his horse vanishes under him.
                    _poseReset = false;
                    me.SetActionChannel(0, ActionIndexCache.act_none, ignorePriority: true);
                    me.SetActionChannel(1, ActionIndexCache.act_none, ignorePriority: true);
                }
                if (me.Controller == AgentControllerType.AI && _dismountTried > 0f) me.Controller = AgentControllerType.Player;
                return;
            }
            if (_horseGone == me.MountAgent) return;
            // The real dismount: the Mount toggle inside the controller's frame (MountTrace), asked again every second
            // until it takes. Never a faded horse: the player would stay "mounted" on a deleted one and the next
            // conversation or door use crashes reading its action (2026-10-19).
            _dismountTried += 0.02f;
            if (!CalradiaWorldEngine.Gameplay.Tests.MountTrace.Pending && (_dismountTried < 0.05f || _dismountTried % 1f < 0.02f)) CalradiaWorldEngine.Gameplay.Tests.MountTrace.RequestDismount();
            if (_dismountTried > 10f)
            {
                _horseGone = me.MountAgent;
                _dismountTried = 0f;
                Record("  the player is mounted and the dismount toggle did not take in 10 s -- left mounted");
            }
        }

        /// <summary>At the last settlement, standing outside a door: private memory with its interiors loaded and
        /// removed, three times over (a full GC and 10 s of settling before each sample; the world keeps streaming
        /// around the player, so single samples swing by ~100 MB).</summary>
        private void PlanMemory()
        {
            string s = null;
            var loaded = new List<long>();
            var removed = new List<long>();
            for (int cycle = 0; cycle < 3; cycle++)
            {
                _steps.Enqueue(("memory: loaded", () =>
                {
                    s ??= Interiors.LoadedSettlement;
                    bool ready = s != null && Interiors.Loader.WantedReady(s);
                    if (!ready && _stepT < 120f) return false;
                    if (!ready) { Fail($"memory: {s} interiors did not load again"); return true; }
                    if (_stepT < 10f) return false;
                    loaded.Add(SettledMb());
                    if (loaded.Count == 1) Record($"memory ({s}): loaded {string.Join(", ", Interiors.Loader.Wanted(s))}");
                    Interiors.Loader.HoldUnloaded = true;
                    Interiors.Loader.ForceUnload();
                    return true;
                }));
                _steps.Enqueue(("memory: removed", () =>
                {
                    if (Interiors.Loader.Removing || _stepT < 10f) return false;
                    removed.Add(SettledMb());
                    Interiors.Loader.HoldUnloaded = false;
                    return true;
                }));
            }
            _steps.Enqueue(("memory: report", () =>
            {
                var d = loaded.Zip(removed, (a, b) => a - b).OrderBy(x => x).ToList();
                Record($"memory ({s}): loaded {string.Join(" / ", loaded)} MB, removed {string.Join(" / ", removed)} MB -> its interiors take " +
                       $"{string.Join(", ", d)} MB (median {(d.Count > 0 ? d[d.Count / 2] : 0)} MB)");
                return true;
            }));
        }

        private static long SettledMb()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Utilities.FlushManagedObjectsMemory();
            return NativeSettlementLoader.PrivateMb();
        }

        private void Fail(string why)
        {
            _fails++;
            Record("  FAIL: " + why);
        }

        private void Finish()
        {
            _done = true;
            InteriorLoader loader = Interiors.Loader;
            Record("---- summary");
            foreach (string s in _summary) Record("  " + s);
            Record($"interiors entered {_entered} ({_viaDoor} through the door's Enter interaction), closed by design {_closed}, failures {_fails}, worst frame in the 1 s after an entry {_worstEntryFirst:F0} ms (in the 3 s after: {_worstEntry:F0} ms), after an exit {_worstExit:F0} ms, " +
                   $"pieces loaded {loader?.PiecesLoaded}, worst piece {loader?.WorstPieceMs:F0} ms; private {NativeSettlementLoader.PrivateMb()} MB");
            Record(Frames("town frames while the core rooms streamed in", _framesLoading));
            Record(Frames("town frames over the whole test", _framesAll));
            // Entering costs its own frame and the first frames that draw the interior (~100 ms at most); frames later
            // in the window are the world's own hitches (seen standing outside too), reported above but not judged.
            if (_stills) Record($"doorway stills: {_stillsWritten} of {_stillsWanted} written; " + (_fails == 0 && _stillsWritten == _stillsWanted ? "DOORSTILLS PASS" : "DOORSTILLS FAIL"));
            else Record(_fails == 0 && _entered > 0 && _worstEntryFirst < 100.0 ? "INTERIORS PASS" : "INTERIORS FAIL");
            Record("AUTOTEST DONE");
            Patches.GameplayPatches.AllowEndOpenWorld = true;   // leaving the game ends the world
            Utilities.QuitGame();
        }

        private readonly HashSet<string> _shots = new HashSet<string>();

        /// <summary>People within r of a point who stand more than 0.2 m under the floor below them (the coordinator, look 1: a door
        /// guard's lower legs sunk in the floor). The floor: the first surface a ray meets going down from 2 m over each one's feet
        /// that is no furniture (look 2 counted people at tables and on chairs, the probe hitting the tabletop or the seat), its
        /// entity named in the list; the prefab or entity name, or its parent's, tested.</summary>
        private static readonly System.Text.RegularExpressions.Regex Furniture = new System.Text.RegularExpressions.Regex(
            "(chair|table|bench|stool|seat|bed|shelf|barrel|crate|sack|basket|cart|throne|carpet|rug|mat_)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        private static string Sunk(Vec3 at, float r)
        {
            var bad = new List<string>();
            int n = 0;
            Scene scene = Mission.Current.Scene;
            foreach (Agent a in Mission.Current.Agents)
            {
                if (a == null || !a.IsActive() || !a.IsHuman || a == Mission.Current.MainAgent || (a.Position - at).Length > r) continue;
                n++;
                Vec3 from = a.Position + new Vec3(0f, 0f, 2f);
                float floor = float.NaN;
                string what = "terrain";
                for (int k = 0; k < 4; k++)
                {
                    if (!scene.RayCastForClosestEntityOrTerrain(from, a.Position - new Vec3(0f, 0f, 4f), out float d, out WeakGameEntity hit, 0.01f, BodyFlags.None)) break;
                    string nm = hit.IsValid ? (hit.Name ?? "") + " " + (hit.Parent.IsValid ? hit.Parent.Name ?? "" : "") : "";
                    if (hit.IsValid && Furniture.IsMatch(nm)) { from = new Vec3(from.x, from.y, from.z - d - 0.05f); continue; }
                    floor = from.z - d;
                    what = hit.IsValid ? hit.Name : "terrain";
                    break;
                }
                if (!float.IsNaN(floor) && a.Position.z < floor - 0.2f) bad.Add($"{a.Name} {a.Position.z - floor:+0.00;-0.00} m under {what}");
            }
            return $"{n} people within {r:F0} m, {bad.Count} under the floor" + (bad.Count > 0 ? ": " + string.Join(", ", bad.Take(6)) : "");
        }

        private void Shot(string tag)
        {
            if (!AutoTest.Arguments.Contains("shots") || !_shots.Add(tag)) return;
            try
            {
                string dir = Path.Combine(ModulePaths.Own, "screens");
                Directory.CreateDirectory(dir);
                Utilities.TakeScreenshotAsPng(Path.Combine(dir, "interior_" + tag + ".png"));
            }
            catch (Exception)
            {
            }
        }

        private void Record(string line)
        {
            _results.Add(line);
            Log.Info("autotest: " + line);
            try
            {
                File.WriteAllLines(Path.Combine(ModulePaths.Own, "autotest_result.txt"), _results);
            }
            catch (IOException)
            {
            }
        }
    }
}
