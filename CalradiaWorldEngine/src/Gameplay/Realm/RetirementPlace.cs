using System;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Conversation;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.KingdomClan;
using HarmonyLib;
using SandBox.CampaignBehaviors;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Realm
{
    /// <summary>
    /// Retirement (retirement_place; parity phase 5, campaign P8). Native's Retreat is a custom settlement on the map (retirement_retreat, under Mount Erithrys) with a menu and a scene of
    /// its own (scn_retirement), which the world doesn't have. Here its hermit (sp_hermit, native's RetirementCampaignBehavior's talk, every line) sits by a fire where the map puts The
    /// Retreat, on the world's nearest walkable ground. His talk's last word, Mission.EndMission followed by the menu's hand-over, would end the world (GameplayPatches blocks it), so that
    /// step is taken here when the talk is over: native's ApplyHeirSelectionAction.ApplyByRetirement and the heir's agent where the player stands
    /// (FamilyPopups.HeroChanged), or, naming nobody, native's game over.
    /// <para>The way there: a notable asked about the hermit marks it on the player's map (a pin).</para>
    /// </summary>
    public class RetirementPlace : MissionLogic
    {
        public const string RetreatId = "retirement_retreat", HermitId = "sp_hermit";
        public const float ShowMetres = 320f, HideMetres = 420f;

        public static RetirementPlace Instance => Mission.Current?.GetMissionBehavior<RetirementPlace>();
        public static bool Enabled => BattleSettings.RetirementPlace;

        private static readonly AccessTools.FieldRef<RetirementCampaignBehavior, Hero> SelectedHeir = AccessTools.FieldRefAccess<RetirementCampaignBehavior, Hero>("_selectedHeir");
        private static readonly AccessTools.FieldRef<RetirementCampaignBehavior, bool> TalkedBefore = AccessTools.FieldRefAccess<RetirementCampaignBehavior, bool>("_hasTalkedWithHermitBefore");

        private static Hero _dueHeir;

        public static int Decided { get; private set; }
        public static string LastDecision { get; private set; } = "";

        private Vec2 _spot = Vec2.Invalid;
        private Vec3 _at = Vec3.Invalid;
        private GameEntity _fire;
        private float _timer;
        private bool _noRetreat, _told;

        public Agent Hermit { get; private set; }
        public Vec2 Spot => _spot;
        /// <summary>The walkable ground found for him, and how far from where the map puts The Retreat.</summary>
        public Vec3 Place => _at;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public static void Apply(Harmony h)
        {
            try
            {
                var target = AccessTools.Method(typeof(RetirementCampaignBehavior), "DecideRetirementPositively");
                if (target == null) throw new MissingMethodException("RetirementCampaignBehavior.DecideRetirementPositively");
                h.Patch(target, prefix: new HarmonyMethod(typeof(RetirementPlace), nameof(DecidePrefix)));
                GameplayHost.Patched.Add("RetirementCampaignBehavior.DecideRetirementPositively (prefix, retirement_place)");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add($"RetirementCampaignBehavior.DecideRetirementPositively: {e.Message}");
                Log.Info($"retirement: patch failed: {e.Message}");
            }
        }

        /// <summary>The player has said yes to the hermit. Native ends the mission here and hands over when the map's menu opens again; the world stays, and hands over when the talk is done.</summary>
        private static bool DecidePrefix(RetirementCampaignBehavior __instance)
        {
            if (!Enabled || OpenWorldCampaignContext.Current == null) return true;
            Hero heir = SelectedHeir(__instance);
            Decided++;
            if (heir != null)
            {
                TalkedBefore(__instance) = false;   // (as native)
                SelectedHeir(__instance) = null;
                _dueHeir = heir;
                LastDecision = heir.Name.ToString();
            }
            else
            {
                LastDecision = "the end of the game";
            }
            Log.Info($"retirement: {Hero.MainHero.Name} retires -- {LastDecision}");
            if (heir == null) TheEnd();
            return false;
        }

        /// <summary>Nobody named: native's game over. From the inquiry's click, not the mission's tick: the world goes with the game's states, as it does for a clan with no heir
        /// (HeirSelectionCampaignBehavior.ShowGameStatistics; native's own retirement pushes it over the map).</summary>
        private static void TheEnd()
        {
            try
            {
                if (Campaign.Current.ConversationManager?.IsConversationInProgress == true) Campaign.Current.ConversationManager.EndConversation();
                GameStateManager gsm = Game.Current.GameStateManager;
                gsm.CleanAndPushState(gsm.CreateState<GameOverState>(new object[] { GameOverState.GameOverReason.Retirement }));
            }
            catch (Exception e)
            {
                Log.Info($"retirement: the end of the game threw {e.GetType().Name}: {e.Message}\n{e.StackTrace}", onScreen: true);
            }
        }

        public override void OnMissionTick(float dt)
        {
            if (!Enabled || Campaign.Current == null || OpenWorldCampaignContext.Current == null) return;
            if (_dueHeir != null)
            {
                if (Campaign.Current.ConversationManager?.IsConversationInProgress == true || InformationManager.IsAnyInquiryActive()) return;
                HandOver();
                return;
            }
            if ((_timer -= dt) > 0f) return;
            _timer = 1f;
            Agent me = Mission.MainAgent;
            if (me == null || !me.IsActive() || _noRetreat || Interiors.Interiors.IsInside) return;
            if (!_spot.IsValid)
            {
                Settlement retreat = Settlement.Find(RetreatId);
                if (retreat == null)
                {
                    _noRetreat = true;
                    Log.Info("retirement: no settlement " + RetreatId + " in this campaign");
                    return;
                }
                _spot = LivingWorld.MapToScene(retreat.Position.ToVec2());
                Log.Info($"retirement: The Retreat is at scene ({_spot.x:F0},{_spot.y:F0})");
            }
            float d = (me.Position.AsVec2 - _spot).Length;
            if (Hermit != null && !Hermit.IsActive()) Hermit = null;
            if (Hermit == null && d < ShowMetres) PlaceHermit();
            else if (Hermit != null && d > HideMetres && AlivePeople.Hidden(Hermit.Position)) Remove();
            if (!_told && Hermit != null && (me.Position.AsVec2 - Hermit.Position.AsVec2).Length < 120f)
            {
                _told = true;
                InformationManager.DisplayMessage(new InformationMessage("Caves are carved into the rock here. An old man in tattered robes sits by a fire."));
            }
        }

        protected override void OnEndMission()
        {
            Remove();
            _dueHeir = null;
            base.OnEndMission();
        }

        private void PlaceHermit()
        {
            CharacterObject hermit = MBObjectManager.Instance.GetObject<CharacterObject>(HermitId);
            if (hermit == null)
            {
                _noRetreat = true;
                Log.Info("retirement: no character " + HermitId);
                return;
            }
            if (!_at.IsValid) _at = Walkable(_spot);
            if (!_at.IsValid || !AlivePeople.Hidden(_at)) return;
            Vec2 dir = new Vec2(0f, 1f);
            var data = new AgentBuildData(hermit).Team(global::CalradiaWorldEngine.Gameplay.Battle.CiviliansTeam.Or(Mission.PlayerTeam)).TroopOrigin(new SimpleAgentOrigin(hermit)).InitialPosition(in _at).InitialDirection(in dir)
                .NoHorses(true).CivilianEquipment(true).Controller(AgentControllerType.AI);
            Hermit = Mission.SpawnAgent(data);
            if (Hermit == null) return;
            Hermit.SetMortalityState(Agent.MortalityState.Invulnerable);
            AlivePeople.NavigatorOf(Hermit);
            TownLife.Pose(Hermit, "act_sit_idle_on_floor_1");
            var f = MatrixFrame.Identity;
            f.origin = _at + new Vec3(dir.x, dir.y, 0f) * 1.8f;
            try { _fire = WarMarks.BattleSites.Make("campfire", f); }
            catch (Exception e) { Log.Info($"retirement: the hermit's fire: {e.Message}"); }
            Log.Info($"retirement: the hermit at ({_at.x:F0},{_at.y:F0},{_at.z:F0}), {(_at.AsVec2 - _spot).Length:F0} m from the map's Retreat");
        }

        private void Remove()
        {
            try { if (Hermit != null && Hermit.IsActive()) Hermit.FadeOut(true, true); } catch (Exception) { }
            Hermit = null;
            try { _fire?.Remove(0); } catch (Exception) { }
            _fire = null;
        }

        /// <summary>The nearest walkable ground to the map's spot: The Retreat stands in Mount Erithrys' rocks, the world's navmesh may not.</summary>
        private Vec3 Walkable(Vec2 p)
        {
            foreach (float r in new[] { 0f, 10f, 25f, 50f, 90f, 140f, 200f, 300f, 450f })
            {
                int n = r <= 0f ? 1 : 12;
                for (int k = 0; k < n; k++)
                {
                    float a = k * (float)Math.PI * 2f / n;
                    Vec2 q = p + new Vec2((float)Math.Cos(a), (float)Math.Sin(a)) * r;
                    Vec3 g = new Vec3(q.x, q.y, Mission.Scene.GetTerrainHeight(q, true) + 0.3f);
                    var face = PathFaceRecord.NullFaceRecord;
                    Mission.Scene.GetNavMeshFaceIndex(ref face, g, true);
                    if (face.IsValid()) return g;
                }
            }
            return Vec3.Invalid;
        }

        private void HandOver()
        {
            Hero heir = _dueHeir;
            _dueHeir = null;
            try
            {
                if (PlayerEncounter.Current != null) PlayerEncounter.Finish(true);
                Hero before = Hero.MainHero;
                ApplyHeirSelectionAction.ApplyByRetirement(heir);
                FamilyPopups.HeroChanged(before);
            }
            catch (Exception e)
            {
                Log.Info($"retirement: the hand-over threw {e.GetType().Name}: {e.Message}\n{e.StackTrace}", onScreen: true);
            }
        }

        // ---------------------------------------------------------------- the way there

        /// <summary>A notable knows the way: a pin on the player's map (WorldMap), once.</summary>
        public class WayBehavior : CampaignBehaviorBase
        {
            public override void RegisterEvents() => CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);

            public override void SyncData(IDataStore dataStore) { }

            private void OnSessionLaunched(CampaignGameStarter starter)
            {
                starter.AddPlayerLine("cwe_hermit_way_ask", "hero_main_options", "cwe_hermit_way_told", "{=!}They say a hermit lives under Mount Erithrys. Where would I find him?", AskCondition, null);
                starter.AddDialogLine("cwe_hermit_way_tell", "cwe_hermit_way_told", "hero_main_options",
                    "{=!}Up the valley under the old volcano, where the caves are. Great lords have gone up there and not come back, and been happier for it, they say. Here, I'll mark it for you.", null, MarkIt);
            }

            private static bool AskCondition()
            {
                if (!Enabled || OpenWorldCampaignContext.Current == null || Hero.OneToOneConversationHero?.IsNotable != true) return false;
                Vec2 spot = RetreatScene();
                var fam = Campaign.Current.GetCampaignBehavior<WorldMap.TravelFamiliarityBehavior>();
                return spot.IsValid && fam != null && !fam.D.Pins.Any(p => (new Vec2(p.X, p.Y) - spot).Length < 50f);
            }

            private static void MarkIt()
            {
                Vec2 spot = RetreatScene();
                if (spot.IsValid) Campaign.Current.GetCampaignBehavior<WorldMap.TravelFamiliarityBehavior>()?.AddPin(spot);
                Log.Info($"retirement: the way marked on the map at ({spot.x:F0},{spot.y:F0})");
            }

            private static Vec2 RetreatScene()
            {
                Settlement retreat = Settlement.Find(RetreatId);
                return retreat == null ? Vec2.Invalid : LivingWorld.MapToScene(retreat.Position.ToVec2());
            }
        }
    }

    /// <summary>"Talk" to the hermit: he is no hero and none of a town's people, so neither talk handler takes him.</summary>
    public class HermitHandler : IInteractionHandler
    {
        public string Id => "hermit";

        public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
        {
            verb = GameTexts.FindText("str_ui_talk");
            return RetirementPlace.Enabled && target is Agent a && a == RetirementPlace.Instance?.Hermit && a.IsActive() &&
                   Campaign.Current?.ConversationManager?.IsConversationInProgress != true && Mission.Current?.Mode != MissionMode.Battle && Mission.Current?.Mode != MissionMode.Conversation;
        }

        public bool Interact(Agent player, IFocusable target) => target is Agent a && OpenWorldConversations.Instance != null && OpenWorldConversations.Instance.StartTalk(a);
    }
}
