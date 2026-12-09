using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Battle;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Conversation;
using CalradiaWorldEngine.Gameplay.Party;
using CalradiaWorldEngine.Gameplay.Society;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.MissionViews;
using TaleWorlds.MountAndBlade.View.Screens;
using TaleWorlds.MountAndBlade.ViewModelCollection.Scoreboard;
using TaleWorlds.ScreenSystem;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// Phase 3 of the parity audit, field battles, a word for each switch (written 2026-11-01, not yet run; expect first-contact bugs in the tests too). Each check is one log
    /// line. What they read is what the systems did to men on the field or what the MapEvent has recorded, not what the code told itself: a cheat blow may bring men down (that
    /// is the input), but no check passes by a morale, an order or a captain the test set itself. Not in "all". Launch lines: tools/design/parity_audit/battles.md section 7.
    /// </summary>
    public partial class AutoTestPlay
    {
        // ---------------------------------------------------------------- shared

        /// <summary>The player with a party of this size, its men up and walking, unhurt.</summary>
        private IEnumerable<float> FieldParty(int men, float mounted = 0.2f)
        {
            foreach (float w in Settle()) yield return w;
            GoHome();
            yield return 2f;
            MobileParty.MainParty.MemberRoster.RemoveIf(e => e.Character != CharacterObject.PlayerCharacter && !e.Character.IsHero);
            FillParty(MobileParty.MainParty, men, mounted);
            Hero.MainHero.HitPoints = Hero.MainHero.MaxHitPoints;
            PartyPresence pp = PartyPresence.Instance;
            for (int i = 0; i < 30 && (pp == null || pp.PlayerShown < men * 0.8f); i++) yield return 1f;
            Record($"  {pp?.PlayerShown ?? 0} of the player's {men} men are walking");
        }

        /// <summary>A band of this size on top of the player, not yet met: bandits with hired soldiers and riders, so more than one class.</summary>
        /// <summary>The fieldmorale word's first enemy (the band it broke), kept out of its second half.</summary>
        private MobileParty _moraleBroken;

        private MobileParty FieldBand(int men, MobileParty avoid = null)
        {
            MobileParty enemy = BringBandits(Math.Max(1, men - men / 3), avoid);
            if (enemy == null) return null;
            CharacterObject soldier = CharacterObject.All.FirstOrDefault(c => !c.IsHero && !c.IsMounted && c.Tier == 3 && c.Occupation == Occupation.Soldier);
            CharacterObject rider = CharacterObject.All.FirstOrDefault(c => !c.IsHero && c.IsMounted && c.Tier <= 3 && c.Occupation == Occupation.Soldier);
            if (soldier != null) enemy.MemberRoster.AddToCounts(soldier, men / 4);
            if (rider != null) enemy.MemberRoster.AddToCounts(rider, men / 12);
            return enemy;
        }

        private IEnumerable<float> WaitWalking(MobileParty p, int men, int seconds)
        {
            PartyPresence pp = PartyPresence.Instance;
            for (int i = 0; i < seconds && (pp == null || pp.ShownOf(p) < men); i++) yield return 1f;
            Record($"  {pp?.ShownOf(p) ?? 0} of {p.Name}'s men are walking in the world");
        }

        private void MeetHostile(MobileParty enemy)
        {
            OpenWorldConversations.ForceSkipHostileMeetings = true;
            try { EncounterManager.StartPartyEncounter(PartyBase.MainParty, enemy.Party); }
            finally { OpenWorldConversations.ForceSkipHostileMeetings = false; }
        }

        private IEnumerable<float> WaitFight(float seconds)
        {
            for (float t = 0f; t < seconds && !OpenWorldCampaignContext.InPlayerFight; t += 0.5f) yield return 0.5f;
        }

        /// <summary>The player stands, takes blows, and does not die.</summary>
        private void FieldStand()
        {
            Agent me = _world.MainAgent;
            if (me == null) return;
            me.SetMortalityState(Agent.MortalityState.Immortal);
            me.Controller = AgentControllerType.None;
        }

        /// <summary>The fight brought to its end, its results closed, the encounter driven out, the player given back.</summary>
        private IEnumerable<float> FieldFinish(bool strike = true, Func<bool> until = null)
        {
            if (strike) foreach (float w in StrikeDownEnemies(150f, 25)) yield return w;
            for (int i = 0; i < 60 && OpenWorldCampaignContext.InPlayerFight; i++)
            {
                BattleHudView hud = BattleHudView.Instance;
                if (hud != null && hud.EndPanelUp) hud.CloseEndPanel("the test");
                yield return 0.5f;
            }
            var seen = new List<string>();
            foreach (float w in DriveEncounterTaking(until ?? (() => PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null && Game.Current.GameStateManager.ActiveState is MissionState), seen)) yield return w;
            foreach (string s in seen) Record("  " + s);
            FieldPlayerBack();
            yield return 1f;
        }

        private void FieldPlayerBack()
        {
            Agent me = _world.MainAgent;
            if (me == null || !me.IsActive()) return;
            me.Controller = AgentControllerType.Player;
            me.SetMortalityState(Agent.MortalityState.Mortal);
        }

        private static Vec2 CentreOf(IEnumerable<Agent> men)
        {
            Vec2 sum = Vec2.Zero;
            int n = 0;
            foreach (Agent a in men)
            {
                if (!a.IsActive()) continue;
                sum += a.Position.AsVec2;
                n++;
            }
            return n > 0 ? sum * (1f / n) : Vec2.Invalid;
        }

        private List<Agent> MyMen() => _world.Agents.Where(a => a.IsActive() && a.IsHuman && a.Team == _world.PlayerTeam && a != _world.MainAgent).ToList();

        /// <summary>The player's own party's men, by their origin: not the townsfolk on his team, nor men of parties that joined him.</summary>
        private List<Agent> MyPartyMen() => _world.Agents.Where(a => a.IsActive() && a.IsHuman && a != _world.MainAgent && OfMainParty(a)).ToList();

        private static bool OfMainParty(Agent a)
        {
            try { return a.Origin?.BattleCombatant == (IBattleCombatant)PartyBase.MainParty; }
            catch (Exception) { return false; }
        }

        private static string SwitchOverride(string key, string value)
        {
            string before = BattleSettings.Raw(key);
            BattleSettings.Override(key, value);
            return before;
        }

        // ---------------------------------------------------------------- play:fielddeploy

        /// <summary>
        /// play:fielddeploy (FieldDeployment). A band met: no fight yet; both hosts walk to lines apart, which takes time; an order given now lasts; the fight starts as it runs out, and takes
        /// the men as they stand, with those who had no agent behind their line; the player's men stand on the line until the enemy is on them. Then: too few men, no window; an
        /// ambush, no window and men fight as they stand; a lord's stand-off is the window, and a Charge from the bar ends it.
        /// </summary>
        private IEnumerable<float> FieldDeployTest()
        {
            var keep = new Dictionary<string, string>();
            keep["battle_deployment"] = SwitchOverride("battle_deployment", "1");
            keep["battle_deployment_s"] = SwitchOverride("battle_deployment_s", "25");
            PartyPresence.TestIgnoreView = true;
            try
            {
                foreach (float w in Guarded("the window", 300f, DeployWindow())) yield return w;
                foreach (float w in Guarded("no window", 120f, DeployNoWindow())) yield return w;
                foreach (float w in Guarded("the ambush", 150f, DeployAmbush())) yield return w;
                foreach (float w in Guarded("the stand-off", 240f, DeployStandOff())) yield return w;
            }
            finally
            {
                PartyPresence.TestIgnoreView = false;
                foreach (var kv in keep) BattleSettings.Override(kv.Key, kv.Value);
                FieldPlayerBack();
            }
        }

        private IEnumerable<float> DeployWindow()
        {
            OpenWorldBattles battles = _world.GetMissionBehavior<OpenWorldBattles>();
            FieldDeployment d = FieldDeployment.Instance;
            PartyPresence pp = PartyPresence.Instance;
            PartyOrders orders = PartyOrders.Instance;
            if (battles == null || d == null || pp == null || orders == null) { Fail($"  FAIL battles {battles != null}, deployment {d != null}, presence {pp != null}, orders {orders != null}"); yield break; }
            foreach (float w in FieldParty(90)) yield return w;
            MobileParty enemy = FieldBand(60);
            if (enemy == null) { Fail("  FAIL no bandits on the map"); yield break; }
            foreach (float w in WaitWalking(enemy, 30, 25)) yield return w;
            FieldStand();
            int fights0 = battles.PlayerFights;
            MeetHostile(enemy);
            for (int i = 0; i < 12 && d.Now != FieldDeployment.Phase.Forming; i++) yield return 0.5f;
            Check(d.Now == FieldDeployment.Phase.Forming && !OpenWorldCampaignContext.InPlayerFight && battles.PlayerFights == fights0,
                  $"met {enemy.Name}: a window, no fight (phase {d.Now}, in a fight {OpenWorldCampaignContext.InPlayerFight}, refused \"{d.Refused}\")");
            if (d.Now != FieldDeployment.Phase.Forming) { foreach (float w in FieldFinish()) yield return w; yield break; }
            float apart = (d.MyLine - d.TheirLine).Length;
            Check(apart >= BattleSettings.BattleDeploymentGap * 0.5f, $"the lines {apart:F0} m apart (asked {BattleSettings.BattleDeploymentGap:F0})");
            // The men walk: nobody jumps, and the walk takes time.
            yield return 1.5f;
            float toSlot0 = d.MeanToSlot(out int near0, out int sent0);
            Check(sent0 > 0 && near0 * 2 < sent0, $"after 2 s the enemy's men are on their way, not there: {near0} of {sent0} within 12 m of their places, mean {toSlot0:F0} m");
            var at = new Dictionary<Agent, Vec2>();
            foreach (Agent a in pp.MenOf(enemy)) at[a] = a.Position.AsVec2;
            float worst = 0f;
            for (int i = 0; i < 8; i++)
            {
                yield return 1f;
                foreach (Agent a in pp.MenOf(enemy).ToList())
                {
                    if (at.TryGetValue(a, out Vec2 was)) worst = Math.Max(worst, (a.Position.AsVec2 - was).Length);
                    at[a] = a.Position.AsVec2;
                }
            }
            float toSlot1 = d.MeanToSlot(out int near1, out int sent1);
            Check(worst < 16f, $"nobody jumped: the farthest any of them went in a second {worst:F1} m");
            Check(toSlot1 < toSlot0 * 0.85f, $"they walked towards their places: mean {toSlot0:F0} m -> {toSlot1:F0} m, {near1} of {sent1} there");
            var mine = _world.PlayerTeam.FormationsIncludingEmpty.Where(f => f.CountOfUnits > 0).ToList();
            Check(mine.Count > 0 && mine.All(f => f.GetReadonlyMovementOrderReference().OrderEnum == MovementOrder.MovementOrderEnum.Move && f.ArrangementOrder.OrderEnum == ArrangementOrder.ArrangementOrderEnum.Line),
                  "the player's formations are ordered to the line, in line: " + string.Join(", ", mine.Select(f => $"{f.FormationIndex} {f.CountOfUnits} {f.GetReadonlyMovementOrderReference().OrderEnum}/{f.ArrangementOrder.OrderEnum}")));
            Vec2 myAt = CentreOf(MyMen());
            Check(myAt.IsValid && (myAt - d.MyLine).Length < 70f, $"the player's men have come towards their line: {(myAt - d.MyLine).Length:F0} m from it");
            // An order given now lasts into the fight.
            Formation mineHeld = mine.OrderByDescending(f => f.CountOfUnits).First();
            OrderController oc = _world.PlayerTeam.PlayerOrderController;
            oc.ClearSelectedFormations();
            oc.SelectFormation(mineHeld);
            oc.SetOrder(OrderType.FollowMe);
            for (float t = 0f; t < 40f && !OpenWorldCampaignContext.InPlayerFight; t += 0.5f) yield return 0.5f;
            Check(OpenWorldCampaignContext.InPlayerFight, $"the time ran out and the fight started ({d.EndedBy})");
            yield return 2f;
            Check(mineHeld.CountOfUnits == 0 || mineHeld.GetReadonlyMovementOrderReference().OrderEnum == MovementOrder.MovementOrderEnum.Follow,
                  $"the order given in the window still stands: formation {mineHeld.FormationIndex} {mineHeld.GetReadonlyMovementOrderReference().OrderEnum}");
            List<Agent> foes = battles.PlayerFightEnemies();
            Vec2 mid = (d.MyLine + d.TheirLine) * 0.5f;
            int beyond = foes.Count(a => Vec2.DotProduct(a.Position.AsVec2 - mid, d.Forward) > 0f);
            Check(foes.Count > 0 && beyond * 10 >= foes.Count * 8, $"the fight took them where they stood, new men behind their line: {beyond} of {foes.Count} on their half of the field");
            var kept = mine.Where(f => f != mineHeld && f.CountOfUnits > 0 && orders.OnOurOrders(f)).ToList();
            Check(kept.Count == 0 || kept.Any(f => f.GetReadonlyMovementOrderReference().OrderEnum == MovementOrder.MovementOrderEnum.Stop),
                  "the rest stand on the line: " + string.Join(", ", kept.Select(f => $"{f.FormationIndex} {f.GetReadonlyMovementOrderReference().OrderEnum}")));
            int broken0 = orders.LinesBroken;
            for (int i = 0; i < 60 && orders.LinesBroken == broken0 && kept.Count > 0 && OpenWorldCampaignContext.InPlayerFight; i++) yield return 1f;
            Check(kept.Count == 0 || orders.LinesBroken > broken0, $"the enemy came on and the line charged ({orders.LinesBroken - broken0} formations, {string.Join(" | ", battles.Report())})");
            foreach (float w in FieldFinish()) yield return w;
            Check(PlayerEncounter.Current == null && WorldRunning() && d.Now == FieldDeployment.Phase.None, $"the world goes on (encounter {(PlayerEncounter.Current != null ? "OPEN" : "closed")}, window {d.Now})");
        }

        private IEnumerable<float> DeployNoWindow()
        {
            FieldDeployment d = FieldDeployment.Instance;
            string before = SwitchOverride("battle_deployment_min_men", "1000");
            try
            {
                foreach (float w in FieldParty(25)) yield return w;
                MobileParty enemy = FieldBand(12);
                if (enemy == null) { Fail("  FAIL no bandits on the map"); yield break; }
                FieldStand();
                MeetHostile(enemy);
                foreach (float w in WaitFight(6f)) yield return w;
                Check(OpenWorldCampaignContext.InPlayerFight && d.Refused.Contains("walking"), $"too few men: no window, straight to the fight (in a fight {OpenWorldCampaignContext.InPlayerFight}, refused \"{d.Refused}\")");
                foreach (float w in FieldFinish()) yield return w;
            }
            finally { BattleSettings.Override("battle_deployment_min_men", before); }
        }

        /// <summary>An ambush: <see cref="Ambush.Ambushes.JustSprang"/> as springing leaves it. No window, and the men are where the column had them.</summary>
        private IEnumerable<float> DeployAmbush()
        {
            FieldDeployment d = FieldDeployment.Instance;
            PartyPresence pp = PartyPresence.Instance;
            CalradiaWorldEngine.Gameplay.Ambush.Ambushes ambushes = CalradiaWorldEngine.Gameplay.Ambush.Ambushes.Instance;
            if (ambushes == null) { Record("  (no ambush system in this build: left out)"); yield break; }
            foreach (float w in FieldParty(60)) yield return w;
            MobileParty enemy = FieldBand(40);
            if (enemy == null) { Fail("  FAIL no bandits on the map"); yield break; }
            foreach (float w in WaitWalking(enemy, 20, 25)) yield return w;
            var at = pp.MenOf(enemy).ToDictionary(a => a, a => a.Position.AsVec2);
            SetQF(ambushes, "_sprung", enemy);
            SetQF(ambushes, "_sprungAt", QF<float>(ambushes, "_t"));
            FieldStand();
            MeetHostile(enemy);
            foreach (float w in WaitFight(6f)) yield return w;
            Check(OpenWorldCampaignContext.InPlayerFight && d.Refused.Contains("ambush"), $"sprung: no window (in a fight {OpenWorldCampaignContext.InPlayerFight}, refused \"{d.Refused}\")");
            float moved = at.Where(kv => kv.Key.IsActive()).Select(kv => (kv.Key.Position.AsVec2 - kv.Value).Length).DefaultIfEmpty(0f).Average();
            Check(at.Count > 0 && moved < 20f, $"they fight as they stood: {at.Count} men, on average {moved:F0} m from where they walked");
            SetQF(ambushes, "_sprung", null);
            foreach (float w in FieldFinish()) yield return w;
        }

        /// <summary>A lord's stand-off is the window: Parley stands, the men form up, and the bar's Charge ends both.</summary>
        private IEnumerable<float> DeployStandOff()
        {
            FieldDeployment d = FieldDeployment.Instance;
            Parley parley = Parley.Instance;
            if (parley == null || !BattleSettings.SocietyParley) { Record("  (society_parley off: no stand-off to read)"); yield break; }
            foreach (float w in FieldParty(90)) yield return w;
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            MobileParty lord = MobileParty.AllLordParties.Where(p => p.IsActive && p.LeaderHero != null && p.MapEvent == null && p.CurrentSettlement == null && p.Army == null && !p.IsCurrentlyAtSea &&
                    p.MapFaction is Kingdom && p.MapFaction != MobileParty.MainParty.MapFaction && p.LeaderHero != Hero.MainHero && p.MemberRoster.TotalHealthyCount > 15)
                .OrderBy(p => (p.Position.ToVec2() - here).LengthSquared).FirstOrDefault();
            if (lord == null) { Fail("  FAIL no lord's party"); yield break; }
            bool declared = false;
            if (!lord.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction))
            {
                DeclareWarAction.ApplyByDefault(MobileParty.MainParty.MapFaction, lord.MapFaction);
                declared = true;
            }
            lord.Position = new CampaignVec2(here + new Vec2(2f, 0f), true);
            lord.Ai.SetDoNotMakeNewDecisions(true);
            lord.SetMoveModeHold();
            try
            {
                foreach (float w in WaitWalking(lord, 10, 25)) yield return w;
                FieldStand();
                MeetHostile(lord);
                for (int i = 0; i < 16 && d.Now != FieldDeployment.Phase.Forming; i++) yield return 0.5f;
                Check(parley.Now == Parley.Phase.Standing && d.Now == FieldDeployment.Phase.Forming && !OpenWorldCampaignContext.InPlayerFight,
                      $"{lord.Name}: the stand-off and the window together (parley {parley.Now}, window {d.Now}, fight {OpenWorldCampaignContext.InPlayerFight})");
                yield return 5f;
                var formed = _world.PlayerTeam.FormationsIncludingEmpty.Where(f => f.CountOfUnits > 0).ToList();
                Check(formed.Count > 0 && formed.Any(f => f.GetReadonlyMovementOrderReference().OrderEnum == MovementOrder.MovementOrderEnum.Move) && d.MenSent > 0,
                      $"both hosts form up in it ({d.MenSent} of theirs sent in all; {string.Join(", ", formed.Select(f => f.GetReadonlyMovementOrderReference().OrderEnum))})");
                OrderController oc = _world.PlayerTeam.PlayerOrderController;
                oc.SelectAllFormations();
                oc.SetOrder(OrderType.Charge);
                foreach (float w in WaitFight(6f)) yield return w;
                Check(OpenWorldCampaignContext.InPlayerFight && parley.Now == Parley.Phase.Done, $"the bar's Charge ends the stand-off: the fight is on (parley {parley.Now}: {parley.LastEvent}; window ended by \"{d.EndedBy}\")");
                foreach (float w in FieldFinish()) yield return w;
            }
            finally
            {
                if (lord.IsActive) lord.Ai.SetDoNotMakeNewDecisions(false);
                if (declared && lord.MapFaction != null && lord.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction)) MakePeaceAction.Apply(MobileParty.MainParty.MapFaction, lord.MapFaction);
            }
        }

        // ---------------------------------------------------------------- play:fieldhud

        /// <summary>
        /// play:fieldhud (BattleHudView; launch with battle_hud=1, the markers are added as the world opens). The table's numbers against the MapEvent's own casualties; native's feed; Tab; the panel
        /// holding the encounter until Done, its result and rewards, then the encounter's menus; a second fight in the session ending by riding off, the panel closing by itself.
        /// </summary>
        private IEnumerable<float> FieldHudTest()
        {
            string before = SwitchOverride("battle_hud", "1");
            string panel = SwitchOverride("battle_end_panel_s", "6");
            PartyPresence.TestIgnoreView = true;
            try
            {
                foreach (float w in Guarded("the fight's HUD", 300f, HudVictory())) yield return w;
                foreach (float w in Guarded("riding off", 150f, HudRideOff())) yield return w;
            }
            finally
            {
                PartyPresence.TestIgnoreView = false;
                BattleSettings.Override("battle_hud", before);
                BattleSettings.Override("battle_end_panel_s", panel);
                SimInput.Uninstall();
                FieldPlayerBack();
            }
        }

        private IEnumerable<float> HudVictory()
        {
            BattleHudView hud = BattleHudView.Instance;
            OpenWorldBattles battles = _world.GetMissionBehavior<OpenWorldBattles>();
            if (hud == null || battles == null) { Fail($"  FAIL the view in the mission {hud != null}, battles {battles != null}"); yield break; }
            BattleSettings.Override("battle_end_panel_s", "60");
            foreach (float w in FieldParty(70)) yield return w;
            MobileParty enemy = FieldBand(45);
            if (enemy == null) { Fail("  FAIL no bandits on the map"); yield break; }
            int mineAll = MobileParty.MainParty.MemberRoster.TotalHealthyCount, theirsAll = enemy.MemberRoster.TotalHealthyCount;
            FieldStand();
            MeetHostile(enemy);
            foreach (float w in WaitFight(60f)) yield return w;
            if (!OpenWorldCampaignContext.InPlayerFight) { Fail("  FAIL no fight"); yield break; }
            yield return 3f;
            Check(hud.Score != null && hud.Fights > 0, $"the scoreboard is up ({hud.LastLoadMs:F0} ms to load)");
            if (hud.Score == null) { foreach (float w in FieldFinish()) yield return w; yield break; }
            MapEvent ev = MobileParty.MainParty.MapEvent;
            bool attacker = ev.PlayerSide == BattleSideEnum.Attacker;
            var myScore = attacker ? hud.Score.Attackers : hud.Score.Defenders;
            var theirScore = attacker ? hud.Score.Defenders : hud.Score.Attackers;
            Check(hud.Score.IsPowerComparerEnabled, "the power bar is on");
            int CountOf(SPScoreboardSideVM s) => s.Score.Remaining + s.Score.Dead + s.Score.Wounded + s.Score.Routed;
            Check(CountOf(myScore) == mineAll && CountOf(theirScore) == theirsAll, $"the table has the armies, by the MapEvent's sides: yours {CountOf(myScore)} of {mineAll}, theirs {CountOf(theirScore)} of {theirsAll} (the player {ev.PlayerSide})");
            float power0 = theirScore.CurrentPower;
            foreach (float w in StrikeDownEnemies(5f, 3)) yield return w;
            yield return 2f;
            int recorded = ev.GetMapEventSide(ev.PlayerSide.GetOppositeSide()).TroopCasualties;
            int shown = theirScore.Score.Dead + theirScore.Score.Wounded;
            Check(recorded > 0 && shown == recorded, $"the table's fallen are the MapEvent's: table {shown}, the MapEvent's casualties {recorded}");
            Check(theirScore.CurrentPower < power0, $"the bar moved: their power {power0:F0} -> {theirScore.CurrentPower:F0}");
            Check(hud.FeedKills >= recorded || BannerlordConfig.KillFeedVisualType >= 2, $"the feed had every fall: {hud.FeedKills} lines (option {BannerlordConfig.KillFeedVisualType})");
            yield return 2f;
            Check(theirScore.Morale > 0f && theirScore.Morale <= 100f, $"their morale in the table, the men's own: {theirScore.Morale:F0}; yours {myScore.Morale:F0}");
            // Tab held.
            SimInput sim = SimInput.Install();
            InputKey tab = HotKeyManager.GetCategory("ScoreboardHotKeyCategory")?.GetHotKey("HoldShow")?.Keys?.FirstOrDefault()?.InputKey ?? InputKey.Tab;
            if (sim != null)
            {
                sim.Gamepad = false;
                sim.KeyboardMouse = true;
                sim.Press(tab, 60);
                yield return 0.5f;
                Check(hud.TableShown, $"{tab} held: the table shows");
                sim.Release(tab);
                yield return 0.5f;
                Check(!hud.TableShown, $"{tab} let go: it closes");
                sim.ReleaseAll();
                SimInput.Uninstall();
            }
            MissionBehavior markers = _world.MissionBehaviors.FirstOrDefault(b => b.GetType().Name == "MissionGauntletFormationMarker");
            Check(markers != null || !BattleSettings.BattleHud, "native's formation markers are in the mission (they go in as the world opens: launch with battle_hud=1)");
            // The end.
            foreach (float w in StrikeDownEnemies(120f, 25))
            {
                if (hud.EndPanelUp) break;
                yield return w;
            }
            for (int i = 0; i < 40 && !hud.EndPanelUp; i++) yield return 0.5f;
            Check(hud.EndPanelUp && OpenWorldCampaignContext.InPlayerFight && Campaign.Current.CurrentMenuContext == null && PlayerEncounter.Current != null,
                  $"it is over and the results hold the encounter (panel {hud.EndPanelUp}, menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"})");
            yield return 2.5f;
            Check(hud.Score != null && hud.Score.IsOver && hud.Score.BattleResultIndex == 1 && hud.TableShown, $"the panel opened by itself: {hud.Score?.BattleResult}, result {hud.Score?.BattleResultIndex}, shown {hud.TableShown}");
            Record($"  its rewards: {hud.ResultLines} lines");
            yield return 1f;
            hud.Score?.ExecuteQuitAction();
            yield return 1.5f;
            Check(!hud.EndPanelUp && hud.LastClosedBy == "Done", $"Done closes it ({hud.LastClosedBy})");
            var seen = new List<string>();
            foreach (float w in DriveEncounterTaking(() => PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null && Game.Current.GameStateManager.ActiveState is MissionState, seen)) yield return w;
            foreach (string s in seen) Record("  " + s);
            Check(seen.Any(s => s.StartsWith("menu encounter")) || seen.Contains("loot screen") || seen.Contains("prisoner screen"), "native's encounter took the result after it");
            Check(hud.Score == null && WorldRunning(), $"the scoreboard is gone, the world goes on");
            FieldPlayerBack();
            yield return 1f;
        }

        private IEnumerable<float> HudRideOff()
        {
            BattleHudView hud = BattleHudView.Instance;
            BattleSettings.Override("battle_end_panel_s", "6");
            foreach (float w in FieldParty(5, 0f)) yield return w;
            MobileParty.MainParty.MemberRoster.RemoveIf(e => e.Character != CharacterObject.PlayerCharacter && !e.Character.IsHero);
            MobileParty enemy = FieldBand(12);
            if (enemy == null) { Fail("  FAIL no bandits on the map"); yield break; }
            FieldStand();
            MeetHostile(enemy);
            foreach (float w in WaitFight(30f)) yield return w;
            if (!OpenWorldCampaignContext.InPlayerFight) { Fail("  FAIL no fight"); yield break; }
            yield return 3f;
            Check(hud.Score != null, "a second fight in the session has its scoreboard");
            Agent me = _world.MainAgent;
            for (int i = 0; i < 30 && OpenWorldCampaignContext.InPlayerFight && !hud.EndPanelUp; i++)
            {
                me.TeleportToPosition(Ground(me.Position.AsVec2 + new Vec2(40f, 0f)));
                yield return 1f;
            }
            Check(hud.EndPanelUp, $"ridden clear: the panel (last outcome: {_world.GetMissionBehavior<OpenWorldBattles>()?.LastOutcome})");
            int index = hud.Score?.BattleResultIndex ?? -9;
            Check(index == 2, $"as a retreat: result {index}");
            for (int i = 0; i < 30 && OpenWorldCampaignContext.InPlayerFight; i++) yield return 0.5f;
            Check(!OpenWorldCampaignContext.InPlayerFight && hud.LastClosedBy == "the time", $"no Done pressed: it closes by itself and the fight ends ({hud.LastClosedBy})");
            FieldPlayerBack();
            yield return 2f;
        }

        // ---------------------------------------------------------------- play:fieldorders

        /// <summary>
        /// play:fieldorders (launch with battle_orders=1 and enemy_formations=1: the target handler goes in as the world opens, and targets need formations). The order bar by its key; Move goes where it is
        /// sent; a charge at one enemy formation, and the bar's own focus; fall back is a walk; a formation's retreat runs and does not vanish; a rally; a general retreat, nobody lost for it, and the
        /// fight ends "escaped" when the player rides clear.
        /// </summary>
        private IEnumerable<float> FieldOrdersTest()
        {
            string before = SwitchOverride("battle_orders", "1");
            string formations = SwitchOverride("enemy_formations", "1");
            string men = SwitchOverride("enemy_formations_relief_men", "0");
            PartyPresence.TestIgnoreView = true;
            try
            {
                foreach (float w in Guarded("the orders", 420f, OrdersSteps())) yield return w;
            }
            finally
            {
                PartyPresence.TestIgnoreView = false;
                PartyPresence.TestAllInView = false;
                BattleSettings.Override("battle_orders", before);
                BattleSettings.Override("enemy_formations", formations);
                BattleSettings.Override("enemy_formations_relief_men", men);
                FieldPlayerBack();
            }
        }

        private IEnumerable<float> OrdersSteps()
        {
            OpenWorldBattles battles = _world.GetMissionBehavior<OpenWorldBattles>();
            PartyOrders orders = PartyOrders.Instance;
            if (battles == null || orders == null) { Fail("  FAIL no battles or no orders"); yield break; }
            foreach (float w in FieldParty(110)) yield return w;
            MobileParty enemy = FieldBand(70);
            if (enemy == null) { Fail("  FAIL no bandits on the map"); yield break; }
            FieldStand();
            MeetHostile(enemy);
            foreach (float w in WaitFight(60f)) yield return w;
            if (!OpenWorldCampaignContext.InPlayerFight) { Fail("  FAIL no fight"); yield break; }
            yield return 4f;
            Agent me = _world.MainAgent;
            Record($"  the engine says the player stands inside the boundaries: {_world.IsPositionInsideBoundaries(me.Position.AsVec2)} (the world has none; Move, Fall back and a running man's fade all read it)");
            Team team = _world.PlayerTeam;
            OrderController oc = team.PlayerOrderController;
            foreach (float w in SiegeOrdersCheck.Run(_world, Record, Check)) yield return w;
            Check(orders.OrdersByPlayer > 0, $"the bar's key reached the player's order log: {orders.OrdersByPlayer} orders, last {orders.LastPlayerOrder}");
            // Hold everyone so what follows is the order's doing.
            oc.SelectAllFormations();
            oc.SetOrder(OrderType.StandYourGround);
            yield return 2f;
            var formed = team.FormationsIncludingEmpty.Where(f => f.CountOfUnits > 0).OrderByDescending(f => f.CountOfUnits).ToList();
            Formation first = formed.FirstOrDefault();
            if (first == null) { Fail("  FAIL no formation of the player's"); yield break; }
            // Move.
            Vec2 from = first.CachedAveragePosition;
            List<Agent> foes = battles.PlayerFightEnemies();
            Vec2 foeAt = CentreOf(foes);
            Vec2 away = foeAt.IsValid && (from - foeAt).LengthSquared > 1f ? (from - foeAt).Normalized() : new Vec2(1f, 0f);
            Vec2 sent = from + away * 35f;
            oc.ClearSelectedFormations();
            oc.SelectFormation(first);
            oc.SetOrderWithPosition(OrderType.Move, new WorldPosition(_world.Scene, UIntPtr.Zero, Ground(sent), false));
            for (int i = 0; i < 20; i++) yield return 1f;
            float got = (first.CachedAveragePosition - sent).Length;
            Check(got < (from - sent).Length * 0.6f, $"Move goes where it is sent: {(from - sent).Length:F0} m off at the order, {got:F0} m now ({first.GetReadonlyMovementOrderReference().OrderEnum})");
            // A target.
            Team theirs = battles.EnemyTeam;
            Formation target = theirs.FormationsIncludingEmpty.Where(f => f.CountOfUnits > 0).OrderByDescending(f => f.CountOfUnits).FirstOrDefault();
            Check(target != null, $"the enemy has formations to target: {string.Join(", ", theirs.FormationsIncludingEmpty.Where(f => f.CountOfUnits > 0).Select(f => $"{f.FormationIndex} {f.CountOfUnits}"))}");
            MissionBehavior ui = _world.MissionBehaviors.FirstOrDefault(b => b.GetType().Name == "MissionGauntletSingleplayerOrderUIHandler");
            object handler = ui == null ? null : AccessTools.Field(ui.GetType(), "_formationTargetHandler")?.GetValue(ui);
            Check(handler != null, "the order bar has native's target handler (it goes in as the world opens: launch with battle_orders=1)");
            if (target != null)
            {
                if (handler != null)
                {
                    // The bar's own way: the camera on a formation focuses it. (A line, not a check: within 70 px of the screen's middle at whatever pitch the camera has. The playtest's eye decides.)
                    object focused = null;
                    for (int i = 0; i < 16 && focused == null; i++)
                    {
                        if (ScreenManager.TopScreen is MissionScreen ms)
                        {
                            Vec2 look = target.CachedAveragePosition - ms.CombatCamera.Position.AsVec2;
                            ms.CameraBearing = new Vec3(look.x, look.y, 0f).RotationZ;
                        }
                        yield return 0.5f;
                        focused = AccessTools.Field(ui.GetType(), "_focusedFormation")?.GetValue(ui);
                    }
                    Record($"  looking at the enemy, the bar focuses: {(focused as Formation)?.FormationIndex.ToString() ?? "none"}, of the {(focused as Formation)?.Team?.Side.ToString() ?? "-"} team");
                }
                float toTarget0 = (first.CachedAveragePosition - target.CachedAveragePosition).Length;
                oc.ClearSelectedFormations();
                oc.SelectFormation(first);
                oc.SetOrderWithFormation(OrderType.Charge, target);
                yield return 8f;
                MovementOrder.MovementOrderEnum kind = first.GetReadonlyMovementOrderReference().OrderEnum;
                Check(first.TargetFormation == target && kind == MovementOrder.MovementOrderEnum.ChargeToTarget, $"the charge has its target: {kind}, target {first.TargetFormation?.FormationIndex.ToString() ?? "none"}");
                float toTarget1 = target.CountOfUnits > 0 ? (first.CachedAveragePosition - target.CachedAveragePosition).Length : 0f;
                Check(toTarget1 < toTarget0, $"they go at it: {toTarget0:F0} m -> {toTarget1:F0} m");
            }
            // Fall back: a walk, not a rout.
            oc.ClearSelectedFormations();
            oc.SelectFormation(first);
            oc.SetOrder(OrderType.StandYourGround);
            yield return 2f;
            Vec2 stood = first.CachedAveragePosition;
            int menFirst = first.CountOfUnits;
            oc.SetOrder(OrderType.FallBack);
            yield return 6f;
            int running = first.GetUnitsWithoutDetachedOnes().Count(a => a.IsActive() && a.IsRunningAway);
            Check(running * 5 <= Math.Max(1, menFirst), $"Fall back is no rout: {running} of {menFirst} running, the formation {(first.CachedAveragePosition - stood).Length:F0} m on, order {first.GetReadonlyMovementOrderReference().OrderEnum}");
            // A formation's retreat, in full view: they run, they do not vanish where they stand.
            PartyPresence.TestAllInView = true;
            List<Agent> men = first.GetUnitsWithoutDetachedOnes().Where(a => a.IsActive()).ToList();
            int routed0 = battles.FledInPlayerFight;
            oc.SetOrder(OrderType.Retreat);
            Vec2 was = CentreOf(men);
            yield return 5f;
            int alive = men.Count(a => a.IsActive());
            int runningNow = men.Count(a => a.IsActive() && a.IsRunningAway);
            Vec2 now = CentreOf(men);
            Check(men.Count > 0 && alive * 10 >= men.Count * 9, $"Retreat, in view: they do not vanish where they stand: {alive} of {men.Count} still on the field after 5 s");
            Check(alive > 0 && runningNow * 10 >= alive * 8, $"they run: {runningNow} of {alive}");
            Check(now.IsValid && (now - was).Length > 8f, $"they get away: {(now - was).Length:F0} m in 5 s");
            // A rally: another order stops the running.
            oc.SetOrder(OrderType.StandYourGround);
            yield return 3f;
            int still = men.Count(a => a.IsActive() && a.IsRunningAway);
            Check(still * 5 <= Math.Max(1, men.Count(a => a.IsActive())), $"an order rallies them: {still} of {men.Count(a => a.IsActive())} still running");
            PartyPresence.TestAllInView = false;
            // The general retreat.
            int healthy0 = MobileParty.MainParty.MemberRoster.TotalHealthyCount;
            int retreats0 = OpenWorldBattles.GeneralRetreats;
            Check(battles.OrderGeneralRetreat() && OpenWorldBattles.GeneralRetreats == retreats0 + 1, "a general retreat ordered");
            yield return 5f;
            List<Agent> mine = MyMen();
            int gone = mine.Count(a => a.IsRunningAway);
            Check(mine.Count == 0 || gone * 10 >= mine.Count * 8, $"the side runs: {gone} of {mine.Count}");
            for (int i = 0; i < 120 && MyMen().Count > 0 && OpenWorldCampaignContext.InPlayerFight; i++) yield return 1f;
            Check(MyMen().Count == 0, $"they have left the field ({MyMen().Count} still on it; {battles.FledInPlayerFight - routed0} counted as leaving)");
            me = _world.MainAgent;
            for (int i = 0; i < 30 && OpenWorldCampaignContext.InPlayerFight; i++)
            {
                me?.TeleportToPosition(Ground((me?.Position.AsVec2 ?? Vec2.Zero) + new Vec2(40f, 0f)));
                yield return 1f;
            }
            Check(!OpenWorldCampaignContext.InPlayerFight && battles.LastOutcome.StartsWith("escaped"), $"the player rode clear: {battles.LastOutcome}");
            int healthy1 = MobileParty.MainParty.MemberRoster.TotalHealthyCount;
            Check(healthy1 > 0 && healthy1 + 40 >= healthy0, $"those who ran are still his: {healthy0} healthy before the retreat, {healthy1} after");
            FieldPlayerBack();
            yield return 2f;
        }

        // ---------------------------------------------------------------- play:fieldmorale

        /// <summary>
        /// play:fieldmorale. Men fall by cheat blows, and nothing else is touched: morale near them falls; a man runs with the 4:1 rule not having fired; the army breaks; men left the field alive; victory.
        /// Then the player's own side: his men break, he does not.
        /// </summary>
        private IEnumerable<float> FieldMoraleTest()
        {
            // (Launch with set:battle_morale=1: native's panic handler goes in as the world opens. play:fieldmorale_off holds the switch off for
            // the fight, the handler in, and must fail.)
            string before = SwitchOverride("battle_morale", TurnOn("battle_morale"));
            // (Nobody joins: at Sargot lords and parties passing by joined the fight -- 226 on his side against 120, the Looters broke at 1
            // of 120 after the joiners had cut them down, and his own army never broke with 138 beside him, run 20261106_190759. Morale is
            // read between the two armies the test sets up; joining is party_witnesses' own pair.)
            Pin("party_witnesses", "0");
            PartyPresence.TestIgnoreView = true;
            try
            {
                foreach (float w in Guarded("the enemy's army", 300f, MoraleEnemySide())) yield return w;
                foreach (float w in Guarded("the player's army", 240f, MoraleOwnSide())) yield return w;
            }
            finally
            {
                PartyPresence.TestIgnoreView = false;
                BattleSettings.Override("battle_morale", before);
                FieldPlayerBack();
            }
        }

        private static float MeanMoraleOf(IEnumerable<Agent> men)
        {
            var list = men.Where(a => a.IsActive() && !a.IsRunningAway && a.IsAIControlled).Select(a => a.GetMorale()).ToList();
            return list.Count > 0 ? list.Average() : -1f;
        }

        private IEnumerable<float> MoraleEnemySide()
        {
            OpenWorldBattles battles = _world.GetMissionBehavior<OpenWorldBattles>();
            if (battles == null) { Fail("  FAIL no battles"); yield break; }
            foreach (float w in FieldParty(100)) yield return w;
            MobileParty enemy = FieldBand(120);
            if (enemy == null) { Fail("  FAIL no bandits on the map"); yield break; }
            _moraleBroken = enemy;
            int all = enemy.MemberRoster.TotalHealthyCount;
            FieldStand();
            MeetHostile(enemy);
            foreach (float w in WaitFight(60f)) yield return w;
            if (!OpenWorldCampaignContext.InPlayerFight) { Fail("  FAIL no fight"); yield break; }
            // The fight adds native's handler at its first update, a few frames after InPlayerFight turns true: release run A
            // 20261116_224041 checked 45 ms before the add ("battles: native's panic handler is in the mission" at 22:15:16.243).
            for (int i = 0; i < 10 && _world.GetMissionBehavior<MissionAgentPanicHandler>() == null; i++) yield return 0.5f;
            Check(_world.GetMissionBehavior<MissionAgentPanicHandler>() != null, "native's panic handler is in the mission");
            yield return 5f;
            // Keep the player's men out of it: what breaks them is what falls near them, not who stands in front of them.
            OrderController oc = _world.PlayerTeam.PlayerOrderController;
            oc.SelectAllFormations();
            oc.SetOrder(OrderType.StandYourGround);
            List<Agent> foes = battles.PlayerFightEnemies();
            float morale0 = MeanMoraleOf(foes);
            int falls0 = OpenWorldBattles.MoraleFalls, shaken0 = OpenWorldBattles.MoraleShaken, routs0 = OpenWorldBattles.KeepRouts, broken0 = OpenWorldBattles.ArmiesBroken;
            // A fifth of them, near each other.
            Vec2 at = CentreOf(foes);
            foreach (Agent a in foes.OrderBy(x => (x.Position.AsVec2 - at).LengthSquared).Take(Math.Max(6, foes.Count / 5)).ToList()) KillSafe(a);
            yield return 2f;
            foes = battles.PlayerFightEnemies();
            float morale1 = MeanMoraleOf(foes);
            Check(OpenWorldBattles.MoraleFalls > falls0 && OpenWorldBattles.MoraleShaken > shaken0, $"falls shake the men near: {OpenWorldBattles.MoraleFalls - falls0} falls, {OpenWorldBattles.MoraleShaken - shaken0} men shaken");
            Check(morale0 > 0f && morale1 < morale0 - 1f, $"their mean morale fell by itself: {morale0:F1} -> {morale1:F1}");
            Check(OpenWorldBattles.FallsOffMain == 0, $"every fall was seen on the main thread (off it: {OpenWorldBattles.FallsOffMain})");
            int firstRunners = -1;
            for (int i = 0; i < 150 && OpenWorldCampaignContext.InPlayerFight; i++)   // (150 s, not 60: run 20261114_183530 broke the army 69 s in, so the check failed with the break 9 s away)
            {
                foes = battles.PlayerFightEnemies();
                int runners = foes.Count(a => a.IsRunningAway);
                if (runners > 0 && firstRunners < 0)
                {
                    firstRunners = runners;
                    Record($"  the first men run at {OpenWorldBattles.MoraleFalls - falls0} falls: {runners} of {foes.Count}; armies broken {OpenWorldBattles.ArmiesBroken - broken0}, 4:1 routs {OpenWorldBattles.KeepRouts - routs0}");
                }
                if (OpenWorldBattles.ArmiesBroken > broken0) break;
                foreach (Agent a in foes.Where(x => !x.IsRunningAway).Take(4).ToList()) KillSafe(a);
                yield return 1f;
            }
            Check(OpenWorldBattles.ArmiesBroken > broken0 && OpenWorldBattles.LastArmyBreak.Contains(enemy.Name.ToString()), $"the army broke: {OpenWorldBattles.LastArmyBreak}");
            Check(OpenWorldBattles.KeepRouts == routs0, $"not by the 4:1 rule ({OpenWorldBattles.KeepRouts - routs0} routs)");
            yield return 4f;
            foes = battles.PlayerFightEnemies();
            int run = foes.Count(a => a.IsRunningAway);
            Check(foes.Count == 0 || run * 10 >= foes.Count * 7, $"it goes through the whole of it: {run} of {foes.Count} run");
            Check(_world.MainAgent == null || !_world.MainAgent.IsRunningAway, "the player is not made to run");
            // This fight's own end, not the player being out of every fight: at Sargot more Looters came on 50 s after a victory 32 s
            // past the break, and the player was in a second fight when this was read (run 20261106_152539).
            string outcome0 = battles.LastOutcome;
            for (int i = 0; i < 90 && OpenWorldCampaignContext.InPlayerFight && battles.LastOutcome == outcome0; i++)
            {
                BattleHudView hud = BattleHudView.Instance;
                if (hud != null && hud.EndPanelUp) hud.CloseEndPanel("the test");
                yield return 1f;
            }
            bool ended = battles.LastOutcome != outcome0 || !OpenWorldCampaignContext.InPlayerFight;
            Check(ended && battles.LastOutcome.StartsWith("victory"), $"the broken army lost the field: {battles.LastOutcome}");
            for (int i = 0; i < 30 && OpenWorldCampaignContext.InPlayerFight; i++)
            {
                BattleHudView hud = BattleHudView.Instance;
                if (hud != null && hud.EndPanelUp) hud.CloseEndPanel("the test");
                yield return 1f;
            }
            Check(OpenWorldBattles.LastFightFled > 0, $"men left it alive, not killed: {OpenWorldBattles.LastFightFled}");
            _afterEnemyFight?.Invoke();   // (play:routend reads the encounter here, before the aftermath is played through)
            foreach (float w in FieldFinish(false)) yield return w;
            Check(WorldRunning() && PlayerEncounter.Current == null, "the world goes on");
        }

        private IEnumerable<float> MoraleOwnSide()
        {
            OpenWorldBattles battles = _world.GetMissionBehavior<OpenWorldBattles>();
            foreach (float w in FieldParty(50)) yield return w;
            // (Not the band the first half broke: its men come back into the fight still panicked, count as no enemy standing, and
            // his side is never outnumbered -- run 20261106_192333 struck down 34 of his 48 and nothing broke.)
            MobileParty enemy = FieldBand(100, _moraleBroken);
            if (enemy == null) { Fail("  FAIL no bandits on the map"); yield break; }
            Record($"  against {enemy.Name} ({enemy.MemberRoster.TotalHealthyCount} men){(enemy == _moraleBroken ? " -- THE BAND THE FIRST HALF BROKE" : "")}");
            FieldStand();
            MeetHostile(enemy);
            foreach (float w in WaitFight(60f)) yield return w;
            if (!OpenWorldCampaignContext.InPlayerFight) { Fail("  FAIL no fight"); yield break; }
            yield return 5f;
            int broken0 = OpenWorldBattles.ArmiesBroken;
            Agent me = _world.MainAgent;
            // His party's men in the fight from the start, and those the test strikes down: the rest must run, alone as their nerve goes
            // or with the break (run 20261106_155505 read only the men still standing at the break -- 1 of 50 -- after the others had run).
            List<Agent> start = MyPartyMen().Where(a => battles != null && battles.IsFighter(a)).ToList();
            var struck = new HashSet<Agent>();
            for (int i = 0; i < 60 && OpenWorldBattles.ArmiesBroken == broken0 && OpenWorldCampaignContext.InPlayerFight; i++)
            {
                List<Agent> men = MyMen();
                if (men.Count == 0) break;
                // (2 a second. It was 6 while Sargot's parties joined him (162 on his side against 45, run 20261106_152539); with
                // party_witnesses pinned off nobody joins, and at 6 the army broke only at 3 of 50 left -- the break isn't read before
                // the fight's 20th second -- leaving 7 men to judge it by, run 20261106_200437.)
                foreach (Agent a in men.Where(x => !x.IsRunningAway).Take(2).ToList()) { struck.Add(a); KillSafe(a); }
                yield return 1f;
            }
            Check(OpenWorldBattles.ArmiesBroken > broken0 && !OpenWorldBattles.LastArmyBreak.StartsWith(enemy.Name.ToString()), $"the player's own army broke: {OpenWorldBattles.LastArmyBreak}");
            // (Run 20261105_153243: every man not running at 3 s was a townsman or townswoman on his team -- the town's people, not his army.
            // Only his own party's men are read, taken as the army breaks; a man who has left the field by 6 s has run.)
            // (Run 20261105_184733: 63 of his party by origin against 50 sent to the fight -- his walkers outside it counted too. Only the
            // battle's men: a man the fight never took has nothing to run from.)
            List<Agent> his = MyPartyMen().Where(a => battles != null && battles.IsFighter(a)).ToList();
            Record($"  on his team as it breaks: {his.Count} of his party, {MyMen().Count - his.Count} others (townsfolk, men of parties that joined him)");
            Check(his.Count > 0, "his party's men are known by their origin");
            yield return 3f;
            int running3 = his.Count(a => a.IsActive() && a.IsRunningAway);
            // (Run 20261105_105101: 22 of 34 at 3.7 s, the bar 7 in 10. Each man who is not running, as he stands: whether his nerve went (native's
            // flags), how near the enemy, how fast. Read again at 6 s: a break goes through an army over seconds.)
            foreach (Agent a in his.Where(x => x.IsActive() && !x.IsRunningAway).Take(12))
            {
                CommonAIComponent ai = a.CommonAIComponent;
                float near = _world.Agents.Where(IsFoeOfPlayer).Select(o => (o.Position - a.Position).Length).DefaultIfEmpty(999f).Min();   // (an invalid team's IsEnemyOf throws: run 20261105_130938)
                Record($"    not running: #{a.Index} {a.Character?.StringId}, morale {a.GetMorale():F1}, panicked {ai?.IsPanicked}, retreating {ai?.IsRetreating}, nearest enemy {near:F0} m, speed {a.Velocity.AsVec2.Length:F1}, mounted {a.HasMount}, formation {a.Formation?.FormationIndex.ToString() ?? "none"}");
            }
            yield return 3f;
            int gone = his.Count(a => !a.IsActive() && a.State == AgentState.Routed);
            int fell = his.Count(a => !a.IsActive() && a.State != AgentState.Routed);
            int ran = his.Count(a => a.IsActive() && a.IsRunningAway) + gone, count = his.Count - fell;
            Record($"  his men running: {running3} of {his.Count} at 3 s; at 6 s {ran} of {count} running or gone from the field ({gone} gone), {fell} fell since the break");
            Check(count == 0 || ran * 10 >= count * 7, $"his men run: {ran} of {count}");
            List<Agent> spared = start.Where(a => !struck.Contains(a)).ToList();
            int sparedRan = spared.Count(a => (a.IsActive() && a.IsRunningAway) || (!a.IsActive() && a.State == AgentState.Routed));
            int sparedFell = spared.Count(a => !a.IsActive() && a.State != AgentState.Routed);
            int sparedLeft = spared.Count - sparedFell;
            Record($"  of his party's {start.Count} in the fight: the test struck down {start.Count - spared.Count}; of the other {spared.Count}, {sparedRan} ran (alone or with the break), " +
                   $"{sparedFell} fell to the enemy, {sparedLeft - sparedRan} still stand");
            Check(sparedLeft >= 8 && sparedRan * 10 >= sparedLeft * 7, $"his army runs, not just its last men: {sparedRan} of {sparedLeft} he did not lose");
            Check(me != null && me.IsActive() && !me.IsRunningAway, "he does not");
            foreach (float w in FieldFinish()) yield return w;
        }

        // ---------------------------------------------------------------- play:fieldcaptains

        /// <summary>
        /// play:fieldcaptains (launch with battle_captains=1 and enemy_formations=1, or the enemy has no formations to lead). A lord's host against the player and a companion: the lord is its general and leads a
        /// formation, the companion leads one; when he falls the place is empty, not a dead man's; at the end nobody is left captain or general.
        /// </summary>
        private IEnumerable<float> FieldCaptainsTest()
        {
            string before = SwitchOverride("battle_captains", "1");
            string formations = SwitchOverride("enemy_formations", "1");
            string parley = SwitchOverride("society_parley", "0");
            PartyPresence.TestIgnoreView = true;
            try
            {
                foreach (float w in Guarded("the captains", 360f, CaptainsSteps())) yield return w;
            }
            finally
            {
                PartyPresence.TestIgnoreView = false;
                BattleSettings.Override("battle_captains", before);
                BattleSettings.Override("enemy_formations", formations);
                BattleSettings.Override("society_parley", parley);
                FieldPlayerBack();
            }
        }

        private IEnumerable<float> CaptainsSteps()
        {
            OpenWorldBattles battles = _world.GetMissionBehavior<OpenWorldBattles>();
            foreach (float w in FieldParty(70)) yield return w;
            Hero companion = MobileParty.MainParty.MemberRoster.GetTroopRoster().Where(e => e.Character.IsHero && e.Character != CharacterObject.PlayerCharacter).Select(e => e.Character.HeroObject).FirstOrDefault();
            if (companion == null)
            {
                companion = Hero.AllAliveHeroes.FirstOrDefault(h => h.IsWanderer && h.CompanionOf == null && h.PartyBelongedTo == null && h.PartyBelongedToAsPrisoner == null);
                if (companion != null)
                {
                    AddCompanionAction.Apply(Clan.PlayerClan, companion);
                    AddHeroToPartyAction.Apply(companion, MobileParty.MainParty, false);
                    yield return 3f;
                }
            }
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            MobileParty lord = MobileParty.AllLordParties.Where(p => p.IsActive && p.LeaderHero != null && p.MapEvent == null && p.CurrentSettlement == null && p.Army == null && !p.IsCurrentlyAtSea &&
                    p.MapFaction is Kingdom && p.MapFaction != MobileParty.MainParty.MapFaction && p.LeaderHero != Hero.MainHero && p.MemberRoster.TotalHealthyCount > 15)
                .OrderBy(p => (p.Position.ToVec2() - here).LengthSquared).FirstOrDefault();
            if (lord == null) { Fail("  FAIL no lord's party"); yield break; }
            Hero leader = lord.LeaderHero;
            bool declared = false;
            if (!lord.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction))
            {
                DeclareWarAction.ApplyByDefault(MobileParty.MainParty.MapFaction, lord.MapFaction);
                declared = true;
            }
            IFaction faction = lord.MapFaction;
            lord.Position = new CampaignVec2(here + new Vec2(1f, 0f), true);
            lord.Ai.SetDoNotMakeNewDecisions(true);
            lord.SetMoveModeHold();
            try
            {
                FieldStand();
                MeetHostile(lord);
                foreach (float w in WaitFight(60f)) yield return w;
                if (!OpenWorldCampaignContext.InPlayerFight) { Fail("  FAIL no fight"); yield break; }
                Team theirs = battles.EnemyTeam, mine = _world.PlayerTeam;
                Formation led = null;
                for (int i = 0; i < 30; i++)
                {
                    yield return 1f;
                    led = theirs.FormationsIncludingEmpty.FirstOrDefault(f => f.Captain?.Character == leader.CharacterObject);
                    if (led != null && theirs.GeneralAgent != null) break;
                }
                Record("  " + string.Join("; ", battles.CaptainsReport()));
                Check(theirs.GeneralAgent?.Character == leader.CharacterObject, $"{leader.Name} is the enemy's general ({theirs.GeneralAgent?.Name ?? "none"})");
                Check(led != null && led.CountOfUnits > 0, $"{leader.Name} leads formation {led?.FormationIndex.ToString() ?? "none"} ({led?.CountOfUnits ?? 0} men)");
                Agent lordAgent = led?.Captain;
                Check(lordAgent != null && lordAgent.IsActive(), "that captain is a living man on the field");
                Check(mine.GeneralAgent == _world.MainAgent, $"the player is still his side's general ({mine.GeneralAgent?.Name ?? "none"})");
                if (companion != null)
                {
                    Formation hisLed = null;
                    for (int i = 0; i < 12 && hisLed == null; i++)
                    {
                        hisLed = mine.FormationsIncludingEmpty.FirstOrDefault(f => f.Captain?.Character == companion.CharacterObject);
                        if (hisLed == null) yield return 1f;
                    }
                    Check(hisLed != null && hisLed.Captain.Formation == hisLed, $"{companion.Name} leads the player's formation {hisLed?.FormationIndex.ToString() ?? "none"} and stands in it");
                    Agent compAgent = hisLed?.Captain;
                    if (compAgent != null)
                    {
                        KillSafe(compAgent);
                        yield return 3f;
                        Check(hisLed.Captain == null || hisLed.Captain.IsActive(), $"fallen, no dead man leads that formation ({hisLed.Captain?.Name ?? "no captain"})");
                    }
                }
                if (lordAgent != null)
                {
                    KillSafe(lordAgent);
                    yield return 4f;
                    Check(theirs.GeneralAgent == null || theirs.GeneralAgent.IsActive(), $"their general fallen: no dead man commands ({theirs.GeneralAgent?.Name ?? "none"})");
                }
                foreach (float w in FieldFinish()) yield return w;
                Check(theirs.GeneralAgent == null && theirs.FormationsIncludingSpecialAndEmpty.All(f => f.Captain == null) && mine.FormationsIncludingSpecialAndEmpty.All(f => f.Captain == null),
                      "at the end nobody is left captain or general");
                Check(OpenWorldBattles.CaptainsGiven > 0 && WorldRunning(), $"{OpenWorldBattles.CaptainsGiven} captaincies given; the world goes on");
                Check(OpenWorldBattles.CaptainMovesThrew == 0 && OpenWorldBattles.CaptainRoundsThrew == 0, OpenWorldBattles.CaptainsCounts());
            }
            finally
            {
                if (lord.IsActive) lord.Ai.SetDoNotMakeNewDecisions(false);
                if (declared && faction.IsAtWarWith(MobileParty.MainParty.MapFaction)) MakePeaceAction.Apply(MobileParty.MainParty.MapFaction, faction);
            }
        }

        // ---------------------------------------------------------------- play:fieldchoices

        /// <summary>
        /// play:fieldchoices (launch with battle_choices=1 for the key; with battle_deployment on for the window). Send troops from the window: native's scoreboard and result; a demand accepted before and in the
        /// fight: prisoners with no fight or a cut-short one; surrender before and in the fight: a prisoner of theirs. The key opens the list.
        /// </summary>
        private IEnumerable<float> FieldChoicesTest()
        {
            string before = SwitchOverride("battle_choices", "1");
            string deploy = SwitchOverride("battle_deployment", "1");
            string force = SwitchOverride("society_force_surrender", "1");
            PartyPresence.TestIgnoreView = true;
            try
            {
                foreach (float w in Guarded("send troops", 180f, ChoiceSendTroops())) yield return w;
                foreach (float w in Guarded("a demand before", 120f, ChoiceDemand(false))) yield return w;
                foreach (float w in Guarded("a demand in the fight", 150f, ChoiceDemand(true))) yield return w;
                foreach (float w in Guarded("surrender before", 120f, ChoiceSurrender(false))) yield return w;
                foreach (float w in Guarded("surrender in the fight", 150f, ChoiceSurrender(true))) yield return w;
            }
            finally
            {
                PartyPresence.TestIgnoreView = false;
                BattleSettings.Override("battle_choices", before);
                BattleSettings.Override("battle_deployment", deploy);
                BattleSettings.Override("society_force_surrender", force);
                FieldPlayerBack();
            }
        }

        private IEnumerable<float> ChoiceSendTroops()
        {
            OpenWorldBattles battles = _world.GetMissionBehavior<OpenWorldBattles>();
            BattleChoices choices = BattleChoices.Instance;
            FieldDeployment d = FieldDeployment.Instance;
            if (choices == null || d == null || battles == null) { Fail("  FAIL no choices, window or battles in the mission"); yield break; }
            foreach (float w in FieldParty(40)) yield return w;
            MobileParty enemy = FieldBand(20);
            if (enemy == null) { Fail("  FAIL no bandits on the map"); yield break; }
            int fights0 = battles.PlayerFights;
            FieldStand();
            MeetHostile(enemy);
            for (int i = 0; i < 12 && d.Now != FieldDeployment.Phase.Forming; i++) yield return 0.5f;
            if (d.Now != FieldDeployment.Phase.Forming) { Fail($"  FAIL no window to choose in ({d.Refused})"); foreach (float w in FieldFinish()) yield return w; yield break; }
            // The list, by its key when the launch had the switch (the key is registered as the game starts).
            SimInput sim = SimInput.Install();
            int offers0 = choices.Offers;
            if (sim != null)
            {
                sim.KeyboardMouse = true;
                sim.Press(InputKey.Insert, 2);
                yield return 0.7f;
                sim.ReleaseAll();
                SimInput.Uninstall();
            }
            Check(choices.Offers > offers0 && InformationManager.IsAnyInquiryActive(), $"the key opens the list (offers {choices.Offers - offers0}; launch with battle_choices=1 for the key)");
            if (InformationManager.IsAnyInquiryActive()) InformationManager.HideInquiry();
            yield return 0.5f;
            choices.Choose("send");
            yield return 1f;
            MapState map = Game.Current.GameStateManager.LastOrDefault<MapState>();
            SimulationView view = SimulationView.Instance;
            Check(map != null && map.IsSimulationActive && view?.Scoreboard != null && !OpenWorldCampaignContext.InPlayerFight && battles.PlayerFights == fights0,
                  $"Send troops: native's simulation over the world (active {map?.IsSimulationActive}, its scoreboard {view?.Scoreboard != null}, no fight here {!OpenWorldCampaignContext.InPlayerFight}; answer \"{choices.LastAnswer}\")");
            if (view?.Scoreboard != null)
            {
                view.Scoreboard.ExecuteEndSimulationAction();
                for (int i = 0; i < 40 && view.Scoreboard != null && !view.Scoreboard.IsOver; i++) yield return 0.5f;
                Check(view.Scoreboard != null && view.Scoreboard.IsOver, "it comes to a result");
                yield return 1f;
                view.Scoreboard?.ExecuteQuitAction();
                yield return 1.5f;
            }
            foreach (float w in FieldFinish(false)) yield return w;
            Check(map == null || !map.IsSimulationActive, "the simulation is over");
            Check(PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null && WorldRunning() && d.Now == FieldDeployment.Phase.None, $"the world goes on (window {d.Now})");
        }

        private IEnumerable<float> ChoiceDemand(bool inFight)
        {
            OpenWorldBattles battles = _world.GetMissionBehavior<OpenWorldBattles>();
            BattleChoices choices = BattleChoices.Instance;
            FieldDeployment d = FieldDeployment.Instance;
            foreach (float w in FieldParty(60)) yield return w;
            MobileParty enemy = FieldBand(10);
            if (enemy == null) { Fail("  FAIL no bandits on the map"); yield break; }
            int prisoners0 = MobileParty.MainParty.PrisonRoster.TotalManCount, fights0 = battles.PlayerFights;
            string word = inFight ? "in the fight" : "before it";
            FieldStand();
            MeetHostile(enemy);
            for (int i = 0; i < 12 && d.Now != FieldDeployment.Phase.Forming; i++) yield return 0.5f;
            if (d.Now != FieldDeployment.Phase.Forming) { Fail($"  FAIL no window ({d.Refused})"); foreach (float w in FieldFinish()) yield return w; yield break; }
            if (inFight)
            {
                d.ChargeOrdered();
                foreach (float w in WaitFight(30f)) yield return w;
                yield return 3f;
                if (!OpenWorldCampaignContext.InPlayerFight) { Fail("  FAIL no fight"); yield break; }
            }
            choices.Choose("demand");
            yield return 1.5f;
            Check(choices.LastAnswer == "they yield", $"{word}: asked, they yield ({choices.LastAnswer}; forced by society_force_surrender: this reads what follows, not the chance)");
            var seen = new List<string>();
            foreach (float w in DriveEncounterTaking(() => PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null && Game.Current.GameStateManager.ActiveState is MissionState, seen)) yield return w;
            foreach (string s in seen) Record("  " + s);
            Check(!OpenWorldCampaignContext.InPlayerFight && (inFight || battles.PlayerFights == fights0), $"{word}: no fight goes on (fights {battles.PlayerFights - fights0})");
            Check(MobileParty.MainParty.PrisonRoster.TotalManCount > prisoners0, $"{word}: native's surrender: prisoners {prisoners0} -> {MobileParty.MainParty.PrisonRoster.TotalManCount}");
            Check(PlayerEncounter.Current == null && WorldRunning(), "the world goes on");
            FieldPlayerBack();
            yield return 1f;
        }

        private IEnumerable<float> ChoiceSurrender(bool inFight)
        {
            BattleChoices choices = BattleChoices.Instance;
            FieldDeployment d = FieldDeployment.Instance;
            foreach (float w in FieldParty(25)) yield return w;
            MobileParty enemy = FieldBand(60);
            if (enemy == null) { Fail("  FAIL no bandits on the map"); yield break; }
            string word = inFight ? "in the fight" : "before it";
            FieldStand();
            MeetHostile(enemy);
            for (int i = 0; i < 12 && d.Now != FieldDeployment.Phase.Forming; i++) yield return 0.5f;
            if (d.Now != FieldDeployment.Phase.Forming) { Fail($"  FAIL no window ({d.Refused})"); foreach (float w in FieldFinish()) yield return w; yield break; }
            if (inFight)
            {
                d.ChargeOrdered();
                foreach (float w in WaitFight(30f)) yield return w;
                yield return 3f;
                if (!OpenWorldCampaignContext.InPlayerFight) { Fail("  FAIL no fight"); yield break; }
            }
            choices.Choose("surrender");
            for (int i = 0; i < 30 && !PlayerCaptivity.IsCaptive; i++)
            {
                if (Campaign.Current.ConversationManager.IsConversationInProgress) foreach (float w in DriveConversation("surrender")) yield return w;
                yield return 0.5f;
            }
            yield return 2f;
            Check(PlayerCaptivity.IsCaptive && !OpenWorldCampaignContext.InPlayerFight, $"{word}: a prisoner of {PlayerCaptivity.CaptorParty?.Name} (\"{choices.LastAnswer}\", menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"})");
            if (PlayerCaptivity.IsCaptive) EndCaptivityAction.ApplyByEscape(Hero.MainHero);
            yield return 2f;
            foreach (float w in Settle()) yield return w;
            Check(!PlayerCaptivity.IsCaptive && WorldRunning(), "escaped again; the world goes on");
            FieldPlayerBack();
            GoHome();
            yield return 2f;
        }
    }
}
