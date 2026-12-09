using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Incidents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// Native incidents made physical (ALIVE_WORLD 1.5; battle_settings alive_incidents). Native has ~100 written
    /// incidents (IncidentsCampaignBehaviour: leaving or entering a settlement, after an encounter or a battle, waiting,
    /// a siege) that IncidentManager hands to the map screen (MapState.NextIncident); Campaign's tick starts one only
    /// while the map screen is the active state, so in the world none was ever seen. Here the pending incident is taken
    /// from the MapState:
    /// <list type="bullet">
    /// <item>those with a physical form are staged 220-320 m ahead of the player (beyond the 200 m at which anything may
    /// appear in view: 60-100 m ahead was always in view), on the navmesh -- a
    /// broken wagon and its carter, two men in an affair of honour, a wedding party, mourners by a cairn, a storyteller,
    /// a stranger with a job, an old man with riddles, a woman crying, foragers -- and their native options open when the
    /// player walks up to them;</item>
    /// <item>the rest (camp life, illness, fief and money matters) are shown over the world as a native inquiry.</item>
    /// </list>
    /// Either way the choice calls Incident.InvokeOption: native text, effects (gold, traits, morale, relations, renown,
    /// items, troops) and cooldowns stand. A staged one the player rides past is resolved unseen (its cooldown, no
    /// effect) after 8 minutes or 500 m.
    /// </summary>
    public partial class PhysicalIncidents : MissionLogic
    {
        public const float AheadMin = 220f, AheadMax = 320f, MeetMetres = 6f, GiveUpMetres = 700f, GiveUpSeconds = 480f;
        public static PhysicalIncidents Instance => Mission.Current?.GetMissionBehavior<PhysicalIncidents>();
        public static bool Enabled => BattleSettings.AliveIncidents;

        internal enum Form { None, Wagon, Duel, Wedding, Mourners, Storyteller, Stranger, OldMan, Crying, Forager, Deer, Departed, Boar, Gossip }

        internal static readonly Dictionary<string, Form> Forms = new Dictionary<string, Form>
        {
            ["incident_broken_wagon"] = Form.Wagon,
            ["incident_an_affair_of_honor"] = Form.Duel,
            ["incident_wedding_celebration"] = Form.Wedding,
            ["incident_honor_the_slain_foe"] = Form.Mourners,
            ["incident_respect_for_the_slain"] = Form.Mourners,
            ["incident_no_time_to_mourn"] = Form.Mourners,
            ["incident_singing_for_supper"] = Form.Storyteller,
            ["incident_job_offer"] = Form.Stranger,
            ["incident_riddles_on_the_road"] = Form.OldMan,
            ["incident_cries_in_the_mist"] = Form.Crying,
            ["incident_tempting_berries"] = Form.Forager,
            ["incident_apples_from_heaven"] = Form.Forager,
            // alive_incidents_more: the hunting ones (the wildlife's deer and boar) and the rumour about the player.
            ["incident_hunters_paradise"] = Form.Deer,
            ["incident_the_deer_departed"] = Form.Departed,
            ["incident_boar_in_a_thicket"] = Form.Boar,
            ["incident_mad_dog"] = Form.Gossip,
        };

        /// <summary>The physical form of an incident, or false (the added hunting forms only while alive_incidents_more is on).</summary>
        private static bool FormOf(string id, out Form form)
        {
            if (!Forms.TryGetValue(id ?? "", out form)) return false;
            if (form >= Form.Deer && !BattleSettings.AliveIncidentsMore) { form = Form.None; return false; }
            return true;
        }

        private sealed class Staging
        {
            public Incident Incident;
            public Form Form;
            public Vec3 Anchor;
            public List<Agent> Cast = new List<Agent>();
            public List<GameEntity> Props = new List<GameEntity>();
            public string State = "waiting";   // waiting, met, leaving
            public float Since;
        }

        private readonly Queue<Incident> _queue = new Queue<Incident>();
        private Staging _now;
        private Incident _shown;   // the incident whose inquiry is up
        private float _timer, _t, _placeSince = -1f;
        private readonly Random _rng = new Random(17);

        public int Taken { get; private set; }
        public int StagedCount { get; private set; }
        public int ShownOverWorld { get; private set; }
        public int Met { get; private set; }
        public int Resolved { get; private set; }
        public int Ignored { get; private set; }
        public string LastChoice { get; private set; } = "";
        public string State => _now?.State ?? (_shown != null ? "inquiry" : "none");
        public Vec3 Anchor => _now?.Anchor ?? Vec3.Invalid;
        public int CastCount => _now?.Cast.Count(a => a.IsActive()) ?? 0;
        public string Current => (_now?.Incident ?? _shown)?.StringId;
        public bool InquiryUp => _shown != null;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if ((_timer -= dt) > 0f) return;
            _timer = 0.5f;
            try { Update(); }
            catch (Exception e) { Log.Info($"alive: incidents {e.GetType().Name}: {e.Message}\n{e.StackTrace}"); _timer = 5f; }
        }

        protected override void OnEndMission()
        {
            IncidentTalk.Reset();
            if (_now != null) Clear(_now);
            _now = null;
            base.OnEndMission();
        }

        private void Update()
        {
            if (!Enabled && !InWorld) return;
            if (!Enabled)
            {
                // alive_incidents off: only the router's path (what is left goes native's way, to the map screen).
                MapState state = Game.Current?.GameStateManager?.LastOrDefault<MapState>();
                if (state?.NextIncident != null && OfferPending(state.NextIncident)) state.NextIncident = null;
                return;
            }
            // The incident native left for the map screen.
            MapState ms = Game.Current?.GameStateManager?.LastOrDefault<MapState>();
            Incident pending = ms?.NextIncident;
            if (pending != null && OfferPending(pending)) { ms.NextIncident = null; pending = null; }   // incidents_in_world: a lane took it (the prefix did not run)
            if (pending != null)
            {
                ms.NextIncident = null;
                bool busy = _now != null || _shown != null || _queue.Count > 0;   // native: one at a time; its global cooldown starts only at IncidentResolved
                if (!busy && CanInvoke(pending))
                {
                    _queue.Enqueue(pending);
                    Taken++;
                    Log.Info($"alive: incident {pending.StringId} taken from the map screen ({(FormOf(pending.StringId, out Form f) ? f.ToString() : "shown over the world")})");
                }
            }
            Agent me = Mission.MainAgent;
            if (IncidentTalk.On) IncidentTalk.Tick(Mission, me, _t);   // incidents_dialogue (D153): a person speaks it
            if (_now != null) { Run(_now, me); return; }
            if (_shown != null || _queue.Count == 0 || me == null || !Quiet()) return;
            Incident inc = _queue.Peek();
            if (FormOf(inc.StringId, out Form form))
            {
                if (_placeSince < 0f) _placeSince = _t;
                if (Stage(inc, form, me)) { _queue.Dequeue(); _placeSince = -1f; return; }
                if (_t - _placeSince < 10f) return;   // no place out of view yet: shown over the world after 10 s
                Log.Info($"alive: incident {inc.StringId}: no place to stage it -- shown over the world");
                _placeSince = -1f;
            }
            _queue.Dequeue();
            if (CanInvoke(inc)) Show(inc, false);   // native re-checks right before it opens (Campaign.cs); also refreshes the text variables
            else Log.Info($"alive: incident {inc.StringId} no longer applies -- dropped");
        }

        /// <summary>Incident.CanIncidentBeInvoked, guarded: some native conditions assume the map screen and throw in the
        /// world (a NullReferenceException in IncidentsCampaignBehaviour's lambdas, run 20261019_013945).</summary>
        internal static bool CanInvoke(Incident inc)
        {
            bool can;
            try { can = inc != null && inc.CanIncidentBeInvoked(); }   // (also sets the description's variables)
            catch (Exception) { can = false; }
            return can || (inc != null && inc == TestForce);
        }

        /// <summary>Tests: this incident counts as invokable whatever native's conditions say (the test campaign's state
        /// met none of the twelve physical ones, run 20261019_040007).</summary>
        internal static Incident TestForce;

        private static bool Quiet()
        {
            Mission m = Mission.Current;
            if (m?.MainAgent == null || !m.MainAgent.IsActive() || m.Mode == MissionMode.Conversation || m.Mode == MissionMode.Battle) return false;
            if (Campaign.Current.ConversationManager?.IsConversationInProgress == true || Context.OpenWorldCampaignContext.InPlayerFight) return false;
            var menu = Campaign.Current.CurrentMenuContext;
            if (menu != null && !Settlements.SettlementPresence.IsHiddenVisitMenu(menu)) return false;
            return !InformationManager.IsAnyInquiryActive() && !Hero.MainHero.IsPrisoner;
        }

        // ------------------------------------------------------------------ the inquiry (native options)

        private void Show(Incident inc, bool met)
        {
            _shown = inc;
            if (IncidentTalk.On)
            {
                // incidents_dialogue (D153; the user 12-01: no menus but dialogue): spoken by a person, never a popup
                Agent speaker = met ? _now?.Cast.FirstOrDefault(a => a.IsActive() && Happenings.AnimationReady(a)) ?? _now?.Cast.FirstOrDefault(a => a.IsActive()) : null;
                IncidentTalk.Begin(this, inc, speaker, _t);
                if (!met) SpokenOverWorld++;
                return;
            }
            if (!met) ShownOverWorld++;
            var options = new List<InquiryElement>();
            for (int i = 0; i < inc.NumOfOptions; i++)
            {
                string text = inc.GetOptionText(i)?.ToString();
                if (!string.IsNullOrEmpty(text)) options.Add(new InquiryElement(i, text, null));
            }
            MBInformationManager.ShowMultiSelectionInquiry(new MultiSelectionInquiryData(inc.Title?.ToString() ?? "", inc.Description?.ToString() ?? "", options, false, 1, 1,
                "Choose", null, chosen => Choose(chosen.FirstOrDefault()?.Identifier is int i ? i : 0), null), false);
            Log.Info($"alive: incident {inc.StringId} {(met ? "met on the road" : "shown over the world")}: \"{inc.Title}\" ({options.Count} options)");
        }

        /// <summary>The player's choice (tests call it directly): native's InvokeOption, its effects and cooldown.</summary>
        internal void Choose(int index) => Pick(_shown, index, true);

        /// <summary>incidents_dialogue: the choice made in the talk; native's result texts become the speaker's last line.</summary>
        internal List<TextObject> Resolve(Incident inc, int index) => inc != null && inc == _shown ? Pick(inc, index, false) : new List<TextObject>();

        /// <summary>incidents_dialogue: the talk never came about (no speaker could reach the player, or he walked off without a
        /// choice): it happened unseen, native's cooldown, no effect.</summary>
        internal void PassUnseen(Incident inc)
        {
            if (inc == null || inc != _shown) return;
            _shown = null;
            Ignored++;
            try { Campaign.Current.IncidentManager.IncidentResolved(inc); } catch (Exception) { }
            if (_now != null && _now.Incident == inc) Leave(_now);
        }

        public int SpokenOverWorld { get; private set; }

        private List<TextObject> Pick(Incident inc, int index, bool messages)
        {
            if (inc == null) return new List<TextObject>();
            _shown = null;
            try { InformationManager.HideInquiry(); } catch (Exception) { }
            List<TextObject> said;
            try { said = inc.InvokeOption(Math.Max(0, Math.Min(index, inc.NumOfOptions - 1))); }
            catch (Exception e)
            {
                Log.Info($"alive: incident {inc.StringId} option {index} failed: {e.GetType().Name}: {e.Message}");
                said = new List<TextObject>();
                try { Campaign.Current.IncidentManager.IncidentResolved(inc); } catch (Exception) { }   // InvokeOption threw before its own IncidentResolved
            }
            if (messages) foreach (TextObject t in said) InformationManager.DisplayMessage(new InformationMessage(t.ToString()));
            Resolved++;
            LastChoice = $"{inc.StringId}: {inc.GetOptionText(index)}";
            Log.Info($"alive: incident {inc.StringId} resolved -- \"{inc.GetOptionText(index)}\"; {string.Join(" / ", said.Select(x => x.ToString()))}");
            if (_now != null && _now.Incident == inc) Afterwards(_now);
            return said;
        }

        // ------------------------------------------------------------------ the staged ones

        private bool Stage(Incident inc, Form form, Agent me)
        {
            Vec2 heading = me.Velocity.AsVec2.LengthSquared > 1f ? me.Velocity.AsVec2.Normalized() : me.LookDirection.AsVec2.Normalized();
            Vec3 anchor = Vec3.Invalid;
            int offMesh = 0, inView = 0;
            for (int k = 0; k < 24 && !anchor.IsValid; k++)
            {
                float ang = (k % 2 == 0 ? 1f : -1f) * (k / 2) * 0.18f;
                Vec2 dir = new Vec2(heading.x * MathF.Cos(ang) - heading.y * MathF.Sin(ang), heading.x * MathF.Sin(ang) + heading.y * MathF.Cos(ang));
                Vec2 want = me.Position.AsVec2 + dir * (AheadMin + (float)_rng.NextDouble() * (AheadMax - AheadMin));
                // The point itself on the navmesh (a straight navmesh line from a town's gate stopped at its walls: no
                // place was ever found, standalone run 20261019_073838); the player gets there by any way.
                Vec3 got = OnGround(new Vec3(want.x, want.y, 0f));
                if (new WorldPosition(Mission.Scene, got).GetNavMesh() == UIntPtr.Zero) { offMesh++; continue; }
                if (!AlivePeople.Hidden(got)) { inView++; continue; }
                anchor = got;
            }
            if (!anchor.IsValid) { Log.Info($"alive: incident {inc.StringId}: no place ahead yet ({offMesh} off the navmesh, {inView} in view)"); return false; }
            Settlement near = NearestSettlement();
            var s = new Staging { Incident = inc, Form = form, Anchor = anchor, Since = _t };
            Vec2 face = (me.Position - anchor).AsVec2.LengthSquared > 1f ? (me.Position - anchor).AsVec2.Normalized() : new Vec2(0f, 1f);
            Vec2 side = face.RightVec();
            Agent A(AlivePeople.Kind kind, Vec2 off, bool male = false)
            {
                Agent a = AlivePeople.Spawn(Mission, near, kind, OnGround(anchor + off.ToVec3()), face, male);
                if (a != null) { s.Cast.Add(a); a.SetMaximumSpeedLimit(0.01f, false); }
                return a;
            }
            switch (form)
            {
                case Form.Wagon:
                    Prop(s, "bd_cartbroken_a", anchor, face);
                    Prop(s, "bd_sack_a", anchor + (side * 2.2f).ToVec3(), face);
                    Prop(s, "villager_scattered_goods_prop", anchor + (side * -2f + face * 1f).ToVec3(), face);
                    Pose(A(AlivePeople.Kind.Adult, side * 1.4f + face * 0.8f, true), "act_repair", "act_pick_up_from_ground");
                    break;
                case Form.Duel:
                    Agent d1 = A(AlivePeople.Kind.Plain, side * 1.2f, true), d2 = A(AlivePeople.Kind.Plain, side * -1.2f, true);
                    if (d1 != null && d2 != null) { d1.LookDirection = (d2.Position - d1.Position).NormalizedCopy(); d2.LookDirection = -d1.LookDirection; }
                    Pose(d1, "act_argue", "act_argue_2"); Pose(d2, "act_argue_3", "act_argue_2");
                    break;
                case Form.Wedding:
                    Pose(A(AlivePeople.Kind.Adult, Vec2.Zero, true), "act_gossip_2");
                    Pose(A(AlivePeople.Kind.Adult, side * 0.8f), "act_listen_1");
                    for (int i = 0; i < 5; i++) Pose(A(AlivePeople.Kind.Adult, new Vec2(MathF.Cos(i * 1.25f), MathF.Sin(i * 1.25f)) * 4f), "act_cheer_" + (1 + i % 4), "act_applaud_1");
                    break;
                case Form.Mourners:
                    Prop(s, "stone_pile_a", anchor, face);
                    Pose(A(AlivePeople.Kind.Plain, face * 1.5f, true), "act_main_story_conspirator_kneel_down_1", "act_scared_idle_1");
                    Pose(A(AlivePeople.Kind.Plain, face * 1.5f + side * 1.3f, true), "act_listen_1");
                    break;
                case Form.Storyteller:
                    Pose(A(AlivePeople.Kind.Adult, Vec2.Zero, true), "act_gossip_2");
                    break;
                case Form.Stranger:
                    Pose(A(AlivePeople.Kind.Adult, Vec2.Zero, true), "act_listen_1");
                    break;
                case Form.OldMan:
                    Pose(A(AlivePeople.Kind.Adult, Vec2.Zero, true), "act_sit_idle_on_floor_1");
                    break;
                case Form.Crying:
                    Pose(A(AlivePeople.Kind.Adult, Vec2.Zero), "act_scared_idle_1", "act_scared_idle_2");
                    break;
                case Form.Forager:
                    Prop(s, "bd_basket_a", anchor + (side * 0.8f).ToVec3(), face);
                    Pose(A(AlivePeople.Kind.Adult, Vec2.Zero), "act_pick_up_from_ground");
                    break;
                case Form.Deer:
                case Form.Departed:
                case Form.Boar:
                {
                    // The wildlife's own animals, a little way off, and the people who speak of them.
                    Wildlife.WildlifeLogic wl = Wildlife.WildlifeLogic.Instance;
                    if (wl != null) wl.SpawnForTest(form == Form.Boar ? "boar" : "deer", anchor.AsVec2 + face * -14f, form == Form.Deer ? 3 : 1);
                    if (form == Form.Departed)
                    {
                        Pose(A(AlivePeople.Kind.Plain, side * 1.2f, true), "act_main_story_conspirator_kneel_down_1", "act_scared_idle_1");
                        Pose(A(AlivePeople.Kind.Adult, side * -1.2f, true), "act_main_story_conspirator_kneel_down_1", "act_scared_idle_1");
                    }
                    else
                    {
                        Pose(A(AlivePeople.Kind.Plain, Vec2.Zero, true), "act_gossip_2", "act_listen_1");
                        if (form == Form.Deer) Pose(A(AlivePeople.Kind.Adult, side * 1.2f), "act_listen_1");
                    }
                    break;
                }
                case Form.Gossip:
                    Pose(A(AlivePeople.Kind.Adult, Vec2.Zero, true), "act_gossip_2");
                    Pose(A(AlivePeople.Kind.Adult, side * 1.0f), "act_listen_1");
                    break;
            }
            if (s.Cast.Count == 0) { Clear(s); return false; }
            _now = s;
            StagedCount++;
            Log.Info($"alive: incident {inc.StringId} staged as {form}: {s.Cast.Count} people, {s.Props.Count} props, {(anchor - me.Position).Length:F0} m ahead");
            return true;
        }

        private static Settlement NearestSettlement()
        {
            Vec2 at = MobileParty.MainParty.Position.ToVec2();
            return Settlement.All.Where(x => x.IsVillage || x.IsTown).OrderBy(x => (x.Position.ToVec2() - at).LengthSquared).FirstOrDefault();
        }

        /// <summary>The ground under a point (the anchor is 220-320 m ahead: the player's height is no guide to it).</summary>
        private Vec3 OnGround(Vec3 p) => new WorldPosition(Mission.Scene, new Vec3(p.x, p.y, Mission.Scene.GetTerrainHeight(p.AsVec2, true))).GetGroundVec3();

        private void Prop(Staging s, string prefab, Vec3 at, Vec2 face)
        {
            try
            {
                if (!GameEntity.PrefabExists(prefab)) return;
                MatrixFrame f = MatrixFrame.Identity;
                f.rotation.RotateAboutUp((float)Math.Atan2(-face.x, face.y) + (float)_rng.NextDouble() * 0.6f);
                f.origin = OnGround(at);
                GameEntity e = GameEntity.Instantiate(Mission.Scene, prefab, f, true);
                if (e != null) s.Props.Add(e);
            }
            catch (Exception e) { Log.Info($"alive: incident prop {prefab} not placed: {e.Message}"); }
        }

        /// <summary>The first of these actions the agent's action set has a clip for, looped.</summary>
        private static void Pose(Agent a, params string[] actions)
        {
            if (a == null) return;
            foreach (string name in actions)
            {
                var act = ActionIndexCache.Create(name);
                if (!MBActionSet.CheckActionAnimationClipExists(a.ActionSet, in act)) continue;
                a.SetActionChannel(0, in act, true, startProgress: KneelClip.StartOf(name));   // (anim_kneel_from)
                return;
            }
        }

        private void Run(Staging s, Agent me)
        {
            switch (s.State)
            {
                case "waiting":
                    if (me != null && (me.Position.AsVec2 - s.Anchor.AsVec2).Length < MeetMetres + 1.5f && Quiet())
                    {
                        s.State = "met";
                        s.Since = _t;
                        Met++;
                        foreach (Agent a in s.Cast.Where(x => x.IsActive())) { Vec3 d = me.Position - a.Position; d.z = 0f; if (d.LengthSquared > 0.1f) a.LookDirection = d.NormalizedCopy(); }
                        if (CanInvoke(s.Incident)) Show(s.Incident, true);
                        else { Log.Info($"alive: incident {s.Incident.StringId} no longer applies -- the people move on"); Leave(s); }
                    }
                    else if (_t - s.Since > GiveUpSeconds || (me != null && (me.Position - s.Anchor).Length > GiveUpMetres))
                    {
                        // Ridden past: it happened, unseen -- native's cooldown, no effect.
                        Ignored++;
                        try { Campaign.Current.IncidentManager.IncidentResolved(s.Incident); } catch (Exception) { }
                        Log.Info($"alive: incident {s.Incident.StringId} passed by -- resolved unseen");
                        Leave(s);
                    }
                    break;
                case "met":
                    if (_shown == null && _t - s.Since > 2f) Afterwards(s);   // (the inquiry closed some other way)
                    break;
                case "leaving":
                    foreach (Agent a in s.Cast.Where(x => x.IsActive()).ToList()) if (AlivePeople.Hidden(a.Position)) a.FadeOut(false, true);
                    foreach (GameEntity p in s.Props.ToList()) if (AlivePeople.Hidden(p.GlobalPosition)) { try { p.Remove(0); } catch (Exception) { } s.Props.Remove(p); }
                    if (s.Cast.All(x => !x.IsActive()) && s.Props.Count == 0) { _now = null; Log.Info($"alive: incident {s.Incident.StringId}'s people gone"); }
                    else if (_t - s.Since > 30f) { s.Since = _t; Walk(s); }
                    break;
            }
        }

        private void Afterwards(Staging s)
        {
            if (s.State == "leaving") return;
            if (s.Form == Form.Wedding) foreach (Agent a in s.Cast) Pose(a, "act_cheer_" + (1 + _rng.Next(4)), "act_applaud_1");
            Leave(s);
        }

        private void Leave(Staging s)
        {
            s.State = "leaving";
            s.Since = _t;
            Walk(s);
        }

        /// <summary>The cast goes on its way: 80 m on along the way the player came from, out of his sight.</summary>
        private void Walk(Staging s)
        {
            Agent me = Mission.MainAgent;
            foreach (Agent a in s.Cast.Where(x => x.IsActive()))
            {
                a.SetActionChannel(0, ActionIndexCache.act_none, true);
                Vec2 away = me != null && (a.Position - me.Position).AsVec2.LengthSquared > 1f ? (a.Position - me.Position).AsVec2.Normalized() : new Vec2(0f, 1f);
                var from = new WorldPosition(Mission.Scene, a.Position);
                Vec3 to = Mission.Scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref from, a.Position.AsVec2 + away * 80f);
                var wp = new WorldPosition(Mission.Scene, to.IsValid ? to : a.Position);
                a.SetMaximumSpeedLimit(1.3f, false);
                a.SetScriptedPosition(ref wp, false);
            }
        }

        private void Clear(Staging s)
        {
            foreach (Agent a in s.Cast) if (a.IsActive()) { try { a.FadeOut(true, true); } catch (Exception) { } }
            foreach (GameEntity p in s.Props) { try { p.Remove(0); } catch (Exception) { } }
            s.Props.Clear();
        }
    }
}
