using System.Collections.Generic;
using System.Linq;
using SandBox.Conversation.MissionLogics;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Interaction
{
    /// <summary>One kind of interaction with something in the world ("Talk", "Trade", "Enter").</summary>
    public interface IInteractionHandler
    {
        /// <summary>Short id for logs and tests ("talk").</summary>
        string Id { get; }

        /// <summary>Whether the player can do this to the target now; verb is the prompt's action ("Talk").</summary>
        bool CanInteract(Agent player, IFocusable target, out TextObject verb);

        /// <summary>Does it. Returns false when it did not happen after all.</summary>
        bool Interact(Agent player, IFocusable target);
    }

    /// <summary>
    /// The interaction framework: look at an agent or object within reach and get a prompt; press the use key to act.
    /// It rides the native focus system (MissionMainAgentInteractionComponent: a ray from the camera, reach checks),
    /// so the prompt is the native HUD's interaction prompt:
    /// <list type="bullet">
    /// <item>IsThereAgentAction tells the focus system an agent is interactable when a registered handler takes it;</item>
    /// <item>a FocusableObjectInformationProvider callback writes the handler's prompt ("[F] Talk");</item>
    /// <item>OnAgentInteraction (the use key on a focused agent) runs the handler; for a focused object the use key is
    /// read here.</item>
    /// </list>
    /// Handlers are registered once (<see cref="Register"/>); the first registered that accepts a target wins.
    /// MissionConversationLogic's own "talk to anyone" is switched off: talking is a handler like the others.
    /// </summary>
    public class InteractionHub : MissionLogic
    {
        private static readonly List<IInteractionHandler> Handlers = new List<IInteractionHandler>();

        /// <param name="first">Ahead of the handlers already registered (a narrow handler that must win over talk).</param>
        public static void Register(IInteractionHandler handler, bool first = false)
        {
            if (Handlers.Any(h => h.Id == handler.Id)) return;
            if (first) Handlers.Insert(0, handler);
            else Handlers.Add(handler);
        }

        /// <summary>Registers a handler ahead of the others: one for special targets (a quest's prisoner, an alley's
        /// people) that the general ones (talk) would otherwise take.</summary>
        public static void RegisterFirst(IInteractionHandler handler)
        {
            if (Handlers.All(h => h.Id != handler.Id)) Handlers.Insert(0, handler);
        }

        public static IReadOnlyList<IInteractionHandler> Registered => Handlers;

        public static InteractionHub Instance => Mission.Current?.GetMissionBehavior<InteractionHub>();

        public IFocusable Focused { get; private set; }
        public int Interactions { get; private set; }
        public string LastInteraction { get; private set; }

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnBehaviorInitialize()
        {
            base.OnBehaviorInitialize();
            Mission.FocusableObjectInformationProvider.AddInfoCallback(GetInteractionTexts);
        }

        public override void AfterStart()
        {
            Mission.GetMissionBehavior<MissionConversationLogic>()?.DisableStartConversation(true);
            Log.Info($"interaction: handlers {string.Join(", ", Handlers.Select(h => h.Id))}");
        }

        public override void OnRemoveBehavior()
        {
            // When the mission is finalized the provider has already dropped its callback lists (Mission.EndMissionInternal
            // calls OnFinalize, which nulls them): removing from them then threw inside MissionState.OnFinalize, and the game
            // went down leaving the world.
            if (Mission.CurrentState != Mission.State.Over) Mission.FocusableObjectInformationProvider?.RemoveInfoCallback(GetInteractionTexts);
            base.OnRemoveBehavior();
        }

        /// <summary>The handler that takes this target now, if any.</summary>
        public IInteractionHandler HandlerFor(IFocusable target, out TextObject verb)
        {
            verb = null;
            Agent me = Mission.MainAgent;
            if (me == null || target == null) return null;
            foreach (IInteractionHandler h in Handlers)
            {
                if (h.CanInteract(me, target, out verb)) return h;
            }
            return null;
        }

        /// <summary>The prompt shown for a target ("[F] Talk"), or null.</summary>
        public string Prompt(IFocusable target)
        {
            return HandlerFor(target, out TextObject verb) == null ? null : KeyAction(verb).ToString();
        }

        /// <summary>Acts on the target as the use key would (tests call this directly).</summary>
        public bool TryInteract(IFocusable target)
        {
            IInteractionHandler h = HandlerFor(target, out _);
            if (h == null) return false;
            bool done = h.Interact(Mission.MainAgent, target);
            if (done)
            {
                Interactions++;
                LastInteraction = h.Id;
                Log.Info($"interaction: {h.Id} with {(target as Agent)?.Name ?? target.GetType().Name}");
            }
            return done;
        }

        public override bool IsThereAgentAction(Agent userAgent, Agent otherAgent)
        {
            return userAgent == Mission.MainAgent && HandlerFor(otherAgent, out _) != null;
        }

        public override void OnAgentInteraction(Agent userAgent, Agent agent, sbyte agentBoneIndex)
        {
            if (userAgent == Mission.MainAgent) TryInteract(agent);
        }

        public override void OnFocusGained(Agent agent, IFocusable focusableObject, bool isInteractable)
        {
            Focused = focusableObject;
        }

        public override void OnFocusLost(Agent agent, IFocusable focusableObject)
        {
            if (Focused == focusableObject) Focused = null;
        }

        public override void OnMissionTick(float dt)
        {
            // Agents come through OnAgentInteraction; a focused object with no native use of its own comes here -- as does
            // a usable object the player can't use natively (a settlement door's PassageUsePoint: no campaign location).
            if (Focused == null || Focused is Agent || Mission.InputManager == null) return;
            if (Focused is UsableMissionObject u && (Mission.MainAgent == null || Mission.MainAgent.CanUseObject(u))) return;
            if (Mission.InputManager.IsGameKeyPressed(13)) TryInteract(Focused);
        }

        private void GetInteractionTexts(Agent requester, IFocusable focusable, bool isInteractable, out FocusableObjectInformation info)
        {
            info = default(FocusableObjectInformation);
            if (requester != Mission.MainAgent || Mission.Mode == MissionMode.Battle || Mission.Mode == MissionMode.Conversation) return;
            if (HandlerFor(focusable, out TextObject verb) == null) return;
            info.PrimaryInteractionText = focusable is Agent a ? Society.HeraldryLogic.NameFor(a) : focusable.GetDescriptionText(WeakGameEntity.Invalid, requester) ?? TextObject.GetEmpty();
            if (focusable is Agent who && QuestGiverTag.For(who) is string tag) info.PrimaryInteractionText = new TextObject("{=!}{NAME}" + tag).SetTextVariable("NAME", info.PrimaryInteractionText);   // the "!" over a quest giver's head
            info.SecondaryInteractionText = KeyAction(verb);
            info.IsActive = true;
        }

        private static TextObject KeyAction(TextObject verb)
        {
            TextObject t = GameTexts.FindText("str_key_action");
            t.SetTextVariable("KEY", GameTexts.FindText("str_ui_agent_interaction_use"));
            t.SetTextVariable("ACTION", verb);
            return t;
        }
    }
}
