using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.KingdomClan;
using CalradiaWorldEngine.Gameplay.Menus;
using CalradiaWorldEngine.Gameplay.Realm;
using CalradiaWorldEngine.Gameplay.Settlements;
using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Election;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Siege;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        private readonly List<string> _census = new List<string>();

        /// <summary>One census entry: the action run (synchronously), its outcome recorded as reached / missing / crash.</summary>
        private bool Census(string action, Func<string> run)
        {
            try
            {
                string detail = run();
                bool ok = detail != null && !detail.StartsWith("missing");
                _census.Add($"{(ok ? "reached" : "MISSING")}  {action}: {detail}");
                Check(ok, $"{action}: {detail}");
                return ok;
            }
            catch (Exception e)
            {
                _census.Add($"CRASH    {action}: {e.GetType().Name}: {e.Message}");
                Fail($"  CRASH {action}: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                return false;
            }
        }

        /// <summary>A native screen opened and closed: reached when the state is up after a moment, then closed again.</summary>
        private IEnumerable<float> CensusScreen(string action, Action open, Func<GameState, bool> isUp, Action close)
        {
            bool opened = false;
            try { open(); opened = true; }
            catch (Exception e) { Census(action, () => throw e); }
            if (!opened) yield break;
            yield return 2.5f;
            GameState top = Game.Current.GameStateManager.ActiveState;
            Census(action, () => isUp(top) ? $"{top.GetType().Name} over the world" : $"missing screen (active {top?.GetType().Name})");
            try { close(); } catch (Exception e) { _census.Add($"CRASH    closing {action}: {e.Message}"); }
            yield return 2f;
            if (!WorldRunning()) Fail($"  after {action} the world is not back ({Game.Current.GameStateManager.ActiveState?.GetType().Name})");
        }

        /// <summary>
        /// play:realm (VC6 census): every kingdom and army action a native sandbox campaign can reach, run once in the world
        /// and recorded reached / missing screen / crash (vc6_realm, phase4_fixes and phase4_build on for the run):
        /// vassalage and a fief; the keep door's garrison, prisoners and stash; a governor and the castle's management; a
        /// companion's party; an army (create, call, the management screen, disband); approaching an enemy's gates and
        /// besieging it; kingdom decisions (policy, war, peace, alliance, expulsion) on the kingdom screen; ransom;
        /// leaving the kingdom; founding a kingdom. Marriage offers, AI notices, mercenary and vassal offers and courtship
        /// are play:phase4's (KingdomClan/AutoTestKingdom).
        /// </summary>
        private IEnumerable<float> Realm()
        {
            BattleSettings.Override("vc6_realm", "1");
            // phase4_fixes / phase4_build are read when the module loads: they must be 1 in battle_settings.txt for this run.
            if (!KingdomBuild.Enabled || !KingdomLayer.Enabled)
                Record($"  NOTE: launch with phase4_fixes=1 and phase4_build=1 in battle_settings.txt (now {KingdomLayer.Enabled} / {KingdomBuild.Enabled}): the army screen and castle management are Phase 4's and will count as missing");
            _census.Clear();
            SettlementPresence presence = SettlementPresence.Instance;
            RealmBridges bridges = _world.GetMissionBehavior<RealmBridges>();
            Check(bridges != null && presence != null, "realm bridges and settlement presence in the world");
            if (bridges == null || presence == null) yield break;
            GoHome();
            yield return 2f;
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            Settlement start = Settlement.All.Where(s => s.IsTown && s.MapFaction is Kingdom).OrderBy(s => (s.Position.ToVec2() - here).LengthSquared).First();
            Kingdom k = (Kingdom)start.MapFaction;
            ChangeClanInfluenceAction.Apply(Clan.PlayerClan, 1000f);
            if (MobileParty.MainParty.MemberRoster.TotalHealthyCount < 40) FillParty(MobileParty.MainParty, 40, 0.2f);

            // 1. Vassal and fief.
            Census("join a kingdom as a vassal", () => { ChangeKingdomAction.ApplyByJoinToKingdom(Clan.PlayerClan, k); return Clan.PlayerClan.Kingdom == k ? $"vassal of {k.Name}" : "missing: not joined"; });
            Settlement castle = Settlement.All.Where(s => s.IsCastle && s.MapFaction == k && presence.GateOf(s, out _, out _)).OrderBy(s => (s.Position.ToVec2() - here).LengthSquared).FirstOrDefault();
            Census("receive a fief", () => { if (castle == null) return "missing: no castle of the kingdom in the world"; NativeCalls.GiveSettlement(castle, Hero.MainHero); return castle.OwnerClan == Clan.PlayerClan ? $"{castle.Name} is yours" : "missing: not given"; });
            yield return 2f;

            // 2. The keep: garrison, prisoners, stash (walked into the castle).
            if (castle != null && presence.GateOf(castle, out Vec2 cc, out Vec2 cg))
            {
                foreach (float w in MountTrace.Dismount(_world.MainAgent, Record)) yield return w;   // (the real dismount: never a faded horse)
                _world.MainAgent.TeleportToPosition(Ground(cc));
                for (int i = 0; i < 40 && presence.Inside != castle; i++) yield return 0.5f;
                Census("walk into your castle", () => presence.Inside == castle ? $"in {castle.Name}, menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId} (unseen)" : "missing: not entered");
                var door = Interiors.Interiors.DoorFrame(castle.StringId, "lordshall");
                Census("the keep door", () => door.HasValue ? $"the lord's hall door at ({door.Value.Door.x:F0},{door.Value.Door.y:F0})" : "missing: no lord's hall door in the world (the keep options are offered anyway)");
                MobileParty.MainParty.PrisonRoster.AddToCounts(CharacterObject.All.First(c => c.Occupation == Occupation.Bandit && !c.IsHero), 3);
                List<RealmBridges.KeepOption> options = RealmBridges.KeepOptions(castle);
                Record($"  keep options: {string.Join(", ", options.Select(o => o.Id))}");
                foreach (RealmBridges.KeepOption o in options)
                {
                    bool party = o.Id != "open_stash";
                    foreach (float w in CensusScreen($"keep: {o.Text}", o.Run, st => party ? st is PartyState : st is InventoryState,
                                 () => { if (party) PartyScreenHelper.CloseScreen(false, false); else InventoryScreenHelper.CloseScreen(false); }))
                        yield return w;
                }
                // A governor and the castle's management.
                CharacterObject wanderer = CharacterObject.All.FirstOrDefault(c => c.Occupation == Occupation.Wanderer && c.IsHero);
                Hero companion = null;
                Census("a companion", () =>
                {
                    if (wanderer == null) return "missing: no wanderer template";
                    companion = HeroCreator.CreateSpecialHero(wanderer, castle, null, null, 30);
                    AddCompanionAction.Apply(Clan.PlayerClan, companion);
                    AddHeroToPartyAction.Apply(companion, MobileParty.MainParty, false);
                    return $"{companion.Name} joins the clan";
                });
                Census("make a governor", () => { if (companion == null) return "missing: no companion"; NativeCalls.SetGovernor(castle.Town, companion); return castle.Town.Governor == companion ? $"{companion.Name} governs {castle.Name}" : "missing: not governor"; });
                int opened0 = TownManagement.Opened;
                Census("castle management asked for", () => TownManagement.Open(castle) ? "asked" : "missing: refused");
                for (int i = 0; i < 16 && TownManagement.Opened == opened0; i++) yield return 0.5f;
                Census("castle management over the world", () => TownManagement.Opened > opened0 ? "the native management overlay" : "missing screen (TownManagement did not open: is phase4_build's KingdomWorld up?)");
                yield return 2f;
                if (OpenWorldMenuView.Instance?.MenuViewContext != null) NativeCalls.CloseTownManagement(OpenWorldMenuView.Instance.MenuViewContext);
                yield return 2f;
                // A companion's party.
                Hero leader = null;
                Census("a companion's party", () =>
                {
                    leader = HeroCreator.CreateSpecialHero(wanderer, castle, null, null, 30);
                    AddCompanionAction.Apply(Clan.PlayerClan, leader);
                    AddHeroToPartyAction.Apply(leader, MobileParty.MainParty, false);
                    // A new character's clan (tier 0-1) fields one party, its own: the clan's renown raised for the test to
                    // a tier that fields another (integration run 20261018_083933: limit 1).
                    for (int i = 0; i < 6 && !NativeCalls.CanFieldAnotherParty() && Clan.PlayerClan.Tier < Campaign.Current.Models.ClanTierModel.MaxClanTier; i++)
                        Clan.PlayerClan.AddRenown(Campaign.Current.Models.ClanTierModel.GetRequiredRenownForTier(Clan.PlayerClan.Tier + 1) - Clan.PlayerClan.Renown + 1f, false);
                    if (!NativeCalls.CanFieldAnotherParty()) return $"missing: the clan cannot field another party (limit {Clan.PlayerClan.WarPartyLimit}, tier {Clan.PlayerClan.Tier})";
                    MobileParty p = NativeCalls.CreateClanParty(leader);
                    return p != null && p.IsActive ? $"{p.Name} ({p.MemberRoster.TotalManCount} men) takes the field" : "missing: no party";
                });
                presence.Leave();
                yield return 3f;
            }

            // 3. An army: create, call a lord, the screen, disband.
            foreach (float w in Settle()) yield return w;
            Census("create an army", () =>
            {
                if (!NativeCalls.CanPlayerCreateArmy(out TextObject why)) return $"missing: {why}";
                Army a = NativeCalls.CreatePlayerArmy();
                return MobileParty.MainParty.Army != null ? $"army of {MobileParty.MainParty.Army.LeaderParty.Name}" : "missing: no army";
            });
            MobileParty lord = MobileParty.All.Where(p => p.IsLordParty && p.ActualClan?.Kingdom == k && p.ActualClan != Clan.PlayerClan && p.Army == null && p.MapEvent == null && p.CurrentSettlement == null)
                .OrderBy(p => (p.Position.ToVec2() - here).LengthSquared).FirstOrDefault();
            Census("call a lord into the army", () =>
            {
                if (MobileParty.MainParty.Army == null || lord == null) return "missing: no army or no lord";
                NativeCalls.CallIntoArmy(lord);
                return lord.Army == MobileParty.MainParty.Army ? $"{lord.Name} called ({NativeCalls.CallCost(lord)} influence)" : "missing: not in the army";
            });
            ArmyManagementView amv = ArmyManagementView.Current;
            Census("the army management screen", () => amv != null && amv.Open() && amv.IsOpen ? "the native army management over the world" : "missing screen (ArmyManagementView: is phase4_build on?)");
            yield return 3f;
            amv?.Close();
            yield return 1f;
            Census("disband the army", () => { if (MobileParty.MainParty.Army == null) return "missing: no army"; NativeCalls.DisbandArmy(MobileParty.MainParty.Army); return MobileParty.MainParty.Army == null ? "disbanded" : "missing: still an army"; });
            yield return 2f;

            // 4. An enemy's gates: the outside menu, besiege, lift.
            Settlement enemy = Settlement.All.Where(s => s.IsFortification && s.MapFaction != null && s.MapFaction.IsAtWarWith(Clan.PlayerClan.MapFaction) && !s.IsUnderSiege && presence.GateOf(s, out _, out _))
                .OrderBy(s => (s.Position.ToVec2() - here).LengthSquared).FirstOrDefault();
            if (enemy != null && presence.GateOf(enemy, out Vec2 ec, out Vec2 eg))
            {
                MobileParty.MainParty.IgnoreByOtherPartiesTill(CampaignTime.DaysFromNow(60f));
                _world.MainAgent.TeleportToPosition(Ground(eg + (eg - ec).Normalized() * 30f));
                yield return 12f;
                Census($"approach the gates of {enemy.Name}", () => bridges.Approach(enemy) ? $"menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId} over the world ({(OpenWorldMenuView.Instance?.MenuViewContext != null ? "shown" : "NOT shown")})" : "missing: no menu");
                yield return 1.5f;
                MenuContext menu = Campaign.Current.CurrentMenuContext;
                if (menu != null) Record($"  menu {menu.GameMenu?.StringId}: {string.Join(" | ", Enumerable.Range(0, Campaign.Current.GameMenuManager.GetVirtualMenuOptionAmount(menu)).Select(o => Campaign.Current.GameMenuManager.GetVirtualGameMenuOption(menu, o).IdString))}");
                Census($"besiege {enemy.Name}", () =>
                {
                    if (!NativeMenuOption.Run(Campaign.Current.CurrentMenuContext, "town_besiege", out string why)) return $"missing: {why}";
                    return "the besiege option ran";
                });
                yield return 4f;
                Census("the siege camp", () => enemy.IsUnderSiege && PlayerSiege.PlayerSiegeEvent != null ? $"{enemy.Name} under siege, menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId}" : $"missing: not under siege (menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId})");
                // Lift it: the siege menu's leave.
                MenuContext sm = Campaign.Current.CurrentMenuContext;
                int leave = sm?.GameMenu?.GetLeaveMenuOptionIndex(Game.Current, sm) ?? -1;
                if (leave >= 0) sm.InvokeConsequence(leave);
                yield return 3f;
                foreach (float w in Settle()) yield return w;
                Census("lift the siege", () => !enemy.IsUnderSiege || enemy.SiegeEvent?.BesiegerCamp?.LeaderParty != MobileParty.MainParty ? "lifted" : "missing: still besieging");
            }
            else _census.Add("skipped  besiege: no enemy fortification in the world");

            // 5. Kingdom decisions on the kingdom screen.
            foreach (float w in Settle()) yield return w;
            var decisions = new List<(string, Func<KingdomDecision>)>
            {
                ("a policy vote", () => new KingdomPolicyDecision(Clan.PlayerClan, PolicyObject.All.First(p => !k.ActivePolicies.Contains(p)))),
                ("declare war", () => { Kingdom other = Kingdom.All.FirstOrDefault(x => x != k && !x.IsEliminated && !x.IsAtWarWith(k)); return other == null ? null : new DeclareWarDecision(Clan.PlayerClan, other); }),
                ("make peace", () => { Kingdom other = Kingdom.All.FirstOrDefault(x => x != k && !x.IsEliminated && x.IsAtWarWith(k)); return other == null ? null : new MakePeaceKingdomDecision(Clan.PlayerClan, other); }),
                ("start an alliance", () => { Kingdom other = Kingdom.All.FirstOrDefault(x => x != k && !x.IsEliminated && !x.IsAtWarWith(k)); return other == null ? null : new StartAllianceDecision(Clan.PlayerClan, other); }),
                ("expel a clan", () => { Clan other = k.Clans.FirstOrDefault(c => c != Clan.PlayerClan && c != k.RulingClan && !c.IsEliminated); return other == null ? null : new ExpelClanFromKingdomDecision(Clan.PlayerClan, other); }),
            };
            foreach (var (name, make) in decisions)
            {
                KingdomDecision d = null;
                Census($"propose: {name}", () => { d = make(); if (d == null) return "missing: no candidate"; k.AddDecision(d, true); return k.UnresolvedDecisions.Contains(d) ? "on the kingdom's table" : "missing: not added"; });
                if (d == null) continue;
                KingdomDecision shown = d;
                foreach (float w in CensusScreen($"the kingdom screen on {name}", () => Game.Current.GameStateManager.PushState(Game.Current.GameStateManager.CreateState<KingdomState>(shown)),
                             st => st is KingdomState, () => Game.Current.GameStateManager.PopState()))
                    yield return w;
                if (k.UnresolvedDecisions.Contains(d)) k.RemoveDecision(d);
            }

            // 6. Ransom.
            foreach (float w in CensusScreen("sell prisoners (the ransom broker's screen)", PartyScreenHelper.OpenScreenAsRansom, st => st is PartyState, () => PartyScreenHelper.CloseScreen(false, false))) yield return w;

            // 7. Leave the kingdom, found your own.
            foreach (float w in Settle()) yield return w;
            Census("leave the kingdom", () => { NativeCalls.LeaveKingdom(Clan.PlayerClan); return Clan.PlayerClan.Kingdom == null ? "left" : "missing: still in it"; });
            yield return 2f;
            Census("found a kingdom", () =>
            {
                if (Clan.PlayerClan.Kingdom != null) return "missing: still in a kingdom";
                CultureObject culture = Hero.MainHero.Culture;
                var name = new TextObject("{=!}Realm of the Test");
                Kingdom mine = Campaign.Current.KingdomManager.CreateKingdom(name, name, culture, Clan.PlayerClan, culture.DefaultPolicyList);
                return Clan.PlayerClan.Kingdom == mine && mine.Leader == Hero.MainHero ? $"{mine.Name} founded, {mine.Fiefs.Count} fiefs" : "missing: not founded";
            });
            if (Clan.PlayerClan.Kingdom != null)
                foreach (float w in CensusScreen("your kingdom's screen", () => Game.Current.GameStateManager.PushState(Game.Current.GameStateManager.CreateState<KingdomState>()), st => st is KingdomState, () => Game.Current.GameStateManager.PopState())) yield return w;

            Record("  census:");
            foreach (string c in _census) Record("    " + c);
            Record($"  census: {_census.Count(c => c.StartsWith("reached"))} reached, {_census.Count(c => c.StartsWith("MISSING"))} missing, {_census.Count(c => c.StartsWith("CRASH"))} crashed, {_census.Count(c => c.StartsWith("skipped"))} skipped");
            GoHome();
        }
    }
}
