using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// R-146 Phase 2, sieges by word (switch siege_by_dialogue), game-free (tests: SiegeWordRulesTests). The player's siege
    /// menus run unseen, and the player gives each order by talking: every line here runs one of native's own menu options
    /// (NativeMenuOption.Run: the option's own condition, then its consequence, as a click does), so native's checks and
    /// outcomes stay. The engines are ordered by word too (SetSiegeStrategy, which native's AdvanceStrategy then builds: the
    /// open-world player siege built nothing before, D151). Full table with the menus replaced: tools/design/LIVING_SIEGES.md.
    /// </summary>
    public static class SiegeWordRules
    {
        public enum Kind { Besiege, Build, Option, Leave }

        /// <summary>One thing the player can say: its dialogue id, words, the hidden menu it belongs to and the native option it
        /// runs (Build sets <see cref="Line.Strategy"/> instead). A native option that leads to another hidden menu (lift the
        /// siege, then "are you sure?") is a new decision the captain brings with that menu's question (<see cref="Asks"/>).</summary>
        public sealed class Line
        {
            public string Id, Text, Menu, Option, Strategy, Reply;
            public Kind Kind;
        }

        /// <summary>The fortification's outside menus: the besiege line runs their "town_besiege".</summary>
        public static readonly string[] OutsideMenus = { "town_outside", "castle_outside" };

        public const string SiegeMenu = "menu_siege_strategies";

        /// <summary>Native menus that live on unseen while siege_by_dialogue is on (the player's decisions in them are lines below).</summary>
        public static readonly HashSet<string> HiddenMenus = new HashSet<string>(StringComparer.Ordinal)
        {
            SiegeMenu, "menu_siege_strategies_break_siege", "continue_siege_after_attack", "join_siege_event", "join_sally_out",
            "request_meeting_with_besiegers", "menu_siege_safe_passage_accepted", "siege_attacker_left", "siege_attacker_defeated",
        };

        public static readonly Line[] Lines =
        {
            new Line { Id = "cwe_sw_besiege", Kind = Kind.Besiege, Menu = "town_outside|castle_outside", Option = "town_besiege",
                       Text = "Make camp. We besiege {CWE_SW_TOWN}.", Reply = "Aye, my lord. We'll pitch out of bowshot." },
            new Line { Id = "cwe_sw_build_storm", Kind = Kind.Build, Menu = SiegeMenu, Strategy = "PrepareAssault",
                       Text = "Build rams and ladders. We storm the walls.", Reply = "Rams and ladders it is. The men will be at it by noon." },
            new Line { Id = "cwe_sw_build_breach", Kind = Kind.Build, Menu = SiegeMenu, Strategy = "BreachWalls",
                       Text = "Build catapults. Break the walls first.", Reply = "Catapults, then. Those walls will come down." },
            new Line { Id = "cwe_sw_build_starve", Kind = Kind.Build, Menu = SiegeMenu, Strategy = "WearOutDefenders",
                       Text = "Wear them down. Hammer their walls and their men.", Reply = "We'll give them no rest, my lord." },
            new Line { Id = "cwe_sw_build_spare", Kind = Kind.Build, Menu = SiegeMenu, Strategy = "PreserveStrength",
                       Text = "Spare the men. Build only what keeps us safe.", Reply = "As you say. We'll sit tight and let hunger work." },
            new Line { Id = "cwe_sw_assault", Kind = Kind.Option, Menu = SiegeMenu, Option = "menu_siege_strategies_lead_assault",
                       Text = "Sound the horn. We go in.", Reply = "To arms! Sound the horn!" },
            new Line { Id = "cwe_sw_send", Kind = Kind.Option, Menu = SiegeMenu, Option = "menu_siege_strategies_order_troops",
                       Text = "Take the men in without me, captain.", Reply = "We'll take the walls for you, my lord." },
            new Line { Id = "cwe_sw_lift", Kind = Kind.Option, Menu = SiegeMenu, Option = "menu_siege_strategies_leave",
                       Text = "Strike camp. We lift the siege.", Reply = "Strike camp, my lord?" },
            new Line { Id = "cwe_sw_lift_yes", Kind = Kind.Leave, Menu = "menu_siege_strategies_break_siege", Option = "menu_siege_strategies_break_siege_go_on",
                       Text = "Yes. Burn what we can't carry.", Reply = "Aye. We march within the hour." },
            new Line { Id = "cwe_sw_lift_no", Kind = Kind.Option, Menu = "menu_siege_strategies_break_siege", Option = "menu_siege_strategies_break_siege_return",
                       Text = "No. We stay.", Reply = "Back to the works, then." },
            new Line { Id = "cwe_sw_leave_army", Kind = Kind.Option, Menu = SiegeMenu, Option = "menu_siege_strategies_leave_army",
                       Text = "My men and I are leaving the siege.", Reply = "We'll be on the road within the hour." },
            new Line { Id = "cwe_sw_sally", Kind = Kind.Option, Menu = SiegeMenu, Option = "menu_siege_strategies_sally_out_from_gate",
                       Text = "Open the gate. We ride out at them.", Reply = "Mount up! Open the gate!" },
            new Line { Id = "cwe_sw_breakout", Kind = Kind.Option, Menu = SiegeMenu, Option = "menu_siege_strategies_break_out_from_gate",
                       Text = "We break out through their lines.", Reply = "We'll cut our way through, my lord." },
            new Line { Id = "cwe_sw_herald", Kind = Kind.Option, Menu = SiegeMenu, Option = "menu_siege_strategies_request_parley",
                       Text = "Send a herald to their camp.", Reply = "I'll send him under a white cloth." },
            new Line { Id = "cwe_sw_stay", Kind = Kind.Option, Menu = "continue_siege_after_attack", Option = "continue_siege",
                       Text = "We stay. Keep the siege.", Reply = "Back to the works, then." },
            new Line { Id = "cwe_sw_go", Kind = Kind.Option, Menu = "continue_siege_after_attack", Option = "leave_siege",
                       Text = "We leave. Break camp.", Reply = "Aye, my lord." },
            new Line { Id = "cwe_sw_join", Kind = Kind.Option, Menu = "join_siege_event", Option = "join_siege_event",
                       Text = "We join the siege.", Reply = "Our tents go up beside theirs, then." },
            new Line { Id = "cwe_sw_join_no", Kind = Kind.Option, Menu = "join_siege_event", Option = "join_encounter_leave",
                       Text = "Not our fight. We ride on.", Reply = "Aye, my lord." },
            new Line { Id = "cwe_sw_sally_join", Kind = Kind.Option, Menu = "join_sally_out", Option = "join_siege_event",
                       Text = "I ride out with you.", Reply = "Good. At the horn, then." },
            new Line { Id = "cwe_sw_sally_stay", Kind = Kind.Option, Menu = "join_sally_out", Option = "join_siege_event_break_in",
                       Text = "I'll hold the walls.", Reply = "As you wish, my lord." },
            new Line { Id = "cwe_sw_meet", Kind = Kind.Option, Menu = "request_meeting_with_besiegers", Option = "request_meeting_with",
                       Text = "Ask for their commander.", Reply = "The herald goes now." },
            new Line { Id = "cwe_sw_meet_no", Kind = Kind.Leave, Menu = "request_meeting_with_besiegers", Option = "request_meeting_town_leave|request_meeting_castle_leave",
                       Text = "Forget the parley.", Reply = "As you say." },
            new Line { Id = "cwe_sw_passage", Kind = Kind.Leave, Menu = "menu_siege_safe_passage_accepted", Option = "menu_siege_safe_passage_accepted_leave",
                       Text = "Then we go, and quickly.", Reply = "They'll let us through." },
            new Line { Id = "cwe_sw_relieved_back", Kind = Kind.Option, Menu = "siege_attacker_left|siege_attacker_defeated", Option = "siege_attacker_left_return_to_settlement|siege_attacker_defeated_return_to_settlement",
                       Text = "Back inside, then.", Reply = "They're gone! Ring the bell!" },
            new Line { Id = "cwe_sw_relieved_leave", Kind = Kind.Leave, Menu = "siege_attacker_left|siege_attacker_defeated", Option = "siege_attacker_left_leave|siege_attacker_defeated_leave",
                       Text = "We ride out after them.", Reply = "Aye, my lord." },
        };

        /// <summary>What the captain says when he brings a hidden menu's decision to the player ({CWE_SW_TOWN}: the settlement).</summary>
        public static readonly Dictionary<string, string> Asks = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [SiegeMenu] = "The camp is ready for your orders, my lord.",
            ["menu_siege_strategies_break_siege"] = "The works will be lost, my lord. Are you sure?",
            ["continue_siege_after_attack"] = "Their field army is broken. Do we keep the siege?",
            ["join_siege_event"] = "Our people are besieging {CWE_SW_TOWN}. Do we join them?",
            ["join_sally_out"] = "The garrison means to sally. Are you with them?",
            ["request_meeting_with_besiegers"] = "Who should the herald ask for?",
            ["menu_siege_safe_passage_accepted"] = "They'll give us safe passage, my lord.",
            ["siege_attacker_left"] = "They're gone, my lord! They've broken camp!",
            ["siege_attacker_defeated"] = "They're beaten, my lord! The siege is broken!",
        };

        /// <summary>Alternatives "a|b" as a list.</summary>
        public static string[] Alternatives(string s) => string.IsNullOrEmpty(s) ? Array.Empty<string>() : s.Split('|');

        /// <summary>Whether a line belongs to the menu that is current (or, for the besiege line, to none: it opens the outside
        /// menu itself).</summary>
        public static bool Fits(Line l, string currentMenu)
        {
            if (l.Kind == Kind.Besiege) return currentMenu == null || Array.IndexOf(OutsideMenus, currentMenu) >= 0;
            return currentMenu != null && Array.IndexOf(Alternatives(l.Menu), currentMenu) >= 0;
        }

        /// <summary>The option of a line that the menu has (the first of its alternatives found by <paramref name="has"/>).</summary>
        public static string OptionIn(Line l, Func<string, bool> has)
        {
            foreach (string o in Alternatives(l.Option)) if (has(o)) return o;
            return null;
        }

        // ---- when the captain speaks up

        /// <summary>The captain rides up to offer the siege when an enemy fortification near the player has shut its gates
        /// against the host: within <see cref="OfferMetres"/> of its gate, not in a fight or a talk, and not again for
        /// <see cref="OfferAgainHours"/> game hours for that settlement after the player said no.</summary>
        public const float OfferMetres = 450f, OfferAgainHours = 12f;

        /// <summary>The captain brings a hidden decision (a hidden siege menu that is waiting on the player) after this many
        /// seconds, and again every <see cref="AskAgainSeconds"/> while it waits.</summary>
        public const float AskAfterSeconds = 4f, AskAgainSeconds = 90f;

        /// <summary>Lines that end the player's siege of a town: the captain then holds his offer to besiege it again as after a
        /// "Not now" (vc16: he offered it again 1 s after "Strike camp", the gates being shut).</summary>
        public static bool EndsSiege(string lineId) =>
            lineId == "cwe_sw_lift_yes" || lineId == "cwe_sw_leave_army" || lineId == "cwe_sw_go";

        public static bool OfferSiege(float metresToGate, bool atWar, bool alarmed, bool alreadyBesieged, double hoursSinceNo, bool busy) =>
            atWar && alarmed && !alreadyBesieged && !busy && metresToGate >= 0f && metresToGate <= OfferMetres && hoursSinceNo >= OfferAgainHours;

        public static bool BringDecision(string hiddenMenu, float secondsWaiting, float secondsSinceAsked, bool busy) =>
            hiddenMenu != null && HiddenMenus.Contains(hiddenMenu) && !busy && secondsWaiting >= AskAfterSeconds && secondsSinceAsked >= AskAgainSeconds;
    }
}
