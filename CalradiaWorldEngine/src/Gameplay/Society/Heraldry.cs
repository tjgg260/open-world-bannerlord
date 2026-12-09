using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Society
{
    /// <summary>
    /// Recognising people by heraldry instead of names (WISHLIST_SOCIETY_WAR.md section 10; battle_settings
    /// <c>society_heraldry</c>). Decisions taken (the doc's proposals): strangers stay unnamed until met; the native
    /// Alt overhead banners in battle are left as they are.
    /// <list type="bullet">
    /// <item>The focus name (native HUD) of a stranger is a description: "a lord in red and white", with "of the dey
    /// Meroc" once the player knows that clan's arms; "a Vlandian sergeant, the dey Meroc's man"; "a merchant". The
    /// name shows once the player has met the hero (Hero.HasMet), been introduced, or for their own clan.</item>
    /// <item>Arms are learned by meeting a hero of the clan, or from a companion who knows them (same culture, or
    /// Scouting 75+): "Ira: Those are the colours of the dey Meroc." Kept in <see cref="SocietyBehavior"/>.</item>
    /// <item>Lords' parties walk in their clan's colours (PartyPresence asks <see cref="ColoursFor"/>), not their
    /// realm's, so two clans of one realm can be told apart.</item>
    /// </list>
    /// </summary>
    public class HeraldryLogic : MissionLogic
    {
        public static HeraldryLogic Instance => Mission.Current?.GetMissionBehavior<HeraldryLogic>();

        public int Described { get; private set; }
        public string LastDescription { get; private set; }
        public int Learned { get; private set; }
        private Agent _lastFocused;

        public override void OnBehaviorInitialize()
        {
            base.OnBehaviorInitialize();
            // (Callbacks run newest first: this one before the interaction hub's, which asks NameFor itself.)
            Mission.FocusableObjectInformationProvider.AddInfoCallback(GetTexts);
        }

        public override void OnRemoveBehavior()
        {
            // (Mission.EndMissionInternal has already finalized the provider and nulled its lists when the mission is over.)
            if (Mission.CurrentState != Mission.State.Over) Mission.FocusableObjectInformationProvider?.RemoveInfoCallback(GetTexts);
            base.OnRemoveBehavior();
        }

        public override void OnFocusGained(Agent agent, IFocusable focusableObject, bool isInteractable)
        {
            if (!BattleSettings.SocietyHeraldry || agent != Mission.MainAgent || !(focusableObject is Agent other) || other == _lastFocused) return;
            _lastFocused = other;
            try { CompanionNames(other); } catch (Exception e) { Log.Info($"heraldry: naming arms failed: {e.Message}"); }
        }

        private void GetTexts(Agent requester, IFocusable focusable, bool isInteractable, out FocusableObjectInformation info)
        {
            info = default(FocusableObjectInformation);
            if (!BattleSettings.SocietyHeraldry || requester != Mission.MainAgent || !(focusable is Agent a) || !a.IsHuman || a == requester) return;
            if (Mission.Mode == MissionMode.Conversation || Mission.Mode == MissionMode.Barter) return;
            if (Interaction.InteractionHub.Instance?.HandlerFor(a, out _) != null) return;   // the hub's prompt (it names by NameFor)
            if (Known(a)) return;   // native text
            info.PrimaryInteractionText = Describe(a);
            info.IsActive = true;
        }

        /// <summary>A companion who knows the arms of a stranger's clan names them, once per clan.</summary>
        private void CompanionNames(Agent a)
        {
            Clan clan = ClanOf(a);
            SocietyBehavior sb = SocietyBehavior.Instance;
            if (clan == null || sb == null || clan == Clan.PlayerClan || sb.D.KnownClans.Contains(clan.StringId)) return;
            if (clan.Heroes.Any(h => h.HasMet))
            {
                Learn(clan, null);
                return;
            }
            Hero teller = MobileParty.MainParty.MemberRoster.GetTroopRoster().Where(e => e.Character.IsHero && e.Character.HeroObject != Hero.MainHero)
                .Select(e => e.Character.HeroObject)
                .FirstOrDefault(h => h.Culture == clan.Culture || h.GetSkillValue(DefaultSkills.Scouting) >= 75);
            if (teller != null) Learn(clan, teller);
        }

        public void Learn(Clan clan, Hero teller)
        {
            SocietyBehavior sb = SocietyBehavior.Instance;
            if (sb == null || clan == null || !sb.D.KnownClans.Add(clan.StringId)) return;
            Learned++;
            string text = teller != null ? $"{teller.FirstName ?? teller.Name}: \"Those are the colours of {clan.Name}.\"" : $"You know those arms: {clan.Name}.";
            InformationManager.DisplayMessage(new InformationMessage(text));
            Log.Info($"heraldry: learned the arms of {clan.Name} ({(teller != null ? "from " + teller.Name : "met one of them")})");
        }

        // ------------------------------------------------------------------ the model

        /// <summary>Whether the player knows who this is (their name is shown).</summary>
        public static bool Known(Agent a)
        {
            if (!(a.Character is CharacterObject c)) return true;
            if (a.Team != null && a.Team == Mission.Current?.PlayerTeam && !c.IsHero) return true;   // your own men: their troop name
            if (!c.IsHero) return false;
            Hero h = c.HeroObject;
            if (h == null || h == Hero.MainHero || h.Clan == Clan.PlayerClan || h.HasMet) return true;
            return SocietyBehavior.Instance?.D.Introduced.Contains(h.StringId) == true;
        }

        /// <summary>The focus name: the agent's own when known, else a description.</summary>
        public static TextObject NameFor(Agent a)
        {
            if (a != null && Alive.Tales.Instance?.NameOf(a) != null) return a.NameTextObject;   // someone from a wayside tale goes by their name
            if (!BattleSettings.SocietyHeraldry || a == null || Known(a)) return a?.NameTextObject ?? TextObject.GetEmpty();
            return Describe(a);
        }

        public static TextObject Describe(Agent a)
        {
            string s = DescribeText(a);
            HeraldryLogic self = Instance;
            if (self != null)
            {
                self.Described++;
                self.LastDescription = s;
            }
            return new TextObject("{=!}" + s);
        }

        public static string DescribeText(Agent a)
        {
            if (!(a.Character is CharacterObject c)) return a.Name;
            Clan clan = ClanOf(a);
            bool knowsArms = clan != null && SocietyBehavior.Instance?.D.KnownClans.Contains(clan.StringId) == true;
            (uint c1, uint c2) = clan != null ? (clan.Color, clan.Color2) : (0u, 0u);
            string colours = clan != null ? $"in {ColourName(c1)}{(ColourName(c2) != ColourName(c1) ? " and " + ColourName(c2) : "")}" : null;
            string culture = c.Culture != null ? Adjective(c.Culture) : null;
            if (c.IsHero && c.HeroObject != null)
            {
                Hero h = c.HeroObject;
                if (h.IsLord)
                {
                    string who = h.IsFemale ? "a lady" : "a lord";
                    return knowsArms ? $"{who} of {clan.Name}" : $"{who}{(colours != null ? " " + colours : "")}{(culture != null ? $" ({culture})" : "")}";
                }
                if (h.IsNotable) return Article(OccupationName(h.Occupation));
                if (h.IsWanderer) return h.IsFemale ? "a travelling woman" : "a traveller";
                return h.IsFemale ? "a woman" : "a man";
            }
            // Troops: their kind (the troop name says nothing of the person) and whose they are.
            string kind = c.Name.ToString();
            if (c.Occupation == Occupation.Guard || c.Occupation == Occupation.PrisonGuard || c.Occupation == Occupation.Soldier)
            {
                var here = TaleWorlds.CampaignSystem.Settlements.Settlement.CurrentSettlement;
                if (here != null && clan == null) return $"{Article(kind)} in {here.Name}'s colours";
            }
            if (clan == null) return Article(kind);
            return knowsArms ? $"{Article(kind)}, {clan.Name}'s man" : $"{Article(kind)} {colours}";
        }

        /// <summary>The clan an agent serves: a hero's own; a walker's party leader's (PartyPresence), or its origin's party.</summary>
        public static Clan ClanOf(Agent a)
        {
            if (a.Character is CharacterObject c && c.IsHero && c.HeroObject?.Clan != null) return c.HeroObject.Clan;
            MobileParty p = Party.PartyPresence.Instance?.PartyOf(a);
            if (p == null && a.Origin?.BattleCombatant is PartyBase pb) p = pb.MobileParty;
            Clan clan = p?.LeaderHero?.Clan ?? p?.ActualClan;
            return clan != null && !clan.IsBanditFaction ? clan : null;
        }

        /// <summary>A lord's host described as a stranger sees it (scouts_banner): by its colours, or by its clan once the arms are
        /// known; null when the player knows the lord (or it is no lord's host), so the name stands.</summary>
        public static string DescribeParty(MobileParty p)
        {
            if (!BattleSettings.SocietyHeraldry || !BattleSettings.ScoutsBanner || p == null) return null;
            Hero h = p.LeaderHero;
            if (h == null || !h.IsLord || h == Hero.MainHero || h.Clan == null || h.Clan == Clan.PlayerClan || h.Clan.IsBanditFaction || h.HasMet) return null;
            if (SocietyBehavior.Instance?.D.Introduced.Contains(h.StringId) == true) return null;
            string kind = p.Army != null ? "an army" : "a host";
            if (SocietyBehavior.Instance?.D.KnownClans.Contains(h.Clan.StringId) == true) return $"{kind} of {h.Clan.Name}";
            string c1 = ColourName(h.Clan.Color), c2 = ColourName(h.Clan.Color2);
            return $"{kind} in {c1}{(c2 != c1 ? " and " + c2 : "")} colours";
        }

        /// <summary>Clothing colours for a party's men: the leader's clan (a lord's party), else its realm's.</summary>
        public static bool ColoursFor(MobileParty party, out uint c1, out uint c2)
        {
            c1 = c2 = 0;
            if (!BattleSettings.SocietyHeraldry) return false;
            Clan clan = party?.LeaderHero?.Clan;
            if (clan == null || clan.IsBanditFaction) return false;
            c1 = clan.Color;
            c2 = clan.Color2;
            return true;
        }

        private static readonly (string Name, int R, int G, int B)[] Palette =
        {
            ("white", 235, 235, 230), ("grey", 128, 128, 128), ("black", 25, 25, 25), ("red", 190, 30, 30), ("crimson", 120, 15, 30),
            ("orange", 220, 120, 30), ("gold", 210, 170, 50), ("yellow", 235, 220, 60), ("green", 50, 140, 50), ("dark green", 20, 70, 30),
            ("teal", 30, 120, 120), ("blue", 40, 80, 190), ("dark blue", 20, 30, 90), ("purple", 110, 40, 130), ("brown", 110, 70, 35),
        };

        /// <summary>The nearest plain colour name to an ARGB colour.</summary>
        public static string ColourName(uint argb)
        {
            int r = (int)((argb >> 16) & 0xFF), g = (int)((argb >> 8) & 0xFF), b = (int)(argb & 0xFF);
            return Palette.OrderBy(p => (p.R - r) * (p.R - r) * 3 + (p.G - g) * (p.G - g) * 4 + (p.B - b) * (p.B - b) * 2).First().Name;
        }

        private static string Adjective(CultureObject culture)
        {
            switch (culture.StringId)
            {
                case "empire": return "Imperial";
                case "vlandia": return "Vlandian";
                case "sturgia": return "Sturgian";
                case "battania": return "Battanian";
                case "khuzait": return "Khuzait";
                case "aserai": return "Aserai";
                case "nord": return "Nord";
                default: return culture.Name.ToString();
            }
        }

        private static string OccupationName(Occupation o)
        {
            switch (o)
            {
                case Occupation.Merchant: return "merchant";
                case Occupation.Artisan: return "artisan";
                case Occupation.GangLeader: return "hard-looking man";
                case Occupation.Headman: return "headman";
                case Occupation.RuralNotable: return "landowner";
                case Occupation.Preacher: return "preacher";
                default: return "notable";
            }
        }

        private static string Article(string noun)
        {
            if (string.IsNullOrEmpty(noun)) return noun;
            return ("aeiouAEIOU".IndexOf(noun[0]) >= 0 ? "an " : "a ") + noun;
        }
    }
}
