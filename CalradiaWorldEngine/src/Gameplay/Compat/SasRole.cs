using System;
using System.Reflection;

namespace CalradiaWorldEngine.Gameplay.Compat
{
    /// <summary>
    /// Mod compatibility, workstream 5 (switch battle_mod_sas_role): Serve as Soldier replaces our Enlist (enlist=0), so
    /// EnlistBehavior.Serving is false while SaS has the player in a lord's ranks, and PartyOrders made him general of the
    /// lord's whole army in our in-place battles. SaS keeps that off in native fights with two patches (a Postfix on
    /// AssignPlayerRoleInTeamMissionController.AfterStart that takes the player's role off the team, and one on
    /// BattleInitializationModel.CanPlayerSideDeployWithOrderOfBattle): neither is ever reached by our fights, which never build
    /// that controller. This asks SaS itself, through its own rule (<c>EnlistRules.IsEnlisted &amp;&amp; !IsOfficer</c>, the very
    /// test of its patch), so the soldier is held in the line (<see cref="Enlisted.EnlistInLine"/>) as our own Enlist's recruit is.
    /// SaS is read by reflection and only while its assembly is loaded; with SaS absent or changed this says false.
    /// </summary>
    internal static class SasRole
    {
        private static PropertyInfo _enlisted, _officer;
        private static bool _resolved;
        private static double _nextLook, _nextRead;
        private static bool _value;
        private static int _clock;

        /// <summary>Counters for the log and tests.</summary>
        public static int Reads { get; private set; }
        public static string Found { get; private set; } = "";

        /// <summary>The player serves under SaS as a common soldier (not an officer). Read at most twice a second.</summary>
        public static bool CommonSoldier
        {
            get
            {
                if (!BattleSettings.BattleModSasRole) return false;
                double now = Environment.TickCount / 1000.0;
                if (!_resolved)
                {
                    if (now < _nextLook) return false;
                    _nextLook = now + 10.0;   // (a mod that is not installed is looked for every 10 s at most)
                    Resolve();
                    if (!_resolved) return false;
                }
                if (now < _nextRead) return _value;
                _nextRead = now + 0.5;
                try
                {
                    bool enlisted = (bool)_enlisted.GetValue(null, null);
                    bool officer = (bool)_officer.GetValue(null, null);
                    _value = Logic.SasRoleRules.CommonSoldier(enlisted, officer);
                    Reads++;
                }
                catch (Exception e)
                {
                    Log.Info($"sas role: reading Serve as Soldier's state failed, assumed not serving: {e.GetType().Name}: {e.Message}");
                    _value = false;
                    _resolved = false;
                }
                return _value;
            }
        }

        private static void Resolve()
        {
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                string n = a.GetName().Name;
                if (n == null || !n.StartsWith("ServeAsSoldier", StringComparison.Ordinal)) continue;
                Type t;
                try { t = a.GetType("ServeAsSoldier.Core.EnlistRules", false); } catch (Exception) { continue; }
                if (t == null) continue;
                const BindingFlags all = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
                PropertyInfo e = t.GetProperty("IsEnlisted", all), o = t.GetProperty("IsOfficer", all);
                if (e == null || o == null || e.PropertyType != typeof(bool) || o.PropertyType != typeof(bool)) continue;
                _enlisted = e;
                _officer = o;
                _resolved = true;
                Found = a.GetName().Name + " " + a.GetName().Version;
                Log.Info($"sas role: Serve as Soldier found ({Found}); a common soldier is held in the line in our fights");
                return;
            }
        }
    }
}
