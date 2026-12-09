using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Pacing;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Camp
{
    /// <summary>
    /// Making camp (WISHLIST_WORLD section 6; battle_settings camp_pitch, off by default until play:camp passes). The
    /// rest itself stays CampRest's native wait menu (the rest key, a day in 20 s, broken by a hostile within 400 m or at
    /// dawn); this lays the camp around the player while it runs and strikes it after:
    /// <list type="bullet">
    /// <item>tents of the party leader's culture, one per 8 men (at most 30; Nords and anyone without: a bivouac), on a
    /// ring 10-24 m out, only where the ground is under 12 degrees;</item>
    /// <item>a fire per 25 men near the middle with a cooking pot at the first, bedrolls round the fires;</item>
    /// <item>the men walk to their places by the fires and tents; sentries (one per 20, at least 2) stand on the
    /// perimeter, facing out;</item>
    /// <item>props go in and out at most <see cref="PerFrame"/> a frame; when the camp breaks (dawn, a threat, Break camp)
    /// the men are released (a threat: OpenWorldBattles takes them as they stand) and the camp is packed away.</item>
    /// </list>
    /// Decision D10, as the doc leaves it open: pitching is instant behind the wait (the rest starts at once, the props
    /// come in over the first frames), tents anywhere the slope allows (grass may show through a tent floor), and
    /// sentries fight only as part of the party (no extra rule).
    /// </summary>
    public class PlayerCamp : MissionLogic
    {
        public static bool Enabled => BattleSettings.CampPitch;
        public static PlayerCamp Instance => Mission.Current?.GetMissionBehavior<PlayerCamp>();

        public const int PerFrame = 25, MaxTents = 30;
        public const float MaxSlopeDegrees = 12f;

        private readonly Queue<(string Prefab, MatrixFrame Frame)> _toPlace = new Queue<(string, MatrixFrame)>();
        private readonly List<GameEntity> _placed = new List<GameEntity>();
        private readonly List<Agent> _men = new List<Agent>();
        private readonly Dictionary<Agent, (Vec2 At, bool Sentry)> _goal = new Dictionary<Agent, (Vec2, bool)>();
        private readonly HashSet<Agent> _posed = new HashSet<Agent>();
        private float _lifeTimer;
        private bool _pitched;
        private Vec2 _centre;

        public bool Pitched => _pitched;
        /// <summary>Where the camp was made (the fires are laid round it); R-137 puts its chopping block beside it.</summary>
        public Vec2 Centre => _centre;
        public int Props => _placed.Count;
        public int PropsQueued => _toPlace.Count;
        public int Tents { get; private set; }
        public int Fires { get; private set; }
        public int Sentries { get; private set; }
        public int MenPlaced => _men.Count(a => a.IsActive());
        public int Camps { get; private set; }
        public int Struck { get; private set; }
        public string LastLayout { get; private set; } = "";

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            if (Campaign.Current == null || OpenWorldCampaignContext.Current == null) return;
            // camp_life_fire (R-151): the evening at camp holds the camp up without the wait menu.
            bool resting = Enabled && (Campaign.Current.CurrentMenuContext?.GameMenu?.StringId == CampRest.CampMenu || CampEvening.Holds) && MobileParty.MainParty.CurrentSettlement == null;
            if (resting && !_pitched) Pitch();
            else if (!resting && _pitched) Strike();
            for (int i = 0; i < PerFrame && _toPlace.Count > 0; i++)
            {
                var (prefab, frame) = _toPlace.Dequeue();
                try
                {
                    GameEntity e = GameEntity.Instantiate(Mission.Scene, prefab, frame, true);
                    if (e != null) { _placed.Add(e); World.ProbeTiles.Place(e, prefab); }
                }
                catch (Exception ex)
                {
                    Log.Info($"camp: {prefab} not placed: {ex.Message}");
                }
            }
            if ((BattleSettings.CampLife || BattleSettings.NightTorchesAi) && _pitched && (_lifeTimer -= dt) <= 0f)
            {
                _lifeTimer = 1f;
                try { Live(); }
                catch (Exception ex) { Log.Info($"camp: life failed: {ex.GetType().Name}: {ex.Message}"); _lifeTimer = 30f; }
            }
            if (!_pitched && _toPlace.Count == 0 && _placed.Count > 0)
            {
                // Packing: a few a frame.
                for (int i = 0; i < PerFrame * 2 && _placed.Count > 0; i++)
                {
                    GameEntity e = _placed[_placed.Count - 1];
                    _placed.RemoveAt(_placed.Count - 1);
                    World.ProbeTiles.Unplace(e);
                    try { e.Remove(0); } catch (Exception) { }
                }
            }
        }

        /// <summary>camp_life: the men who have reached their places sit on the ground by the fires (the warrior set's own floor sits;
        /// its eating and sleeping clips belong to the hideout set); sentries stand their watch with a torch after dark.</summary>
        public bool IsSentry(Agent a) => _pitched && a != null && _goal.TryGetValue(a, out var g) && g.Sentry;

        public override void OnAgentRemoved(Agent affected, Agent affector, AgentState state, KillingBlow blow)
        {
            if (affected == null) return;
            _men.Remove(affected);
            _goal.Remove(affected);
            _posed.Remove(affected);
            _lent.Remove(affected);
        }

        // ---- camp_life_fire (R-151): the evening borrows men from their places for tonight's event and gives them back.
        private readonly HashSet<Agent> _lent = new HashSet<Agent>();

        /// <summary>The first fire (tonight's event plays at it).</summary>
        public Vec2 FirstFire { get; private set; }

        /// <summary>The men sitting at their places (not sentries, not lent), into a list the caller keeps.</summary>
        public List<Agent> SittingMen(List<Agent> into)
        {
            into.Clear();
            foreach (var kv in _goal)
            {
                if (!kv.Value.Sentry && _posed.Contains(kv.Key) && !_lent.Contains(kv.Key) && kv.Key.IsActive()) into.Add(kv.Key);
            }
            return into;
        }

        /// <summary>The sentries on watch (not lent), into a list the caller keeps.</summary>
        public List<Agent> Watch(List<Agent> into)
        {
            into.Clear();
            foreach (var kv in _goal)
            {
                if (kv.Value.Sentry && !_lent.Contains(kv.Key) && kv.Key.IsActive()) into.Add(kv.Key);
            }
            return into;
        }

        /// <summary>Takes a man from his place: up on his feet, the evening moves him.</summary>
        public bool Lend(Agent a)
        {
            if (!_pitched || a == null || !a.IsActive() || !_goal.ContainsKey(a) || !_lent.Add(a)) return false;
            if (_posed.Remove(a)) a.SetActionChannel(0, ActionIndexCache.act_none, true);
            return true;
        }

        /// <summary>Back to his place: he walks there and sits (or stands his watch) again.</summary>
        public void GiveBack(Agent a)
        {
            if (a == null || !_lent.Remove(a) || !a.IsActive() || !_pitched || !_goal.TryGetValue(a, out var g)) return;
            a.SetActionChannel(0, ActionIndexCache.act_none, true);
            float face = g.Sentry ? MathF.Atan2(g.At.y - _centre.y, g.At.x - _centre.x) : MathF.Atan2(FirstFire.y - g.At.y, FirstFire.x - g.At.x);
            Send(a, g.At, face);
        }

        /// <summary>A man the camp no longer holds (a deserter let go walks out on his own).</summary>
        public void Dismiss(Agent a)
        {
            _lent.Remove(a);
            _goal.Remove(a);
            _posed.Remove(a);
            _men.Remove(a);
        }

        /// <summary>Sends a lent man somewhere (walking).</summary>
        public void Walk(Agent a, Vec2 at, float facing) { if (_lent.Contains(a)) Send(a, at, facing); }

        private void Live()
        {
            bool dark = Weather.Darkness.IsDark;
            foreach (var kv in _goal.ToList())
            {
                Agent a = kv.Key;
                if (a == null || !a.IsActive()) { _goal.Remove(a); _posed.Remove(a); continue; }
                if (kv.Value.Sentry)
                {
                    // night_torches_ai: the watch carries a torch after dark.
                    if (BattleSettings.NightTorchesAi && BattleSettings.Torches && Night.Torches.Instance != null)
                    {
                        if (dark) Night.Torches.Instance.Light(a); else Night.Torches.Instance.Douse(a);
                    }
                    continue;
                }
                if (!BattleSettings.CampLife || _posed.Contains(a) || _lent.Contains(a) || (a.Position.AsVec2 - kv.Value.At).Length > 1.8f) continue;
                string name = "act_sit_idle_on_floor_" + (1 + a.Index % 3);
                var act = ActionIndexCache.Create(name);
                if (!MBActionSet.CheckActionAnimationClipExists(a.ActionSet, in act)) { _posed.Add(a); continue; }
                a.SetActionChannel(0, in act, true);
                _posed.Add(a);
            }
        }

        protected override void OnEndMission()
        {
            foreach (GameEntity e in _placed) { World.ProbeTiles.Unplace(e); try { e.Remove(0); } catch (Exception) { } }
            _placed.Clear();
            _toPlace.Clear();
            base.OnEndMission();
        }

        /// <summary>Lays the camp around the player (the rest has just begun).</summary>
        public void Pitch()
        {
            Agent me = Mission.MainAgent;
            if (me == null) return;
            _pitched = true;
            Camps++;
            _centre = me.Position.AsVec2;
            _toPlace.Clear();
            Party.PartyPresence pp = Party.PartyPresence.Instance;
            var men = pp?.PlayerMen.Where(a => !Party.Scouts.IsScout(a)).ToList() ?? new List<Agent>();
            int n = Math.Max(men.Count, MobileParty.MainParty.MemberRoster.TotalHealthyCount - 1);
            string[] tents = TentsOf(MobileParty.MainParty.LeaderHero?.Culture?.StringId ?? Hero.MainHero.Culture?.StringId);
            int tentCount = tents.Length == 0 ? 0 : Math.Min(MaxTents, (n + 7) / 8);
            int fireCount = Math.Max(1, (n + 24) / 25);
            var rng = new Random((int)(_centre.x * 7 + _centre.y * 13));
            var fires = new List<Vec2>();
            for (int i = 0; i < fireCount; i++)
            {
                float a = i * 2.39996f, r = fireCount == 1 ? 3f : 4f + 2.5f * MathF.Sqrt(i);
                fires.Add(_centre + new Vec2(MathF.Cos(a), MathF.Sin(a)) * r);
            }
            Tents = 0;
            Fires = 0;
            FirstFire = fires[0];
            _lent.Clear();
            for (int i = 0; i < fires.Count; i++)
            {
                // (Not "burning_campfire_big": its light is a LightCycle child that hides itself when the camp is made by day.)
                if (Queue("burning_campfire", fires[i], 0f)) Fires++;
                if (i == 0) Queue("cooking_pot", fires[i] + new Vec2(1.2f, 0.4f), 0f);
            }
            for (int i = 0; i < tentCount; i++)
            {
                float a = i * MathF.TwoPI / Math.Max(1, tentCount) + (float)rng.NextDouble() * 0.15f;
                float r = 10f + 4f * (i % 3) + (tentCount > 12 ? 4f : 0f);
                Vec2 at = _centre + new Vec2(MathF.Cos(a), MathF.Sin(a)) * r;
                if (Slope(at) > MaxSlopeDegrees) continue;
                if (Queue(tents[rng.Next(tents.Length)], at, a + MathF.PI)) Tents++;   // door to the middle
            }
            int bedrolls = Math.Min(40, Math.Max(0, n - tentCount * 4));
            for (int i = 0; i < bedrolls; i++)
            {
                Vec2 f = fires[i % fires.Count];
                float a = (i / fires.Count) * 0.9f + (float)rng.NextDouble() * 0.3f;
                Queue("bed_ground_" + (char)('b' + i % 4), f + new Vec2(MathF.Cos(a), MathF.Sin(a)) * (2.6f + 0.8f * ((i / fires.Count) / 7)), a);
            }
            // The men to their places; sentries out on the perimeter.
            _men.Clear();
            int sentries = men.Count == 0 ? 0 : Math.Max(2, men.Count / 20);
            Sentries = 0;
            for (int i = 0; i < men.Count; i++)
            {
                Agent a = men[i];
                Vec2 at;
                float face;
                if (i < sentries)
                {
                    float ang = i * MathF.TwoPI / sentries;
                    Vec2 d = new Vec2(MathF.Cos(ang), MathF.Sin(ang));
                    at = _centre + d * 30f;
                    face = MathF.Atan2(d.y, d.x);
                    Sentries++;
                }
                else
                {
                    Vec2 f = fires[i % fires.Count];
                    float ang = i * 1.3f;
                    at = f + new Vec2(MathF.Cos(ang), MathF.Sin(ang)) * 2.2f;
                    face = MathF.Atan2(f.y - at.y, f.x - at.x);
                }
                if (Send(a, at, face)) { _men.Add(a); _goal[a] = (at, i < sentries); }
            }
            LastLayout = $"{Tents} tents ({string.Join("/", tents)}), {Fires} fires, {bedrolls} bedrolls, {Sentries} sentries, {_men.Count} of {men.Count} men placed";
            Log.Info($"camp: pitched at ({_centre.x:F0},{_centre.y:F0}) -- {LastLayout}; {_toPlace.Count} props over the next frames");
        }

        /// <summary>The rest is over: the men are free, the camp is packed over the next frames.</summary>
        public void Strike()
        {
            _pitched = false;
            Struck++;
            _toPlace.Clear();
            foreach (Agent a in _men)
            {
                if (!a.IsActive()) continue;
                if (_posed.Contains(a)) a.SetActionChannel(0, ActionIndexCache.act_none, true);   // up from the fire
                if (_goal.TryGetValue(a, out var g) && g.Sentry) Night.Torches.Instance?.Douse(a);
                a.DisableScriptedMovement();
                a.SetMaximumSpeedLimit(-1f, false);
            }
            _men.Clear();
            _goal.Clear();
            _posed.Clear();
            _lent.Clear();
            Log.Info($"camp: struck -- {_placed.Count} props to pack ({CampRest.LastEnd ?? "rest over"})");
        }

        private bool Queue(string prefab, Vec2 at, float yaw)
        {
            // Beside a settlement the baked navmesh has holes under buildings, walls and water: a prop whose spot cannot be walked
            // to is not placed (tents in houses, bedrolls on a fence). In open country every spot stands.
            if (Society.LawLogic.SettlementHere(at) != null && Mission.MainAgent != null)
            {
                WorldPosition here = Mission.MainAgent.GetWorldPosition();
                Vec3 reach = Mission.Scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref here, at);
                if ((reach.AsVec2 - at).LengthSquared > 1f) return false;
            }
            float z = Mission.Scene.GetTerrainHeight(at, true);
            MatrixFrame f = MatrixFrame.Identity;
            f.rotation.RotateAboutUp(yaw);
            f.origin = new Vec3(at.x, at.y, z);
            _toPlace.Enqueue((prefab, f));
            return true;
        }

        private bool Send(Agent a, Vec2 at, float facing)
        {
            if (a == null || !a.IsActive()) return false;
            var from = new WorldPosition(Mission.Scene, a.Position);
            Vec3 reach = Mission.Scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref from, at);
            var wp = new WorldPosition(Mission.Scene, reach);
            a.SetMaximumSpeedLimit(1.6f, false);
            a.SetScriptedPositionAndDirection(ref wp, facing, false);
            return true;
        }

        private float Slope(Vec2 at)
        {
            Scene s = Mission.Scene;
            float h = s.GetTerrainHeight(at, true);
            float dx = s.GetTerrainHeight(at + new Vec2(2f, 0f), true) - h, dy = s.GetTerrainHeight(at + new Vec2(0f, 2f), true) - h;
            return MathF.Atan(MathF.Sqrt(dx * dx + dy * dy) / 2f) * 180f / MathF.PI;
        }

        /// <summary>Native tents of a culture (Nords have none: a bivouac).</summary>
        public static string[] TentsOf(string culture)
        {
            switch (culture)
            {
                case "vlandia": return new[] { "tent_vlandia_a", "tent_vlandia_b", "tent_vlandia_c" };
                case "aserai": return new[] { "tent_aserai_a", "tent_aserai_b", "tent_aserai_c", "tent_aserai_d" };
                case "khuzait": return new[] { "khuzait_tent_a", "khuzait_tent_b" };
                case "battania": return new[] { "tents_pict_a", "tents_pict_b", "tents_pict_c" };
                case "sturgia": return new[] { "sturgia_village_tent_b" };
                case "empire": return new[] { "village_tent_c", "village_tent_d", "village_tent_e" };
                default: return new string[0];
            }
        }
    }
}
