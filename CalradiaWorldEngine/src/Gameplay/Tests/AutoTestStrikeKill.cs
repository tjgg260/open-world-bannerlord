using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Wildlife;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>"play:strikekill" (wildlife_strike_guard held at 0) and "play:strikekill_guard" (at 1): whether a beast killed
        /// during its strike is safe (not in "all"). Runs 20261107_153352 and 20261107_171202 crashed in native's blow handler
        /// (Native+0x5EEBDC) the moment the test's old Shoot killed a boar: an arrow's missile blow naming missile index -1 (no
        /// missile flew), which native looks up in the mission's missile pool. The strike itself was not it, so the kills here
        /// are the hunters' (Hunters.Shot's melee record) and real blows.
        /// A boar hurt charges the player and tusks him (WildlifeLogic.Bite plays act_horse_strike_front, native's horse kick).
        /// It is killed after the strike has played out or during it, either by Agent.Die (the hunters' and the tests' shot)
        /// or by a real blow (Agent.RegisterBlow -> HandleBlow -> Die, as the player's sword or arrow lands).
        /// <list type="bullet">
        /// <item>The order: four kills after the strike, then six during it, the two ways in turn.</item>
        /// <item>Without the guard: if a mid-strike kill crashes, the run's cwe_crash.txt says so and the lines before it say how
        /// many kills went through; if none does, the strike is safe and the guard is not needed.</item>
        /// <item>With the guard every kill goes through and the game runs on; each mid-strike death is held a frame with its strike
        /// ended.</item>
        /// </list></summary>
        private IEnumerable<float> StrikeKillTest(bool guard)
        {
            Pin("wildlife", "1");
            Pin("alive_hunters", "0");   // (no village hunt taking the test's boars)
            Pin("wildlife_strike_guard", guard ? "1" : "0");
            WildlifeLogic w = WildlifeLogic.Instance;
            if (w == null) { Fail("WildlifeLogic MISSING"); yield break; }
            foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;
            Agent me = _world.MainAgent;
            Vec2 start = me.Position.AsVec2;
            Vec2? spot = FindSpot(start, 8000f, p => WildlifeLogic.TerrainAt(p) == TerrainType.Forest && FortFar(p, 900f) && VillageFar(p, 700f))
                ?? FindSpot(start, 8000f, p => FortFar(p, 600f) && VillageFar(p, 600f));
            if (spot == null) { Fail("no wild ground within 8 km of the start"); yield break; }
            _world.MainAgent.TeleportToPosition(Ground(spot.Value));
            yield return 5f;
            Record($"  at ({spot.Value.x:F0},{spot.Value.y:F0}); the guard {(guard ? "on" : "held off")}");
            int cleared0 = StrikeDeathGuard.Cleared, deferred0 = StrikeDeathGuard.Deferred, released0 = StrikeDeathGuard.Released;
            var plan = new[]
            {
                (mid: false, blow: false), (mid: false, blow: true), (mid: false, blow: false), (mid: false, blow: true),
                (mid: true, blow: false), (mid: true, blow: true), (mid: true, blow: false), (mid: true, blow: true), (mid: true, blow: false), (mid: true, blow: true),
            };
            int n = 0, midKills = 0, midStruck = 0, afterKills = 0;
            foreach (var step in plan)
            {
                n++;
                me = _world.MainAgent;
                if (me == null || !me.IsActive()) { Fail("the player is gone"); yield break; }
                me.Health = me.HealthLimit;
                Vec2 fwd = me.LookDirection.AsVec2.Normalized();
                WildlifeLogic.Group g = w.SpawnForTest("boar", me.Position.AsVec2 + fwd * 8f, 1);
                w.FlushSpawnsForTest();
                yield return 1.5f;
                Agent boar = g?.Members.FirstOrDefault(a => a.IsActive());
                if (boar == null) { Record($"  {n}. no test boar"); continue; }
                int bites0 = w.Bites;
                Hit(boar, _world.MainAgent, 5);
                for (int i = 0; i < 300 && w.Bites == bites0 && boar.IsActive(); i++) yield return 0.02f;
                if (w.Bites == bites0 || !boar.IsActive())
                {
                    Record($"  {n}. the boar never struck (charges {w.Charges}, last bite {w.LastBite})");
                    try { if (boar.IsActive()) boar.FadeOut(true, true); } catch (Exception) { }
                    yield return 0.5f;
                    continue;
                }
                if (!step.mid) foreach (float s in StrikeOver(boar)) yield return s;
                else for (int i = 0; i < 6 && boar.IsActive() && !StrikeDeathGuard.Striking(boar, out _, out _); i++) yield return 0.02f;   // (the action may show a frame on)
                bool striking = StrikeDeathGuard.Striking(boar, out string action, out float progress);
                int kills0 = w.Kills, deferred1 = StrikeDeathGuard.Deferred;
                if (step.blow) Hit(boar, _world.MainAgent, (int)boar.Health + 50);   // (a real blow: HandleBlow kills it)
                else Shoot(boar, _world.MainAgent);                                  // (Agent.Die, as the hunters' shot)
                bool heldNow = StrikeDeathGuard.Deferred > deferred1;
                yield return 2f;
                bool dead = !boar.IsActive();
                string how = step.blow ? "a real blow" : "Die";
                Check(dead && WorldRunning(),
                      $"{n}. killed {(step.mid ? "mid-strike" : "after the strike")} by {how} ({(striking ? $"{action} at {progress:F2}" : $"not striking: {action}")}" +
                      $"{(heldNow ? ", held a frame by the guard" : "")}): {(dead ? "dead" : "STILL UP")}, kills +{w.Kills - kills0}; game running");
                if (step.mid) { midKills++; if (striking) midStruck++; }
                else afterKills++;
                me = _world.MainAgent;
                if (me != null) me.Health = me.HealthLimit;
            }
            Record($"  the strike clips: {WildlifeLogic.StrikeReport}");
            Check(midStruck >= 4, $"the mid-strike kills that landed during the strike: {midStruck} of {midKills} (after the strike: {afterKills})");
            int cleared = StrikeDeathGuard.Cleared - cleared0, held = StrikeDeathGuard.Deferred - deferred0, released = StrikeDeathGuard.Released - released0;
            if (guard)
                Check(held >= midStruck && released == held,
                      $"the guard: {cleared} strikes ended at a death, {held} deaths held a frame, {released} let through (last: {StrikeDeathGuard.Last})");
            else
                Check(cleared == 0 && held == 0, $"the guard held off: {cleared} strikes ended, {held} deaths held");
            Check(WorldRunning(), "world running");
            GoHome();
        }
    }
}
