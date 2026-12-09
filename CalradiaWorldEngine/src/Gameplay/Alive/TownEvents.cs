using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>A wedding or a funeral the campaign has made, waiting for its day in a town (ALIVE_WORLD 9.3, 9.4).</summary>
    internal sealed class TownEvent
    {
        public bool Wedding;
        public bool Birth;              // a child born (A: the mother, B: her husband)
        public string Name => Wedding ? "wedding" : Birth ? "birth" : "funeral";
        public Settlement Seat;
        public Hero A, B;               // the couple, or the dead (A) and his heir (B)
        public CampaignTime At;         // the day it is held (from 10:00 or 12:00)
        public string Text;             // the line the player reads when he is near
        public bool Held;
        public double HeldAtHours;      // campaign hours when its scene began (the feast follows a wedding for eight)
    }

    /// <summary>
    /// Weddings and funerals from the campaign (ALIVE_WORLD 9; battle_settings alive_events). Native fires
    /// BeforeHeroesMarried when two heroes marry and HeroKilledEvent when one dies; each becomes an event held at the
    /// family's seat -- a town or a castle -- three days later (a wedding, at noon) or the next day (a funeral, at
    /// ten), and visible if the player is within <see cref="TownEvents.NearMetres"/> of that town when it is held (it
    /// is not simulated otherwise: it happened, and the player hears of it as he does of anything). Not saved: an event
    /// a week old is over.
    /// </summary>
    public class TownEventsBehavior : CampaignBehaviorBase
    {
        public const float DaysValid = 6f;
        internal static readonly List<TownEvent> Pending = new List<TownEvent>();

        public override void RegisterEvents()
        {
            CampaignEvents.BeforeHeroesMarried.AddNonSerializedListener(this, OnMarried);
            CampaignEvents.HeroKilledEvent.AddNonSerializedListener(this, OnKilled);
            CampaignEvents.OnGivenBirthEvent.AddNonSerializedListener(this, OnBirth);
        }

        public override void SyncData(IDataStore dataStore) { }

        /// <summary>The given hour of the day `days` ahead (0: today).</summary>
        private static CampaignTime DayAt(int days, float hour) => CampaignTime.Days((float)Math.Floor(CampaignTime.Now.ToDays) + days) + CampaignTime.Hours(hour);

        private static Settlement SeatOf(params Hero[] heroes)
        {
            foreach (Hero h in heroes)
            {
                Settlement s = h?.HomeSettlement;
                if (s != null && (s.IsTown || s.IsCastle)) return s;
                s = h?.Clan?.Settlements.FirstOrDefault(x => x.IsTown || x.IsCastle);
                if (s != null) return s;
            }
            return null;
        }

        private void OnMarried(Hero a, Hero b, bool showNotification)
        {
            if (a == null || b == null) return;
            Settlement seat = SeatOf(a.Clan?.Leader == a ? a : null, b.Clan?.Leader == b ? b : null, a, b);
            if (seat == null) return;
            CampaignTime day = DayAt(3, 12f);
            Add(new TownEvent { Wedding = true, Seat = seat, A = a, B = b, At = day, Text = $"The wedding of {a.Name} and {b.Name} is held at {seat.Name}." });
            Invite(a, b, seat);
            if (BattleSettings.TownEventsGuests) Guests(a, b, seat);
        }

        /// <summary>A wedding of a house the player stands well with (relation 10 or more with either family's head), or his own:
        /// he is bidden -- as a Fact the Knowledge layer carries to him when it is on (a rider with the letter), else at once.</summary>
        private static void Invite(Hero a, Hero b, Settlement seat)
        {
            if (!BattleSettings.TownEventsInvites) return;
            bool own = a == Hero.MainHero || b == Hero.MainHero;
            Hero[] heads = { a.Clan?.Leader, b.Clan?.Leader };
            if (!own && !heads.Any(h => h != null && h != Hero.MainHero && Hero.MainHero.GetRelation(h) >= 10)) return;
            string text = $"You are bidden to the wedding of {a.Name} and {b.Name} at {seat.Name}, in three days at noon.";
            Knowledge.KnowledgeBehavior k = Knowledge.KnowledgeBehavior.Active ? Knowledge.KnowledgeBehavior.Instance : null;
            if (k != null)
            {
                Vec2 at = seat.Position.ToVec2();
                k.Add(new Knowledge.Fact { Kind = Knowledge.FactKind.Marriage, Importance = Knowledge.Importance.Regional, Truth = Knowledge.Truth.True, Text = text, Settlement = seat.StringId, X = at.x, Y = at.y, AboutPlayer = true });
            }
            else InformationManager.DisplayMessage(new InformationMessage(text));
            Log.Info($"alive: the player is invited to the wedding at {seat.Name}");
        }

        /// <summary>(town_events_guests, off by default: it moves campaign lords.) Idle lords of friendly houses within 10 map units
        /// ride to the seat; at most six.</summary>
        private static void Guests(Hero a, Hero b, Settlement seat)
        {
            var heads = new[] { a.Clan?.Leader, b.Clan?.Leader }.Where(h => h != null).ToList();
            Vec2 at = seat.Position.ToVec2();
            int sent = 0;
            foreach (MobileParty p in MobileParty.AllLordParties.ToList())
            {
                Hero lord = p.LeaderHero;
                if (lord == null || p == MobileParty.MainParty || !p.IsActive || p.MapEvent != null || p.Army != null || p.SiegeEvent != null) continue;
                if (!heads.Any(h => lord.Clan == h.Clan || lord.GetRelation(h) >= 10)) continue;
                if ((p.Position.ToVec2() - at).Length > 10f) continue;
                p.SetMoveGoToSettlement(seat, MobileParty.NavigationType.Default, false);
                if (++sent >= 6) break;
            }
            if (sent > 0) Log.Info($"alive: {sent} lords ride to the wedding at {seat.Name}");
        }

        private void OnBirth(Hero mother, List<Hero> aliveChildren, int stillborn)
        {
            if (!BattleSettings.TownEventsBirths || mother == null || !mother.IsLord || aliveChildren == null || aliveChildren.Count == 0) return;
            Settlement seat = SeatOf(mother, mother.Spouse);
            if (seat == null) return;
            Add(new TownEvent { Birth = true, Seat = seat, A = mother, B = mother.Spouse, At = DayAt(1, 10f), Text = $"A child is born to {mother.Name} at {seat.Name}: the town rings its bells." });
        }

        private void OnKilled(Hero victim, Hero killer, KillCharacterAction.KillCharacterActionDetail detail, bool showNotification)
        {
            if (victim == null || victim == Hero.MainHero) return;
            if (detail == KillCharacterAction.KillCharacterActionDetail.Executed || detail == KillCharacterAction.KillCharacterActionDetail.ExecutionAfterMapEvent ||
                detail == KillCharacterAction.KillCharacterActionDetail.Lost || detail == KillCharacterAction.KillCharacterActionDetail.None) return;
            if (!victim.IsLord && !victim.IsNotable) return;
            Settlement seat = SeatOf(victim);
            if (seat == null) return;
            Hero heir = victim.Children.FirstOrDefault(c => c.IsAlive) ?? victim.Spouse ?? victim.Clan?.Leader;
            CampaignTime day = DayAt(1, 10f);
            Add(new TownEvent { Wedding = false, Seat = seat, A = victim, B = heir == victim ? null : heir, At = day, Text = $"{victim.Name} is buried at {seat.Name}." });
        }

        internal static void Add(TownEvent e)
        {
            Pending.RemoveAll(x => x.At.ElapsedDaysUntilNow > DaysValid);
            Pending.Add(e);
            Log.Info($"alive: {e.Name} planned at {e.Seat.Name} for {e.At.ToString()}: {e.Text}");
        }
    }

    /// <summary>
    /// A wedding or a funeral held in the town the player is near (ALIVE_WORLD 9.3, 9.4), staged as the town crier's
    /// reading is: people come out of the town's unseen spots, walk to the square (the town's preaching set, else the
    /// spot nearest its centre) and act.
    /// <list type="bullet">
    /// <item>A wedding, at noon: a priest, the couple before him in the native wedding cutscene's own poses
    /// (act_cutscene_wedding_*), the crowd round them cheering; bells.</item>
    /// <item>A funeral, at ten: a grave of stones, the heir and kin kneeling, mourners standing with bowed heads.</item>
    /// </list>
    /// The player within 20 m for 8 s attends: relation +2 with the clans' leaders (a wedding), +3 with the heir (a
    /// funeral), once. The scene lasts 90 s, then everyone walks off and fades unseen.
    /// </summary>
    public class TownEvents : MissionLogic
    {
        public const float NearMetres = 350f, AttendMetres = 20f, AttendSeconds = 8f, ScenesSeconds = 90f;
        public static TownEvents Instance => Mission.Current?.GetMissionBehavior<TownEvents>();
        public static bool Enabled => BattleSettings.AliveEvents && BattleSettings.TownLifeEvents;
        /// <summary>Tests: held whatever the hour.</summary>
        public static bool TestNow;

        private sealed class Scene
        {
            public TownEvent Event;
            public Settlement Town;
            public Vec3 Stand;
            public Vec2 Facing;
            public List<Agent> Cast = new List<Agent>();
            public List<(Agent Agent, Vec3 Place, string[] Poses)> Places = new List<(Agent, Vec3, string[])>();
            public List<GameEntity> Props = new List<GameEntity>();
            public string State = "gathering";   // gathering, held, leaving
            public float Since, Near;
            public bool Attended;
        }

        private Scene _now;
        private float _timer, _t;
        private readonly Random _rng = new Random(9);

        public int Held { get; private set; }
        public int Attended { get; private set; }
        public int WeddingsHeld { get; private set; }
        public int FuneralsHeld { get; private set; }
        public string State => _now?.State ?? "none";
        public Vec3 Stand => _now?.Stand ?? Vec3.Invalid;
        public int CastThere => _now?.Places.Count(p => p.Agent.IsActive() && (p.Agent.Position.AsVec2 - p.Place.AsVec2).Length < 2.5f) ?? 0;
        public int CastTotal => _now?.Cast.Count(a => a.IsActive()) ?? 0;
        public string Kind => _now == null ? "" : _now.Event.Name;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if ((_timer -= dt) > 0f) return;
            _timer = 0.5f;
            try { Update(); }
            catch (Exception e) { Log.Info($"alive: town events {e.GetType().Name}: {e.Message}\n{e.StackTrace}"); _timer = 5f; }
        }

        protected override void OnEndMission()
        {
            if (_now != null) Clear(_now);
            _now = null;
            base.OnEndMission();
        }

        private void Update()
        {
            Agent me = Mission.MainAgent;
            if (_now != null) { Run(_now, me); return; }
            if (!Enabled || me == null || Context.OpenWorldCampaignContext.InPlayerFight || TownEventsBehavior.Pending.Count == 0) return;
            var table = AliveSpots.Table(Mission);
            if (table == null) return;
            float h = WorkCalendar.Hour;
            TownEventsBehavior.Pending.RemoveAll(x => x.At.ElapsedDaysUntilNow > TownEventsBehavior.DaysValid);
            foreach (TownEvent e in TownEventsBehavior.Pending.Where(x => !x.Held && (TestNow || x.At.IsPast)))
            {
                // Held within a day of its time, in its own hours.
                float from = e.Wedding ? 12f : 10f;
                if (!TestNow && !(h >= from && h < from + 3f)) continue;
                if (e.Seat.IsUnderSiege || !table.TryGetValue(e.Seat.StringId, out List<Spot> spots)) continue;
                var (centre, reach) = AliveSpots.Of(e.Seat.StringId, spots);
                if ((centre - me.Position.AsVec2).Length - reach > NearMetres) continue;
                if (Begin(e, spots, me)) return;
            }
        }

        private bool Begin(TownEvent e, List<Spot> spots, Agent me)
        {
            Settlement town = e.Seat;
            var sc = new Scene { Event = e, Town = town, Since = _t };
            Spot stand = spots.Where(s => s.Set == "sp_notable_preaching_with_listeners" && s.Name == "sp_npc_instructor")
                .OrderBy(s => (s.At - me.Position).LengthSquared).FirstOrDefault();
            Vec2 face;
            if (stand != null) { sc.Stand = stand.At; face = stand.Facing; }
            else
            {
                var (centre, _) = AliveSpots.Of(town.StringId, spots);
                Spot c = spots.OrderBy(s => (s.At.AsVec2 - centre).LengthSquared).First();
                sc.Stand = c.At;
                face = c.Facing;
            }
            if (face.LengthSquared < 0.01f) face = new Vec2(0f, 1f);
            face = face.Normalized();
            sc.Facing = face;
            Vec2 side = face.RightVec();
            Vec3 At(Vec2 off) => AlivePeople.Ground(Mission, sc.Stand + off.ToVec3());
            // The wedding party comes from the keep (town_events_procession): its people start from the unseen spot nearest the
            // lord's hall door, so they walk the town's way to the square.
            Vec3 keep = Vec3.Invalid;
            if (BattleSettings.TownEventsProcession && Interiors.Interiors.DoorFrame(town.StringId, "lordshall") is { } hall) keep = hall.Door;
            if (e.Birth)
            {
                for (int i = 0; i < 6; i++)
                {
                    float ang = i * 1.0f;
                    Vec2 off = (side * MathF.Sin(ang) + face * MathF.Cos(ang)) * 2.6f;
                    Add(sc, spots, me, At(off), new[] { "act_cheer_" + (1 + i % 4), "act_applaud_1" }, i % 2 == 0);
                }
            }
            else if (e.Wedding)
            {
                // The priest and the couple at the front, the crowd in an arc before them.
                Add(sc, spots, me, At(Vec2.Zero), new[] { "act_cutscene_wedding_priest_loop", "act_cutscene_wedding_priest", "act_preacher" }, true, keep);
                Add(sc, spots, me, At(side * -0.9f + face * 1.4f), new[] { "act_cutscene_wedding_male_loop", "act_cutscene_wedding_male", "act_listen_1" }, true, keep);
                Add(sc, spots, me, At(side * 0.9f + face * 1.4f), new[] { "act_cutscene_wedding_female_loop", "act_cutscene_wedding_female", "act_listen_2" }, false, keep);
                for (int i = 0; i < 6; i++)
                {
                    float ang = -1.1f + i * 0.44f;
                    Vec2 off = face * (3.4f * MathF.Cos(ang) + 1.6f) + side * (3.4f * MathF.Sin(ang));
                    Add(sc, spots, me, At(off), new[] { "act_cutscene_wedding_crowd_0" + (1 + i % 5), "act_cheer_" + (1 + i % 4), "act_applaud_1" }, i % 2 == 0);
                }
            }
            else
            {
                Prop(sc, "stone_pile_a", At(face * 1.2f), face);
                Add(sc, spots, me, At(face * 1.2f + side * -1.3f), new[] { "act_main_story_conspirator_kneel_down_1", "act_scared_idle_1" }, e.B != null && !e.B.IsFemale);
                Add(sc, spots, me, At(face * 1.2f + side * 1.3f), new[] { "act_main_story_conspirator_kneel_down_2", "act_main_story_conspirator_kneel_down_1", "act_scared_idle_1" }, false);
                for (int i = 0; i < 5; i++)
                {
                    float ang = -1.0f + i * 0.5f;
                    Vec2 off = face * (3.0f * MathF.Cos(ang) + 2.4f) + side * (3.0f * MathF.Sin(ang));
                    Add(sc, spots, me, At(off), new[] { i % 2 == 0 ? "act_listen_1" : "act_listen_2", "act_scared_idle_1" }, i % 3 != 0);
                }
            }
            if (sc.Cast.Count < 3) { Clear(sc); return false; }
            e.Held = true;
            e.HeldAtHours = CampaignTime.Now.ToHours;
            _now = sc;
            Log.Info($"alive: the {e.Name} at {town.Name} is gathering ({sc.Cast.Count} people, {sc.Props.Count} props): {e.Text}");
            return true;
        }

        private void Add(Scene sc, List<Spot> spots, Agent me, Vec3 place, string[] poses, bool male, Vec3 near = default)
        {
            Spot from = null;
            if (near.IsValid)
                from = spots.Where(x => (x.At - near).Length < 120f && (x.At - place).Length > 12f && AlivePeople.Hidden(x.At))
                    .OrderBy(x => (x.At - near).LengthSquared).FirstOrDefault();
            from = from ?? spots.Where(x => (x.At - place).Length < 160f && (x.At - place).Length > 8f && AlivePeople.Hidden(x.At))
                .OrderBy(x => (x.At - place).LengthSquared).FirstOrDefault();
            if (from == null) return;
            Agent a = AlivePeople.Spawn(Mission, sc.Town, AlivePeople.Kind.Adult, AlivePeople.Ground(Mission, from.At), (place - from.At).AsVec2, male);
            if (a == null) return;
            sc.Cast.Add(a);
            sc.Places.Add((a, place, poses));
            Walk(a, place, 1.5f);
        }

        private void Prop(Scene sc, string prefab, Vec3 at, Vec2 face)
        {
            try
            {
                if (!GameEntity.PrefabExists(prefab)) return;
                MatrixFrame f = MatrixFrame.Identity;
                f.rotation.RotateAboutUp((float)Math.Atan2(-face.x, face.y));
                f.origin = AlivePeople.Ground(Mission, at);
                GameEntity e = GameEntity.Instantiate(Mission.Scene, prefab, f, true);
                if (e != null) sc.Props.Add(e);
            }
            catch (Exception ex) { Log.Info($"alive: town event prop {prefab} not placed: {ex.Message}"); }
        }

        private void Walk(Agent a, Vec3 to, float speed)
        {
            var wp = new WorldPosition(Mission.Scene, AlivePeople.Ground(Mission, to));
            a.SetMaximumSpeedLimit(speed, false);
            a.SetScriptedPosition(ref wp, false);
        }

        private static void Pose(Agent a, string[] actions)
        {
            foreach (string name in actions)
            {
                var act = ActionIndexCache.Create(name);
                if (!MBActionSet.CheckActionAnimationClipExists(a.ActionSet, in act)) continue;
                a.SetActionChannel(0, in act, true, startProgress: KneelClip.StartOf(name));   // (anim_kneel_from)
                return;
            }
        }

        private void Run(Scene sc, Agent me)
        {
            bool near = me != null && (me.Position.AsVec2 - sc.Stand.AsVec2).Length < AttendMetres;
            switch (sc.State)
            {
                case "gathering":
                    foreach (var (a, place, poses) in sc.Places)
                    {
                        if (!a.IsActive() || a.GetCurrentAction(0) != ActionIndexCache.act_none) continue;
                        if ((a.Position.AsVec2 - place.AsVec2).Length > 1.2f) continue;
                        a.DisableScriptedMovement();
                        Vec3 look = sc.Stand + sc.Facing.ToVec3() * 1.5f - a.Position;
                        look.z = 0f;
                        if (look.LengthSquared > 0.1f) a.LookDirection = look.NormalizedCopy();
                        Pose(a, poses);
                    }
                    if (CastThere >= Math.Max(3, sc.Cast.Count * 6 / 10) || _t - sc.Since > 60f)
                    {
                        sc.State = "held";
                        sc.Since = _t;
                        Held++;
                        if (sc.Event.Wedding) WeddingsHeld++; else FuneralsHeld++;
                        Mission.MakeSound(SoundEvent.GetEventIdFromString("event:/mission/ambient/detail/distant_bells"), sc.Stand, false, true, -1, -1);
                        Log.Info($"alive: the {Kind} at {sc.Town.Name} is held ({CastThere} of {sc.Cast.Count} in place, the player {(me != null ? (me.Position.AsVec2 - sc.Stand.AsVec2).Length : -1f):F0} m off)");
                        if (near) InformationManager.DisplayMessage(new InformationMessage(sc.Event.Text));
                    }
                    else if (_t - sc.Since > 150f) Leave(sc, "never gathered");
                    break;
                case "held":
                    if (near)
                    {
                        sc.Near += 0.5f;   // (this runs every half second)
                        if (!sc.Attended && sc.Near >= AttendSeconds) Attend(sc);
                    }
                    if (_t - sc.Since > ScenesSeconds) Leave(sc, "over");
                    break;
                case "leaving":
                    foreach (Agent a in sc.Cast.Where(x => x.IsActive()).ToList())
                        if (AlivePeople.Hidden(a.Position)) a.FadeOut(false, true);
                    foreach (GameEntity p in sc.Props.ToList())
                        if (AlivePeople.Hidden(p.GlobalPosition)) { try { p.Remove(0); } catch (Exception) { } sc.Props.Remove(p); }
                    if (sc.Cast.All(x => !x.IsActive()) && sc.Props.Count == 0) { _now = null; Log.Info($"alive: the {sc.Event.Name} at {sc.Town.Name} is over"); }
                    else if (_t - sc.Since > 40f) { sc.Since = _t; Disperse(sc); }
                    break;
            }
            if (me != null && (me.Position.AsVec2 - sc.Stand.AsVec2).Length > 700f && sc.State != "leaving") Leave(sc, "the player went away");
        }

        /// <summary>The player stood by long enough: the families' regard.</summary>
        private void Attend(Scene sc)
        {
            sc.Attended = true;
            Attended++;
            TownEvent e = sc.Event;
            try
            {
                if (e.Birth)
                {
                    Hero head = e.A?.Clan?.Leader;
                    if (head != null && head != Hero.MainHero) ChangeRelationAction.ApplyPlayerRelation(head, 1, false, false);
                    InformationManager.DisplayMessage(new InformationMessage($"You join the town in wishing {e.A?.Name} and the child well."));
                }
                else if (e.Wedding)
                {
                    foreach (Hero h in new[] { e.A?.Clan?.Leader, e.B?.Clan?.Leader }.Where(x => x != null && x != Hero.MainHero).Distinct())
                        ChangeRelationAction.ApplyPlayerRelation(h, 2, false, false);
                    InformationManager.DisplayMessage(new InformationMessage($"You wish {e.A?.Name} and {e.B?.Name} well: the families will remember it."));
                }
                else
                {
                    Hero heir = e.B ?? e.A?.Clan?.Leader;
                    if (heir != null && heir != Hero.MainHero) ChangeRelationAction.ApplyPlayerRelation(heir, 3, false, false);
                    InformationManager.DisplayMessage(new InformationMessage($"You stand with the mourners of {e.A?.Name}: {(heir != null ? heir.Name.ToString() : "the family")} will not forget it."));
                }
            }
            catch (Exception ex) { Log.Info($"alive: attending the {e.Name} failed: {ex.GetType().Name}: {ex.Message}"); }
            Log.Info($"alive: the player attended the {e.Name} at {sc.Town.Name}");
            Gift(sc);
        }

        /// <summary>(town_events_gifts) 100 denars for the family -- a wedding gift, a gift for the child, an offering for the grave
        /// and the heir -- relation +1 (a wedding) or +2 (the others).</summary>
        private static void Gift(Scene sc)
        {
            if (!BattleSettings.TownEventsGifts || Hero.MainHero.Gold < 100) return;
            TownEvent e = sc.Event;
            Hero to = e.Wedding || e.Birth ? (e.A?.Clan?.Leader ?? e.A) : (e.B ?? e.A?.Clan?.Leader);
            if (to == null || to == Hero.MainHero) return;
            string what = e.Wedding ? "a wedding gift" : e.Birth ? "a gift for the child" : "an offering for the grave and the heir";
            InformationManager.ShowInquiry(new InquiryData(sc.Town.Name.ToString(), $"Give 100 denars as {what}, to {to.Name}?", true, true, "Give", "Not now",
                () =>
                {
                    if (Hero.MainHero.Gold < 100) return;
                    GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, to, 100, false);
                    ChangeRelationAction.ApplyPlayerRelation(to, e.Wedding ? 1 : 2, false, true);
                    Log.Info($"alive: the player gave 100 denars to {to.Name} at the {e.Name} in {sc.Town.Name}");
                }, null));
        }

        private void Leave(Scene sc, string why)
        {
            Log.Info($"alive: the {sc.Event.Name} at {sc.Town.Name} ends -- {why}");
            sc.State = "leaving";
            sc.Since = _t;
            Disperse(sc);
        }

        private void Disperse(Scene sc)
        {
            var spots = AliveSpots.Table(Mission)?.TryGetValue(sc.Town.StringId, out List<Spot> l) == true ? l : null;
            foreach (Agent a in sc.Cast.Where(x => x.IsActive()))
            {
                a.SetActionChannel(0, ActionIndexCache.act_none, true);
                Spot s = spots?.Where(x => AlivePeople.Hidden(x.At) && (x.At - a.Position).Length > 10f).OrderBy(x => (x.At - a.Position).LengthSquared).FirstOrDefault();
                if (s != null) Walk(a, s.At, 1.3f);
            }
        }

        private void Clear(Scene sc)
        {
            foreach (Agent a in sc.Cast) if (a != null && a.IsActive()) { try { a.FadeOut(true, true); } catch (Exception) { } }
            foreach (GameEntity p in sc.Props) { try { p.Remove(0); } catch (Exception) { } }
            sc.Props.Clear();
        }
    }
}
