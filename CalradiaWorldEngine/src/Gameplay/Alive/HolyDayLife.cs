using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// The holy day's procession (WISHLIST_WORLD 5h; battle_settings holy_procession): on a town's feast day (Festivals.HolyDay) at
    /// ten in the morning, when the player is within 350 m, a priest and six of the faithful gather at the square, walk to the town's
    /// shrine (a shrine prop, else a place 60-100 m off in the square's spots), kneel there for half a minute and go home, each
    /// from and to out of the player's sight. The bells ring as they set out (Festivals.RingBells). Shops being shut till noon
    /// is SettlementPeople's (holy_shops).
    /// The evening service (evening_service): every day between six and half past seven in the evening, in any town, the priest and four
    /// of the faithful do the same, kneeling forty-five seconds, the bells ringing as they set out.
    /// </summary>
    public class HolyDayLife : MissionLogic
    {
        public const float NearMetres = 350f;
        public static HolyDayLife Instance => Mission.Current?.GetMissionBehavior<HolyDayLife>();
        public static bool Enabled => BattleSettings.HolyProcession;
        /// <summary>Tests: held whatever the hour and day.</summary>
        public static bool TestNow;
        /// <summary>Tests: the evening service held whatever the hour.</summary>
        public static bool TestEvening;

        private sealed class Walk
        {
            public Settlement Town;
            public Vec3 From, To;
            public Vec2 Facing;
            public List<Agent> Cast = new List<Agent>();
            public bool Evening;
            public string State = "gathering";   // gathering, walking, kneeling, leaving
            public float Since;
        }

        private Walk _now;
        private string _lastKey = "";
        private float _timer, _t;

        public int Held { get; private set; }
        public string State => _now?.State ?? "none";
        public int CastNow => _now?.Cast.Count(a => a.IsActive()) ?? 0;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if ((_timer -= dt) > 0f) return;
            _timer = 0.5f;
            try { Update(); }
            catch (Exception e) { Log.Info($"alive: holy day {e.GetType().Name}: {e.Message}"); _timer = 10f; }
        }

        protected override void OnEndMission()
        {
            if (_now != null) foreach (Agent a in _now.Cast) { try { if (a.IsActive()) PopIn.PopLog.FadeOut("townsfolk", a, true, true); } catch (Exception) { } }
            _now = null;
            base.OnEndMission();
        }

        private void Update()
        {
            Agent me = Mission.MainAgent;
            if (_now != null) { Run(_now, me); return; }
            if (me == null || Context.OpenWorldCampaignContext.InPlayerFight) return;
            float h = WorkCalendar.Hour;
            bool morning = Enabled && (TestNow || h >= 10f && h < 11.5f);
            bool evening = !morning && BattleSettings.EveningService && (TestEvening || h >= 18f && h < 19.5f) && !TownLife.CrowdFull;
            if (!morning && !evening) return;
            var table = AliveSpots.Table(Mission);
            if (table == null) return;
            int day = (int)CampaignTime.Now.ToDays;
            foreach (var kv in table)
            {
                Settlement town = Settlement.Find(kv.Key);
                if (town == null || !town.IsTown || town.IsUnderSiege || morning && Gameplay.Festivals.Festivals.HolyDay(town) == null) continue;
                string key = $"{day}|{kv.Key}|{(evening ? "eve" : "feast")}";
                if (_lastKey == key) continue;
                var (centre, reach) = AliveSpots.Of(kv.Key, kv.Value);
                if ((centre - me.Position.AsVec2).Length - reach > NearMetres) continue;
                if (Begin(town, kv.Value, centre, me, evening)) { _lastKey = key; return; }
            }
        }

        private bool Begin(Settlement town, List<Spot> spots, Vec2 centre, Agent me, bool evening)
        {
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            Spot from = spots.Where(s => (s.At.AsVec2 - centre).Length < 45f).OrderBy(s => (s.At.AsVec2 - centre).LengthSquared).FirstOrDefault();
            if (from == null) return false;
            Vec3 shrine = Vec3.Invalid;
            var shrines = loader?.PropPositions(town.StringId, n => n.Contains("shrine"));
            if (shrines != null && shrines.Count > 0) shrine = shrines.OrderBy(p => (p.AsVec2 - from.At.AsVec2).LengthSquared).First();
            if (!shrine.IsValid)
            {
                Spot to = spots.Where(s => (s.At - from.At).Length > 55f && (s.At - from.At).Length < 110f).OrderBy(s => (s.At - from.At).Length).FirstOrDefault();
                if (to == null) return false;
                shrine = to.At;
            }
            var w = new Walk { Town = town, From = from.At, To = shrine, Facing = (shrine - from.At).AsVec2.Normalized(), Since = _t, Evening = evening };
            for (int i = 0; i < (evening ? 5 : 7); i++)
            {
                Spot origin = spots.Where(s => (s.At - from.At).Length < 160f && (s.At - from.At).Length > 12f && Hidden(s.At))
                    .OrderBy(s => (s.At - from.At).LengthSquared).Skip(i % 3).FirstOrDefault();
                if (origin == null) continue;
                Agent a = AlivePeople.Spawn(Mission, town, AlivePeople.Kind.Adult, AlivePeople.Ground(Mission, origin.At), (from.At - origin.At).AsVec2, i == 0 || i % 3 == 0);
                if (a == null) continue;
                w.Cast.Add(a);
                GoTo(a, from.At + (Vec2.FromRotation(i * 0.9f) * 1.6f).ToVec3(), 1.5f);
            }
            if (w.Cast.Count < 3) { foreach (Agent a in w.Cast) PopIn.PopLog.FadeOut("townsfolk", a, true, true); return false; }
            _now = w;
            Log.Info($"alive: the {(evening ? "evening service" : "procession of " + Gameplay.Festivals.Festivals.HolyDay(town))} at {town.Name}: {w.Cast.Count} gathering, {(shrine - from.At).Length:F0} m to the shrine");
            return true;
        }

        private static bool Hidden(Vec3 p) => AlivePeople.Hidden(p);

        private void GoTo(Agent a, Vec3 to, float speed)
        {
            var wp = new WorldPosition(Mission.Scene, AlivePeople.Ground(Mission, to));
            a.SetMaximumSpeedLimit(speed, false);
            a.SetScriptedPosition(ref wp, false);
        }

        private static void Pose(Agent a, params string[] names)
        {
            foreach (string name in names)
            {
                var act = ActionIndexCache.Create(name);
                if (!MBActionSet.CheckActionAnimationClipExists(a.ActionSet, in act)) continue;
                a.SetActionChannel(0, in act, true, startProgress: KneelClip.StartOf(name));   // (anim_kneel_from)
                return;
            }
        }

        private void Run(Walk w, Agent me)
        {
            switch (w.State)
            {
                case "gathering":
                    if (w.Cast.Count(a => a.IsActive() && (a.Position.AsVec2 - w.From.AsVec2).Length < 4f) >= Math.Max(3, w.Cast.Count * 6 / 10) || _t - w.Since > 70f)
                    {
                        w.State = "walking";
                        w.Since = _t;
                        for (int i = 0; i < w.Cast.Count; i++)
                        {
                            Agent a = w.Cast[i];
                            if (!a.IsActive()) continue;
                            // The priest first; the faithful in a loose file behind him, ending in a ring round the shrine.
                            Vec3 spot = w.To + (Vec2.FromRotation(i * 0.9f) * (i == 0 ? 0.8f : 2.2f)).ToVec3();
                            GoTo(a, spot, i == 0 ? 1.1f : 1.2f);
                        }
                        Gameplay.Festivals.Festivals.RingBells(w.From);
                        Held++;
                    }
                    break;
                case "walking":
                    if (w.Cast.Count(a => a.IsActive() && (a.Position.AsVec2 - w.To.AsVec2).Length < 4.5f) >= Math.Max(3, w.Cast.Count * 6 / 10) || _t - w.Since > 150f)
                    {
                        w.State = "kneeling";
                        w.Since = _t;
                        foreach (Agent a in w.Cast.Where(x => x.IsActive()))
                        {
                            a.DisableScriptedMovement();
                            Vec3 look = w.To - a.Position;
                            look.z = 0f;
                            if (look.LengthSquared > 0.05f) a.LookDirection = look.NormalizedCopy();
                            Pose(a, "act_main_story_conspirator_kneel_down_1", "act_main_story_conspirator_kneel_down_2", "act_scared_idle_1");
                        }
                    }
                    break;
                case "kneeling":
                    if (_t - w.Since > (w.Evening ? 45f : 30f)) Disperse(w);
                    break;
                case "leaving":
                    foreach (Agent a in w.Cast.Where(x => x.IsActive()).ToList()) if (Hidden(a.Position)) PopIn.PopLog.FadeOut("townsfolk", a, false, true);
                    if (w.Cast.All(x => !x.IsActive())) { _now = null; Log.Info($"alive: the procession at {w.Town.Name} is over"); }
                    else if (_t - w.Since > 40f) { w.Since = _t; Away(w); }
                    break;
            }
            if (me != null && (me.Position.AsVec2 - w.To.AsVec2).Length > 700f && w.State != "leaving") Disperse(w);
        }

        private void Disperse(Walk w)
        {
            w.State = "leaving";
            w.Since = _t;
            Away(w);
        }

        private void Away(Walk w)
        {
            var spots = AliveSpots.Table(Mission)?.TryGetValue(w.Town.StringId, out List<Spot> l) == true ? l : null;
            foreach (Agent a in w.Cast.Where(x => x.IsActive()))
            {
                a.SetActionChannel(0, ActionIndexCache.act_none, true);
                Spot s = spots?.Where(x => Hidden(x.At) && (x.At - a.Position).Length > 10f).OrderBy(x => (x.At - a.Position).LengthSquared).FirstOrDefault();
                if (s != null) GoTo(a, s.At, 1.3f);
            }
        }
    }
}
