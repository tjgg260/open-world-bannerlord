using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.WorldStory
{
    /// <summary>One line of the campaign's history. <see cref="Heard"/> is whether the player has had it yet: the book shows what they know.</summary>
    public sealed class ChronicleEntry
    {
        public int Id;
        public double Hours;
        public WorldEventKind Kind;
        public int Weight;
        public string Text;
        public string Hero, Clan, Kingdom, Kingdom2, Settlement, Source;
        public float X, Y;
        /// <summary>The knowledge fact that carries it (native's own log fact when there is one, else one of ours): 0 = none.</summary>
        public int FactId;
        public bool Heard;
        public double HeardHours;
        public string HeardFrom;
    }

    /// <summary>
    /// The ledger of what happened, and how it is written. Every line is a template filled from what happened and from what the ledger already
    /// holds, so a town taken twice says so, a king's death says how long the reign was, a rising in a town hungry last month says why. Nothing is
    /// scripted: two campaigns differ because their events differ. Lines have stable ids for translation.
    /// </summary>
    internal static class Chronicle
    {
        public const int MaxEntries = 1500;

        /// <summary>Text with its id and values (a TextObject's own filling: the tokens survive translation).</summary>
        public static string T(string text, params (string Key, string Value)[] vars)
        {
            var t = new TextObject(text);
            foreach ((string k, string v) in vars) t.SetTextVariable(k, v ?? "");
            return t.ToString();
        }

        public static ChronicleEntry Write(StoryData d, WorldEvent e)
        {
            if (e.Weight <= 0)
            {
                d.Minor.Add(e);
                return null;
            }
            string text = Line(d, e);
            if (text != null) text = System.Text.RegularExpressions.Regex.Replace(text, @"([.!?])([A-Z])", "$1 $2");   // (a text id eats the space that opens a sentence added on)
            if (string.IsNullOrEmpty(text)) return null;
            var entry = new ChronicleEntry
            {
                Id = d.NextEntry++, Hours = e.Hours, Kind = e.Kind, Weight = e.Weight, Text = text, Hero = e.Hero, Clan = e.Clan, Kingdom = e.Kingdom, Kingdom2 = e.Kingdom2,
                Settlement = e.Settlement, Source = e.Source, X = e.X, Y = e.Y,
            };
            d.Entries.Add(entry);
            if (d.Entries.Count > MaxEntries)
            {
                // The smaller news goes first: a reign's start and end stay in the book.
                ChronicleEntry oldest = d.Entries.FirstOrDefault(x => x.Weight <= 1) ?? d.Entries[0];
                d.Entries.Remove(oldest);
            }
            Log.Info($"chronicle: {Date(e.Hours)}: {text}");
            return entry;
        }

        // ---------------------------------------------------------------- reading the ledger

        private static IEnumerable<ChronicleEntry> Past(StoryData d, WorldEventKind kind) => d.Entries.Where(x => x.Kind == kind);

        public static ChronicleEntry Last(StoryData d, WorldEventKind kind, Func<ChronicleEntry, bool> where)
        {
            for (int i = d.Entries.Count - 1; i >= 0; i--)
            {
                ChronicleEntry x = d.Entries[i];
                if (x.Kind == kind && where(x)) return x;
            }
            return null;
        }

        public static bool Recently(StoryData d, WorldEventKind kind, string settlement, double days, double now) =>
            settlement != null && d.Entries.Any(x => x.Kind == kind && x.Settlement == settlement && now - x.Hours < days * 24);

        public static string Date(double hours)
        {
            CampaignTime t = CampaignTime.Hours((float)hours);
            return $"{t.GetSeasonOfYear} {t.GetYear}, day {t.GetDayOfSeason + 1}";
        }

        /// <summary>How long, in the campaign's own calendar: 7 days a week, 21 a season, 84 a year.</summary>
        public static string Span(double hours)
        {
            double days = hours / 24.0;
            if (days < 2) return "a day or so";
            if (days < 14) return $"{Math.Round(days):F0} days";
            int year = CampaignTime.DaysInYear, season = CampaignTime.DaysInSeason;
            if (days < season * 2) return $"{Math.Round(days / CampaignTime.DaysInWeek):F0} weeks";
            if (days < year * 1.5) return $"{Math.Round(days / season):F0} seasons";
            return $"{Math.Round(days / year):F0} years";
        }

        private static string Pick(WorldEvent e, params string[] options)
        {
            int seed = 17;
            foreach (char c in (e.Hero ?? e.Clan ?? e.Settlement ?? e.Kingdom ?? "") + e.Kind) seed = seed * 31 + c;
            seed += (int)(e.Hours / 24.0);
            return options[(seed & 0x7fffffff) % options.Length];
        }

        private static string Ordinal(int n)
        {
            switch (n)
            {
                case 2: return "second";
                case 3: return "third";
                case 4: return "fourth";
                case 5: return "fifth";
                default: return n + "th";
            }
        }

        /// <summary>Who the realm is fighting now, for a line that happens in the middle of it.</summary>
        private static string AtWarWith(string realmId)
        {
            Kingdom k = Kingdom.All.FirstOrDefault(x => x.StringId == realmId);
            if (k == null || k.IsEliminated) return null;
            Kingdom foe = k.FactionsAtWarWith.OfType<Kingdom>().Where(x => !x.IsEliminated).OrderByDescending(x => x.CurrentTotalStrength).FirstOrDefault();
            return foe?.Name?.ToString();
        }

        private static string Reign(StoryData d, WorldEvent e)
        {
            ChronicleEntry began = d.Entries.LastOrDefault(x => x.Kingdom == e.Kingdom && (x.Kind == WorldEventKind.SuccessionDecided || x.Kind == WorldEventKind.RulingHouseChanged || x.Kind == WorldEventKind.KingdomRose) && x.Hero == e.Hero);
            return began == null ? "" : T("{=cwe_ws_c_reign} The reign had lasted {SPAN}.", ("SPAN", Span(e.Hours - began.Hours)));
        }

        /// <summary>What a town had been through, when something has been brewing there.</summary>
        private static string Because(StoryData d, WorldEvent e)
        {
            double now = e.Hours;
            if (Recently(d, WorldEventKind.TownStarving, e.Settlement, 30, now)) return T("{=cwe_ws_c_because_hungry} It had gone hungry not a month before, and no one had come.");
            ChronicleEntry sack = Last(d, WorldEventKind.TownSacked, x => x.Settlement == e.Settlement && now - x.Hours < 63 * 24);
            if (sack != null) return T("{=cwe_ws_c_because_sacked} The sack {SPAN} earlier had not been forgiven.", ("SPAN", Span(now - sack.Hours)));
            ChronicleEntry taken = Last(d, WorldEventKind.TownTaken, x => x.Settlement == e.Settlement && now - x.Hours < 42 * 24);
            if (taken != null) return T("{=cwe_ws_c_because_taken} It had been in its new masters' hands for only {SPAN}.", ("SPAN", Span(now - taken.Hours)));
            return "";
        }

        // ---------------------------------------------------------------- the lines

        private static string Line(StoryData d, WorldEvent e)
        {
            string who = e.HeroName ?? "", other = e.OtherName ?? "", clan = e.ClanName ?? "", realm = e.KingdomName ?? "", realm2 = e.Kingdom2Name ?? "", town = e.SettlementName ?? "";
            switch (e.Kind)
            {
                case WorldEventKind.RulerDied:
                {
                    string war = AtWarWith(e.Kingdom);
                    string warLine = war != null ? T("{=cwe_ws_c_at_war} The realm was at war with {FOE} at the time.", ("FOE", war)) : "";
                    return Death(e, who, other, realm, true) + Reign(d, e) + warLine;
                }
                case WorldEventKind.LordDied:
                    return Death(e, who, other, clan, false);
                case WorldEventKind.SuccessionOpened:
                    return T(Pick(e, "{=cwe_ws_c_vote1}The lords of {REALM} gathered to choose who should rule them.", "{=cwe_ws_c_vote2}With the throne of {REALM} empty, its great families sent for one another."), ("REALM", realm));
                case WorldEventKind.SuccessionDecided:
                {
                    ChronicleEntry dead = Last(d, WorldEventKind.RulerDied, x => x.Kingdom == e.Kingdom);
                    bool kept = dead != null && dead.Clan == e.Clan;
                    bool lost = dead != null && dead.Clan != e.Clan;
                    string tail = kept ? T("{=cwe_ws_c_kept} The throne stayed in the family.") :
                        lost ? T("{=cwe_ws_c_lost} The old ruling house had lost it.") : "";
                    return T("{=cwe_ws_c_chosen}{WHO} of {CLAN} was chosen to rule {REALM}.", ("WHO", who), ("CLAN", clan), ("REALM", realm)) + tail;
                }
                case WorldEventKind.RulingHouseChanged:
                    return T("{=cwe_ws_c_house}Rule of {REALM} passed to {WHO} of {CLAN}.", ("WHO", who), ("CLAN", clan), ("REALM", realm));
                case WorldEventKind.RebellionRose:
                    return T(Pick(e, "{=cwe_ws_c_rise1}{TOWN} rose against {REALM} and opened its gates to {WHO}.", "{=cwe_ws_c_rise2}The men of {TOWN} threw out the garrison of {REALM} and followed {WHO}."),
                        ("TOWN", town), ("REALM", realm), ("WHO", who)) + Because(d, e);
                case WorldEventKind.RebelsSettled:
                    return T("{=cwe_ws_c_settled}{WHO} had held {TOWN} for a month, and people began to call the rebels {CLAN}.", ("WHO", who), ("TOWN", town), ("CLAN", clan));
                case WorldEventKind.KingdomRose:
                    return T("{=cwe_ws_c_realm_new}{WHO} of {CLAN} proclaimed a new realm: {REALM}.", ("WHO", who), ("CLAN", clan), ("REALM", realm));
                case WorldEventKind.KingdomFell:
                {
                    ChronicleEntry lost = Last(d, WorldEventKind.TownTaken, x => x.Kingdom2 == e.Kingdom);
                    string tail = lost != null ? T("{=cwe_ws_c_fell_last} {TOWN} had been the last of it to fall, {SPAN} before.", ("TOWN", NameOf(lost.Settlement)), ("SPAN", Span(e.Hours - lost.Hours))) : "";
                    return T("{=cwe_ws_c_fell}{REALM} was no more.", ("REALM", realm)) + tail;
                }
                case WorldEventKind.ClanDefected:
                {
                    int n = Past(d, WorldEventKind.ClanDefected).Count(x => x.Kingdom2 == e.Kingdom2 && e.Hours - x.Hours < CampaignTime.DaysInYear * 24) + 1;
                    string tail = n > 1 ? T("{=cwe_ws_c_nth} They were the {NTH} house to go this year.", ("NTH", Ordinal(n))) : "";
                    return T("{=cwe_ws_c_defect}{CLAN} went over from {OLD} to {REALM}.", ("CLAN", clan), ("OLD", realm2), ("REALM", realm)) + tail;
                }
                case WorldEventKind.ClanJoined:
                    return T("{=cwe_ws_c_join}{CLAN} swore to {REALM}.", ("CLAN", clan), ("REALM", realm));
                case WorldEventKind.ClanLeft:
                    return e.Detail == "LeaveWithRebellion"
                        ? T("{=cwe_ws_c_left_war}{CLAN} broke with {REALM} and took up arms against it.", ("CLAN", clan), ("REALM", realm))
                        : T("{=cwe_ws_c_left}{CLAN} broke with {REALM}.", ("CLAN", clan), ("REALM", realm));
                case WorldEventKind.ClanExpelled:
                    return e.Detail;
                case WorldEventKind.ClanFell:
                    return e.Detail == "rebel"
                        ? T("{=cwe_ws_c_rebels_gone}The rising of {CLAN} was over, and its people scattered.", ("CLAN", clan))
                        : T("{=cwe_ws_c_clan_gone}{CLAN} came to an end.", ("CLAN", clan));
                case WorldEventKind.WarBegan:
                {
                    ChronicleEntry peace = Last(d, WorldEventKind.PeaceMade, x => Pair(x, e));
                    string tail = peace != null ? T("{=cwe_ws_c_war_again} The peace had held {SPAN}.", ("SPAN", Span(e.Hours - peace.Hours))) : "";
                    return T("{=cwe_ws_c_war}War began between {REALM} and {OTHER}.", ("REALM", realm), ("OTHER", realm2)) + tail;
                }
                case WorldEventKind.PeaceMade:
                {
                    ChronicleEntry war = Last(d, WorldEventKind.WarBegan, x => Pair(x, e));
                    string tail = war != null ? T("{=cwe_ws_c_peace_after} The war had lasted {SPAN}.", ("SPAN", Span(e.Hours - war.Hours))) : "";
                    return T("{=cwe_ws_c_peace}{REALM} and {OTHER} made peace.", ("REALM", realm), ("OTHER", realm2)) + tail;
                }
                case WorldEventKind.TownBesieged:
                    return realm2.Length > 0
                        ? T("{=cwe_ws_c_siege}The host of {OTHER} sat down before {TOWN}.", ("OTHER", realm2), ("TOWN", town))
                        : T("{=cwe_ws_c_siege_nobody}{TOWN} was put under siege.", ("TOWN", town));
                case WorldEventKind.TownTaken:
                {
                    int n = Past(d, WorldEventKind.TownTaken).Count(x => x.Settlement == e.Settlement) + 1;
                    string tail = n > 1 ? T("{=cwe_ws_c_taken_nth} It was the {NTH} time it had changed hands by force.", ("NTH", Ordinal(n))) : "";
                    return T("{=cwe_ws_c_taken}{TOWN} fell to {REALM}{FROM}.", ("TOWN", town), ("REALM", realm.Length > 0 ? realm : other), ("FROM", realm2.Length > 0 ? T("{=cwe_ws_c_taken_from}, taken from {OLD}", ("OLD", realm2)) : "")) + tail;
                }
                case WorldEventKind.TownSacked:
                    return e.Detail == "Devastate"
                        ? T("{=cwe_ws_c_waste}{TOWN} was laid waste after its fall.", ("TOWN", town))
                        : T("{=cwe_ws_c_sack}{TOWN} was pillaged after its fall.", ("TOWN", town));
                case WorldEventKind.TownStarving:
                    return e.Detail == "siege"
                        ? T("{=cwe_ws_c_hungry_siege}Inside the siege lines, {TOWN} ran out of bread.", ("TOWN", town))
                        : T(Pick(e, "{=cwe_ws_c_hungry1}{TOWN} ran out of bread.", "{=cwe_ws_c_hungry2}The granaries of {TOWN} stood empty."), ("TOWN", town));
                case WorldEventKind.TownRestive:
                    return T("{=cwe_ws_c_restive}{TOWN} grew restive, and the garrison stopped walking the streets alone.", ("TOWN", town)) + Because(d, e);
                case WorldEventKind.RulerCaptured:
                    return other.Length > 0
                        ? T("{=cwe_ws_c_captured}{WHO} of {REALM} was taken prisoner by {OTHER}.", ("WHO", who), ("REALM", realm), ("OTHER", other))
                        : T("{=cwe_ws_c_captured_nobody}{WHO} of {REALM} was taken prisoner.", ("WHO", who), ("REALM", realm));
                case WorldEventKind.RulerFreed:
                    return T("{=cwe_ws_c_freed}{WHO} of {REALM} came home from captivity.", ("WHO", who), ("REALM", realm));
                case WorldEventKind.HeirBorn:
                    return T("{=cwe_ws_c_born}A child, {WHO}, was born to {OTHER} of the ruling house of {REALM}.", ("WHO", who), ("OTHER", other), ("REALM", realm));
                case WorldEventKind.HeirOfAge:
                    return T("{=cwe_ws_c_of_age}{WHO} of the ruling house of {REALM} came of age.", ("WHO", who), ("REALM", realm));
                case WorldEventKind.RoyalMarriage:
                    return T("{=cwe_ws_c_married}{WHO} and {OTHER} were married, and the houses of {REALM} and {OLD} drew closer.", ("WHO", who), ("OTHER", other), ("REALM", realm), ("OLD", realm2.Length > 0 ? realm2 : realm));
                case WorldEventKind.FactionFormed:
                    return Faction(e, who, clan, realm);
                case WorldEventKind.CivilWarBegan:
                    return T("{=cwe_ws_c_civil_war}Civil war in {REALM}: {WHO} of {CLAN} took the field against the throne.", ("REALM", realm), ("WHO", who), ("CLAN", clan));
                case WorldEventKind.FactionEnded:
                    return T("{=cwe_ws_c_faction_end}The party around {CLAN} in {REALM} broke up.", ("CLAN", clan), ("REALM", realm));
                case WorldEventKind.PlayerDeed:
                    return e.Detail;
                case WorldEventKind.ClaimWhispered:
                    return Whisper(e, who, realm);
                case WorldEventKind.ClaimDeclared:
                    return T("{=cwe_ws_c_declared}{WHO} said it openly: the throne of {REALM} was theirs by right, and {RULER} had no claim to it.", ("WHO", who), ("REALM", realm), ("RULER", other));
                case WorldEventKind.ClaimPressed:
                    return e.Detail == "rising"
                        ? T("{=cwe_ws_c_press_rise}{TOWN} rose for {WHO}, who stepped out of nowhere with a story that half the town wanted to believe.", ("TOWN", town), ("WHO", who))
                        : T("{=cwe_ws_c_press}{WHO} and their friends left {REALM} and took up arms against {RULER}. It was war for the throne.", ("WHO", who), ("REALM", realm), ("RULER", other));
                case WorldEventKind.ClaimRealm:
                    return T("{=cwe_ws_c_held}The rising held. {WHO} proclaimed a realm.", ("WHO", who));
                case WorldEventKind.ClaimFailed:
                    return T("{=cwe_ws_c_failed}{WHO}'s claim on {REALM} came to nothing: {WHY}. {RULER} did not forget it.", ("WHO", who), ("REALM", realm), ("WHY", e.Detail), ("RULER", other));
                case WorldEventKind.ClaimLost:
                    return e.Detail == "submitted"
                        ? T("{=cwe_ws_c_lost_sub}{WHO}'s war for {REALM} was over: the lords who followed went back on their knees to {RULER}.", ("WHO", who), ("REALM", realm), ("RULER", other))
                        : T("{=cwe_ws_c_lost_gone}{WHO}'s cause was finished, and what had been won was lost again.", ("WHO", who));
                case WorldEventKind.ClaimWon:
                    return e.Detail == "merged"
                        ? T("{=cwe_ws_c_won_merged}The last lords of {REALM} swore to {WHO}. The war for the throne was won.", ("REALM", realm), ("WHO", who))
                        : T("{=cwe_ws_c_won_gone}{WHO} had outlasted {REALM}. Nobody was left to dispute it.", ("WHO", who), ("REALM", realm));
                case WorldEventKind.ClaimSettled:
                    return T("{=cwe_ws_c_settled_war}Neither side could finish it. {WHO} and {RULER} made peace, and {REALM} stayed split.", ("WHO", who), ("RULER", other), ("REALM", realm));
                case WorldEventKind.ClaimPassed:
                    return T("{=cwe_ws_c_passed}{WHO} took up the family's claim on {REALM}.", ("WHO", who), ("REALM", realm));
                case WorldEventKind.RulerDeposed:
                    return T("{=cwe_ws_c_deposed}{RULER} no longer ruled {REALM}: too many of its lords had gone over, and {WHO} sat in the high seat.", ("RULER", other), ("REALM", realm), ("WHO", who));
                case WorldEventKind.RulerFailing:
                    if (e.Detail == "recovered") return T("{=cwe_ws_c_recovered}{WHO} of {REALM} got up from a sickbed, to the disappointment of some.", ("WHO", who), ("REALM", realm));
                    if (e.Detail == "wounds") return T("{=cwe_ws_c_wounded}{WHO} of {REALM} had been carried back from the fighting around {TOWN}, and the surgeons had stopped talking.", ("WHO", who), ("REALM", realm), ("TOWN", town));
                    return T("{=cwe_ws_c_ailing}{WHO} of {REALM} had taken to bed with a fever. No one was allowed to see the patient.", ("WHO", who), ("REALM", realm));
                case WorldEventKind.RulerPlot:
                    return T("{=cwe_ws_c_plot}Those close to {WHO} of {REALM} began to taste the food first. People spoke of {OTHER}, though not loudly.", ("WHO", who), ("REALM", realm), ("OTHER", other));
                case WorldEventKind.RealmAbsorbed:
                    return T("{=cwe_ws_c_absorbed}{OLD} gave up going it alone, and its lords swore to {REALM}.", ("OLD", realm2), ("REALM", realm));
                case WorldEventKind.RivalRose:
                    return Rival(e, who, clan, realm, town);
            }
            return null;
        }

        private static bool Pair(ChronicleEntry x, WorldEvent e) => x.Kingdom == e.Kingdom && x.Kingdom2 == e.Kingdom2 || x.Kingdom == e.Kingdom2 && x.Kingdom2 == e.Kingdom;

        private static string NameOf(string settlementId) => TaleWorlds.CampaignSystem.Settlements.Settlement.Find(settlementId ?? "")?.Name?.ToString() ?? "its last stronghold";

        private static string Death(WorldEvent e, string who, string by, string of, bool ruler)
        {
            string byLine = by.Length > 0 ? " " + T("{=cwe_ws_c_by}at the hands of {BY}", ("BY", by)) : "";
            switch (e.Detail)
            {
                case "DiedInBattle": return T(Pick(e, "{=cwe_ws_c_d_battle1}{WHO} of {OF} fell in battle{BY_LINE}.", "{=cwe_ws_c_d_battle2}{WHO} of {OF} went into the fight and did not come out{BY_LINE}."), ("WHO", who), ("OF", of), ("BY_LINE", byLine));
                case "WoundedInBattle": return T("{=cwe_ws_c_d_wounds}{WHO} of {OF} died of wounds.", ("WHO", who), ("OF", of));
                case "Executed":
                case "ExecutionAfterMapEvent": return T("{=cwe_ws_c_d_exec}{WHO} of {OF} was put to death{BY_LINE}.", ("WHO", who), ("OF", of), ("BY_LINE", byLine));
                case "Murdered": return T("{=cwe_ws_c_d_murder}{WHO} of {OF} was murdered{BY_LINE}.", ("WHO", who), ("OF", of), ("BY_LINE", byLine));
                case "DiedInLabor": return T("{=cwe_ws_c_d_labor}{WHO} of {OF} died in childbed.", ("WHO", who), ("OF", of));
                case "DiedOfOldAge": return T(Pick(e, "{=cwe_ws_c_d_old1}{WHO} of {OF} died in bed, full of years.", "{=cwe_ws_c_d_old2}Old age took {WHO} of {OF}."), ("WHO", who), ("OF", of));
                default: return T("{=cwe_ws_c_d_gone}{WHO} of {OF} was gone from the world.", ("WHO", who), ("OF", of));
            }
        }

        private static string Whisper(WorldEvent e, string who, string realm)
        {
            switch (e.Detail)
            {
                case ClaimKinds.Blood: return T("{=cwe_ws_c_w_blood}In {REALM} they began to say that {WHO} had as good a right as anyone of that blood.", ("REALM", realm), ("WHO", who));
                case ClaimKinds.Marriage: return T("{=cwe_ws_c_w_marriage}People remembered who {WHO} had married, and what that might make {WHO} in {REALM}.", ("WHO", who), ("REALM", realm));
                case ClaimKinds.Conquest: return T("{=cwe_ws_c_w_conquest}{WHO} held more of {REALM} than its ruler did, and people had started to notice.", ("WHO", who), ("REALM", realm));
                case ClaimKinds.Deposed: return T("{=cwe_ws_c_w_deposed}{WHO}'s family had ruled {REALM} once. They had not forgotten, and neither had their friends.", ("WHO", who), ("REALM", realm));
                case ClaimKinds.Bastard: return T("{=cwe_ws_c_w_bastard}A story went round {REALM} about an old ruler's bastard, one {WHO}, raised far from court.", ("REALM", realm), ("WHO", who));
                case ClaimKinds.FalseHeir: return T("{=cwe_ws_c_w_false}Someone calling themselves {WHO} let it be known in {REALM} that they were an heir thought dead.", ("WHO", who), ("REALM", realm));
                default: return T("{=cwe_ws_c_w_rival}Plenty in {REALM} thought {WHO} should have been chosen, and said so after the second cup.", ("REALM", realm), ("WHO", who));
            }
        }

        private static string Rival(WorldEvent e, string who, string clan, string realm, string town)
        {
            switch (e.Detail)
            {
                case "first": return T("{=cwe_ws_c_r_first}A name began to come up in {REALM}: {WHO} of {CLAN}.", ("REALM", realm), ("WHO", who), ("CLAN", clan));
                case "name": return T("{=cwe_ws_c_r_name}{WHO} of {CLAN} was making a reputation, and not by accident.", ("WHO", who), ("CLAN", clan));
                case "friends": return T("{=cwe_ws_c_r_friends}{WHO} of {CLAN} had friends at court now, and money nobody could quite explain.", ("WHO", who), ("CLAN", clan));
                case "fief": return T("{=cwe_ws_c_r_fief}{WHO} of {CLAN} was given {TOWN} to hold. Some thought it a reward, and some thought it a bribe.", ("WHO", who), ("CLAN", clan), ("TOWN", town));
                case "renown": return T("{=cwe_ws_c_r_renown}People would stop to watch {WHO} of {CLAN} ride by.", ("WHO", who), ("CLAN", clan));
                case "claim": return T("{=cwe_ws_c_r_claim}Now they were asking why {WHO} of {CLAN} shouldn't sit higher still.", ("WHO", who), ("CLAN", clan));
                case "dead": return T("{=cwe_ws_c_r_dead}{WHO} of {CLAN} was dead, and all that rising had come to a grave. It was quiet in the taverns for a day or so.", ("WHO", who), ("CLAN", clan));
                default: return null;
            }
        }

        private static string Faction(WorldEvent e, string who, string clan, string realm)
        {
            switch (e.Detail)
            {
                case "Independence": return T("{=cwe_ws_c_f_indep}{CLAN} and their friends began to speak of leaving {REALM} altogether.", ("CLAN", clan), ("REALM", realm));
                case "Abdication": return T("{=cwe_ws_c_f_abdic}{CLAN} and their friends began to say the ruler of {REALM} should step down.", ("CLAN", clan), ("REALM", realm));
                case "InstallRuler": return T("{=cwe_ws_c_f_install}A party gathered in {REALM} that wanted {WHO} of {CLAN} on the throne.", ("REALM", realm), ("WHO", who), ("CLAN", clan));
                case "FiefRedistribution": return T("{=cwe_ws_c_f_fiefs}{CLAN} and their friends demanded the fiefs of {REALM} be shared out again.", ("CLAN", clan), ("REALM", realm));
                default: return T("{=cwe_ws_c_f_other}A party gathered around {CLAN} in {REALM}.", ("CLAN", clan), ("REALM", realm));
            }
        }
    }
}
