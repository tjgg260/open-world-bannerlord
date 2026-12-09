using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Audio;
using CalradiaWorldEngine.Gameplay.Camp;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Party;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Compat
{
    /// <summary>The people SaS's service needs in the world, picked from the host party's shown men: the sergeant and the paymaster.</summary>
    internal static class SaSPeople
    {
        private static Agent Pick(int skip)
        {
            MobileParty host = SaSBridge.Snapshot().Host;
            PartyPresence pp = PartyPresence.Instance;
            if (host == null || pp == null) return null;
            return pp.MenOf(host)
                .Where(a => a != null && a.IsActive() && a != Mission.Current?.MainAgent && a.Character is CharacterObject c && !c.IsHero)
                .OrderByDescending(a => ((CharacterObject)a.Character).Tier).ThenBy(a => a.Index).Skip(skip).FirstOrDefault();
        }

        public static Agent Sergeant() => Pick(0);
        public static Agent Paymaster() => Pick(1);
        public static Agent Quartermaster() => Pick(2);
        public static string SergeantName() => Sergeant()?.Name ?? "The sergeant";
    }

    /// <summary>compat_sas_world: the world's side of the service. Switches: compat_sas_world with sas_dawn_call, sas_ask_sergeant, sas_paymaster.</summary>
    internal static class SaSWorld
    {
        private static bool _registered;

        /// <summary>Campaign start, after ServeAsSoldierCompat.Detect: finds its API and sets the pay part up.</summary>
        public static void Start(CampaignGameStarter campaign, Action<CampaignBehaviorBase> add, HarmonyLib.Harmony harmony)
        {
            SaSBridge.Detect();
            if (!SaSBridge.Ready || !BattleSettings.CompatSasWorld) return;
            if (BattleSettings.SasPaymaster)
            {
                SaSPayBehavior.Apply(harmony);
                add(new SaSPayBehavior());
            }
        }

        /// <summary>Once, at host start: the two handlers. They are inert unless the service is on (their conditions say so).</summary>
        public static void RegisterHandlers()
        {
            if (_registered) return;
            _registered = true;
            InteractionHub.Register(new SergeantHandler());
            InteractionHub.Register(new PaymasterHandler());
            InteractionHub.Register(new QuartermasterHandler());
        }

        private const string WeaponsmithTalk = "weaponsmith";

        /// <summary>sas_quartermaster: the third-ranking man of the host party keeps the stores. Asking him opens SaS's own weaponsmith talk (its
        /// "a new weapon / helmet / body armour" choices and equipment screen) with him as the speaker; nothing of its kit rules is ours.</summary>
        private sealed class QuartermasterHandler : IInteractionHandler
        {
            public string Id => "sas_quartermaster";

            public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
            {
                verb = new TextObject("{=!}Visit the quartermaster");
                if (!BattleSettings.SasQuartermaster || !On || !(target is Agent a)) return false;
                if (Campaign.Current?.ConversationManager?.IsConversationInProgress == true) return false;
                Agent q = SaSPeople.Quartermaster();
                return q != null && q == a;
            }

            public bool Interact(Agent player, IFocusable target)
            {
                Agent qa = target as Agent;
                MobileParty host = SaSBridge.Snapshot().Host;
                if (!(qa?.Character is CharacterObject who) || host == null) return false;
                if (!SaSBridge.SetConversation(WeaponsmithTalk)) { Log.Info("sas quartermaster: SaS's conversation state is missing, nothing opened"); return false; }
                try
                {
                    var me = new ConversationCharacterData(CharacterObject.PlayerCharacter, PartyBase.MainParty, false, false, false, false, false, false);
                    var he = new ConversationCharacterData(who, host.Party, false, false, false, true, false, false);
                    CampaignMapConversation.OpenConversation(me, he);
                }
                catch (Exception e) { Log.Info($"sas quartermaster: opening SaS's weaponsmith talk failed: {e.GetType().Name}: {e.Message}"); }
                // (Its first line clears the state itself. If no talk began, the state must not stay: the next talk to anyone would open as the weaponsmith's.)
                if (Campaign.Current?.ConversationManager?.IsConversationInProgress != true)
                {
                    SaSBridge.ClearConversationIf(WeaponsmithTalk);
                    return false;
                }
                Log.Info($"sas quartermaster: {qa.Name} opened SaS's weaponsmith talk (sas_quartermaster)");
                return true;
            }
        }

        public static bool On => BattleSettings.CompatSasWorld && SaSBridge.Ready && SaSBridge.IsEnlisted;

        private sealed class SergeantHandler : IInteractionHandler
        {
            public string Id => "sas_sergeant";

            public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
            {
                verb = new TextObject("{=!}Ask for your service record");
                if (!BattleSettings.SasAskSergeant || !On || !(target is Agent a)) return false;
                Agent sgt = SaSPeople.Sergeant();
                if (sgt == null || sgt != a) return false;
                verb.SetTextVariable("NAME", a.Name);
                return true;
            }

            public bool Interact(Agent player, IFocusable target)
            {
                SaSBridge.Snap s = SaSBridge.Snapshot();
                if (!s.Ok) return false;
                var ledger = SaSPayBehavior.Instance?.Ledger;
                string who = (target as Agent)?.Name ?? "The sergeant";
                foreach (string line in SaSWorldText.Record(s.RankName, s.DaysServed, s.Xp, s.XpForNext, s.Officer, s.DutyId, s.DailyWage, ledger?.Owed ?? 0, ledger?.PaidTotal ?? 0, s.TermDaysLeft))
                    SaSPayBehavior.Say($"{who}: \"{line}\"");
                return true;
            }
        }

        private sealed class PaymasterHandler : IInteractionHandler
        {
            public string Id => "sas_paymaster";

            public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
            {
                verb = new TextObject("{=!}Collect your pay");
                if (!BattleSettings.SasPaymaster || !On || !SaSPayBehavior.Holding || !(target is Agent a)) return false;
                SaSPayBehavior pay = SaSPayBehavior.Instance;
                if (pay == null || !pay.Ledger.Due(SaSPayBehavior.Today)) return false;
                Agent pm = SaSPeople.Paymaster();
                return pm != null && pm == a;
            }

            public bool Interact(Agent player, IFocusable target)
            {
                SaSPayBehavior pay = SaSPayBehavior.Instance;
                if (pay == null || !pay.Ledger.Due(SaSPayBehavior.Today)) return false;
                int n = pay.CollectAtTable();
                if (n <= 0) return false;
                ActionSounds.BodySearched(true);   // (the purse's clink)
                SaSPayBehavior.Say($"{(target as Agent)?.Name ?? "The paymaster"}: \"{SaSWorldText.CountedPay(n)}\"");
                Log.Info($"sas pay: {n} denars counted at the paymaster's table (sas_paymaster)");
                return true;
            }
        }
    }

    /// <summary>compat_sas_world, <c>sas_dawn_call</c>: at dawn the sergeant names the day's duty aloud, once, when the army has halted or camped.</summary>
    public sealed class SaSWorldLogic : MissionLogic
    {
        private float _next;
        private int _calledDay = -1;
        public static int Calls;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            if ((_next -= dt) > 0f) return;
            _next = 2f;
            try
            {
                Events();
                if (!SaSWorld.On) return;
                int day = (int)CampaignTime.Now.ToDays;
                if (BattleSettings.SasDutyScenes) AtPost(day);
                if (!BattleSettings.SasDawnCall) return;
                float hour = CampaignTime.Now.CurrentHourInDay;
                if (hour < 5f || hour >= 10f || day == _calledDay) return;
                if (!ServeAsSoldierCompat.ArmyHalted(MobileParty.MainParty)) return;   // (on the march there is no call: the camp's)
                SaSBridge.Snap s = SaSBridge.Snapshot();
                if (!s.Ok) return;
                _calledDay = day;
                Calls++;
                string who = SaSPeople.SergeantName();
                SaSPayBehavior.Say($"{who}: \"{SaSWorldText.DawnCall(s.RankName, s.DutyId)}\"");
                if (BattleSettings.SasDutyScenes && PostPoint(s, out SaSWorldText.Post post, out Vec2 at))
                {
                    Vec2 me = Mission.MainAgent != null ? Mission.MainAgent.Position.AsVec2 : MobileParty.MainParty.GetPosition2D;
                    string line = SaSWorldText.PostLine(post, at.x - me.x, at.y - me.y);
                    if (line.Length > 0) { SaSPayBehavior.Say($"{who}: \"{line}\""); PostLines++; }
                }
            }
            catch (Exception e) { _next = 30f; Log.Info($"sas dawn call: {e.GetType().Name}: {e.Message}"); }
        }

        public static int PostLines, PostWords, FarewellWords, PromotionWords;
        private int _postDay = -1;

        /// <summary>The place of the player's duty in the host's camp: the picket, the nearest cooking fire, the wounded tent, the quartermaster's stores.</summary>
        private static bool PostPoint(SaSBridge.Snap s, out SaSWorldText.Post post, out Vec2 at)
        {
            at = Vec2.Zero;
            post = SaSWorldText.PostOf(s.DutyId);
            if (post == SaSWorldText.Post.None || s.Host == null) return false;
            AiCamps.Site site = AiCamps.Instance?.SiteOf(s.Host);
            if (site == null) return false;
            Vec2 me = Mission.Current?.MainAgent != null ? Mission.Current.MainAgent.Position.AsVec2 : site.Centre;
            switch (post)
            {
                case SaSWorldText.Post.Picket: at = site.Picket; return true;
                case SaSWorldText.Post.Fire:
                    if (site.Fires.Count == 0) return false;
                    at = site.Fires.OrderBy(f => (f - me).LengthSquared).First();
                    return true;
                case SaSWorldText.Post.Medic:
                    if (!site.Medic || site.Wounded.Count == 0) return false;
                    at = site.Wounded[0].At.AsVec2;
                    return true;
                case SaSWorldText.Post.Stores:
                    Agent q = SaSPeople.Quartermaster();
                    if (q == null) return false;
                    at = q.Position.AsVec2;
                    return true;
            }
            return false;
        }

        /// <summary>sas_duty_scenes: once a day, when he stands at his post, a word from the nearest man of the line.</summary>
        private void AtPost(int day)
        {
            if (day == _postDay || Mission.MainAgent == null) return;
            if (!ServeAsSoldierCompat.ArmyHalted(MobileParty.MainParty)) return;
            SaSBridge.Snap s = SaSBridge.Snapshot();
            if (!s.Ok || !PostPoint(s, out SaSWorldText.Post post, out Vec2 at)) return;
            if ((at - Mission.MainAgent.Position.AsVec2).Length > 8f) return;
            string word = SaSWorldText.AtPost(post);
            if (word.Length == 0) return;
            _postDay = day;
            PostWords++;
            SaSPayBehavior.Say($"{SaSPeople.SergeantName()}: \"{word}\"");
        }

        /// <summary>sas_farewell, sas_promotion_word: the sergeant's word after SaS's own promotion talk and at the end of service.</summary>
        private static void Events()
        {
            while (SaSBridge.TryTakeEvent(out string id, out string outcome, out string sergeant))
            {
                if (id == "promoted" && BattleSettings.SasPromotionWord)
                {
                    SaSBridge.Snap s = SaSBridge.Snapshot();
                    SaSPayBehavior.Say($"{sergeant}: \"{SaSWorldText.PromotionWord(s.Ok ? s.RankName : "")}\"");
                    PromotionWords++;
                }
                else if (id == "service_ended" && BattleSettings.SasFarewell)
                {
                    string line = SaSWorldText.Farewell(outcome);
                    if (line.Length == 0) continue;
                    SaSPayBehavior.Say($"{sergeant}: \"{line}\"");
                    FarewellWords++;
                }
            }
        }
    }
}
