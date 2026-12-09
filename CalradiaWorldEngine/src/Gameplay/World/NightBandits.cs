using System;
using System.Collections.Generic;
using HarmonyLib;
using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// Longer real nights (CampaignNight) must not flood the map with bandits. Native spawns them only at night:
    /// BanditSpawnCampaignBehavior.HourlyTickClan, every night hour, for each bandit clan:
    ///   looters:  SpawnLooters(clan, 0.07)              -> RoundRandomized((looter limit - parties) * 0.07) new parties
    ///   bandits:  SpawnBanditsAroundHideout(clan, 0.1)  -> RoundRandomized((hideouts * max per hideout - parties) * 0.1)
    /// a refill toward a cap over Native's 4 night hours. No game model carries those ratios (BanditDensityModel only
    /// sets the caps), so a Harmony prefix replaces HourlyTickClan with the same body with each ratio x 4 h / tonight's
    /// length (civil dusk to dawn): the day's refill stays Native's. The whole method is replaced (not the two private
    /// spawners, which the JIT may inline into it). Daily counts (parties spawned per night, night length, scale) are
    /// logged and kept for the soak test. battle_settings night_bandit_rescale (default 1), only with night_follows_sun=1.
    /// </summary>
    internal static class NightBandits
    {
        private const float NativeNightHours = 4f;

        private static bool _applied;
        private static Action<BanditSpawnCampaignBehavior, Clan, float, bool> _spawnLooters;
        private static Action<BanditSpawnCampaignBehavior, Clan, float> _spawnBandits;
        private static Func<BanditSpawnCampaignBehavior, Clan, bool> _isBanditFaction;

        private static int _day = -1, _looters, _bandits, _hours;
        private static float _scale = 1f;
        /// <summary>One line per finished game day: "day N: night X h (scale S): looter parties L, bandit parties B over H night hours".</summary>
        public static readonly List<string> Days = new List<string>();

        public static bool On => BattleSettings.NightFollowsSun && BattleSettings.NightBanditRescale;
        /// <summary>Tests (dn:soak): count the nightly spawns even with rescaling off, at scale 1 -- Native's own numbers
        /// for the baseline run (night_follows_sun=0).</summary>
        public static bool Counting;

        public static void Apply()
        {
            if (_applied || GameplayHost.Harmony == null) return;
            _applied = true;
            try
            {
                Type t = typeof(BanditSpawnCampaignBehavior);
                _spawnLooters = AccessTools.MethodDelegate<Action<BanditSpawnCampaignBehavior, Clan, float, bool>>(AccessTools.Method(t, "SpawnLooters"));
                _spawnBandits = AccessTools.MethodDelegate<Action<BanditSpawnCampaignBehavior, Clan, float>>(AccessTools.Method(t, "SpawnBanditsAroundHideout"));
                _isBanditFaction = AccessTools.MethodDelegate<Func<BanditSpawnCampaignBehavior, Clan, bool>>(AccessTools.Method(t, "IsBanditFaction"));
                GameplayHost.Harmony.Patch(AccessTools.Method(t, "HourlyTickClan"), prefix: new HarmonyMethod(typeof(NightBandits), nameof(HourlyTickClanPrefix)));
                GameplayHost.Patched.Add("BanditSpawnCampaignBehavior.HourlyTickClan (prefix, night bandits rescaled)");
            }
            catch (Exception e)
            {
                _spawnLooters = null;
                GameplayHost.PatchFailures.Add("night bandits: " + e.Message);
                Log.Info("night bandits: patching failed: " + e.Message);
            }
        }

        /// <summary>Spawn ratio scale for tonight: Native's 4 night hours over tonight's (civil dusk to dawn).</summary>
        public static float Scale
        {
            get
            {
                float night = 24f - (CampaignNight.DuskHour - CampaignNight.DawnHour);
                return night > 0.5f && CampaignNight.DuskHour > 0f ? Math.Min(1f, NativeNightHours / night) : 1f;
            }
        }

        private static bool HourlyTickClanPrefix(BanditSpawnCampaignBehavior __instance, Clan clan)
        {
            if ((!On && !Counting) || _spawnLooters == null) return true;
            NoteDay();
            if (!(Campaign.Current.IsNight && clan.IsBanditFaction)) return false;
            _scale = On ? Scale : 1f;
            int before = clan.WarPartyComponents.Count;
            if (FactionHelper.IsLooterFaction(clan))
            {
                _spawnLooters(__instance, clan, 0.07f * _scale, false);
                _looters += Math.Max(0, clan.WarPartyComponents.Count - before);
            }
            else if (_isBanditFaction(__instance, clan))
            {
                _spawnBandits(__instance, clan, 0.1f * _scale);
                _bandits += Math.Max(0, clan.WarPartyComponents.Count - before);
            }
            return false;
        }

        private static float _lastHour = -1f;

        /// <summary>Counts night hours and closes a day at noon (a night spans midnight).</summary>
        private static void NoteDay()
        {
            CampaignTime now = CampaignTime.Now;
            int day = (int)((now.ToHours + 12.0) / 24.0);   // days change at noon
            float hour = (float)Math.Floor(now.ToHours);
            if (hour != _lastHour)
            {
                _lastHour = hour;
                if (Campaign.Current.IsNight) _hours++;
            }
            if (_day < 0) _day = day;
            if (day == _day) return;
            float night = On ? 24f - (CampaignNight.DuskHour - CampaignNight.DawnHour) : 4f;
            string line = $"night ending day {_day}: {night:F1} h dark (spawn scale {_scale:F2}): {_looters} looter parties, {_bandits} bandit parties over {_hours} night hours " +
                          $"(Native: 4 night hours at scale 1)";
            Days.Add(line);
            Log.Info("night bandits: " + line);
            _day = day;
            _looters = _bandits = _hours = 0;
        }
    }
}
