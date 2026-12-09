using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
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
using TaleWorlds.MountAndBlade.View.Screens;
using TaleWorlds.ObjectSystem;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// play:rivership (the user asked for boats in the river pictures; the coordinator, 2026-11-04): a War Sails ship on a navigable
    /// river, photographed from its bank. RiverShipsTest's own spawn (an AI ship from the player's fleet on a lane node, full sail,
    /// steered up the lane) and the pair harness's free camera (MissionScreen.CustomCamera):
    /// <list type="bullet">
    /// <item>the lane node nearest <c>rivershipat:x,y</c> (default 13762,25132: build 67's widest inland navigable channel);</item>
    /// <item>the player on the bank there, the world streamed in round it;</item>
    /// <item>the ship spawned on the node, heading upstream, sailing up the lane for <see cref="SailSeconds"/> s;</item>
    /// <item>two shots, eye 2 m over the bank: rivership_bank.png from the bank nearest the ship, rivership_along.png from the
    /// bank 50 m further downstream; both looking at the ship;</item>
    /// <item>the ship removed, the settings put back.</item>
    /// </list>
    /// </summary>
    public static class RiverShipShot
    {
        public const float SailSeconds = 20f, Along = 50f;

        public static IEnumerable<float> Run(Mission world, Action<bool, string> check, Action<string> record)
        {
            BattleSettings.Override("river_ships", "1");
            string scene = world.SceneName;
            Vec2 target = new Vec2(13762f, 25132f);
            string arg = AutoTest.Arguments.FirstOrDefault(a => a.StartsWith("rivershipat:"));
            if (arg != null)
            {
                string[] v = arg.Substring(12).Split(',');
                target = new Vec2(float.Parse(v[0], CultureInfo.InvariantCulture), float.Parse(v[1], CultureInfo.InvariantCulture));
            }
            RiverLanes.Node node = RiverLanes.Nearest(scene, target, 1500f);
            check(node != null, $"a navigable lane near ({target.x:F0},{target.y:F0}){(node != null ? $": node {node.Id} at ({node.At.x:F0},{node.At.y:F0}), {node.Width:F0} m wide" : " -- " + RiverLanes.LastError)}");
            if (node == null) { Restore(); yield break; }
            if (!NavalShore.FindLand(world.Scene, node.At, node.Width * 0.5f + 80f, out Vec3 bank, out _)) { check(false, "a dry bank by the lane"); Restore(); yield break; }

            // The player on the bank; the world streams in round them.
            if (MobileParty.MainParty.IsCurrentlyAtSea) ShoreLaunch.Instance?.GoAshore(false, out _);
            world.MainAgent?.TeleportToPosition(bank);
            for (int i = 0; i < 60; i++) yield return 0.5f;   // (30 s: the country round a river has no settlement to wait on)
            record($"  on the bank at ({bank.x:F0},{bank.y:F0},{bank.z:F1}), {(bank.AsVec2 - node.At).Length:F0} m from the lane");

            // The ship (RiverShipsTest step 5): from the player's fleet, on the node, heading upstream, full sail.
            if (MobileParty.MainParty.Ships.Count == 0)
                ChangeShipOwnerAction.ApplyByProduction(PartyBase.MainParty, new Ship(MBObjectManager.Instance.GetObject<ShipHull>("northern_light_ship")));
            Ship flag = PartyBase.MainParty.FlagShip ?? MobileParty.MainParty.Ships.First();
            NavalShipsLogic ships = world.GetMissionBehavior<NavalShipsLogic>();
            Vec2 up = -node.Downstream;
            MatrixFrame af = MatrixFrame.Identity;
            af.origin = new Vec3(node.At.x, node.At.y, world.Scene.GetWaterLevelAtPosition(node.At, true, false));
            af.rotation.f = new Vec3(up.x, up.y, 0f);
            af.rotation.OrthonormalizeAccordingToForwardAndKeepUpAsZAxis();
            MissionShip ship = null;
            try { ship = NavalWorldLogic.Spawn(ships, flag, af, world.PlayerTeam, false, out _); }
            catch (Exception e) { record($"  the ship could not be spawned: {e.GetType().Name}: {e.Message}"); }
            check(ship != null, $"a {flag.ShipHull?.StringId} spawned on the lane at ({af.origin.x:F0},{af.origin.y:F0},{af.origin.z:F1})");
            if (ship == null) { Restore(); yield break; }
            ship.SetCustomSailSetting(true, NavalDLC.Missions.ShipInput.SailInput.Full);
            Vec2 a0 = ship.GlobalFrame.origin.AsVec2;
            for (int i = 0; i < SailSeconds * 2; i++)
            {
                Vec2 p = ship.GlobalFrame.origin.AsVec2;
                RiverLanes.Node n = RiverLanes.Nearest(scene, p, 300f) ?? node;
                Vec2 next = n.At - n.Downstream * 80f;
                if (ship.IsAIControlled) ship.AIController.SetTargetPosition(in next, false);
                yield return 0.5f;
            }
            Vec2 at = ship.GlobalFrame.origin.AsVec2;
            RiverLanes.Node on = RiverLanes.On(scene, at);
            record($"  the ship sailed {(at - a0).Length:F0} m in {SailSeconds:F0} s; on the lane {on != null}");

            // Two shots from the bank.
            Camera cam = null;
            Vec2 down = (on ?? node).Downstream;
            string dir = Path.Combine(WorldData.Root, "screens");
            Directory.CreateDirectory(dir);
            foreach ((string name, Vec2 from) in new[] { ("rivership_bank", at), ("rivership_along", at + down * Along) })
            {
                if (!NavalShore.FindLand(world.Scene, from, (on ?? node).Width * 0.5f + 80f, out Vec3 eyeGround, out _)) { record($"  {name}: no dry bank"); continue; }
                Vec3 eye = new Vec3(eyeGround.x, eyeGround.y, world.Scene.GetTerrainHeight(eyeGround.AsVec2, true) + 2f);
                for (int i = 0; i < 8; i++)   // (set again each frame: a state change may put the screen's own camera back)
                {
                    cam = Aim(world, cam, eye, ship.GlobalFrame.origin + new Vec3(0f, 0f, 4f));
                    yield return 0.25f;
                }
                string path = Path.Combine(dir, name + ".png");
                Utilities.TakeScreenshotAsPng(path);
                yield return 1f;
                record($"  {name}: eye ({eye.x:F0},{eye.y:F0},{eye.z:F1}), {(eye.AsVec2 - ship.GlobalFrame.origin.AsVec2).Length:F0} m from the ship -> {path}");
            }
            check(File.Exists(Path.Combine(dir, "rivership_bank.png")), "the ship photographed from the bank");
            Release(world, cam);
            try { ships.RemoveShip(ship); } catch (Exception) { }
            Restore();
        }

        private static Camera Aim(Mission world, Camera cam, Vec3 eye, Vec3 look)
        {
            MissionScreen screen = TaleWorlds.ScreenSystem.ScreenManager.TopScreen as MissionScreen
                                   ?? world.MissionBehaviors.OfType<TaleWorlds.MountAndBlade.View.MissionViews.MissionView>().FirstOrDefault()?.MissionScreen;
            if (screen == null) return cam;
            if (cam == null) cam = Camera.CreateCamera();
            Vec3 d = look - eye;
            float yaw = (float)Math.Atan2(d.x, d.y);                                   // compass, clockwise from +Y
            float pitch = (float)Math.Atan2(d.z, Math.Max(0.1f, d.AsVec2.Length));
            cam.Frame = Camera.ConstructCameraFromPositionElevationBearing(eye, pitch, -yaw);   // (the pair harness's convention)
            cam.SetFovVertical(60f * (float)Math.PI / 180f, Screen.AspectRatio, 0.1f, 12500f);
            screen.CustomCamera = cam;
            return cam;
        }

        private static void Release(Mission world, Camera cam)
        {
            if (cam == null) return;
            MissionScreen screen = TaleWorlds.ScreenSystem.ScreenManager.TopScreen as MissionScreen
                                   ?? world.MissionBehaviors.OfType<TaleWorlds.MountAndBlade.View.MissionViews.MissionView>().FirstOrDefault()?.MissionScreen;
            if (screen != null && screen.CustomCamera == cam) screen.CustomCamera = null;
        }

        private static void Restore() => BattleSettings.Override("river_ships", "0");
    }
}
