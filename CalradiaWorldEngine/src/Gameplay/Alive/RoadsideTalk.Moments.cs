using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// R-147 roadside moments (tools/design/ROADSIDE_MOMENTS.md): what the people of the new kinds say, and the choices, each through native
    /// actions. Their scenes are built only with roadside_moments on, so with it off none of these lines can open. Each kind has variants
    /// (the catalogue's rows): the greeting is picked by <see cref="Happenings.Live.Variant"/>.
    /// <list type="bullet">
    /// <item><b>Robbed traveller</b> (bandits are about): bind his wound (Mercy, relation with the nearest notables), or ask who did it (the real
    /// bandit party nearest, as a fact in the journal).</item>
    /// <item><b>Pedlar</b> (a town within 6 km): his wares (the native trade screen, priced by the town), or his town's news.</item>
    /// <item><b>Messenger</b> (a battle within 20 km in 2 days, or the realm at war): the news he carries, as a fact.</item>
    /// <item><b>Deserter begging</b> (the realm at war): alms (Mercy), take him on, hand him over (relation with the realm's lord here, Mercy
    /// down), or ask where his army is (a real army of that realm, as a fact).</item>
    /// </list>
    /// </summary>
    public static partial class RoadsideTalk
    {
        private static void AddMomentDialogs(CampaignGameStarter st)
        {
            // The robbed traveller.
            st.AddDialogLine("cwe_mo_trav_start", "start", "cwe_mo_trav", "{=!}{CWE_ALIVE_GREET}", () => Is(Happenings.Kind.Traveller), null, 200);
            st.AddPlayerLine("cwe_mo_trav_tend", "cwe_mo_trav", "cwe_mo_trav_end", "{=cwe_mo_trav_tend}Hold still. Let me bind that.", null, TravellerTend);
            st.AddPlayerLine("cwe_mo_trav_who", "cwe_mo_trav", "cwe_mo_trav_r", "{=cwe_mo_trav_who}Who did this to you? Which way did they go?", null, TravellerWho);
            st.AddPlayerLine("cwe_mo_trav_bye", "cwe_mo_trav", "close_window", "{=cwe_mo_trav_bye}Get yourself to town. The road isn't safe.", null, () => Done("rode on"), 1);
            st.AddDialogLine("cwe_mo_trav_r", "cwe_mo_trav_r", "cwe_mo_trav", "{=!}{CWE_ALIVE_ANSWER}", null, null);
            st.AddDialogLine("cwe_mo_trav_end", "cwe_mo_trav_end", "close_window", "{=!}{CWE_ALIVE_ANSWER}", null, null);

            // The pedlar.
            st.AddDialogLine("cwe_mo_ped_start", "start", "cwe_mo_ped", "{=!}{CWE_ALIVE_GREET}", () => Is(Happenings.Kind.Pedlar), null, 200);
            st.AddPlayerLine("cwe_mo_ped_buy", "cwe_mo_ped", "close_window", "{=cwe_mo_ped_buy}Let's see what you're carrying.", null, Buy);
            st.AddPlayerLine("cwe_mo_ped_news", "cwe_mo_ped", "cwe_mo_ped_r", "{=cwe_mo_ped_news}What's the talk where you've come from?", null, PedlarNews);
            st.AddPlayerLine("cwe_mo_ped_bye", "cwe_mo_ped", "close_window", "{=cwe_mo_ped_bye}Not today. Safe roads.", null, () => Done("rode on"), 1);
            st.AddDialogLine("cwe_mo_ped_r", "cwe_mo_ped_r", "cwe_mo_ped", "{=!}{CWE_ALIVE_ANSWER}", null, null);

            // The messenger.
            st.AddDialogLine("cwe_mo_msg_start", "start", "cwe_mo_msg", "{=!}{CWE_ALIVE_GREET}", () => Is(Happenings.Kind.Messenger), null, 200);
            st.AddPlayerLine("cwe_mo_msg_news", "cwe_mo_msg", "cwe_mo_msg_r", "{=cwe_mo_msg_news}What news, rider? Why the hurry?", null, MessengerNews);
            st.AddPlayerLine("cwe_mo_msg_bye", "cwe_mo_msg", "close_window", "{=cwe_mo_msg_bye}Ride on, then.", null, () => Done("let him pass"), 1);
            st.AddDialogLine("cwe_mo_msg_r", "cwe_mo_msg_r", "close_window", "{=!}{CWE_ALIVE_ANSWER}", null, null);

            // The deserter begging.
            st.AddDialogLine("cwe_mo_beg_start", "start", "cwe_mo_beg", "{=!}{CWE_ALIVE_GREET}", () => Is(Happenings.Kind.Beggar), null, 200);
            st.AddPlayerLine("cwe_mo_beg_alms", "cwe_mo_beg", "cwe_mo_beg_end", "{=cwe_mo_beg_alms}Here. It won't go far, but it's something. (10{GOLD_ICON})", null, BeggarAlms, 100, CanPay10);
            st.AddPlayerLine("cwe_mo_beg_hire", "cwe_mo_beg", "cwe_mo_beg_end", "{=cwe_mo_beg_hire}You can still hold a spear. March with me.", null, BeggarHire);
            st.AddPlayerLine("cwe_mo_beg_army", "cwe_mo_beg", "cwe_mo_beg_r", "{=cwe_mo_beg_army}Where's the army you ran from?", null, BeggarArmy);
            st.AddPlayerLine("cwe_mo_beg_turn", "cwe_mo_beg", "cwe_mo_beg_end", "{=cwe_mo_beg_turn}A deserter. You'll answer to your lord for it.", null, BeggarTurnIn);
            st.AddPlayerLine("cwe_mo_beg_bye", "cwe_mo_beg", "close_window", "{=cwe_mo_beg_bye}I've nothing for you.", null, () => Done("rode on"), 1);
            st.AddDialogLine("cwe_mo_beg_r", "cwe_mo_beg_r", "cwe_mo_beg", "{=!}{CWE_ALIVE_ANSWER}", null, null);
            st.AddDialogLine("cwe_mo_beg_end", "cwe_mo_beg_end", "close_window", "{=!}{CWE_ALIVE_ANSWER}", null, null);
        }

        private static string Pick(string[] lines, int variant) => lines[((variant % lines.Length) + lines.Length) % lines.Length];

        private static string GreetingMoment(Happenings.Live l)
        {
            string town = l.Near?.Name?.ToString() ?? "town";
            switch (l.Kind)
            {
                case Happenings.Kind.Traveller:
                    return Pick(new[]
                    {
                        "They came out of the trees, four or five of them. Took my purse, my boots, even my bread.",
                        "Don't... don't hurt me. I've nothing left. They saw to that.",
                        "I was walking to " + town + ". I'll never walk this road alone again.",
                        "My head... they hit me with something. When I woke the mule was gone, and everything on it.",
                    }, l.Variant);
                case Happenings.Kind.Pedlar:
                    return Pick(new[]
                    {
                        "Needles, thread, ribbons for your lady! Salt, good salt, cheaper than in " + town + "!",
                        "Ho there, rider. You look like a man who's lost a buckle. I have buckles.",
                        "Walked from " + town + " since dawn. My feet hate me. Buy something and cheer them.",
                        "Spices from the south, a knife that'll hold an edge, a charm against the evil eye. Look, look.",
                        "Careful of the mule, she bites. Me, I only bargain.",
                    }, l.Variant);
                case Happenings.Kind.Messenger:
                    return Pick(new[]
                    {
                        "Make way! I ride for " + town + ", and I don't stop for long.",
                        "Out of the road! ... You're not one of them. Good. I've a message that can't wait.",
                        "I've changed horses twice since midnight. What do you want?",
                        "Letters for the lord. Sealed. Don't ask what's in them.",
                        "If you're going my way, go faster. If not, let me by.",
                    }, l.Variant);
                case Happenings.Kind.Beggar:
                    return Pick(new[]
                    {
                        "A coin, master? I served. I served, and look at me.",
                        "I won't lie to you. I ran. Anyone with sense ran. Have you bread?",
                        "Three days without food. They took our pay and gave us a war.",
                        "Don't call the guard. Please. I only want to get home.",
                    }, l.Variant);
            }
            return null;
        }

        private static bool CanPay10(out TextObject why)
        {
            why = null;
            if (Hero.MainHero.Gold >= 10) return true;
            why = new TextObject("{=cwe_alive_nocoin}You haven't the coin.");
            return false;
        }

        private static void RelationNear(Settlement s, int delta)
        {
            if (s == null) return;
            foreach (Hero n in s.Notables) ChangeRelationAction.ApplyPlayerRelation(n, delta, false, true);
        }

        // ---------------------------------------------------------------- the robbed traveller

        private static void TravellerTend()
        {
            TraitLevelingHelper.OnIncidentResolved(DefaultTraits.Mercy, 20);
            RelationNear(_live?.Near, 1);
            Answer("Thank you. Gods keep you. I'll limp on to " + (_live?.Near?.Name?.ToString() ?? "town") + " and tell them a kind rider stopped.");
            Done("bound his wound");
        }

        private static void TravellerWho()
        {
            Happenings.Live l = _live;
            MobileParty b = l != null ? Happenings.BanditsNear(l.At, 8000f) : null;
            if (b == null)
            {
                Answer("I never saw their faces. Men from the hills, by the smell of them. They went off the road and I lost them.");
                return;
            }
            Vec2 at = LivingWorld.MapToScene(b.Position.ToVec2());
            Settlement place = Happenings.NearestPlace(at);
            int men = b.MemberRoster.TotalManCount;
            string where = place != null ? $"toward {place.Name}" : "into the hills";
            Answer($"{b.Name}, they called themselves. {men} of them, maybe more. They went {where}. If you're going after them, go armed.");
            Tell($"{b.Name}, {men} strong, robbed a traveller on the road and went {where}.", Knowledge.FactKind.Bandits, Knowledge.Importance.Local, at, "A robbed traveller says", place);
        }

        // ---------------------------------------------------------------- the pedlar

        private static void PedlarNews()
        {
            Happenings.Live l = _live;
            Knowledge.KnowledgeBehavior kb = Knowledge.KnowledgeBehavior.Instance;
            Settlement from = l?.Near;
            if (BattleSettings.AliveRoadsideFacts && Knowledge.KnowledgeBehavior.Active && kb != null && from != null)
            {
                int told = 0;
                foreach (Knowledge.Fact f in kb.HeldBy(from))
                {
                    if (f.PlayerKnows || f.Kind == Knowledge.FactKind.Sighting) continue;
                    Knowledge.PlayerNews.Deliver(f, $"A pedlar from {from.Name} says");
                    if (++told >= 2) break;
                }
                if (told > 0) { Answer("That's what they're saying in the market. Now, about those ribbons..."); return; }
            }
            Answer("Prices up, tempers short, same as ever. Buy something and I'll remember more.");
        }

        // ---------------------------------------------------------------- the messenger

        private static void MessengerNews()
        {
            Happenings.Live l = _live;
            HappeningsBehavior.Battle battle = l != null ? HappeningsBehavior.Instance?.BattleNear(l.At, 20000f, 48) : null;
            if (battle != null)
            {
                Answer($"A battle. {battle.Winner} met {battle.Loser} and broke them. The lords must hear of it before nightfall.");
                Tell($"{battle.Winner} beat {battle.Loser} in battle, a rider carrying the news says.", Knowledge.FactKind.Battle, Knowledge.Importance.Regional, l.At, "A messenger on the road says", l.Near);
                Done("heard the news");
                return;
            }
            IFaction realm = l?.Near?.MapFaction;
            Kingdom enemy = null;
            if (realm != null) foreach (Kingdom k in Kingdom.All) if (k != realm && realm.IsAtWarWith(k)) { enemy = k; break; }
            if (enemy != null)
            {
                Answer($"War with {enemy.Name}. The levies are called. Every castle from here to the border must be told.");
                Tell($"{realm.Name} is calling its levies for the war with {enemy.Name}.", Knowledge.FactKind.War, Knowledge.Importance.Realm, l.At, "A messenger on the road says", l.Near);
            }
            else Answer("Lords' business. Nothing for the road. Good day to you.");
            Done("heard the news");
        }

        // ---------------------------------------------------------------- the deserter begging

        private static void BeggarAlms()
        {
            GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, 10, false);
            TraitLevelingHelper.OnIncidentResolved(DefaultTraits.Mercy, 15);
            Answer("Bless you. I'll eat tonight. I won't forget your face.");
            Done("gave alms");
        }

        private static void BeggarHire()
        {
            CharacterObject troop = (_agent?.Character as CharacterObject) ?? _live?.Near?.Culture?.BasicTroop;
            if (troop != null) MobileParty.MainParty.MemberRoster.AddToCounts(troop, 1);
            Answer("A full belly and someone to follow who doesn't run first? Aye. I'm yours.");
            Done("took him on");
            Agent a = _agent;
            Action before = _after;
            _after = () => { before?.Invoke(); try { if (a != null && a.IsActive()) a.FadeOut(true, true); } catch (Exception) { } };
        }

        private static void BeggarTurnIn()
        {
            Hero lord = _live?.Near?.OwnerClan?.Leader;
            if (lord != null && lord != Hero.MainHero && lord.MapFaction != null && !lord.MapFaction.IsAtWarWith(Hero.MainHero.MapFaction))
                ChangeRelationAction.ApplyPlayerRelation(lord, 2, false, true);
            TraitLevelingHelper.OnIncidentResolved(DefaultTraits.Mercy, -20);
            Answer("You'd hang a starving man for his lord's thanks? ... So be it.");
            Done("handed him over");
        }

        private static void BeggarArmy()
        {
            Happenings.Live l = _live;
            IFaction realm = l?.Near?.MapFaction;
            Army army = null;
            if (realm is Kingdom k) foreach (Army a in k.Armies) { if (a?.LeaderParty != null) { army = a; break; } }
            if (army == null)
            {
                Answer("Scattered. There's no army now, just men walking home and lords pretending otherwise.");
                return;
            }
            Vec2 at = LivingWorld.MapToScene(army.LeaderParty.Position.ToVec2());
            Settlement place = Happenings.NearestPlace(at);
            string where = place != null ? $"near {place.Name}" : "somewhere to the north";
            Answer($"{army.LeaderParty.LeaderHero?.Name?.ToString() ?? "The lord"}'s host, last I saw it, {where}. Hungry and angry. I'd keep clear.");
            Tell($"{army.Name} is camped {where}, a deserter says.", Knowledge.FactKind.Army, Knowledge.Importance.Regional, at, "A deserter on the road says", place);
        }
    }
}
