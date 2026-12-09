using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Knowledge
{
    public enum FactKind
    {
        Other, War, Peace, Siege, SettlementTaken, Battle, Raid, Death, Marriage, Army, Kingdom, Prisoner, Sighting,
        Bandits, Price, Deed, Crime, Rumour, Courier,
    }

    public enum Importance { Local, Regional, Realm }

    public enum Truth { True, Distorted, False }

    /// <summary>
    /// One thing that happened, and who knows it (tools/design/WISHLIST_SOCIETY_WAR.md section 0). Plain fields only:
    /// saved as JSON by <see cref="KnowledgeBehavior"/>. Times are campaign hours (CampaignTime.ToHours); places are
    /// map positions and settlement string ids; actors are hero / clan / faction string ids.
    /// </summary>
    public sealed class Fact
    {
        public int Id;
        public FactKind Kind;
        public Importance Importance;
        public Truth Truth;
        /// <summary>What is said (the native chat line's text when the fact came from the log).</summary>
        public string Text;
        /// <summary>The native chat line colour (DiplomacyModel.GetNotificationColor), 0 = default.</summary>
        public uint Color;
        public float X, Y;
        public string Settlement;
        public double When;
        public long LogId = -1;
        /// <summary>The hero it is about (a sighting, a death); the factions involved (a war).</summary>
        public string Hero;
        public List<string> Factions = new List<string>();
        /// <summary>It concerns the player (their clan, kingdom, party): those reach them by courier or at once.</summary>
        public bool AboutPlayer;
        /// <summary>The player's kingdom or clan news (war on their realm, their fief besieged): a herald rides with it.</summary>
        public bool PlayerRealm;
        /// <summary>The player's own doing (their clan changing realm, a peace they made as ruler): known at once, no herald.</summary>
        public bool ByPlayer;

        /// <summary>Settlement id -> campaign hour it was heard there.</summary>
        public Dictionary<string, double> Settlements = new Dictionary<string, double>();
        /// <summary>Mobile party id -> campaign hour its men heard it.</summary>
        public Dictionary<string, double> Parties = new Dictionary<string, double>();

        public bool PlayerKnows;
        public double PlayerHeard;
        /// <summary>Where the player had it from ("a carter at Epicrotea", "you saw it", "a rider from Pravend").</summary>
        public string PlayerSource;
        /// <summary>Your realm's news without couriers (messengers off): when it reaches you (campaign hour, 0 = not
        /// on its way), and from whom.</summary>
        public double PlayerDue;
        public string PlayerDueSource;
        /// <summary>R-150 deeds_spoken, a player deed only: its DeedKind name, told with the player's name, and the faction id of the
        /// other side (null on facts from before, or from elsewhere: no tone).</summary>
        public string Deed;
        public bool Named;
        public string Against;
        /// <summary>R-150: the settlements whose keeper has spoken of this deed to the player (once each; saved with the fact).</summary>
        public List<string> SaidAt;

        public double AgeHours(double now) => now - When;
    }
}
