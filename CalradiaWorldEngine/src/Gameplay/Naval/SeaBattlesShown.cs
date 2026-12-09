using System;
using System.Collections.Generic;
using System.Linq;
using NavalDLC.Missions.MissionLogics;
using NavalDLC.Missions.Objects;
using NavalDLC.Missions.ShipInput;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Naval;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// Other parties' sea battles near the player, fought in place (battle_settings naval_ai_battles;
    /// VANILLA_COMPLETENESS: the mirror kept only the player's MapEvent). As OpenWorldBattles shows AI land battles: the
    /// campaign decides the battle, the world shows it, and it clears when its MapEvent ends.
    /// <list type="bullet">
    /// <item>Which: a naval MapEvent that is not the player's, within <see cref="ShowRadius"/> m, both sides at sea with
    /// ships; one at a time (each ship a 20-90 ms spawn), never while the player's own sea battle runs (NavalFight).</item>
    /// <item>Ships: up to <see cref="MaxShipsPerSide"/> a side, each party's flagship first. A ship the mirror shows is
    /// taken over where it is (NavalPartyMirror.TakeOver, which waits a few seconds for this); the others come at the
    /// party's position. Attackers on OpenWorldBattles' neutral attacker team, defenders on its neutral team: enemies of
    /// each other, never of the player.</item>
    /// <item>Crews: up to <see cref="CrewPerShip"/> of each party's healthy men on deck (cosmetic origins: the campaign's
    /// result is its own), the crew's formation joined to its ship, and the ship ordered to engage the nearest shown
    /// enemy ship -- War Sails' own ship order sails it in, grapples and boards. The order is re-pinned every
    /// <see cref="RepinSeconds"/> s to the shown enemy: War Sails picks opponents by team side, and the neutral attacker
    /// team is on the side opposite the player's.</item>
    /// <item>The end: the MapEvent over (or the player gone beyond <see cref="HideRadius"/>, or the player's own sea
    /// battle starting): the crews fade, the ships stay until out of sight (at most a minute), then go.</item>
    /// </list>
    /// </summary>
    public class SeaBattlesShown : MissionLogic
    {
        public const float ShowRadius = 1400f, HideRadius = 2000f, RepinSeconds = 3f;
        public static int MaxShipsPerSide = 2, CrewPerShip = 10;

        private sealed class ShownShip
        {
            public MissionShip Ship;
            public MobileParty Party;
            public BattleSideEnum Side;
            public readonly List<Agent> Crew = new List<Agent>();
        }

        private sealed class Shown
        {
            public MapEvent Event;
            public readonly List<ShownShip> Ships = new List<ShownShip>();
            public readonly Queue<(Ship Ship, MobileParty Party, BattleSideEnum Side, MatrixFrame Frame)> ToSpawn =
                new Queue<(Ship, MobileParty, BattleSideEnum, MatrixFrame)>();
            public float EndedAt = -1f;
        }

        private Shown _shown;
        private float _t, _next, _nextPin;
        private NavalShipsLogic _ships;
        private NavalAgentsLogic _agents;

        public static int BattlesShown { get; private set; }
        public static string Last { get; private set; } = "";
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (!BattleSettings.NavalAiBattles || Campaign.Current == null || _t < _next) return;
            _next = _t + 0.5f;
            Agent me = Mission.MainAgent;
            if (me == null) return;
            _ships = _ships ?? Mission.GetMissionBehavior<NavalShipsLogic>();
            _agents = _agents ?? Mission.GetMissionBehavior<NavalAgentsLogic>();
            if (_ships == null || _agents == null) return;
            Vec2 here = me.Position.AsVec2;
            if (_shown == null)
            {
                if (NavalFight.Instance?.Active != true) Pick(here);
                return;
            }
            Update(here);
        }

        private static Vec2 PlaceOf(MapEvent ev) => LivingWorld.MapToScene(ev.Position.ToVec2());

        private static IEnumerable<MobileParty> AtSea(MapEventSide side) =>
            side.Parties.Select(p => p.Party?.MobileParty).Where(p => p != null && p.IsActive && p.IsCurrentlyAtSea && p.Ships.Count > 0);

        private void Pick(Vec2 here)
        {
            MapEvent ev = Campaign.Current.MapEventManager.MapEvents
                .Where(e => e.IsNavalMapEvent && !e.IsPlayerMapEvent && !e.IsFinalized && AtSea(e.AttackerSide).Any() && AtSea(e.DefenderSide).Any())
                .Select(e => (e, d: (PlaceOf(e) - here).Length)).Where(x => x.d < ShowRadius).OrderBy(x => x.d).Select(x => x.e).FirstOrDefault();
            if (ev == null) return;
            OpenWorldBattles battles = Mission.GetMissionBehavior<OpenWorldBattles>();
            if (battles?.NeutralAttackerTeam == null || battles.NeutralTeam == null) return;
            Scene scene = Mission.Scene;
            Vec2 centre = PlaceOf(ev);
            var shown = new Shown { Event = ev };
            Vec2 axis = new Vec2(1f, 0f);
            Vec2 a0 = AtSea(ev.AttackerSide).Select(p => LivingWorld.MapToScene(p.Position.ToVec2())).FirstOrDefault();
            Vec2 d0 = AtSea(ev.DefenderSide).Select(p => LivingWorld.MapToScene(p.Position.ToVec2())).FirstOrDefault();
            if ((d0 - a0).LengthSquared > 1f) axis = (d0 - a0).Normalized();
            NavalPartyMirror mirror = NavalPartyMirror.Instance;
            foreach (BattleSideEnum side in new[] { BattleSideEnum.Attacker, BattleSideEnum.Defender })
            {
                int n = 0;
                foreach (MobileParty party in AtSea(side == BattleSideEnum.Attacker ? ev.AttackerSide : ev.DefenderSide))
                {
                    if (n >= MaxShipsPerSide) break;
                    Ship flag = party.Party.FlagShip ?? party.Ships.FirstOrDefault();
                    if (flag == null) continue;
                    // The mirror's ship where it stands; else at the party, the two sides a little apart and facing.
                    MatrixFrame? taken = mirror?.TakeOver(party);
                    MatrixFrame f;
                    if (taken.HasValue) f = taken.Value;
                    else
                    {
                        Vec2 face = side == BattleSideEnum.Attacker ? axis : -axis;
                        Vec2 p = centre - face * 70f + face.LeftVec() * (45f * (n - (MaxShipsPerSide - 1) / 2f));
                        if (WorldWater.DepthAt(scene, p) < 4f) continue;
                        f = MatrixFrame.Identity;
                        f.origin = new Vec3(p.x, p.y, WorldWater.SurfaceAt(scene, p));
                        f.rotation.f = new Vec3(face.x, face.y, 0f);
                        f.rotation.OrthonormalizeAccordingToForwardAndKeepUpAsZAxis();
                    }
                    shown.ToSpawn.Enqueue((flag, party, side, f));
                    NavalFlags.Claimed[party] = "sea battle shown";
                    n++;
                }
            }
            if (shown.ToSpawn.Count == 0) return;
            _shown = shown;
            BattlesShown++;
            Last = $"{ev.AttackerSide.LeaderParty?.Name} against {ev.DefenderSide.LeaderParty?.Name}";
            Log.Info($"sea battles: {Last} shown at ({centre.x:F0},{centre.y:F0}), {shown.ToSpawn.Count} ships");
        }

        private void Update(Vec2 here)
        {
            Shown s = _shown;
            bool over = s.Event.IsFinalized || !Campaign.Current.MapEventManager.MapEvents.Contains(s.Event) || NavalFight.Instance?.Active == true ||
                        (PlaceOf(s.Event) - here).Length > HideRadius;
            if (!over && s.ToSpawn.Count > 0)
            {
                SpawnOne(s);   // one a tick: each is a spawn frame
                return;
            }
            if (!over)
            {
                if (_t >= _nextPin)
                {
                    _nextPin = _t + RepinSeconds;
                    Pin(s);
                }
                return;
            }
            if (s.EndedAt < 0f)
            {
                s.EndedAt = _t;
                foreach (ShownShip sh in s.Ships)
                {
                    foreach (Agent a in sh.Crew) if (a.IsActive()) a.FadeOut(false, true);
                    sh.Crew.Clear();
                }
                Log.Info($"sea battles: {Last} over ({(s.Event.IsFinalized ? "decided" : "out of reach")}); the ships go once out of sight");
            }
            Party.PartyPresence pp = Party.PartyPresence.Instance;
            foreach (ShownShip sh in s.Ships.ToList())
            {
                bool hidden = pp == null || pp.Hidden(sh.Ship.GlobalFrame.origin) || _t - s.EndedAt > 60f;
                if (!hidden) continue;
                try { _ships.RemoveShip(sh.Ship); } catch (Exception e) { Log.Info("sea battles: remove failed: " + e.Message); }
                s.Ships.Remove(sh);
                NavalFlags.Claimed.Remove(sh.Party);
            }
            if (s.Ships.Count == 0)
            {
                foreach (var q in s.ToSpawn) NavalFlags.Claimed.Remove(q.Party);
                _shown = null;
            }
        }

        private void SpawnOne(Shown s)
        {
            var (ship, party, side, frame) = s.ToSpawn.Dequeue();
            OpenWorldBattles battles = Mission.GetMissionBehavior<OpenWorldBattles>();
            Team team = side == BattleSideEnum.Attacker ? battles?.NeutralAttackerTeam : battles?.NeutralTeam;
            if (team == null) { NavalFlags.Claimed.Remove(party); return; }
            try
            {
                MissionShip m = NavalWorldLogic.Spawn(_ships, ship, frame, team, false, out long ms);
                m.SetCustomSailSetting(true, SailInput.Full);
                var sh = new ShownShip { Ship = m, Party = party, Side = side };
                s.Ships.Add(sh);
                Man(sh, team);
                Log.Info($"sea battles: {party.Name}'s {ship.Name} ({side}) in {ms} ms, {sh.Crew.Count} on deck");
            }
            catch (Exception e)
            {
                NavalFlags.Claimed.Remove(party);
                Log.Info($"sea battles: {party.Name}'s ship not shown: {e.GetType().Name}: {e.Message}");
            }
        }

        private void Man(ShownShip sh, Team team)
        {
            Formation formation = sh.Ship.Formation;
            if (formation == null) return;
            var troops = sh.Party.MemberRoster.GetTroopRoster()
                .Where(e => e.Character != null && !e.Character.IsHero && e.Number - e.WoundedNumber > 0)
                .SelectMany(e => Enumerable.Repeat(e.Character, Math.Max(0, e.Number - e.WoundedNumber)))
                .Take(Math.Min(CrewPerShip, sh.Ship.ShipOrigin.MainDeckCrewCapacity)).ToList();
            foreach (CharacterObject troop in troops)
            {
                if (!sh.Ship.GetNextCrewSpawnGlobalFrame(out MatrixFrame at)) at = sh.Ship.GetNextOuterInnerSpawnGlobalFrame();
                Vec2 dir = at.rotation.f.AsVec2.Normalized();
                Vec3 pos = at.origin;
                try
                {
                    var data = new AgentBuildData(troop).Team(team).TroopOrigin(new SimpleAgentOrigin(troop, -1, sh.Party.Party.Banner, default))
                        .InitialPosition(in pos).InitialDirection(in dir).Controller(AgentControllerType.AI).NoHorses(true);
                    global::CalradiaWorldEngine.Gameplay.Party.Livery.Dress(data, sh.Party.Party);   // troop_livery (R-102)
                    Agent a = Mission.SpawnAgent(data);
                    if (a.HumanAIComponent == null) a.AddComponent(new HumanAIComponent(a));
                    a.Formation = formation;
                    _agents.AddAgentToShip(a, sh.Ship);
                    sh.Crew.Add(a);
                }
                catch (Exception e)
                {
                    Log.Info($"sea battles: {troop.Name} not on deck: {e.GetType().Name}: {e.Message}");
                    break;
                }
            }
            if (sh.Crew.Count == 0) return;
            sh.Ship.ShipOrder.FormationJoinShip(formation);
            sh.Ship.SetShipOrderActive(true);
        }

        /// <summary>Each ship at the nearest shown enemy ship (and never at another: War Sails picks opponents by side).</summary>
        private void Pin(Shown s)
        {
            foreach (ShownShip sh in s.Ships)
            {
                if (sh.Ship.IsSinking || sh.Crew.Count == 0) continue;
                MissionShip target = s.Ships.Where(o => o.Side != sh.Side && !o.Ship.IsSinking)
                    .OrderBy(o => (o.Ship.GlobalFrame.origin - sh.Ship.GlobalFrame.origin).LengthSquared).Select(o => o.Ship).FirstOrDefault();
                try
                {
                    if (target == null) { sh.Ship.ShipOrder.SetShipStopOrder(); continue; }
                    MissionShip boarding = sh.Ship.ShipOrder.GetBoardingTargetShip();
                    if (boarding != null && boarding != target && !s.Ships.Any(o => o.Ship == boarding)) sh.Ship.ShipOrder.SetBoardingTargetShip(target);
                    sh.Ship.ShipOrder.SetShipEngageOrder(target);
                }
                catch (Exception e) { Log.Info($"sea battles: an engage order failed: {e.GetType().Name}: {e.Message}"); }
            }
        }

        protected override void OnEndMission()
        {
            if (_shown == null) return;
            foreach (ShownShip sh in _shown.Ships) NavalFlags.Claimed.Remove(sh.Party);
            foreach (var q in _shown.ToSpawn) NavalFlags.Claimed.Remove(q.Party);
            _shown = null;
        }
    }
}
