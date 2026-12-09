using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Routines;
using CalradiaWorldEngine.Gameplay.Settlements;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>Shared pieces of the town's life depth (children playing, street vendors calling, the night watch's rounds,
    /// drunkards at closing time, the day's bells -- the classes below; each its own switch).</summary>
    internal static class TownLife
    {
        public static readonly Random Rng = new Random(23);

        public static Settlement Inside => SettlementPresence.Instance?.Inside;

        /// <summary>The town's crowd budget has no place left (People/SettlementPeople.BudgetFull): an optional scene waits.</summary>
        public static bool CrowdFull => People.SettlementPeople.Instance?.BudgetFull == true;

        /// <summary>Whether it rains over a settlement (native's weather at its place on the map).</summary>
        public static bool Raining(Settlement s)
        {
            try
            {
                MapWeatherModel.WeatherEvent e = Campaign.Current.Models.MapWeatherModel.GetWeatherEventInPosition(s.Position.ToVec2());
                return e == MapWeatherModel.WeatherEvent.LightRain || e == MapWeatherModel.WeatherEvent.HeavyRain || e == MapWeatherModel.WeatherEvent.Blizzard;
            }
            catch (Exception) { return false; }
        }

        public static void GoTo(Mission m, Agent a, Vec3 to, float speed)
        {
            var wp = new WorldPosition(m.Scene, AlivePeople.Ground(m, to));
            a.SetMaximumSpeedLimit(speed, false);
            a.SetScriptedPosition(ref wp, false);
        }

        public static void Pose(Agent a, params string[] names)
        {
            foreach (string name in names)
            {
                var act = ActionIndexCache.Create(name);
                if (!MBActionSet.CheckActionAnimationClipExists(a.ActionSet, in act)) continue;
                a.SetActionChannel(0, in act, true, startProgress: KneelClip.StartOf(name));   // (anim_kneel_from)
                return;
            }
        }

        public static void Stop(Agent a)
        {
            a.DisableScriptedMovement();
            a.SetActionChannel(0, ActionIndexCache.act_none, true);
        }

        public static void Face(Agent a, Vec3 at)
        {
            Vec3 look = at - a.Position;
            look.z = 0f;
            if (look.LengthSquared > 0.05f) a.LookDirection = look.NormalizedCopy();
        }

        /// <summary>A line called out by someone: shown when the player is within range of him, and a voice yell with it.</summary>
        public static bool Say(Agent who, string name, string text, float range = 18f)
        {
            Agent me = Mission.Current?.MainAgent;
            if (who == null || me == null || !who.IsActive() || (who.Position - me.Position).Length > range) return false;
            InformationManager.DisplayMessage(new InformationMessage($"{name}: \"{text}\""));
            try { who.MakeVoice(SkinVoiceManager.VoiceType.Yell, SkinVoiceManager.CombatVoiceNetworkPredictionType.NoPrediction); } catch (Exception) { }
            return true;
        }

        public static List<Spot> SpotsOf(Mission m, Settlement s)
        {
            var table = AliveSpots.Table(m);
            return table != null && s != null && table.TryGetValue(s.StringId, out List<Spot> l) ? l : null;
        }

        public static Vec3 HiddenSpot(List<Spot> spots, Vec3 from, float minDist = 10f) =>
            spots?.Where(x => AlivePeople.Hidden(x.At) && (x.At - from).Length > minDist).OrderBy(x => (x.At - from).LengthSquared).Select(x => x.At).FirstOrDefault() ?? Vec3.Invalid;
    }

    /// <summary>
    /// Children at play (battle_settings child_play): by day, dry, when the player is near a settlement, four children gather at its
    /// square -- from homes out of sight -- and play there for a minute: running about after one another, then a ring round one of
    /// them with a cheer, and off home again. WorkLife's street children stay indoors in rain and snow (the same switch).
    /// </summary>
    public class ChildPlay : MissionLogic
    {
        public static ChildPlay Instance => Mission.Current?.GetMissionBehavior<ChildPlay>();
        public static bool Enabled => BattleSettings.ChildPlay;
        /// <summary>Tests: a game begins whatever the hour or weather.</summary>
        public static bool TestNow;
        public const float NearMetres = 260f;

        private sealed class Game
        {
            public Settlement Town;
            public Vec3 Centre;
            public List<Agent> Kids = new List<Agent>();
            public string State = "gathering";   // gathering, running, ring, leaving
            public float Since, Phase;
        }

        private Game _now;
        private float _timer, _t, _nextAt = 20f;

        public int Played { get; private set; }
        public string State => _now?.State ?? "none";
        public int KidsNow => _now?.Kids.Count(a => a.IsActive()) ?? 0;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        /// <summary>Children keep indoors: rain, snow, a storm (WorkLife's rule).</summary>
        public static bool Indoors(Settlement s) => Enabled && s != null && TownLife.Raining(s);

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if ((_timer -= dt) > 0f) return;
            _timer = 0.5f;
            try { Update(); }
            catch (Exception e) { Log.Info($"alive: child play {e.GetType().Name}: {e.Message}"); _timer = 10f; }
        }

        protected override void OnEndMission()
        {
            if (_now != null) foreach (Agent a in _now.Kids) { try { if (a.IsActive()) PopIn.PopLog.FadeOut("townsfolk", a, true, true); } catch (Exception) { } }
            _now = null;
            base.OnEndMission();
        }

        private void Update()
        {
            Agent me = Mission.MainAgent;
            Settlement s = TownLife.Inside;
            if (_now != null)
            {
                if (_now.State != "leaving" && (s != _now.Town || me == null || TownLife.Raining(_now.Town) && !TestNow || WorkCalendar.Hour >= 18f && !TestNow || Context.OpenWorldCampaignContext.InPlayerFight)) Leave(_now);
                Run(_now, me);
                return;
            }
            if (!Enabled || me == null || s == null || _t < _nextAt || Context.OpenWorldCampaignContext.InPlayerFight || s.IsUnderSiege || TownLife.CrowdFull) return;
            float h = WorkCalendar.Hour;
            if (!TestNow && (h < 9f || h >= 17f || TownLife.Raining(s))) return;
            List<Spot> spots = TownLife.SpotsOf(Mission, s);
            if (spots == null || spots.Count < 8) return;
            var (centre, reach) = AliveSpots.Of(s.StringId, spots);
            if ((centre - me.Position.AsVec2).Length - reach > NearMetres) return;
            Begin(s, spots, centre, me);
        }

        private void Begin(Settlement s, List<Spot> spots, Vec2 centre, Agent me)
        {
            // The square: the spot nearest the settlement's middle.
            Spot at = spots.OrderBy(x => (x.At.AsVec2 - centre).LengthSquared).First();
            var g = new Game { Town = s, Centre = at.At, Since = _t };
            for (int i = 0; i < 4; i++)
            {
                Spot home = spots.Where(x => AlivePeople.Hidden(x.At) && (x.At - at.At).Length > 12f && (x.At - at.At).Length < 170f)
                    .OrderBy(x => (x.At - at.At).LengthSquared).Skip(i).FirstOrDefault();
                if (home == null) continue;
                Agent a = AlivePeople.Spawn(Mission, s, AlivePeople.Kind.Child, AlivePeople.Ground(Mission, home.At), (at.At - home.At).AsVec2);
                if (a == null) continue;
                g.Kids.Add(a);
                TownLife.GoTo(Mission, a, at.At + (Vec2.FromRotation(i * 1.57f) * 2.5f).ToVec3(), -1f);
            }
            if (g.Kids.Count < 2) { foreach (Agent a in g.Kids) PopIn.PopLog.FadeOut("townsfolk", a, true, true); _nextAt = _t + 60f; return; }
            _now = g;
            Log.Info($"alive: children at play in {s.Name}: {g.Kids.Count} gathering at the square, {(at.At - me.Position).Length:F0} m from the player");
        }

        private void Run(Game g, Agent me)
        {
            switch (g.State)
            {
                case "gathering":
                    if (g.Kids.Count(a => a.IsActive() && (a.Position.AsVec2 - g.Centre.AsVec2).Length < 6f) >= Math.Max(2, g.Kids.Count - 1) || _t - g.Since > 60f)
                    {
                        g.State = "running";
                        g.Phase = _t;
                        Chase(g);
                        Played++;
                    }
                    break;
                case "running":
                    if (_t - g.Phase > 7f) { g.State = "ring"; g.Phase = _t; Gather(g); }
                    if (_t - g.Since > 75f) Leave(g);
                    break;
                case "ring":
                    if (_t - g.Phase > 4f && _t - g.Phase < 4.6f) foreach (Agent a in g.Kids.Where(x => x.IsActive()))
                    {
                        TownLife.Stop(a);
                        TownLife.Face(a, g.Centre);
                        TownLife.Pose(a, "act_cheer_1", "act_cheer_2", "act_cheering_low_01", "act_childhood_play");
                    }
                    if (_t - g.Phase > 9f)
                    {
                        foreach (Agent a in g.Kids.Where(x => x.IsActive())) a.SetActionChannel(0, ActionIndexCache.act_none, true);
                        g.State = "running";
                        g.Phase = _t;
                        Chase(g);
                    }
                    if (_t - g.Since > 75f) Leave(g);
                    break;
                case "leaving":
                    foreach (Agent a in g.Kids.Where(x => x.IsActive()).ToList()) if (AlivePeople.Hidden(a.Position)) PopIn.PopLog.FadeOut("townsfolk", a, false, true);
                    if (g.Kids.All(x => !x.IsActive())) { _now = null; _nextAt = _t + 150f + TownLife.Rng.Next(120); Log.Info($"alive: the children of {g.Town.Name} have gone home"); }
                    else if (_t - g.Phase > 40f) { g.Phase = _t; Home(g); }
                    break;
            }
        }

        /// <summary>Running about: each to a point of the square (the first after nobody, the rest after the one before).</summary>
        private void Chase(Game g)
        {
            var kids = g.Kids.Where(a => a.IsActive()).ToList();
            for (int i = 0; i < kids.Count; i++)
            {
                kids[i].SetActionChannel(0, ActionIndexCache.act_none, true);
                Vec3 p = g.Centre + (Vec2.FromRotation((float)(TownLife.Rng.NextDouble() * 6.28)) * (3f + (float)TownLife.Rng.NextDouble() * 5f)).ToVec3();
                TownLife.GoTo(Mission, kids[i], i % 2 == 1 ? kids[i - 1].Position : p, -1f);
            }
        }

        private void Gather(Game g)
        {
            var kids = g.Kids.Where(a => a.IsActive()).ToList();
            for (int i = 0; i < kids.Count; i++) TownLife.GoTo(Mission, kids[i], g.Centre + (Vec2.FromRotation(i * 6.28f / kids.Count) * 1.8f).ToVec3(), -1f);
        }

        private void Leave(Game g)
        {
            if (g.State == "leaving") return;
            g.State = "leaving";
            g.Phase = _t;
            Home(g);
        }

        private void Home(Game g)
        {
            List<Spot> spots = TownLife.SpotsOf(Mission, g.Town);
            foreach (Agent a in g.Kids.Where(x => x.IsActive()))
            {
                a.SetActionChannel(0, ActionIndexCache.act_none, true);
                Vec3 to = TownLife.HiddenSpot(spots, a.Position);
                if (to.IsValid) TownLife.GoTo(Mission, a, to, -1f);
            }
        }
    }

    /// <summary>
    /// The night watch's rounds (battle_settings night_watch): after dark two of the visited town's guards leave their posts and walk
    /// a round of the streets -- four places in a loop of the town's spots, torch lit (Torches) -- and back to their posts. A round
    /// begins every few minutes; a guard on the player's business (an arrest, a talk) is left to it. Each walks as an errand in his daily
    /// group (UsablePoints.Errand), so he goes back to his post by himself when it ends.
    /// </summary>
    public class NightWatch : MissionLogic
    {
        public static NightWatch Instance => Mission.Current?.GetMissionBehavior<NightWatch>();
        public static bool Enabled => BattleSettings.NightWatch;
        public static bool TestNow;
        public const float NearMetres = 150f;

        private sealed class Round
        {
            public Agent Guard;
            public List<Vec3> Route = new List<Vec3>();
            public int Leg = -1;
            public float Since;
        }

        private readonly List<Round> _rounds = new List<Round>();
        private readonly HashSet<Agent> _no = new HashSet<Agent>();
        private float _timer, _t, _nextAt = 10f;

        public int Rounds { get; private set; }
        public int Walking => _rounds.Count;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if ((_timer -= dt) > 0f) return;
            _timer = 2f;
            try { Update(); }
            catch (Exception e) { Log.Info($"alive: night watch {e.GetType().Name}: {e.Message}"); _timer = 10f; }
        }

        private void Update()
        {
            Agent me = Mission.MainAgent;
            Settlement s = TownLife.Inside;
            bool night = TestNow || CurfewGates.Night;
            if (!Enabled || me == null || s == null || !(s.IsTown || s.IsCastle) || !night || Context.OpenWorldCampaignContext.InPlayerFight)
            {
                _rounds.Clear();
                return;
            }
            Society.LawLogic law = Society.LawLogic.Instance;
            foreach (Round r in _rounds.ToList())
            {
                if (r.Guard == null || !r.Guard.IsActive() || r.Guard == law?.ArrestGuard) { _rounds.Remove(r); continue; }
                Step(r);
            }
            if (_rounds.Count >= 2 || _t < _nextAt) return;
            List<Spot> spots = TownLife.SpotsOf(Mission, s);
            People.SettlementPeople people = People.SettlementPeople.Instance;
            if (spots == null || people == null) return;
            Agent guard = people.People.Select(p => p.Agent).Where(a => a != null && a.IsActive() && !_no.Contains(a) && _rounds.All(r => r.Guard != a) &&
                                                                          a != law?.ArrestGuard && CurfewGates.IsGuard(a) && (a.Position - me.Position).Length < NearMetres)
                .OrderBy(a => TownLife.Rng.Next()).FirstOrDefault();
            if (guard == null) { _nextAt = _t + 30f; return; }
            var round = new Round { Guard = guard, Since = _t };
            Vec3 at = guard.Position;
            var used = new List<Vec3> { at };
            for (int i = 0; i < 4; i++)
            {
                Spot next = spots.Where(x => (x.At - at).Length > 14f && (x.At - at).Length < 70f && used.All(u => (u - x.At).Length > 10f))
                    .OrderBy(_ => TownLife.Rng.Next()).FirstOrDefault();
                if (next == null) break;
                round.Route.Add(next.At);
                used.Add(next.At);
                at = next.At;
            }
            if (round.Route.Count < 2) { _no.Add(guard); return; }
            round.Route.Add(guard.Position);   // back to the post
            _rounds.Add(round);
            _nextAt = _t + 120f;
            Torches();
            Rounds++;
            Log.Info($"alive: night watch round in {s.Name}: {round.Route.Count} legs from {guard.Name}'s post");
            Step(round);
        }

        private void Torches()
        {
            try { foreach (Round r in _rounds) Night.Torches.Instance?.Light(r.Guard); } catch (Exception) { }
        }

        private void Step(Round r)
        {
            if (r.Leg >= 0 && r.Leg < r.Route.Count && (r.Guard.Position.AsVec2 - r.Route[r.Leg].AsVec2).Length > 4f && _t - r.Since < 42f) return;
            r.Leg++;
            if (r.Leg >= r.Route.Count) { _rounds.Remove(r); return; }
            r.Since = _t;
            if (!People.UsablePoints.Errand(r.Guard, r.Route[r.Leg], 40f)) { _no.Add(r.Guard); _rounds.Remove(r); }
        }
    }

    /// <summary>
    /// Drunkards at closing time (battle_settings closing_drunks): when the tavern closes (one in the morning) two or three of its patrons
    /// come out of its door and stumble off along the streets -- slowly, in a zigzag, calling out now and then -- and are gone round
    /// a corner. Once a night, for the visited town's tavern, when the player is within 160 m of its door.
    /// </summary>
    public class ClosingDrunks : MissionLogic
    {
        public static ClosingDrunks Instance => Mission.Current?.GetMissionBehavior<ClosingDrunks>();
        public static bool Enabled => BattleSettings.ClosingDrunks;
        public static bool TestNow;
        /// <summary>Tests and logs (the NPC audit's item 44): drunks that came into being, or were faded, where the player could see.</summary>
        public int SpawnedInView { get; private set; }
        public int FadedInView { get; private set; }
        public bool Out => _now != null;
        public const float NearMetres = 160f;

        private static readonly string[] Songs =
        {
            "...and the old man said, one more... one more!", "I'm -- I'm perfectly fine, I tell you!", "Who moved the street?",
            "Another round! Where's -- where'd the tavern go?", "Best ale in Calradia... hic... I'd fight any man who says otherwise.",
            "My wife! My dear wife! She'll... she'll kill me.",
        };

        private sealed class Group
        {
            public Settlement Town;
            public List<Agent> Drunks = new List<Agent>();
            public List<Vec3> Route = new List<Vec3>();
            public Dictionary<Agent, int> Leg = new Dictionary<Agent, int>();
            public float Since, Sang;
            public bool Leaving;
        }

        private Group _now;
        private int _lastNight = -1;
        private float _timer, _t;

        public int Nights { get; private set; }
        public int DrunksNow => _now?.Drunks.Count(a => a.IsActive()) ?? 0;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if ((_timer -= dt) > 0f) return;
            _timer = 1f;
            try { Update(); }
            catch (Exception e) { Log.Info($"alive: closing drunks {e.GetType().Name}: {e.Message}"); _timer = 10f; }
        }

        protected override void OnEndMission()
        {
            if (_now != null) foreach (Agent a in _now.Drunks) { try { if (a.IsActive()) PopIn.PopLog.FadeOut("townsfolk", a, true, true); } catch (Exception) { } }
            _now = null;
            base.OnEndMission();
        }

        private void Update()
        {
            Agent me = Mission.MainAgent;
            Settlement s = TownLife.Inside;
            if (_now != null)
            {
                if (s != _now.Town || me == null) _now.Leaving = true;
                Run(_now, me);
                return;
            }
            if (!Enabled || me == null || s == null || !s.IsTown || Context.OpenWorldCampaignContext.InPlayerFight || TownLife.CrowdFull) return;
            float h = WorkCalendar.Hour;
            if (!TestNow && !(h >= 1f && h < 2.5f)) return;
            int night = (int)CampaignTime.Now.ToDays;
            if (_lastNight == night && !TestNow) return;
            var door = Interiors.Interiors.DoorFrame(s.StringId, "tavern");
            if (door == null || (door.Value.Door - me.Position).Length > NearMetres || Interiors.Interiors.Current != null) return;
            List<Spot> spots = TownLife.SpotsOf(Mission, s);
            if (spots == null) return;
            Vec3 origin = door.Value.Door;
            if (BattleSettings.ClosingDrunksUnseen)
            {
                // (the NPC audit's item 44) not out of thin air before the player's eyes: from the door only while its step is out of
                // sight, else from a hidden spot near it (round the corner); with neither, not yet tonight.
                Vec3 step = AlivePeople.Ground(Mission, door.Value.Door + (door.Value.Outward * 1.4f).ToVec3());
                if (!AlivePeople.Hidden(step))
                {
                    Vec3 hid = TownLife.HiddenSpot(spots, door.Value.Door);
                    if (!hid.IsValid || (hid - door.Value.Door).Length > 40f) return;
                    origin = hid;
                }
            }
            Begin(s, spots, origin, door.Value.Outward);
            _lastNight = night;
        }

        private void Begin(Settlement s, List<Spot> spots, Vec3 door, Vec2 outward)
        {
            var g = new Group { Town = s, Since = _t };
            Vec2 side = new Vec2(-outward.y, outward.x);
            int n = 2 + TownLife.Rng.Next(2);
            for (int i = 0; i < n; i++)
            {
                Vec3 at = door + (outward * 1.4f + side * ((i - (n - 1) * 0.5f) * 0.9f)).ToVec3();
                Agent a = AlivePeople.Spawn(Mission, s, AlivePeople.Kind.Adult, AlivePeople.Ground(Mission, at), outward, true);
                if (a == null) continue;
                if (!AlivePeople.Hidden(a.Position)) SpawnedInView++;
                g.Drunks.Add(a);
                g.Leg[a] = -1;
            }
            if (g.Drunks.Count == 0) return;
            // The way home: four places from the door, each farther than the last, out of sight at the end.
            Vec3 from = door;
            for (int i = 0; i < 4; i++)
            {
                Spot next = spots.Where(x => (x.At - from).Length > 8f && (x.At - from).Length < 45f && (x.At - door).Length > (from - door).Length)
                    .OrderBy(_ => TownLife.Rng.Next()).FirstOrDefault();
                if (next == null) break;
                g.Route.Add(next.At);
                from = next.At;
            }
            Vec3 gone = TownLife.HiddenSpot(spots, from);
            if (gone.IsValid) g.Route.Add(gone);
            _now = g;
            Nights++;
            Log.Info($"alive: the tavern of {s.Name} closes: {g.Drunks.Count} drunks come out, {g.Route.Count} legs home");
        }

        private void Run(Group g, Agent me)
        {
            bool alive = false;
            foreach (Agent a in g.Drunks.Where(x => x.IsActive()).ToList())
            {
                alive = true;
                if (g.Leaving) { if (AlivePeople.Hidden(a.Position)) PopIn.PopLog.FadeOut("townsfolk", a, false, true); else if (_t - g.Since > 25f) Home(g, a); continue; }
                int leg = g.Leg[a];
                Vec3 target = leg >= 0 && leg < g.Route.Count ? g.Route[leg] : Vec3.Invalid;
                bool there = target.IsValid && (a.Position.AsVec2 - target.AsVec2).Length < 3f;
                if (leg < 0 || there || _t - g.Since > (leg + 1) * 30f)
                {
                    leg = ++g.Leg[a];
                    if (leg >= g.Route.Count) { g.Leaving = true; g.Since = _t; Home(g, a); continue; }
                    // (A stagger: a point beside the way, then the place.)
                    Vec2 off = Vec2.FromRotation((float)(TownLife.Rng.NextDouble() * 6.28)) * 2.2f;
                    TownLife.GoTo(Mission, a, g.Route[leg] + off.ToVec3(), 0.5f);
                }
            }
            if (alive && !g.Leaving && _t - g.Sang > 14f && me != null)
            {
                Agent singer = g.Drunks.Where(x => x.IsActive()).OrderBy(x => (x.Position - me.Position).LengthSquared).FirstOrDefault();
                if (singer != null && TownLife.Say(singer, "A drunkard", Songs[TownLife.Rng.Next(Songs.Length)], 22f)) g.Sang = _t;
                else g.Sang = _t - 8f;
            }
            if (!alive) { _now = null; Log.Info($"alive: the drunkards of {g.Town.Name} are gone"); }
            else if (_t - g.Since > 400f)
                foreach (Agent a in g.Drunks.Where(x => x.IsActive()))
                    if (!BattleSettings.ClosingDrunksUnseen || AlivePeople.Hidden(a.Position) || _t - g.Since > 600f)   // (closing_drunks_unseen: only out of sight, at most 10 min)
                    {
                        if (!AlivePeople.Hidden(a.Position)) FadedInView++;
                        PopIn.PopLog.FadeOut("townsfolk", a, true, true);
                    }
        }

        private void Home(Group g, Agent a)
        {
            Vec3 to = TownLife.HiddenSpot(TownLife.SpotsOf(Mission, g.Town), a.Position);
            if (to.IsValid) TownLife.GoTo(Mission, a, to, 0.8f);
            else PopIn.PopLog.FadeOut("townsfolk", a, true, true);
        }
    }

    /// <summary>
    /// The town's daily rhythm (battle_settings town_bells): the visited town's bell tolls at noon, and at dusk when the curfew sets in
    /// (the gates shut); on a market day it rings at seven, when the stalls open. Holy days ring theirs already at seven and noon
    /// (RoutineDirector). A line in the message log tells which.
    /// </summary>
    public class TownBells : MissionLogic
    {
        public static TownBells Instance => Mission.Current?.GetMissionBehavior<TownBells>();
        public static bool Enabled => BattleSettings.TownBells;

        private int _hourRung = -1;
        private bool _wasDark, _darkKnown;
        private string _town = "";
        private float _timer;

        public int Rung { get; private set; }
        public string Last { get; private set; } = "";

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            if ((_timer -= dt) > 0f) return;
            _timer = 2f;
            try { Update(); }
            catch (Exception e) { Log.Info($"alive: town bells {e.GetType().Name}: {e.Message}"); _timer = 15f; }
        }

        private void Update()
        {
            Settlement s = TownLife.Inside;
            if (!Enabled || s == null || !s.IsTown || !RoutineClock.Known) { _town = ""; return; }
            if (s.StringId != _town) { _town = s.StringId; _darkKnown = false; _hourRung = (int)RoutineClock.Hour; }
            bool dark = RoutineClock.Dark;
            if (!_darkKnown) { _wasDark = dark; _darkKnown = true; }
            bool holy = Gameplay.Festivals.Festivals.HolyDay(s) != null;
            int hour = (int)RoutineClock.Hour;
            string what = null;
            if (dark && !_wasDark) what = "The dusk bell tolls over {0}: the curfew has begun, the gates are shutting.";
            else if (hour != _hourRung)
            {
                if (hour == 12 && !holy) what = "The noon bell tolls over {0}.";
                else if (hour == 7 && !holy && Gameplay.Festivals.Festivals.IsMarketDay(s)) what = "The market bell rings over {0}: the stalls are open.";
            }
            _wasDark = dark;
            _hourRung = hour;
            if (what == null) return;
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            Vec2 c = loader?.Centre(s.StringId) ?? Vec2.Invalid;
            if (!c.IsValid) return;
            if (Gameplay.Festivals.Festivals.RingBells(new Vec3(c.x, c.y, Mission.Scene.GetTerrainHeight(c, true) + 20f)))
            {
                Rung++;
                Last = string.Format(what, s.Name);
                InformationManager.DisplayMessage(new InformationMessage(Last, new Color(0.9f, 0.85f, 0.6f)));
            }
        }
    }
}
