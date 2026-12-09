using System;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.CampaignSystem.Party;

namespace CalradiaWorldEngine.Gameplay.Compat
{
    /// <summary>
    /// compat_serveassoldier (R-112, the relay 12-06; audit tools/design/MOD_AUDIT.md "Player career"): Serve as Soldier (SaS, module
    /// ServeAsSoldier) replaces our Enlist. When its assembly is loaded at the start of a campaign, <c>enlist</c> and <c>enlist_discharge</c>
    /// act as 0 (<see cref="BattleSettings.Enlist"/>): the other mod owns the service, we keep the world's side. By type name only: we never load, bundle or edit its DLL. What we keep beside it:
    /// ArmyMembership and ArmyColumn (SaS attaches the player the native way, MobileParty.Army and AddPartyToMergedParties), and the
    /// army-fight adapter that starts the player's encounter when the army fights. What yields to it: the loot of prisoners and freed men
    /// and the plundered gold of a lord's battle, which SaS routes itself while it holds the player (BattleSummary, LootField).
    /// </summary>
    public static class ServeAsSoldierCompat
    {
        private static Func<bool> _isEnlisted;
        private static bool _loaded;

        /// <summary>A new or loaded campaign: forget the last game's state (static state survives a load).</summary>
        public static void Reset()
        {
            _isEnlisted = null;
            _loaded = false;
            BattleSettings.ServeAsSoldierDown = false;
        }

        /// <summary>GameplayHost, at the start of a campaign (every module's assemblies are loaded by then): finds SaS and stands Enlist down.</summary>
        public static void Detect()
        {
            Reset();
            if (!BattleSettings.CompatServeAsSoldier) return;
            try
            {
                Type sub = AccessTools.TypeByName("ServeAsSoldier.SubModule") ?? AccessTools.TypeByName("Bannerlord.ModuleLoader." + ServeAsSoldierRules.ModuleId);
                if (sub == null) return;
                _loaded = true;
                BattleSettings.ServeAsSoldierDown = true;
                // Whether he is enlisted now: SaS's own state, read by its internal static property (no reference to its DLL).
                Type rules = AccessTools.TypeByName("ServeAsSoldier.Core.EnlistRules");
                MethodInfo get = rules != null ? AccessTools.PropertyGetter(rules, "IsEnlisted") : null;
                if (get != null) _isEnlisted = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), get);
                Log.Info($"compat: Serve as Soldier is loaded -- our Enlist stands down (enlist and enlist_discharge act as 0); its enlisted state {(_isEnlisted != null ? "readable" : "NOT readable (its loot is not yielded to)")} (compat_serveassoldier)");
            }
            catch (Exception e)
            {
                Log.Info($"compat: looking for Serve as Soldier failed, Enlist stays as set: {e.GetType().Name}: {e.Message}");
            }
        }

        private static MobileParty _tracked;
        private static int _movedAt, _lastLook;

        /// <summary>The army the player is attached to is halted (<see cref="ServeAsSoldierRules.Halted"/>): its leader has stood still for
        /// 10 s, or it is camped. Read each frame while SaS's wait menu is current; a gap of over a second between looks starts the count over
        /// (the leader's last move is then unknown).</summary>
        public static bool ArmyHalted(MobileParty mine)
        {
            MobileParty leader = mine?.AttachedTo ?? mine?.Army?.LeaderParty;
            if (leader == null) return false;
            int now = Environment.TickCount;
            if (leader != _tracked || leader.IsMoving || now - _lastLook > 1500) { _tracked = leader; _movedAt = now; }
            _lastLook = now;
            return ServeAsSoldierRules.Halted((now - _movedAt) / 1000f, Camp.AiCamps.Instance?.SiteOf(leader) != null);
        }

        /// <summary>SaS is loaded and our Enlist stands down for it.</summary>
        public static bool StandsDown => _loaded && BattleSettings.ServeAsSoldierDown;

        /// <summary>SaS has the player enlisted now (false when it is not loaded, or its state cannot be read).</summary>
        public static bool Serving
        {
            get
            {
                if (!StandsDown || _isEnlisted == null) return false;
                try { return _isEnlisted(); }
                catch (Exception) { return false; }
            }
        }
    }
}
