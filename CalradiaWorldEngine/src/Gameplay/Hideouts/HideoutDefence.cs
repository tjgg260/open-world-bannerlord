using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Hideouts
{
    /// <summary>
    /// The camp's natural response in a raid (HIDEOUTS_GAMEPLAY 3.5 B and D), driven by <see cref="HideoutRaid"/>:
    /// <list type="bullet">
    /// <item><b>hideout_recall (B):</b> when the raid begins the bandit parties that belong to this camp (its own parties out
    /// on the road, within <c>hideout_recall_km</c>, not in a battle) are ordered back to it. One that comes within 150 m
    /// while the battle is on joins the defenders' side of the MapEvent (<c>party.MapEventSide = DefenderSide</c>) and its
    /// men come in as a reserve (<see cref="OpenWorldBattles.AddLateParty"/>): dawdle and the camp fills up.</item>
    /// <item><b>hideout_posts (D):</b> a moment after the battle begins the camp's archers go to the camp's raised spots
    /// (platforms and towers; else behind the passes) and the melee men to the two passes on the attackers' approach, each
    /// held there (<see cref="OpenWorldBattles.Post"/>) for a minute or until the attackers are within 15 m.</item>
    /// </list>
    /// </summary>
    internal sealed class HideoutDefence
    {
        private readonly HideoutPresence.Camp _camp;
        private readonly MapEvent _event;
        private readonly List<MobileParty> _recalled = new List<MobileParty>();
        private readonly HashSet<MobileParty> _joined = new HashSet<MobileParty>();
        private float _t, _postAt = 3f, _joinCheck;
        private bool _posted;

        public int Recalled => _recalled.Count;
        public int Joined => _joined.Count;
        public int Posted { get; private set; }
        /// <summary>Tests: the men the last raid's posts were handed to (-1 before any raid's posts in this mission).</summary>
        public static int LastPosted { get; private set; } = -1;

        public HideoutDefence(HideoutPresence.Camp camp, MapEvent ev)
        {
            _camp = camp;
            _event = ev;
            LastPosted = -1;
            if (BattleSettings.HideoutRecall) Recall();
        }

        private void Recall()
        {
            Settlement s = _camp.Spot.Settlement;
            float units = BattleSettings.HideoutRecallKm * 1000f / 50f;   // a map unit is 50 m
            Clan clan = s.Parties.Where(p => p.IsBandit).Select(p => p.ActualClan).FirstOrDefault(c => c != null);
            foreach (MobileParty p in MobileParty.All.Where(x => x.IsActive && x.IsBandit && !x.IsBanditBossParty && x.MapEvent == null && x.CurrentSettlement == null && !x.IsCurrentlyAtSea))
            {
                if (clan != null && p.ActualClan != clan) continue;
                if ((p.Position.ToVec2() - s.Position.ToVec2()).Length > units) continue;
                try
                {
                    p.SetMoveGoToSettlement(s, MobileParty.NavigationType.Default, false);
                    _recalled.Add(p);
                }
                catch (Exception e)
                {
                    Log.Info($"hideouts: recalling {p.Name}: {e.GetType().Name}: {e.Message}");
                }
            }
            if (_recalled.Count > 0) Log.Info($"hideouts: {_recalled.Count} of {s.Name}'s parties are called home ({string.Join(", ", _recalled.Select(p => p.Name))})");
        }

        public void Tick(float dt)
        {
            _t += dt;
            if (!_posted && _t >= _postAt && BattleSettings.HideoutPosts) { _posted = true; PostMen(); }
            if (_recalled.Count == 0 || (_joinCheck -= dt) > 0f) return;
            _joinCheck = 1f;
            OpenWorldBattles ob = Mission.Current?.GetMissionBehavior<OpenWorldBattles>();
            foreach (MobileParty p in _recalled.ToList())
            {
                if (!p.IsActive) { _recalled.Remove(p); continue; }
                if (_joined.Contains(p) || p.MapEvent != null) continue;
                if ((p.Position.ToVec2() - _camp.Spot.Settlement.Position.ToVec2()).Length > 3f) continue;   // 150 m
                try
                {
                    p.Party.MapEventSide = _event.DefenderSide;
                    _joined.Add(p);
                    int n = ob?.AddLateParty(_event, BattleSideEnum.Defender, p.Party) ?? 0;
                    Log.Info($"hideouts: {p.Name} reached {_camp.Spot.Id} and joined the defence ({n} men)");
                    InformationManager.DisplayMessage(new InformationMessage($"More of the camp's men come running: {p.Name}!", Colors.Red));
                }
                catch (Exception e)
                {
                    Log.Info($"hideouts: {p.Name} could not join the battle: {e.GetType().Name}: {e.Message}");
                    _recalled.Remove(p);
                }
            }
        }

        // ---------------------------------------------------------------- the posts

        private void PostMen()
        {
            OpenWorldBattles ob = Mission.Current?.GetMissionBehavior<OpenWorldBattles>();
            if (ob == null) return;
            HideoutSpot spot = _camp.Spot;
            Vec2 dir = (spot.Approach - spot.Centre).Normalized();
            if (!dir.IsNonZero()) dir = new Vec2(1f, 0f);
            float r = Math.Max(20f, spot.Radius * 0.55f);
            Vec2[] passes = { spot.Centre + Turn(dir, 0.5f) * r, spot.Centre + Turn(dir, -0.5f) * r };
            var loader = Mission.Current.GetMissionBehavior<NativeSettlementLoader>();
            List<Vec3> raised = loader?.PropPositions(spot.Id, n => n.Contains("platform") || n.Contains("watchtower") || n.Contains("tower") || n.Contains("arrow_barrel"))
                .Where(p => (p.AsVec2 - spot.Centre).Length < spot.Radius).OrderBy(p => (p.AsVec2 - spot.Centre + dir * spot.Radius).LengthSquared).ToList() ?? new List<Vec3>();
            int melee = 0, archers = 0;
            // hideout_posts_roll: the men taken into the fight (TakeMen emptied the camp's list as the battle began), and only those the fight holds:
            // OpenWorldBattles.Post takes nobody else.
            bool roll = BattleSettings.HideoutPostsRoll;
            foreach (var (agent, _, troop) in _camp.Taken.Men(roll, _camp.People))
            {
                if (agent == null || !agent.IsActive() || troop == null || IsBossMan(agent)) continue;
                if (roll && ob.FighterParty(agent) == null) continue;
                try
                {
                    if (troop.IsRanged)
                    {
                        Vec3 at = archers < raised.Count ? raised[archers] : Ground(passes[archers % 2] - dir * 6f);
                        ob.Post(agent, at, 60f, 15f);
                        archers++;
                    }
                    else if (melee < 40)
                    {
                        ob.Post(agent, Ground(passes[melee % 2] + Turn(dir, 1.57f) * ((melee / 2) % 5 - 2) * 1.6f), 60f, 15f);
                        melee++;
                    }
                }
                catch (Exception e)
                {
                    Log.Info($"hideouts: posting {agent.Name}: {e.Message}");
                }
            }
            Posted = melee + archers;
            LastPosted = Posted;
            Log.Info($"hideouts: {melee} melee men hold the passes and {archers} archers the raised spots ({raised.Count} found) at {spot.Id}" +
                     (roll ? $" (hideout_posts_roll: {_camp.Taken.Count} men taken into the fight, {_camp.People.Count} still in the camp's list)" : ""));
        }

        private static bool IsBossMan(Agent a)
        {
            PartyBase p = Mission.Current?.GetMissionBehavior<OpenWorldBattles>()?.FighterParty(a);
            return p?.MobileParty != null && HideoutPresence.IsBoss(p.MobileParty);
        }

        private static Vec2 Turn(Vec2 v, float angle)
        {
            float c = (float)Math.Cos(angle), s = (float)Math.Sin(angle);
            return new Vec2(v.x * c - v.y * s, v.x * s + v.y * c);
        }

        private static Vec3 Ground(Vec2 p) => new Vec3(p.x, p.y, Mission.Current.Scene.GetTerrainHeight(p, true));
    }
}
