using System;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Conversation;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Hideouts
{
    /// <summary>
    /// The camp's boss in a raid fought in the world (HIDEOUTS_GAMEPLAY 3.6; native's HideoutMissionController boss phase,
    /// with no cutscene and no teleport):
    /// <list type="number">
    /// <item><b>Walk-out:</b> once the camp's other men are down and the boss party's are left, everyone stands
    /// (OpenWorldBattles.StandAllBut) and the boss walks up to the player;</item>
    /// <item><b>Talk:</b> within 6 m (or after 20 s) native's words -- "You've cut quite a swathe through my men there...
    /// How about we settle this, one-on-one?" -- with native's two answers;</item>
    /// <item><b>Duel</b> ("Very well."): the others keep standing, the boss fights the player. The boss down: the camp
    /// surrenders (native: PlayerEncounter.EnemySurrender) and the raid is won; the player down: the raid is lost (native's
    /// duel rule);</item>
    /// <item><b>All-in</b> ("I don't fight duels with brigands.", only with men of your own): everyone fights.</item>
    /// </list>
    /// A boss struck before the talk, or a talk that does not start, is all-in. No boss party in the camp: no phase.
    /// </summary>
    public sealed class HideoutBoss : MissionLogic
    {
        public enum Phase { None, WalkOut, Talk, Duel, Over }

        public static HideoutBoss Instance => Mission.Current?.GetMissionBehavior<HideoutBoss>();

        public const float TalkRange = 6f, WalkOutSeconds = 30f;
        public static int WalkOuts { get; private set; }
        public static int Duels { get; private set; }
        public static int AllIns { get; private set; }
        public static string Last { get; private set; } = "";

        /// <summary>Tests: what the talk answers (null: the player's own choice).</summary>
        public static bool? TestChoice;

        public Phase Now { get; private set; }
        public Agent Boss { get; private set; }

        private MapEvent _ev;
        private float _t, _step;
        private bool? _choice;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        private OpenWorldBattles Battles => Mission.GetMissionBehavior<OpenWorldBattles>();

        public override void OnMissionTick(float dt)
        {
            try
            {
                Tick(dt);
            }
            catch (Exception e)
            {
                Log.Info($"hideouts: the boss phase failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                AllIn("the boss phase failed");
            }
        }

        private void Tick(float dt)
        {
            HideoutRaid raid = HideoutRaid.Instance;
            MapEvent ev = raid?.Event;
            if (ev == null || ev.IsFinalized)
            {
                if (Now != Phase.None) Reset();
                return;
            }
            if (_ev != ev) { Reset(); _ev = ev; }
            OpenWorldBattles owb = Battles;
            Agent me = Mission.MainAgent;
            if (owb == null || !owb.InPlayerFight) return;
            _t += dt;
            switch (Now)
            {
                case Phase.None:
                    if ((_step -= dt) > 0f) return;
                    _step = 0.5f;
                    if (_t < 5f) return;   // (the camp's men come into the fight over its first seconds)
                    Agent boss = FindBoss(owb, out int others);
                    // The others counted by the rosters too: men not yet brought into the fight are not down (run
                    // 20261021_051953: the boss walked out 0.9 s in, "0 others standing").
                    others = Math.Max(others, ev.DefenderSide.Parties.Concat(ev.AttackerSide.Parties)
                        .Where(x => x.Party.MobileParty != null && x.Party.MobileParty.IsBandit && !HideoutPresence.IsBoss(x.Party.MobileParty))
                        .Sum(x => x.Party.MemberRoster.TotalHealthyCount));
                    if (boss == null || others > 0 || me == null || !me.IsActive()) return;
                    Boss = boss;
                    owb.StandAllBut(ev, true, boss);
                    boss.SetAutomaticTargetSelection(false);
                    boss.SetWatchState(Agent.WatchState.Patrolling);
                    Now = Phase.WalkOut;
                    _t = 0f;
                    WalkOuts++;
                    Last = $"{boss.Name} walks out ({others} others standing)";
                    Log.Info($"hideouts: boss -- {Last}");
                    InformationManager.DisplayMessage(new InformationMessage($"{boss.Name}: Enough!", Colors.Yellow));
                    return;
                case Phase.WalkOut:
                    if (!Boss.IsActive()) { AllIn("the boss fell before the talk"); return; }
                    if (me == null || !me.IsActive()) { AllIn("the player fell before the talk"); return; }
                    float d = (Boss.Position.AsVec2 - me.Position.AsVec2).Length;
                    if ((_step -= dt) <= 0f)
                    {
                        _step = 1f;
                        Vec2 to = me.Position.AsVec2 + (Boss.Position.AsVec2 - me.Position.AsVec2).Normalized() * 2.5f;
                        WorldPosition wp = me.GetWorldPosition();
                        wp.SetVec2(to);
                        Boss.SetScriptedPosition(ref wp, false, d > 25f ? Agent.AIScriptedFrameFlags.None : Agent.AIScriptedFrameFlags.DoNotRun);
                    }
                    if (d > TalkRange && _t < WalkOutSeconds) return;
                    if (d > TalkRange * 2f)
                    {
                        // Still far (the camp's tent beyond a ravine, no path): he comes out of the camp to the player, as
                        // native's cutscene brings both to the boss ring.
                        Vec2 near = me.Position.AsVec2 + (Boss.Position.AsVec2 - me.Position.AsVec2).Normalized() * 4f;
                        WorldPosition np = me.GetWorldPosition();
                        np.SetVec2(near);
                        Boss.TeleportToPosition(np.GetGroundVec3());
                        Log.Info($"hideouts: boss -- {Boss.Name} still {d:F0} m off after {_t:F0} s: brought out to the player");
                        d = 4f;
                    }
                    Boss.DisableScriptedMovement();
                    _choice = null;
                    if (TestChoice.HasValue) { _choice = TestChoice; StartDuelOrAllIn(); return; }
                    // The phase first: native picks the opening line as the talk starts, and the boss's line asks for it
                    // (run 20261021_074217: set after, the talk closed at once).
                    Now = Phase.Talk;
                    if (!OpenWorldConversations.Instance?.StartTalk(Boss) ?? true) { AllIn("the talk did not start"); return; }
                    Log.Info($"hideouts: boss -- {Boss.Name} talks ({d:F1} m, {_t:F0} s)");
                    return;
                case Phase.Talk:
                    if (Campaign.Current.ConversationManager.IsConversationInProgress) return;
                    StartDuelOrAllIn();
                    return;
                case Phase.Duel:
                    if (me == null || !me.IsActive())
                    {
                        Last = $"the player lost the duel with {Boss.Name}";
                        Log.Info($"hideouts: boss -- {Last}");
                        Now = Phase.Over;
                        owb.EndPlayerFightNow(ev, false, "lost the duel");
                        return;
                    }
                    if (!Boss.IsActive())
                    {
                        Last = $"{Boss.Name} fell in single combat: the camp surrenders";
                        Log.Info($"hideouts: boss -- {Last}");
                        Now = Phase.Over;
                        InformationManager.DisplayMessage(new InformationMessage("The bandits throw down their weapons.", Colors.Yellow));
                        owb.EndPlayerFightNow(ev, true, "the boss fell in single combat");
                    }
                    return;
            }
        }

        private void StartDuelOrAllIn()
        {
            if (_choice == true)
            {
                Now = Phase.Duel;
                Duels++;
                Last = $"a duel with {Boss.Name}";
                Log.Info($"hideouts: boss -- {Last}");
                Boss.SetWatchState(Agent.WatchState.Alarmed);
                Boss.SetAutomaticTargetSelection(false);   // the player, not the men standing round (native puts them on no team)
                if (Mission.MainAgent != null) Boss.SetTargetAgent(Mission.MainAgent);
                return;
            }
            AllIn(_choice == false ? "no duels with brigands" : "the talk ended without an answer");
        }

        private void AllIn(string why)
        {
            Battles?.StandAllBut(_ev, false);
            if (Boss != null && Boss.IsActive())
            {
                Boss.DisableScriptedMovement();
                Boss.SetAutomaticTargetSelection(true);
                Boss.SetWatchState(Agent.WatchState.Alarmed);
            }
            AllIns++;
            Last = $"all in: {why}";
            Log.Info($"hideouts: boss -- {Last}");
            Now = Phase.Over;
        }

        /// <summary>The boss party's leading man still standing, and how many other camp men stand.</summary>
        private Agent FindBoss(OpenWorldBattles owb, out int others)
        {
            others = 0;
            Agent boss = null;
            int bestTier = -1;
            foreach (Agent a in Mission.Agents)
            {
                if (!a.IsHuman || !a.IsActive() || a == Mission.MainAgent) continue;
                PartyBase p = owb.FighterParty(a);
                if (p?.MobileParty == null || p.MapEvent != _ev || p.Side == PartyBase.MainParty.Side) continue;
                if (!HideoutPresence.IsBoss(p.MobileParty)) { others++; continue; }
                int tier = (a.Character as CharacterObject)?.Tier ?? 0;
                if (tier > bestTier) { bestTier = tier; boss = a; }
            }
            return boss;
        }

        private void Reset()
        {
            if (Now == Phase.WalkOut || Now == Phase.Talk || Now == Phase.Duel) Battles?.StandAllBut(_ev, false);
            Now = Phase.None;
            Boss = null;
            _ev = null;
            _choice = null;
            _t = 0f;
        }

        /// <summary>The talk's answer (the dialogue's consequences).</summary>
        internal static void Choose(bool duel)
        {
            HideoutBoss self = Instance;
            if (self == null) return;
            self._choice = duel;
        }

        internal static bool TalkingToBoss()
        {
            HideoutBoss self = Instance;
            return self != null && self.Now == Phase.Talk && self.Boss != null &&
                   Campaign.Current.ConversationManager.OneToOneConversationAgent as Agent == self.Boss;
        }
    }

    /// <summary>The boss's words: native's (HideoutConversationsCampaignBehavior's text ids), for the world's boss phase.</summary>
    public sealed class HideoutBossTalk : CampaignBehaviorBase
    {
        public override void RegisterEvents() => CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, AddDialogs);

        public override void SyncData(IDataStore dataStore)
        {
        }

        private static void AddDialogs(CampaignGameStarter starter)
        {
            starter.AddDialogLine("cwe_hideout_boss_start", "start", "cwe_hideout_boss_defender",
                "{=nYCXzAYH}You! You've cut quite a swathe through my men there, damn you. How about we settle this, one-on-one?",
                HideoutBoss.TalkingToBoss, null, 200);
            starter.AddPlayerLine("cwe_hideout_boss_duel", "cwe_hideout_boss_defender", "close_window", "{=dzXaXKaC}Very well.",
                null, () => HideoutBoss.Choose(true));
            starter.AddPlayerLine("cwe_hideout_boss_all", "cwe_hideout_boss_defender", "close_window", "{=ukRZd2AA}I don't fight duels with brigands.",
                null, () => HideoutBoss.Choose(false), 100, HasMen);
        }

        private static bool HasMen(out TextObject explanation)
        {
            bool men = Mission.Current?.PlayerTeam?.ActiveAgents.Any(a => !a.IsMount && a.Character != CharacterObject.PlayerCharacter) == true;
            explanation = men ? TextObject.GetEmpty() : new TextObject("{=F9HxO1iS}You don't have any men.");
            return men;
        }
    }
}
