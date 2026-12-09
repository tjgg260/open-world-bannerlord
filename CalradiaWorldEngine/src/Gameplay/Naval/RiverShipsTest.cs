using System;
using System.Collections.Generic;
using System.Linq;
using NavalDLC.Missions.MissionLogics;
using NavalDLC.Missions.Objects;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Naval;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// play:riverships (Gameplay/Tests/AutoTestRiverShips.cs), river_ships and embark_anywhere on for the run:
    /// 1. the lanes load (nodes, mouths, heads); a mouth-to-head route exists, and the waypoint from the open sea leads
    ///    to the river's mouth first;
    /// 2. embarking on a river bank: the ship is put on the lane, along the river;
    /// 3. the river pilot steers it along the lane for 30 s, staying in the channel; the current pushes ships;
    /// 4. a head of navigation ahead is announced;
    /// 5. an AI ship routed by the lanes keeps to the channel.
    /// </summary>
    public static class RiverShipsTest
    {
        public static IEnumerable<float> Run(Mission world, Action<bool, string> check, Action<string> record)
        {
            BattleSettings.Override("river_ships", "1");
            BattleSettings.Override("embark_anywhere", "1");
            BattleSettings.Override("embark_fleet_hours_max", "0");
            string scene = world.SceneName;
            var nodes = RiverLanes.Nodes(scene);
            check(nodes.Count > 0, $"lanes: {nodes.Count} nodes, {nodes.Count(n => n.Mouth)} mouths, {nodes.Count(n => n.HeadBridge)} heads at bridges, {nodes.Count(n => n.HeadShallow)} where the bed rises{(nodes.Count == 0 ? " -- " + RiverLanes.LastError : "")}");
            RiverShips rs = RiverShips.Instance;
            if (nodes.Count == 0 || rs == null) { check(rs != null, "RiverShips in the world"); yield break; }

            // 1. Routes: the longest mouth-to-head run.
            var heads = nodes.Where(n => n.Head).ToList();
            RiverLanes.Node head = null, mouth = null;
            List<RiverLanes.Node> best = null;
            foreach (RiverLanes.Node h in heads)
            {
                RiverLanes.Node m = RiverLanes.MouthOf(h);
                List<RiverLanes.Node> p = m != null ? RiverLanes.Path(m, h) : null;
                if (p != null && (best == null || p.Count > best.Count)) { best = p; head = h; mouth = m; }
            }
            check(best != null, $"a river route: mouth ({mouth?.At.x:F0},{mouth?.At.y:F0}) to its head ({head?.At.x:F0},{head?.At.y:F0}, {(head?.HeadBridge == true ? "a bridge" : "shallows")}) over {best?.Count} nodes");
            if (best == null) yield break;
            // The sea point: out from the mouth, with no lane node within 150 m (build 70's first try at 400 m lay 5 m from
            // another river's node 641, so Waypoint routed along that lane) and in water if any such point is.
            Vec2 seaPoint = mouth.At + mouth.Downstream * 400f;
            float seaOut = 0f;
            for (float r = 400f; r <= 3000f; r += 100f)
            {
                Vec2 q = mouth.At + mouth.Downstream * r;
                if (RiverLanes.Nearest(scene, q, 150f) != null) continue;
                if (seaOut == 0f) { seaPoint = q; seaOut = r; }
                if (WorldWater.DepthAt(world.Scene, q) >= NavalShore.MinDepth) { seaPoint = q; seaOut = r; break; }
            }
            record($"  the sea point {seaOut:F0} m out from the mouth ({seaPoint.x:F0},{seaPoint.y:F0}), depth {WorldWater.DepthAt(world.Scene, seaPoint):F1} m" +
                   (seaOut == 0f ? "; every point to 3 km has a lane node within 150 m" : ""));
            Vec2 wp = RiverLanes.Waypoint(scene, seaPoint, head.At);
            check((wp - mouth.At).Length < 5f, $"from the sea, ships head for the mouth first (waypoint {(wp - mouth.At).Length:F0} m from it)");

            // 2. Embark on a bank of that river, a third of the way up.
            RiverLanes.Node mid = best[best.Count / 3];
            if (!NavalShore.FindLand(world.Scene, mid.At, mid.Width * 0.5f + 60f, out Vec3 bank, out _)) { check(false, "dry bank by the river"); yield break; }
            if (MobileParty.MainParty.IsCurrentlyAtSea) ShoreLaunch.Instance?.GoAshore(false, out _);
            if (MobileParty.MainParty.Ships.Count == 0)
                ChangeShipOwnerAction.ApplyByProduction(PartyBase.MainParty, new Ship(MBObjectManager.Instance.GetObject<ShipHull>("northern_light_ship")));
            if (MobileParty.MainParty.MemberRoster.TotalHealthyCount < 20) MobileParty.MainParty.MemberRoster.AddToCounts(CharacterObject.PlayerCharacter.Culture.BasicTroop, 20);
            MobileParty.MainParty.Anchor.ResetPosition();
            world.MainAgent.TeleportToPosition(bank);
            yield return 5f;
            string why = "no ShoreLaunch";
            bool launched = ShoreLaunch.Instance != null && ShoreLaunch.Instance.Launch(out why);
            record($"  launch on the bank: {launched} ({why})");
            yield return 3f;
            MissionShip ship = ShoreLaunch.Instance?.Boarded;
            RiverLanes.Node on = ship != null ? RiverLanes.On(scene, ship.GlobalFrame.origin.AsVec2) : null;
            float along = ship != null && on != null ? Math.Abs(Vec2.DotProduct(ship.GlobalFrame.rotation.f.AsVec2.Normalized(), on.Downstream)) : 0f;
            check(ship != null && on != null && along > 0.8f, $"embarked on the river bank: {ShoreLaunch.Instance?.LastReport}; on the lane {on != null}, along the river {along:F2}");
            if (ship == null) yield break;

            // 3. The pilot, and the current.
            Vec2 start = ship.GlobalFrame.origin.AsVec2;
            int pushed0 = rs.Pushed;
            string refused = rs.StartPilot();
            check(refused == null && rs.Piloting, $"the river pilot takes the helm{(refused != null ? ": " + refused : "")}");
            float worst = 0f;
            for (int i = 0; i < 60 && rs.Piloting; i++)
            {
                yield return 0.5f;
                RiverLanes.Node n = RiverLanes.Nearest(scene, ship.GlobalFrame.origin.AsVec2, 300f);
                if (n != null) worst = Math.Max(worst, (n.At - ship.GlobalFrame.origin.AsVec2).Length - n.Width * 0.5f);
            }
            float moved = (ship.GlobalFrame.origin.AsVec2 - start).Length;
            check(moved > 25f && worst < 20f, $"piloted {moved:F0} m in 30 s ({rs.PilotWaypoints} waypoints), at worst {Math.Max(0f, worst):F0} m outside the channel; the current pushed {rs.Pushed - pushed0} times (drift {rs.LastDrift:F1} m/s)");
            if (rs.Piloting) rs.StopPilot("test over");
            check(rs.OnRiver && world.Scene.GetWaterStrength() <= RiverShips.RiverWaterStrength + 0.01f, $"on the river the water is calm (strength {world.Scene.GetWaterStrength():F2})");

            // 4. A head of navigation ahead.
            int warn0 = rs.HeadWarnings;
            RiverLanes.Node before = best.Count > 6 ? best[best.Count - 5] : best[0];
            MatrixFrame f = ship.GlobalFrame;
            Vec2 up = (head.At - before.At).Normalized();
            f.origin = new Vec3(before.At.x, before.At.y, f.origin.z);
            f.rotation.f = new Vec3(up.x, up.y, 0f);
            f.rotation.OrthonormalizeAccordingToForwardAndKeepUpAsZAxis();
            NavalWorldLogic.Teleport(world.GetMissionBehavior<NavalShipsLogic>(), ship, f, false);
            for (int i = 0; i < 10 && rs.HeadWarnings == warn0; i++) yield return 0.5f;
            check(rs.HeadWarnings > warn0, $"nearing the head: \"{rs.LastWarning}\"");

            // 5. An AI ship on the lanes.
            Ship flag = PartyBase.MainParty.FlagShip ?? MobileParty.MainParty.Ships.First();
            RiverLanes.Node from = best[Math.Min(best.Count - 1, 2)];
            MatrixFrame af = MatrixFrame.Identity;
            Vec2 updir = (best[Math.Min(best.Count - 1, 3)].At - from.At).Normalized();
            af.origin = new Vec3(from.At.x, from.At.y, world.Scene.GetWaterLevelAtPosition(from.At, true, false));
            af.rotation.f = new Vec3(updir.x, updir.y, 0f);
            af.rotation.OrthonormalizeAccordingToForwardAndKeepUpAsZAxis();
            MissionShip ai = null;
            try { ai = NavalWorldLogic.Spawn(world.GetMissionBehavior<NavalShipsLogic>(), flag, af, world.PlayerTeam, false, out _); }
            catch (Exception e) { record($"  an AI ship could not be spawned: {e.Message}"); }
            if (ai != null)
            {
                ai.SetCustomSailSetting(true, NavalDLC.Missions.ShipInput.SailInput.Full);
                float aiWorst = 0f;
                Vec2 a0 = ai.GlobalFrame.origin.AsVec2;
                for (int i = 0; i < 40; i++)
                {
                    Vec2 p = ai.GlobalFrame.origin.AsVec2;
                    Vec2 next = RiverLanes.Waypoint(scene, p, head.At);
                    if (ai.IsAIControlled) ai.AIController.SetTargetPosition(in next, false);
                    yield return 0.5f;
                    RiverLanes.Node n = RiverLanes.Nearest(scene, ai.GlobalFrame.origin.AsVec2, 300f);
                    if (n != null) aiWorst = Math.Max(aiWorst, (n.At - ai.GlobalFrame.origin.AsVec2).Length - n.Width * 0.5f);
                }
                check(aiWorst < 20f, $"an AI ship on the lanes moved {(ai.GlobalFrame.origin.AsVec2 - a0).Length:F0} m upstream, at worst {Math.Max(0f, aiWorst):F0} m outside the channel");
                try { world.GetMissionBehavior<NavalShipsLogic>().RemoveShip(ai); } catch (Exception) { }
            }
            ShoreLaunch.Instance?.GoAshore(false, out _);
            yield return 2f;
            BattleSettings.Override("river_ships", "0");
            BattleSettings.Override("embark_anywhere", "0");
            BattleSettings.Override("embark_fleet_hours_max", "48");
        }
    }
}
