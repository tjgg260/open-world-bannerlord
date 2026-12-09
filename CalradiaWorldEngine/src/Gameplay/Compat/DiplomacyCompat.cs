using System;
using System.Reflection;
using CalradiaWorldEngine.Gameplay.Knowledge;
using CalradiaWorldEngine.Gameplay.Logic;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Compat
{
    /// <summary>
    /// diplomacy_news (MOD_COMPAT_PLAN workstream 4; tools/design/MOD_PLACES.md section 3): what Diplomacy's own civil-war faction does
    /// that no native event reports. A clan raising a faction in a kingdom (<c>RebelFactionManager.RegisterRebelFaction</c>) is only
    /// Diplomacy's own state and a chat line. Patched by type name (no reference to its DLL, nothing of its bundled or edited),
    /// read-only, and told to the world as a Knowledge fact. Nothing here runs without Diplomacy loaded, and a type or member not
    /// found turns it off with one log line.
    /// <para>Diplomacy's treaties (the non-aggression pact, alliances, trade pacts) are NOT here: they belong to living-letters'
    /// D1 <c>crier_treaties</c> (relay 12-06; tools/design/COMPAT_DIPLOMACY.md on claude/ws8-diplomacy-bellum), so the player never
    /// hears a pact twice. Bellum Civile's own factions are B1 <c>compat_bellum_cries</c>.</para>
    /// </summary>
    public static class DiplomacyCompat
    {
        public static int Factions, Failed;
        private static bool _applied;
        private static PropertyInfo _parent, _sponsor, _demand;

        public static bool Loaded => AccessTools.TypeByName("Diplomacy.CivilWar.RebelFactionManager") != null;

        public static void Apply(Harmony harmony)
        {
            if (_applied || !BattleSettings.DiplomacyNews || !Loaded) return;
            _applied = true;
            try
            {
                MethodInfo faction = AccessTools.Method("Diplomacy.CivilWar.RebelFactionManager:RegisterRebelFaction");
                Type rf = AccessTools.TypeByName("Diplomacy.CivilWar.Factions.RebelFaction");
                if (faction == null || rf == null) { Log.Info("diplomacy news: RebelFactionManager.RegisterRebelFaction not found; factions stay unreported"); return; }
                _parent = rf.GetProperty("ParentKingdom");
                _sponsor = rf.GetProperty("SponsorClan");
                _demand = rf.GetProperty("DemandDescription");
                if (_parent == null || _sponsor == null) { Log.Info("diplomacy news: RebelFaction.ParentKingdom or SponsorClan not found; factions stay unreported"); return; }
                harmony.Patch(faction, postfix: new HarmonyMethod(typeof(DiplomacyCompat), nameof(FactionPostfix)));
                GameplayHost.Patched.Add("Diplomacy RegisterRebelFaction (postfix, diplomacy_news)");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add("Diplomacy news: " + e.Message);
                Log.Info($"diplomacy news: not applied: {e.GetType().Name}: {e.Message}");
            }
        }

        // RegisterRebelFaction(RebelFaction rebelFaction): called when a clan raises a faction, never on a load.
        private static void FactionPostfix(object[] __args)
        {
            try
            {
                if (!BattleSettings.DiplomacyNews || __args == null || __args.Length < 1 || __args[0] == null) return;
                object f = __args[0];
                Kingdom k = _parent.GetValue(f) as Kingdom;
                Clan c = _sponsor.GetValue(f) as Clan;
                if (k == null || c == null) return;
                string demand = _demand?.GetValue(f)?.ToString();
                string text = ModPlaceRules.FactionNews(c.Name?.ToString(), k.Name?.ToString(), demand);
                if (text.Length == 0) return;
                KnowledgeBehavior kb = KnowledgeBehavior.Instance;
                if (kb == null || !KnowledgeBehavior.Active) return;
                Settlement at = c.Leader?.CurrentSettlement ?? c.HomeSettlement;
                Vec2 pos = at != null ? at.Position.ToVec2() : Vec2.Zero;
                var fact = new Fact { Kind = FactKind.Kingdom, Importance = Importance.Regional, Truth = Truth.True, Text = text, Settlement = at?.StringId, X = pos.x, Y = pos.y };
                fact.Factions.Add(k.StringId);
                fact.Factions.Add(c.StringId);
                kb.Add(fact);
                Factions++;
                Log.Info("diplomacy news: " + text);
            }
            catch (Exception e) { Failed++; Log.Info($"diplomacy news: a faction could not be told: {e.GetType().Name}: {e.Message}"); }
        }
    }
}
