using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Helpers;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;

namespace CalradiaWorldEngine.Gameplay.Patches
{
    /// <summary>
    /// One bad party must not stop the campaign (integration run 2026-10-18 15:36: "campaign tick failed" 800 times --
    /// MobileParty.SetMoveEngageParty and DistanceHelper.FindClosestDistanceFromMobilePartyToMobileParty threw
    /// NullReferenceException every tick, and with the tick failing messengers never arrived, curfew gates never shut and
    /// the gate refusal failed).
    /// <list type="bullet">
    /// <item>SetMoveEngageParty(null): native clears TargetParty, then throws on <c>party.Position</c> -- the party is left
    /// with its old engage behaviour and no target, and every later AI tick measures the distance to null. The prefix
    /// logs who asked (the party, once per party) and holds the party instead.</item>
    /// <item>The distance between two parties with one of them missing, or one that throws: a finalizer logs both
    /// parties once and answers "out of reach", so the one party's AI step goes on without it.</item>
    /// <item>A sweep (CampaignTicker, every 2 s): a party engaging, escorting or going around a missing or inactive party
    /// is set to hold, logged once.</item>
    /// </list>
    /// <para>These patches run on the campaign's parallel party tick (GetBestInitiativeBehavior > the distance; the AI step >
    /// SetMoveEngageParty), so on a worker nothing allocates, locks or writes shared state but the Interlocked counters and a
    /// lock-free ring: a fault is noted there as references (the parties, the exception -- objects that exist already) and the
    /// main thread's <see cref="Sweep"/> describes and logs it. A fault met on the main thread is logged at once, with its stack.</para>
    /// </summary>
    internal static class PartyAiGuard
    {
        private static int _nullEngages, _distanceFaults, _swept;
        public static int NullEngages => _nullEngages;
        public static int DistanceFaults => _distanceFaults;
        public static int Swept => _swept;

        private static readonly HashSet<string> Logged = new HashSet<string>();   // (main thread only)
        private static int _mainId = -1;

        // The faults a worker met, for the main thread to log: slot k is complete when its kind is not 0.
        private const int Ring = 64;
        private const byte KindEngage = 1, KindDistanceNull = 2, KindDistanceThrew = 3;
        private static readonly MobileParty[] RingFrom = new MobileParty[Ring], RingTo = new MobileParty[Ring];
        private static readonly Exception[] RingError = new Exception[Ring];
        private static readonly byte[] RingKind = new byte[Ring];
        private static int _ringWrite, _ringRead;

        private static bool OnMain => Environment.CurrentManagedThreadId == _mainId;

        public static void Apply(Harmony h)
        {
            _mainId = Environment.CurrentManagedThreadId;   // (the module loads on another thread than the game loop's -- 3 at load, 38 after in a test run; Sweep takes the main one each tick, and a fault before it only waits in the ring)
            try
            {
                h.Patch(AccessTools.Method(typeof(MobileParty), nameof(MobileParty.SetMoveEngageParty)),
                        prefix: new HarmonyMethod(typeof(PartyAiGuard), nameof(EngagePrefix)));
                GameplayHost.Patched.Add("MobileParty.SetMoveEngageParty (prefix, null target guard)");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add($"MobileParty.SetMoveEngageParty: {e.Message}");
            }
            try
            {
                var target = AccessTools.Method(typeof(DistanceHelper), nameof(DistanceHelper.FindClosestDistanceFromMobilePartyToMobileParty),
                    new[] { typeof(MobileParty), typeof(MobileParty), typeof(MobileParty.NavigationType), typeof(float).MakeByRefType() });
                h.Patch(target, prefix: new HarmonyMethod(typeof(PartyAiGuard), nameof(DistancePrefix)),
                        finalizer: new HarmonyMethod(typeof(PartyAiGuard), nameof(DistanceFinalizer)));
                GameplayHost.Patched.Add("DistanceHelper.FindClosestDistanceFromMobilePartyToMobileParty (null party guard)");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add($"DistanceHelper.FindClosestDistanceFromMobilePartyToMobileParty: {e.Message}");
            }
        }

        private static string Describe(MobileParty p)
        {
            if (p == null) return "null";
            try
            {
                return $"{p.Name} ({p.StringId}; active {p.IsActive}, {(p.IsBandit ? "bandit" : p.IsCaravan ? "caravan" : p.IsVillager ? "villager" : p.IsLordParty ? "lord" : p.IsMilitia ? "militia" : p.IsGarrison ? "garrison" : "other")}, " +
                       $"component {p.PartyComponent?.GetType().Name ?? "none"}, behaviour {p.DefaultBehavior}, target party {p.TargetParty?.StringId ?? "none"}, " +
                       $"army {(p.Army == null ? "none" : p.Army.LeaderParty?.StringId ?? "NO LEADER")}, settlement {p.CurrentSettlement?.StringId ?? "none"}, at {p.Position.ToVec2()})";
            }
            catch (Exception e)
            {
                return $"{p.StringId} (not describable: {e.GetType().Name})";
            }
        }

