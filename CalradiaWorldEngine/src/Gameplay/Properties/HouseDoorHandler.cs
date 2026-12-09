using CalradiaWorldEngine.Gameplay.Interaction;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using System.Linq;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Properties
{
    /// <summary>"Buy this house" on a town house's door, when the town has a house for sale and you own none there
    /// (ahead of the door's "Enter": your own house's door is the door handler's again). A confirmation, then
    /// <see cref="PropertiesBehavior.Buy"/>.</summary>
    public class HouseDoorHandler : IInteractionHandler
    {
        public string Id => "house";

        public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
        {
            verb = null;
            if (!(target is UsableMissionObject door) || !door.GameEntity.IsValid || PropertiesBehavior.Instance == null) return false;
            Mission m = Mission.Current;
            if (m == null || m.Mode == MissionMode.Battle || m.Mode == MissionMode.Conversation || Interiors.Interiors.IsInside) return false;
            if (!For(door, out Settlement s, out string house)) return false;
            verb = new TextObject(BattleSettings.HouseRent
                ? $"{{=!}}Buy this house ({PropertiesBehavior.Price(s)} denars) or rent it ({PropertiesBehavior.RentPrice(s)} for {PropertiesBehavior.RentDays} days)"
                : $"{{=!}}Buy this house ({PropertiesBehavior.Price(s)} denars)");
            return true;
        }

        public bool Interact(Agent player, IFocusable target)
        {
            if (!(target is UsableMissionObject door) || !For(door, out Settlement s, out string house)) return false;
            int price = PropertiesBehavior.Price(s);
            bool can = Hero.MainHero.Gold >= price;
            if (BattleSettings.HouseRent)
            {
                int rent = PropertiesBehavior.RentPrice(s);
                var options = new System.Collections.Generic.List<InquiryElement>();
                if (can) options.Add(new InquiryElement("buy", $"Buy it ({price} denars)", null));
                if (Hero.MainHero.Gold >= rent) options.Add(new InquiryElement("rent", $"Rent it for {PropertiesBehavior.RentDays} days ({rent} denars)", null));
                options.Add(new InquiryElement("no", "Not now", null));
                MBInformationManager.ShowMultiSelectionInquiry(new MultiSelectionInquiryData($"A house in {s.Name}",
                    $"The owner will sell this house for {price} denars, or let it for {rent} denars a month ({PropertiesBehavior.RentDays} days, paid at the servant). It comes with a servant to keep it and a chest for your things." +
                    (options.Count == 1 ? $"\n\nYou have {Hero.MainHero.Gold}." : ""),
                    options, false, 1, 1, "Done", "Not now",
                    chosen =>
                    {
                        string what = chosen.FirstOrDefault()?.Identifier as string;
                        if (what == "buy") PropertiesBehavior.Instance?.Buy(s, house);
                        else if (what == "rent") PropertiesBehavior.Instance?.Rent(s, house);
                    }, null), false);
                return true;
            }
            InformationManager.ShowInquiry(new InquiryData($"A house in {s.Name}",
                $"The owner will sell this house for {price} denars. It comes with a servant to keep it and a chest for your things." +
                (can ? "" : $"\n\nYou have {Hero.MainHero.Gold}."),
                can, true, "Buy it", "Not now",
                () => PropertiesBehavior.Instance?.Buy(s, house), null), false);
            return true;
        }

        private static bool For(UsableMissionObject door, out Settlement s, out string house)
        {
            s = null;
            house = null;
            var near = Interiors.Interiors.DoorNear(door.GameEntity.GlobalPosition, 3f);
            if (!near.HasValue || !near.Value.Location.StartsWith("house_")) return false;
            s = Settlement.Find(near.Value.Settlement);
            house = PropertiesBehavior.Instance?.ForSale(s, near.Value.Location);
            return house != null && (s.MapFaction == null || !s.MapFaction.IsAtWarWith(Hero.MainHero.MapFaction));
        }
    }
}
