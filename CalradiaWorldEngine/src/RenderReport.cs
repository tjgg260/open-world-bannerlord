using System;
using TaleWorlds.Engine;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine
{
    /// <summary>Diagnostics: what the mission is rendering with -- the mission screen's camera (near/far, field of view),
    /// the scene's time of day -- for comparing a campaign open-world mission with a custom battle on the same scene.</summary>
    internal static class RenderReport
    {
        public static string Describe(Mission mission)
        {
            string cam = "no mission screen";
            try
            {
                Type sm = Type.GetType("TaleWorlds.ScreenSystem.ScreenManager, TaleWorlds.ScreenSystem");
                object screen = sm?.GetProperty("TopScreen")?.GetValue(null);
                var prop = screen?.GetType().GetProperty("CombatCamera");
                if (prop?.GetValue(screen) is Camera c)
                {
                    cam = $"camera near {c.Near:F2} far {c.Far:F0} fov {c.HorizontalFov:F2} at ({c.Position.x:F0}, {c.Position.y:F0}, {c.Position.z:F0})";
                }
                else cam = $"top screen {screen?.GetType().Name}";
            }
            catch (Exception e)
            {
                cam = "camera: " + e.GetType().Name;
            }
            Scene s = mission.Scene;
            return $"render: {cam}; time of day {s.TimeOfDay:F1} (day {s.IsDayTime}), flora instances {s.GetFloraInstanceCount()}, " +
                   $"water strength {s.GetWaterStrength():F2}, scene {mission.SceneName}, mission mode {mission.Mode}";
        }
    }
}
