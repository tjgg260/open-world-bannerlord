using System;
using System.Reflection;
using CalradiaWorldEngine.Gameplay.Context;
using HarmonyLib;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Compat
{
    /// <summary>
    /// compat_retinues: Retinues (the player's custom troop tree) picks a custom troop's loadout (field, siege, naval) in a <c>Mission.SpawnAgent</c> prefix, but only
    /// "in a combat mission", which <c>MissionHelper.IsCombatMission</c> works out once per Mission and caches (and answers no when any mission
    /// behaviour's type name holds "arena" or "tournament": ours always carry ArenaPocket and ArenaPractice). In our one open-world mission the
    /// cache therefore said no for the whole session, so no custom troop ever took his chosen kit in a fight. Here the cached answer is pinned: yes
    /// while one of our fights runs, no on the road; the battle type (field, siege, naval) is recomputed for each fight. By type name and
    /// private static fields, nothing referenced, nothing of Retinues edited or shipped; a field that is not found turns the whole part off.
    /// </summary>
    public static class RetinuesCombatCache
    {
        private const string HelperType = "Retinues.Game.Helpers.MissionHelper";
        private static FieldInfo _fMission, _fCombat, _fBattle, _fBattleMission;
        private static bool _ready, _applied;
        private static bool? _pinned;
        public static int Pins, Fights;

        /// <summary>Retinues is loaded and its cache fields were found.</summary>
        public static bool Loaded => _ready;

        /// <summary>A new or loaded campaign: forget what Retinues was told.</summary>
        public static void Reset()
        {
            _pinned = null;
            Pins = Fights = 0;
        }

        /// <summary>GameplayHost, at the start of a campaign: finds Retinues' fields and patches SpawnAgent once.</summary>
        public static void Apply(Harmony h)
        {
            Reset();
            if (!BattleSettings.CompatRetinues) return;
            try
            {
                Type t = AccessTools.TypeByName(HelperType);
                if (t == null) return;   // not loaded: nothing to do
                _fMission = AccessTools.Field(t, "_cachedMission");
                _fCombat = AccessTools.Field(t, "_cachedIsCombatMission");
                _fBattle = AccessTools.Field(t, "_cachedBattle");
                _fBattleMission = AccessTools.Field(t, "_cachedBattleMission");
                if (_fMission == null || _fCombat == null || _fBattle == null || _fBattleMission == null)
                {
                    Log.Info($"compat: Retinues is loaded but its combat cache was not found ({(_fMission == null ? "_cachedMission " : "")}{(_fCombat == null ? "_cachedIsCombatMission " : "")}{(_fBattle == null ? "_cachedBattle " : "")}{(_fBattleMission == null ? "_cachedBattleMission" : "")}): left as it is (compat_retinues)");
                    return;
                }
                _ready = true;
                if (!_applied && h != null)
                {
                    h.Patch(AccessTools.Method(typeof(Mission), "SpawnAgent"), prefix: new HarmonyMethod(typeof(RetinuesCombatCache), nameof(SpawnPrefix)) { priority = Priority.First });
                    _applied = true;
                }
                Log.Info("compat: Retinues is loaded -- its combat-mission answer is pinned to our fights (compat_retinues)");
            }
            catch (Exception e)
            {
                Log.Info($"compat: looking for Retinues failed, left as it is: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>Before Retinues' own prefix (priority First): the answer it will read is the truth for this spawn.</summary>
        private static void SpawnPrefix()
        {
            if (_ready) Sync();
        }

        /// <summary>Tells Retinues what is true now, on a change only (a steady state is one compare).</summary>
        public static void Sync()
        {
            if (!_ready || !BattleSettings.CompatRetinues) return;
            try
            {
                Mission m = Mission.Current;
                if (m == null) return;
                bool fight = OpenWorldCampaignContext.InPlayerFight;
                RetinuesRules.Pin next = RetinuesRules.Next(fight, _pinned);
                if (next == RetinuesRules.Pin.Keep) return;
                bool combat = next == RetinuesRules.Pin.Combat;
                _fMission.SetValue(null, m);            // (its cache is for this mission: it will not recompute)
                _fCombat.SetValue(null, combat);
                _fBattleMission.SetValue(null, null);   // (the battle type is recomputed from the fight now running)
                _fBattle.SetValue(null, null);
                _pinned = combat;
                Pins++;
                if (combat) Fights++;
                Log.Info($"compat: Retinues is told {(combat ? "a combat mission (a fight of ours has begun)" : "no combat mission (the fight is over)")} (compat_retinues, pin {Pins})");
            }
            catch (Exception e)
            {
                _ready = false;
                Log.Info($"compat: pinning Retinues' combat cache failed, turned off: {e.GetType().Name}: {e.Message}");
            }
        }
    }

    /// <summary>compat_retinues: keeps Retinues told, each frame, so the end of a fight is seen as well as its start.</summary>
    public sealed class RetinuesCombatCacheLogic : MissionLogic
    {
        public override void OnMissionTick(float dt) => RetinuesCombatCache.Sync();
    }
}
