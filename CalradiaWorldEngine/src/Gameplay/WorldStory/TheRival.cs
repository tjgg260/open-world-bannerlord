using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.WorldStory
{
    /// <summary>
    /// The rival: one named lord, chosen near the player for ambition and ability rather than rank, whose rise the world keeps telling. Each step is a real gain, by native means: renown, then
    /// influence and gold, then a fief from the ruler's own, then a claim like anyone's. He can die, lose, or win; then in time there is another. He doesn't know the player exists until the player
    /// makes him notice. It is the same world either way: he's only the one you're told about.
    /// </summary>
    internal static class TheRival
    {
        /// <summary>Between his steps, in campaign days: about one a 6 play hours.</summary>
        private const double StepDays = 7.5, NextRivalDays = 14;
        public const int LastStage = 4;

        public static void Daily(StoryData d, double now)
        {
            if (!BattleSettings.WorldStoryRival) return;
            RivalState r = d.Rival;
            if (r == null)
            {
                if (d.Stamps.TryGetValue("rival", out double next) && now < next) return;
                d.Stamps["rival"] = now + 2 * 24;
                Choose(d, now);
                return;
            }
            Hero h = Hero.Find(r.Hero ?? "");
            if (h == null || !h.IsAlive)
            {
                Tell(r, h, "dead");
                d.Rival = null;
                d.Stamps["rival"] = now + NextRivalDays * 24;
                return;
            }
            if (now < r.NextStep) return;
            r.NextStep = now + StepDays * 24;
            Clan clan = h.Clan;
            if (clan == null || clan == Clan.PlayerClan || clan.IsEliminated) return;
            Kingdom k = clan.Kingdom;
            switch (r.Stage)
            {
                case 0:
                    clan.AddRenown(120f, false);
                    r.Stage = 1;
                    Tell(r, h, "name");
                    break;
                case 1:
                    clan.AddRenown(120f, false);
                    ChangeClanInfluenceAction.Apply(clan, 150f);
                    h.ChangeHeroGold(15000);
                    r.Stage = 2;
                    Tell(r, h, "friends");
                    break;
                case 2:
                {
                    clan.AddRenown(150f, false);
                    r.Stage = 3;
                    Settlement gift = k?.RulingClan != null && k.RulingClan != clan && k.RulingClan != Clan.PlayerClan && k.RulingClan.Settlements.Count(s => s.IsCastle) >= 2 && clan.Fiefs.Count == 0
                        ? k.RulingClan.Settlements.Where(s => s.IsCastle && !s.IsUnderSiege && s.Party.MapEvent == null).OrderBy(s => s.Town.Prosperity).FirstOrDefault() : null;
                    if (gift != null)
                    {
                        ChangeOwnerOfSettlementAction.ApplyByGift(gift, h);
                        Tell(r, h, "fief", gift);
                    }
                    else Tell(r, h, "renown");
                    break;
                }
                case 3:
                {
                    clan.AddRenown(150f, false);
                    r.Stage = LastStage;
                    if (k != null && k.Leader != h && k.Leader != null && k.Leader != Hero.MainHero)
                    {
                        Claim c = ClaimLayer.Add(d, ClaimKinds.ElectedRival, h, k, 0.7f, now);
                        if (c != null) c.Ripeness = Math.Max(c.Ripeness, ClaimLayer.WhisperAt);
                    }
                    Tell(r, h, "claim");
                    break;
                }
            }
        }

        private static void Choose(StoryData d, double now)
        {
            Vec2 me = MobileParty.MainParty?.Position.ToVec2() ?? Vec2.Zero;
            Hero best = null;
            float bestScore = float.MinValue;
            foreach (Clan clan in Clan.All)
            {
                if (!ClaimLayer.Eligible(clan) || clan.Kingdom == null || clan.Kingdom.RulingClan == clan || clan.Tier > 4 || clan.IsRebelClan) continue;
                Hero h = clan.Leader;
                if (h.Age < 20f || h.Age > 48f || h.IsPrisoner) continue;
                float score = h.GetTraitLevel(DefaultTraits.Calculating) * 30f - h.GetTraitLevel(DefaultTraits.Honor) * 15f +
                              (h.GetSkillValue(DefaultSkills.Leadership) + h.GetSkillValue(DefaultSkills.Tactics) + h.GetSkillValue(DefaultSkills.Steward)) * 0.2f;
                Vec2 at = Knowledge.LogFacts.WhereIs(h);
                if (at.IsValid) score -= (at - me).Length * 0.05f;   // (someone whose name the player's corner of the map would be hearing)
                score += MBRandom.RandomFloat * 20f;
                if (score > bestScore) { bestScore = score; best = h; }
            }
            if (best == null) return;
            d.Rival = new RivalState { Hero = best.StringId, HeroName = best.Name?.ToString(), Clan = best.Clan?.StringId, ClanName = best.Clan?.Name?.ToString(), Since = now, NextStep = now + StepDays * 24 };
            Log.Info($"claims: the rival is {best.Name} of {best.Clan?.Name}");
            Tell(d.Rival, best, "first");
        }

        private static void Tell(RivalState r, Hero h, string step, Settlement at = null)
        {
            var e = new WorldEvent(WorldEventKind.RivalRose, 1) { Source = "claims", Detail = step, Hero = r.Hero, HeroName = r.HeroName, Clan = r.Clan, ClanName = r.ClanName };
            e.WithKingdom(h?.Clan?.Kingdom);
            if (h != null) e.At(Knowledge.LogFacts.WhereIs(h));
            if (at != null) e.WithSettlement(at);
            WorldStoryBehavior.Instance?.Emit(e);
        }
    }

    /// <summary>
    /// The player's part, spoken: a claimant can be told you'd stand with them; the ruler they threaten can be told you'd see it stopped. A word and a push, and it goes on without you. Fighting counts too:
    /// beating one side's lords in the field shifts how the other side's claim stands. Everyone speaks of it in templated lines with a stable id; nobody calls you anything special.
    /// </summary>
    internal static class ClaimTalk
    {
        private static Claim _claim;

        private static StoryData Data => WorldStoryBehavior.Instance?.Data;

        /// <summary>The live claim of the hero being spoken to.</summary>
        private static Claim OfClaimant()
        {
            Hero h = Hero.OneToOneConversationHero;
            return h == null || Data == null ? null : ClaimLayer.Active(Data).FirstOrDefault(c => c.Hero == h.StringId && c.Stage != ClaimStages.Latent);
        }

        /// <summary>The live claim on the realm of the ruler being spoken to.</summary>
        private static Claim OnRuler()
        {
            Hero h = Hero.OneToOneConversationHero;
            Kingdom k = h?.Clan?.Kingdom;
            return h == null || Data == null || k == null || k.Leader != h ? null : ClaimLayer.Active(Data).Where(c => c.Realm == k.StringId && c.Stage != ClaimStages.Latent).OrderByDescending(c => c.Ripeness).FirstOrDefault();
        }

        internal static void AddDialogs(CampaignGameStarter st)
        {
            st.AddPlayerLine("cwe_ws_back_claim", "hero_main_options", "cwe_ws_back_reply", "{=cwe_ws_back_p}They say you have a right to {REALM}. If it comes to that, I'd stand with you.",
                () =>
                {
                    if (!ClaimLayer.On) return false;
                    _claim = OfClaimant();
                    if (_claim == null || _claim.PlayerSpoke) return false;
                    MBTextManager.SetTextVariable("REALM", _claim.RealmName ?? "");
                    return true;
                }, () => Speak(1), 124);
            st.AddDialogLine("cwe_ws_back_line", "cwe_ws_back_reply", "hero_main_options", "{=cwe_ws_back_n}Words are cheap, but I've had fewer of them than I'd like. I'll remember who offered.", null, null);
            st.AddPlayerLine("cwe_ws_stop_claim", "hero_main_options", "cwe_ws_stop_reply", "{=cwe_ws_stop_p}{WHO} is telling people {REALM} ought to be theirs. I'd see it stopped.",
                () =>
                {
                    if (!ClaimLayer.On) return false;
                    _claim = OnRuler();
                    if (_claim == null || _claim.PlayerSpoke) return false;
                    MBTextManager.SetTextVariable("WHO", _claim.HeroName ?? "");
                    MBTextManager.SetTextVariable("REALM", _claim.RealmName ?? "");
                    return true;
                }, () => Speak(-1), 124);
            st.AddDialogLine("cwe_ws_stop_line", "cwe_ws_stop_reply", "hero_main_options", "{=cwe_ws_stop_n}Then bring me more than talk. I know what's being said, and who's saying it.", null, null);
            st.AddPlayerLine("cwe_ws_rival_p", "hero_main_options", "cwe_ws_rival_reply", "{=cwe_ws_rival_p}They talk about you in every town I ride through.",
                () => ClaimLayer.On && Data?.Rival != null && !Data.Rival.PlayerSpoke && Hero.OneToOneConversationHero?.StringId == Data.Rival.Hero, () =>
                {
                    Data.Rival.PlayerSpoke = true;
                    ChangeRelationAction.ApplyPlayerRelation(Hero.OneToOneConversationHero, 1, false, false);
                }, 124);
            st.AddDialogLine("cwe_ws_rival_n", "cwe_ws_rival_reply", "hero_main_options", "{=cwe_ws_rival_n}Do they? Good. I can use that. Ride with me some day and you'd have something of your own to be talked about.", null, null);
            st.AddPlayerLine("cwe_ws_ask_rival", "cwe_ask_options", "cwe_ws_reply", "{=cwe_ws_ask_rival}Who's the coming man in these parts?",
                () => ClaimLayer.On && Data?.Rival != null, () => WorldReach.SetReply(RivalReply()));
        }

        private static void Speak(int side)
        {
            Claim c = _claim;
            if (c == null) return;
            c.PlayerSpoke = true;
            c.PlayerBacking += side;
            c.Ripeness = Math.Max(0f, Math.Min(100f, c.Ripeness + 5f * side));
            Hero h = Hero.OneToOneConversationHero;
            if (h != null) ChangeRelationAction.ApplyPlayerRelation(h, 3, false, true);
        }

        private static string RivalReply()
        {
            RivalState r = Data?.Rival;
            if (r == null) return "";
            string text;
            switch (r.Stage)
            {
                case 0: text = "{=cwe_ws_rv_0}{WHO} of {CLAN}, if you ask me. Hardly anyone's heard of the name yet. They will."; break;
                case 1: text = "{=cwe_ws_rv_1}{WHO} of {CLAN}. Every tale from the last campaign seems to have that name in it now."; break;
                case 2: text = "{=cwe_ws_rv_2}{WHO} of {CLAN}. Money from somewhere, friends at court, and a way of being in the room."; break;
                case 3: text = "{=cwe_ws_rv_3}{WHO} of {CLAN}. Land now, and no sign of being satisfied with it."; break;
                default: text = "{=cwe_ws_rv_4}{WHO} of {CLAN}. Say the name quietly. There are those who think that house should sit higher than it does."; break;
            }
            return Chronicle.T(text, ("WHO", r.HeroName), ("CLAN", r.ClanName));
        }

        /// <summary>The player's fight in a civil war: a win over one side's lords counts for the other. The campaign's own result; nothing is awarded for showing up.</summary>
        internal static void OnPlayerBattle(StoryData d, IFaction beaten, IFaction ours, double now)
        {
            foreach (Claim c in ClaimLayer.Active(d).Where(x => x.Stage == ClaimStages.Pressed && x.NewRealm != null))
            {
                int side = beaten?.StringId == c.Realm ? 1 : beaten?.StringId == c.NewRealm ? -1 : 0;
                if (side == 0) continue;
                c.PlayerBacking += side;
                Kingdom realm = ClaimLayer.RealmOf(side > 0 ? c.NewRealm : c.Realm);
                if (realm?.Leader != null && ours != null && realm.Leader != Hero.MainHero) ChangeRelationAction.ApplyPlayerRelation(realm.Leader, 2, false, true);
                string stamp = "deed:" + c.Id;
                if (d.Stamps.TryGetValue(stamp, out double next) && now < next) continue;
                d.Stamps[stamp] = now + 7 * 24;
                string who = Clan.PlayerClan.Renown >= 150f ? Hero.MainHero.Name?.ToString() : Chronicle.T("{=cwe_ws_rider2}A company nobody had heard of");
                WorldStoryBehavior.Instance?.Emit(new WorldEvent(WorldEventKind.PlayerDeed, 1)
                {
                    Source = "player", Kingdom = realm?.StringId, KingdomName = realm?.Name?.ToString(),
                    Detail = Chronicle.T("{=cwe_ws_deed_war}{WHO} fought for {REALM} in the war over its throne, and won.", ("WHO", who), ("REALM", realm?.Name?.ToString())),
                }.At(MobileParty.MainParty?.Position.ToVec2() ?? Vec2.Zero));
            }
        }
    }

    /// <summary>The claim layer as the politics engine: everything vanilla contests, and the claims now in the open. A push from the player moves the lord's relations and the claim's ripeness; it's small, and the world goes on.</summary>
    internal sealed class ClaimPolitics : IWorldPolitics
    {
        private readonly NativePolitics _native;

        public ClaimPolitics(NativePolitics native) => _native = native;

        public string Name => "claims";

        public List<Contest> Contests()
        {
            List<Contest> list = _native.Contests();
            StoryData d = WorldStoryBehavior.Instance?.Data;
            if (d == null) return list;
            foreach (Claim c in ClaimLayer.Active(d))
            {
                if (c.Stage == ClaimStages.Latent) continue;
                list.Add(new Contest { Id = c.ContestId, Kind = "claim:" + c.Kind, Realm = c.Realm, RealmName = c.RealmName, Challenger = c.Hero, ChallengerName = c.HeroName, Why = c.Kind });
            }
            return list;
        }

        public void Nudge(Contest contest, Hero lord, int amount)
        {
            _native.Nudge(contest, lord, amount);
            StoryData d = WorldStoryBehavior.Instance?.Data;
            Claim c = d?.Claims.FirstOrDefault(x => x.ContestId == contest?.Id);
            if (c == null) return;
            c.Ripeness = Math.Max(0f, Math.Min(100f, c.Ripeness + amount));
            c.PlayerBacking += Math.Sign(amount);
        }
    }
}
