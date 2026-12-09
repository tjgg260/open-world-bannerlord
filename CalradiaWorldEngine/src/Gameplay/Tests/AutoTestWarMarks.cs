using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.WarMarks;
using CalradiaWorldEngine.Gameplay.WorldMap;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:warmarks (battle_settings war_marks on for the run):
        /// <list type="number">
        /// <item>a village through a raid's states by hand (native ChangeVillageStateAction, its hit points set):
        /// fires per chunk while being raided, ruins when looted, scaffolds while rebuilding, nothing once normal;</item>
        /// <item>an in-place fight that leaves a battle site; its corpses stay while the player is there, the posed dead and
        /// crows come after walking away and back; the dead turn to graves; leaving tears the site down;</item>
        /// <item>a sacked town recorded: rubble, broken carts, smoke, ashes and dropped weapons in its centre;</item>
        /// <item>the process memory over the passes.</item>
        /// </list>
        /// </summary>
        private IEnumerable<float> WarMarksTest()
        {
            BattleSettings.Override("war_marks", "1");
            BattleSites sites = _world.GetMissionBehavior<BattleSites>();
            VillageScars villages = _world.GetMissionBehavior<VillageScars>();
            TownScars towns = _world.GetMissionBehavior<TownScars>();
            Check(sites != null && villages != null && towns != null && TownScarsBehavior.Instance != null, "war marks behaviours in the world and the campaign");
            Check(GameplayHost.Patched.Any(p => p.Contains("BattleWreckageCampaignBehavior")), "the battle-site postfix applied");
            if (sites == null || villages == null || towns == null) yield break;
            long mem0 = Process.GetCurrentProcess().WorkingSet64;
            WorldPlaces.Load(_world.SceneName);

            // ------------------------------------------------------------ 1. a village's raid, by hand
            GoHome();
            yield return 2f;
            Vec2 here = _world.MainAgent.Position.AsVec2;
            Place vp = WorldPlaces.All.Where(p => p.Settlement?.Village != null && p.Settlement.Village.VillageState == Village.VillageStates.Normal)
                .OrderBy(p => (p.Centre - here).LengthSquared).FirstOrDefault();
            MobileParty raider = MobileParty.All.FirstOrDefault(p => p.IsActive && p.IsBandit);
            if (vp != null && raider != null)
            {
                Settlement v = vp.Settlement;
                var hp = AccessTools.Property(typeof(Settlement), nameof(Settlement.SettlementHitPoints));
                float hp0 = v.SettlementHitPoints;
                _world.MainAgent.TeleportToPosition(Ground(vp.Centre + new Vec2(60f, 0f)));
                yield return 5f;
                // (vc2_raids=1 is shipped: near the player RaidPresence burns a raided village house by house and the scars step aside,
                // VillageScars.PhaseOf -> None. The scars' own burning phase is what this step tests, so the switch is off for it, and
                // put back for the second check. O2 20261115_230228 and O5 20261116_060815 failed here with no scar at all.)
                string vc2 = BattleSettings.Raw("vc2_raids");
                BattleSettings.Override("vc2_raids", "0");
                ChangeVillageStateAction.ApplyBySettingToBeingRaided(v, raider);
                hp.SetValue(v, 0.7f);
                yield return 3f;
                var scar = villages.Of(v);
                Check(scar != null && scar.Phase == VillageScars.Phase.Burning && scar.Fires == 6, $"{v.Name} being raided at 0.70 (vc2_raids off): {scar?.Fires} fires (one per 0.05 chunk), {scar?.Props.Count} pieces with the smoke");
                BattleSettings.Override("vc2_raids", vc2);
                yield return 3f;
                bool presence = CalradiaWorldEngine.Gameplay.Raids.RaidPresence.Enabled;
                var scar2 = villages.Of(v);
                Check(presence ? scar2 == null : scar2 != null && scar2.Phase == VillageScars.Phase.Burning,
                      $"{v.Name} being raided with vc2_raids as launched ({vc2 ?? "unset"}): {(presence ? "RaidPresence burns it and the scar steps aside" : "the scars burn it")} (scar phase {scar2?.Phase.ToString() ?? "none"})");
                ChangeVillageStateAction.ApplyBySettingToLooted(v, raider);
                hp.SetValue(v, 0.05f);
                yield return 3f;
                scar = villages.Of(v);
                Check(scar != null && scar.Phase == VillageScars.Phase.Ruins && scar.Props.Count > 0, $"looted at 0.05: ruins, {scar?.Props.Count} burnt pieces, {scar?.Charred.Count} houses charred");
                if (BattleSettings.AftermathLivestock && BattleSettings.PbAssets)
                    Check(scar != null && scar.Carcasses > 0, $"R-143 aftermath_livestock: {scar?.Carcasses} carcasses in the ruins of {v.Name} ({v.Village?.VillageType?.StringId}: " +
                          $"{CalradiaWorldEngine.Gameplay.Aftermath.AftermathRules.RaidedLivestock(v.Village?.VillageType?.StringId, 0.05f, 0).Count} wanted, the rest refused by the ground; {CalradiaWorldEngine.Gameplay.Aftermath.AftermathGround.Refused} refusals so far)");
                hp.SetValue(v, 0.5f);
                yield return 3f;
                scar = villages.Of(v);
                Check(scar != null && scar.Phase == VillageScars.Phase.Rebuilding && scar.Props.Count > 0, $"rebuilding at 0.50: {scar?.Props.Count} scaffolds and timber");
                hp.SetValue(v, 1f);
                ChangeVillageStateAction.ApplyBySettingToNormal(v);
                yield return 3f;
                Check(villages.Of(v) == null, $"normal again: nothing left ({villages.PropsShown} pieces near)");
                hp.SetValue(v, hp0);
            }
            else Fail($"no village ({vp?.Id}) or no bandit party to stand in as raider");

            // ------------------------------------------------------------ 2. a battle site
            foreach (float w in Settle()) yield return w;
            GoHome();
            yield return 2f;
            MobileParty.MainParty.MemberRoster.RemoveIf(e => e.Character != CharacterObject.PlayerCharacter && !e.Character.IsHero);
            FillParty(MobileParty.MainParty, 25, 0f);
            // Where the native rules let a site be: dry land, 10 map units from any settlement and 20 from another site (a
            // fight 400 m off a town's gate is within 10 of it, and an older site near home blocked one: integration run
            // 20261018_083933 left none).
            Vec2 home = MobileParty.MainParty.Position.ToVec2();
            Vec2? field = null;
            for (float r = 14f; r <= 60f && field == null; r += 4f)
                for (int k = 0; k < 24 && field == null; k++)
                {
                    float ang = k * MathF.TwoPI / 24f;
                    Vec2 c = home + new Vec2(MathF.Cos(ang), MathF.Sin(ang)) * r;
                    var cv = new CampaignVec2(c, true);
                    if (!cv.Face.IsValid()) continue;
                    string terrain = Campaign.Current.MapSceneWrapper.GetTerrainTypeAtPosition(in cv).ToString();
                    if (terrain.Contains("River") || terrain.Contains("Water") || terrain.Contains("Lake") || terrain.Contains("Sea") || terrain.Contains("Bridge")) continue;
                    if (Settlement.All.Any(x => (x.Position.ToVec2() - c).Length < 12f)) continue;
                    if (Campaign.Current.Wreckages.Any(x => (x.Position.ToVec2() - c).Length < 22f)) continue;
                    field = c;
                }
            if (field != null)
            {
                for (int w = 0; w < 30 && _world.MainAgent == null; w++) yield return 0.5f;   // (the clearing fight may have downed the player: back on their feet in 6 s)
                if (_world.MainAgent == null) { Fail("no player agent after the clearing fight"); yield break; }
                _world.MainAgent.TeleportToPosition(Ground(LivingWorld.MapToScene(field.Value)));
                Record($"  the field: {(field.Value - home).Length:F0} map units from home, clear of settlements and older sites");
            }
            else Record("  no field clear of settlements and older sites within 60 map units of home");
            yield return 12f;
            MobileParty bandits = BringBandits(14);
            int wrecks0 = Campaign.Current.Wreckages.Count, made0 = BattleSites.PlayerSitesMade;
            if (bandits != null)
            {
                foreach (float w in FightBandits(bandits, false)) yield return w;
                // Other parties' battles leave sites while this one is fought (6 new in a minute, one 19.9 map units off,
                // integration run 20261018_095541): the field is cleared again before the encounter closes the battle.
                if (field != null) Record($"  older sites cleared off the field: {BattleSites.ClearAround(field.Value, 22f)}");
                var seen = new List<string>();
                foreach (float w in DriveEncounter(() => PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null && WorldRunning(), seen)) yield return w;
                // The encounter can close between two of the player's battles (a defeat, then a new fight: 23:11:08 and 23:11:19 in
                // run 20261116_232114). The site is made when the player's battle ends and its results close (23:11:58 there), so wait
                // for it, up to 90 s, before the check.
                for (int i = 0; i < 180 && BattleSites.PlayerSitesMade <= made0; i++) yield return 0.5f;
            }
            Check(BattleSites.PlayerSitesMade > made0 && Campaign.Current.Wreckages.Count > wrecks0, $"the player's battle left a site ({Campaign.Current.Wreckages.Count - wrecks0} new; native rules: caps, spacing, lifetimes)");
            var site = Campaign.Current.Wreckages.LastOrDefault();
            if (site != null && BattleSites.PlayerSitesMade > made0)
            {
                Vec2 centre = LivingWorld.MapToScene(site.Position.ToVec2());
                yield return 3f;
                Check(sites.BodiesShown == 0, $"while you stand on the field its real corpses stay ({sites.BodiesShown} posed dead)");
                _world.MainAgent.TeleportToPosition(Ground(centre + new Vec2(BattleSites.HideMetres + 100f, 0f)));
                yield return 4f;
                long memSite0 = Process.GetCurrentProcess().PrivateMemorySize64;
                _world.MainAgent.TeleportToPosition(Ground(centre + new Vec2(60f, 0f)));
                for (int i = 0; i < 20 && sites.BodiesShown == 0; i++) yield return 0.5f;
                yield return 4f;
                var s = sites.Sites.FirstOrDefault(x => x.Wreckage == site);
                Check(s != null && s.Bodies.Count > 0 && s.Crows > 0, $"the battle site from 60 m: {s?.Bodies.Count} dead posed, {s?.Crows} crows, {s?.Props.Count} props (died rosters: {site.TotalNumberOfDiedInBattle})");
                if (s != null && s.Bodies.Count > 0)
                    Record($"  R-143 cost: private memory {(Process.GetCurrentProcess().PrivateMemorySize64 - memSite0) / 1024 / Math.Max(1, s.Bodies.Count + s.Props.Count)} KB a piece over {s.Bodies.Count} posed and {s.Props.Count} props (the site's whole build)");
                if (s != null && BattleSettings.AftermathLootSacks && BattleSettings.PbAssets)
                    Check(site.TotalNumberOfDiedInBattle < CalradiaWorldEngine.Gameplay.Aftermath.AftermathRules.SackMinDead || s.Sacks > 0,
                          $"R-143 aftermath_loot_sacks: {s.Sacks} sacks by the heaps ({site.TotalNumberOfDiedInBattle} died; {BattleSites.PiecesRefused} pieces refused by the ground)");
                if (s != null)
                {
                    sites.ToGraves(s);
                    for (int i = 0; i < 20 && s.Pending.Count > 0; i++) yield return 0.5f;
                    Check(s.Graves && s.Bodies.Count == 0 && s.Props.Count > 0, $"buried: {s.Props.Count} grave pieces (stone piles with a marker), no dead left");
                }
                _world.MainAgent.TeleportToPosition(Ground(centre + new Vec2(BattleSites.HideMetres + 150f, 0f)));
                yield return 3f;
                Check(!sites.Sites.Any(x => x.Wreckage == site), "walking away tears the site down");
            }

            // ------------------------------------------------------------ 3. a sacked town
            foreach (float w in Settle()) yield return w;
            Place tp = WorldPlaces.All.Where(p => p.Kind == "town").OrderBy(p => (p.Centre - _world.MainAgent.Position.AsVec2).LengthSquared).FirstOrDefault();
            if (tp != null)
            {
                TownScarsBehavior.Instance.Record(tp.Settlement, SiegeAftermathAction.SiegeAftermath.Devastate);
                _world.MainAgent.TeleportToPosition(Ground(tp.Centre));
                for (int i = 0; i < 10 && towns.PropsShown == 0; i++) yield return 1f;
                Check(towns.PropsShown > 0, $"{tp.Settlement.Name} devastated today: {towns.PropsShown} pieces of rubble, carts, smoke, ashes and weapons in its centre");
                TownScarsBehavior.Instance.Forget(tp.Settlement);
                yield return 3f;
                Check(towns.PropsShown == 0, "forgotten: cleared");
            }
            long mem1 = Process.GetCurrentProcess().WorkingSet64;
            Record($"  memory: working set {mem0 / 1048576} -> {mem1 / 1048576} MB over the passes");
            GoHome();
        }
    }
}
