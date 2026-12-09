using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Conversation;
using CalradiaWorldEngine.Gameplay.Party;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:singleorders: orders for one man (Gameplay/Party/SingleOrders), unattended.
        /// Out of a battle, with the player's escort: the man nearest a ray is picked; the order key's cycle (tap, tap,
        /// hold) gives the order shown; Hold takes him to a spot and keeps him there; Follow keeps him behind the player
        /// as the player walks off; Scout sends him ahead, he reports and comes back on his own; Rejoin hands him back to
        /// his formation (no override left). In a fight with bandits: Attack sends him at one bandit (target set, the
        /// gap closes, or the bandit falls), and he is released when his man is down.
        /// </summary>
        private IEnumerable<float> SingleOrdersTest()
        {
            SingleOrders so = SingleOrders.Instance;
            if (so == null || !SingleOrders.Enabled) { Fail("SingleOrders is not in the mission or is switched off"); yield break; }
            Agent me = _world.MainAgent;
            if (MobileParty.MainParty.MemberRoster.TotalHealthyCount < 12) FillParty(MobileParty.MainParty, 12, 0f);
            GoHome();
            List<Agent> men = new List<Agent>();
            for (int i = 0; i < 30 && men.Count == 0; i++)
            {
                yield return 1f;
                men = (PartyPresence.Instance?.PlayerMen ?? Enumerable.Empty<Agent>()).Where(a => a.IsActive() && a.IsHuman && a.IsAIControlled).ToList();
            }
            if (men.Count == 0) { Fail("no men walk with the player"); yield break; }
            me = _world.MainAgent;
            // The escort with the player: a feature before this one may have moved the player far (GoHome teleports him;
            // his men stayed where they were: on the integration build the nearest was 3 km off and every order "failed").
            // They catch up by themselves only out of sight and after a while; here they are brought to him.
            for (int i = 0; i < 20 && men.Min(a => (a.Position - me.Position).Length) > 40f; i++) yield return 1f;
            int brought = 0;
            foreach (Agent a in men.Where(a => a.IsActive() && (a.Position - me.Position).Length > 40f).ToList())
            {
                double ang = brought * 2.399;   // a spiral round the player
                float r = 4f + brought * 0.6f;
                Vec3 there = Ground(me.Position.AsVec2 + new Vec2((float)System.Math.Cos(ang), (float)System.Math.Sin(ang)) * r);
                if (!there.IsValid) continue;
                a.TeleportToPosition(there);
                brought++;
            }
            if (brought > 0)
            {
                Record($"  {brought} men brought to the player (they were left behind by an earlier step)");
                yield return 3f;
            }
            Agent man = men.OrderBy(a => (a.Position - me.Position).LengthSquared).First();
            Record($"  {men.Count} men with the player; ordering {man.Name} ({(man.Position - me.Position).Length:F0} m away)");

            // 1. Picking: the man nearest a ray from behind the player towards him (other men may stand near the line).
            Vec3 eye = me.Position + new Vec3(0f, 0f, 1.7f);
            Vec3 dir = (man.Position + new Vec3(0f, 0f, 1.1f) - eye).NormalizedCopy();
            Agent picked = so.PickOnRay(eye, dir, friendly: true);
            Check(picked == man, $"the man on the aim ray is picked ({picked?.Name})");
            Check(so.PickOnRay(eye, -dir, friendly: true) != man, "a ray the other way does not pick him");

            // 2. The key: tap (pick, first order shown), tap (next), hold (give).
            so.TestPick = man;
            so.TickInput(0.02f, true);
            so.TickInput(0.02f, false);
            Check(so.Picked == man, $"a tap picks him, showing \"{so.Shown}\"");
            SingleOrder first = so.Shown;
            so.TickInput(0.02f, true);
            so.TickInput(0.02f, false);
            SingleOrder second = so.Shown;
            Check(second != first && second == SingleOrders.Menu[(System.Array.IndexOf(SingleOrders.Menu, first) + 1) % SingleOrders.Menu.Length],
                  $"a second tap shows the next order ({first} -> {second})");
            // Cycle on to Follow (Attack would need an enemy under the aim), then hold to give it.
            for (int i = 0; i < SingleOrders.Menu.Length && so.Shown != SingleOrder.Follow; i++) { so.TickInput(0.02f, true); so.TickInput(0.02f, false); }
            so.TickInput(0.02f, true);
            for (int i = 0; i < 30; i++) so.TickInput(0.02f, true);
            so.TickInput(0.02f, false);
            so.TestPick = null;
            Check(so.Picked == null && so.OrderOf(man) == SingleOrder.Follow, $"holding the key gives the order shown ({so.OrderOf(man)})");
            so.Release(man);
            Check(!SingleOrders.IsOrdered(man), "Release clears the order");

            // 3. Hold: a spot 12 m to the player's side.
            Vec2 side = me.LookDirection.AsVec2.LengthSquared > 0.01f ? me.LookDirection.AsVec2.Normalized().RightVec() : new Vec2(1f, 0f);
            Vec2 spot = me.Position.AsVec2 + side * 12f;
            Check(so.Hold(man, spot, side), "Hold given");
            // (He is sent to the navmesh nearest the spot, up to 4 m off: measured against where he was sent.)
            Vec2 sentTo = so.PointOf(man).IsValid ? so.PointOf(man) : spot;
            Record($"  the spot on the navmesh: {(sentTo - spot).Length:F1} m from the one asked");
            spot = sentTo;
            float d = 99f;
            for (int i = 0; i < 40; i++)
            {
                yield return 0.5f;
                d = (man.Position.AsVec2 - spot).Length;
                if (d < 2.5f) break;
            }
            Check(d < 3f, $"Hold: he went to the spot ({d:F1} m from it)");
            yield return 4f;
            d = (man.Position.AsVec2 - spot).Length;
            Check(d < 3f && so.OrderOf(man) == SingleOrder.Hold, $"Hold: he stays there ({d:F1} m after 4 s)");

            // 4. Follow: the player walks 25 m off; the man keeps behind him.
            Check(so.Follow(man), "Follow given");
            Vec2 away = me.Position.AsVec2 - side * 25f;
            me.Controller = AgentControllerType.AI;
            Scene scene = _world.Scene;
            var mfrom = new WorldPosition(scene, me.Position);
            Vec3 reach = scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref mfrom, away);
            var mwp = new WorldPosition(scene, reach);
            me.SetScriptedPosition(ref mwp, false);
            float gap = 99f;
            for (int i = 0; i < 40; i++)
            {
                yield return 0.5f;
                if ((me.Position.AsVec2 - reach.AsVec2).Length < 2f) break;
            }
            for (int i = 0; i < 16 && (man.Position.AsVec2 - me.Position.AsVec2).Length >= 8f; i++) yield return 0.5f;   // up to 8 s to close up
            gap = (man.Position.AsVec2 - me.Position.AsVec2).Length;
            me.DisableScriptedMovement();
            me.Controller = AgentControllerType.Player;
            Check(gap < 8f, $"Follow: he kept up with the player ({gap:F1} m behind after the player walked {(me.Position.AsVec2 - mfrom.AsVec2).Length:F0} m)");

            // 5. Scout ahead: he runs out, reports, and comes back on his own.
            int reports0 = so.ScoutReports;
            Vec2 start = man.Position.AsVec2;
            Vec2 ahead = me.LookDirection.AsVec2.LengthSquared > 0.01f ? me.LookDirection.AsVec2.Normalized() : new Vec2(0f, 1f);
            Check(so.Scout(man, ahead), "Scout given");
            float farthest = 0f;
            for (int i = 0; i < 240 && SingleOrders.IsOrdered(man); i++)
            {
                yield return 0.5f;
                if (!man.IsActive()) break;
                farthest = System.Math.Max(farthest, (man.Position.AsVec2 - start).Length);
            }
            Check(so.ScoutReports > reports0, $"Scout: he reported \"{so.Messages.LastOrDefault(m => m.Contains("ahead") || m.Contains("no one"))}\"");
            Check(farthest > 40f, $"Scout: he went out ({farthest:F0} m at most)");
            Check(!SingleOrders.IsOrdered(man) && man.IsActive() && (man.Position.AsVec2 - me.Position.AsVec2).Length < 25f,   // (back in his formation, which marches behind the player)
                 
                  $"Scout: he came back and rejoined ({(man.Position.AsVec2 - me.Position.AsVec2).Length:F0} m from the player)");

            // 6. Rejoin from Hold: no order, no target, back in his formation.
            Formation before = man.Formation;
            bool held = so.Hold(man, man.Position.AsVec2, side);
            Check(held && man.Formation == null, $"Hold takes him out of his formation while ordered (formation {(man.Formation == null ? "none" : man.Formation.FormationIndex.ToString())})");
            bool rejoined = so.Give(man, SingleOrder.Rejoin);
            Check(rejoined && !SingleOrders.IsOrdered(man) && man.GetTargetAgent() == null,
                  $"Rejoin: no order and no target left (rejoined {rejoined}, ordered {SingleOrders.IsOrdered(man)}, target {man.GetTargetAgent()?.Name?.ToString() ?? "none"})");
            Check(before == null || man.Formation == before, $"Rejoin: back in his formation ({man.Formation?.FormationIndex.ToString() ?? "none"}, was {before?.FormationIndex.ToString() ?? "none"})");

            // 7. Attack, in a fight with bandits.
            MobileParty bandits = BringBandits(6);
            if (bandits == null) { Fail("no bandits for the attack order"); yield break; }
            me.Controller = AgentControllerType.AI;
            me.SetMortalityState(Agent.MortalityState.Invulnerable);
            OpenWorldConversations.ForceSkipHostileMeetings = true;
            try { EncounterManager.StartPartyEncounter(PartyBase.MainParty, bandits.Party); }
            finally { OpenWorldConversations.ForceSkipHostileMeetings = false; }
            for (int i = 0; i < 20 && !OpenWorldCampaignContext.InPlayerFight; i++) yield return 0.5f;
            Check(OpenWorldCampaignContext.InPlayerFight, $"in-place battle with {bandits.Name} started");
            if (OpenWorldCampaignContext.InPlayerFight)
            {
                yield return 2f;
                Agent soldier = _world.Agents.Where(a => a.IsActive() && a.IsHuman && a.IsAIControlled && a.Team == _world.PlayerTeam && a != _world.MainAgent)
                                             .OrderBy(a => (a.Position - _world.MainAgent.Position).LengthSquared).FirstOrDefault();
                Agent enemy = soldier == null ? null : _world.Agents.Where(a => a.IsActive() && a.IsHuman && a.IsEnemyOf(soldier))
                                                                   .OrderByDescending(a => (a.Position - soldier.Position).LengthSquared).FirstOrDefault();
                if (soldier == null || enemy == null) Fail($"no soldier ({soldier != null}) or enemy ({enemy != null}) for the attack order");
                else
                {
                    float d0 = (soldier.Position - enemy.Position).Length;
                    Check(!so.Attack(soldier, _world.MainAgent), "Attack refuses a friend (the player)");
                    bool given = so.Attack(soldier, enemy);
                    yield return 0.5f;
                    Check(given && (soldier.GetTargetAgent() == enemy || !enemy.IsActive()),
                          $"Attack: {soldier.Name} goes for {enemy.Name} ({d0:F0} m off), target {(soldier.GetTargetAgent() == enemy ? "set" : soldier.GetTargetAgent()?.Name?.ToString() ?? "none")}, formation {(soldier.Formation == null ? "left" : "kept")}");
                    float best = d0;
                    bool down = false, fled = false;
                    for (int i = 0; i < 120; i++)   // 60 s: 66 m to run, and a looter who moves
                    {
                        yield return 0.5f;
                        if (!enemy.IsActive()) { down = true; break; }
                        if (!soldier.IsActive()) break;
                        best = System.Math.Min(best, (soldier.Position - enemy.Position).Length);
                        if (enemy.IsRunningAway) fled = true;   // (outnumbered, the looters break and run: he chases a man in flight)
                    }
                    Check(down || best < System.Math.Min(4f, d0 * 0.5f) || fled && soldier.GetTargetAgent() == enemy, $"Attack: {(down ? "his man is down" : $"he closed to {best:F1} m{(fled ? ", his man running away, still his target " + (soldier.GetTargetAgent() == enemy) : "")}")}");
                    yield return 1f;
                    if (down) Check(!SingleOrders.IsOrdered(soldier), "Attack: released when his man fell");
                }
            }
            for (int i = 0; i < 360 && OpenWorldCampaignContext.InPlayerFight; i++) yield return 0.5f;
            Record($"  battle over: {_world.GetMissionBehavior<OpenWorldBattles>()?.LastOutcome}");
            // Its aftermath (loot, prisoners) played through: left up, the loot screen pauses the world for every later step.
            var aftermath = new List<string>();
            foreach (float w in DriveEncounter(() => PlayerEncounter.Current == null && Game.Current.GameStateManager.ActiveState is MissionState, aftermath)) yield return w;
            if (aftermath.Count > 0) Record($"  aftermath: {string.Join("; ", aftermath)}");
            if (_world.MainAgent != null && _world.MainAgent.IsActive())
            {
                _world.MainAgent.Controller = AgentControllerType.Player;
                _world.MainAgent.SetMortalityState(Agent.MortalityState.Mortal);
            }
            foreach (Agent a in so.Ordered.ToList()) so.Release(a);
        }
    }
}
