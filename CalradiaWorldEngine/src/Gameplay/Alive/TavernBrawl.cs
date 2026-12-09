using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// Tavern brawls (ALIVE_WORLD.md 4.4), behind battle_settings alive_tavern: a patron in a tavern pocket (not the
    /// keeper, the barmaid, the musicians or the game host) has his own lines; answer him wrong -- "Watch where you're
    /// going, oaf." -- and it is a fist fight (<see cref="FistFights"/>: fists only, nobody dies, the watch breaks it up
    /// after 60 s). Outcomes: win, renown +1; lose, the purse is lighter (a tenth, up to 50); starting it is a witnessed
    /// crime (+2 with the town's realm). A friendlier patron can be stood a drink (5 denars, recent morale +1).
    /// </summary>
    public static class TavernBrawl
    {
        private static Agent _patron;
        internal static readonly bool WorldStatePatron = WorldStatics.Register("TavernBrawl._patron", () => _patron = null, () => _patron != null ? 1 : 0);
        private static Action _after;

        public static int Brawls { get; private set; }
        public static int Won { get; private set; }
        public static int Lost { get; private set; }
        public static string LastOutcome { get; private set; } = "";

        public static void AddDialogs(CampaignGameStarter st)
        {
            st.AddDialogLine("cwe_brawl_start", "start", "cwe_brawl", "{=!}{CWE_BRAWL_GREET}", IsPatron, null, 150);
            st.AddPlayerLine("cwe_brawl_drink", "cwe_brawl", "cwe_brawl_thanks", "{=cwe_brawl_drink}Let me buy you a drink. (5{GOLD_ICON})", null, Drink, 100, CanPay5);
            st.AddPlayerLine("cwe_brawl_insult", "cwe_brawl", "cwe_brawl_angry", "{=cwe_brawl_insult}Watch where you're going, oaf.", () => BrawlHere, Insult);
            st.AddPlayerLine("cwe_brawl_bye", "cwe_brawl", "close_window", "{=cwe_brawl_bye}Never mind.", null, null, 1);
            st.AddDialogLine("cwe_brawl_thanks", "cwe_brawl_thanks", "close_window", "{=cwe_brawl_thanks}Ha! A gentleman. Your health!", null, null);
            st.AddDialogLine("cwe_brawl_angry", "cwe_brawl_angry", "close_window", "{=cwe_brawl_angry}Oaf, is it? Outside's too far. Right here, then!", null, null);
        }

        /// <summary>tavern_brawl_room_cut: no brawl inside (the insult not offered, a cheat caught at dice only loses his stake) while its AI
        /// fighters do not fight back (fist_fights_ai_fight 0): batches 1-4 in Sargot's tavern room, nobody landed a blow on the player. The
        /// yard's brawl, on the town's navmesh, stays (its drinkers landed two, 20261125_095515).</summary>
        public static bool BrawlHere => !(BattleSettings.TavernBrawlRoomCut && !BattleSettings.FistFightsAiFight && Interiors.Interiors.IsInside);

        private static bool IsPatron()
        {
            if (!BattleSettings.AliveTavern || !TavernLife.PlayerAtTavern) return false;   // (the tavern's room, or its yard: alive_tavern_yard)
            Agent a = (Agent)Campaign.Current.ConversationManager.OneToOneConversationAgent;
            if (!IsPatron(a)) return false;
            _patron = a;
            string[] greet = { "Eh? What d'you want?", "You're in my light, friend.", "Another one for the road... what?", "Mind the bench, it wobbles." };
            MBTextManager.SetTextVariable("CWE_BRAWL_GREET", greet[Math.Abs(a.Index) % greet.Length]);
            return true;
        }

        public static bool IsPatron(Agent a)
        {
            if (a == null || !a.IsActive() || !a.IsHuman || a.IsMainAgent) return false;
            // Out of doors only a tavern yard's own drinkers are patrons (alive_tavern_yard), not whoever walks past the door.
            if ((BattleSettings.AliveTavernYard || BattleSettings.AliveTavernInnExtras) && !Interiors.Interiors.IsInside && TavernLife.Instance?.IsYardDrinker(a) != true) return false;
            if (!(a.Character is CharacterObject c) || c.IsHero) return false;
            switch (c.Occupation)
            {
                case Occupation.Tavernkeeper: case Occupation.TavernWench: case Occupation.Musician: case Occupation.TavernGameHost:
                case Occupation.Guard: case Occupation.PrisonGuard:
                    return false;
            }
            if (TavernLife.Instance?.GameHost == a) return false;
            return FistFights.Instance?.Fighting(a) != true;
        }

        private static bool CanPay5(out TextObject why)
        {
            why = null;
            if (Hero.MainHero.Gold >= 5) return true;
            why = new TextObject("{=cwe_alive_nocoin}You haven't the coin.");
            return false;
        }

        private static void Drink()
        {
            GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, 5, false);
            TaleWorlds.CampaignSystem.Party.MobileParty.MainParty.RecentEventsMorale += 1f;
            LastOutcome = "stood a drink";
        }

        private static void Insult()
        {
            Agent patron = _patron;
            _after = () => Start(patron);
        }

        /// <summary>A brawl to start once the talk has closed (a cheat caught at dice).</summary>
        internal static void StartSoon(Agent patron) => _after = () => Start(patron);

        /// <summary>The brawl itself (tests start it directly).</summary>
        public static FistFights.Fight Start(Agent patron)
        {
            Agent me = Agent.Main;
            if (patron == null || me == null || FistFights.Instance == null) return null;
            Settlement town = TavernLife.TavernTown;
            var sideA = new List<Agent> { me };
            var sideB = new List<Agent> { patron };
            TavernExtras.GatherSides(me, patron, sideA, sideB);   // (alive_tavern_group_brawl: friends join, the room backs off)
            // A yard's drinkers get up from their chairs to fight (alive_tavern_yard).
            TavernLife yard = TavernLife.Instance;
            foreach (Agent b in sideB)
            {
                try { if (yard != null && yard.IsYardDrinker(b) && b.IsUsingGameObject) b.StopUsingGameObject(false); }
                catch (Exception e) { Log.Info($"tavern brawl: {b.Name} could not leave his chair: {e.GetType().Name}: {e.Message}"); }
            }
            var fighters = sideB.ToList();
            FistFights.Fight f = FistFights.Instance.Start(sideA, sideB, winner => { Outcome(winner, town); Reseat(fighters); }, 60f, "tavern brawl");
            if (f == null) return null;
            Brawls++;
            Audio.ActionSounds.BrawlStarts(f, patron);   // (action_sounds, D108: the room's cheer, the keeper's yell)
            if (town?.MapFaction != null) ChangeCrimeRatingAction.Apply(town.MapFaction, 2f, true);
            InformationManager.DisplayMessage(new InformationMessage("The room clears a ring. Fists only!", Colors.Yellow));
            return f;
        }

        /// <summary>After a yard's brawl the drinkers still on their feet sit down again (the beaten stay on the ground).</summary>
        private static void Reseat(List<Agent> fighters)
        {
            TavernLife yard = TavernLife.Instance;
            if (yard == null || !yard.OutdoorOpen) return;
            foreach (Agent b in fighters)
                if (b != null && b.IsActive() && b.Health > b.HealthLimit * FistFights.OutAt + 0.5f) yard.ReseatDrinker(b);
        }

        private static void Outcome(int winner, Settlement town)
        {
            if (winner == 1)
            {
                Won++;
                GainRenownAction.Apply(Hero.MainHero, 1f, false);
                LastOutcome = "won the brawl: renown +1";
            }
            else if (winner == 2)
            {
                Lost++;
                int purse = Math.Min(50, Hero.MainHero.Gold / 10);
                if (purse > 0) GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, purse, false);
                LastOutcome = $"lost the brawl: {purse} denars the poorer";
            }
            else LastOutcome = "the watch broke it up";
            InformationManager.DisplayMessage(new InformationMessage(LastOutcome, winner == 1 ? Colors.Green : Colors.Yellow));
            Log.Info($"tavern brawl at {town?.Name}: {LastOutcome}");
            TavernExtras.Release();
        }

        /// <summary>Every mission tick (from <see cref="Happenings"/>): the brawl starts once the talk has closed.</summary>
        internal static void Tick()
        {
            Audio.ActionSounds.BrawlTick();   // (action_sounds: the crowd while it lasts)
            if (_after == null || Campaign.Current?.ConversationManager?.IsConversationInProgress == true) return;
            Action a = _after;
            _after = null;
            try { a(); } catch (Exception e) { Log.Info($"tavern brawl: {e.GetType().Name}: {e.Message}"); }
        }
    }
}
