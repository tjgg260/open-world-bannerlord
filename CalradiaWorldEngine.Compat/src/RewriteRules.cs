using System.Collections.Generic;

namespace CalradiaWorldEngine.Compat
{
    /// <summary>One other author's DLL the rewriter may change, pinned to one exact file (SHA-256). Any other version of
    /// that file stands the rewriter down and loads as it is. Game-free: the offline tests use it.</summary>
    public sealed class RewriteTarget
    {
        public string Module;    // module id, for the log
        public string DllName;   // file name as SubModule.xml loads it, e.g. "LivingWanderers.dll"
        public string Sha256;    // of the original file, lower-case hex
        public string Author;    // from the module's files (tools/design/MOD_AUDIT.md §9 logs the licence)
        public readonly List<CallRedirect> Redirects = new List<CallRedirect>();
        public readonly List<AbstractForward> Forwards = new List<AbstractForward>();

        /// <summary>Changes whenever a rule changes, so a cached rewrite made by older rules is made again.</summary>
        public string RulesKey()
        {
            var parts = new List<string> { RewriteEngine.EngineVersion, Module, DllName, Sha256 };
            foreach (CallRedirect r in Redirects) parts.Add("R|" + r.From + "|" + r.ShimType + "|" + r.ShimMethod);
            foreach (AbstractForward f in Forwards) parts.Add("F|" + f.RootType);
            return string.Join("\n", parts);
        }
    }

    /// <summary>A call to a member 1.5.7 removed or changed, sent to a static shim with the same stack shape: the receiver
    /// first for an instance call, then the old arguments; it returns what the old member returned (a removed constructor's
    /// shim returns the new object).</summary>
    public sealed class CallRedirect
    {
        public string From;        // Cecil FullName of the member exactly as the mod references it
        public string ShimType;    // full name of the static class holding the shim (in the shim assembly)
        public string ShimMethod;  // its name (one method of that name)
    }

    /// <summary>The mod's classes deriving straight from <see cref="RootType"/> get every abstract member of it they lack
    /// (1.5.7 added or re-signed them; the class would fail to load). Each forwards to the model under it in the stack
    /// (<c>BaseModel</c>), or returns the default value when there is none.</summary>
    public sealed class AbstractForward
    {
        public string RootType;    // e.g. TaleWorlds.CampaignSystem.ComponentInterfaces.CombatSimulationModel
    }

    /// <summary>The allowlist (relay GO 12-06: listed mods only, by name and hash). Every entry is checked offline
    /// (tools/design/MOD_AUDIT.md §9) and proven in a batch start-up check before it counts.</summary>
    public static class Allowlist
    {
        public const string Shims = "CalradiaWorldEngine.Compat.Shims";

        public static IReadOnlyList<RewriteTarget> Targets { get; } = Build();

        private static List<RewriteTarget> Build()
        {
            var list = new List<RewriteTarget>();

            // Living Wanderers 2.1.15: three models lack 1.5.7 abstract members, so each fails to load (TypeLoadException).
            // Its old-signature overrides stay (1.5.7 never calls them); the added members ask the model under it.
            var lw = new RewriteTarget { Module = "LivingWanderers", DllName = "LivingWanderers.dll",
                Sha256 = "607f0c32da23230394d53784a85709d22d813ee8e41e53fa4685cdd4781a2e8f", Author = "see MOD_AUDIT.md §9" };
            lw.Forwards.Add(new AbstractForward { RootType = "TaleWorlds.CampaignSystem.ComponentInterfaces.CombatSimulationModel" });
            lw.Forwards.Add(new AbstractForward { RootType = "TaleWorlds.CampaignSystem.ComponentInterfaces.PartySpeedModel" });
            lw.Forwards.Add(new AbstractForward { RootType = "TaleWorlds.CampaignSystem.ComponentInterfaces.RaidModel" });
            list.Add(lw);

            // Kingdom Politics Expanded 1.3.0.0: PerkHelper.AddPerkBonusForTown gained isPrimaryBonus and a bool result.
            var kpe = new RewriteTarget { Module = "KingdomPoliticsExpanded", DllName = "KingdomPoliticsExpanded.dll",
                Sha256 = "889b7cfe802df38e0e2a5e1e791abe60c201208e42032b47f70be9c93d1bce18", Author = "see MOD_AUDIT.md §9" };
            kpe.Redirects.Add(AddPerkBonusForTown());
            list.Add(kpe);

            // Promoted 1.1.7: HeroDeveloper.InitializeHeroDeveloper() became InitializeHeroDeveloper(bool developCharacterStats).
            var promoted = new RewriteTarget { Module = "Promoted", DllName = "Promoted.dll",
                Sha256 = "6d0ea27d89e836714574a17f2e3a1625f5d810dde25328c7e6e8cca8ef877cbe", Author = "see MOD_AUDIT.md §9" };
            promoted.Redirects.Add(new CallRedirect {
                From = "System.Void TaleWorlds.CampaignSystem.CharacterDevelopment.HeroDeveloper::InitializeHeroDeveloper()",
                ShimType = Shims, ShimMethod = "InitializeHeroDeveloper" });
            list.Add(promoted);
            return list;
        }

        private static CallRedirect AddPerkBonusForTown() => new CallRedirect {
            From = "System.Void Helpers.PerkHelper::AddPerkBonusForTown(TaleWorlds.CampaignSystem.CharacterDevelopment.PerkObject,"
                 + "TaleWorlds.CampaignSystem.Settlements.Town,TaleWorlds.CampaignSystem.ExplainedNumber&)",
            ShimType = Shims, ShimMethod = "AddPerkBonusForTown" };
    }
}
