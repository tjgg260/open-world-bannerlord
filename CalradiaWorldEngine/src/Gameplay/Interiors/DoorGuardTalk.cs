using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Interiors
{
    /// <summary>
    /// What the guards at a barred lord's hall or dungeon door (DoorGuards) say: native's own guard talk, its lines and
    /// their ids (GuardsCampaignBehavior's castle_guard_* and prison_guard_*), the bribe one of the player's answers --
    /// not a pop-up (playtest 2026-10-21: "the bribe should be a dialogue"). Native's lines cannot serve as they are:
    /// they find the castle guard by MissionAgentHandler's passage props (none in the world) and let the player in by
    /// ending the mission. Here the room and the verdict are InteriorAccess's, the bribe its Pay (BribeGuardsAction);
    /// paid, the guards step aside and the door opens.
    /// </summary>
    public sealed class DoorGuardTalk : CampaignBehaviorBase
    {
        private const string Gold = "{=!}<img src=\"General\\Icons\\Coin@2x\" extend=\"6\">";
        public static int Talks { get; private set; }

        public override void RegisterEvents() => CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, AddDialogs);

        public override void SyncData(IDataStore dataStore)
        {
        }

        /// <summary>The room the conversation's partner guards, and its settlement; null when he is no door guard.</summary>
        private static string Room(out Settlement s)
        {
            s = DoorGuards.Instance?.Visit;
            Agent a = Campaign.Current?.ConversationManager?.OneToOneConversationAgent as Agent;
            return s == null ? null : DoorGuards.Instance.LocationOf(a);
        }

        private static InteriorAccess.Verdict Verdict(out string room, out Settlement s)
        {
            room = Room(out s);
            return room == null ? new InteriorAccess.Verdict { Allowed = true } : InteriorAccess.Check(s.StringId, room);
        }

        private static void AddDialogs(CampaignGameStarter starter)
        {
            // (Priority over native's guard openers, which would also answer a man of the culture's guard troop.)
            starter.AddDialogLine("cwe_door_guard_start", "start", "cwe_door_guard_talk", "{=6SppoTum}Yes? What do you want?",
                () => { if (Room(out _) == null) return false; Talks++; return true; }, null, 300);
            starter.AddPlayerLine("cwe_door_guard_hall", "cwe_door_guard_talk", "cwe_door_guard_answer", "{=b2h3r1kL}I want to visit the lord's hall.",
                () => Room(out _) == "lordshall", null);
            starter.AddPlayerLine("cwe_door_guard_prison", "cwe_door_guard_talk", "cwe_door_guard_answer", "{=EGI6ztlH}I want to speak with a prisoner.",
                () => Room(out _) == "prison", null);
            starter.AddPlayerLine("cwe_door_guard_never", "cwe_door_guard_talk", "close_window", "{=D33fIGQe}Never mind.", null, null);

            // Let in after all (paid before, a rank since): the guards step aside.
            starter.AddDialogLine("cwe_door_guard_in", "cwe_door_guard_answer", "close_window", "{=bbroVUrD}Of course, my {?PLAYER.GENDER}lady{?}lord{\\?}.",
                () => Verdict(out _, out _).Allowed, () => DoorGuards.Instance?.Recheck());
            // The lord's hall, a bribe they would take: native's "we don't know you".
            starter.AddDialogLine("cwe_door_guard_hall_no", "cwe_door_guard_answer", "cwe_door_guard_bribe_hall",
                "{=rcoESVVz}Sorry, but we don't know you. We can't just let anyone in. (Not enough renown)",
                () => { InteriorAccess.Verdict v = Verdict(out string room, out _); return room == "lordshall" && v.Bribe > 0; }, null);
            starter.AddPlayerLine("cwe_door_guard_hall_bribe", "cwe_door_guard_bribe_hall", "cwe_door_guard_hall_bribed",
                "{=7wkHMnNM}Maybe {AMOUNT}{GOLD_ICON} will help you to remember me.", SetAmount, null, 100, CanPay);
            starter.AddPlayerLine("cwe_door_guard_hall_leave", "cwe_door_guard_bribe_hall", "close_window", "{=xatWDriV}Never mind then.", null, null);
            starter.AddDialogLine("cwe_door_guard_hall_bribed", "cwe_door_guard_hall_bribed", "close_window", "{=g5ofoKa8}Yeah... Now I remember you.", null, PayBribe);
            // The dungeon, a bribe they would take: native's prison guard and the purse "found a few paces away".
            starter.AddDialogLine("cwe_door_guard_prison_no", "cwe_door_guard_answer", "cwe_door_guard_prison_boss",
                "{=XN0XZAkI}I can't let you in. My {?SETTLEMENT_OWNER.GENDER}Lady{?}Lord{\\?} {SETTLEMENT_OWNER.NAME} would be furious.",
                () =>
                {
                    InteriorAccess.Verdict v = Verdict(out string room, out Settlement s);
                    if (room != "prison" || v.Bribe <= 0) return false;
                    Hero owner = s.OwnerClan?.Leader;
                    if (owner != null) Helpers.StringHelpers.SetCharacterProperties("SETTLEMENT_OWNER", owner.CharacterObject);
                    return owner != null;
                }, null);
            starter.AddPlayerLine("cwe_door_guard_prison_boss", "cwe_door_guard_prison_boss", "cwe_door_guard_prison_um",
                "{=k3b5KqSc}Come on now. I thought you were the boss here.", null, null);
            starter.AddPlayerLine("cwe_door_guard_prison_leave", "cwe_door_guard_prison_boss", "close_window", "{=D33fIGQe}Never mind.", null, null);
            starter.AddDialogLine("cwe_door_guard_prison_um", "cwe_door_guard_prison_um", "cwe_door_guard_bribe_prison", "{=JaAltoKP}Um... What are you saying?", null, null);
            starter.AddPlayerLine("cwe_door_guard_prison_bribe", "cwe_door_guard_bribe_prison", "cwe_door_guard_prison_bribed",
                "{=dY3Vazug}I found a purse with {AMOUNT}{GOLD_ICON} a few paces away. I reckon it belongs to you.", SetAmount, null, 100, CanPay);
            starter.AddPlayerLine("cwe_door_guard_prison_leave2", "cwe_door_guard_bribe_prison", "close_window", "{=D33fIGQe}Never mind.", null, null);
            starter.AddDialogLine("cwe_door_guard_prison_bribed", "cwe_door_guard_prison_bribed", "close_window",
                "{=fCrVeHP3}Ah! I was looking for this all day. How good of you to bring it back {?PLAYER.GENDER}madam{?}sir{\\?}. Well, now that I know what an honest {?PLAYER.GENDER}lady{?}man{\\?} you are, there can be no harm in letting you inside for a look. Go in.... Just so you know, though -- I'll be hanging onto the keys, in case you were thinking about undoing anyone's chains.",
                null, PayBribe);
            // No bribe will do (at war, a criminal, nobody inside): the reason, in the guard's mouth.
            starter.AddDialogLine("cwe_door_guard_no", "cwe_door_guard_answer", "close_window", "{=!}{CWE_GUARD_REFUSAL}",
                () =>
                {
                    InteriorAccess.Verdict v = Verdict(out string room, out _);
                    MBTextManager.SetTextVariable("CWE_GUARD_REFUSAL", Refusal(v, room));
                    return true;
                }, null);
        }

        private static TextObject Refusal(InteriorAccess.Verdict v, string room)
        {
            string r = v.Reason ?? "";
            if (r.Contains("no one in")) return new TextObject("{=RJtCakaG}There is nobody inside to receive you right now.");
            if (r.Contains("know your face")) return new TextObject("{=0UUCTaEj}We hear a lot of complaints about you lately. You better start behaving or you'll get yourself a good flogging.");
            if (r.Contains("disguise")) return new TextObject("{=P98iCLjl}Get out of my face, you vile beggar.");
            if (r.Contains("enemy")) return new TextObject("{=!}No enemy of ours goes in there. Move along.");
            return new TextObject(room == "prison" ? "{=!}Nobody goes down there without leave." : "{=!}You can't go in there.");
        }

        private static bool SetAmount()
        {
            InteriorAccess.Verdict v = Verdict(out _, out _);
            MBTextManager.SetTextVariable("AMOUNT", v.Bribe);
            MBTextManager.SetTextVariable("GOLD_ICON", Gold);
            return v.Bribe > 0 && !Campaign.Current.IsMainHeroDisguised;
        }

        private static bool CanPay(out TextObject explanation)
        {
            int bribe = Verdict(out _, out _).Bribe;
            explanation = new TextObject(Hero.MainHero.Gold < bribe ? "{=TP7rZTKs}You don't have {DENAR_AMOUNT}{GOLD_ICON} denars." : "{=hCavIm4G}You will pay {AMOUNT}{GOLD_ICON} denars.");
            explanation.SetTextVariable("DENAR_AMOUNT", bribe);
            explanation.SetTextVariable("AMOUNT", bribe);
            explanation.SetTextVariable("GOLD_ICON", Gold);
            return Hero.MainHero.Gold >= bribe;
        }

        private static void PayBribe()
        {
            InteriorAccess.Verdict v = Verdict(out string room, out Settlement s);
            if (room == null || v.Allowed || v.Bribe <= 0 || Hero.MainHero.Gold < v.Bribe) return;
            try { InteriorAccess.Pay(s, room, v.Bribe); }
            catch (Exception e) { Log.Info($"interiors: the guards' bribe failed: {e.GetType().Name}: {e.Message}"); }
        }
    }
}
