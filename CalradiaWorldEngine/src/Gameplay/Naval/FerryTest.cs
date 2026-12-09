using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// play:ferry (War Sails world): the ferry village nearest the player; the hero put by its landing, gold enough;
    /// 1. the ferryman stands on land by the port, with "Take the ferry to {TARGET}";
    /// 2. taken (Ferry.Take: the visit, native's ferry_target): the party in ferry state, at sea, the ferry a live ship
    ///    with the player on its deck, native's wait menu unseen while it leaves port;
    /// 3. the crossing (native's wait, time skipping) ends at the target's port: the player ashore on the navmesh near
    ///    it, the party ashore on the map there, out of ferry state, the ferry ship gone.
    /// Screenshots ferry_departing, ferry_landed (Modules/.../screens).
    /// </summary>
    public static class FerryTest
    {
        public static IEnumerable<float> Run(Mission world, Action<bool, string> check, Action<string> record, Action<string> shot)
        {
            Ferry ferry = Ferry.Instance;
            if (ferry == null) { check(false, "Ferry in the world"); yield break; }
            Agent me = world.MainAgent;
            List<Settlement> villages = Settlement.All.Where(s => s.IsVillage && s.FerryTarget != null).ToList();
            check(villages.Count > 0, $"{villages.Count} ferry villages");
            if (villages.Count == 0) yield break;
            Vec2 here = me.Position.AsVec2;
            Settlement v = villages.OrderBy(s => (LivingWorld.MapToScene(s.PortPosition.ToVec2()) - here).Length).First();
            Settlement to = v.FerryTarget;
            Vec2 port = LivingWorld.MapToScene(v.PortPosition.ToVec2()), toPort = LivingWorld.MapToScene(to.PortPosition.ToVec2());
            record($"  {v.Name} -> {to.Name}: port ({port.x:F0},{port.y:F0}) -> ({toPort.x:F0},{toPort.y:F0}), {(toPort - port).Length / 1000f:F1} km");
            if (Hero.MainHero.Gold < 2000) GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, 2000, true);

            Vec3 landing = Ferry.Land(port, LivingWorld.MapToScene(v.GatePosition.ToVec2()));
            check(landing.IsValid, $"land by {v.Name}'s port ({(landing.IsValid ? $"{(landing.AsVec2 - port).Length:F0} m from it" : "none")})");
            if (!landing.IsValid) yield break;
            me.TeleportToPosition(landing + new Vec3(3f, 3f, 0.5f));
            Agent man = null;
            for (int i = 0; i < 40 && man == null; i++) { yield return 0.5f; man = ferry.ManOf(v); }
            check(man != null, $"the ferryman at {v.Name}'s landing{(man != null ? $" ({(man.Position.AsVec2 - port).Length:F0} m from the port)" : "")}");
            if (man == null) yield break;
            bool canTalk = new Ferry.Handler().CanInteract(world.MainAgent, man, out var verb);
            check(canTalk, $"his prompt: {verb}");

            int gold = Hero.MainHero.Gold;
            check(ferry.Take(v), $"taking the ferry at {v.Name}");
            for (int i = 0; i < 20 && !ferry.Riding; i++) yield return 0.5f;
            check(ferry.Riding && MobileParty.MainParty.IsInFerryState && MobileParty.MainParty.IsCurrentlyAtSea,
                  $"aboard: {Ferry.Last}; ferry state {MobileParty.MainParty.IsInFerryState}, at sea {MobileParty.MainParty.IsCurrentlyAtSea}, paid {gold - Hero.MainHero.Gold}");
            if (!ferry.Riding) yield break;
            yield return 6f;
            me = world.MainAgent;
            bool onDeck = me != null && ferry.Ship != null && (me.Position.AsVec2 - ferry.Ship.GlobalFrame.origin.AsVec2).Length < 30f;
            var menu = Campaign.Current.CurrentMenuContext;
            check(onDeck, $"the player on the ferry's deck ({(me != null && ferry.Ship != null ? (me.Position.AsVec2 - ferry.Ship.GlobalFrame.origin.AsVec2).Length : -1f):F0} m from its middle, " +
                          $"ship {ferry.Ship?.Physics.LinearVelocity.Length ?? 0f:F1} m/s)");
            check(menu == null || Settlements.SettlementPresence.IsHiddenVisitMenu(menu), $"native's wait menu unseen leaving port ({menu?.GameMenu?.StringId ?? "none"})");
            shot("ferry_departing");

            // The crossing: real time, then native's wait (time skips) until the party reaches the target's port.
            CampaignTime start = CampaignTime.Now;
            float waited = 0f;
            while (ferry.Riding && waited < 600f)
            {
                yield return 2f;
                waited += 2f;
                if ((int)waited % 30 == 0)
                {
                    Vec2 party = LivingWorld.MapToScene(MobileParty.MainParty.Position.ToVec2());
                    record($"  t={waited:F0} s: party {(toPort - party).Length:F0} m from {to.Name}'s port, ship {(ferry.Ship != null ? (ferry.Ship.GlobalFrame.origin.AsVec2 - party).Length : -1f):F0} m from the party, " +
                           $"menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}, caught up {Ferry.CaughtUp}, " +
                           $"{(ferry.Carrying ? $"the ferry carries the party ({ferry.CarryShare:P0} of its course)" : "native moves the party")}, {(CampaignTime.Now - start).ToHours:F1} h");
                }
            }
            // (Which way the party crossed: native's movement, or the ferry's own course once native made no way -- not a pass or fail.)
            record($"  carried by the ferry: {Ferry.Carried} crossing(s) so far (0 = native moved the party all the way)");
            check(!ferry.Riding, $"the crossing ended in {waited:F0} s ({(CampaignTime.Now - start).ToHours:F1} campaign hours)");
            yield return 3f;
            me = world.MainAgent;
            var face = PathFaceRecord.NullFaceRecord;
            if (me != null) world.Scene.GetNavMeshFaceIndex(ref face, me.Position, true);
            Vec2 partyNow = LivingWorld.MapToScene(MobileParty.MainParty.Position.ToVec2());
            check(Ferry.Landed > 0 && !MobileParty.MainParty.IsInFerryState && !MobileParty.MainParty.IsCurrentlyAtSea,
                  $"landed: {Ferry.Last}");
            check(me != null && face.IsValid() && (me.Position.AsVec2 - toPort).Length < 400f,
                  $"the player ashore by {to.Name}'s port ({(me != null ? (me.Position.AsVec2 - toPort).Length : -1f):F0} m), on the navmesh {face.IsValid()}");
            check((partyNow - toPort).Length < 600f, $"the party on the map by {to.Name} ({(partyNow - toPort).Length:F0} m from its port)");
            check(Campaign.Current.PlayerDataForNavalAutoTravel == null, "native's ferry data cleared");
            shot("ferry_landed");
        }
    }
}
