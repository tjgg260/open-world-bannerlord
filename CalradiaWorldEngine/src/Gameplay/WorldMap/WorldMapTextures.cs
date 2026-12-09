using System;
using System.Collections.Generic;
using TaleWorlds.Engine.GauntletUI;
using NativeTexture = TaleWorlds.Engine.Texture;
using UITexture = TaleWorlds.TwoDimension.Texture;

namespace CalradiaWorldEngine.Gameplay.WorldMap
{
    /// <summary>
    /// The map's textures (MAP_UI_ENGINE.md 1): the baked sheet and its icon atlas, loaded from the data module's
    /// GUI/MapTextures with Texture.LoadTextureFromPath (DDS with mips; the engine caches by file name, so bakes carry
    /// unique names) and wrapped for Gauntlet as TwoDimension textures; and the fog veil, rebuilt from bytes when the
    /// explored cells change (Texture.CreateFromByteArray makes a new texture each time; the old one is released a few
    /// frames later, never while it may still be in this frame's draw list). Strong references are kept for the mission.
    /// </summary>
    internal static class WorldMapTextures
    {
        private static readonly Dictionary<string, (NativeTexture Engine, UITexture UI)> Cache = new Dictionary<string, (NativeTexture, UITexture)>();
        private static NativeTexture _veil;
        private static UITexture _veilUI;

        public static double LastLoadMs { get; private set; }
        public static string LastError { get; private set; }

        /// <summary>A module texture by file name (absolute folder), loaded once; null if missing or invalid.</summary>
        public static UITexture Get(string folder, string file, bool preload = true)
        {
            if (string.IsNullOrEmpty(file)) return null;
            if (Cache.TryGetValue(file, out var c)) return c.UI;
            var w = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                NativeTexture t = NativeTexture.LoadTextureFromPath(file, folder.TrimEnd('\\', '/'));
                if (t == null)
                {
                    LastError = $"{file}: not found in {folder}";
                    Log.Info("world map: texture " + LastError);
                    Cache[file] = (null, null);
                    return null;
                }
                t.SetTextureAsAlwaysValid();
                if (preload) t.PreloadTexture(true);
                var ui = new UITexture(new EngineTexture(t));
                Cache[file] = (t, ui);
                LastLoadMs = w.Elapsed.TotalMilliseconds;
                Log.Info($"world map: texture {file} loaded in {LastLoadMs:F0} ms ({t.Width} x {t.Height}, {t.MemorySize / 1048576.0:F1} MB, loaded {t.IsLoaded()})");
                return ui;
            }
            catch (Exception e)
            {
                LastError = $"{file}: {e.GetType().Name}: {e.Message}";
                Log.Info("world map: texture load failed: " + LastError);
                Cache[file] = (null, null);
                return null;
            }
        }

        public static NativeTexture EngineOf(string file) => Cache.TryGetValue(file, out var c) ? c.Engine : null;

        /// <summary>The fog veil (precise style): RGBA8 bytes, w x h, as a new texture swapped in for the old one.</summary>
        public static UITexture SetVeil(byte[] rgba, int w, int h)
        {
            NativeTexture old = _veil;
            _veil = NativeTexture.CreateFromByteArray(rgba, w, h);
            _veilUI = _veil == null ? null : new UITexture(new EngineTexture(_veil));
            old?.ReleaseAfterNumberOfFrames(3);
            return _veilUI;
        }

        public static UITexture Veil => _veilUI;

        /// <summary>Mission end: drop the references (the engine keeps its own file-name cache).</summary>
        public static void Clear()
        {
            _veil?.ReleaseAfterNumberOfFrames(3);
            _veil = null;
            _veilUI = null;
            Cache.Clear();
        }
    }
}
