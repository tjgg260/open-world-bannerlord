using System;
using TaleWorlds.Engine;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// Rain and snow live (DAYNIGHT_SEASONS.md section 6). SetRainDensity writes the density and clears the weather bit
    /// (4); on the next render copy with that bit clear, RecreateWeather (0x1C3440) destroys the weather object
    /// (+0x2BA8) and makes Weather_snowy if the live rain density is over 0.1 and the live season is winter (2),
    /// Weather_rainy if it is over 0.1 otherwise, else the empty Weather. The rainy object reads the density every frame,
    /// so fading needs no rebuild: only a type change (clear, rain, snow) lets the bit through, once. Everything else
    /// keeps the bit set (the director's keep mask), and the version is put back (no environment refresh).
    /// Snow outside native winter needs the season field for one copy (or a patch at 0x1C34D8): not done here; S5 says
    /// whether it is wanted.
    /// </summary>
    public static class WorldWeather
    {
        public enum Kind { Clear, Rain, Snow }

        public static Kind Current { get; private set; } = Kind.Clear;
        public static float Density { get; private set; }

        /// <summary>The scene's live rain and snow density fields (NATIVE_FINDINGS: SetRainDensity / SetSnowDensity).</summary>
        public const int RainField = 0x3518, SnowField = 0x351C;
        private static bool _snowLogged;

        /// <summary>A snow object is wanted outside native winter: the next weather rebuild must see the live season at 2.</summary>
        public static bool NeedWinterForCopy;
        /// <summary>The live season is held at winter for one render copy (the real one in <see cref="HeldSeason"/>).</summary>
        public static bool WinterHeld { get; private set; }
        public static int HeldSeason { get; private set; } = -1;
        public static int WinterHolds;

        /// <summary>The director's commit, while a snow rebuild is pending outside winter: the live season reads winter until
        /// the next frame's pre-tick (<see cref="ReleaseWinter"/>), so the render copy in between rebuilds the weather as
        /// snow. Nothing else streams in that window: the director ticks after the loaders, and the release runs before them.</summary>
        public static void HoldWinter(Scene scene)
        {
            if (scene == null || WinterHeld) return;
            IntPtr p = AtmosphereBlock.Ptr(scene) + AtmosphereBlock.Season;
            int season = System.Runtime.InteropServices.Marshal.ReadInt32(p);
            if (season == 2) { NeedWinterForCopy = false; return; }
            HeldSeason = season;
            System.Runtime.InteropServices.Marshal.WriteInt32(p, 2);
            WinterHeld = true;
            WinterHolds++;
            if (_streakFrames++ == 0)
            {
                _streakFrom = DateTime.UtcNow;
                _streakSeason = season;
                Log.Info($"weather: a snow rebuild outside winter: the scene's season field reads 2 from each commit to the next pre-tick until the render copy has run (the real season stays {season}; no flora is rebuilt)");
            }
        }

        private static int _streakFrames, _streakSeason;
        private static DateTime _streakFrom;

        /// <summary>The director, once no snow rebuild is pending: how long the field was held (run 20261207_205415: 21 s).</summary>
        public static void HoldEnded()
        {
            if (_streakFrames == 0) return;
            Log.Info($"weather: the snow rebuild's hold is over: the season field read 2 on {_streakFrames} frames over {(DateTime.UtcNow - _streakFrom).TotalSeconds:F1} s, real season {_streakSeason}");
            _streakFrames = 0;
        }

        /// <summary>The next frame's pre-tick: the real season back.</summary>
        public static void ReleaseWinter(Scene scene)
        {
            if (!WinterHeld) return;
            WinterHeld = false;
            if (scene != null && HeldSeason >= 0) System.Runtime.InteropServices.Marshal.WriteInt32(AtmosphereBlock.Ptr(scene) + AtmosphereBlock.Season, HeldSeason);
            HeldSeason = -1;
        }

        /// <summary>The scene's real native season (the held one while winter is held for a weather rebuild).</summary>
        public static int RealSeason(Scene scene) => WinterHeld && HeldSeason >= 0 ? HeldSeason
            : scene == null ? -1 : System.Runtime.InteropServices.Marshal.ReadInt32(AtmosphereBlock.Ptr(scene) + AtmosphereBlock.Season);

        /// <summary>Whether the scene's live season is native winter (2): the only season the engine snows in.</summary>
        public static bool WinterScene(Scene scene) => RealSeason(scene) == 2;

        /// <summary>What the scene really has: native applied the campaign's weather at load (AtmosphereOnCampaign: light rain
        /// opens as rain 0.7, a snowy day as winter with rain) and <see cref="Current"/> / <see cref="Density"/> are statics a
        /// new mission would otherwise inherit from the last one.</summary>
        public static void SyncFromScene(Scene scene)
        {
            Current = Kind.Clear;
            Density = 0f;
            IntPtr p = AtmosphereBlock.Ptr(scene);
            if (p == IntPtr.Zero) return;
            float rain = AtmosphereBlock.ReadFloat(p + RainField);
            if (rain <= 0.1f) return;   // RecreateWeather's own test
            bool winter = RealSeason(scene) == 2;
            Current = winter ? Kind.Snow : Kind.Rain;
            Density = Math.Min(1f, winter ? AtmosphereBlock.ReadFloat(p + SnowField) : rain);
        }

        /// <summary>The weather now; density 0..1 (fades without a rebuild). Returns whether the object will be rebuilt.</summary>
        public static bool Set(Scene scene, Kind kind, float density)
        {
            if (scene == null) return false;
            int v = AtmosphereBlock.ReadVersion(scene);
            bool winter = RealSeason(scene) == 2;
            if (kind == Kind.Snow && !winter)
            {
                if (BattleSettings.SnowAnySeason && AtmosphereDirector.Current != null)
                {
                    // Snow in autumn or spring: the director holds the live season at winter for the one render copy that
                    // rebuilds the weather object (RecreateWeather 0x1C3440 reads it once, at 0x1C34D8), see HoldWinter.
                    if (kind != Current) NeedWinterForCopy = true;
                }
                else
                {
                    if (!_snowLogged) { _snowLogged = true; Log.Info("weather: snow asked for outside native winter: it would come as rain; clear instead (snow_any_season=0)"); }
                    kind = Kind.Clear;
                }
            }
            if (kind == Kind.Rain && winter) kind = Kind.Snow;   // the engine cannot rain in a winter scene: it makes the snow object
            density = Math.Max(0f, Math.Min(1f, density));
            bool rebuild = kind != Current;
            // Native types: rain density over 0.1 makes rain (snow in winter); clear needs it under 0.1.
            float rain = kind == Kind.Clear ? 0f : Math.Max(0.11f, density);
            scene.SetRainDensity(rain);
            scene.SetSnowDensity(kind == Kind.Snow ? density : 0f);
            Current = kind;
            Density = density;
            AtmosphereDirector d = AtmosphereDirector.Current;
            if (rebuild)
            {
                if (d != null) d.LetWeatherThrough();
                AtmosphereBlock.WriteVersion(scene, v);
                if (d == null) AtmosphereBlock.ForceCopy(scene, BattleSettings.AtmosphereKeepBits & ~AtmosphereBlock.BitWeather);
            }
            else
            {
                // Density only: the setter cleared the weather bit; set it back at once, before any copy can see it.
                AtmosphereBlock.WriteVersion(scene, v);
                AtmosphereBlock.ForceCopy(scene, (d == null ? BattleSettings.AtmosphereKeepBits : 0) | AtmosphereBlock.BitWeather);
            }
            return rebuild;
        }

        /// <summary>The weather object's address (changes when it is rebuilt).</summary>
        public static IntPtr ObjectPointer(Scene scene) => scene == null ? IntPtr.Zero : System.Runtime.InteropServices.Marshal.ReadIntPtr(AtmosphereBlock.Ptr(scene) + AtmosphereBlock.WeatherObject);
    }
}
