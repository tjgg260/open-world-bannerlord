using System;
using System.Collections.Generic;
using HarmonyLib;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.Screens;

namespace CalradiaWorldEngine.Gameplay.Cameras
{
    /// <summary>
    /// One writer for a swaying camera (battle_settings camera_sway; asked for by the tavern lane for the drunk). A system that wants the
    /// player's own camera to roll and wander for a while -- drunkenness, a fever, a blow to the head -- registers a source with
    /// <see cref="Set"/> (a name, the yaw, pitch and roll amplitudes in degrees, and a frequency in Hz) and removes it with
    /// <see cref="Clear"/>. Once a frame, after native has built the camera (a postfix on MissionScreen.UpdateCamera, last in line, behind
    /// the portal doors' own), the sources' offsets are added to the combat camera's frame: slow sines of different rates, so the roll
    /// and the wander never lock into a pattern. Nothing is accumulated: native rebuilds the frame from the bearing and elevation each
    /// frame. Not applied to the free camera or photo mode (a custom camera), nor while the camera is being captured for a door.
    /// The camera's axes as the engine builds them: side to the right, forward up, up pointing back (the view runs along -up).
    /// </summary>
    public static class CameraSway
    {
        private sealed class Source { public float Yaw, Pitch, Roll, Hz; }

        private static readonly Dictionary<string, Source> Sources = new Dictionary<string, Source>();
        private static bool _applied;

        public static int Frames { get; private set; }
        public static bool Active => Sources.Count > 0;

        /// <summary>Starts or updates a source: amplitudes in degrees, one cycle every 1/hz seconds (0.2-0.4 is a slow drunk's lurch).</summary>
        public static void Set(string who, float yawDegrees, float pitchDegrees, float rollDegrees, float hz)
        {
            if (string.IsNullOrEmpty(who)) return;
            Sources[who] = new Source { Yaw = yawDegrees, Pitch = pitchDegrees, Roll = rollDegrees, Hz = Math.Max(0.02f, hz) };
        }

        public static void Clear(string who)
        {
            if (who != null) Sources.Remove(who);
        }

        /// <summary>GameplayHost.ApplyPatches.</summary>
        public static void Apply(Harmony h)
        {
            if (_applied || h == null) return;
            _applied = true;
            try
            {
                var upd = typeof(MissionScreen).GetMethod("UpdateCamera", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null, new[] { typeof(float) }, null);
                if (upd == null) { Log.Info("camera sway: MissionScreen.UpdateCamera not found; no sway"); return; }
                h.Patch(upd, postfix: new HarmonyMethod(typeof(CameraSway).GetMethod(nameof(Postfix), System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)) { priority = Priority.Last });
                GameplayHost.Patched.Add("MissionScreen.UpdateCamera (postfix, camera sway)");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add("camera sway: " + e.Message);
                Log.Info("camera sway: patching failed: " + e.Message);
            }
        }

        private static void Postfix(MissionScreen __instance)
        {
            if (Sources.Count == 0 || !BattleSettings.CameraSway) return;
            try
            {
                if (__instance == null || __instance.CustomCamera != null || __instance.IsPhotoModeEnabled || Mission.Current == null) return;
                Camera cam = __instance.CombatCamera;
                if (cam == null) return;
                float t = Mission.Current.CurrentTime;
                float yaw = 0f, pitch = 0f, roll = 0f;
                foreach (Source s in Sources.Values)
                {
                    float w = MathF.PI * 2f * s.Hz;
                    yaw += s.Yaw * MathF.Sin(w * t);
                    pitch += s.Pitch * MathF.Sin(w * t * 0.71f + 1.3f);
                    roll += s.Roll * MathF.Sin(w * t * 0.53f + 2.1f);
                }
                const float Rad = MathF.PI / 180f;
                MatrixFrame f = cam.Frame;
                f.rotation.RotateAboutForward(yaw * Rad);   // (the camera's up axis: turns the view left and right)
                f.rotation.RotateAboutSide(pitch * Rad);
                f.rotation.RotateAboutUp(roll * Rad);       // (the back axis: rolls the view about its direction)
                f.rotation.Orthonormalize();
                cam.Frame = f;
                __instance.SceneView.SetCamera(cam);
                Frames++;
            }
            catch (Exception) { }
        }
    }
}
