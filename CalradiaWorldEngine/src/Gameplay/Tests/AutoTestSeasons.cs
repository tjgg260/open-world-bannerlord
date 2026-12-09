using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CalradiaWorldEngine.Gameplay.World;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>"play:seasons [seasonswitches:N] [seasonsat:x,y]" (test only; R-97's proof, "resting across a season change keeps
        /// grass and trees, and the new season shows"): needs set:season_path=N (the director is added at the world's start only when
        /// it is not 0). The engine's season is moved on N times (default 3) through SeasonDirector.TestWanted, the next season in the
        /// year each time; ~20 s after each switch is done: the engine's season reads back as asked, the switch's near flora re-plan
        /// queued records (FloraStream.LastReplanQueued; 0 = nothing to build), and the new season's managers hold trees
        /// (SeasonFlora.TreesNow, the tree groups a season's flora draws from). The same figures before the first switch.
        /// With flora_all_seasons=0 (the control) the re-plan and tree checks fail: the load registers only its own season's records.
        /// One screenshot a state (screens/seasons_*.png). TestWanted is put back to -1 at the end.</summary>
        private IEnumerable<float> SeasonsPlay()
        {
            if (BattleSettings.SeasonPath == 0) { Fail("  FAIL season_path is 0: run with set:season_path=2 (the director is added at the world's start)"); yield break; }
            SeasonDirector director = SeasonDirector.Instance;
            if (director == null) { Fail("  FAIL no SeasonDirector in the world (season_path was 0 when it started?)"); yield break; }
            int switches = 3;
            string n = AutoTest.Arguments.FirstOrDefault(a => a.StartsWith("seasonswitches:"));
            if (n != null) switches = Math.Max(1, int.Parse(n.Substring("seasonswitches:".Length), CultureInfo.InvariantCulture));
            string at = AutoTest.Arguments.FirstOrDefault(a => a.StartsWith("seasonsat:"));
            if (at != null && _world.MainAgent != null)
            {
                string[] f = at.Substring("seasonsat:".Length).Split(',');
                var p = new Vec2(float.Parse(f[0], CultureInfo.InvariantCulture), float.Parse(f[1], CultureInfo.InvariantCulture));
                _world.MainAgent.TeleportToPosition(new Vec3(p.x, p.y, _world.Scene.GetTerrainHeight(p, true) + 0.3f));
            }
            FloraStream flora = _world.GetMissionBehavior<FloraStream>();
            for (int i = 0; i < 120 && (flora == null || flora.Pending > 0); i++) yield return 0.5f;   // the stream settled round the player
            yield return 10f;
            Record($"  seasons: season_path {BattleSettings.SeasonPath}, flora_all_seasons {(BattleSettings.FloraAllSeasons ? 1 : 0)}, " +
                   $"terrain_season_shaders {(TerrainSeasonShaders.Applied ? "applied" : "not applied")}; flora stream {FloraStream.Status}, on {flora?.On ?? false}; " +
                   $"{switches} switches{(BattleSettings.FloraAllSeasons ? "" : " (control: the re-plan and tree checks are expected to FAIL)")}");
            long treesBefore = SeasonsState("before the first switch", out int season);
            SaveLoadShot($"seasons_0_native{season}");
            try
            {
                for (int k = 1; k <= switches; k++)
                {
                    int engine = SeasonSwitch.CurrentNative(_world.Scene);
                    int target = (engine + 1) & 3;   // native 0 summer -> 1 autumn -> 2 winter -> 3 spring -> 0
                    int replans = FloraStream.Replans, done = director.Switches;
                    SeasonDirector.TestWanted = target;
                    Record($"  seasons: switch {k}: native {engine} -> {target} (campaign season {SeasonNumbers.ManagedSeason(target)}) asked at t={_t:F0} s");
                    float waited = 0f;
                    SeasonSwitch sw = null;
                    for (; waited < 240f; waited += 0.5f)
                    {
                        sw = SeasonSwitch.Running;
                        if (sw != null && sw.Target == target && sw.Done && (director.Switches > done || sw.Failure != null)) break;
                        yield return 0.5f;
                    }
                    bool finished = sw != null && sw.Target == target && sw.Done;
                    Check(finished && sw.Failure == null, $"seasons: switch {k} done in {waited:F1} s{(sw?.Failure != null ? ", FAILED " + sw.Failure : finished ? "" : " (timed out; director: " + director.LastReport + ")")}");
                    if (!finished) yield break;
                    Record($"  seasons: switch {k}: {sw.Report()}");
                    yield return 20f;   // what the switch left to stream, built
                    int now = SeasonSwitch.CurrentNative(_world.Scene);
                    Check(now == target, $"seasons: switch {k}: the engine's season reads back {now} (asked {target})");
                    Check(FloraStream.Replans > replans && FloraStream.LastReplanQueued > 0,
                          $"seasons: switch {k}: the near flora re-plan queued {FloraStream.LastReplanQueued} records ({FloraStream.LastReplanTrees} near trees and shrubs; re-plans {replans} -> {FloraStream.Replans})");
                    long trees = SeasonsState($"after switch {k}", out int fieldSeason);
                    Check(trees > 0, $"seasons: switch {k}: the new season's managers hold trees ({trees}; {treesBefore} before the first switch, field season {fieldSeason})");
                    SaveLoadShot($"seasons_{k}_native{now}");
                }
            }
            finally
            {
                SeasonDirector.TestWanted = -1;   // (the campaign's season again; the director changes it only at a rest)
            }
            yield return 2f;
            Check(WorldRunning(), "world running");
        }

        /// <summary>play:seasons' figures now: the field season, the season's tree count, managers and registered records, and the
        /// grass gather's census (records held in the draw buckets). Returns the tree count (-1: no flora system).</summary>
        private long SeasonsState(string when, out int season)
        {
            long trees = SeasonFlora.TreesNow(AtmosphereBlock.Ptr(_world.Scene), out season, out int holding, out int entries);
            Record($"  seasons: {when}: field season {season} (real {SeasonSwitch.CurrentNative(_world.Scene)}); {trees} trees in {holding} managers, " +
                   $"{entries} records registered for the season; last re-plan {FloraStream.LastReplanQueued} records ({FloraStream.LastReplanTrees} trees) of {FloraStream.Replans}; " +
                   $"draw census {FloraStream.Census(_world.Scene)}");
            return trees;
        }
    }
}
