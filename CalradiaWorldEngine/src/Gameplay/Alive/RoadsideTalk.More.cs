using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Knowledge;
using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>The talk of the roadside kinds added to the director: deserters, a lost child, a duel, a funeral, and the
    /// added choices of the refugees (escort) and the wounded man (finish him; a lord's man goes home).</summary>
    public static partial class RoadsideTalk
    {
        private static void AddMoreDialogs(CampaignGameStarter st)
        {
            // Deserters.
            st.AddDialogLine("cwe_alive_deserter_start", "start", "cwe_alive_deserter", "{=!}{CWE_ALIVE_GREET}", () => Is(Happenings.Kind.Deserters), null, 200);
            st.AddPlayerLine("cwe_alive_deserter_hire", "cwe_alive_deserter", "cwe_alive_deserter_r", "{=cwe_alive_dhire}Come with me. Fifteen denars a head, and no questions.", null, HireDeserters, 100, CanHire);
            st.AddPlayerLine("cwe_alive_deserter_hand", "cwe_alive_deserter", "cwe_alive_deserter_r", "{=cwe_alive_dhand}You'll be handed over to your lord. Walk ahead of me.", null, HandOverDeserters);
            st.AddPlayerLine("cwe_alive_deserter_fight", "cwe_alive_deserter", "cwe_alive_deserter_r", "{=cwe_alive_dfight}Deserters hang. Draw your steel.", () => BattleSettings.AliveRoadsideDesertersFight, FightDeserters, 50);
            st.AddPlayerLine("cwe_alive_deserter_ask", "cwe_alive_deserter", "cwe_alive_deserter_ask_r", "{=cwe_alive_dask}What did you run from?", null, AskDeserters);
            st.AddDialogLine("cwe_alive_deserter_ask_r", "cwe_alive_deserter_ask_r", "cwe_alive_deserter", "{=!}{CWE_ALIVE_ANSWER}", null, null);
            st.AddPlayerLine("cwe_alive_deserter_bye", "cwe_alive_deserter", "close_window", "{=cwe_alive_dbye}Go your way. I never saw you.", null, () => Done("let them go"), 1);
            st.AddDialogLine("cwe_alive_deserter_r", "cwe_alive_deserter_r", "close_window", "{=!}{CWE_ALIVE_ANSWER}", null, null);

            // The lost child.
            st.AddDialogLine("cwe_alive_child_start", "start", "cwe_alive_child", "{=!}{CWE_ALIVE_GREET}", () => Is(Happenings.Kind.LostChild), null, 200);
            st.AddPlayerLine("cwe_alive_child_take", "cwe_alive_child", "cwe_alive_child_r", "{=cwe_alive_ctake}Come along, I'll take you home.", () => !_live.Following, TakeChild);
            st.AddPlayerLine("cwe_alive_child_point", "cwe_alive_child", "cwe_alive_child_r", "{=cwe_alive_cpoint}That way, the smoke. Run home.", () => !_live.Following, PointChild);
            st.AddPlayerLine("cwe_alive_child_go", "cwe_alive_child", "close_window", "{=cwe_alive_cgo}Stay close to me.", () => _live.Following, null);
            st.AddPlayerLine("cwe_alive_child_bye", "cwe_alive_child", "close_window", "{=cwe_alive_cbye}I can't help you.", () => !_live.Following, () => Done("left it"), 1);
            st.AddDialogLine("cwe_alive_child_r", "cwe_alive_child_r", "close_window", "{=!}{CWE_ALIVE_ANSWER}", null, null);

            // A funeral on the road.
            st.AddDialogLine("cwe_alive_funeral_start", "start", "cwe_alive_funeral", "{=!}{CWE_ALIVE_GREET}", () => Is(Happenings.Kind.Funeral), null, 200);
            st.AddPlayerLine("cwe_alive_funeral_aside", "cwe_alive_funeral", "cwe_alive_funeral_r", "{=cwe_alive_faside}(Bare your head and stand aside.)", () => !_live.Following, StandAside);
            st.AddPlayerLine("cwe_alive_funeral_walk", "cwe_alive_funeral", "cwe_alive_funeral_r", "{=cwe_alive_fwalk}May I walk with you to the grave?", () => !_live.Following, WalkWith);
            st.AddPlayerLine("cwe_alive_funeral_condole", "cwe_alive_funeral", "cwe_alive_funeral_r", "{=cwe_alive_fcondole}My condolences to the family. He will be missed.", () => !_live.Done, Condole);
            st.AddPlayerLine("cwe_alive_funeral_bye", "cwe_alive_funeral", "close_window", "{=cwe_alive_fbye}I won't keep you.", null, () => { if (!_live.Following) Done("rode on"); }, 1);
            st.AddDialogLine("cwe_alive_funeral_r", "cwe_alive_funeral_r", "close_window", "{=!}{CWE_ALIVE_ANSWER}", null, null);

            // Two lords fighting a duel.
            st.AddDialogLine("cwe_alive_duel_start", "start", "cwe_alive_duel", "{=!}{CWE_ALIVE_GREET}", () => Is(Happenings.Kind.Duel), null, 200);
            st.AddPlayerLine("cwe_alive_duel_stop", "cwe_alive_duel", "cwe_alive_duel_r", "{=cwe_alive_dustop}Enough! Put up your swords, both of you.", () => DuelRunning(), StopDuel);
            st.AddPlayerLine("cwe_alive_duel_seca", "cwe_alive_duel", "cwe_alive_duel_r", "{=!}I'll second {CWE_ALIVE_A}.", () => DuelRunning() && Names(), () => Second(0));
            st.AddPlayerLine("cwe_alive_duel_secb", "cwe_alive_duel", "cwe_alive_duel_r", "{=!}I'll second {CWE_ALIVE_B}.", () => DuelRunning() && Names(), () => Second(1));
            st.AddPlayerLine("cwe_alive_duel_challenge", "cwe_alive_duel", "cwe_alive_duel_r", "{=cwe_alive_duchal}I'll take the winner on myself.", () => DuelOver(), Challenge);
            st.AddPlayerLine("cwe_alive_duel_watch", "cwe_alive_duel", "close_window", "{=cwe_alive_duwatch}I'll just watch.", null, null, 1);
            st.AddDialogLine("cwe_alive_duel_r", "cwe_alive_duel_r", "close_window", "{=!}{CWE_ALIVE_ANSWER}", null, null);

            // Refugees: see them to their town. The wounded: finish him.
            st.AddPlayerLine("cwe_alive_refugee_escort", "cwe_alive_refugee", "cwe_alive_refugee_thanks", "{=cwe_alive_escort}I'll see you safe to the town.",
                () => BattleSettings.AliveRoadsideEscort && _live.Goal != null && !_live.Escort, Escort, 90);
            st.AddPlayerLine("cwe_alive_wounded_finish", "cwe_alive_wounded", "cwe_alive_wounded_r", "{=cwe_alive_finish}Your fight is over, friend. (Finish him.)",
                () => BattleSettings.AliveRoadsideWoundedMore, FinishHim, 2);
        }

        private static string GreetingMore(Happenings.Live l)
        {
            switch (l.Kind)
            {
                case Happenings.Kind.Deserters:
                    return l.Battle != null
                        ? $"Don't, friend. We were {l.Battle.Loser}, and we're done dying for another man's pride. Let us go home."
                        : "We're done with the war. Leave us be.";
                case Happenings.Kind.LostChild:
                    return "(The child looks up, tear-streaked.) I... I can't find the way home. Mama said never to leave the field.";
                case Happenings.Kind.Funeral:
                    return $"Hush, stranger. We bury {l.Death?.Name ?? "our lord"} today.";
                case Happenings.Kind.Duel:
                    return DuelRunning() ? $"Quiet, man! {l.HeroA?.Name} and {l.HeroB?.Name} are settling it, and no one may step between them... unless he dares."
                        : l.DuelWinner == 2 ? "It was broken up. They'll be at it again by the next moon." : $"It is done. {(l.DuelWinner == 0 ? l.HeroA?.Name : l.HeroB?.Name)} stands over the field.";
            }
            return null;
        }

        private static bool Names()
        {
            if (_live?.HeroA == null) return false;
            MBTextManager.SetTextVariable("CWE_ALIVE_A", _live.HeroA.Name.ToString());
            MBTextManager.SetTextVariable("CWE_ALIVE_B", _live.HeroB.Name.ToString());
            return true;
        }

        // ---------------------------------------------------------------- deserters

        private static int DeserterCount() => _live?.People.Count(a => a.IsActive()) ?? 0;

        private static bool CanHire(out TextObject why)
        {
            why = null;
            if (!BattleSettings.AliveRoadsideDeserters) { why = new TextObject("{=cwe_alive_off}Not now."); return false; }
            if (Hero.MainHero.Gold >= 15 * Math.Min(6, Math.Max(1, DeserterCount()))) return true;
            why = new TextObject("{=cwe_alive_nocoin}You haven't the coin.");
            return false;
        }

        private static void HireDeserters()
        {
            Happenings.Live l = _live;
            int n = Math.Min(6, Math.Max(1, DeserterCount()));
            CharacterObject troop = _agent?.Character as CharacterObject;
            GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, 15 * n, false);
            if (troop != null)
            {
                MobileParty.MainParty.MemberRoster.AddToCounts(troop, n);
                HappeningsBehavior.Instance?.HiredDeserters(troop.StringId, n);
            }
            MobileParty.MainParty.RecentEventsMorale -= 2f;
            Answer(n == 1 ? "A meal and a bed. I'll follow you anywhere... for a while." : $"{n} of us, then. A meal and a bed, and we'll follow you. For a while.");
            _after = () => { foreach (Agent a in l.People.Where(x => x.IsActive()).ToList()) a.FadeOut(false, true); };
            Done($"hired {n}");
        }

        private static void HandOverDeserters()
        {
            Happenings.Live l = _live;
            int n = DeserterCount();
            GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, 10 * n, false);
            Hero lord = l.Near?.OwnerClan?.Leader;
            if (lord != null && lord != Hero.MainHero) ChangeRelationAction.ApplyPlayerRelation(lord, 2, false, true);
            TraitLevelingHelper.OnIncidentResolved(DefaultTraits.Honor, 10);
            RoadsideExtras.LongDeed(l, $"turned {n} deserters over to the law");
            Answer("Curse you. We'll hang for this... or they'll flog us and send us back.");
            _after = () => { foreach (Agent a in l.People.Where(x => x.IsActive()).ToList()) a.FadeOut(false, true); };
            Done($"handed over {n}");
        }

        private static void FightDeserters()
        {
            Happenings.Live l = _live;
            int n = DeserterCount();
            CharacterObject troop = _agent?.Character as CharacterObject;
            Answer("Then we'll sell our lives dear!");
            Done("fought them");
            _after = () =>
            {
                foreach (Agent a in l.People.Where(x => x.IsActive()).ToList()) a.FadeOut(false, true);
                SplinterBands.FightAtPlayer(troop, n);
            };
        }

        private static void AskDeserters()
        {
            Happenings.Live l = _live;
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (l.Battle == null)
            {
                Answer("A war with no end, and no one who could say what it was for.");
                return;
            }
            Vec2 map = LivingWorld.SceneToMap(new Vec2(l.Battle.X, l.Battle.Y));
            string text = $"{l.Battle.Loser} broke before {l.Battle.Winner}; the men who fled took this road rather than die for it.";
            if (k != null && KnowledgeBehavior.Active && BattleSettings.AliveRoadsideFacts)
            {
                var f = new Fact
                {
                    Kind = FactKind.Army, Importance = Importance.Regional, Truth = Truth.True, Text = text,
                    X = map.x, Y = map.y, Settlement = l.Near?.StringId, When = l.Battle.Hour,
                };
                k.Add(f);
                k.PlayerLearn(f, "a deserter on the road");
            }
            Answer("We were " + l.Battle.Loser + ". " + l.Battle.Winner + " came down on us and the line broke. We ran, all of us. I'd run again.");
            Choices++;
        }

        // ---------------------------------------------------------------- the lost child

        private static void TakeChild()
        {
            _live.Following = true;
            _live.Walked = false;
            Answer($"Really? It's {_live.Home?.Name.ToString() ?? "the village"}. I'll stay close, I promise.");
            Choices++;
            H?.Resolve(_live, "took the child along");
            _live.Done = false;   // (the walk home is the choice)
        }

        private static void PointChild()
        {
            Happenings.Live l = _live;
            Answer("(The child sniffs, nods, and runs.)");
            Agent kid = l.Child;
            _after = () =>
            {
                if (kid == null || !kid.IsActive() || l.Home == null) return;
                Vec2 home = Happenings.ScenePosition(l.Home);
                var wp = new WorldPosition(Mission.Current.Scene, new Vec3(home.x + 30f, home.y, Mission.Current.Scene.GetTerrainHeight(home, true)));
                kid.SetMaximumSpeedLimit(3.5f, false);
                kid.SetScriptedPosition(ref wp, false);
            };
            Done("pointed the way");
        }

        // ---------------------------------------------------------------- the funeral

        private static void StandAside()
        {
            Hero heir = Happenings.Heir(_live);
            if (heir != null) ChangeRelationAction.ApplyPlayerRelation(heir, 2, false, true);
            RoadsideExtras.LongDeed(_live, "stood aside, bareheaded, as " + _live.Death?.Name + " was carried by");
            Answer("The Heavens keep you, stranger.");
            Done("stood aside");
        }

        private static void WalkWith()
        {
            _live.Following = true;
            _live.Halted = false;
            Answer("Then walk at the back, and keep your head bare.");
            Choices++;
            H?.Resolve(_live, "walks with them");
            _live.Done = false;   // (the grave is the end of it)
        }

        private static void Condole()
        {
            Hero heir = Happenings.Heir(_live);
            if (heir != null) ChangeRelationAction.ApplyPlayerRelation(heir, 3, false, true);
            RoadsideExtras.LongDeed(_live, "offered the family of " + _live.Death?.Name + " his condolences");
            Answer("You are kind. We will not forget it.");
            Done("condolence");
        }

        // ---------------------------------------------------------------- the duel

        private static bool DuelRunning() => _live != null && _live.Kind == Happenings.Kind.Duel && _live.Bout != null && !_live.Bout.Over;

        private static bool DuelOver() => _live != null && _live.Kind == Happenings.Kind.Duel && (_live.DuelWinner == 0 || _live.DuelWinner == 1) && !_live.Done;

        private static void StopDuel()
        {
            Happenings.Live l = _live;
            FistFights.Fight f = l.Bout;
            int weaker = l.DuelA.Health <= l.DuelB.Health ? 0 : 1;
            FistFights.Instance?.End(f, 0);
            Hero spared = weaker == 0 ? l.HeroA : l.HeroB, other = weaker == 0 ? l.HeroB : l.HeroA;
            if (spared != null) ChangeRelationAction.ApplyPlayerRelation(spared, 5, false, true);
            if (other != null) ChangeRelationAction.ApplyPlayerRelation(other, -3, false, true);
            TraitLevelingHelper.OnIncidentResolved(DefaultTraits.Honor, 20);
            Answer("You presume a great deal... but perhaps it's well that someone did.");
            Done("stopped the duel");
        }

        private static void Second(int side)
        {
            Happenings.Live l = _live;
            Hero mine = side == 0 ? l.HeroA : l.HeroB, theirs = side == 0 ? l.HeroB : l.HeroA;
            Agent fighter = side == 0 ? l.DuelA : l.DuelB;
            if (mine != null) ChangeRelationAction.ApplyPlayerRelation(mine, 5, false, true);
            if (theirs != null) ChangeRelationAction.ApplyPlayerRelation(theirs, -5, false, true);
            if (fighter != null && fighter.IsActive()) fighter.Health = Math.Min(fighter.HealthLimit, fighter.Health + fighter.HealthLimit * 0.25f);
            Answer("Then hold my cloak and watch my back.");
            Done(side == 0 ? "seconded A" : "seconded B");
        }

        private static void Challenge()
        {
            Happenings.Live l = _live;
            Agent winner = l.DuelWinner == 0 ? l.DuelA : l.DuelB;
            Hero winnerHero = l.DuelWinner == 0 ? l.HeroA : l.HeroB;
            Agent me = Agent.Main;
            Answer("Then draw. First to be struck down yields.");
            Done("challenged the winner");
            _after = () =>
            {
                FistFights ff = FistFights.Instance;
                if (ff == null || me == null || winner == null || !winner.IsActive()) return;
                winner.Health = winner.HealthLimit;
                ff.Start(new[] { me }, new[] { winner }, w =>
                {
                    if (w == 1)
                    {
                        GainRenownAction.Apply(Hero.MainHero, 2f, false);
                        if (winnerHero != null) RoadsideExtras.LongDeed(l, "bested " + winnerHero.Name + " in a duel on the road");
                        InformationManager.DisplayMessage(new InformationMessage($"You bested {winnerHero?.Name}. The onlookers cheer.", Colors.Green));
                    }
                    else InformationManager.DisplayMessage(new InformationMessage($"{winnerHero?.Name} holds the field. The onlookers murmur.", Colors.Yellow));
                }, 75f, "duel with the winner", armed: true);
            };
        }

        // ---------------------------------------------------------------- refugees and the wounded

        private static void Escort()
        {
            Happenings.Live l = _live;
            l.Escort = true;
            l.Halted = false;
            if (l.Speed <= 0f) l.Speed = 0.9f;
            Answer($"God keep you. We'll walk as fast as the little ones can, to {l.Goal?.Name.ToString() ?? "the town"}.");
            Choices++;
            H?.Resolve(l, "to be escorted");
            l.Done = false;   // (reaching the town is the end of it)
        }

        private static void FinishHim()
        {
            Happenings.Live l = _live;
            Agent man = _agent;
            TraitLevelingHelper.OnIncidentResolved(DefaultTraits.Mercy, -50);
            TraitLevelingHelper.OnIncidentResolved(DefaultTraits.Honor, -30);
            IFaction realm = l.Near?.MapFaction;
            if (realm != null && !realm.IsAtWarWith(Hero.MainHero.MapFaction)) ChangeCrimeRatingAction.Apply(realm, 5f, true);
            Answer("...");
            Done("finished him");
            _after = () => { if (man != null && man.IsActive()) Mission.Current.KillAgentCheat(man); };
        }

        /// <summary>A wounded man's lord at peace with the player, found by the party's name (null: none).</summary>
        internal static Hero LordOf(Happenings.Live l)
        {
            string name = l.Battle?.Loser;
            if (string.IsNullOrEmpty(name)) return null;
            MobileParty p = MobileParty.All.FirstOrDefault(x => x.LeaderHero != null && x.Name.ToString() == name);
            Hero lord = p?.LeaderHero;
            if (lord == null || lord == Hero.MainHero || lord.MapFaction == null || lord.MapFaction.IsAtWarWith(Hero.MainHero.MapFaction)) return null;
            return lord;
        }
    }
}
