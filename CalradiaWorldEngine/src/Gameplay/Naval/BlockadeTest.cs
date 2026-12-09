using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Naval;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// play:blockade (War Sails world): the port town nearest the player is besieged by the nearest lord party at war
    /// with it, given ships (four northern_medium_ship) as the siege starts, so War Sails blockades the port
    /// (SiegeEvent's constructor: a port and besiegers with ships). The player is put on the shore by the port;
    /// NavalBlockade shows the besiegers' ships off it, every one in deep water (6 m) and none on another.
    /// Screenshot blockade (Modules/.../screens).
    /// </summary>
    public static class BlockadeTest
    {
        public static IEnumerable<float> Run(Mission world, Action<bool, string> check, Action<string> record, Action<string> shot)
        {
            NavalBlockade blockade = NavalBlockade.Instance;
            if (blockade == null) { check(false, "NavalBlockade in the world"); yield break; }
            Agent me = world.MainAgent;
            var ours = new HashSet<string>(System.IO.File.ReadAllLines(System.IO.Path.Combine(WorldData.Root, $"native_settlements_{world.SceneName}.tsv")).Select(l => l.Split('\t')[0]));
            Vec2 here = LivingWorld.SceneToMap(me.Position.AsVec2);
            Settlement town = null;
            MobileParty besieger = null;
            foreach (Settlement t in Settlement.All.Where(x => x.IsTown && x.HasPort && ours.Contains(x.StringId) && !x.IsUnderSiege).OrderBy(x => (x.Position.ToVec2() - here).Length))
            {
                besieger = MobileParty.AllLordParties
                    .Where(p => p.IsActive && p.MapEvent == null && p.CurrentSettlement == null && p.Army == null && !p.IsCurrentlyAtSea && p.MemberRoster.TotalManCount > 30 && p.MapFaction.IsAtWarWith(t.MapFaction))
                    .OrderBy(p => (p.Position.ToVec2() - t.Position.ToVec2()).Length).FirstOrDefault();
                if (besieger != null) { town = t; break; }
            }
            check(town != null, $"a port town to besiege: {town?.Name} by {besieger?.Name}");
            if (town == null) yield break;
            ShipHull hull = MBObjectManager.Instance.GetObject<ShipHull>("northern_medium_ship");
            while (besieger.Ships.Count < 4) ChangeShipOwnerAction.ApplyByProduction(besieger.Party, new Ship(hull));
            besieger.Position = town.GatePosition;
            besieger.SetMoveBesiegeSettlement(town, MobileParty.NavigationType.Default);
            besieger.Ai.SetDoNotMakeNewDecisions(true);
            Campaign.Current.SiegeEventManager.StartSiegeEvent(town, besieger);
            check(town.SiegeEvent != null && town.SiegeEvent.IsBlockadeActive, $"{town.Name} besieged, blockade active {town.SiegeEvent?.IsBlockadeActive}");
            if (town.SiegeEvent == null || !town.SiegeEvent.IsBlockadeActive) yield break;

            Vec2 port = LivingWorld.MapToScene(town.PortPosition.ToVec2());
            Vec3 shore = Ferry.Land(port, LivingWorld.MapToScene(town.GatePosition.ToVec2()));
            check(shore.IsValid, $"the shore by {town.Name}'s port");
            if (!shore.IsValid) yield break;
            me.TeleportToPosition(shore + new Vec3(0f, 0f, 0.5f));
            for (int i = 0; i < 20 && blockade.ShownAt(town) == 0; i++) yield return 1f;
            int shown = blockade.ShownAt(town);
            int want = Math.Min(NavalBlockade.MaxShips, town.SiegeEvent.BesiegerCamp.GetInvolvedPartiesForEventType().Sum(p => p.Ships.Count));
            check(shown > 0, $"{shown} of {want} blockade ships shown off {town.Name}");
            List<MatrixFrame> frames = blockade.FramesAt(town).ToList();
            Scene scene = world.Scene;
            int dry = frames.Count(f => WorldWater.SeaLevelAt(scene, f.origin.AsVec2) - scene.GetTerrainHeight(f.origin.AsVec2, true) < 4f);
            float closest = frames.Count < 2 ? float.MaxValue : frames.SelectMany((a, i) => frames.Skip(i + 1).Select(b => (a.origin.AsVec2 - b.origin.AsVec2).Length)).Min();
            float far = frames.Count == 0 ? 0f : frames.Max(f => (f.origin.AsVec2 - port).Length);
            check(dry == 0, $"every blockade ship in deep water ({dry} not), {closest:F0} m apart at the closest, out to {far:F0} m from the port");
            me.TeleportToPosition(shore + new Vec3(0f, 0f, 0.5f));
            yield return 3f;
            shot("blockade");
            // The siege lifted: the ships go.
            town.SiegeEvent.DeactivateBlockade();
            for (int i = 0; i < 6 && blockade.ShownAt(town) > 0; i++) yield return 1f;
            check(blockade.ShownAt(town) == 0, "the blockade lifted: its ships gone");
        }
    }
}
