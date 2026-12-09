using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Election;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>A realm's news to be read out in its towns (ALIVE_WORLD 9.2).</summary>
    internal sealed class Proclamation
    {
        public Kingdom Kingdom;
        public string Text;
        public CampaignTime At;
        public readonly HashSet<string> ReadIn = new HashSet<string>();
    }

    /// <summary>
    /// The realm's news for the criers (ALIVE_WORLD 9.2): the native events behind it -- a war declared, a peace made, a
    /// kingdom decision concluded, a new ruling clan -- become proclamations for every town of the realms involved,
    /// read out once in each within a week. (Not saved: news a week old is no news. Where Gameplay/Knowledge is built,
    /// its realm facts can feed <see cref="Add"/> the same way, and <see cref="Crier.Heard"/> hands what the player
    /// heard back to it.)
    /// </summary>
    public class ProclamationsBehavior : CampaignBehaviorBase
    {
        public const float DaysValid = 7f;
        internal static readonly List<Proclamation> Pending = new List<Proclamation>();

        /// <summary>One per campaign: last game's news is no news.</summary>
        public ProclamationsBehavior() { Pending.Clear(); }

        public override void RegisterEvents()
        {
            CampaignEvents.WarDeclared.AddNonSerializedListener(this, OnWar);
            CampaignEvents.MakePeace.AddNonSerializedListener(this, OnPeace);
            CampaignEvents.KingdomDecisionConcluded.AddNonSerializedListener(this, OnDecision);
            CampaignEvents.RulingClanChanged.AddNonSerializedListener(this, OnRuler);
            CampaignEvents.KingdomCreatedEvent.AddNonSerializedListener(this, OnCreated);
            CampaignEvents.OnClanChangedKingdomEvent.AddNonSerializedListener(this, OnClanChangedKingdom);
            CampaignEvents.OnSettlementOwnerChangedEvent.AddNonSerializedListener(this, OnSettlementOwnerChanged);
            CampaignEvents.OnGivenBirthEvent.AddNonSerializedListener(this, OnBirth);
            // crier_treaties (compat workstream 8, Diplomacy D1): alliances, calls to arms and trade pacts are cried too (native
            // events: they happen with or without Diplomacy; its non-aggression pacts come through Compat.Diplomacy.DiplomacyCompat).
            CampaignEvents.OnAllianceStartedEvent.AddNonSerializedListener(this, (a, b) => Treaty(Compat.Diplomacy.DiplomacyRules.Treaty.AllianceMade, a, b, null));
            CampaignEvents.OnAllianceEndedEvent.AddNonSerializedListener(this, (a, b) => Treaty(Compat.Diplomacy.DiplomacyRules.Treaty.AllianceEnded, a, b, null));
            CampaignEvents.OnCallToWarAgreementStartedEvent.AddNonSerializedListener(this, (caller, called, against) =>
            {
                if (!BattleSettings.CrierTreaties || called == null || caller == null) return;
                Add(called, Compat.Diplomacy.DiplomacyRules.Cry(Compat.Diplomacy.DiplomacyRules.Treaty.CallToArms, Ruler(called), caller.Name.ToString(), against?.Name?.ToString()));
            });
            CampaignEvents.OnTradeAgreementSignedEvent.AddNonSerializedListener(this, (a, b) => Treaty(Compat.Diplomacy.DiplomacyRules.Treaty.TradePact, a, b, null));
        }

        /// <summary>crier_treaties: a treaty between two realms, cried in the towns of both.</summary>
        internal static void Treaty(Compat.Diplomacy.DiplomacyRules.Treaty t, Kingdom a, Kingdom b, Kingdom third)
        {
            if (!BattleSettings.CrierTreaties || a == null || b == null) return;
            Add(a, Compat.Diplomacy.DiplomacyRules.Cry(t, Ruler(a), b.Name.ToString(), third?.Name?.ToString()));
            Add(b, Compat.Diplomacy.DiplomacyRules.Cry(t, Ruler(b), a.Name.ToString(), third?.Name?.ToString()));
        }

        public override void SyncData(IDataStore dataStore) { }

        private static string Ruler(Kingdom k) =>
            k.Leader != null ? $"{k.Leader.Name}, {(k.Leader.IsFemale ? "Queen" : "King")} of {k.Name}," : $"the council of {k.Name}";

        private void OnWar(IFaction a, IFaction b, DeclareWarAction.DeclareWarDetail detail)
        {
            if (a is Kingdom ka) Add(ka, $"{Ruler(ka)} declares that the realm is at war with {b.Name}! Let every man look to his arms.");
            if (b is Kingdom kb) Add(kb, $"{Ruler(kb)} makes it known that {a.Name} has made war upon the realm! Let every man look to his arms.");
        }

        private void OnPeace(IFaction a, IFaction b, MakePeaceAction.MakePeaceDetail detail)
        {
            if (a is Kingdom ka) Add(ka, $"{Ruler(ka)} proclaims peace with {b.Name}. The roads are open again.");
            if (b is Kingdom kb) Add(kb, $"{Ruler(kb)} proclaims peace with {a.Name}. The roads are open again.");
        }

        private void OnDecision(KingdomDecision decision, DecisionOutcome outcome, bool playerInvolved)
        {
            if (decision?.Kingdom == null) return;
            if (decision is DeclareWarDecision || decision is MakePeaceKingdomDecision) return;   // WarDeclared / MakePeace cry those
            string what;
            try { what = decision.GetChosenOutcomeText(outcome, KingdomDecision.SupportStatus.Equal, true)?.ToString(); }
            catch (Exception) { what = null; }
            if (string.IsNullOrEmpty(what)) what = decision.GetGeneralTitle()?.ToString() ?? "a matter of the realm";
            Add(decision.Kingdom, $"By the decision of the council of {decision.Kingdom.Name}: {what}");
        }

        private void OnRuler(Kingdom k, Clan clan)
        {
            if (clan?.Leader != null) Add(k, $"{clan.Leader.Name} of {clan.Name} now rules {k.Name}! Long may {(clan.Leader.IsFemale ? "she" : "he")} reign!");
        }

        private void OnCreated(Kingdom k)
        {
            if (k?.Leader != null) Add(k, $"A new realm is raised: {k.Leader.Name} of {k.Leader.Clan?.Name} is proclaimed ruler of {k.Name}!");
        }

        private void OnClanChangedKingdom(Clan clan, Kingdom oldKingdom, Kingdom newKingdom, ChangeKingdomAction.ChangeKingdomActionDetail detail, bool showNotification)
        {
            if (newKingdom == null || clan?.Leader == null || clan == newKingdom.RulingClan) return;
            if (detail == ChangeKingdomAction.ChangeKingdomActionDetail.JoinKingdom || detail == ChangeKingdomAction.ChangeKingdomActionDetail.JoinKingdomByDefection ||
                detail == ChangeKingdomAction.ChangeKingdomActionDetail.JoinAsMercenary)
                Add(newKingdom, $"{clan.Leader.Name} of {clan.Name} has sworn to {newKingdom.Name}{(oldKingdom != null ? $", leaving {oldKingdom.Name}" : "")}.");
        }

        /// <summary>A lord's child is born (ALIVE_WORLD 9.6): the crier cries it in the realm's towns (crier_news).</summary>
        private void OnBirth(Hero mother, List<Hero> aliveChildren, int stillborn)
        {
            if (!BattleSettings.CrierNews || mother == null || mother == Hero.MainHero || aliveChildren == null || aliveChildren.Count == 0) return;
            Kingdom k = mother.Clan?.Kingdom;
            if (k == null || mother.Clan == Clan.PlayerClan || !(mother.IsLord)) return;
            Hero child = aliveChildren[0];
            Add(k, $"Good news for {k.Name}: {mother.Name} of {mother.Clan.Name} has given birth to a {(child.IsFemale ? "daughter" : "son")}! Ring the bells!");
        }

        // (crier_news: more of what the realm tells its towns)

        private void OnSettlementOwnerChanged(Settlement s, bool openToClaim, Hero newOwner, Hero oldOwner, Hero capturer, ChangeOwnerOfSettlementAction.ChangeOwnerOfSettlementDetail detail)
        {
            if (!BattleSettings.CrierNews || s == null || !(s.IsTown || s.IsCastle) || newOwner == null ||
                detail == ChangeOwnerOfSettlementAction.ChangeOwnerOfSettlementDetail.ByKingDecision) return;   // (the council's decision cries the award)
            Kingdom to = newOwner.Clan?.Kingdom, from = oldOwner?.Clan?.Kingdom;
            string who = $"{newOwner.Name} of {newOwner.Clan?.Name}";
            if (to != null) Add(to, from != null && from != to ? $"{s.Name} has fallen to the arms of {to.Name}: {who} holds it now!" : $"{who} now holds {s.Name}.");
            if (from != null && from != to) Add(from, $"{s.Name} is lost to {to?.Name.ToString() ?? "its enemies"}. Take heart: it will be won back.");
        }

        internal static void Add(Kingdom k, string text)
        {
            if (k == null || k.IsEliminated) return;
            Pending.RemoveAll(x => x.At.ElapsedDaysUntilNow > DaysValid);
            var p = new Proclamation { Kingdom = k, Text = text, At = CampaignTime.Now };
            Pending.Add(p);
            Log.Info($"alive: a proclamation for {k.Name}'s towns -- \"{text}\"");
        }
    }

    /// <summary>
    /// The town crier (ALIVE_WORLD 9.2; battle_settings alive_events): when a proclamation is due in a town within
    /// 350 m of the player, at the next reading hour (08:00, 12:00 or 17:00), one of the town's men walks from out of
    /// sight to its preaching spot (the native sp_notable_preaching_with_listeners set: its instructor's place, its
    /// listeners' places), rings the bell, and reads it in the native preacher's pose with a book in hand; a few townsfolk
    /// gather on the listeners' spots. Within 40 m the player hears it. Then they walk off and fade unseen.
    /// </summary>
    public class Crier : MissionLogic
    {
        public const float NearMetres = 350f, HearMetres = 40f, ReadSeconds = 18f;
        private static readonly float[] Hours = { 8f, 12f, 17f };

        public static Crier Instance => Mission.Current?.GetMissionBehavior<Crier>();
        public static bool Enabled => BattleSettings.AliveEvents;
        /// <summary>Tests: read at once, not at the next reading hour.</summary>
        public static bool TestNow;
        /// <summary>Who heard what where (the town, the text): for Gameplay/Knowledge where it is built.</summary>
        public static event Action<string, string> Heard;
        /// <summary>When the proclamation the crier is reading was made (the fact it came from is matched by this time).</summary>
        public static CampaignTime HeardMadeAt { get; private set; }

        private sealed class Reading
        {
            public Proclamation Proclamation;
            public Settlement Town;
            public Vec3 Stand;
            public Vec2 Facing;
            public List<Vec3> Listen = new List<Vec3>();
            public Agent CrierAgent;
            public List<Agent> Listeners = new List<Agent>();
            public string State = "coming";   // coming, reading, leaving
            public float Since, LineAt;
            public int Line;
            public bool PlayerHeard;
            public string[] Lines;
        }

        private Reading _now;
        private float _timer, _t;
        private readonly Random _rng = new Random(5);

        public int Readings { get; private set; }
        public int HeardCount { get; private set; }
        public string LastHeard { get; private set; } = "";
        public int FadedInView { get; private set; }
        public string State => _now?.State ?? "none";
        public Agent CrierAgent => _now?.CrierAgent;
        public Vec3 Stand => _now?.Stand ?? Vec3.Invalid;
        public int ListenersThere => _now?.Listeners.Count(a => a.IsActive() && _now.Listen.Any(l => (l.AsVec2 - a.Position.AsVec2).Length < 2f)) ?? 0;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if ((_timer -= dt) > 0f) return;
            _timer = 0.5f;
            try { Update(); }
            catch (Exception e) { Log.Info($"alive: crier {e.GetType().Name}: {e.Message}\n{e.StackTrace}"); _timer = 5f; }
        }

        protected override void OnEndMission()
        {
            if (_now != null) foreach (Agent a in All(_now)) if (a != null && a.IsActive()) a.FadeOut(true, true);
            _now = null;
            base.OnEndMission();
        }

        private static IEnumerable<Agent> All(Reading r) => new[] { r.CrierAgent }.Concat(r.Listeners);

        private void Update()
        {
            Agent me = Mission.MainAgent;
            if (_now != null) { Run(_now, me); return; }
            if (!Enabled || me == null || Context.OpenWorldCampaignContext.InPlayerFight) return;
            var table = AliveSpots.Table(Mission);
            if (table == null) return;
            float h = WorkCalendar.Hour;
            if (!TestNow && !Hours.Any(x => h >= x && h < x + 0.5f)) return;
            ProclamationsBehavior.Pending.RemoveAll(x => x.At.ElapsedDaysUntilNow > ProclamationsBehavior.DaysValid);
            foreach (Proclamation p in ProclamationsBehavior.Pending)
            {
                foreach (Settlement town in p.Kingdom.Settlements.Where(s => s.IsTown && !s.IsUnderSiege && !p.ReadIn.Contains(s.StringId)))
                {
                    if (!table.TryGetValue(town.StringId, out List<Spot> spots)) continue;
                    var (centre, reach) = AliveSpots.Of(town.StringId, spots);
                    if ((centre - me.Position.AsVec2).Length - reach > NearMetres) continue;
                    if (Begin(p, town, spots, me)) return;
                }
            }
        }

        /// <summary>The preaching set nearest the player (its instructor's spot and the listeners within 12 m), or, in a
        /// town without one, the spot nearest its centre with a ring of listeners.</summary>
        private bool Begin(Proclamation p, Settlement town, List<Spot> spots, Agent me)
        {
            var r = new Reading { Proclamation = p, Town = town, Since = _t };
            Spot stand = spots.Where(s => s.Set == "sp_notable_preaching_with_listeners" && s.Name == "sp_npc_instructor")
                .OrderBy(s => (s.At - me.Position).LengthSquared).FirstOrDefault();
            if (stand != null)
            {
                r.Stand = stand.At;
                r.Facing = stand.Facing;
                r.Listen = spots.Where(s => s.Set == stand.Set && s.Name == "sp_npc_listener" && (s.At - stand.At).Length < 12f).Select(s => s.At).Take(6).ToList();
            }
            else
            {
                var (centre, _) = AliveSpots.Of(town.StringId, spots);
                Spot c = spots.OrderBy(s => (s.At.AsVec2 - centre).LengthSquared).First();
                r.Stand = c.At;
                r.Facing = c.Facing;
                for (int i = 0; i < 5; i++) r.Listen.Add(AlivePeople.Ground(Mission, c.At + (Vec2.FromRotation(i * 0.6f - 1.2f) * 4f).ToVec3()));
            }
            Vec3 from = From(spots, r.Stand, me);
            if (!from.IsValid) return false;
            r.CrierAgent = AlivePeople.Spawn(Mission, town, AlivePeople.Kind.Adult, AlivePeople.Ground(Mission, from), (r.Stand - from).AsVec2, male: true);
            if (r.CrierAgent == null) return false;
            Walk(r.CrierAgent, r.Stand, 1.6f);
            foreach (Vec3 l in r.Listen.Take(2 + _rng.Next(Math.Max(1, r.Listen.Count - 1))))
            {
                Vec3 lf = From(spots, l, me);
                if (!lf.IsValid) continue;
                Agent a = AlivePeople.Spawn(Mission, town, AlivePeople.Kind.Adult, AlivePeople.Ground(Mission, lf), (l - lf).AsVec2);
                if (a == null) continue;
                r.Listeners.Add(a);
                Walk(a, l, 1.5f);
            }
            r.Lines = new[] { "Hear ye! Hear ye!", p.Text, $"So it is proclaimed in {town.Name}." };
            _now = r;
            Log.Info($"alive: the crier of {town.Name} comes to read \"{p.Text}\" ({r.Listeners.Count} gathering)");
            return true;
        }

        /// <summary>A spot of the town within 150 m of there, out of the player's sight, the nearest; else Invalid.</summary>
        private static Vec3 From(List<Spot> spots, Vec3 there, Agent me)
        {
            Spot s = spots.Where(x => (x.At - there).Length < 150f && (x.At - there).Length > 8f && AlivePeople.Hidden(x.At))
                .OrderBy(x => (x.At - there).LengthSquared).FirstOrDefault();
            return s?.At ?? Vec3.Invalid;
        }

        private void Walk(Agent a, Vec3 to, float speed)
        {
            var wp = new WorldPosition(Mission.Scene, AlivePeople.Ground(Mission, to));
            a.SetMaximumSpeedLimit(speed, false);
            a.SetScriptedPosition(ref wp, false);
        }

        private void Run(Reading r, Agent me)
        {
            Agent c = r.CrierAgent;
            if ((c == null || !c.IsActive()) && r.State != "leaving") { End(r, "the crier is gone"); return; }
            bool near = c != null && me != null && (me.Position - c.Position).Length < HearMetres;
            switch (r.State)
            {
                case "coming":
                    foreach (Agent a in r.Listeners.Where(x => x.IsActive()))
                    {
                        if ((a.Position.AsVec2 - r.Stand.AsVec2).Length < 6f && a.GetCurrentAction(0) == ActionIndexCache.act_none)
                        {
                            a.LookDirection = (r.Stand - a.Position).NormalizedCopy();
                            Pose(a, _rng.Next(2) == 0 ? "act_listen_1" : "act_listen_2");
                        }
                    }
                    if ((c.Position.AsVec2 - r.Stand.AsVec2).Length < 1.5f)
                    {
                        c.DisableScriptedMovement();
                        Vec3 crowd = r.Listen.Count > 0 ? r.Listen.Aggregate(Vec3.Zero, (s, x) => s + x) * (1f / r.Listen.Count) : r.Stand + r.Facing.ToVec3();
                        Vec3 look = crowd - c.Position;
                        c.LookDirection = look.LengthSquared > 0.1f ? look.NormalizedCopy() : r.Facing.ToVec3();
                        Pose(c, "act_preacher");
                        if (GameEntity.PrefabExists("schoolbook")) c.AddSynchedPrefabComponentToBone("schoolbook", c.Monster.OffHandItemBoneIndex);
                        Mission.MakeSound(SoundEvent.GetEventIdFromString("event:/mission/ambient/detail/distant_bells"), c.Position, false, true, -1, -1);
                        r.State = "reading";
                        r.Since = r.LineAt = _t;
                        r.Line = 0;
                        Readings++;
                        Log.Info($"alive: the crier of {r.Town.Name} reads ({ListenersThere} listening, the player {(me != null ? (me.Position - c.Position).Length : -1f):F0} m off)");
                    }
                    else if (_t - r.Since > 120f) End(r, "the crier never reached his place");
                    break;
                case "reading":
                    if (r.Line < r.Lines.Length && _t >= r.LineAt)
                    {
                        if (near)
                        {
                            MBInformationManager.AddQuickInformation(new TextObject("{=!}" + r.Lines[r.Line]), 2000, r.CrierAgent.Character);
                            InformationManager.DisplayMessage(new InformationMessage($"The crier: {r.Lines[r.Line]}"));
                            if (r.Line == 1 && !r.PlayerHeard)
                            {
                                r.PlayerHeard = true;
                                HeardCount++;
                                LastHeard = $"{r.Town.Name}: {r.Proclamation.Text}";
                                Log.Info($"alive: the player heard it from the town crier at {r.Town.Name}: \"{r.Proclamation.Text}\"");
                                HeardMadeAt = r.Proclamation.At;
                                try { Heard?.Invoke(r.Town.StringId, r.Proclamation.Text); } catch (Exception) { }
                                Learn(r.Town, r.Proclamation.Text);
                            }
                        }
                        r.Line++;
                        r.LineAt = _t + ReadSeconds / r.Lines.Length;
                    }
                    if (_t - r.Since > ReadSeconds) Finish(r);
                    break;
                case "leaving":
                    foreach (Agent a in All(r).Where(x => x != null && x.IsActive()).ToList())
                    {
                        if (AlivePeople.Hidden(a.Position)) { a.FadeOut(false, true); if (a == r.CrierAgent) r.CrierAgent = null; else r.Listeners.Remove(a); }
                    }
                    if ((r.CrierAgent == null || !r.CrierAgent.IsActive()) && r.Listeners.All(x => !x.IsActive())) { _now = null; Log.Info($"alive: the crier of {r.Town.Name} and his listeners gone"); }
                    else if (_t - r.Since > 30f) { r.Since = _t; Off(r); }
                    break;
            }
            if (me != null && (me.Position - r.Stand).Length > 600f && r.State != "leaving") End(r, "the player went away");
        }

        /// <summary>What the player heard from the crier is something he knows, with its source (crier_news; the Knowledge
        /// layer's own catch-up skips it): it can be told on in a tavern and asked about.</summary>
        private static void Learn(Settlement town, string text)
        {
            if (!BattleSettings.CrierNews || !Knowledge.KnowledgeBehavior.Active || Knowledge.PlayerNews.CrierMatched) return;   // (a held-back fact of this reading is known now)
            Knowledge.KnowledgeBehavior k = Knowledge.KnowledgeBehavior.Instance;
            if (k == null || k.Facts.Any(x => x.PlayerKnows && x.Text == text)) return;   // (heard already, in another town)
            Vec2 at = town.Position.ToVec2();
            var f = new Knowledge.Fact { Kind = Knowledge.FactKind.Kingdom, Importance = Knowledge.Importance.Realm, Truth = Knowledge.Truth.True, Text = text, Settlement = town.StringId, X = at.x, Y = at.y };
            k.AddPrivate(f);
            k.PlayerLearn(f, "the town crier at " + town.Name);
        }

        private void Pose(Agent a, string action)
        {
            var act = ActionIndexCache.Create(action);
            if (MBActionSet.CheckActionAnimationClipExists(a.ActionSet, in act)) a.SetActionChannel(0, in act, true);
        }

        private void Finish(Reading r)
        {
            r.Proclamation.ReadIn.Add(r.Town.StringId);
            r.State = "leaving";
            r.Since = _t;
            Off(r);
        }

        private void Off(Reading r)
        {
            var spots = AliveSpots.Table(Mission)?.TryGetValue(r.Town.StringId, out List<Spot> l) == true ? l : null;
            foreach (Agent a in All(r).Where(x => x != null && x.IsActive()))
            {
                a.SetActionChannel(0, ActionIndexCache.act_none, true);
                Spot s = spots?.Where(x => AlivePeople.Hidden(x.At) && (x.At - a.Position).Length > 10f).OrderBy(x => (x.At - a.Position).LengthSquared).FirstOrDefault();
                if (s != null) Walk(a, s.At, 1.3f);
            }
        }

        private void End(Reading r, string why)
        {
            Log.Info($"alive: the reading at {r.Town.Name} ends -- {why}");
            r.State = "leaving";
            r.Since = _t;
            Off(r);
        }
    }
}
