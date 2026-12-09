namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>Serve as Soldier's own test for "no command in a fight" (its AssignPlayerRole patch: IsEnlisted and not IsOfficer),
    /// kept game-free so the rule is tested (xUnit SasRoleRulesTests).</summary>
    public static class SasRoleRules
    {
        public static bool CommonSoldier(bool enlisted, bool officer) => enlisted && !officer;
    }
}
