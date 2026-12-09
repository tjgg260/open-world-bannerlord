using System.Collections.Generic;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.ScreenSystem;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// (the relay 12-02, R-157: tour and playeye shots go to a store page uncropped) the HUD out of a test shot: every Gauntlet layer
    /// of the screen (the status strip, the compass, the health bar, the message log) faded to alpha 0, as native photo mode
    /// fades its own (BattleHudView.OnPhotoModeActivated), and put back after. vc15's tour 20261202_111759 kept the compass, the
    /// clock and the health bar although AutoTestPair suspended the active layers: suspending did not stop them drawing.
    /// Test-only: called by the pair shots and the playeye ride, never in play.
    /// </summary>
    public static class ShotHud
    {
        private static readonly Dictionary<GauntletLayer, float> _faded = new Dictionary<GauntletLayer, float>();

        public static bool Hidden => _faded.Count > 0;

        /// <summary>Fade every Gauntlet layer to 0; returns how many. A layer added while hidden draws until the next Hide.</summary>
        public static int Hide()
        {
            foreach (ScreenLayer l in ScreenManager.SortedLayers) Fade(l);
            ScreenBase top = ScreenManager.TopScreen;
            if (top != null) foreach (ScreenLayer l in top.Layers) Fade(l);
            return _faded.Count;
        }

        private static void Fade(ScreenLayer l)
        {
            if (!(l is GauntletLayer g) || g.UIContext == null || _faded.ContainsKey(g)) return;
            _faded[g] = g.UIContext.ContextAlpha;
            g.UIContext.ContextAlpha = 0f;
        }

        /// <summary>(the relay 12-02: find the HUD's real layers) every layer of the screen at the capture: its name, type, whether it is
        /// active, and a Gauntlet layer's alpha now -- one line, once a tour.</summary>
        public static string Describe()
        {
            var parts = new List<string>();
            var seen = new HashSet<ScreenLayer>();
            void Add(ScreenLayer l, string where)
            {
                if (l == null || !seen.Add(l)) return;
                string a = l is GauntletLayer g && g.UIContext != null ? $" alpha {g.UIContext.ContextAlpha:F2}" : "";
                parts.Add($"{where}:{l.Name}({l.GetType().Name}{(l.IsActive ? ", active" : "")}{a})");
            }
            foreach (ScreenLayer l in ScreenManager.SortedLayers) Add(l, "sorted");
            ScreenBase top = ScreenManager.TopScreen;
            if (top != null) foreach (ScreenLayer l in top.Layers) Add(l, top.GetType().Name);
            return $"HUD layers at the capture ({parts.Count}): " + string.Join("; ", parts);
        }

        public static void Restore()
        {
            foreach (KeyValuePair<GauntletLayer, float> kv in _faded)
                if (kv.Key.UIContext != null) kv.Key.UIContext.ContextAlpha = kv.Value;
            _faded.Clear();
        }
    }
}
