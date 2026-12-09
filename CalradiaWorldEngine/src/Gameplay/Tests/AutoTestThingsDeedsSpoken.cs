using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Companions;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Pacing;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>"play:deeds_spoken" (R-150, tools/design/DEEDS_SPOKEN.md; deeds_spoken from a battle_settings.txt run file per arm): a fight
        /// won just outside a town's gate is heard of in its tavern. The deed is made as OnPlayerBattleEnd makes it (forced: a named Victory over
        /// looters; the fight itself is other words'). Then the player walks in by the tavern's door with the use key and talks to the keeper.
        /// The keeper's first line names the deed, and "Aye, that was me." gives a cup. Then the town's price for a horse, asked of the game's own
        /// price model as the trade screen asks it, is lower by the deed's share. The off arm (deeds_spoken=0) must fail at the town hearing it.
        /// Forced: the hour (evening), the walk to the gate and the door (teleports), the deed's making.</summary>
        private IEnumerable<float> DeedsSpokenWord()
        {
            Record($"  deeds_spoken {(BattleSettings.DeedsSpoken ? 1 : 0)}, alive_deeds {(BattleSettings.AliveDeeds ? 1 : 0)}, knowledge {(Knowledge.KnowledgeBehavior.Active ? 1 : 0)}");
            InteractionHub hub = InteractionHub.Instance;
            if (hub == null || Knowledge.KnowledgeBehavior.Instance == null) { Fail("the interaction hub or the knowledge layer is missing"); yield break; }
            Settlement town = StartTown();
            foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;
            CampaignTicker.ForcedHour = 19f;

            // 1. Just outside the gate, a fight is won (as OnPlayerBattleEnd adds it).
            _world.MainAgent.TeleportToPosition(Ground(LivingWorld.MapToScene(town.GatePosition.ToVec2())));
            yield return 3f;
            float mapD = MobileParty.MainParty != null ? (MobileParty.MainParty.Position.ToVec2() - town.Position.ToVec2()).Length : -1f;
            Record($"  at {town.Name}'s gate: the party {mapD:F1} map units from the town (a witness within {Knowledge.KnowledgeBehavior.WitnessSettlementRange})");
            Deeds.Add(new Deed { Kind = DeedKind.Victory, When = CampaignTime.Now, Who = "a band of looters", Casualties = 6, Named = true, Against = "looters" });
            yield return 1f;
            Knowledge.Fact spoken = DeedsSpoken.Spoken(town);
            double standing = DeedsSpoken.Standing(town);
            Check(spoken != null && spoken.Deed == "Victory", $"{town.Name} heard of the fight at its gate (standing {standing:+0.00;-0.00}; spoken: {spoken?.Text ?? "nothing"})");

            // 2. In by the tavern's door, as the use key does it; the keeper.
            Settlements.SettlementPresence presence = Settlements.SettlementPresence.Instance;
            bool shut = Interiors.Interiors.IsClosedRoom(town.StringId, "tavern");
            var door = Interiors.Interiors.DoorFrame(town.StringId, "tavern");
            if (!door.HasValue) { Fail($"{town.Name} has no tavern door in the catalog"); CampaignTicker.ForcedHour = -1f; yield break; }
            Vec2 o = door.Value.Outward.LengthSquared > 1e-4f ? door.Value.Outward.Normalized() : new Vec2(0f, 1f);
            Vec3 d = door.Value.Door;
            Vec2 from = d.AsVec2 + o * 5f;
            _world.MainAgent.TeleportToPosition(new Vec3(from.x, from.y, d.z + 0.3f));
            for (int i = 0; i < 30 && presence != null && presence.Inside != town; i++) yield return 1f;
            for (int i = 0; i < 120 && People.SettlementPeople.Instance?.CastIn != true; i++) yield return 0.5f;
            Record($"  in {town.Name}: presence {(presence?.Inside == town ? "inside" : "NOT inside")}, current settlement {Settlement.CurrentSettlement?.Name?.ToString() ?? "none"}; the tavern {(shut ? "shut (its keeper in the yard)" : "open")}");
            if (!shut)
            {
                Agent me0 = _world.MainAgent;
                Vec2 stand = d.AsVec2 + o * 1.6f;
                me0.TeleportToPosition(new Vec3(stand.x, stand.y, d.z + 0.2f));
                me0.LookDirection = new Vec3(-o.x, -o.y, 0f);
                yield return 1.5f;
                UsableMissionObject use = null;
                for (int i = 0; i < 40 && (use = DoorUsePoint(d)) == null; i++) yield return 0.5f;
                string doorPrompt = use != null ? hub.Prompt(use) : null;
                Check(doorPrompt != null && doorPrompt.Contains("Enter"), $"the tavern door offers \"{doorPrompt}\"");
                if (doorPrompt != null) hub.TryInteract(use);
                for (int i = 0; i < 120 && !(Interiors.Interiors.IsInside && Interiors.Interiors.Current?.LocationId == "tavern"); i++) yield return 0.5f;
                bool inside = Interiors.Interiors.IsInside && Interiors.Interiors.Current?.LocationId == "tavern";
                Check(inside, "in through the tavern's door");
                if (!inside) { CampaignTicker.ForcedHour = -1f; yield break; }
                yield return 3f;
            }
            Agent me = _world.MainAgent;
            Agent keeper = null;
            for (int i = 0; i < 20 && keeper == null; i++)
            {
                keeper = _world.Agents.Where(a => a.IsActive() && a.IsHuman && !a.IsMainAgent && (a.Character as CharacterObject)?.Occupation == Occupation.Tavernkeeper && (a.Position - me.Position).Length < 40f)
                                      .OrderBy(a => (a.Position - me.Position).LengthSquared).FirstOrDefault();
                if (keeper == null) yield return 0.5f;
            }
            Check(keeper != null, "the keeper is within 40 m");
            if (keeper != null)
            {
                foreach (float s in StepBeside(keeper, Vec2.Invalid)) yield return s;
                var heard = new List<string>();
                bool took = false;
                int opened = DeedsSpoken.Opened, cups = DeedsSpoken.CupsGiven;
                int drink0 = CupsInRoster();
                foreach (float s in TalkChoice(keeper, heard, c => took = c, "cwe_deed_yes")) yield return s;
                foreach (string line in heard.Take(3)) Record($"  [keeper] {line}");
                bool named = heard.Count > 0 && heard[0].Contains("cwe_deed_yes");
                Check(DeedsSpoken.Opened > opened && named, $"the keeper's first line is the deed, with its answers ({DeedsSpoken.Opened - opened} opened)");
                Check(took && DeedsSpoken.CupsGiven > cups && CupsInRoster() > drink0, $"\"Aye, that was me.\" was taken and the cup given ({DeedsSpoken.CupsGiven - cups} given; cups in the roster {drink0} -> {CupsInRoster()})");
                // Once said, not again: a second talk opens as the keeper always does.
                heard.Clear();
                foreach (float s in RealTalk(keeper, opt => false, heard, 2)) yield return s;
                Check(heard.Count > 0 && !heard[0].Contains("cwe_deed_"), $"a second talk does not repeat the deed ({(heard.Count > 0 ? heard[0] : "nothing heard")})");
            }

            // 3. The town's price, as the trade screen asks the game's model for it.
            ItemObject item = MBObjectManager.Instance.GetObject<ItemObject>("sumpter_horse") ?? MBObjectManager.Instance.GetObject<ItemObject>("grain");
            var model = Campaign.Current?.Models?.TradeItemPriceFactorModel;
            if (item != null && model != null && town.Party != null && MobileParty.MainParty != null)
            {
                int shifted = DeedsSpoken.PricesShifted;
                int buy = model.GetPrice(new EquipmentElement(item), MobileParty.MainParty, town.Party, false, item.Value, 1f, 1f);
                int sell = model.GetPrice(new EquipmentElement(item), MobileParty.MainParty, town.Party, true, item.Value, 1f, 1f);
                double factor = DeedStandingRules.PriceFactor(DeedsSpoken.Standing(town), true);
                Record($"  {item.Name} in {town.Name}: buy {buy}, sell {sell} (the buying factor {factor:F3}; {DeedsSpoken.PricesShifted - shifted} prices shifted)");
                Check(DeedsSpoken.PricesShifted > shifted && factor < 1.0, "a good name lowers what the player pays");
            }
            else Record("  (no item or price model: the price not asked)");

            if (Interiors.Interiors.IsInside) foreach (float s in OutByTheDoor()) yield return s;
            CampaignTicker.ForcedHour = -1f;
        }

        private static int CupsInRoster()
        {
            if (MobileParty.MainParty == null) return 0;
            int n = 0;
            foreach (ItemRosterElement e in MobileParty.MainParty.ItemRoster)
                if (e.EquipmentElement.Item != null && (e.EquipmentElement.Item.StringId == "beer" || e.EquipmentElement.Item.StringId == "wine")) n += e.Amount;
            return n;
        }
    }
}
