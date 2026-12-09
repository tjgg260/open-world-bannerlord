using System;
using System.Collections.Generic;
using System.IO;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.Interiors
{
    /// <summary>
    /// What a doorway shows without a live view of the other side (the live render-target view crashes: PortalDoors).
    /// <list type="bullet">
    /// <item><b>From the street, into a building:</b> a still of the room as seen through the door, captured once per
    /// interior scene by the interiors test ("interiors doorstills") from the very view the live doorway would draw: the
    /// main camera, an off-axis frustum through the exit door's aperture from a standard spot 3 m outside the door. The
    /// stills are DoorStills/doorstill_&lt;scene&gt;.png (module, else data module). A room without a still shows a warm,
    /// lit interior gradient: candle-lit centre, darker ceiling and walls, a floor glow.</item>
    /// <item><b>From the room, out to the street:</b> daylight -- sky over a ground band at eye height -- tinted and dimmed
    /// with the hour (PortalDoors keeps it in step).</item>
    /// </list>
    /// Each look is the albedo of a copy of the default material, so the scene lights it like a wall (the first in-game
    /// run showed the self-lit glow alone draws black), and also, with the engine's self_illumination shader flag, its
    /// second diffuse slot glowing by the mesh's vector argument w (tint: the mesh colour) where the shader honours it.
    /// </summary>
    internal static class DoorwayLooks
    {
        public const string StillsFolder = "DoorStills";
        public const int StillW = 256, StillH = 410;   // the 1.5 x 2.4 m aperture's proportions

        private static readonly Dictionary<string, Texture> Stills = new Dictionary<string, Texture>();
        private static readonly Dictionary<Texture, Material> Materials = new Dictionary<Texture, Material>();
        private static Texture _black, _warm, _daylight;
        public static bool SelfLit { get; private set; }
        public static int StillsLoaded { get; private set; }
        public static string LastError = "";

        public static string StillFile(string scene) => "doorstill_" + scene + ".png";

        /// <summary>Where stills are written (the data module: shared by every code copy) and read (this module first).</summary>
        public static string WriteDir => Path.Combine(ModulePaths.Data, StillsFolder);

        public static string FindStill(string scene)
        {
            foreach (string root in new[] { ModulePaths.Own, ModulePaths.Data })
            {
                string p = Path.Combine(root, StillsFolder, StillFile(scene));
                if (File.Exists(p)) return p;
            }
            return null;
        }

        /// <summary>The still of an interior scene, or null (no capture yet, or it can't be read).</summary>
        public static Texture Still(string scene)
        {
            if (string.IsNullOrEmpty(scene)) return null;
            if (Stills.TryGetValue(scene, out Texture t)) return t;
            t = null;
            string file = FindStill(scene);
            if (file != null)
            {
                try
                {
                    byte[] rgba = ReadRgba(file, out int w, out int h);
                    t = Texture.CreateFromByteArray(rgba, w, h);
                    if (t != null) { t.SetTextureAsAlwaysValid(); StillsLoaded++; }
                }
                catch (Exception e)
                {
                    LastError = $"{Path.GetFileName(file)}: {e.GetType().Name}: {e.Message}";
                    Log.Info("portal doors: still " + LastError);
                    t = null;
                }
            }
            Stills[scene] = t;
            return t;
        }

        public static Texture Warm => _warm ??= Make(StillW, StillH, WarmPixel);
        public static Texture Daylight => _daylight ??= Make(128, 256, DaylightPixel);
        private static Texture Black => _black ??= Make(4, 4, (u, v) => (6, 4, 3));

        /// <summary>A self-lit material showing this look (one per texture).</summary>
        public static Material MaterialFor(Texture look)
        {
            if (look != null && Materials.TryGetValue(look, out Material cached)) return cached;
            Material m = Material.GetDefaultMaterial().CreateCopy();
            ulong mask = 0;
            try { mask = m.GetShader()?.GetMaterialShaderFlagMask("self_illumination", false) ?? 0; }
            catch (Exception e) { LastError = "self_illumination: " + e.Message; }
            SelfLit = mask != 0;
            if (SelfLit)
            {
                try { m.AddMaterialShaderFlag("self_illumination", false); }
                catch (Exception e) { LastError = "self_illumination flag: " + e.Message; }
                m.SetShaderFlags(m.GetShaderFlags() | mask);
                if (look != null) m.SetTexture(Material.MBTextureType.DiffuseMap2, look);
            }
            m.SetTexture(Material.MBTextureType.DiffuseMap, look ?? Black);
            Log.Info($"portal doors: doorway material ({m.GetShader()?.Name ?? "?"}, {(SelfLit ? "self-lit" : "lit: no self_illumination flag")})");
            if (look != null) Materials[look] = m;
            return m;
        }

        public static void Clear()
        {
            foreach (Texture t in Stills.Values) t?.ReleaseAfterNumberOfFrames(3);
            Stills.Clear();
            Materials.Clear();
            _warm?.ReleaseAfterNumberOfFrames(3);
            _daylight?.ReleaseAfterNumberOfFrames(3);
            _black?.ReleaseAfterNumberOfFrames(3);
            _warm = _daylight = _black = null;
            StillsLoaded = 0;
        }

        // ---- procedural looks (u right, v down, both 0..1) -------------------------------------------------------

        private static Texture Make(int w, int h, Func<float, float, (int R, int G, int B)> pixel)
        {
            var rgba = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    (int r, int g, int b) = pixel((x + 0.5f) / w, (y + 0.5f) / h);
                    int i = (y * w + x) * 4;
                    rgba[i] = (byte)MathF.Clamp(r, 0, 255);
                    rgba[i + 1] = (byte)MathF.Clamp(g, 0, 255);
                    rgba[i + 2] = (byte)MathF.Clamp(b, 0, 255);
                    rgba[i + 3] = 255;
                }
            Texture t = Texture.CreateFromByteArray(rgba, w, h);
            t?.SetTextureAsAlwaysValid();
            return t;
        }

        /// <summary>A candle-lit room seen through a door: a warm glow low in the middle (the hearth and tables), the
        /// ceiling and side walls falling away into brown dark, a lighter floor.</summary>
        private static (int, int, int) WarmPixel(float u, float v)
        {
            float dx = (u - 0.5f) / 0.55f, dy = (v - 0.62f) / 0.5f;
            float glow = MathF.Max(0f, 1f - (dx * dx + dy * dy));
            glow *= glow;
            float floor = v > 0.78f ? (v - 0.78f) / 0.22f * 0.35f : 0f;
            float ceiling = v < 0.25f ? (0.25f - v) / 0.25f : 0f;
            float k = MathF.Clamp(0.1f + glow * 0.9f + floor * (0.5f + glow) - ceiling * 0.08f, 0f, 1f);
            return ((int)(28 + 222 * k), (int)(17 + 158 * k * k), (int)(10 + 95 * k * k * k));
        }

        /// <summary>The street seen from inside: the house across it filling the doorway above the eye-height horizon
        /// (1.65 m of the 2.4 m door) -- sunlit plaster, two shuttered windows, the eaves' dark line and a strip of sky
        /// above them -- and below it the street's cobbles, darker towards the door's foot. (A pale gradient, sky over
        /// ground, read as a blank white sheet in the doorway: playtest 2026-10-21.)</summary>
        private static (int, int, int) DaylightPixel(float u, float v)
        {
            const float horizon = 1f - 1.65f / 2.4f, eaves = 0.07f, roof = 0.11f, foot = horizon + 0.03f;
            float n = Noise(u * 22f, v * 40f) * 0.6f + Noise(u * 70f, v * 120f) * 0.4f;   // grain, 0..1
            if (v < eaves)
            {
                float t = v / eaves;
                return ((int)(170 + 40 * t), (int)(195 + 30 * t), (int)(230 + 10 * t));
            }
            if (v < roof)
            {
                int k = (int)(30 * n);
                return (96 + k, 58 + k / 2, 42 + k / 3);   // the roof tiles' edge
            }
            if (v < foot)
            {
                // Two windows across the street, their shutters' shadow; the wall's foot in shade.
                bool window = v > 0.15f && v < 0.26f && ((u > 0.12f && u < 0.32f) || (u > 0.64f && u < 0.86f));
                if (window) return (52 + (int)(14 * n), 42 + (int)(10 * n), 36 + (int)(8 * n));
                float shade = v > foot - 0.04f ? 0.75f : 1f;
                return ((int)((196 + 34 * n) * shade), (int)((176 + 30 * n) * shade), (int)((140 + 26 * n) * shade));
            }
            // Cobbles in perspective (a row's depth ~ 1 / its height below the horizon), every other row offset by half a
            // stone, the joints dark; near ones larger and darker.
            float g = (v - foot) / (1f - foot), dist = 1f / (g + 0.12f);
            float cv = dist * 2.2f, cu = (u - 0.5f) * dist * 3.5f + (Floor(cv) % 2f) * 0.5f;
            float ju = MathF.Abs(cu - Floor(cu) - 0.5f), jv = MathF.Abs(cv - Floor(cv) - 0.5f), jw = 0.06f * (1f + g * 0.5f);
            float joint = ju > 0.5f - jw || jv > 0.5f - jw * 1.2f ? 0.62f : 1f;
            float stone = (0.86f + 0.22f * Hash((int)Floor(cu), (int)Floor(cv))) * joint * (1f - 0.35f * g);
            return ((int)((172 + 20 * n) * stone), (int)((162 + 18 * n) * stone), (int)((142 + 16 * n) * stone));
        }

        private static float Floor(float x) => (float)Math.Floor(x);

        private static float Hash(int x, int y)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263);
                h = (h ^ (h >> 13)) * 1274126177u;
                return ((h ^ (h >> 16)) & 0xFFFF) / 65535f;
            }
        }

        /// <summary>Value noise, 0..1.</summary>
        private static float Noise(float x, float y)
        {
            int x0 = (int)Floor(x), y0 = (int)Floor(y);
            float fx = x - x0, fy = y - y0;
            fx = fx * fx * (3f - 2f * fx);
            fy = fy * fy * (3f - 2f * fy);
            float a = Hash(x0, y0), b = Hash(x0 + 1, y0), c = Hash(x0, y0 + 1), d = Hash(x0 + 1, y0 + 1);
            return a + (b - a) * fx + (c - a) * fy + (a - b - c + d) * fx * fy;
        }

        // ---- stills -----------------------------------------------------------------------------------------------

        /// <summary>A still on disk as RGBA8, rows top first.</summary>
        private static byte[] ReadRgba(string file, out int w, out int h)
        {
            using (var bmp = new System.Drawing.Bitmap(file))
            {
                w = bmp.Width;
                h = bmp.Height;
                var rect = new System.Drawing.Rectangle(0, 0, w, h);
                var data = bmp.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                try
                {
                    var bgra = new byte[w * h * 4];
                    for (int y = 0; y < h; y++)
                        System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, bgra, y * w * 4, w * 4);
                    for (int i = 0; i < bgra.Length; i += 4)
                    {
                        byte b = bgra[i];
                        bgra[i] = bgra[i + 2];
                        bgra[i + 2] = b;
                        bgra[i + 3] = 255;
                    }
                    return bgra;
                }
                finally { bmp.UnlockBits(data); }
            }
        }

        /// <summary>The capture's screenshot (the whole screen is the aperture) to a still: scaled to the door's
        /// proportions, a touch warmer, and darkened towards its frame (the room recedes behind the jambs, and a hard
        /// bright edge would read as a picture).</summary>
        /// <returns>The still's mean luminance and its spread (0..255): a flat still (spread under 3) is no view of the
        /// room (the camera in a wall, or the room culled).</returns>
        public static (float Mean, float Spread) MakeStill(string screenshot, string still, float vignette)
        {
            double sum = 0, sum2 = 0;
            Directory.CreateDirectory(Path.GetDirectoryName(still));
            using (var src = new System.Drawing.Bitmap(screenshot))
            using (var dst = new System.Drawing.Bitmap(StillW, StillH, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var g = System.Drawing.Graphics.FromImage(dst))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                    g.DrawImage(src, new System.Drawing.Rectangle(0, 0, StillW, StillH), 0, 0, src.Width, src.Height, System.Drawing.GraphicsUnit.Pixel);
                }
                var rect = new System.Drawing.Rectangle(0, 0, StillW, StillH);
                var data = dst.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadWrite, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                try
                {
                    var px = new byte[StillW * 4];
                    for (int y = 0; y < StillH; y++)
                    {
                        System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, px, 0, px.Length);
                        float v = (y + 0.5f) / StillH;
                        for (int x = 0; x < StillW; x++)
                        {
                            float u = (x + 0.5f) / StillW;
                            float edge = MathF.Min(MathF.Min(u, 1f - u) / 0.18f, MathF.Min(v, 1f - v) / 0.12f);
                            float k = 1f - vignette * (1f - MathF.Clamp(edge, 0f, 1f)) * (1f - MathF.Clamp(edge, 0f, 1f));
                            int i = x * 4;
                            px[i] = (byte)MathF.Clamp(px[i] * k * 0.9f, 0, 255);           // B
                            px[i + 1] = (byte)MathF.Clamp(px[i + 1] * k * 0.97f, 0, 255);  // G
                            px[i + 2] = (byte)MathF.Clamp(px[i + 2] * k * 1.04f, 0, 255);  // R
                            px[i + 3] = 255;
                            double lum = 0.2126 * px[i + 2] + 0.7152 * px[i + 1] + 0.0722 * px[i];
                            sum += lum;
                            sum2 += lum * lum;
                        }
                        System.Runtime.InteropServices.Marshal.Copy(px, 0, data.Scan0 + y * data.Stride, px.Length);
                    }
                }
                finally { dst.UnlockBits(data); }
                dst.Save(still, System.Drawing.Imaging.ImageFormat.Png);
            }
            // A new still replaces any loaded one on the next doorway built.
            foreach (string key in new List<string>(Stills.Keys))
                if (StillFile(key) == Path.GetFileName(still)) Stills.Remove(key);
            double n = (double)StillW * StillH, mean = sum / n;
            return ((float)mean, (float)Math.Sqrt(Math.Max(0.0, sum2 / n - mean * mean)));
        }
    }
}
