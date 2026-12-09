using System.Linq;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// Wiring for the day/night and season work (tools/re/DAYNIGHT_SEASONS.md, roadmap turn E1). Module load: the
    /// environment probe's far-plane patch (EnvmapPatch) when envmap_far &gt; 0 or a day/night spike needs it. Open-world
    /// mission start: the AtmosphereDirector when atmo_director=1 or a "dn:" test runs, the night-light hooks with it,
    /// and the day/night spike test (DayNightTest) for "dn:..." arguments. Everything is off by default.
    /// </summary>
    public static class WorldAtmosphere
    {
        /// <summary>The "dn:..." test argument, or null.</summary>
        public static string TestMode => AutoTest.Enabled ? AutoTest.Arguments.FirstOrDefault(a => a.StartsWith("dn:")) : null;

        /// <summary>SubModule.OnSubModuleLoad.</summary>
        public static void OnSubModuleLoad()
        {
            string t = TestMode;
            EnvmapPatch.Apply(t == "dn:s2" || t == "dn:soak");
            CultureAtmospheres.Apply();   // the interpolated-atmosphere name patch (atmo_cultures)
        }

        /// <summary>SubModule.OnMissionBehaviorInitialize, open worlds only.</summary>
        public static void OnMissionBehaviorInitialize(Mission mission)
        {
            string t = TestMode;
            if (t != null) DayNightTest.Configure(t);
            if (BattleSettings.AtmosphereDirector)
            {
                mission.AddMissionBehavior(new AtmosphereDirector());
                if (BattleSettings.NightStealth) NightLight.Apply();
            }
            if (BattleSettings.SeasonPath != 0) mission.AddMissionBehavior(new SeasonDirector());   // the engine's season follows the campaign's at a rest
            if (t != null) mission.AddMissionBehavior(new DayNightTest(t));
        }

        /// <summary>CampaignTicker: whether its own curve-only day/night should stand aside.</summary>
        public static bool DirectorOwnsSky => AtmosphereDirector.Current != null;
    }
}
