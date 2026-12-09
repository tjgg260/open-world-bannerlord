using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Naval;
using CalradiaWorldEngine.Gameplay.World;
using NavalDLC.Missions.MissionLogics;
using NavalDLC.Missions.Objects;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Naval;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>"play:shipsdry [shipsdryat:x,y]" (test only; the 0.1.1 ships-over-DRY proof, HOTFIX_0_1_1.md row 14): with
        /// water_field_query published, a ship is spawned at the sea level over a DRY cell next to open sea (default (23252, 5444)
        /// on cwe_naval_hyw: ground 21.9 m, the sea 26.9 m, open sea 40 m north) and its hull's height logged for 20 s. With
        /// water_field_ships_dry_sea=1 it floats at the sea level; with 0 (0.1's behaviour) it has no lift there. Both arms: the
        /// people's lookup at the point stays DRY (-10000).</summary>
        private IEnumerable<float> ShipsDryPlay()
        {
            if (!NavalWorld.Enabled) { Fail("naval play is off (needs War Sails and a cwe_naval world)"); yield break; }
            Vec2 p = new Vec2(23252f, 5444f);
            string at = AutoTest.Arguments.FirstOrDefault(a => a.StartsWith("shipsdryat:"));
            if (at != null)
            {
                string[] f = at.Substring("shipsdryat:".Length).Split(',');
                if (f.Length == 2) p = new Vec2(float.Parse(f[0], CultureInfo.InvariantCulture), float.Parse(f[1], CultureInfo.InvariantCulture));
            }
            for (int i = 0; i < 20 && !WaterField.Active; i++) yield return 0.5f;
            Scene scene = _world.Scene;
            float sea = scene.GetWaterLevel();
            float lvl = WaterField.LevelAt(p.x, p.y, out int cls);
            float ground = scene.GetTerrainHeight(p, true);
            float people = scene.GetWaterLevelAtPosition(p, false, false);
            Record($"  shipsdry: ({p.x:F0},{p.y:F0}) field published {WaterField.Active}, class {cls} level {lvl:F1}; ground {ground:F2}, sea {sea:F2}; " +
                   $"water_field_ships_dry_sea {(BattleSettings.WaterFieldShipsDrySea ? 1 : 0)}; the people's water level there {people:F1}");
            Check(cls == WaterField.Dry, $"the test point is DRY in the field (class {cls})");
            Check(people < -9000f, $"people: the point stays dry (water level {people:F1})");
            if (MobileParty.MainParty.Ships.Count == 0)
                ChangeShipOwnerAction.ApplyByProduction(PartyBase.MainParty, new Ship(MBObjectManager.Instance.GetObject<ShipHull>("northern_light_ship")));
            Ship flag = PartyBase.MainParty.FlagShip ?? MobileParty.MainParty.Ships.First();
            MatrixFrame fr = MatrixFrame.Identity;
            fr.origin = new Vec3(p.x, p.y, sea);
            fr.rotation.f = new Vec3(0f, 1f, 0f);
            fr.rotation.OrthonormalizeAccordingToForwardAndKeepUpAsZAxis();
            MissionShip ship = null;
            try { ship = NavalWorldLogic.Spawn(_world.GetMissionBehavior<NavalShipsLogic>(), flag, fr, _world.PlayerTeam, false, out _); }
            catch (Exception e) { Record($"  shipsdry: no ship spawned: {e.GetType().Name}: {e.Message}"); }
            Check(ship != null, "a ship spawned over the DRY cell");
            if (ship == null) yield break;
            // Settled = within SettleBand of the sea from some sample on, to the end, by SettleBy. Not the lowest point over the 20 s:
            // the spawned hull first drops to about -95 m and comes back up in its first 8 s, the same in every run
            // (20261114_185153: lowest -94.67, end 27.64; 20261116_232114: -94.71, end 27.64; sea 26.90). That dip is the spawn's.
            const float SettleBand = 3f, SettleBy = 15f;
            float zMin = float.MaxValue, zMax = float.MinValue, z = 0f, settledAt = 0f;
            for (int i = 0; i < 40; i++)
            {
                yield return 0.5f;
                z = ship.GlobalFrame.origin.z;
                zMin = Math.Min(zMin, z);
                zMax = Math.Max(zMax, z);
                if (Math.Abs(z - sea) > SettleBand) settledAt = 0.5f * (i + 1) + 0.5f;   // not settled yet at this sample
                if (i % 8 == 7) Record($"  shipsdry: t {0.5f * (i + 1):F1} s hull origin z {z:F2} (sea {sea:F2}, ground {ground:F2})");
            }
            bool settled = settledAt <= 20f;
            string settleText = settled ? $"within {SettleBand:F0} m of the sea from {settledAt:F1} s on" : $"never settled within {SettleBand:F0} m of the sea";
            Record($"  shipsdry: over 20 s the hull origin stood {zMin:F2}..{zMax:F2}, at the end {z:F2}; {settleText}");
            if (BattleSettings.WaterFieldShipsDrySea)
                Check(settled && settledAt <= SettleBy, $"with the fix the hull floats at the sea level: {settleText}, by {SettleBy:F0} s (sea {sea:F2})");
            else
                Record($"  shipsdry: 0.1's behaviour (flag 0): {settleText}; lowest {zMin:F2} against the sea {sea:F2} and the ground {ground:F2}");
            try { _world.GetMissionBehavior<NavalShipsLogic>().RemoveShip(ship); } catch (Exception) { }
            yield return 2f;
            Check(WorldRunning(), "world running");
        }
    }
}
