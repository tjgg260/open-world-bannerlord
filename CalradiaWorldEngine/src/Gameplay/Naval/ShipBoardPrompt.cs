using System;
using System.Linq;
using NavalDLC.Missions.Objects;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// "[F] Board" (battle_settings naval_board_prompt; NAVAL_WISHLIST 2.3 "Prompt"). The focus system's reach is a few
    /// metres, too short for a ship 30 m off, and the interaction hub shows no prompt text in battle mode, so this is a
    /// context prompt as ShoreLaunch's hints are: the use key acts when nothing else is focused.
    /// <list type="bullet">
    /// <item>In a sea fight (NavalFight), aboard the player's ship with an enemy ship within <see cref="FightRange"/> m:
    /// "Board the {SHIP}" -- the player's ship is ordered to board it (ShipOrder.SetBoardingTargetShip, War Sails' own
    /// boarding: grapples, bridges, the crew crossing).</item>
    /// <item>In peace, on foot within <see cref="MooredRange"/> m of the party's own ship moored at a port (NavalPortStreamer:
    /// berths are deep water, FindSea's 6 m all round at 40 m, so a ship never lies within a few metres of the quay), or
    /// within ShoreLaunch.WaitRadius of one left at a shore (ShoreLaunch.Parked; a landing is up to 70 m from it): "Board
    /// the {SHIP}" -- the party boards it (NavalBoarding.Board / ShoreLaunch.Launch).</item>
    /// <item>At sea, aboard, with a hostile party's shown ship (NavalPartyMirror) within <see cref="EngageRange"/> m: "Engage
    /// {PARTY}" -- the encounter as when it catches you, so the sea battle (NavalFight). Without it a player could only
    /// wait to be attacked: PartyHail needs a man within reach, and theirs are on their own deck (naval_engage_prompt).</item>
    /// </list>
    /// </summary>
    public class ShipBoardPrompt : MissionLogic
    {
        public const float FightRange = 70f, MooredRange = 150f, EngageRange = 250f;
        private const int UseKey = 13;   // the game's use key (InteractionHub)

        private float _next;
        private string _shown;
        private Action _act;
        private MissionShip _helmBack;
        private int _helmBackFrames;
        public static int Boardings { get; private set; }
        public static string Last { get; private set; } = "";
        public string Current => _shown;
        public static ShipBoardPrompt Instance => Mission.Current?.GetMissionBehavior<ShipBoardPrompt>();

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            if (!BattleSettings.NavalBoardPrompt) return;
            try
            {
                HelmBack();
                if (_act != null && Mission.InputManager != null && Mission.InputManager.IsGameKeyPressed(UseKey) && Free() && NavalFlags.ClaimUseKey())
                {
                    Action a = _act;
                    _act = null;
                    _shown = null;
                    KeepHelm();
                    a();
                    return;
                }
                if (Mission.CurrentTime < _next) return;
                _next = Mission.CurrentTime + 0.25f;
                string text = Find(out Action act);
                _act = act;
                if (text != null && text != _shown) InformationManager.DisplayMessage(new InformationMessage($"[F] {text}", Colors.Yellow));
                _shown = text;
            }
            catch (Exception e)
            {
                Log.Info($"board prompt: {e.GetType().Name}: {e.Message}");
                _next = Mission.CurrentTime + 5f;
            }
        }

        /// <summary>The same press is native's "let go of the machine" (MissionMainAgentInteractionComponent.FocusStateCheckTick:
        /// the use key with a game object in use): an order given from the helm left the ship without a helmsman. A few frames
        /// on, the player takes it again, unless the action took them off the ship.</summary>
        public void KeepHelm()
        {
            Agent me = Mission.MainAgent;
            _helmBack = Mission.GetMissionBehavior<NavalDLC.Missions.MissionLogics.NavalShipsLogic>()?.AllShips.FirstOrDefault(s => s.ShipControllerMachine?.PilotAgent == me);
            _helmBackFrames = 3;
        }

        private void HelmBack()
        {
            if (_helmBack == null || --_helmBackFrames > 0) return;
            MissionShip ship = _helmBack;
            _helmBack = null;
            Agent me = Mission.MainAgent;
            StandingPoint helm = ship.ShipControllerMachine?.PilotStandingPoint;
            if (me == null || !me.IsActive() || me.IsUsingGameObject || helm == null || ship.IsSinking || !ship.GetIsAgentOnShip(me)) return;
            me.HandleStartUsingAction(helm, -1);
        }

        /// <summary>The use key is ours: no conversation, nothing focused, no machine in use (the helm keeps its own use).</summary>
        private bool Free()
        {
            Agent me = Mission.MainAgent;
            if (me == null || !me.IsActive() || Mission.Mode == MissionMode.Conversation) return false;
            if (Interaction.InteractionHub.Instance?.Focused != null) return false;
            return true;
        }

        private string Find(out Action act)
        {
            act = null;
            Agent me = Mission.MainAgent;
            if (me == null || !me.IsActive()) return null;
            Vec2 here = me.Position.AsVec2;

            NavalFight fight = NavalFight.Instance;
            if (fight != null && fight.Active && fight.PlayerShip != null && !fight.PlayerShip.IsSinking && fight.PlayerShip.GetIsAgentOnShip(me))
            {
                MissionShip mine = fight.PlayerShip;
                MissionShip target = fight.ShipsOf(fight.PlayerSide.GetOppositeSide()).Where(s => s != null && !s.IsSinking)
                    .OrderBy(s => (s.GlobalFrame.origin.AsVec2 - mine.GlobalFrame.origin.AsVec2).Length).FirstOrDefault();
                if (target == null || (target.GlobalFrame.origin.AsVec2 - mine.GlobalFrame.origin.AsVec2).Length > FightRange) return null;
                act = () =>
                {
                    mine.ShipOrder.SetBoardingTargetShip(target);
                    Boardings++;
                    Last = $"{mine.ShipOrigin?.Name} ordered to board {target.ShipOrigin?.Name}";
                    Log.Info("board prompt: " + Last);
                    InformationManager.DisplayMessage(new InformationMessage($"Grapples out: board the {target.ShipOrigin?.Name}!", Colors.Yellow));
                };
                return $"Board the {target.ShipOrigin?.Name}";
            }

            if (BattleSettings.NavalEngagePrompt && MobileParty.MainParty?.IsCurrentlyAtSea == true && Mission.Mode != MissionMode.Battle && !(fight?.Active == true) &&
                PlayerEncounter.Current == null && Campaign.Current?.CurrentMenuContext == null)
            {
                MissionShip aboard = Mission.GetMissionBehavior<NavalDLC.Missions.MissionLogics.NavalShipsLogic>()?.AllShips.FirstOrDefault(s => !s.IsSinking && s.GetIsAgentOnShip(me));
                MobileParty foe = aboard == null ? null : NavalPartyMirror.Instance?.NearestHostile(aboard.GlobalFrame.origin.AsVec2, EngageRange);
                if (foe != null)
                {
                    act = () => Engage(foe);
                    return $"Engage {foe.Name}";
                }
            }
            if (MobileParty.MainParty == null || MobileParty.MainParty.IsCurrentlyAtSea || Mission.Mode == MissionMode.Battle) return null;
            var moored = NavalPortStreamer.Instance?.All.Where(m => m.PlayerFleet && m.Entity != null)
                .OrderBy(m => (m.Entity.GlobalPosition.AsVec2 - here).Length).FirstOrDefault();
            if (moored != null && (moored.Entity.GlobalPosition.AsVec2 - here).Length < MooredRange)
            {
                act = () =>
                {
                    NavalBoarding.Board(moored, out string report);
                    Boardings++;
                    Last = report;
                    Log.Info("board prompt: " + report);
                };
                return $"Board the {moored.Ship.Name}";
            }
            MissionShip parked = ShoreLaunch.Instance?.Parked;
            if (parked != null && (parked.GlobalFrame.origin.AsVec2 - here).Length < ShoreLaunch.WaitRadius)
            {
                act = () =>
                {
                    bool ok = ShoreLaunch.Instance.Launch(out string report);
                    if (ok) Boardings++;
                    Last = report;
                    Log.Info($"board prompt: {(ok ? "" : "not boarded: ")}{report}");
                    if (!ok) InformationManager.DisplayMessage(new InformationMessage(report, Colors.Yellow));
                };
                return $"Board the {parked.ShipOrigin?.Name}";
            }
            return null;
        }

        /// <summary>The encounter, as a party catching the player opens it; no meeting talk (their leader is on his own deck):
        /// OpenWorldBattles' encounter loop hands the battle to NavalFightGate.</summary>
        private static void Engage(MobileParty foe)
        {
            bool was = Conversation.OpenWorldConversations.ForceSkipHostileMeetings;
            Conversation.OpenWorldConversations.ForceSkipHostileMeetings = true;
            try
            {
                EncounterManager.StartPartyEncounter(PartyBase.MainParty, foe.Party);
                if (PlayerEncounter.Current != null && MobileParty.MainParty.MapEvent == null) PlayerEncounter.StartBattle();
                Boardings++;
                Last = $"engaged {foe.Name}: {(MobileParty.MainParty.MapEvent != null ? MobileParty.MainParty.MapEvent.EventType.ToString() : "no battle")}";
                Log.Info("board prompt: " + Last);
            }
            finally
            {
                Conversation.OpenWorldConversations.ForceSkipHostileMeetings = was;
            }
        }
    }
}
