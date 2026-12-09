using System;
using System.Runtime.InteropServices;
using TaleWorlds.Engine;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// The scene's live atmosphere block and its render copy (TaleWorlds.Native.dll stamp 0x6ac88eb2; DAYNIGHT_SEASONS.md
    /// section 1). Every Scene.Set* writes the live block (scene+0x33F0..0x3740), increments its version (+0x3740) and
    /// clears dirty bits in +0x3700. Render setup (0x1B9E60) copies the block to +0x3750 only when the copy's version
    /// (+0x3AA0) differs from the live one (je 0x1BA2C1), then 0x1C35A0 redoes the work for each bit that is clear in the
    /// copy: 0 sun/sky parameters, 1 sun direction (0x14C000), 2 sun-light flag, 3 skybox rebuild, 4 weather recreate.
    /// The world's environment probe re-renders the whole world (~270 ms) whenever its version differs from the live
    /// version (0x37F195), so the live version is put back after every write; the copy is then forced through
    /// +0x3AA0 = -1, the engine's own "never copied" value. All main-thread writes of fields the engine writes from the
    /// main thread.
    /// </summary>
    public static class AtmosphereBlock
    {
        public const int Block = 0x33F0, BlockEnd = 0x3740, Version = 0x3740, Flags = 0x3700, CopyVersion = 0x3AA0, CopyFlags = 0x3A60;
        public const int SunAltitude = 0x348C, SunAngle = 0x3490, SunRotation = 0x349C;
        public const int TimeOfDay = 0x341C, WinterFactor = 0x3420, Dryness = 0x3424, Season = 0x342C;
        public const int RenderEnvmap = 0x36F9, Indoor = 0x36F8, InterpolatedAtmosphere = 0x3748;
        public const int SunDirection = 0x425C, NorthAngle = 0x43C8, WeatherObject = 0x2BA8, StaticShadowsOff = 0x2BA0;
        public const int SkipEnvmapStep = 0x2B18;
        public const int BitSky = 0x01, BitSunDirection = 0x02, BitSunLight = 0x04, BitSkybox = 0x08, BitWeather = 0x10;

        public static IntPtr Ptr(Scene scene) => scene == null ? IntPtr.Zero : new IntPtr((long)scene.Pointer.ToUInt64());

        public static int ReadVersion(Scene scene) => Marshal.ReadInt32(Ptr(scene) + Version);
        public static void WriteVersion(Scene scene, int v) => Marshal.WriteInt32(Ptr(scene) + Version, v);
        public static int ReadFlags(Scene scene) => Marshal.ReadInt32(Ptr(scene) + Flags);
        public static int ReadCopyVersion(Scene scene) => Marshal.ReadInt32(Ptr(scene) + CopyVersion);

        /// <summary>Puts the live version back to v (no environment refresh), sets the live dirty bits in keep (work not
        /// to redo on the next copy) and forces the next render copy.</summary>
        public static void Commit(Scene scene, int v, int keep)
        {
            IntPtr p = Ptr(scene);
            if (p == IntPtr.Zero) return;
            Marshal.WriteInt32(p + Version, v);
            if (keep != 0) Marshal.WriteInt32(p + Flags, Marshal.ReadInt32(p + Flags) | keep);
            Marshal.WriteInt32(p + CopyVersion, -1);
        }

        /// <summary>The forced copy alone (InteriorLighting, CampaignTicker after their own version restore).</summary>
        public static void ForceCopy(Scene scene, int keep)
        {
            IntPtr p = Ptr(scene);
            if (p == IntPtr.Zero) return;
            if (keep != 0) Marshal.WriteInt32(p + Flags, Marshal.ReadInt32(p + Flags) | keep);
            Marshal.WriteInt32(p + CopyVersion, -1);
        }

        /// <summary>Clears live dirty bits (the next copy redoes that work).</summary>
        public static void Dirty(Scene scene, int bits)
        {
            IntPtr p = Ptr(scene);
            if (p != IntPtr.Zero) Marshal.WriteInt32(p + Flags, Marshal.ReadInt32(p + Flags) & ~bits);
        }

        /// <summary>The sun (or moon) toward direction s: the three fields 0x14C000 reads, and bit 1 so the next copy
        /// recomputes +0x425C from them. Disc, shadows, GetSunDirection and the SH pass then agree.</summary>
        public static void WriteSun(Scene scene, Vec3 s)
        {
            IntPtr p = Ptr(scene);
            if (p == IntPtr.Zero) return;
            WorldClock.EngineSunFields(s, out float alt, out float ang, out float rot);
            WriteFloat(p + SunAltitude, alt);
            WriteFloat(p + SunAngle, ang);
            // theta = rot + north (+0x43C8); north is 0 in cwe_naval_full (S1 logs it), so rot is written as is.
            WriteFloat(p + SunRotation, rot);
            Marshal.WriteInt32(p + Flags, Marshal.ReadInt32(p + Flags) & ~(BitSunDirection | BitSunLight));
        }

        public static void WriteFloat(IntPtr at, float v) => Marshal.WriteInt32(at, BitConverter.ToInt32(BitConverter.GetBytes(v), 0));

        public static float ReadFloat(IntPtr at) => BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(at)), 0);

        /// <summary>MBMapScene.SetFrameForAtmosphere dereferences the interpolated atmosphere at +0x3748 without a check.</summary>
        /// <summary>Byte scene+0x82B: the static-shadow pass is armed (written only by the scene's init, 0x19E210). With it set,
        /// render setup 0x1B8750 runs the pass 0x3F2A10 every frame through the context at scene+0x388+0x80, which the
        /// filler 0x3F2390 fetches only while byte scene+0x441 is clear (0x3F26ED) -- and DisableStaticShadows (0x4C8C80)
        /// sets +0x441: the pass then writes through a null context (Native+0x3F2A91, run 20261025_090038).</summary>
        public const int StaticShadowPassArmed = 0x82B;

        /// <summary>Scene.DisableStaticShadows(true) only where it is safe: refused (false) when the scene's static-shadow
        /// pass is armed (see <see cref="StaticShadowPassArmed"/>); the campaign map, which calls it, has no such pass.</summary>
        public static bool TryDisableStaticShadows(Scene scene, out string why)
        {
            why = "";
            if (scene == null) { why = "no scene"; return false; }
            if (Marshal.ReadByte(Ptr(scene) + StaticShadowPassArmed) != 0)
            {
                why = "the scene's static-shadow pass is armed (scene+0x82B): switching the shadows off would leave it without its context (crash 2026-10-25)";
                return false;
            }
            scene.DisableStaticShadows(true);
            return true;
        }

        public static bool HasCurves(Scene scene) => scene != null && Marshal.ReadIntPtr(Ptr(scene) + InterpolatedAtmosphere) != IntPtr.Zero;
    }
}