        private static void LogOnce(string key, string what, bool withStack)
        {
            if (Logged.Count > 200 || !Logged.Add(key)) return;
            Log.Info(withStack ? $"party ai guard: {what}\n{Environment.StackTrace}" : $"party ai guard: {what}");
        }

        /// <summary>A fault: logged now with its stack on the main thread; on a worker only noted (references into a ring, no allocation).</summary>
        private static void Note(byte kind, MobileParty from, MobileParty to, Exception error)
        {
            if (OnMain) { Report(kind, from, to, error, true); return; }
            int i = (Interlocked.Increment(ref _ringWrite) - 1) & (Ring - 1);
            RingFrom[i] = from;
            RingTo[i] = to;
            RingError[i] = error;
            Volatile.Write(ref RingKind[i], kind);
        }

        private static void Report(byte kind, MobileParty from, MobileParty to, Exception error, bool withStack)
        {
            switch (kind)
            {
                case KindEngage:
                    LogOnce("engage " + from?.StringId, $"{Describe(from)} told to engage no party -- held instead", withStack);
                    break;
                case KindDistanceNull:
                    LogOnce($"distance {from?.StringId} {to?.StringId}", $"distance asked from {Describe(from)} to {Describe(to)} -- out of reach", withStack);
                    break;
                case KindDistanceThrew:
                    LogOnce($"distance throws {from?.StringId} {to?.StringId}", $"distance from {Describe(from)} to {Describe(to)} threw {error?.GetType().Name}: {error?.Message} -- out of reach\n{error?.StackTrace}", withStack);
                    break;
            }
        }

        /// <summary>Main thread: logs the faults the workers noted.</summary>
        private static void Drain()
        {
            int write = Volatile.Read(ref _ringWrite);
            if (write - _ringRead > Ring) _ringRead = write - Ring;   // (more than the ring held: the oldest are lost; they were counted)
            while (_ringRead < write)
            {
                int i = _ringRead & (Ring - 1);
                byte kind = Volatile.Read(ref RingKind[i]);
                if (kind == 0) return;   // (a worker has taken the slot and not finished it: next time)
                MobileParty from = RingFrom[i], to = RingTo[i];
                Exception error = RingError[i];
                RingFrom[i] = null; RingTo[i] = null; RingError[i] = null;
                Volatile.Write(ref RingKind[i], (byte)0);
                _ringRead++;
                try { Report(kind, from, to, error, false); }
                catch (Exception) { }
            }
        }

        private static bool EngagePrefix(MobileParty __instance, MobileParty party)
        {
            if (party != null) return true;
            Interlocked.Increment(ref _nullEngages);
            Note(KindEngage, __instance, null, null);
            try { __instance?.SetMoveModeHold(); } catch (Exception) { }
            return false;
        }

        private static bool DistancePrefix(MobileParty from, MobileParty to, ref float landRatio, ref float __result)
        {
            if (from != null && to != null) return true;
            Interlocked.Increment(ref _distanceFaults);
            Note(KindDistanceNull, from, to, null);
            landRatio = 1f;
            __result = Campaign.MapDiagonal * 10f;
            return false;
        }

        private static Exception DistanceFinalizer(Exception __exception, MobileParty from, MobileParty to, ref float landRatio, ref float __result)
        {
            if (__exception == null) return null;
            Interlocked.Increment(ref _distanceFaults);
            Note(KindDistanceThrew, from, to, __exception);
            landRatio = 1f;
            __result = Campaign.MapDiagonal * 10f;
            return null;
        }

        /// <summary>CampaignTicker: parties left following, engaging or going around a party that is gone are held.</summary>
        public static void Sweep()
        {
            _mainId = Environment.CurrentManagedThreadId;
            Drain();
            foreach (MobileParty p in MobileParty.All.ToList())
            {
                if (p == null || !p.IsActive || p.IsMainParty) continue;
                AiBehavior b = p.DefaultBehavior;
                if (b != AiBehavior.EngageParty && b != AiBehavior.EscortParty && b != AiBehavior.GoAroundParty) continue;
                MobileParty t = p.TargetParty;
                if (t != null && t.IsActive) continue;
                _swept++;
                if (Logged.Count <= 200 && Logged.Add("sweep " + p.StringId))
                    Log.Info($"party ai guard: {Describe(p)} was set to {b} a party that is {(t == null ? "missing" : $"gone ({t.StringId})")} -- held");
                try { p.SetMoveModeHold(); } catch (Exception) { }
            }
        }
    }
}
