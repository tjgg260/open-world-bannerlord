using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Sieges
{
    /// <summary>Registration hooks for in-place sieges (called from SubModule).</summary>
    public static class SiegeModule
    {
        public static void OnSubModuleLoad()
        {
            NavWalkDepthPatch.Apply();   // ladder queues' navmesh walks overflowed the stack on the world navmesh
            // Harmony comes from the Bannerlord.Harmony module; without it (a launch that leaves it out) sieges run
            // unscoped and the campaign's siege missions open natively, rather than the module failing to load.
            try
            {
                SiegeScope.Patch();
                if (SiegeScope.Harmony != null) SiegePatches.Apply(SiegeScope.Harmony);
                if (SiegeScope.Harmony != null) Breach.WallBreaches.Patch(SiegeScope.Harmony);   // stones on walls (siege_wall_damage)
            }
            catch (System.Exception e) { Log.Info($"sieges: no Harmony ({e.GetType().Name}: {e.Message}); siege scoping and in-place siege missions off"); }
        }

        /// <summary>The open world's mission (SubModule calls this only for it).</summary>
        public static void OnMissionBehaviorInitialize(Mission mission)
        {
            if (mission.SceneName == null || !mission.SceneName.StartsWith("cwe_")) return;
            if (AutoTest.Enabled) TestSettings();
            mission.AddMissionBehavior(new CampaignAssault());
            mission.AddMissionBehavior(new LordsHallFight());
            mission.AddMissionBehavior(new DefendFromInside());   // an enemy storms a friendly town the player is in (siege_defend_from_inside)
            mission.AddMissionBehavior(new SiegeCampVisible());   // the besiegers' camp out of bowshot (siege_camp_visible)
            mission.AddMissionBehavior(new SiegeAlarm());
            mission.AddMissionBehavior(new Battle.BattleSummary());   // R-146: no battle summary: the captain reports (battle_summary_in_world)
            mission.AddMissionBehavior(new SiegeByWord());   // R-146: the siege started, ordered and lifted by talking to the captain (siege_by_dialogue)   // R-146: a town that sees a hostile host rings its bell and shuts its gates (siege_alarm)
            mission.AddMissionBehavior(new SiegeInfiltration());   // over the walls at night in the player's siege (siege_infiltration)
            mission.AddMissionBehavior(new Breach.BreachPlanner());   // Ctrl+K in the siege camp (siege_breach_points)
            if (AutoTest.Enabled && System.Array.IndexOf(AutoTest.Arguments, "siegespike") >= 0)
            {
                mission.AddMissionBehavior(new SiegeSpike());
            }
            if (AutoTest.Enabled && System.Array.IndexOf(AutoTest.Arguments, "siegecampaign") >= 0)
            {
                mission.AddMissionBehavior(new SiegeCampaignTest());
            }
        }

        /// <summary>Round 3 (not yet run): siege settings for one test run from its arguments, without touching
        /// battle_settings.txt -- raise&lt;N&gt; (siege_ladder_raise_after, 0 = native),
        /// hold&lt;N&gt;, stall&lt;N&gt;, limit&lt;N&gt; (seconds), queue:field=value/field=value (siege_ladder_queue).</summary>
        private static void TestSettings()
        {
            foreach (string a in AutoTest.Arguments)
            {
                foreach ((string prefix, string key) in new[] { ("raise", "siege_ladder_raise_after"), ("hold", "siege_hold_seconds"),
                                                              ("stall", "siege_stall_seconds"), ("limit", "siege_time_limit") })
                {
                    if (a.StartsWith(prefix) && int.TryParse(a.Substring(prefix.Length), out int v))
                    {
                        BattleSettings.Override(key, v.ToString());
                        Log.Info($"sieges: test setting {key}={v}");
                    }
                }
                if (a.StartsWith("queue:")) BattleSettings.Override("siege_ladder_queue", a.Substring(6).Replace('/', ','));
                // Breach points and walls (Breach/BreachTest): the test's flags switch their slices on for the run.
                string bkey = a == "breachprobe" || a == "breachplan" || a.StartsWith("ladderat") ? "siege_breach_points"
                    : a == "breachtower" ? "siege_breach_towers" : a == "walls0" ? "siege_breachable_walls" : a.StartsWith("wallhp") || a.StartsWith("wallhit") ? "siege_wall_damage" : null;
                if (bkey != null)
                {
                    BattleSettings.Override(bkey, "1");
                    if (a == "breachtower") BattleSettings.Override("siege_breach_points", "1");
                    Log.Info($"sieges: test setting {bkey}=1 ({a})");
                }
                if (a.StartsWith("wallhp") && int.TryParse(a.Substring(6), out int hp)) BattleSettings.Override("siege_wall_hit_points", hp.ToString());
            }
        }

        /// <summary>A siege fight of the player's is on in place (the walls or the lord's hall): the open world's player
        /// fight (OpenWorldCampaignContext.InPlayerFight).</summary>
        public static bool FightRunning => CampaignAssault.Running || LordsHallFight.Running;
    }
}
