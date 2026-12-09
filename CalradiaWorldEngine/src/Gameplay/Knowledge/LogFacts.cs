using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.LogEntries;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Knowledge
{
    /// <summary>
    /// A native log entry (the chat-line kind: IChatNotification) as a fact: its text, kind and importance by entry
    /// type, its place from the entry's own fields (a settlement, else a party, else a hero's whereabouts, else a
    /// faction's middle), and whether it concerns the player or their realm. The fields are read by reflection, once
    /// per entry type: about 30 types, each a handful of Hero / Clan / IFaction / Settlement / party fields.
    /// </summary>
    internal static class LogFacts
    {
        private static readonly Dictionary<Type, FieldInfo[]> Fields = new Dictionary<Type, FieldInfo[]>();

        private static readonly Dictionary<string, (FactKind Kind, Importance Imp)> ByType = new Dictionary<string, (FactKind, Importance)>
        {
            ["DeclareWarLogEntry"] = (FactKind.War, Importance.Realm),
            ["MakePeaceLogEntry"] = (FactKind.Peace, Importance.Realm),
            ["BesiegeSettlementLogEntry"] = (FactKind.Siege, Importance.Regional),
            ["CharacterKilledLogEntry"] = (FactKind.Death, Importance.Regional),
            ["GatherArmyLogEntry"] = (FactKind.Army, Importance.Regional),
            ["ArmyDispersionLogEntry"] = (FactKind.Army, Importance.Regional),
            ["KingdomDecisionConcludedLogEntry"] = (FactKind.Kingdom, Importance.Realm),
            ["ClanChangeKingdomLogEntry"] = (FactKind.Kingdom, Importance.Realm),
            ["RebellionStartedLogEntry"] = (FactKind.Kingdom, Importance.Realm),
            ["KingdomDestroyedLogEntry"] = (FactKind.Kingdom, Importance.Realm),
            ["TakePrisonerLogEntry"] = (FactKind.Prisoner, Importance.Regional),
            ["EndCaptivityLogEntry"] = (FactKind.Prisoner, Importance.Regional),
            ["CharacterMarriedLogEntry"] = (FactKind.Marriage, Importance.Regional),
            ["BattleStartedLogEntry"] = (FactKind.Battle, Importance.Regional),
            // (No VillageStateChangedLogEntry or ChangeSettlementOwnerLogEntry: neither is an IChatNotification, so From() never sees
            // them; a town taken comes from the chronicle (WorldReach.Spread), a raid from the village
            // event, KnowledgeBehavior.OnVillageStateChanged, news_raids. tools/harmonycheck checks every key here.)
        };

        public static Fact From(LogEntry entry)
        {
            if (!(entry is IChatNotification chat) || !chat.IsVisibleNotification) return null;
            var f = new Fact { LogId = entry.Id, When = entry.GameTime.ToHours, Text = chat.GetNotificationText()?.ToString() ?? "" };
            try { f.Color = Campaign.Current.Models.DiplomacyModel.GetNotificationColor(chat.NotificationType); } catch (Exception) { }
            string type = entry.GetType().Name;
            (f.Kind, f.Importance) = ByType.TryGetValue(type, out var k) ? k : (FactKind.Other, Importance.Local);
            Settlement place = null;
            Vec2 at = Vec2.Invalid;
            Hero mainHero = Hero.MainHero;
            Clan playerClan = Clan.PlayerClan;
            IFaction playerRealm = mainHero?.MapFaction;
            foreach (FieldInfo fi in FieldsOf(entry.GetType()))
            {
                object v;
                try { v = fi.GetValue(entry); } catch (Exception) { continue; }
                switch (v)
                {
                    case Settlement s:
                        if (place == null) place = s;
                        if (s.OwnerClan == playerClan) { f.AboutPlayer = true; f.PlayerRealm = true; }
                        break;
                    case MobileParty p:
                        if (!at.IsValid) at = p.Position.ToVec2();
                        if (p == MobileParty.MainParty) f.AboutPlayer = true;
                        break;
                    case PartyBase pb:
                        if (!at.IsValid && pb.IsValid) at = pb.Position.ToVec2();
                        if (pb == PartyBase.MainParty) f.AboutPlayer = true;
                        break;
                    case Hero h:
                        if (f.Hero == null) f.Hero = h.StringId;
                        if (h == mainHero) f.AboutPlayer = true;
                        else if (h.Clan == playerClan) { f.AboutPlayer = true; f.PlayerRealm = true; }
                        if (!at.IsValid) at = WhereIs(h);
                        if (f.Kind == FactKind.Death && h.IsFactionLeader) f.Importance = Importance.Realm;
                        break;
                    case Clan c:
                        if (!f.Factions.Contains(c.StringId)) f.Factions.Add(c.StringId);
                        if (c == playerClan) { f.AboutPlayer = true; f.PlayerRealm = true; }
                        break;
                    case IFaction fa:
                        // (Not PlayerRealm for the player's kingdom as a field: every capture, release, death, battle and army of the
                        // realm names it, and each would send a herald. The realm's war, peace and decisions go by herald through
                        // Importance.Realm; a fief or a clan member through the Settlement, Hero and Clan cases.)
                        if (!f.Factions.Contains(fa.StringId)) f.Factions.Add(fa.StringId);
                        if (!at.IsValid && fa.FactionMidSettlement != null) at = fa.FactionMidSettlement.Position.ToVec2();
                        break;
                }
            }
            // The player's own doing: their clan changing realm, a peace they made as ruler.
            if ((type.EndsWith("ChangeKingdomLogEntry") || type.EndsWith("ChangedKingdomLogEntry")) && playerClan != null && f.Factions.Contains(playerClan.StringId)) f.ByPlayer = true;
            if (f.Kind == FactKind.Peace && mainHero != null && mainHero.IsFactionLeader && playerRealm != null && f.Factions.Contains(playerRealm.StringId)) f.ByPlayer = true;
            if (place != null)
            {
                f.Settlement = place.StringId;
                at = place.Position.ToVec2();
            }
            if (!at.IsValid && MobileParty.MainParty != null) at = MobileParty.MainParty.Position.ToVec2();
            f.X = at.x;
            f.Y = at.y;
            if (f.Settlement == null) f.Settlement = Nearest(at)?.StringId;
            return f;
        }

        public static Vec2 WhereIs(Hero h)
        {
            if (h.CurrentSettlement != null) return h.CurrentSettlement.Position.ToVec2();
            if (h.PartyBelongedTo != null) return h.PartyBelongedTo.Position.ToVec2();
            if (h.PartyBelongedToAsPrisoner != null && h.PartyBelongedToAsPrisoner.IsValid) return h.PartyBelongedToAsPrisoner.Position.ToVec2();
            return h.HomeSettlement != null ? h.HomeSettlement.Position.ToVec2() : Vec2.Invalid;
        }

        public static Settlement Nearest(Vec2 at)
        {
            if (!at.IsValid) return null;
            Settlement best = null;
            float bd = float.MaxValue;
            foreach (Settlement s in Settlement.All)
            {
                if (!(s.IsTown || s.IsCastle || s.IsVillage)) continue;
                float d = (s.Position.ToVec2() - at).LengthSquared;
                if (d < bd) { bd = d; best = s; }
            }
            return best;
        }

        private static FieldInfo[] FieldsOf(Type t)
        {
            if (Fields.TryGetValue(t, out FieldInfo[] fs)) return fs;
            var list = new List<FieldInfo>();
            for (Type x = t; x != null && x != typeof(object); x = x.BaseType)
            {
                foreach (FieldInfo fi in x.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    Type ft = fi.FieldType;
                    if (typeof(Hero).IsAssignableFrom(ft) || typeof(IFaction).IsAssignableFrom(ft) || typeof(Settlement).IsAssignableFrom(ft) ||
                        typeof(MobileParty).IsAssignableFrom(ft) || typeof(PartyBase).IsAssignableFrom(ft) || ft == typeof(object))
                        list.Add(fi);
                }
            }
            // Settlements first (they place the fact), then the rest in declaration order.
            fs = list.OrderBy(fi => typeof(Settlement).IsAssignableFrom(fi.FieldType) ? 0 : 1).ToArray();
            Fields[t] = fs;
            return fs;
        }
    }
}
