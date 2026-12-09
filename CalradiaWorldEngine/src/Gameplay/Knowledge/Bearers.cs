using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Party.PartyComponents;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.Knowledge
{
    /// <summary>
    /// R-160 living letters (tools/design/LIVING_LETTERS.md; switch living_letters): a companion of the player's party carries a letter
    /// herself, at the head of a courier party (CustomPartyComponent, as Couriers' hired riders) with up to two of the player's mounted
    /// troops as escort. She leads it (native AddHeroToPartyAction, then ChangePartyLeader: the hero-leader path native's own
    /// CreateCustomPartyWithPartyTemplate(..., leader) takes), so PartyPresence shows her own character riding at its head.
    /// HandBack puts her and the escort back in the player's party and ends the courier party; a party with a bearer is never
    /// destroyed with her in it.
    /// </summary>
    internal static class Bearers
    {
        public const int MaxEscorts = 2;

        /// <summary>Who may carry a letter: a living companion in the player's party, not wounded, not a prisoner, not governing.</summary>
        public static bool CanCarry(Hero h, out string why)
        {
            why = "";
            if (h == null || !h.IsAlive) { why = "there is no one to send"; return false; }
            if (!h.IsPlayerCompanion || h == Hero.MainHero) { why = $"{h.Name} is not one of your companions"; return false; }
            if (h.PartyBelongedTo != MobileParty.MainParty) { why = $"{h.Name} is not riding with you"; return false; }
            if (h.IsWounded) { why = $"{h.Name} is wounded"; return false; }
            if (h.IsPrisoner) { why = $"{h.Name} is held captive"; return false; }
            if (MobileParty.MainParty.MapEvent != null) { why = "not in the middle of a fight"; return false; }
            return true;
        }

        /// <summary>The escort: the player's lowest-tier healthy mounted troops (heroes never), up to <paramref name="max"/>.</summary>
        public static List<(CharacterObject Troop, int Count)> PickEscort(TroopRoster roster, int max)
        {
            var list = new List<(CharacterObject, int)>();
            int left = max;
            foreach (TroopRosterElement e in roster.GetTroopRoster().Where(x => !x.Character.IsHero && x.Character.IsMounted && x.Number - x.WoundedNumber > 0)
                                                   .OrderBy(x => x.Character.Tier))
            {
                if (left <= 0) break;
                int n = Math.Min(left, e.Number - e.WoundedNumber);
                list.Add((e.Character, n));
                left -= n;
            }
            return list;
        }

        /// <summary>Raises her courier party beside the player and moves her and her escort into it. Null (with why) if she can't go;
        /// nothing is moved then.</summary>
        public static MobileParty Raise(Hero bearer, int escorts, float speed, out string why)
        {
            if (!CanCarry(bearer, out why)) return null;
            MobileParty main = MobileParty.MainParty;
            List<(CharacterObject Troop, int Count)> escort = PickEscort(main.MemberRoster, Math.Max(0, Math.Min(MaxEscorts, escorts)));
            TroopRoster troops = TroopRoster.CreateDummyTroopRoster();
            foreach ((CharacterObject c, int n) in escort) troops.AddToCounts(c, n);
            Settlement near = main.CurrentSettlement ?? LogFacts.Nearest(main.Position.ToVec2());
            CampaignVec2 start = main.CurrentSettlement != null && main.CurrentSettlement.GatePosition.IsValid() ? main.CurrentSettlement.GatePosition : main.Position;
            MobileParty p = null;
            try
            {
                TextObject name = new TextObject("{=cwe_letter_bearer}{BEARER}, with a letter");
                name.SetTextVariable("BEARER", bearer.Name);
                p = CustomPartyComponent.CreateCustomPartyWithTroopRoster(start, 0.5f, near ?? Settlement.All.First(s => s.IsTown), name, Clan.PlayerClan,
                    troops, TroopRoster.CreateDummyTroopRoster(), bearer, "", "", speed, true);
                foreach ((CharacterObject c, int n) in escort) main.MemberRoster.AddToCounts(c, -n);
                AddHeroToPartyAction.Apply(bearer, p, false);
                p.ChangePartyLeader(bearer);
                p.Ai.SetDoNotMakeNewDecisions(true);
                // Provisions for the road (the letter's cost pays for them): a party led by one of the player's clan eats like any other.
                p.ItemRoster.AddToCounts(DefaultItems.Grain, 2);
                ShowHandOver(main, p, p);
                Log.Info($"letters: {bearer.Name} sets out leading {p.StringId} ({p.MemberRoster.TotalManCount} riders, escort {string.Join(", ", escort.Select(x => x.Count + " " + x.Troop.Name))}), leader {p.LeaderHero?.Name}");
                return p;
            }
            catch (Exception ex)
            {
                why = "she could not set out";
                Log.Info($"letters: raising {bearer?.Name}'s party failed: {ex.GetType().Name}: {ex.Message}");
                if (p != null) HandBack(p, "the setting out failed");
                return null;
            }
        }

        /// <summary>R-160 delta (living_letters_any_bearer): a heroless bearer's party -- a soldier and his comrade taken from the player's
        /// roster (fromRoster), or a hired man raised where he stands: a runner, a boy, a pilgrim, a lord's man (under clan's banner).
        /// Null (with why) if none could be raised; nothing is moved then.</summary>
        public static MobileParty RaiseHired(CharacterObject troop, int count, bool fromRoster, Clan clan, Settlement home, string called, float speed, out string why)
        {
            why = "";
            MobileParty main = MobileParty.MainParty;
            if (troop == null || count <= 0 || main == null) { why = "there is no one to send"; return null; }
            if (fromRoster && main.MemberRoster.GetTroopRoster().Where(x => x.Character == troop).Sum(x => x.Number - x.WoundedNumber) < count)
            {
                why = "there are not enough fit men of that kind";
                return null;
            }
            TroopRoster troops = TroopRoster.CreateDummyTroopRoster();
            troops.AddToCounts(troop, count);
            Settlement near = main.CurrentSettlement ?? home ?? LogFacts.Nearest(main.Position.ToVec2());
            CampaignVec2 start = main.CurrentSettlement != null && main.CurrentSettlement.GatePosition.IsValid() ? main.CurrentSettlement.GatePosition : main.Position;
            MobileParty p = null;
            try
            {
                TextObject name = new TextObject("{=cwe_letter_bearer}{BEARER}, with a letter");
                name.SetTextVariable("BEARER", called);
                p = CustomPartyComponent.CreateCustomPartyWithTroopRoster(start, 0.5f, near ?? Settlement.All.First(s => s.IsTown), name, clan ?? Clan.PlayerClan,
                    troops, TroopRoster.CreateDummyTroopRoster(), null, "", "", speed, true);
                if (fromRoster) main.MemberRoster.AddToCounts(troop, -count);
                p.Ai.SetDoNotMakeNewDecisions(true);
                p.ItemRoster.AddToCounts(DefaultItems.Grain, 1);
                if (fromRoster) ShowHandOver(main, p, p);
                Log.Info($"letters: {called} sets out ({p.StringId}, {count} {troop.Name}, {(fromRoster ? "from the roster" : "hired")}, {clan?.Name})");
                return p;
            }
            catch (Exception ex)
            {
                why = "he could not set out";
                Log.Info($"letters: raising {called}'s party failed: {ex.GetType().Name}: {ex.Message}");
                if (p != null && p.IsActive) { try { DestroyPartyAction.Apply(null, p); } catch (Exception) { } }
                return null;
            }
        }

        /// <summary>A hired bearer done with his errand rides off: his party ends (out of sight by then, or the talk is over).</summary>
        public static void Dismiss(MobileParty p, string reason)
        {
            if (p == null || !p.IsActive) return;
            try { DestroyPartyAction.Apply(null, p); Log.Info($"letters: {p.Name} rides off home ({reason})"); }
            catch (Exception ex) { Log.Info($"letters: dismissing {p.Name} failed: {ex.GetType().Name}: {ex.Message}"); }
        }

        /// <summary>In the world her own rider and her escort's go over from one column to the other where they stand, so the player
        /// watches her ride out and ride in (PartyPresence.HandOver). roster: her party's, read while it still holds them.</summary>
        private static void ShowHandOver(MobileParty from, MobileParty to, MobileParty hers)
        {
            try
            {
                Party.PartyPresence pp = Party.PartyPresence.Instance;
                if (pp == null) return;
                var who = new List<CharacterObject>();
                foreach (TroopRosterElement e in hers.MemberRoster.GetTroopRoster())
                    for (int i = 0; i < e.Number - e.WoundedNumber; i++) who.Add(e.Character);
                pp.HandOver(from, to, who);
            }
            catch (Exception ex) { Log.Info($"letters: the riders did not go over in the world: {ex.GetType().Name}: {ex.Message}"); }
        }

        /// <summary>Her party's bearer (its leader, or a companion of the player's clan in its roster).</summary>
        public static Hero BearerOf(MobileParty p) =>
            p?.LeaderHero ?? p?.MemberRoster.GetTroopRoster().Select(e => e.Character).FirstOrDefault(c => c.IsHero && c.HeroObject.IsPlayerCompanion)?.HeroObject;

        /// <summary>A bearer with no party left (hers was lost and she got away) rejoins the player's party alone.</summary>
        public static bool Return(Hero bearer, string reason)
        {
            MobileParty main = MobileParty.MainParty;
            if (bearer == null || main == null || !bearer.IsAlive || bearer.IsPrisoner) return false;
            try
            {
                // (Native leaves the leader of a beaten party a fugitive, and may have lodged her in a town since.)
                if (bearer.CurrentSettlement != null) LeaveSettlementAction.ApplyForCharacterOnly(bearer);
                if (bearer.HeroState == Hero.CharacterStates.Fugitive) bearer.ChangeState(Hero.CharacterStates.Active);
                if (bearer.PartyBelongedTo != main) AddHeroToPartyAction.Apply(bearer, main, false);
                Log.Info($"letters: {bearer.Name} rejoins alone ({reason})");
                return true;
            }
            catch (Exception ex)
            {
                Log.Info($"letters: {bearer.Name} could not rejoin ({reason}): {ex.GetType().Name}: {ex.Message}");
                return false;
            }
        }

        /// <summary>She and her escort rejoin the player's party; the courier party ends. Safe on a party already emptied or gone.</summary>
        public static bool HandBack(MobileParty p, string reason)
        {
            if (p == null) return false;
            MobileParty main = MobileParty.MainParty;
            Hero bearer = BearerOf(p);
            int men = 0;
            try
            {
                if (p.IsActive && main != null)
                {
                    ShowHandOver(p, main, p);
                    foreach (TroopRosterElement e in p.MemberRoster.GetTroopRoster().Where(x => !x.Character.IsHero).ToList())
                    {
                        main.MemberRoster.AddToCounts(e.Character, e.Number, false, e.WoundedNumber);
                        p.MemberRoster.AddToCounts(e.Character, -e.Number, false, -e.WoundedNumber);
                        men += e.Number;
                    }
                    if (bearer != null)
                    {
                        if (p.LeaderHero == bearer) p.RemovePartyLeader();
                        if (bearer.IsAlive && !bearer.IsPrisoner) AddHeroToPartyAction.Apply(bearer, main, false);
                    }
                    DestroyPartyAction.Apply(null, p);
                }
                Log.Info($"letters: {bearer?.Name} rejoins with {men} escort ({reason})");
                return true;
            }
            catch (Exception ex)
            {
                Log.Info($"letters: handing back {bearer?.Name} failed ({reason}): {ex.GetType().Name}: {ex.Message}");
                return false;
            }
        }
    }
}
