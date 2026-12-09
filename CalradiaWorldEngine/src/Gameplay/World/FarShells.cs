using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// Far shells (PLAN_LOOKS_FIDELITY_KCD2 section 2, "add two things": the skyline). A town or castle seen from a few
    /// kilometres is today the campaign map's own model of it scaled 28x (cwe_far_&lt;id&gt;, far_models.py): blocky,
    /// wrong in proportion and placement. Its far shell is the settlement's OWN largest pieces -- walls, towers, the keep,
    /// gatehouses, big houses, cliffs -- cut by the builder from its stream pieces (stream_settlements.py: chunks written to
    /// SceneObj/&lt;world&gt;__&lt;id&gt;__far&lt;k&gt;, listed in native_far_shells_&lt;world&gt;.tsv: id, scene, group, x, y,
    /// entities), loaded here within far_shell_radius_m, without physics bodies or script callbacks
    /// (NativeSettlementLoader.ReadShellChunk), so the engine's own LOD chain draws them at their lowest LODs.
    ///
    /// The shell becomes the settlement's stand-in (NativeSettlementLoader.SwapStandIn): everything the loader does with its
    /// stand-in -- shown while the settlement's pieces are not all in, faded out when they are, back as they unload --
    /// then happens to the shell, and the map model hides. Chunks load from the settlements' frame slice only when it has
    /// far_shell_chunk_ms left after the pieces (FrameGovernor), nearest settlement first, hidden until the whole shell is
    /// in; beyond the radius plus the hysteresis the map model comes back and the shell goes. Without the builder's
    /// manifest nothing happens.
    /// </summary>
    public class FarShells : MissionBehavior
    {
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        private sealed class Chunk
        {
            public string Scene, Group;
            public int Xml;   // the builder's xml entity count (prefabs expand a few times when loaded)
            public GameEntity Copy;
        }

        private sealed class Shell
        {
            public string Id;
            public Vec2 Centre;
            public readonly List<Chunk> Chunks = new List<Chunk>();
            public GameEntity Holder;
            public bool Swapped;
            public int Next => Chunks.FindIndex(c => c.Copy == null);
            public int Xml => Chunks.Sum(c => c.Xml);
            public bool Started => Holder != null || Chunks.Any(c => c.Copy != null);
            /// <summary>stream_read_ahead: its chunk files read on a worker; no chunk is read on the main thread before this completes.</summary>
            public System.Threading.Tasks.Task ReadAhead;
            /// <summary>Wall-clock seconds (Stopwatch) when its first chunk of this load was read; -1 before.</summary>
            public double FirstAt = -1;
        }

        private readonly Dictionary<string, Shell> _shells = new Dictionary<string, Shell>(StringComparer.Ordinal);
        private bool _off;
        private float _timer, _logIn = 30f;
        private Shell _loading;
        /// <summary>far_shells_drop_slice: one dropped shell's way out of the scene (for its log line).</summary>
        private sealed class Going { public string Id; public int Left, Copies, Frames; public double Ms, Worst, At; }
        /// <summary>far_shells_drop_slice: what dropped shells still have in the scene, hidden: each shell's chunk copies,
        /// then its holder. Removed a few a frame; no chunk is read while this is not empty.</summary>
        private readonly Queue<(GameEntity Entity, bool Holder, Going Of)> _going = new Queue<(GameEntity, bool, Going)>();
        private double _goMs;
        private int _goFrames;
        public static int ChunksRead, ShellsIn, ShellsOut;
        public static double ReadMs;

        public override void AfterStart()
        {
            try { Load(); }
            catch (Exception e) { _off = true; Log.Info($"far shells: load failed: {e.GetType().Name}: {e.Message}"); }
        }

        private void Load()
        {
            if (!BattleSettings.FarShells) { _off = true; return; }
            string file = Path.Combine(WorldData.Root, $"native_far_shells_{Mission.SceneName}.tsv");
            if (!File.Exists(file)) { _off = true; return; }
            var inv = CultureInfo.InvariantCulture;
            var sums = new Dictionary<string, (double X, double Y, int N)>();
            var skip = new HashSet<string>(BattleSettings.FarShellsSkip.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);
            int missing = 0, skipped = 0;
            foreach (string line in File.ReadAllLines(file))
            {
                if (line.Length == 0 || line[0] == '#') continue;
                string[] f = line.Split('\t');
                if (f.Length < 5) continue;
                if (skip.Contains(f[0])) { skipped++; continue; }   // far_shells_skip: keeps its map model
                // A listed chunk whose scene is not in SceneObj is left out: the engine's xml loader dies on a missing
                // scene.xscene (Native+0x71D3A0, perf run 2026-10-26: the list named cwe_naval_full's shells, only x2's existed).
                if (!File.Exists(Path.Combine(WorldData.Root, "SceneObj", f[1], "scene.xscene"))) { missing++; continue; }
                if (!_shells.TryGetValue(f[0], out Shell s)) _shells[f[0]] = s = new Shell { Id = f[0] };
                s.Chunks.Add(new Chunk { Scene = f[1], Group = f[2], Xml = f.Length > 5 && int.TryParse(f[5], out int xml) ? xml : 32 });
                double x = double.Parse(f[3], inv), y = double.Parse(f[4], inv);
                sums[f[0]] = sums.TryGetValue(f[0], out var t) ? (t.X + x, t.Y + y, t.N + 1) : (x, y, 1);
            }
            foreach (Shell s in _shells.Values) { var t = sums[s.Id]; s.Centre = new Vec2((float)(t.X / t.N), (float)(t.Y / t.N)); }
            Log.Info($"far shells: {_shells.Count} settlements, {_shells.Values.Sum(s => s.Chunks.Count)} chunks; loaded within {BattleSettings.FarShellRadius:F0} m, " +
                     $"dropped beyond {BattleSettings.FarShellRadius + BattleSettings.FarShellHysteresis:F0} m" +
                     (missing > 0 ? $"; {missing} listed chunks left out, their scenes are not in SceneObj" : "") +
                     (skipped > 0 ? $"; {skipped} chunks of far_shells_skip ({string.Join(",", skip)}) left out" : "") +
                     (BattleSettings.FarShellsDropSlice > 0 ? $"; a shell that goes leaves {BattleSettings.FarShellsDropSlice} chunk copies a frame (far_shells_drop_slice)" : ""));
        }

        public override void OnMissionTick(float dt)
        {
            if (_off || _shells.Count == 0 || FrameBudgetAb.Frozen) return;
            NativeSettlementLoader loader = NativeSettlementLoader.CurrentLoader;
            if (loader == null) return;
            long perfStart = Perf.Start();
            try
            {
                // (load_hold: under a held loading screen the next shell is planned at once, not up to a second later.)
                if ((_timer -= dt) <= 0f || (WorldLoadGate.Boosting && _loading == null && _going.Count == 0)) { _timer = 1f; Plan(loader); }
                // One piece of work a frame: what is leaving goes first (far_shells_drop_slice), no chunk is read meanwhile.
                if (_going.Count > 0) StepGoing(loader);
                else if (_loading != null)
                {
                    Step(loader, _loading);
                    // load_hold: under a held loading screen, more chunks while the boosted grant covers them (nobody sees these frames).
                    for (int more = 0; WorldLoadGate.Boosting && more < 8 && _loading != null && _going.Count == 0 &&
                         FrameGovernor.Grant(FrameGovernor.Slice.Settlements) >= BattleSettings.FarShellChunkMs; more++) Step(loader, _loading);
                }
                if ((_logIn -= dt) <= 0f) { _logIn = 120f; Log.Info("far shells: " + Report()); }
            }
            catch (Exception e)
            {
                _off = true;
                Log.Info($"far shells: failed, off for this mission: {e.GetType().Name}: {e.Message}");
            }
            finally { Perf.Add(GetType().Name, perfStart); }
        }

        private bool _planned, _planWanted;
        private string _planNext;

        /// <summary>Gameplay/World/WorldLoadGate (load_hold): the shells have nothing left they want to load -- none here, off, or the last plan found no wanted
        /// shell to load and nothing is loading or leaving. <paramref name="waiting"/> names what is under way otherwise.</summary>
        public bool Settled(out string waiting)
        {
            waiting = null;
            if (_off || _shells.Count == 0) return true;
            if (!_planned) { waiting = "not planned yet"; return false; }
            if (_loading != null) { waiting = $"loading {_loading.Id}"; return false; }
            if (_going.Count > 0) { waiting = "one leaving"; return false; }
            if (_planWanted) { waiting = $"next {_planNext}"; return false; }
            return true;
        }

        /// <summary>1 Hz: shells beyond the radius plus the hysteresis go; the nearest wanted one not yet in is loaded next.</summary>
        private void Plan(NativeSettlementLoader loader)
        {
            Vec2 at = FrameGovernor.Anchor.IsValid ? FrameGovernor.Anchor : (Agent.Main?.Position.AsVec2 ?? Mission.Scene.LastFinalRenderCameraPosition.AsVec2);
            if (!at.IsValid) return;
            _planned = true;
            float radius = BattleSettings.FarShellRadius, drop = radius + BattleSettings.FarShellHysteresis;
            Shell next = null;
            float nextD = float.MaxValue;
            foreach (Shell s in _shells.Values)
            {
                float d = (s.Centre - at).Length;
                if (s.Started && d > drop) { Drop(loader, s); continue; }
                if (d < radius && s.Next >= 0 && d < nextD) { next = s; nextD = d; }
            }
            // The budget (PLAN section 3, Phase 3: far shells under ~4k entities within 8 km): nearest first; a nearer
            // shell that does not fit takes the room of the farthest one in.
            if (next != null && !next.Started)
            {
                int budget = Math.Max(0, BattleSettings.FarShellBudgetXml), used = _shells.Values.Where(x => x.Started).Sum(x => x.Xml);
                while (used > 0 && used + next.Xml > budget)
                {
                    Shell far = _shells.Values.Where(x => x.Started && x != next).OrderByDescending(x => (x.Centre - at).Length).FirstOrDefault();
                    if (far == null || (far.Centre - at).Length <= nextD) { next = null; break; }
                    used -= far.Xml;
                    Drop(loader, far);
                }
            }
            if (_loading == null || (_loading.Centre - at).Length > drop) _loading = next;
            _planWanted = next != null;
            _planNext = next?.Id;
        }

        /// <summary>One chunk a frame, from what the settlements' slice has left; the shell becomes the stand-in once whole.</summary>
        private void Step(NativeSettlementLoader loader, Shell s)
        {
            int k = s.Next;
            if (k < 0) { Complete(loader, s); _loading = null; return; }
            if (BattleSettings.StreamReadAhead)
            {
                // stream_read_ahead: the shell's chunk files are read on a worker first (shipped files, read cold on the main
                // thread at ~34 ms a chunk otherwise); nothing is read here while that runs or while the disk is stalling.
                if (s.ReadAhead == null)
                {
                    List<string> scenes = s.Chunks.Select(c => c.Scene).ToList();
                    string id = s.Id;
                    s.ReadAhead = System.Threading.Tasks.Task.Run(() =>
                    {
                        var all = System.Diagnostics.Stopwatch.StartNew();
                        // (resolved here too: File.Exists is a disk touch as well)
                        List<string> files = scenes.Select(NativeSettlementLoader.SceneFile).Where(f => f != null).ToList();
                        double worst = 0;
                        foreach (string f in files) worst = Math.Max(worst, NativeSettlementLoader.ReadAheadFile(f));
                        System.Threading.Interlocked.Add(ref NativeSettlementLoader.ReadAheadFiles, files.Count);
                        Log.Info($"far shells: {id}: read ahead {files.Count} chunk files in {all.ElapsedMilliseconds} ms, worst {worst:F0} ms");
                    });
                    return;
                }
                if (!s.ReadAhead.IsCompleted || NativeSettlementLoader.DiskSlow) return;
            }
            // The chunk's cost: the measured mean once there is one, the setting before. MayStart records the want and, when
            // the slice is refused frame after frame, grants a forced start: the grant alone (12 ms of a slice that gets
            // ~2-3 ms a frame) never came, and build 46's shells read 0 chunks all session ("loading town_EN1 (0/22)").
            double need = ChunksRead > 0 ? Math.Min(BattleSettings.FarShellChunkMs, Math.Max(1.0, ReadMs / ChunksRead)) : BattleSettings.FarShellChunkMs;
            if (FrameGovernor.On && !FrameGovernor.MayStart(FrameGovernor.Slice.Settlements, need)) return;
            bool haveScratch = loader.ScratchFull(out int inScratch, out int fullAt);
            if (FarShellRules.DropFirst(BattleSettings.FarShellsDropOwnFrame, haveScratch, inScratch, fullAt))
            {
                // far_shells_drop_own_frame: the full scratch scene goes on this frame; the chunk is read on the next.
                double dropMs = loader.DropScratchNow();
                FrameGovernor.Spent(FrameGovernor.Slice.Settlements, dropMs);
                if (dropMs > 10.0) Log.Info($"far shells: {s.Id}: scratch scene ({inScratch} reads) dropped on its own frame in {dropMs:F0} ms before chunk {k + 1}/{s.Chunks.Count}");
                return;
            }
            var w = System.Diagnostics.Stopwatch.StartNew();
            Chunk c = s.Chunks[k];
            if (s.FirstAt < 0) s.FirstAt = Clock.Elapsed.TotalSeconds;
            GameEntity copy = loader.ReadShellChunk(c.Scene, c.Group, w);
            double chunkMs = w.Elapsed.TotalMilliseconds;
            ReadMs += chunkMs;
            // (the town_V6 stall, 71-89 ms in the frames just before its shell came in, three rides: which chunk, if any)
            if (chunkMs > 25.0) Log.Info($"far shells: {s.Id}: chunk {k + 1}/{s.Chunks.Count} ({c.Scene}, {c.Xml} xml) read in {chunkMs:F0} ms" +
                                         (loader.LastInlineDropMs > 0 ? $" (of which the scratch drop before it {loader.LastInlineDropMs:F0} ms)" : ""));
            FrameGovernor.Spent(FrameGovernor.Slice.Settlements, w.Elapsed.TotalMilliseconds);
            ChunksRead++;
            if (copy == null)
            {
                // A chunk that is not there (an older build): the shell is made of the rest.
                Log.Info($"far shells: {s.Id}: chunk {c.Scene} has no group {c.Group}; skipped");
                s.Chunks.RemoveAt(k);
                return;
            }
            copy.SetVisibilityExcludeParents(false);   // hidden until the whole shell is in (the map model stands in meanwhile)
            c.Copy = copy;
            if (s.Next < 0) { Complete(loader, s); _loading = null; }
        }

        private void Complete(NativeSettlementLoader loader, Shell s)
        {
            if (s.Swapped || s.Chunks.Count == 0) return;
            GameEntity holder = GameEntity.CreateEmpty(Mission.Scene, false, false, false);
            holder.Name = "cwe_shell_" + s.Id;
            foreach (Chunk c in s.Chunks)
            {
                if (c.Copy == null) continue;
                holder.AddChild(c.Copy, false);
                c.Copy.SetVisibilityExcludeParents(true);
            }
            holder.EntityFlags |= EntityFlags.DontTickChildren;   // nothing in a shell moves: no per-frame walk of its children
            s.Holder = holder;
            s.Swapped = loader.SwapStandIn(s.Id, holder);
            if (s.Swapped && PopIn.PopLog.On) PopIn.PopLog.Entity("far shell", true, holder, 20f, 0f);   // (the pop-in gate: the map model and the shell swap at once)
            if (!s.Swapped)
            {
                // The loader has no such settlement (another world's manifest): not shown.
                holder.SetVisibilityExcludeParents(false);
            }
            ShellsIn++;
            // (far_shell_scratch_weight's look check: when each shell comes in, against its first chunk)
            Log.Info($"far shells: {s.Id} in -- {s.Chunks.Count} chunks, {s.Chunks.Count(c => c.Copy != null)} copies,{(s.FirstAt >= 0 ? Clock.Elapsed.TotalSeconds - s.FirstAt : -1):F2} s from its first chunk{(s.Swapped ? "" : " (not shown)")}");
            s.FirstAt = -1;
        }

        private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();

        /// <summary>The shell goes: the map model stands in again from this frame, the shell's entities leave the scene
        /// (Leave) and the shell is as before its first chunk, so the planner can start it again clean. now = at mission end:
        /// everything in this call.</summary>
        private void Drop(NativeSettlementLoader loader, Shell s, bool now = false)
        {
            if (s.Swapped && !now && PopIn.PopLog.On) PopIn.PopLog.Entity("far shell", false, s.Holder, 20f, 0f);   // (the pop-in gate)
            if (s.Swapped) loader.SwapStandIn(s.Id, null);
            s.Swapped = false;
            Leave(loader, s, now);
            s.Holder = null;
            foreach (Chunk c in s.Chunks) c.Copy = null;
            s.ReadAhead = null;   // (read again before its next load: the file cache may have let it go by then)
            if (_loading == s) _loading = null;
            ShellsOut++;
        }

        /// <summary>A shell's entities out of the scene (the stand-in has been swapped back; the caller then forgets them).
        /// At once, as it always was, or with far_shells_drop_slice hidden now and removed a few chunk copies a frame
        /// (StepGoing): the whole shell in one frame was 89-100 ms for town_V1's 1,325 entities (R1, 2026-11-10), and a
        /// chunk copy removed by itself takes the engine's own child path (rglScene::remove_entity -> the parent's
        /// remove_child).</summary>
        private void Leave(NativeSettlementLoader loader, Shell s, bool now)
        {
            int copies = s.Chunks.Count(c => c.Copy != null);
            if (now || BattleSettings.FarShellsDropSlice <= 0)
            {
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                if (s.Holder != null) loader.RemoveShell(s.Holder);
                else foreach (Chunk c in s.Chunks) if (c.Copy != null) loader.RemoveShell(c.Copy);
                double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                if (!now && ms > 20) Log.Info($"far shells: {s.Id} removed whole in one frame: {ms:F0} ms ({copies} chunk copies, {s.Xml} xml)");
                return;
            }
            var g = new Going { Id = s.Id, At = Clock.Elapsed.TotalSeconds };
            if (s.Holder != null)
            {
                // What RemoveTree does for the holder before its remove, now: nothing of ours writes to it or to its children
                // while they leave (shell copies are in none of the three by themselves: ReadShellChunk registers nothing).
                LightSwitcher.Forget(s.Holder);
                TickGate.Forget(s.Holder);
                StreamFade.Forget(s.Holder);
                s.Holder.SetVisibilityExcludeParents(false);   // (a shell still loading has no holder: its copies are hidden already)
            }
            foreach (Chunk c in s.Chunks) if (c.Copy != null) { _going.Enqueue((c.Copy, false, g)); g.Left++; }
            if (s.Holder != null) { _going.Enqueue((s.Holder, true, g)); g.Left++; }
        }

        /// <summary>far_shells_drop_slice: this frame's chunk copies out of the scene, from the settlements' slice like a chunk
        /// read (the measured mean once there is one); a shell's emptied holder goes with its last copy.</summary>
        private void StepGoing(NativeSettlementLoader loader)
        {
            double need = _goFrames > 0 ? Math.Max(1.0, _goMs / _goFrames) : 5.0;
            if (FrameGovernor.On && !FrameGovernor.MayStart(FrameGovernor.Slice.Settlements, need)) return;
            int count = Math.Max(1, BattleSettings.FarShellsDropSlice);
            double f = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            Going last = null;
            while (_going.Count > 0 && (count > 0 || _going.Peek().Holder))
            {
                var (e, holder, g) = _going.Dequeue();
                if (g != last) { g.Frames++; last = g; }
                long t = System.Diagnostics.Stopwatch.GetTimestamp();
                loader.RemoveShell(e);
                double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t) * f;
                g.Ms += ms;
                if (!holder) { count--; g.Copies++; g.Worst = Math.Max(g.Worst, ms); }
                if (--g.Left == 0)
                    Log.Info($"far shells: {g.Id} left the scene: {g.Copies} chunk copies in {g.Frames} frames over {Clock.Elapsed.TotalSeconds - g.At:F2} s, " +
                             $"{g.Ms:F0} ms in all, worst copy {g.Worst:F1} ms (far_shells_drop_slice {BattleSettings.FarShellsDropSlice})");
            }
            double all = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * f;
            _goMs += all;
            _goFrames++;
            FrameGovernor.Spent(FrameGovernor.Slice.Settlements, all);
        }

        protected override void OnEndMission()
        {
            if (FrameBudgetAb.Frozen) return;   // (frameab removal groups: entities it holds may be gone)
            NativeSettlementLoader loader = NativeSettlementLoader.CurrentLoader;
            while (_going.Count > 0)
            {
                // (far_shells_drop_slice: what was still leaving goes now, copies before their holder, as queued. Scene
                // entities only: nothing is taken off the mission's behaviour list here.)
                GameEntity e = _going.Dequeue().Entity;
                try { loader?.RemoveShell(e); } catch (Exception) { }
            }
            foreach (Shell s in _shells.Values)
            {
                try { if (loader != null && (s.Holder != null || s.Chunks.Any(c => c.Copy != null))) Drop(loader, s, now: true); } catch (Exception) { }
            }
        }

        public string Report()
        {
            int loaded = _shells.Values.Count(x => x.Swapped);
            return $"{loaded} of {_shells.Count} shells standing in, {ChunksRead} chunks read ({(ChunksRead > 0 ? ReadMs / ChunksRead : 0):F1} ms each), {ShellsIn} in, {ShellsOut} out" +
                   (_going.Count > 0 ? $", {_going.Count} entities of dropped shells leaving" : "") +
                   (_loading != null ? $", loading {_loading.Id} ({_loading.Chunks.Count(c => c.Copy != null)}/{_loading.Chunks.Count})" : "");
        }
    }
}
