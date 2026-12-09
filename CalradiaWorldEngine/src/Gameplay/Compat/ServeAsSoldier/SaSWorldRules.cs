using System;
using System.Collections.Generic;
using System.Globalization;

namespace CalradiaWorldEngine.Gameplay.Compat
{
    /// <summary>
    /// compat_sas_world, slice A (tools/design/COMPAT_SERVEASSOLDIER.md): the pure rules of living beside Serve as Soldier in the world: the pay
    /// ledger (SaS's daily wage held and paid weekly at the paymaster, with a fallback so no coin is ever lost) and the sergeant's spoken lines.
    /// Game-free, for the xUnit tests (SaSWorldRulesTests).
    /// </summary>
    public sealed class SaSPayLedger
    {
        /// <summary>A pay day every this many days of service; and how long a pay day may wait for the player before it is entered without a table.</summary>
        public const int PayEveryDays = 7, GraceDays = 2;

        public enum Action { Wait, PayAtTable, CreditEntered }

        /// <summary>Earned and not yet in hand (arrears when the player has missed a pay day: it only grows, never lapses).</summary>
        public int Owed;
        /// <summary>The campaign day of the last pay (or the day the service was first seen); -1 before.</summary>
        public int LastPayDay = -1;
        public int PaidTotal, EnteredTotal;

        /// <summary>The service is first seen (or is seen again after a load): the pay clock starts if it has not.</summary>
        public void Begin(int day)
        {
            if (LastPayDay < 0) LastPayDay = day;
        }

        /// <summary>One day's wage earned. A wage of nothing or less (the lord could not pay, SaS adds none) earns nothing.</summary>
        public void Accrue(int wage)
        {
            if (wage > 0) Owed += wage;
        }

        public bool Due(int day) => LastPayDay >= 0 && Owed > 0 && day - LastPayDay >= PayEveryDays;

        /// <summary>Days past the pay day (0 on it and before).</summary>
        public int Overdue(int day) => LastPayDay < 0 ? 0 : Math.Max(0, day - LastPayDay - PayEveryDays);

        /// <summary>What to do on this day: at the table when the player stands at the paymaster; else wait, and once it has waited
        /// <see cref="GraceDays"/> past the pay day, enter the pay (the sergeant says so) so the player is never kept from what he earned.</summary>
        public Action Decide(int day, bool atPaymaster)
        {
            if (!Due(day)) return Action.Wait;
            if (atPaymaster) return Action.PayAtTable;
            return Overdue(day) >= GraceDays ? Action.CreditEntered : Action.Wait;
        }

        /// <summary>Pays out all that is owed: returns it, and starts the next week.</summary>
        public int Take(int day, bool entered)
        {
            int n = Owed;
            Owed = 0;
            LastPayDay = day;
            PaidTotal += n;
            if (entered) EnteredTotal += n;
            return n;
        }

        /// <summary>The service has ended (discharge, leave, desertion, death of the lord): all that is owed, at once, and the pay clock is
        /// cleared, so a later service starts its own (else it would be "due" the day it began).</summary>
        public int Discharge(int day)
        {
            int n = Take(day, true);
            LastPayDay = -1;
            return n;
        }

        public string Serialize() => string.Format(CultureInfo.InvariantCulture, "v1;{0};{1};{2};{3}", Owed, LastPayDay, PaidTotal, EnteredTotal);

