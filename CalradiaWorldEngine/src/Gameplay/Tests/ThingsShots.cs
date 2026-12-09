using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// Pictures for the things-to-do words, only with the mode word "thingshots": at the moment a rider is told of something
    /// the camera turns to it and a screenshot goes to this module's own folder (screens\things_&lt;tag&gt;.png; never the world
    /// data folder, which for MiniHy is HyMap). Each is logged with the nearest town, castle or village by name and id, so a
    /// picture is captioned with the real place. Looking is all it does: nothing in the world is changed.
    /// </summary>
    internal static class ThingsShots
    {
        public static bool On => AutoTest.Arguments.Contains("thingshots");
        public static int Taken { get; private set; }

        /// <summary>The camera (and the player's look) turned to <paramref name="at"/>, a moment for it to settle, the shot.</summary>
        public static IEnumerable<float> Take(string tag, Vec2? at, Action<string> record)
        {
            if (!On) yield break;
            Agent me = Mission.Current?.MainAgent;
            if (me == null) yield break;
            if (at.HasValue)
            {
                Vec2 d = at.Value - me.Position.AsVec2;
                if (d.LengthSquared > 1f)
                {
                    d = d.Normalized();
                    me.LookDirection = new Vec3(d.x, d.y, -0.08f).NormalizedCopy();
                    var ms = TaleWorlds.ScreenSystem.ScreenManager.TopScreen as TaleWorlds.MountAndBlade.View.Screens.MissionScreen;
                    if (ms != null) ms.CameraBearing = new Vec3(d.x, d.y, 0f).RotationZ;
                }
            }
            yield return 0.8f;
            string file = Path.Combine(ModulePaths.Own, "screens", $"things_{tag}.png");
            string failed = null;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                TaleWorlds.Engine.Utilities.TakeScreenshotAsPng(file);
                Taken++;
            }
            catch (Exception e)
            {
                failed = $"{e.GetType().Name}: {e.Message}";
            }
            if (failed != null)
            {
                record?.Invoke($"  (shot {tag} failed: {failed})");
                yield break;
            }
            Vec2 p = at ?? me.Position.AsVec2;
            Settlement near = Settlement.All.Where(s => s.IsTown || s.IsCastle || s.IsVillage)
                .OrderBy(s => (LivingWorld.MapToScene(s.Position.ToVec2()) - p).LengthSquared).FirstOrDefault();
            float far = near == null ? -1f : (LivingWorld.MapToScene(near.Position.ToVec2()) - p).Length;
            record?.Invoke($"  shot things_{tag}.png: the player at ({me.Position.x:F0},{me.Position.y:F0}){(at.HasValue ? $" looking at ({at.Value.x:F0},{at.Value.y:F0}), {(at.Value - me.Position.AsVec2).Length:F0} m off" : "")}; " +
                           $"nearest settlement {near?.Name} ({near?.StringId}), {far:F0} m");
            yield return 0.3f;
        }

        /// <summary>"(x,y)" as the systems log a place (Fishing.LastPitch), or null.</summary>
        public static Vec2? Parse(string xy)
        {
            if (string.IsNullOrEmpty(xy)) return null;
            string[] f = xy.Trim('(', ')', ' ').Split(',');
            if (f.Length == 2 && float.TryParse(f[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float x)
                && float.TryParse(f[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float y)) return new Vec2(x, y);
            return null;
        }
    }
}
