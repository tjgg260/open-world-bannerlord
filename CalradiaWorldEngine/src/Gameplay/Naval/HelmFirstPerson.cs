using System;
using System.Reflection;
using HarmonyLib;
using NavalDLC.Missions.Objects;
using NavalDLC.View.MissionViews;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// helm_first_person (BattleSettings.HelmFirstPerson; R-108 (a), the user 2026-11-15: "Yes build first person with a
    /// toggle in game"): first person at a ship's helm, and the camera key flips first / third person there.
    /// <list type="bullet">
    /// <item>What War Sails does (NavalDLC 1.5.7, read decompiled): MissionGauntletShipControlView.OnMissionScreenTick, in the
    /// tick the hero's ship becomes NavalShipsLogic.PlayerControlledShip, saves Mission.CameraIsFirstPerson and sets it false;
    /// it puts the saved value back when he lets go. MissionShipControlView.HandleShipCamera (every OnPreMissionTick) then
    /// places its ship camera (Back / Shoulder / Front offsets, a fixed distance, the hull ignored for the camera). Its
    /// NavalMissionScreen also refuses the camera key at the helm, but the open world runs on a plain MissionScreen, whose
    /// CanToggleCamera allows it: the key already flips Mission.CameraIsFirstPerson at the helm.</item>
    /// <item>Patch 1, OnMissionScreenTick (prefix + postfix): when the player ship changes (taking or leaving the helm), the
    /// first-person choice the player had in that tick is put back after the DLC's body. The crosshair stays as the DLC
    /// leaves it (hidden at the helm).</item>
    /// <item>Patch 2, HandleShipCamera (prefix): at the helm in first person the ship camera is not placed; the camera's
    /// custom offsets go back to none (the method's own "no helm" values), so the engine's first-person eye camera shows.
    /// In third person the DLC's method runs unchanged.</item>
    /// <item>The ballista: while the player aims a ship's ballista (the DLC's aim key; IsAimingWithRangedWeaponAndAllowed) the
    /// DLC's method runs unchanged, in third person as War Sails aims it: a first-person player is put in third person for the
    /// aim and back in first person when it ends (or when he lets go of the helm). The aim itself (SetPlayerForceUse, the
    /// BallistaView) is the DLC's own.</item>
    /// <item>Off (0, default while being built): nothing is patched; War Sails' camera as unpatched. Patched once, at the first
    /// naval world's start, when the switch is on then.</item>
    /// </list>
    /// </summary>
    internal static class HelmFirstPerson
    {
        private static bool _applied;
        private static Func<MissionShipControlView, bool> _aiming;
        private static AccessTools.FieldRef<object, MissionShip> _shownShip;
        private static AccessTools.FieldRef<MissionShipControlView, Vec3> _lastOffset;
        private static AccessTools.FieldRef<MissionShipControlView, float> _lastFov;
        private static bool _fpBeforeAim;

        /// <summary>For the test word: whether the patches were made, and how often each acted.</summary>
        public static bool Applied { get; private set; }
        public static int KeptOnTransition, FirstPersonTicks, AimSwitches;

        public static void Apply(Harmony h)
        {
            if (_applied || h == null) return;
            _applied = true;
            if (!BattleSettings.HelmFirstPerson) return;
            Type hud = AccessTools.TypeByName("NavalDLC.GauntletUI.MissionViews.MissionGauntletShipControlView");
            MethodBase tick = hud != null ? AccessTools.Method(hud, "OnMissionScreenTick", new[] { typeof(float) }) : null;
            MethodBase cam = AccessTools.Method(typeof(MissionShipControlView), "HandleShipCamera", new[] { typeof(float) });
            MethodInfo aim = AccessTools.PropertyGetter(typeof(MissionShipControlView), "IsAimingWithRangedWeaponAndAllowed");
            if (tick == null || cam == null || aim == null)
            {
                Log.Info($"helm first person: not patched (OnMissionScreenTick {(tick != null ? "found" : "NOT found")}, HandleShipCamera {(cam != null ? "found" : "NOT found")}, " +
                         $"IsAimingWithRangedWeaponAndAllowed {(aim != null ? "found" : "NOT found")})");
                return;
            }
            try
            {
                _aiming = (Func<MissionShipControlView, bool>)Delegate.CreateDelegate(typeof(Func<MissionShipControlView, bool>), aim);
                _shownShip = AccessTools.FieldRefAccess<MissionShip>(hud, "_playerControlledShip");
                _lastOffset = AccessTools.FieldRefAccess<MissionShipControlView, Vec3>("_lastCameraOffset");
                _lastFov = AccessTools.FieldRefAccess<MissionShipControlView, float>("_lastCameraFovMultiplier");
                h.Patch(tick, prefix: new HarmonyMethod(typeof(HelmFirstPerson), nameof(TickPrefix)), postfix: new HarmonyMethod(typeof(HelmFirstPerson), nameof(TickPostfix)));
                h.Patch(cam, prefix: new HarmonyMethod(typeof(HelmFirstPerson), nameof(CameraPrefix)));
                Applied = true;
                Log.Info("helm first person: on (helm_first_person=1): the player's first / third person kept at the helm, the camera key flips it there");
            }
            catch (Exception e)
            {
                Log.Info("helm first person: patching failed: " + e.Message);
            }
        }

        private static void TickPrefix(object __instance, out MissionShip __state)
        {
            __state = _shownShip(__instance);
            Mission m = Mission.Current;
            _fpInTick = m != null && m.CameraIsFirstPerson;
        }

        private static bool _fpInTick;

        private static void TickPostfix(object __instance, MissionShip __state)
        {
            MissionShip now = _shownShip(__instance);
            if (ReferenceEquals(now, __state)) return;
            Mission m = Mission.Current;
            if (m == null) return;
            bool fp = _fpInTick;
            if (now == null && _fpBeforeAim) { fp = true; _fpBeforeAim = false; }   // let go while aiming in first person
            if (m.CameraIsFirstPerson != fp)
            {
                m.CameraIsFirstPerson = fp;
                KeptOnTransition++;
            }
        }

        private static bool CameraPrefix(MissionShipControlView __instance)
        {
            Mission m = Mission.Current;
            if (m == null || __instance.ControllerMachine == null) return true;
            if (_aiming(__instance))
            {
                if (m.CameraIsFirstPerson) { m.CameraIsFirstPerson = false; _fpBeforeAim = true; AimSwitches++; }
                return true;
            }
            if (_fpBeforeAim) { _fpBeforeAim = false; m.CameraIsFirstPerson = true; }
            if (!m.CameraIsFirstPerson) return true;
            // First person at the helm: the method's own "no helm" camera (no custom offsets), at once.
            _lastOffset(__instance) = Vec3.Zero;
            _lastFov(__instance) = 1f;
            m.SetCustomCameraFixedDistance(float.MinValue);
            m.SetCustomCameraTargetLocalOffset(Vec3.Zero);
            if (m.IgnoredEntityForCamera != null) m.SetIgnoredEntityForCamera((GameEntity)null);
            m.SetCustomCameraIgnoreCollision(false);
            m.SetCustomCameraLocalOffset(Vec3.Zero);
            m.SetCustomCameraFovMultiplier(1f);
            FirstPersonTicks++;
            return false;
        }
    }
}
