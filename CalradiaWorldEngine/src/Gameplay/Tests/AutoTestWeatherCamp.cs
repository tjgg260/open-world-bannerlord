using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Camp;
using CalradiaWorldEngine.Gameplay.Pacing;
using CalradiaWorldEngine.Gameplay.Survival;
using CalradiaWorldEngine.Gameplay.Weather;
using CalradiaWorldEngine.Gameplay.World;
using TaleWorlds.CampaignSystem;
using static TaleWorlds.CampaignSystem.ComponentInterfaces.MapWeatherModel;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        private static float PartySpeed()
        {
            var m = Campaign.Current.Models.PartySpeedCalculatingModel;
            return m.CalculateFinalSpeed(MobileParty.MainParty, m.CalculateBaseSpeed(MobileParty.MainParty)).ResultNumber;
        }

        /// <summary>The player's column out in open country, away from the start town's walls.</summary>
        private IEnumerable<float> OutInTheField(int men, float mounted)
        {
            GoHome();
            yield return 2f;
            MobileParty.MainParty.MemberRoster.RemoveIf(e => e.Character != CharacterObject.PlayerCharacter && !e.Character.IsHero);
            FillParty(MobileParty.MainParty, men, mounted);
            Settlement town = Settlement.All.Where(s => s.IsTown).OrderBy(s => (s.Position.ToVec2() - MobileParty.MainParty.Position.ToVec2()).LengthSquared).First();
            if (Settlements.SettlementPresence.Instance != null && Settlements.SettlementPresence.Instance.GateOf(town, out Vec2 c, out Vec2 g))
            {
                _world.MainAgent.TeleportToPosition(Ground(g + (g - c).Normalized() * 350f));
            }
            yield return 15f;
        }

        /// <summary>
        /// play:weather (weather_effects on for the run; "weatherlive" in the launch arguments also runs the live rain,
        /// which rides the E1 weather rebuild, spike S5): mud slows the party (and lingers after the rain), fog shortens
        /// spotting, the live director's mapping from the campaign's weather.
        /// </summary>
        private IEnumerable<float> WeatherTest()
        {
            BattleSettings.Override("weather_effects", "1");
            Check(GameplayHost.Patched.Any(p => p.Contains("CalculateFinalSpeed")) && GameplayHost.Patched.Any(p => p.Contains("GetPartySpottingRange")), "speed and spotting postfixes applied");
            foreach (float w in OutInTheField(20, 0f)) yield return w;
            try
            {
                WeatherEffects.ForcedEvent = WeatherEvent.Clear;
                float dry = PartySpeed();
                WeatherEffects.ForcedEvent = WeatherEvent.HeavyRain;
                float wet = PartySpeed();
                WeatherEffects.MudPenalty(MobileParty.MainParty, out string why);
                Check(wet < dry * 0.95f, $"heavy rain: speed {dry:F2} -> {wet:F2} ({why}); light mud {WeatherEffects.LightMud:P0}, deep {WeatherEffects.DeepMud:P0}, halved on roads, forest and steppe");
                WeatherEffects.ForcedEvent = WeatherEvent.Clear;
                Check(WeatherEffects.Mud(MobileParty.MainParty) == 2 && PartySpeed() < dry * 0.95f, "the rain stopped, the mud stays (deep for a day)");
                WeatherEffects.ForcedFog = 0f;
                var vis = Campaign.Current.Models.MapVisibilityModel;
                float clear = vis.GetPartySpottingRange(MobileParty.MainParty).ResultNumber;
                WeatherEffects.ForcedFog = 0.8f;
                float fog = vis.GetPartySpottingRange(MobileParty.MainParty).ResultNumber;
                Check(fog < clear * 0.7f, $"fog 0.8: spotting range {clear:F1} -> {fog:F1} map units");
                Record($"  fog by the rules at the player now: {(WeatherEffects.FogAt(MobileParty.MainParty.Position.ToVec2())):F2} ({CampaignTime.Now.GetSeasonOfYear}, hour {Darkness.Sky.Hour:F1}); dark {Darkness.IsDark}");
            }
            finally
            {
                WeatherEffects.ForcedEvent = null;
                WeatherEffects.ForcedFog = -1f;
            }
            var (k1, d1) = WeatherDirector.Target(WeatherEvent.HeavyRain);
            var (k2, d2) = WeatherDirector.Target(WeatherEvent.Blizzard);
            var (k3, _) = WeatherDirector.Target(WeatherEvent.LightRain);
            Check(k1 == WorldWeather.Kind.Rain && d1 > 0.5f && k2 == WorldWeather.Kind.Snow && k3 == WorldWeather.Kind.Clear, "live weather: heavy rain rains, a blizzard snows, light rain (wet ground) does not");
            WeatherDirector live = _world.GetMissionBehavior<WeatherDirector>();
            if (AutoTest.Arguments.Contains("weatherlive") && live != null)
            {
                BattleSettings.Override("weather_live", "1");
                WeatherEffects.ForcedEvent = WeatherEvent.HeavyRain;
                _collectFrames = true;
                _frames.Clear();
                yield return 30f;
                Check(WorldWeather.Current == WorldWeather.Kind.Rain && live.Density > 0.2f, $"rain at the player: {WorldWeather.Current} {live.Density:F2} (rebuilds {live.Rebuilds}); worst frame {(_frames.Count > 0 ? _frames.Max() : 0f):F0} ms");
                WeatherEffects.ForcedEvent = WeatherEvent.Clear;
                yield return 50f;
                Check(WorldWeather.Current == WorldWeather.Kind.Clear || live.Density < 0.15f, $"the rain fades: {WorldWeather.Current} {live.Density:F2}");
                _collectFrames = false;
                WeatherEffects.ForcedEvent = null;
                BattleSettings.Override("weather_live", "0");
            }
            else Record("  (live rain not run: add \"weatherlive\" to the launch once spike S5 has confirmed the weather rebuild)");
            GoHome();
        }

        /// <summary>play:camp (camp_pitch on for the run): the camp laid out around the player with 40 men -- tents of the
        /// culture, fires, bedrolls, sentries, the men at their places -- and packed away when the camp breaks.</summary>
        private IEnumerable<float> CampTest()
        {
            Pin("camp_pitch", TurnOn("camp_pitch"));   // (camp_off holds it off: the rest starts, nothing is pitched)
            PlayerCamp camp = _world.GetMissionBehavior<PlayerCamp>();
            Check(camp != null, "the camp behaviour is in the world");
            if (camp == null) yield break;
            foreach (float w in OutInTheField(40, 0.2f)) yield return w;
            int column = Party.PartyPresence.Instance?.PlayerShown ?? 0;
            // "campshots": a look from inside before, 20 s after pitching and after breaking (light_native_probes' relight check).
            bool shots = System.Array.IndexOf(AutoTest.Arguments, "campshots") >= 0;
            if (shots) { SaveLoadShot("ride_camp_before"); yield return 3f; }
            string refused = CampRest.TryRest();
            yield return 4f;
            Check(refused == null && camp.Pitched, $"camp made ({refused ?? "rest started"}): {camp.LastLayout}");
            Check(camp.Props > 0 && camp.PropsQueued == 0 && camp.Fires > 0 && (camp.Tents > 0 || PlayerCamp.TentsOf(Hero.MainHero.Culture?.StringId).Length == 0),
                  $"{camp.Props} props in place ({camp.Tents} tents of {Hero.MainHero.Culture?.Name}, {camp.Fires} fires), none left queued");
            Check(camp.Sentries >= 2 || column < 2, $"{camp.Sentries} sentries out, {camp.MenPlaced} of the {column} men in the column at their places");
            yield return 8f;
            if (shots) { yield return 12f; SaveLoadShot("ride_camp_pitched"); yield return 3f; }
            CampRest.BreakCamp("You break camp (test).");
            yield return 4f;
            if (shots) { yield return 16f; SaveLoadShot("ride_camp_broken"); yield return 3f; }
            Check(!camp.Pitched && camp.Props == 0 && Campaign.Current.CurrentMenuContext == null, $"camp struck: {camp.Props} props left, menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}");
            GoHome();
        }

        /// <summary>play:survival (fatigue on for the run): 12 h of march tire the men and slow the party; a night in camp
        /// clears it; thirst makes it worse; winter horses eat grain or lose condition; foragers bring food; the horse gets
        /// blown at a gallop and gets its wind back.</summary>
        private IEnumerable<float> SurvivalTest()
        {
            BattleSettings.Override("fatigue", "1");
            SurvivalBehavior s = SurvivalBehavior.Instance;
            Check(s != null && GameplayHost.Patched.Any(p => p.Contains("GetEffectivePartyMorale")), "the survival behaviour is in the campaign, the morale postfix applied");
            if (s == null) yield break;
            foreach (float w in OutInTheField(30, 0.5f)) yield return w;
            s.Reset();
            float speed0 = PartySpeed(), morale0 = Campaign.Current.Models.PartyMoraleModel.GetEffectivePartyMorale(MobileParty.MainParty).ResultNumber;
            s.Hour(true, null, 12f);
            float speed1 = PartySpeed(), morale1 = Campaign.Current.Models.PartyMoraleModel.GetEffectivePartyMorale(MobileParty.MainParty).ResultNumber;
            Check(s.Fatigue > 60f && speed1 < speed0 * 0.9f && morale1 < morale0, $"12 h of march: fatigue {s.Fatigue:F0} ({SurvivalBehavior.Word(s.Fatigue)}), speed {speed0:F2} -> {speed1:F2}, morale {morale0:F0} -> {morale1:F0}; {s.LastHour}");
            // A night in camp (the real rest: hourly ticks during the wait).
            float before = s.Fatigue;
            CampaignTime t0 = CampaignTime.Now;
            string refused = CampRest.TryRest();
            for (int i = 0; i < 240 && (CampaignTime.Now - t0).ToHours < 8.5 && Campaign.Current.CurrentMenuContext?.GameMenu?.StringId == CampRest.CampMenu; i++) yield return 0.5f;
            double rested = (CampaignTime.Now - t0).ToHours;
            if (Campaign.Current.CurrentMenuContext?.GameMenu?.StringId == CampRest.CampMenu) CampRest.BreakCamp("You break camp (test).");
            yield return 2f;
            Check(refused == null && s.Fatigue < before - 50f, $"a night in camp ({rested:F1} h): fatigue {before:F0} -> {s.Fatigue:F0}");
            // Thirst.
            s.Reset(0f, 0f);
            s.Hour(true, null, 1f);
            float fresh = s.Fatigue;
            s.Reset(0f, 20f);
            s.Hour(true, null, 1f);
            Check(s.Fatigue > fresh * 1.4f, $"thirst: an hour's march {fresh:F1} with water, {s.Fatigue:F1} after 20 h without");
            // Fodder.
            s.Reset();
            var p = MobileParty.MainParty;
            int grain = p.ItemRoster.GetItemNumber(DefaultItems.Grain);
            if (grain > 0) p.ItemRoster.AddToCounts(DefaultItems.Grain, -grain);
            int mounts = SurvivalBehavior.Mounts(p);
            s.Fodder(CampaignTime.Seasons.Winter, TerrainType.Plain);
            int short1 = s.FodderDays;
            float hungry = PartySpeed();
            p.ItemRoster.AddToCounts(DefaultItems.Grain, 20);
            int eaten0 = s.GrainEaten;
            s.Fodder(CampaignTime.Seasons.Winter, TerrainType.Plain);
            int eaten = s.GrainEaten - eaten0;
            s.Fodder(CampaignTime.Seasons.Summer, TerrainType.Plain);
            Check(mounts > 0 && short1 == 1 && eaten == (mounts + 5) / 6 && s.GrainEaten - eaten0 == eaten, $"fodder: {mounts} mounts; winter without grain {short1} day short (speed {hungry:F2}), with grain {eaten} eaten; summer grazing eats none");
            // Foraging in camp.
            s.Reset();
            s.SetForaging(true);
            int food0 = p.ItemRoster.GetItemNumber(DefaultItems.Grain) + p.ItemRoster.GetItemNumber(DefaultItems.Meat);
            s.Hour(false, "camp", 8f);
            int food1 = p.ItemRoster.GetItemNumber(DefaultItems.Grain) + p.ItemRoster.GetItemNumber(DefaultItems.Meat);
            s.SetForaging(false);
            Check(s.FoodForaged > 0 && food1 > food0, $"foragers: {s.FoodForaged} food in 8 camp hours ({food0} -> {food1}), fatigue {s.Fatigue:F0}");
            // The horse's wind.
            HorseWind wind = _world.GetMissionBehavior<HorseWind>();
            if (wind != null)
            {
                int blown0 = wind.TimesBlown;
                float secs = 0f;
                for (; secs < 300f && !wind.Blown; secs += 0.5f) wind.Exert(0.5f, 13f);
                bool blown = wind.Blown;
                float back = 0f;
                for (; back < 300f && wind.Blown; back += 0.5f) wind.Exert(0.5f, 1f);
                Check(blown && wind.TimesBlown == blown0 + 1 && !wind.Blown, $"a gallop at 13 m/s blows the horse in {secs:F0} s; walking, it has its wind back in {back:F0} s");
            }
            s.Reset();
            GoHome();
        }
    }
}
