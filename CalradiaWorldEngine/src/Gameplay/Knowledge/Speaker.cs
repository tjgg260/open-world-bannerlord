using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Knowledge
{
    public enum Role { Lord, Notable, Headman, Companion, Wanderer, Tavernkeeper, Merchant, Caravan, Soldier, Villager, Townsfolk }

    /// <summary>
    /// Who is answering (WISHLIST_SOCIETY_WAR.md D.4): their role (native Occupation and hero flags), where they are and
    /// what that place and their party know, their culture, and how far they can be trusted. Relation and honour
    /// (DefaultTraits.Honor) for heroes, a seeded honesty for everyone else; a speaker of a realm at war with the
    /// player's is guarded. Decision D.1 (doc): NPCs can lie on purpose, but only the dishonest and the hostile, and
    /// a paid answer is never a lie.
    /// </summary>
    public sealed class Speaker
    {
        public Hero Hero;
        public CharacterObject Character;
        public Settlement Where;
        public MobileParty Party;
        public Role Role;
        public CultureObject Culture;
        public int Relation, Honor, Seed;
        public bool Hostile;

        public string Name => Hero?.Name?.ToString() ?? Character?.Name?.ToString() ?? "someone";

        /// <summary>"the innkeeper at Epicrotea", "Lord Garios": as the player will remember the source.</summary>
        public string Source
        {
            get
            {
                string at = Where != null ? $" at {Where.Name}" : "";
                switch (Role)
                {
                    case Role.Lord: case Role.Notable: case Role.Headman: case Role.Companion: case Role.Wanderer: return Name;
                    case Role.Tavernkeeper: return "the innkeeper" + at;
                    case Role.Caravan: return "a caravan master" + (Party != null ? $" of {Party.Name}" : "");
                    case Role.Merchant: return "a merchant" + at;
                    case Role.Soldier: return "a soldier" + at;
                    case Role.Villager: return "a villager" + at;
                    default: return "a townsman" + at;
                }
            }
        }

        public static Speaker Current()
        {
            Hero h = Hero.OneToOneConversationHero;
            CharacterObject c = CharacterObject.OneToOneConversationCharacter ?? h?.CharacterObject;
            if (c == null) return null;
            MobileParty party = MobileParty.ConversationParty ?? h?.PartyBelongedTo;
            Settlement where = Settlement.CurrentSettlement ?? h?.CurrentSettlement ?? MobileParty.MainParty?.CurrentSettlement;
            if (where == null && MobileParty.MainParty != null) where = LogFacts.Nearest(MobileParty.MainParty.Position.ToVec2());
            var s = new Speaker { Hero = h, Character = c, Where = where, Party = party == MobileParty.MainParty ? null : party, Culture = c.Culture };
            s.Role = RoleOf(h, c, party);
            s.Seed = (c.StringId + (where?.StringId ?? "")).GetHashCode() & 0x7fffffff;
            if (h != null)
            {
                s.Relation = h.GetRelationWithPlayer() is float r ? (int)r : 0;
                s.Honor = h.GetTraitLevel(DefaultTraits.Honor);
            }
            else
            {
                s.Relation = 0;
                s.Honor = s.Seed % 5 - 1;   // -1..3: most plain folk are honest
            }
            IFaction theirs = h?.MapFaction ?? party?.MapFaction ?? where?.MapFaction;
            s.Hostile = theirs != null && Hero.MainHero?.MapFaction != null && theirs.IsAtWarWith(Hero.MainHero.MapFaction);
            return s;
        }

        private static Role RoleOf(Hero h, CharacterObject c, MobileParty party)
        {
            if (h != null)
            {
                if (h.Clan == Clan.PlayerClan || h.PartyBelongedTo == MobileParty.MainParty) return Role.Companion;
                if (h.IsLord) return Role.Lord;
                if (h.IsHeadman) return Role.Headman;
                if (h.IsNotable) return h.IsMerchant ? Role.Merchant : Role.Notable;
                if (h.IsWanderer) return Role.Wanderer;
            }
            if (party != null && party.IsCaravan) return Role.Caravan;
            switch (c.Occupation)
            {
                case Occupation.Tavernkeeper: return Role.Tavernkeeper;
                case Occupation.Merchant: case Occupation.Artisan: case Occupation.ShopWorker: return Role.Merchant;
                case Occupation.Soldier: case Occupation.Guard: case Occupation.PrisonGuard: case Occupation.Mercenary: return Role.Soldier;
                case Occupation.Villager: case Occupation.Headman: case Occupation.RuralNotable: return Role.Villager;
                default: return party != null && party.IsVillager ? Role.Villager : Role.Townsfolk;
            }
        }

        /// <summary>What this speaker can know: their party's and their place's talk, their realm's proclamations.</summary>
        public IEnumerable<Fact> Knows()
        {
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (k == null) return Enumerable.Empty<Fact>();
            var set = new HashSet<Fact>(k.HeldBy(Hero, Where));
            if (Party != null) foreach (Fact f in k.HeldBy(Party)) set.Add(f);
            return set;
        }

        /// <summary>Whether this answer is a deliberate lie (never when paid).</summary>
        public bool Lies(bool paid, int salt)
        {
            if (paid || Role == Role.Companion) return false;
            int dishonesty = (Hostile ? 2 : 0) + (Relation < -10 ? 1 : 0) + (Honor < 0 ? 1 : 0) + (Honor < -1 ? 1 : 0);
            if (dishonesty < 2) return false;
            return new Random(Seed + salt * 7919 + (int)CampaignTime.Now.ToDays).Next(10) < dishonesty * 2;
        }

        /// <summary>How well this speaker knows the way to a place: 1 at home, less far off, by role.</summary>
        public float Familiarity(Settlement target)
        {
            if (Where == null || target == null) return 0.3f;
            float d = (target.Position.ToVec2() - Where.Position.ToVec2()).Length;
            float roam;
            switch (Role)
            {
                case Role.Caravan: case Role.Merchant: case Role.Lord: case Role.Wanderer: roam = 900f; break;
                case Role.Soldier: case Role.Companion: roam = 600f; break;
                case Role.Tavernkeeper: roam = 500f; break;
                default: roam = 250f; break;
            }
            float f = d < roam ? 1f : Math.Max(0.2f, roam / d);
            if (Culture != null && target.Culture == Culture) f = Math.Min(1f, f + 0.2f);
            return f;
        }
    }
}
