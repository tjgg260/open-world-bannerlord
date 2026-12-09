using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Logic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Election;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using Wealth = CalradiaWorldEngine.Gameplay.Logic.ShownInWorldRules.Wealth;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// R-163 B3, "the world shows the number" (tools/design/MOD_SHOWN_IN_WORLD.md; rules in Logic/ShownInWorldRules). The live reads the
    /// world's people and beasts use: a place's wealth (prosperity or hearth, looted, hungry), read again every 30 s of mission time and
    /// kept per settlement in one dictionary (no allocation once a place is known); what a place thinks of the player (lord and
    /// notables); and the town's money-changer. Any mod that moves the native number is shown, with no per-mod code.
    /// </summary>
    public static class ShownInWorld
    {
        private struct Seen
        {
            public Wealth W;
            public bool Looted, Hungry, Known;
            public float At;
        }

        private static readonly Dictionary<string, Seen> SeenBy = new Dictionary<string, Seen>();
        public static int Reads;

        /// <summary>Forget every place (a new mission or campaign: static state survives a load).</summary>
        public static void Reset() => SeenBy.Clear();

        private static Seen Read(Settlement s)
        {
            float now = Mission.Current != null ? Mission.Current.CurrentTime : 0f;
            SeenBy.TryGetValue(s.StringId, out Seen v);
            if (v.Known && now >= v.At && now - v.At < ShownInWorldRules.RereadSeconds) return v;
            bool looted = false, hungry = false;
            if (s.IsVillage && s.Village != null)
            {
                float hearth = s.Village.Hearth;
                v.W = v.Known ? ShownInWorldRules.VillageBand(v.W, hearth) : ShownInWorldRules.Band(hearth, ShownInWorldRules.VillagePoor, ShownInWorldRules.VillageRich);
                Village.VillageStates st = s.Village.VillageState;
                looted = st == Village.VillageStates.Looted || st == Village.VillageStates.BeingRaided;
            }
            else if (s.Town != null)
            {
                Town t = s.Town;
                float p = t.Prosperity;
                v.W = v.Known ? ShownInWorldRules.TownBand(v.W, p) : ShownInWorldRules.Band(p, ShownInWorldRules.TownPoor, ShownInWorldRules.TownRich);
                float change = t.FoodChange;
                hungry = t.FoodStocks <= 0f || (change < 0f && t.FoodStocks / -change < 7f);
            }
            else v.W = Wealth.Middling;
            v.Looted = looted;
            v.Hungry = hungry;
            v.At = now;
            v.Known = true;
            SeenBy[s.StringId] = v;
            Reads++;
            return v;
        }

        /// <summary>shown_crowd_wealth: the share of a place's usual strollers out now (Townsfolk's CrowdScale times this).</summary>
        public static float CrowdFactor(string settlementId)
        {
            if (!BattleSettings.ShownCrowdWealth || string.IsNullOrEmpty(settlementId)) return 1f;
            Settlement s = Settlement.Find(settlementId);
            if (s == null) return 1f;
            Seen v = Read(s);
            return ShownInWorldRules.CrowdFactor(v.W, v.Looted, v.Hungry);
        }

        /// <summary>shown_herd_wealth: how many beasts of a farm row (built for a middling village) stand in the pens of this village now.</summary>
        public static int Herd(int built, Settlement village)
        {
            if (!BattleSettings.ShownHerdWealth || village == null || !village.IsVillage) return built;
            Seen v = Read(village);
            return ShownInWorldRules.HerdSize(built, v.W, v.Looted);
        }

        /// <summary>shown_place_relation: what the place thinks of the player -- its lord's relation and its notables' (live, each time asked).</summary>
        public static float PlaceRelation(Settlement s, Hero lord)
        {
            Hero me = Hero.MainHero;
            if (s == null || me == null) return 0f;
            bool hasLord = lord != null && lord != me;
            float lordRel = hasLord ? me.GetRelation(lord) : 0f;
            if (!BattleSettings.ShownPlaceRelation) return lordRel;
            int n = 0;
            float sum = 0f;
            MBReadOnlyList<Hero> notables = s.Notables;
            if (notables != null)
                for (int i = 0; i < notables.Count; i++)
                {
                    Hero h = notables[i];
                    if (h == null || h == me || !h.IsAlive) continue;
                    sum += me.GetRelation(h);
                    n++;
                }
            return ShownInWorldRules.PlaceRelation(hasLord, lordRel, n, sum);
        }

        // ---------------- the money-changer (shown_money_changer) ----------------

        private static int _moneyMods = -1;   // -1 unknown, 0 none, 1 loaded

        /// <summary>Whether a bank, vault or estate mod is loaded (asked once).</summary>
        public static bool MoneyModLoaded
        {
            get
            {
                if (_moneyMods < 0)
                {
                    try { _moneyMods = ShownInWorldRules.AnyMoneyMod(TaleWorlds.Engine.Utilities.GetModulesNames()) ? 1 : 0; }
                    catch (Exception e) { _moneyMods = 0; Log.Info($"shown in world: module names unreadable ({e.GetType().Name}): no money-changer"); }
                }
                return _moneyMods == 1;
            }
        }

        private static readonly List<ShownInWorldRules.Notable> Candidates = new List<ShownInWorldRules.Notable>(8);
        private static readonly List<Hero> CandidateHeroes = new List<Hero>(8);

        /// <summary>The town's money-changer now: its richest merchant notable (else its richest notable who is not a gang leader), or null.</summary>
        public static Hero MoneyChanger(Settlement s)
        {
            if (s == null || !s.IsTown) return null;
            Candidates.Clear();
            CandidateHeroes.Clear();
            MBReadOnlyList<Hero> notables = s.Notables;
            if (notables == null) return null;
            for (int i = 0; i < notables.Count; i++)
            {
                Hero h = notables[i];
                if (h == null || !h.IsAlive) continue;
                Candidates.Add(new ShownInWorldRules.Notable { Id = h.StringId, Merchant = h.IsMerchant, GangLeader = h.IsGangLeader, Gold = h.Gold });
                CandidateHeroes.Add(h);
            }
            int k = ShownInWorldRules.PickMoneyChanger(Candidates);
            return k >= 0 ? CandidateHeroes[k] : null;
        }

        /// <summary>The kind test for the money mods' rows (mod_moneychanger): the money-changer with the switch on; any merchant with it off
        /// (as the rows offered before).</summary>
        internal static bool OffersMoney(Hero h, CharacterObject c)
        {
            if (c == null) return false;
            if (BattleSettings.ShownMoneyChanger) return h != null && h == MoneyChanger(Settlement.CurrentSettlement);
            return Menus.ModMenuTalkRules.KindsOf(c.Occupation.ToString(), h != null, h?.IsNotable == true, h?.IsLord == true).Contains(Menus.ModMenuTalkRules.Kinds.Merchant);
        }
    }

    /// <summary>
    /// R-163 B3 campaign side: the crier reads council matters and clans' standing (shown_council_news), and the money-changer's talk
    /// (shown_money_changer). Not saved: the influence look starts again at each load (no false news on the first day).
    /// </summary>
    public sealed class ShownInWorldBehavior : CampaignBehaviorBase
    {
        private readonly Dictionary<string, float> _influence = new Dictionary<string, float>();
        private readonly Dictionary<string, double> _lastCry = new Dictionary<string, double>();
        public static int CouncilCries, StandingCries;
        public static string LastCry = "";

        public ShownInWorldBehavior() { CouncilCries = StandingCries = 0; LastCry = ""; ShownInWorld.Reset(); }

        public override void RegisterEvents()
        {
            CampaignEvents.KingdomDecisionAdded.AddNonSerializedListener(this, OnDecisionAdded);
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, OnDaily);
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnLaunched);
        }

        public override void SyncData(IDataStore dataStore) { }

        // ---------------- council and standing ----------------

        private void OnDecisionAdded(KingdomDecision decision, bool playerInvolved)
        {
            if (!BattleSettings.ShownCouncilNews || decision?.Kingdom == null) return;
            string matter;
            try { matter = decision.GetGeneralTitle()?.ToString(); }
            catch (Exception) { matter = null; }
            string text = ShownInWorldRules.CouncilCry(decision.Kingdom.Name?.ToString(), matter, decision.ProposerClan?.Leader?.Name?.ToString());
            if (text.Length == 0) return;
            Cry(decision.Kingdom, text);
            CouncilCries++;
        }

        private void OnDaily()
        {
            if (!BattleSettings.ShownCouncilNews) return;
            double today = CampaignTime.Now.ToDays;
            MBReadOnlyList<Clan> clans = Clan.All;
            for (int i = 0; i < clans.Count; i++)
            {
                Clan c = clans[i];
                if (c == null || c.IsEliminated || c.Kingdom == null || c.Kingdom.IsEliminated) continue;
                float now = c.Influence;
                if (_influence.TryGetValue(c.StringId, out float before))
                {
                    ShownInWorldRules.Standing st = ShownInWorldRules.InfluenceMove(before, now);
                    double last = _lastCry.TryGetValue(c.StringId, out double l) ? l : double.NaN;
                    if (st != ShownInWorldRules.Standing.None && ShownInWorldRules.NewsDue(last, today))
                    {
                        string text = ShownInWorldRules.InfluenceCry(st, c.Leader?.Name?.ToString(), c.Name?.ToString(), c.Kingdom.Name?.ToString(), c == Clan.PlayerClan);
                        if (text.Length > 0)
                        {
                            Cry(c.Kingdom, text);
                            _lastCry[c.StringId] = today;
                            StandingCries++;
                        }
                    }
                }
                _influence[c.StringId] = now;
            }
        }

        /// <summary>A proclamation for the realm's towns (the crier reads it) and a Knowledge fact its first town holds.</summary>
        private static void Cry(Kingdom k, string text)
        {
            ProclamationsBehavior.Add(k, text);
            LastCry = text;
            try
            {
                Knowledge.KnowledgeBehavior kb = Knowledge.KnowledgeBehavior.Instance;
                if (kb == null || !Knowledge.KnowledgeBehavior.Active) return;
                Settlement at = null;
                MBReadOnlyList<Settlement> fiefs = k.Settlements;
                for (int i = 0; i < fiefs.Count && at == null; i++) if (fiefs[i].IsTown) at = fiefs[i];
                if (at == null) return;
                Vec2 pos = at.Position.ToVec2();
                var f = new Knowledge.Fact { Kind = Knowledge.FactKind.Kingdom, Importance = Knowledge.Importance.Realm, Truth = Knowledge.Truth.True, Text = text, Settlement = at.StringId, X = pos.x, Y = pos.y };
                f.Factions.Add(k.StringId);
                kb.Add(f);
            }
            catch (Exception e) { Log.Info($"shown in world: the fact for \"{text}\" not added ({e.GetType().Name}: {e.Message})"); }
        }

        // ---------------- the money-changer ----------------

        private void OnLaunched(CampaignGameStarter st)
        {
            if (!ShownInWorld.MoneyModLoaded) return;
            Menus.ModMenuTalk.RegisterKind(ShownInWorldRules.MoneyChangerKind, ShownInWorld.OffersMoney);
            Log.Info("shown in world: a money mod is loaded -- the money-changer keeps each town's coin");
            // Any townsman knows where the money-changer is.
            st.AddPlayerLine("cwe_siw_where", "town_or_village_player", "cwe_siw_where_answer", "{=!}Where would I find a money-changer?",
                () =>
                {
                    if (!BattleSettings.ShownMoneyChanger || Hero.OneToOneConversationHero != null || Settlement.CurrentSettlement?.IsTown != true) return false;
                    Hero h = ShownInWorld.MoneyChanger(Settlement.CurrentSettlement);
                    MBTextManager.SetTextVariable("CWE_SIW_WHERE", ShownInWorldRules.WhereLine(h?.Name?.ToString(), h?.IsFemale == true));
                    return true;
                }, null, 90);
            st.AddDialogLine("cwe_siw_where_line", "cwe_siw_where_answer", "close_window", "{=!}{CWE_SIW_WHERE}", null, null);
            // The money-changer greets by the player's purse, then back to their own talk (where "I have other business with you." holds the bank).
            st.AddPlayerLine("cwe_siw_coin", "hero_main_options", "cwe_siw_coin_answer", "{=!}I hear you keep the town's coin.",
                () =>
                {
                    if (!BattleSettings.ShownMoneyChanger) return false;
                    Hero h = Hero.OneToOneConversationHero;
                    if (h == null || h != ShownInWorld.MoneyChanger(Settlement.CurrentSettlement)) return false;
                    MBTextManager.SetTextVariable("CWE_SIW_COIN", ShownInWorldRules.GreetLine(Hero.MainHero?.Gold ?? 0));
                    return true;
                }, null, 95);
            st.AddDialogLine("cwe_siw_coin_line", "cwe_siw_coin_answer", "hero_main_options", "{=!}{CWE_SIW_COIN}", null, null);
        }
    }
}
