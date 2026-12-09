using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using TaleWorlds.Engine;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// The engine season, changed at a hidden moment (a rest, sleep, time skip or load, behind a fade:
    /// DAYNIGHT_SEASONS.md 5.2-5.3). One step per frame so each can be timed (spike S4).
    /// Split path (season_path=1):
    ///   1. +0x342C = season (version put back); the weather bit cleared when it changed (rain turns to snow in winter);
    ///   2. the terrain's season virtual ([[scene+0x994F0]] vtable +0x20 = 0x427090: per-layer seasonal materials,
    ///      nodes, terrain mesh blend and its shader headers/compile, disk-cached), called as SetSeason calls it
    ///      (rcx terrain, edx season);
    ///   3. the streamed near flora re-planned for the new season (FloraStream.ReplanAll, a few records a frame);
    ///   4. the old season's streamed records emptied (FloraStream.EmptySeason), freeing their instances;
    ///   far trees keep the load-time season (beyond the 800 m near tier; snow cover still applies).
    /// Native path (season_path=2): SetSeason 0x1C2830 (scene, season) through a function pointer -- it re-chunks every
    /// flora manager (2-3 s on the whole map by the design's estimate) and rebuilds the far trees: rests long enough only.
    /// The near flora follows as on the split path (re-plan, old season emptied), since the engine's call does not know
    /// FloraStream's records.
    /// Stepped path (season_path=3): the native path's work from here, a stage a frame (SeasonFlora.Build): field and terrain as on the
    /// split path, then the chunk drop, BuildFlora a layer at a time and the tree groups, each stage timed in the log. Then the near flora.
    /// Entity seasonal materials (mesh_seasonal_material) are chosen when an entity initialises, so pieces streamed in
    /// afterwards come in the new season; live entities keep theirs.
    /// </summary>
    public sealed class SeasonSwitch
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void SeasonFn(IntPtr thisPtr, int season);
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);

        // Canon (0x6ac88eb2) addresses this file uses, resolved for the running build through EngineMap; checked before any write.
        private static readonly int[] CanonSites = { 0x1c2830 };
        private const int SetSeasonRva = 0x1C2830, SceneTerrain = 0x994F0;

        public static SeasonSwitch Running { get; private set; }

        public readonly int Target, Old, Path;
        public readonly List<(string Step, double Ms)> Steps = new List<(string, double)>();
        public bool Done { get; private set; }
        public string Failure;
        public long PrivateBefore, PrivateAfter;
        private int _step;
        private SeasonFlora.Build _build;
        private readonly Mission _mission;

        private SeasonSwitch(Mission mission, int target, int old, int path)
        {
            _mission = mission;
            Target = target;
            Old = old;
            Path = path;
        }

        /// <summary>The scene's native season now (0 summer, 1 autumn, 2 winter, 3 spring).</summary>
        public static int CurrentNative(Scene scene) => WorldWeather.RealSeason(scene);   // (the real one while the director holds winter for a snow rebuild)

        /// <summary>Starts a switch to a native season (0 summer, 1 autumn, 2 winter, 3 spring) on path 1 (split) or 2
        /// (native SetSeason). Then call <see cref="Step"/> once a frame until <see cref="Done"/>.</summary>
        public static SeasonSwitch Start(Mission mission, int nativeSeason, int path)
        {
            if (Running != null && !Running.Done) return Running;
            Scene scene = mission?.Scene;
            if (scene == null) return null;
            WorldWeather.ReleaseWinter(scene);   // a winter held for a snow rebuild (Looks) goes back before the switch reads or writes the field
            int old = WorldWeather.RealSeason(scene);
            Running = new SeasonSwitch(mission, nativeSeason & 3, old, path) { PrivateBefore = Private() };
            Log.Info($"season switch: native season {old} -> {nativeSeason & 3} by the {PathName(path)} path{(BattleSettings.SeasonGpuLog ? "; " + SeasonGpuLog.Now() : "")}");
            if (BattleSettings.SeasonGpuLog) SeasonGpuLog.Watch(Running);
            return Running;
        }

        /// <summary>One step (call once a frame). Returns true when the switch is complete.</summary>
        public bool Step()
        {
            if (Done) return true;
            Scene scene = _mission.Scene;
            var w = Stopwatch.StartNew();
            string name = "";
            try
            {
                if (Path == 3 && _step == 0 && _build == null)
                {
                    name = "stepped flora";
                    _build = new SeasonFlora.Build(Image(), AtmosphereBlock.Ptr(scene), Target);   // before the field changes
                }
                if (Path == 3 && _step == 2 && !_build.Done)
                {
                    name = "stepped flora";
                    string stage = _build.Next();
                    if (stage != null) Note(stage, w);
                    return false;
                }
                if (Path == 2 && _step == 0)
                {
                    name = "native SetSeason";
                    NativeSetSeason(scene, Target);
                }
                else switch (_step)
                {
                    case 0:
                    {
                        name = "season field";
                        int v = AtmosphereBlock.ReadVersion(scene);
                        IntPtr p = AtmosphereBlock.Ptr(scene);
                        if (Marshal.ReadInt32(p + AtmosphereBlock.Season) != Target)
                        {
                            Marshal.WriteInt32(p + AtmosphereBlock.Season, Target);
                            AtmosphereBlock.Dirty(scene, AtmosphereBlock.BitWeather);
                            AtmosphereDirector.Current?.LetWeatherThrough();
                        }
                        AtmosphereBlock.WriteVersion(scene, v);
                        break;
                    }
                    case 1:
                        name = Path == 2 ? "terrain season (done inside the native call)" : "terrain season";
                        if (Path != 2) TerrainSeason(scene, Target);
                        break;
                    case 2:
                    {
                        name = "near flora re-plan";
                        FloraStream f = _mission.GetMissionBehavior<FloraStream>();
                        int n = f?.ReplanAll() ?? 0;
                        name += $" ({n} records queued)";
                        break;
                    }
                    case 3:
                    {
                        FloraStream f = _mission.GetMissionBehavior<FloraStream>();
                        if (f != null && f.Pending > 0) return false;   // the re-plan builds over the next frames
                        name = "old season emptied";
                        int n = f?.EmptySeason(Old) ?? 0;
                        name += $" ({n} records queued)";
                        break;
                    }
                    default:
                    {
                        FloraStream f = _mission.GetMissionBehavior<FloraStream>();
                        if (f != null && f.Pending > 0) return false;
                        Finish();
                        return true;
                    }
                }
            }
            catch (Exception e)
            {
                _build?.Abandon();
                Failure = $"{name}: {e.GetType().Name}: {e.Message}";
                Log.Info("season switch failed at " + Failure);
                Finish();
                return true;
            }
            Note(name, w);
            _step++;
            return Done;
        }

        private void Note(string name, Stopwatch w)
        {
            Steps.Add((name, w.Elapsed.TotalMilliseconds));
            Log.Info($"season switch: {name} in {w.Elapsed.TotalMilliseconds:F1} ms{(BattleSettings.SeasonGpuLog ? "; " + SeasonGpuLog.Now() : "")}");
        }

        private static string PathName(int path) => path == 3 ? "stepped" : path == 2 ? "native" : "split";

        private void Finish()
        {
            Done = true;
            PrivateAfter = Private();
        }

        public string Report() =>
            $"season {Old} -> {Target} ({PathName(Path)}): {string.Join(", ", Steps.ConvertAll(s => $"{s.Step} {s.Ms:F1} ms"))}" +
            $"{(Failure != null ? "; FAILED " + Failure : "")}; private {(PrivateAfter - PrivateBefore) / 1048576.0:+0;-0} MB";

        private static IntPtr Image()
        {
            IntPtr image = GetModuleHandle("TaleWorlds.Native.dll");
            if (image == IntPtr.Zero) throw new InvalidOperationException("no engine module");
            int pe = Marshal.ReadInt32(image + 0x3C);
            if (!EngineMap.All(out string engineWhy, CanonSites)) throw new InvalidOperationException("other engine build");
            return image;
        }

        /// <summary>Native SetSeason (0x1C2830): field, weather bit, version bump, terrain, and when it changed the full
        /// flora rebuild. The version bump is put back (no environment refresh).</summary>
        public static void NativeSetSeason(Scene scene, int nativeSeason)
        {
            IntPtr image = Image();
            // Prologue check: push rdi; sub rsp, 0x60 (40 57 48 83 EC 60).
            byte[] head = { 0x40, 0x57, 0x48, 0x83, 0xEC, 0x60 };
            for (int i = 0; i < head.Length; i++) if (Marshal.ReadByte(EngineMap.Must(SetSeasonRva) + i) != head[i]) throw new InvalidOperationException("unexpected SetSeason bytes");
            int v = AtmosphereBlock.ReadVersion(scene);
            var fn = Marshal.GetDelegateForFunctionPointer<SeasonFn>(EngineMap.Must(SetSeasonRva));
            fn(AtmosphereBlock.Ptr(scene), nativeSeason & 3);
            AtmosphereBlock.WriteVersion(scene, v);
        }

        /// <summary>The terrain's season virtual alone (vtable +0x20 of [scene+0x994F0]), as SetSeason calls it.</summary>
        public static void TerrainSeason(Scene scene, int nativeSeason)
        {
            Image();
            IntPtr terrain = Marshal.ReadIntPtr(AtmosphereBlock.Ptr(scene) + SceneTerrain);
            if (terrain == IntPtr.Zero) return;
            IntPtr vtable = Marshal.ReadIntPtr(terrain);
            var fn = Marshal.GetDelegateForFunctionPointer<SeasonFn>(Marshal.ReadIntPtr(vtable + 0x20));
            fn(terrain, nativeSeason & 3);
        }

        private static long Private()
        {
            Process p = Process.GetCurrentProcess();
            p.Refresh();
            return p.PrivateMemorySize64;
        }
    }
}