        /// <summary>A saved ledger; anything unreadable is a fresh one (an old save, a damaged field).</summary>
        public static SaSPayLedger Parse(string s)
        {
            var l = new SaSPayLedger();
            if (string.IsNullOrEmpty(s)) return l;
            string[] p = s.Split(';');
            if (p.Length < 5 || p[0] != "v1") return l;
            if (int.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int owed) && owed >= 0 &&
                int.TryParse(p[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int last) &&
                int.TryParse(p[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int paid) && paid >= 0 &&
                int.TryParse(p[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out int entered) && entered >= 0)
            {
                l.Owed = owed; l.LastPayDay = last; l.PaidTotal = paid; l.EnteredTotal = entered;
            }
            return l;
        }
    }

    /// <summary>The words of the sergeant and the paymaster (on-screen lines in a named man's mouth; no clip is cast for them yet).</summary>
    public static class SaSWorldText
    {
        /// <summary>What a duty is called aloud ("you have the picket"); the ids are SaS's (SaSApiPublisher.DutyId). Unknown ids read as none.</summary>
        public static string DutyPhrase(string dutyId)
        {
            switch (dutyId)
            {
                case "guard_duty": return "the picket line";
                case "cook": return "the cooking fire";
                case "surgeon": return "the wounded";
                case "engineer": return "the works and the carts";
                case "quartermaster": return "the stores";
                case "scout": return "scouting ahead of the column";
                case "sergeant": return "the men's drill and order";
                case "strategist": return "the lord's counsel";
                case "artisan": return "the smithy and the repairs";
                case "special_provisioner": return "provisioning the army";
                case "diplomat": return "messages between camps";
                case "suttler": return "the camp's trade";
                case "first_mate": return "the ship's deck";
                case "navigator": return "the ship's course";
                case "grunt_work": return "the digging, the hauling and the wood";
                default: return "";
            }
        }

        /// <summary>The dawn call: the day's duty named aloud; with none, the plain call.</summary>
        public static string DawnCall(string rankName, string dutyId)
        {
            string who = string.IsNullOrWhiteSpace(rankName) ? "Soldier" : rankName;
            string duty = DutyPhrase(dutyId);
            return duty.Length == 0 ? $"Up, {who}! Dawn. Fall in with the rest." : $"Up, {who}! Dawn. Your duty today is {duty}. Fall in when you are done.";
        }

        /// <summary>The service record, read by the sergeant: a few short lines.</summary>
        public static List<string> Record(string rankName, int daysServed, int xp, int xpForNext, bool officer, string dutyId, int dailyWage, int owed, int paidTotal, int termDaysLeft)
        {
            var lines = new List<string>();
            lines.Add($"You are a {(string.IsNullOrWhiteSpace(rankName) ? "soldier" : rankName)}, with {daysServed} day{(daysServed == 1 ? "" : "s")} of service.");
            string duty = DutyPhrase(dutyId);
            if (duty.Length > 0) lines.Add($"Your duty is {duty}.");
            if (!officer && xpForNext > xp) lines.Add($"{xpForNext - xp} more to the next rank.");
            else if (officer) lines.Add("You hold an officer's rank.");
            lines.Add(owed > 0 ? $"The paymaster owes you {owed} denars, at {dailyWage} a day; {paidTotal} paid so far." : $"You are paid up at {dailyWage} a day; {paidTotal} paid so far.");
            if (termDaysLeft > 0) lines.Add($"Your term has {termDaysLeft} day{(termDaysLeft == 1 ? "" : "s")} to run.");
            return lines;
        }

        public static string CountedPay(int amount) => amount <= 0 ? "" : $"{amount} denars: count them. Make your mark here.";

        public static string EnteredPay(int amount) => $"Your pay was entered: {amount} denars.";

        public static string LastPay(int amount) => $"Your last pay, then: {amount} denars. Go well.";

        // ---- slice B (compat_sas_world: sas_duty_scenes, sas_quartermaster, sas_farewell, sas_promotion_word)

        /// <summary>Where a duty is done in a camp (a place, never a rule: SaS owns the duty's numbers).</summary>
        public enum Post { None, Picket, Fire, Medic, Stores }

        public static Post PostOf(string dutyId)
        {
            switch (dutyId)
            {
                case "guard_duty": return Post.Picket;
                case "cook": return Post.Fire;
                case "surgeon": return Post.Medic;
                case "quartermaster": return Post.Stores;
                default: return Post.None;
            }
        }

        /// <summary>The eight-point wind a step (dx east, dy north) points to; "" for no step.</summary>
        public static string Compass(float dx, float dy)
        {
            if (dx * dx + dy * dy < 0.0001f) return "";
            double deg = Math.Atan2(dx, dy) * 180.0 / Math.PI;   // 0 = north, 90 = east
            if (deg < 0) deg += 360.0;
            string[] names = { "north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west" };
            return names[(int)((deg + 22.5) / 45.0) % 8];
        }

        public static string PostName(Post p)
        {
            switch (p)
            {
                case Post.Picket: return "the picket line";
                case Post.Fire: return "the cooking fire";
                case Post.Medic: return "the wounded tent";
                case Post.Stores: return "the quartermaster's stores";
                default: return "";
            }
        }

        /// <summary>The dawn call's second line: where the post is, in paces (a metre is a long pace) and the wind from the player; "" with no post.</summary>
        public static string PostLine(Post p, float dx, float dy)
        {
            string name = PostName(p);
            if (name.Length == 0) return "";
            int paces = (int)Math.Round(Math.Sqrt(dx * dx + dy * dy) / 5.0) * 5;
            string wind = Compass(dx, dy);
            if (paces < 10 || wind.Length == 0) return $"Your post is {name}, here beside you.";
            return $"Your post is {name}, {paces} paces {wind} of you.";
        }

        /// <summary>One line when the man stands at his post, once a day.</summary>
        public static string AtPost(Post p) =>
            p == Post.Picket ? "Good. Eyes on the road, and call if anything moves."
            : p == Post.Fire ? "Keep it low and the pots full. They will want it hot."
            : p == Post.Medic ? "Wash your hands before you touch him. Then bind what bleeds."
            : p == Post.Stores ? "Count it twice. What walks off the cart is taken from our pay."
            : "";

        /// <summary>The quartermaster's word when the player comes to his cart; the rank decides how much is on offer.</summary>
        public static string QuartermasterWord(bool officer, int rank) =>
            officer ? "Sir. The better pieces are under the canvas; take what suits you."
            : rank <= 2 ? "Another fresh one. Take what the lord can spare, and bring it back whole."
            : "You have earned a look at the good stock. Come, see what fits.";

        /// <summary>The sergeant's farewell when the service ends; "" when the ending is not one a sergeant speaks to (deserted, captured, lord dead).</summary>
        public static string Farewell(string endReason)
        {
            switch (endReason)
            {
                case "retired": return "Retired, then. You served; the company will say so. Go well.";
                case "released": return "Released. Hand back the lord's kit and go with a clear name.";
                case "vassalage": return "A vassal now. Do not forget who taught you to stand in a line.";
                case "left_for_vassalage": return "A fief of your own! Do not forget the men who marched beside you.";
                case "lord_left_kingdom": return "The lord has gone his own way. Mind yourself on the road.";
                default: return "";
            }
        }

        /// <summary>After SaS's own promotion talk: the sergeant's word on the new rank.</summary>
        public static string PromotionWord(string rankName) =>
            string.IsNullOrWhiteSpace(rankName) ? "Well earned. Mind the men beneath you." : $"{rankName}, now. Well earned. Mind the men beneath you.";
    }
}
