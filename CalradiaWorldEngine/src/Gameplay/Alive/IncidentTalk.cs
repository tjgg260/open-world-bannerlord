using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Logic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Incidents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// incidents_dialogue (D153; R-147 addendum; tools/design/INCIDENTS_IN_WORLD.md "The dialogue bridge"). The user, 12-01:
    /// no menus except dialogue. A native incident PhysicalIncidents would have shown as a popup over the world is spoken by
    /// a person instead:
    /// <list type="bullet">
    /// <item>a staged one (the broken wagon, the mourners...): the first of its people speaks when you walk up;</item>
    /// <item>the rest: one of your own men (camp, food, sickness, the march, after a battle) or a local of the nearest place
    /// (the rest) comes after you from behind, out of view, and catches you up; riding, they wait by the way ahead
    /// (Logic/IncidentTalkRules).</item>
    /// </list>
    /// The talk is native's own: its description after a hail, its choices as your lines (with native's hint of their
    /// effects), and what the choice did as their last line. Incident.InvokeOption runs as before (effects, cooldowns). A
    /// talk left without a choice can be taken up again for a while; a speaker who can't reach you lets it pass unseen
    /// (native's cooldown, no effect). Nothing here runs with the switch off.
    /// </summary>
    public static class IncidentTalk
    {
        public static bool On => BattleSettings.IncidentsDialogue;

        private sealed class Live
        {
            public Incident Incident;
            public IncidentTalkRules.Speaker Who;
            public IncidentTalkRules.Approach Approach;
            public Agent Speaker;
            public bool Spawned, Chosen, Talked, Staged;
            public bool HasOpening;
            public IncidentOpenings.Opening Opening;   // its spoken words and who says them (Logic/IncidentOpenings)
            public string Phase = "placing";   // placing, coming, waiting, talking, idle, leaving, done
            public float Since, PhaseSince;
        }

        private static Live _live;
        private static PhysicalIncidents _owner;
        private static float _now;   // PhysicalIncidents' clock, as of the last tick
        private static readonly Random Rng = new Random(23);

        public static int Spoken, Chosen, PassedUnseen, SpeakersSpawned;
        public static string LastLine = "";

        public static bool Busy => _live != null && _live.Phase != "done";
        public static Agent SpeakerNow => _live?.Speaker;

        /// <summary>PhysicalIncidents.Show with the switch on: the incident is to be spoken. <paramref name="staged"/>: a cast
        /// agent of a staged form the player has just walked up to (null: someone comes to the player).</summary>
        internal static void Begin(PhysicalIncidents owner, Incident inc, Agent staged, float now)
        {
            _owner = owner;
            _now = now;
            float speed = owner?.Mission?.MainAgent != null ? (owner.Mission.MainAgent.MountAgent ?? owner.Mission.MainAgent).Velocity.AsVec2.Length : 0f;
            bool hasOpening = IncidentOpenings.TryGet(inc.StringId, out IncidentOpenings.Opening opening);
            _live = new Live
            {
                Incident = inc,
                Who = IncidentTalkRules.SpeakerOf(inc.TypeId, t => inc.Trigger != null && inc.Trigger.HasTrigger(t)),
                HasOpening = hasOpening,
                Opening = opening,
                Approach = IncidentTalkRules.ApproachFor(speed),
                Since = now,
                PhaseSince = now,
            };
            if (_live.HasOpening) _live.Who = _live.Opening.Speaker == IncidentOpenings.Who.OwnMan ? IncidentTalkRules.Speaker.OwnMan : IncidentTalkRules.Speaker.Local;
            if (staged != null)
            {
                _live.Speaker = staged;
                _live.Staged = true;
                _live.Who = IncidentTalkRules.Speaker.Local;
                _live.Phase = "coming";   // he is beside the player already: the talk opens on the next tick
            }
            Log.Info($"alive: incident {inc.StringId} to be spoken by {(staged != null ? "its staged people" : _live.Who == IncidentTalkRules.Speaker.OwnMan ? "one of your men" : "a local")} ({_live.Approach})");
        }

        /// <summary>From PhysicalIncidents.Update (every half second): place, bring, talk, wait, leave.</summary>
        internal static void Tick(Mission m, Agent me, float now)
        {
            _now = now;
            Live l = _live;
            if (l == null || m == null) return;
            if (l.Phase == "done") { _live = null; return; }
            float inPhase = now - l.PhaseSince;
            switch (l.Phase)
            {
                case "placing":
                    if (me == null) return;
                    if (Place(m, me, l)) { Set(l, "coming", now); return; }
                    if (inPhase > 20f) PassUnseen(l, "no hidden place to bring a speaker from");
                    return;
                case "coming":
                    if (l.Speaker == null || !l.Speaker.IsActive()) { PassUnseen(l, "the speaker is gone"); return; }
                    if (me == null) return;
                    float d = (me.Position.AsVec2 - l.Speaker.Position.AsVec2).Length;
                    // (a staged one's people: the player has just walked up to them, PhysicalIncidents' meet; they don't move)
                    if (l.Staged || d <= IncidentTalkRules.MeetMetres + 1.5f || (l.Talked && d <= IncidentTalkRules.MeetMetres + 3f))
                    {
                        if (TryTalk(m, l)) Set(l, "talking", now);
                        return;
                    }
                    if (IncidentTalkRules.GiveUp(d, now - l.Since)) { PassUnseen(l, $"the speaker could not reach you ({d:F0} m, {now - l.Since:F0} s)"); return; }
                    // after the player (behind), or towards him once he is near (waiting ahead)
                    if (l.Approach == IncidentTalkRules.Approach.Behind || d < 18f || !l.Spawned) Follow(m, l.Speaker, me);
                    return;
                case "talking":
                    if (!(Campaign.Current?.ConversationManager?.IsConversationInProgress ?? false))
                    {
                        if (l.Chosen) Leave(m, l, now);
                        else Set(l, "idle", now);   // left without a choice: he waits to be spoken to again
                    }
                    return;
                case "idle":
                    if (inPhase > IncidentTalkRules.WaitAfterSeconds || l.Speaker == null || !l.Speaker.IsActive()) PassUnseen(l, "the player walked off without a choice");
                    return;
                case "leaving":
                    if (!l.Spawned || l.Speaker == null || !l.Speaker.IsActive()) { l.Phase = "done"; return; }
                    if (AlivePeople.Hidden(l.Speaker.Position) || inPhase > 60f)
                    {
                        try { l.Speaker.FadeOut(false, true); } catch (Exception) { }
                        l.Phase = "done";
                    }
                    return;
            }
        }

        private static void Set(Live l, string phase, float now) { l.Phase = phase; l.PhaseSince = now; }

        // ---------------- the speaker ----------------

        /// <summary>A speaker for an incident with no staged people: one of your men already walking with you, or one brought
        /// from out of view (behind you on foot, ahead of you riding).</summary>
        private static bool Place(Mission m, Agent me, Live l)
        {
            if (l.Who == IncidentTalkRules.Speaker.OwnMan)
            {
                Agent mine = m.Agents.Where(a => a != me && a.IsHuman && a.IsActive() && !a.IsFemale && a.Team == me.Team && a.MountAgent == null
                                                && !(a.Character is CharacterObject c && c.IsHero) && (a.Position.AsVec2 - me.Position.AsVec2).Length < 80f)
                                     .OrderBy(a => (a.Position.AsVec2 - me.Position.AsVec2).LengthSquared).FirstOrDefault();
                if (mine != null) { l.Speaker = mine; l.Spawned = false; return true; }
            }
            Vec2 heading = me.Velocity.AsVec2.LengthSquared > 1f ? me.Velocity.AsVec2.Normalized() : me.LookDirection.AsVec2.Normalized();
            Vec2 way = l.Approach == IncidentTalkRules.Approach.Behind ? -heading : heading;
            const int tries = 16;
            for (int k = 0; k < tries; k++)
            {
                float ang = (k % 2 == 0 ? 1f : -1f) * (k / 2) * 0.22f;
                Vec2 dir = new Vec2(way.x * MathF.Cos(ang) - way.y * MathF.Sin(ang), way.x * MathF.Sin(ang) + way.y * MathF.Cos(ang));
                Vec2 want = me.Position.AsVec2 + dir * IncidentTalkRules.SpawnDistance(l.Approach, k, tries);
                Vec3 at = OnGround(m, want);
                if (new TaleWorlds.Engine.WorldPosition(m.Scene, at).GetNavMesh() == UIntPtr.Zero || !AlivePeople.Hidden(at)) continue;
                Vec2 face = (me.Position.AsVec2 - at.AsVec2).Normalized();
                Agent a = l.Who == IncidentTalkRules.Speaker.OwnMan ? SpawnOwnMan(m, at, face) : null;
                if (a == null) a = AlivePeople.Spawn(m, NearestSettlement(), AlivePeople.Kind.Adult, at, face, !(l.HasOpening && IncidentOpenings.Female(l.Opening.Voice)));
                if (a == null) continue;
                l.Speaker = a;
                l.Spawned = true;
                SpeakersSpawned++;
                Log.Info($"alive: incident {l.Incident.StringId}: {a.Name} comes {(l.Approach == IncidentTalkRules.Approach.Behind ? "after you" : "to wait ahead")}, {(at - me.Position).Length:F0} m off");
                return true;
            }
            return false;
        }

        /// <summary>One of the party's own men (the best regular in the roster), as the camp's people are dressed: armour, no
        /// weapons, on foot.</summary>
        private static Agent SpawnOwnMan(Mission m, Vec3 at, Vec2 face)
        {
            try
            {
                CharacterObject c = MobileParty.MainParty?.MemberRoster.GetTroopRoster()
                    .Where(e => e.Character != null && !e.Character.IsHero && !e.Character.IsFemale && e.Number - e.WoundedNumber > 0)
                    .OrderByDescending(e => e.Character.Tier).Select(e => e.Character).FirstOrDefault();
                if (c == null) return null;
                Equipment clothes = c.FirstBattleEquipment.Clone();
                for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++) clothes[i] = EquipmentElement.Invalid;
                clothes[EquipmentIndex.Horse] = EquipmentElement.Invalid;
                clothes[EquipmentIndex.HorseHarness] = EquipmentElement.Invalid;
                Vec2 d = face.LengthSquared > 0.01f ? face.Normalized() : new Vec2(0f, 1f);
                var data = new AgentBuildData(c).Team(global::CalradiaWorldEngine.Gameplay.Battle.CiviliansTeam.Or(m.PlayerTeam)).TroopOrigin(new SideOrigin(c)).Equipment(clothes)
                    .Monster(TaleWorlds.Core.FaceGen.GetBaseMonsterFromRace(c.Race)).InitialPosition(in at).InitialDirection(in d)
                    .Controller(AgentControllerType.AI).NoHorses(true);
                return m.SpawnAgent(data);
            }
            catch (Exception e) { Log.Info($"alive: incident speaker (your man) not spawned: {e.GetType().Name}: {e.Message}"); return null; }
        }

        private static Settlement NearestSettlement()
        {
            Vec2 at = MobileParty.MainParty.Position.ToVec2();
            return Settlement.All.Where(x => x.IsVillage || x.IsTown).OrderBy(x => (x.Position.ToVec2() - at).LengthSquared).FirstOrDefault();
        }

        private static Vec3 OnGround(Mission m, Vec2 p) =>
            new TaleWorlds.Engine.WorldPosition(m.Scene, new Vec3(p.x, p.y, m.Scene.GetTerrainHeight(p, true))).GetGroundVec3();

        private static void Follow(Mission m, Agent a, Agent me)
        {
            try
            {
                Vec2 to = me.Position.AsVec2 - a.Position.AsVec2;
                Vec2 stop = to.LengthSquared > 4f ? me.Position.AsVec2 - to.Normalized() * 1.6f : a.Position.AsVec2;
                var from = new TaleWorlds.Engine.WorldPosition(m.Scene, a.Position);
                Vec3 got = m.Scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref from, stop);
                var wp = new TaleWorlds.Engine.WorldPosition(m.Scene, got.IsValid ? got : a.Position);
                a.SetMaximumSpeedLimit(IncidentTalkRules.CatchUpSpeed, false);
                a.SetScriptedPosition(ref wp, false);
            }
            catch (Exception) { }
        }

        private static bool TryTalk(Mission m, Live l)
        {
            if (Conversation.OpenWorldConversations.Instance == null || !Happenings.AnimationReady(l.Speaker)) return false;
            if (Campaign.Current.ConversationManager.IsConversationInProgress || m.Mode == MissionMode.Battle || m.Mode == MissionMode.Conversation) return false;
            try { l.Speaker.DisableScriptedMovement(); } catch (Exception) { }
            bool ok = Conversation.OpenWorldConversations.Instance.StartTalk(l.Speaker);
            if (ok && !l.Talked) { l.Talked = true; Spoken++; }
            return ok;
        }

        private static void Leave(Mission m, Live l, float now)
        {
            Set(l, "leaving", now);
            if (!l.Spawned || l.Speaker == null || !l.Speaker.IsActive()) { l.Phase = "done"; return; }
            try
            {
                Agent me = m.MainAgent;
                Vec2 away = me != null && (l.Speaker.Position - me.Position).AsVec2.LengthSquared > 1f ? (l.Speaker.Position - me.Position).AsVec2.Normalized() : new Vec2(0f, 1f);
                var from = new TaleWorlds.Engine.WorldPosition(m.Scene, l.Speaker.Position);
                Vec3 to = m.Scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref from, l.Speaker.Position.AsVec2 + away * 80f);
                var wp = new TaleWorlds.Engine.WorldPosition(m.Scene, to.IsValid ? to : l.Speaker.Position);
                l.Speaker.SetMaximumSpeedLimit(1.3f, false);
                l.Speaker.SetScriptedPosition(ref wp, false);
            }
            catch (Exception) { }
        }

        /// <summary>It happened out of the player's way: native's cooldown, no effect (as a staged one ridden past).</summary>
        private static void PassUnseen(Live l, string why)
        {
            PassedUnseen++;
            Log.Info($"alive: incident {l.Incident.StringId} passes unseen: {why}");
            _owner?.PassUnseen(l.Incident);
            if (l.Spawned && l.Speaker != null && l.Speaker.IsActive() && Mission.Current != null) Leave(Mission.Current, l, _now);
            else l.Phase = "done";
        }

        /// <summary>A new mission: whatever was live belongs to the last one.</summary>
        internal static void Reset() { _live = null; _owner = null; }

        // ---------------- the talk ----------------

        public static void AddDialogs(CampaignGameStarter st)
        {
            st.AddDialogLine("cwe_inc_start", "start", "cwe_inc_opts", "{=!}{CWE_INC_SAY}", IsSpeaker, null, 260);
            for (int i = 0; i < IncidentTalkRules.MaxOptions; i++)
            {
                int k = i;
                st.AddPlayerLine("cwe_inc_opt_" + k, "cwe_inc_opts", "cwe_inc_said", "{=!}{CWE_INC_OPT_" + k + "}", () => HasOption(k), () => Choose(k), 100 - k,
                    (out TextObject hint) => Hint(k, out hint));
            }
            st.AddDialogLine("cwe_inc_said", "cwe_inc_said", "close_window", "{=!}{CWE_INC_SAID}", null, null, 260);
        }

        private static bool IsSpeaker()
        {
            Live l = _live;
            if (!On || l == null || l.Chosen || l.Speaker == null) return false;
            if (!(Campaign.Current.ConversationManager.OneToOneConversationAgent is Agent a) || a != l.Speaker) return false;
            // The row's own spoken words (relay 12-02: native's narration, "As you ride off...", is never spoken); an incident with
            // none (another mod's) gets a hail and its title as the topic, never the narration.
            string say = l.HasOpening ? IncidentOpenings.LineFor(l.Opening, Hero.MainHero?.IsFemale ?? false)
                : IncidentTalkRules.Topic(IncidentTalkRules.Hail(l.Who, Hero.MainHero?.IsFemale ?? false, l.Incident.StringId.GetHashCode()), l.Incident.Title?.ToString());
            MBTextManager.SetTextVariable("CWE_INC_SAY", say);
            for (int i = 0; i < IncidentTalkRules.MaxOptions; i++)
                MBTextManager.SetTextVariable("CWE_INC_OPT_" + i, i < l.Incident.NumOfOptions ? l.Incident.GetOptionText(i)?.ToString() ?? "" : "");
            LastLine = say;
            Log.Info($"alive: incident {l.Incident.StringId} spoken by {a.Name}: \"{say}\" ({l.Incident.NumOfOptions} choices)");
            return true;
        }

        private static bool HasOption(int i)
        {
            Live l = _live;
            return l != null && !l.Chosen && l.Incident != null && i < l.Incident.NumOfOptions
                   && Campaign.Current.ConversationManager.OneToOneConversationAgent is Agent a && a == l.Speaker;
        }

        /// <summary>Native's hint of an option's effects, shown under the line (the same as its inquiry showed).</summary>
        private static bool Hint(int i, out TextObject hint)
        {
            hint = null;
            try
            {
                Live l = _live;
                if (l?.Incident == null || i >= l.Incident.NumOfOptions) return true;
                var parts = new List<IncidentTalkRules.HintPart>();
                Flatten(l.Incident.GetOptionHint(i), 1f, parts);
                string text = IncidentTalkRules.HintText(parts);
                if (text.Length > 0) hint = new TextObject("{=!}" + text);
            }
            catch (Exception) { }
            return true;
        }

        private static void Flatten(IncidentHint h, float chance, List<IncidentTalkRules.HintPart> into)
        {
            if (h == null) return;
            float c = chance * (h.Chance > 0f ? h.Chance : 1f);
            string t = h.Text?.ToString();
            if (!string.IsNullOrWhiteSpace(t) && h.Type != IncidentHintType.Root) into.Add(new IncidentTalkRules.HintPart(t, c));
            foreach (IncidentHint child in h.Children) Flatten(child, c, into);
        }

        private static void Choose(int i)
        {
            Live l = _live;
            if (l == null || l.Chosen || _owner == null) return;
            l.Chosen = true;
            Chosen++;
            List<TextObject> said = _owner.Resolve(l.Incident, i);
            string after = IncidentTalkRules.Afterwards(said?.Select(t => t?.ToString()).ToList(), l.Who);
            MBTextManager.SetTextVariable("CWE_INC_SAID", after);
            LastLine = after;
        }

        /// <summary>Talk to the incident's speaker again (a talk left without a choice).</summary>
        public sealed class Handler : IInteractionHandler
        {
            public string Id => "incident_talk";

            public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
            {
                verb = GameTexts.FindText("str_ui_talk");
                Live l = _live;
                if (!On || l == null || l.Chosen || !(target is Agent a) || a != l.Speaker || !a.IsActive()) return false;
                if (l.Phase != "idle" && l.Phase != "coming") return false;
                Mission m = Mission.Current;
                if (m == null || m.Mode == MissionMode.Battle || m.Mode == MissionMode.Conversation) return false;
                return !(Campaign.Current?.ConversationManager?.IsConversationInProgress ?? true) && Happenings.AnimationReady(a);
            }

            public bool Interact(Agent player, IFocusable target)
            {
                Live l = _live;
                if (l == null || !(target is Agent a) || a != l.Speaker) return false;
                if (!TryTalk(Mission.Current, l)) return false;
                Set(l, "talking", _now);
                return true;
            }
        }
    }
}
