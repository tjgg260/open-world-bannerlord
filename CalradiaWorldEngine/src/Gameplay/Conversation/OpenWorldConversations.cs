using System;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using SandBox.Conversation.MissionLogics;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Conversation
{
    /// <summary>
    /// Conversations held in the open world with the native dialogue system (MissionConversationLogic, the Gauntlet
    /// conversation view and the conversation camera do the rest):
    /// <list type="bullet">
    /// <item>Map conversations (party meetings, victory and capture talks: ConversationManager.OpenMapConversation,
    /// patched) -- the party leader's agent if the world already shows it nearby, else the leader spawned in front of
    /// the player; SetupAndStartMapConversation as ConversationMissionLogic does. When it ends, the encounter menu is
    /// refreshed (what MapState.OnMapConversationOver does), which carries the encounter on natively: leave, fight, ...</item>
    /// <item>Talking to someone in the world (<see cref="StartTalk"/>): MissionConversationLogic.StartConversation.</item>
    /// </list>
    /// </summary>
    public class OpenWorldConversations : MissionLogic
    {
        private const float UseShownAgentWithin = 12f, ShownPartyManWithin = 40f;

        public static OpenWorldConversations Instance => Mission.Current?.GetMissionBehavior<OpenWorldConversations>();

        /// <summary>The voice plumbing's test mapping, if switched on (VoiceProbe; off in the shipping profile); our voiced lines'
        /// pack, if voice_lines is on (VoiceLines).</summary>
        public override void AfterStart()
        {
            VoiceProbe.Register();
            VoiceLines.Register();
        }

        public int MapConversations { get; private set; }
        public int Talks { get; private set; }
        public int Ended { get; private set; }
        public string LastPartner { get; private set; }
        public Agent PartnerAgent { get; private set; }
        public bool PartnerSpawned { get; private set; }

        /// <summary>Tests that fight ("encounter", "big&lt;N&gt;") skip a hostile party's meeting talk and go straight to
        /// the battle, as before conversations existed.</summary>
        public static bool SkipHostileMeetings => ForceSkipHostileMeetings || (AutoTest.Enabled && AutoTest.Arguments.Any(a => a == "encounter" || a.StartsWith("big")));

        /// <summary>Set by scripted tests that start a battle themselves.</summary>
        public static bool ForceSkipHostileMeetings;

        /// <summary>For OpenWorldBattles: the player's encounter is being handled natively -- a conversation is on, the
        /// meeting menu is still to talk, or the encounter menu is up with nobody at war with the player in it (a
        /// friendly party: leave or attack is the player's choice). A hostile battle is still fought in place.</summary>
        public static bool EncounterInNativeHands(TaleWorlds.CampaignSystem.MapEvents.MapEvent ev)
        {
            if (OpenWorldCampaignContext.Current == null || PlayerEncounter.Current == null)
            {
                return false;
            }
            if (Campaign.Current.ConversationManager?.IsConversationInProgress == true || Instance?._refreshMenu == true || Instance?._pending != null)
            {
                return true;
            }
            // A battle the player sent troops to (the simulation decides it), or a settlement visit.
            if (Game.Current.GameStateManager.LastOrDefault<TaleWorlds.CampaignSystem.GameState.MapState>()?.IsSimulationActive == true ||
                (ev == null && PlayerEncounter.EncounterSettlement != null))
            {
                return true;
            }
            if (Campaign.Current.CurrentMenuContext == null)
            {
                return false;
            }
            if (ev == null)
            {
                // The meeting menu before (or between) its talk; a hostile party is only kept waiting when its talk is
                // skipped by a fighting test (then the old in-place battle follows).
                return !PlayerEncounter.MeetingDone && !(SkipHostileMeetings && Hostile(PlayerEncounter.EncounteredParty));
            }
            // A battle already decided (a simulation's result): the encounter menu applies it natively.
            return ev.HasWinner || !ev.InvolvedParties.Any(p => p != PartyBase.MainParty && Hostile(p));
        }

        private static bool Hostile(PartyBase p) => p?.MapFaction != null && MobileParty.MainParty.MapFaction != null && p.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction);

        private MissionMode _modeBefore;
        private bool _refreshMenu, _mapConversation;
        private Agent _spawned;

        /// <summary>A talk's partner removed (faded with his battle or visit, killed) ends the talk at once: native's
        /// conversation camera turns every talker toward the speaker each frame and threw on the removed one -- the game
        /// died (combined runs 2026-10-20, three times).</summary>
        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            try
            {
                ConversationManager cm = Campaign.Current?.ConversationManager;
                if (cm == null || !cm.IsConversationInProgress || affectedAgent == null || WorkerMarshal.IsMain(affectedAgent)) return;
                bool partner = cm.OneToOneConversationAgent == affectedAgent || cm.ConversationAgents?.Any(a => a == affectedAgent) == true;
                if (!partner) return;
                Log.Info($"conversations: {affectedAgent.Name} left the world mid-talk ({agentState}) -- the talk ends");
                PartnersRemoved++;
                VoiceLines.ReleaseSpeaker(Mission, affectedAgent);   // a clip still playing: let go while the agent is whole (voice_removed_guard)
                cm.EndConversation();
            }
            catch (Exception e) { Log.Info($"conversations: ending a talk whose partner left threw {e.GetType().Name}: {e.Message}"); }
        }

        public static int PartnersRemoved;
        public static int StaleTalksEnded;
        private float _apartFor;

        /// <summary>From the OpenMapConversation patch: returns false to let the native code run (no open world).</summary>
        internal static bool OpenMapConversation(ConversationCharacterData player, ConversationCharacterData partner)
        {
            OpenWorldConversations self = Instance;
            if (self == null || partner.Character == null)
            {
                return false;
            }
            PartyBase party = partner.Party;
            if (SkipHostileMeetings && party?.MapFaction != null && party.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction) && PlayerEncounter.Current != null)
            {
                Log.Info($"conversations: meeting with {party.Name} skipped (fighting test) -- straight to the battle");
                PlayerEncounter.SetMeetingDone();
                return true;
            }
            self.TryStartMapConversation(partner);
            return true;
        }

        /// <summary>A map conversation waiting for the player's agent (struck down in the fight that led to it).</summary>
        private ConversationCharacterData? _pending;
        private float _pendingFor;
        private const float PendingTimeout = 15f;

        private void TryStartMapConversation(ConversationCharacterData partner)
        {
            try
            {
                Agent me = Mission.MainAgent;
                if (me == null || !me.IsActive())
                {
                    // Back on their feet at once (as after any fight); if the world cannot yet, the talk waits for them.
                    Mission.GetMissionBehavior<OpenWorldPlayer>()?.Respawn();
                    me = Mission.MainAgent;
                }
                if (me == null || !me.IsActive())
                {
                    if (_pending == null) Log.Info($"conversations: map conversation with {partner.Character.Name} waits for the player's agent");
                    _pending = partner;
                    return;
                }
                _pending = null;
                if (Campaign.Current.ConversationManager.IsConversationInProgress)
                {
                    // One talk at a time: a second start would replace the first under native's feet.
                    Log.Info($"conversations: map conversation with {partner.Character?.Name} asked for while one is on -- not started");
                    return;
                }
                StartMapConversation(partner, me);
            }
            catch (Exception e)
            {
                // The encounter must still go on: its menu runs again as after a talk.
                Campaign.Current.ConversationManager.ConversationEnd -= OnConversationEnd;
                _pending = null;
                _mapConversation = false;
                _refreshMenu = true;
                Log.Info($"conversations: map conversation with {partner.Character?.Name} failed -- the encounter menu carries on: {e}");
            }
        }

        private void StartMapConversation(ConversationCharacterData partner, Agent me)
        {
            CharacterObject who = partner.Character;
            // D171 (party_talk_same_man): the man the player hailed speaks if he can; else a shown man of the character nearby, then any
            // of the party's shown men of it a little further off, and only then one spawned in front.
            Agent agent = BattleSettings.PartyTalkSameMan ? AddressedMan(partner, who, me) : null;
            if (agent == null)
                agent = Mission.Agents.Where(a => a.IsActive() && a.Character == who && a != me && (a.Position - me.Position).Length < UseShownAgentWithin)
                    .OrderBy(a => (a.Position - me.Position).LengthSquared).FirstOrDefault();
            if (agent == null && BattleSettings.PartyTalkSameMan)
                agent = Party.PartyPresence.Instance?.ShownMenOf(partner.Party?.MobileParty)
                    .Where(a => a.Character == who && a != me && (a.Position - me.Position).Length < ShownPartyManWithin)
                    .OrderBy(a => (a.Position - me.Position).LengthSquared).FirstOrDefault();
            PartnerSpawned = agent == null;
            if (agent == null)
            {
                agent = SpawnPartner(partner, me);
                _spawned = agent;
            }
            Face(agent, me);
            ConversationManager cm = Campaign.Current.ConversationManager;
            _modeBefore = Mission.Mode == MissionMode.Conversation ? MissionMode.StartUp : Mission.Mode;
            // Subscribed first: a conversation can end inside its own start (no lines to say).
            cm.ConversationEnd -= OnConversationEnd;
            cm.ConversationEnd += OnConversationEnd;
            _mapConversation = true;
            cm.SetupAndStartMapConversation(partner.Party?.MobileParty, agent, me);
            if (cm.NeedsToActivateForMapConversation) cm.BeginConversation();   // MissionConversationLogic's way
            if (cm.IsConversationInProgress) Mission.SetMissionMode(MissionMode.Conversation, false);
            MapConversations++;
            PartnerAgent = agent;
            LastPartner = who.Name.ToString();
            Log.Info($"conversations: map conversation with {who.Name} ({partner.Party?.Name}) -- {(PartnerSpawned ? "spawned in front of the player" : "the agent already in the world")}, " +
                     $"{(agent.Position - me.Position).Length:F1} m away");
        }

        /// <summary>D171: the hailed man, if he belongs to the partner's party, is near, and either is the partner's character or may speak
        /// for it (<see cref="Party.HailRules.AddressedSpeaks"/>). Taken once.</summary>
        private static Agent AddressedMan(ConversationCharacterData partner, CharacterObject who, Agent me)
        {
            Agent a = Party.PartyHail.Addressed;
            Party.PartyHail.Addressed = null;
            if (a == null || !a.IsActive() || a == me || (a.Position - me.Position).Length >= UseShownAgentWithin) return null;
            MobileParty mine = partner.Party?.MobileParty;
            if (mine == null || Party.PartyPresence.Instance?.PartyOf(a) != mine) return null;
            if (a.Character == who) return a;
            return a.Character is CharacterObject c && Party.HailRules.AddressedSpeaks(who.IsHero, c.IsHero, c.Occupation == who.Occupation) ? a : null;
        }

        private Agent SpawnPartner(ConversationCharacterData partner, Agent me)
        {
            Vec2 fwd = me.LookDirection.AsVec2.LengthSquared > 0.01f ? me.LookDirection.AsVec2.Normalized() : new Vec2(0f, 1f);
            Vec2 at2 = me.Position.AsVec2 + fwd * 2.6f;
            Vec3 at = new Vec3(at2.x, at2.y, Mission.Scene.GetTerrainHeight(at2, true));
            var face = PathFaceRecord.NullFaceRecord;
            Mission.Scene.GetNavMeshFaceIndex(ref face, at, true);
            if (!face.IsValid()) at = me.Position + new Vec3(fwd.x * 2.6f, fwd.y * 2.6f, 0f);
            Vec2 dir = -fwd;
            CharacterObject c = partner.Character;
            var data = new AgentBuildData(c).TroopOrigin(new SimpleAgentOrigin(c, -1, partner.Party?.Banner, default))
                .InitialPosition(in at).InitialDirection(in dir).NoHorses(true).CivilianEquipment(partner.IsCivilianEquipmentRequiredForLeader)
                .Controller(AgentControllerType.AI);
            IFaction faction = c.HeroObject?.MapFaction ?? partner.Party?.MapFaction;
            if (faction != null) data.ClothingColor1(faction.Color).ClothingColor2(faction.Color2);
            Agent a = Mission.SpawnAgent(data);
            a.SetActionChannel(0, in ActionIndexCache.act_conversation_normal_loop, false, 0UL, 0f, 1f, 0f, 0.4f, MBRandom.RandomFloat);
            return a;
        }

        private static void Face(Agent a, Agent b)
        {
            Vec3 d = b.Position - a.Position;
            d.z = 0f;
            if (d.LengthSquared < 0.01f) return;
            d.Normalize();
            a.LookDirection = d;
            b.LookDirection = -d;
        }

        /// <summary>Talks to an agent in the world (the interaction framework's "Talk").</summary>
        public bool StartTalk(Agent agent)
        {
            MissionConversationLogic logic = Mission.GetMissionBehavior<MissionConversationLogic>();
            if (logic == null || Mission.MainAgent == null || Campaign.Current.ConversationManager.IsConversationInProgress)
            {
                return false;
            }
            Face(agent, Mission.MainAgent);
            Campaign.Current.ConversationManager.ConversationEnd -= OnConversationEnd;
            Campaign.Current.ConversationManager.ConversationEnd += OnConversationEnd;
            _mapConversation = false;
            // The mode the barter fix-up in OnMissionTick goes back to: this talk's, not the last map conversation's
            // (one started during a fight left Battle mode there, and talks and doors refuse in Battle mode).
            _modeBefore = Mission.Mode == MissionMode.Conversation || Mission.Mode == MissionMode.Barter ? MissionMode.StartUp : Mission.Mode;
            People.SettlementPeople.BeforeTalk(agent);   // interiors_closed: a shut room's people talk as from their room
            logic.StartConversation(agent, false);
            Talks++;
            PartnerAgent = agent;
            PartnerSpawned = false;
            LastPartner = agent.Name;
            Log.Info($"conversations: talking to {agent.Name}");
            return true;
        }

        private void OnConversationEnd()
        {
            Campaign.Current.ConversationManager.ConversationEnd -= OnConversationEnd;
            People.SettlementPeople.AfterTalk();
            Ended++;
            Log.Info($"conversations: conversation with {LastPartner} over");
            if (!_mapConversation)
            {
                return;   // MissionConversationLogic puts the mission mode back
            }
            if ((Mission.Mode == MissionMode.Conversation || Mission.Mode == MissionMode.Barter) && !Mission.IsMissionEnding) Mission.SetMissionMode(_modeBefore, false);
            if (Mission.MainAgent != null) Mission.MainAgent.Controller = AgentControllerType.Player;
            _refreshMenu = true;
        }

        public override void OnMissionTick(float dt)
        {
            if (_pending != null)
            {
                ConversationCharacterData p = _pending.Value;
                if ((_pendingFor += dt) > PendingTimeout)
                {
                    // Never got an agent to talk with: the encounter goes on without the talk.
                    Log.Info($"conversations: map conversation with {p.Character?.Name} given up after {PendingTimeout:F0} s (no player agent) -- the encounter menu carries on");
                    _pending = null;
                    _pendingFor = 0f;
                    _refreshMenu = true;
                }
                else if (Mission.MainAgent != null && Mission.MainAgent.IsActive())
                {
                    _pendingFor = 0f;
                    TryStartMapConversation(p);
                }
            }
            else
            {
                _pendingFor = 0f;
            }
            bool talking = Campaign.Current.ConversationManager.IsConversationInProgress;
            // Watchdog: a talk whose partner is gone or far from the player (the player moved off by a teleport, a siege's or a
            // test's transition -- in a talk the player cannot walk) is ended after 3 s. Left open, it held campaign time
            // for 26 minutes, right through an assault (siege campaign run 2026-10-19 15:10-15:36: a looter's meeting nobody
            // answered, the player moved to the siege).
            if (talking)
            {
                ConversationManager cm = Campaign.Current.ConversationManager;
                Agent partner = cm.OneToOneConversationAgent as Agent;
                Agent me = Mission.MainAgent;
                bool apart = partner == null || !partner.IsActive() || me == null || !me.IsActive() || (partner.Position - me.Position).Length > 25f;
                _apartFor = apart ? _apartFor + dt : 0f;
                if (_apartFor > 3f)
                {
                    _apartFor = 0f;
                    StaleTalksEnded++;
                    Log.Info($"conversations: the talk with {cm.OneToOneConversationCharacter?.Name} ended -- its partner {(partner == null || !partner.IsActive() ? "is gone" : $"is {(partner.Position - (me?.Position ?? partner.Position)).Length:F0} m from the player")}");
                    try { cm.EndConversation(); } catch (Exception e) { Log.Info($"conversations: ending it threw {e.GetType().Name}: {e.Message}"); }
                    talking = cm.IsConversationInProgress;
                }
            }
            else _apartFor = 0f;
            // A talk that ended inside a barter (a bandit's "maybe we can work something out", a marriage offer)
            // leaves the mission in Barter mode, and MissionConversationLogic only puts Conversation mode back: the
            // conversation camera then looks for agents that are gone (a NullReferenceException in
            // MissionConversationCameraView.SetFocusedObjectForCameraFocus every frame).
            if (!talking && (Mission.Mode == MissionMode.Conversation || Mission.Mode == MissionMode.Barter) && !Mission.IsMissionEnding)
            {
                Log.Info($"conversations: mission left in {Mission.Mode} mode after the talk -- back to {_modeBefore}");
                Mission.SetMissionMode(_modeBefore == MissionMode.Conversation || _modeBefore == MissionMode.Barter ? MissionMode.StartUp : _modeBefore, false);
                if (Mission.MainAgent != null) Mission.MainAgent.Controller = AgentControllerType.Player;
            }
            if (!_refreshMenu || talking)
            {
                return;
            }
            _refreshMenu = false;
            if (_spawned != null && _spawned.IsActive()) _spawned.FadeOut(false, true);
            _spawned = null;
            Party.PartyHail.BeforeMenuRefresh();   // (hail_no_menu: a peaceful hail's talk over -> the encounter left)
            // MapState.OnMapConversationOver: the menu that opened the talk (encounter_meeting, ...) runs again and
            // takes the encounter on (leave, battle, surrender...).
            try
            {
                Campaign.Current.CurrentMenuContext?.Refresh();
            }
            catch (Exception e)
            {
                Log.Info($"conversations: menu refresh after the conversation failed: {e}");
            }
            Log.Info($"conversations: after the talk -- menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}, " +
                     $"encounter {(PlayerEncounter.Current != null ? "open" : "closed")}");
        }
    }
}
