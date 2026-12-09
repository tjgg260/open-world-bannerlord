using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Compat
{
    /// <summary>
    /// Mod compatibility workstream 2 (tools/design/MOD_MENUS.md, "Map notifications"): which map notifications that other mods post
    /// reach the player in person (a messenger of the sender, Couriers.cs) instead of waiting on the map's notice strip. Pure rules, no
    /// game types, unit-tested offline (ModNoticeRulesTests). The type names are the notice data classes the installed mods define
    /// (read with Cecil from their DLLs, 12-06); a name we have not seen is classified by its words, and one that says nothing is left on the strip.
    /// </summary>
    public static class ModNoticeRules
    {
        public enum Kind
        {
            /// <summary>Not ours to move: cosmetic banners, other mods' own seasons, and anything unknown. It stays on the strip.</summary>
            Leave,
            /// <summary>Asks the player for something (an offer, a petition, a betrothal, an invitation): a messenger brings it and it is answered when heard.</summary>
            Offer,
            /// <summary>Tells the player something happened (a title given, a limit reached, a report): the same messenger says it.</summary>
            Tiding,
        }

        private static readonly Dictionary<string, Kind> Known = new Dictionary<string, Kind>(StringComparer.Ordinal)
        {
            // Bellum Civile
            ["BetrothalOfferNotice"] = Kind.Offer,
            ["InternalPeaceCourierNotice"] = Kind.Tiding,
            ["TitleAcquiredMapNotification"] = Kind.Tiding,
            // Magnum Opus
            ["IntelligenceReportMapNotification"] = Kind.Tiding,
            ["ArmyWarningMapNotification"] = Kind.Tiding,
            ["StreetReportMapNotification"] = Kind.Tiding,
            ["WardshipAvailableMapNotification"] = Kind.Offer,
            ["ExilePetitionMapNotification"] = Kind.Offer,
            ["LeverageUltimatumMapNotification"] = Kind.Offer,
            // Bannerlord Kings
            ["UnlandedDemesneLimitNotification"] = Kind.Tiding,
            ["DemesneLimitNotification"] = Kind.Tiding,
            ["VassalLimitNotification"] = Kind.Tiding,
            // Dramalord
            ["DramalordEventNotification"] = Kind.Tiding,
            ["DramalordQuestNotification"] = Kind.Offer,
            // others
            ["ClanJoinPlayerKingdomNotification"] = Kind.Offer,
            ["GrandTournamentMapNotification"] = Kind.Offer,
            ["HuntsNotificationData"] = Kind.Offer,
            ["CanReadMapNotification"] = Kind.Tiding,
            // cosmetic: a season banner (our own seasons are the world's), a stamina readout
            ["WeaSeasonNotification"] = Kind.Leave,
            ["CustomSmithingStaminaMapNotification"] = Kind.Leave,
        };

        private static readonly string[] OfferWords = { "Offer", "Petition", "Proposal", "Invitation", "Invite", "Request", "Ultimatum", "Betrothal", "Quest" };
        private static readonly string[] TidingWords = { "Report", "Warning", "Acquired", "Limit", "Announcement" };

        /// <summary>The kind of a notice data type, by its class name.</summary>
        public static Kind Classify(string typeName)
        {
            if (string.IsNullOrEmpty(typeName)) return Kind.Leave;
            if (Known.TryGetValue(typeName, out Kind k)) return k;
            if (typeName.IndexOf("Season", StringComparison.OrdinalIgnoreCase) >= 0 || typeName.IndexOf("Stamina", StringComparison.OrdinalIgnoreCase) >= 0) return Kind.Leave;
            foreach (string w in OfferWords) if (typeName.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0) return Kind.Offer;
            foreach (string w in TidingWords) if (typeName.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0) return Kind.Tiding;
            return Kind.Leave;
        }

        /// <summary>AI Influence posts no map notice of its own (its letters and meeting requests have their own pop-ups, audit AII-9), but if a
        /// future build did, its notice is its own to show: ours would double it. Its assemblies are never brought by our messenger.</summary>
        public static bool IsAiInfluence(string assemblyName) =>
            !string.IsNullOrEmpty(assemblyName) && assemblyName.StartsWith("AIInfluence", StringComparison.OrdinalIgnoreCase);

        /// <summary>The most mod notices that wait for a messenger at once; the rest stay on the strip, so a mod that posts every day cannot send a queue of riders.</summary>
        public const int MaxWaiting = 4;

        /// <summary>Does a messenger bring this notice? <paramref name="waiting"/> is how many already wait.</summary>
        public static bool Brings(string typeName, string assemblyName, int waiting, bool switchOn)
        {
            if (!switchOn || IsAiInfluence(assemblyName) || waiting >= MaxWaiting) return false;
            return Classify(typeName) != Kind.Leave;
        }
    }
}
