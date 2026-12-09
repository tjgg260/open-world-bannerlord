using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CalradiaWorldEngine.Gameplay.Logic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.TournamentGames;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;
using SandBox.Missions.MissionLogics.Arena;
using SandBox.Tournaments.MissionLogics;

namespace CalradiaWorldEngine.Gameplay.Compat.Tournaments
{
    /// <summary>
    /// Mod compatibility, workstream 8 (switch compat_tournaments; tools/design/COMPAT_TOURNAMENTS.md): what Tournaments XPanded (TXP),
    /// Arena Overhaul Redux (AOR) and More Arena Events (MAE) need from our arena pocket, which runs the native tournament and practice
    /// in place of the native missions those mods hook. Their types are reached by name, by reflection, only while their assemblies are
    /// loaded: nothing is referenced at compile time, nothing of theirs is copied, and a name that is gone (a new version) is logged once and
    /// leaves that part off. With none of the three loaded every method here says "nothing to do".
    /// </summary>
    internal static class TournamentCompat
    {
        public static bool On => BattleSettings.CompatTournaments;

        /// <summary>For the test word and the log: observers attached, where the last practice's numbers came from, training fights begun.</summary>
        public static int TxpAttached, Trainings, TeamsEnded;
        public static string LastPractice = "native";

        private static readonly Dictionary<string, Assembly> Found = new Dictionary<string, Assembly>();
        private static readonly Dictionary<string, double> Looked = new Dictionary<string, double>();
        private static readonly HashSet<string> Complained = new HashSet<string>();

        /// <summary>The mod's assembly, if loaded (the newest of its versions: TXP and AOR ship one DLL per game version, the loader picks).
        /// A mod not loaded is looked for again every 20 s at most.</summary>
        public static Assembly Mod(string prefix)
        {
            if (Found.TryGetValue(prefix, out Assembly a) && a != null) return a;
            double now = Environment.TickCount / 1000.0;
            if (Looked.TryGetValue(prefix, out double at) && now - at < 20.0) return null;
            Looked[prefix] = now;
            a = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(x => (x.GetName().Name ?? "").StartsWith(prefix, StringComparison.Ordinal));
            Found[prefix] = a;
            if (a != null) Log.Info($"tournament compat: {prefix} found ({a.GetName().Name} {a.GetName().Version})");
            return a;
        }

        public static bool Txp => On && Mod("TournamentsXPanded") != null;
        public static bool Aor => On && Mod("ArenaOverhaul") != null;
        public static bool Mae => On && Mod("MoreArenaEvents") != null;

        private static void Complain(string what)
        {
            if (Complained.Add(what)) Log.Info($"tournament compat: {what} -- that part is left off");
        }

        private const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        // ---- TXP: its observer, attached when the pocket adds the native tournament behaviour

        /// <summary>The TXP observer for a tournament the pocket has just started: its own <c>ShouldAttach()</c> decides, its manager is given
        /// the behaviour, the controller added to the mission. Null: not loaded, not wanted, or not possible. (TXP does this only at mission
        /// start, for a mission that already holds a TournamentBehavior; ours is added to the running world.)</summary>
        public static MissionBehavior AttachTxp(Mission mission, TournamentBehavior behaviour)
        {
            if (!Txp || mission == null || behaviour == null) return null;
            try
            {
                Assembly a = Mod("TournamentsXPanded");
                Type controller = a.GetType("TournamentsXPanded.Behaviors.TXPTournamentMissionController", false);
                Type manager = a.GetType("TournamentsXPanded.TXPManager", false);
                if (controller == null || manager == null) { Complain("TXP's observer types are gone"); return null; }
                MethodInfo should = controller.GetMethod("ShouldAttach", Any);
                if (should != null && !(bool)should.Invoke(null, null)) { Log.Info("tournament compat: TXP does not want its observer (its own setting)"); return null; }
                for (int i = 0; i < mission.MissionBehaviors.Count; i++) if (mission.MissionBehaviors[i]?.GetType() == controller) return null;
                object instance = manager.GetProperty("Instance", Any)?.GetValue(null) ?? manager.GetField("Instance", Any)?.GetValue(null);
                instance?.GetType().GetMethod("Initialize", Any)?.Invoke(instance, new object[] { behaviour });
                var observer = (MissionBehavior)Activator.CreateInstance(controller, new object[] { behaviour });
                mission.AddMissionBehavior(observer);
                TxpAttached++;
                Log.Info("tournament compat: TXP's tournament observer attached to the pocket tournament");
                return observer;
            }
            catch (Exception e)
            {
                Complain($"attaching TXP's observer failed: {Root(e)}");
                return null;
            }
        }

        // ---- AOR: team tournaments

        /// <summary>AOR started a team tournament (its team selection was made) for the tournament about to open.</summary>
        public static bool TeamTournamentStarted()
        {
            if (!Aor) return false;
            try
            {
                Type info = Mod("ArenaOverhaul").GetType("ArenaOverhaul.Managers.TeamTournamentInfo", false);
                object cur = info?.GetProperty("Current", Any)?.GetValue(null);
                return cur != null && (bool)(info.GetProperty("IsStarted", Any)?.GetValue(cur) ?? false);
            }
            catch (Exception e) { Complain($"reading AOR's team state failed: {Root(e)}"); return false; }
        }

