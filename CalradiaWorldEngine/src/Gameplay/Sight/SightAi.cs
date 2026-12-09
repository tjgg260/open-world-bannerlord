using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameComponents;
using TaleWorlds.CampaignSystem.Map;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Sight
{
    /// <summary>
    /// AI parties act only on the enemies they see or hear (R-92 decision D2 b; battle_settings line_of_sight_ai). The patch is
    /// put in at load when the key is on, or in any test run (autotest.txt present); in a player's game at 0 nothing is patched,
    /// so the off line stays a true off. Once in, the search reads the key when used (<see cref="On"/>, refreshed each mission
    /// tick by SightLogic): in a test run a word's Pin or a set: turns it on or off; at 0 the search takes native's path. Native's threat and target search (<c>DefaultMobilePartyAIModel.GetBestInitiativeBehavior</c>) walks
    /// every party within a plain radius with <c>MobileParty.FindNextLocatable</c>; a transpiler swaps each of those calls for
    /// <see cref="NextSeen"/>, which skips an enemy the searching party can neither see (<see cref="SightRules"/> over the sight
    /// map) nor hear. Friends, parties in settlements and the party it already chases or flees pass as before (the last
    /// within 1.5 x its range). Answers are kept 10 s (<see cref="SightPairCache"/>); at most <see cref="MaxRaysPerFrame"/> new
    /// rays a frame, past which a party within half its range counts as seen. Without a sight map nothing changes.
    /// Native's search runs in Campaign.PartiesThink, a plain loop (read in the 1.5.6 code); the checks allocate nothing and
    /// the cache is lock-free in any case.
    /// </summary>
    public static class SightAi
    {
        public const int MaxRaysPerFrame = 300, KeepTenths = 100, WasSeenTenths = 600;

        public static bool Patched { get; private set; }
        public static int Replaced { get; private set; }
        public static int FrameRays;
        private static readonly SightPairCache Cache = new SightPairCache(4096);
        private static int _checks, _rays, _hidden, _heard, _engaged, _cached, _overBudget;

        // the searching party's day range, kept for the rest of its search
        private static MobileParty _rangeFor;
        private static float _rangeValue;
        private static long _rangeAt;

        /// <summary>line_of_sight_ai now: refreshed each mission tick (SightLogic.OnMissionTick), read by every search.</summary>
        public static volatile bool On;

        public static void Apply(Harmony h)
        {
            if (!BattleSettings.LineOfSightAi && !AutoTest.Enabled) return;   // (a player's game at 0: no patch at all)
            MethodInfo target = AccessTools.Method(typeof(DefaultMobilePartyAIModel), nameof(DefaultMobilePartyAIModel.GetBestInitiativeBehavior));
            try
            {
                if (target == null) throw new MissingMethodException("DefaultMobilePartyAIModel.GetBestInitiativeBehavior");
                h.Patch(target, transpiler: new HarmonyMethod(typeof(SightAi), nameof(Transpiler)));
                Patched = Replaced > 0;
                if (Patched) GameplayHost.Patched.Add($"DefaultMobilePartyAIModel.GetBestInitiativeBehavior (transpiler, line_of_sight_ai: {Replaced} searches)");
                else GameplayHost.PatchFailures.Add("DefaultMobilePartyAIModel.GetBestInitiativeBehavior: no FindNextLocatable call found (line_of_sight_ai)");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add($"DefaultMobilePartyAIModel.GetBestInitiativeBehavior: {e.Message}");
                Log.Info($"sight: FAILED to patch the AI's search: {e.GetType().Name}: {e.Message}");
            }
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo find = AccessTools.Method(typeof(MobileParty), nameof(MobileParty.FindNextLocatable));
            MethodInfo next = AccessTools.Method(typeof(SightAi), nameof(NextSeen));
            int n = 0;
            foreach (CodeInstruction ci in instructions)
            {
                if (find != null && ci.Calls(find))
                {
                    // ..., ref data  ->  ..., ref data, mobileParty (argument 1 of the instance method)  ->  NextSeen
                    var self = new CodeInstruction(OpCodes.Ldarg_1);
                    self.labels.AddRange(ci.labels);
                    self.blocks.AddRange(ci.blocks);
                    yield return self;
                    yield return new CodeInstruction(OpCodes.Call, next);
                    n++;
                    continue;
                }
                yield return ci;
            }
            Replaced = n;
        }

        /// <summary>The next party of the search that the searching party can see or hear (or that isn't its enemy).</summary>
        public static MobileParty NextSeen(ref LocatableSearchData<MobileParty> data, MobileParty self)
        {
            MobileParty p = MobileParty.FindNextLocatable(ref data);
            if (!On || self == null || SightLogic.Map == null) return p;
            while (p != null && !Sees(self, p)) p = MobileParty.FindNextLocatable(ref data);
            return p;
        }

        private static bool Sees(MobileParty self, MobileParty p)
        {
            try
            {
                if (p == self || !p.IsActive || p.CurrentSettlement != null) return true;
                IFaction a = self.MapFaction, b = p.MapFaction;
                if (a == null || b == null || a == b || !a.IsAtWarWith(b)) return true;   // (not an enemy: not ours to filter)
                SightRaster map = SightLogic.Map;
                if (map == null) return true;
                _checks++;
                Vec2 s = LivingWorld.MapToScene(self.Position.ToVec2()), t = LivingWorld.MapToScene(p.Position.ToVec2());
                float dx = t.x - s.x, dy = t.y - s.y;
                float d = (float)Math.Sqrt(dx * dx + dy * dy);
                SightRules.Target tg = SightLogic.TargetOf(p);
                if (d <= SightRules.HearMetres(tg.Men, tg.Riders, tg.Fighting)) { _heard++; return true; }
                float eye = self.Party.NumberOfMenWithHorse > 0 ? SightRules.EyeMounted : SightRules.EyeFoot;
                bool inForest = SightRules.InForest(map, t.x, t.y);
                float range = SightRules.Range(DayRange(self), SightLogic.LightNow, SightLogic.WeatherNow,
                    SightRules.Vantage(map.HeightAt(s.x, s.y) + eye, map.HeightAt(t.x, t.y)), tg.Men, inForest, tg.Camp && !SightLogic.DayNow);
                if ((p == self.TargetParty || p == self.ShortTermTargetParty) && d <= 1.5f * range) { _engaged++; return true; }
                if (d * SightRules.Keep > range) { _hidden++; return false; }
                int now = Environment.TickCount / 100, ia = self.Party.Index, ib = p.Party.Index;
                if (Cache.TryGet(ia, ib, now, KeepTenths, out bool seen)) { _cached++; if (!seen) _hidden++; return seen; }
                if (Interlocked.Increment(ref FrameRays) > MaxRaysPerFrame) { _overBudget++; return d <= 0.5f * range; }
                bool was = Cache.TryGet(ia, ib, now, WasSeenTenths, out bool before) && before;
                float top = SightRules.TargetTop(tg, SightLogic.DayNow, SightLogic.DryNow, inForest);
                seen = SightRules.Sees(map, s.x, s.y, eye, t.x, t.y, top, range, was, out _, out _);
                _rays++;
                Cache.Put(ia, ib, now, seen);
                if (!seen) _hidden++;
                return seen;
            }
            catch (Exception)
            {
                return true;   // (native's answer stands)
            }
        }

        private static float DayRange(MobileParty self)
        {
            long frame = Interlocked.Read(ref GameplayHost.Ticks);
            if (_rangeFor != self || _rangeAt != frame)
            {
                _rangeFor = self;
                _rangeAt = frame;
                _rangeValue = SightLogic.DayRangeMetres(self);
            }
            return _rangeValue;
        }

        public static string Report() =>
            $"AI {(On ? "on" : "off")} (patch {(Patched ? "in" : "MISSING")}): checks {_checks}, rays {_rays}, hidden {_hidden}, heard {_heard}, chasing {_engaged}, cached {_cached}, over budget {_overBudget}";
    }
}