        /// <summary>Ends AOR's team state, as its own team tournament does when it is over, so the player is left with no half-made team.</summary>
        public static void FinishTeamTournament()
        {
            try
            {
                Type info = Mod("ArenaOverhaul")?.GetType("ArenaOverhaul.Managers.TeamTournamentInfo", false);
                object cur = info?.GetProperty("Current", Any)?.GetValue(null);
                info?.GetMethod("Finish", Any)?.Invoke(cur, null);
                TeamsEnded++;
                Log.Info("tournament compat: AOR's team tournament state finished (the pocket holds plain brackets)");
            }
            catch (Exception e) { Complain($"finishing AOR's team state failed: {Root(e)}"); }
        }

        // ---- practice: the numbers AOR and MAE put in place of native's

        /// <summary>The practice fight's numbers: AOR's own helpers if AOR is loaded, else MAE's rules, else native's. The fighters on the
        /// player's side are counted by the caller (the arena's team, not the world's).</summary>
        public static TournamentCompatRules.Practice ReadPractice(ArenaPracticeFightMissionController controller, int fightersOnPlayerSide, bool training, int partyHeroes)
        {
            TournamentCompatRules.Practice n = TournamentCompatRules.Native;
            if (!On) return n;
            try
            {
                if (Aor)
                {
                    Type t = Mod("ArenaOverhaul").GetType("ArenaOverhaul.Patches.ArenaPracticeFightMissionControllerPatch", false);
                    if (t != null)
                    {
                        int alive = Int(t, "GetActiveOpponentCount"), total = Int(t, "GetTotalParticipantsCount"),
                            few = Int(t, "GetMinimumActiveOpponentCount"), first = Int(t, "GetInitialParticipantsCount");
                        if (alive > 0 || total > 0)
                        {
                            // (AOR changes native's "two left" test from == to <=; its seconds between arrivals are native's.)
                            TournamentCompatRules.Practice p = TournamentCompatRules.Sanitise(alive, total, few, true, n.Seconds, first);
                            LastPractice = "Arena Overhaul: " + p;
                            Log.Info($"tournament compat: practice numbers from Arena Overhaul: {p}");
                            return p;
                        }
                    }
                    else Complain("AOR's practice helpers are gone");
                }
                if (Mae)
                {
                    int total = -1;
                    Type dyn = Mod("MoreArenaEvents").GetType("MoreArenaEvents.PracticeFightDynamicOpponentsPatches", false);
                    if (dyn != null) total = Int(dyn, "GetMaxTotalOpponents");
                    // (its rules, read from its tuning: as many opponents at once as fighters on the player's side, one every 10 s)
                    TournamentCompatRules.Practice p = TournamentCompatRules.Sanitise(TournamentCompatRules.MaeAlive(fightersOnPlayerSide), total, n.MinAlive, false, 10f,
                                                                                    TournamentCompatRules.MaeFirstWave(training, partyHeroes));
                    LastPractice = "More Arena Events: " + p;
                    Log.Info($"tournament compat: practice numbers from More Arena Events: {p}");
                    return p;
                }
            }
            catch (Exception e) { Complain($"reading the practice numbers failed: {Root(e)}"); }
            return n;
        }

        private static int Int(Type t, string method)
        {
            MethodInfo m = t.GetMethod(method, Any, null, Type.EmptyTypes, null);
            if (m == null) { Complain($"{t.Name}.{method} is gone"); return -1; }
            return (int)m.Invoke(null, null);
        }

        // ---- MAE: the training fight

        /// <summary>MAE's "Train Party" sets a flag and opens the arena; its AfterStart postfix (which would start the fight) never runs on
        /// our controller. True once, when the flag was set: the controller is registered as MAE's training controller, as its own would be.</summary>
        public static bool TakeTraining(ArenaPracticeFightMissionController controller)
        {
            if (!Mae) return false;
            try
            {
                Type state = Mod("MoreArenaEvents").GetType("MoreArenaEvents.PracticeFightState", false);
                FieldInfo pending = state?.GetField("PendingTrainingStart", Any);
                if (pending == null) { Complain("MAE's training flag is gone"); return false; }
                if (!(bool)pending.GetValue(null)) return false;
                pending.SetValue(null, false);
                state.GetMethod("AttachTrainingController", Any)?.Invoke(null, new object[] { controller });
                Trainings++;
                Log.Info("tournament compat: More Arena Events' party training begins in the arena");
                return true;
            }
            catch (Exception e) { Complain($"starting MAE's training failed: {Root(e)}"); return false; }
        }

        /// <summary>MAE puts the player in their battle gear for training (the postfix it would run after StartPlayerPractice).</summary>
        public static void ForceBattleGear(Mission mission)
        {
            try
            {
                Type t = Mod("MoreArenaEvents")?.GetType("MoreArenaEvents.PracticeFightPatches", false);
                t?.GetMethod("ForcePlayerBattleEquipment", Any)?.Invoke(null, new object[] { mission });
            }
            catch (Exception e) { Complain($"MAE's battle gear failed: {Root(e)}"); }
        }

        private static string Root(Exception e) => (e is TargetInvocationException && e.InnerException != null ? e.InnerException : e).GetType().Name + ": " +
                                                  (e is TargetInvocationException && e.InnerException != null ? e.InnerException : e).Message;
    }
}
