using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Engine;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// Torches and fires that follow the night (tools/re/DAYNIGHT_SEASONS.md, the LightSwitcher left for later; Phase 1's
    /// night town). Native LightCycle (decompiled) decides once, in OnInit: lit when the scene's time of day is before 6 or
    /// after 20, indoors, or alwaysBurn; when not lit it REMOVES the torch's children (flame, light) and its own script.
    /// A native town mission is loaded at one hour and never sees the clock move; our world streams pieces in at any hour
    /// and keeps them for hours -- and a piece's first OnInit runs in the scratch scene it is read into, so a torch read by
    /// day lost its flame before it was ever copied. Every torch of a piece that came in by day stayed dark all night, and
    /// one that came in at night burned all day.
    ///
    /// Here, while the open world runs: a Harmony prefix on LightCycle.OnInit sets alwaysBurn in every scene (the scratch
    /// read included), so nothing is removed; after each piece is copied into the world the loader hands its tree to
    /// <see cref="Scan"/>, which registers every entity carrying a LightCycle under that piece (and the loader forgets a
    /// piece's torches before removing it). Each frame up to light_switch_per_frame torches are set to the sky -- lit when
    /// the director's sun is below civil twilight (the gameplay "dark" flag), else by the campaign's night -- with
    /// LightCycle's own rule: its light's visibility and its children's. Interiors keep theirs (always burning).
    /// </summary>
    public class LightSwitcher : MissionBehavior
    {
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        private sealed class Torch
        {
            public GameEntity Entity, Root;
            public int State = -1;   // -1 unknown, 0 out, 1 lit
            public long Since;       // registration (Stopwatch ticks): set again for its first seconds, in case its
                                     // LightCycle.OnInit runs a frame after the copy and lights it once more
        }

        private static readonly List<Torch> Torches = new List<Torch>();
        private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
        private static bool _patched, _active;
        private int _cursor;
        private bool _lastDark;
        private float _logIn = 60f;
        public static int Switched, Registered;

        /// <summary>SubModule load: the prefix (it acts only while a switcher runs).</summary>
        public static void Patch()
        {
            if (_patched || !BattleSettings.LightSwitcher) return;
            _patched = true;
            try
            {
                var m = typeof(LightCycle).GetMethod("OnInit", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
                GameplayHost.Harmony.Patch(m, prefix: new HarmonyLib.HarmonyMethod(typeof(LightSwitcher).GetMethod(nameof(OnInitPrefix), System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)));
                GameplayHost.Patched.Add("LightCycle.OnInit (prefix, light switcher)");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add("LightCycle.OnInit (light switcher): " + e.Message);
                Log.Info("light switcher: patching LightCycle.OnInit failed: " + e.Message);
            }
        }

        /// <summary>While the open world runs: the torch stays whole (its flame and script are not removed by day).</summary>
        private static void OnInitPrefix(LightCycle __instance)
        {
            if (_active && GameplayHost.IsOpenWorld(Mission.Current)) __instance.alwaysBurn = true;
        }

        /// <summary>NativeSettlementLoader, after a piece's copy (not an interior's, not a far shell's): its torches.</summary>
        public static void Scan(GameEntity root)
        {
            if (!_active || root == null) return;
            try
            {
                var all = new List<GameEntity>();
                root.GetChildrenRecursive(ref all);
                all.Add(root);
                foreach (GameEntity e in all)
                {
                    if (e == null || !e.HasScriptOfType<LightCycle>()) continue;
                    Torches.Add(new Torch { Entity = e, Root = root, Since = Clock.ElapsedTicks });
                    Registered++;
                }
            }
            catch (Exception) { }
        }

        /// <summary>NativeSettlementLoader, before a piece is removed: its torches go from the list.</summary>
        public static void Forget(GameEntity root)
        {
            if (root == null || Torches.Count == 0) return;
            Torches.RemoveAll(t => t.Root.Pointer == root.Pointer);
        }

        public override void OnBehaviorInitialize()
        {
            Torches.Clear();
            _active = BattleSettings.LightSwitcher;
        }

        public override void OnMissionTick(float dt)
        {
            if (!_active || Torches.Count == 0) return;
            long perfStart = Perf.Start();
            try
            {
                bool dark = Dark();
                if (dark != _lastDark) { _lastDark = dark; _cursor = 0; }
                int want = dark ? 1 : 0;
                int budget = Math.Max(1, BattleSettings.LightSwitchPerFrame);
                for (int n = 0; n < Torches.Count && budget > 0; n++)
                {
                    if (_cursor >= Torches.Count) _cursor = 0;
                    Torch t = Torches[_cursor++];
                    bool young = Clock.ElapsedTicks - t.Since < 3 * System.Diagnostics.Stopwatch.Frequency;
                    if (t.State == want && !young) continue;
                    Set(t, want == 1);
                    budget--;
                }
                if ((_logIn -= dt) <= 0f) { _logIn = 300f; Log.Info($"light switcher: {Torches.Count} torches, {(dark ? "night: lit" : "day: out")}, {Switched} switches, {Registered} registered"); }
            }
            catch (Exception e)
            {
                _active = false;
                Log.Info($"light switcher: failed, torches left as they are: {e.GetType().Name}: {e.Message}");
            }
            finally { Perf.Add(GetType().Name, perfStart); }
        }

        private static bool Dark()
        {
            AtmosphereDirector d = AtmosphereDirector.Current;
            if (d != null) return d.Sky.Dark;
            try { return CampaignTime.Now.IsNightTime; } catch (Exception) { return false; }
        }

        /// <summary>LightCycle's own visibility rule, applied to its light and its children.</summary>
        private static void Set(Torch t, bool on)
        {
            t.State = on ? 1 : 0;
            GameEntity e = t.Entity;
            e.GetLight()?.SetVisibility(on);
            foreach (GameEntity child in e.GetChildren()) child.SetVisibilityExcludeParents(on);
            Switched++;
        }

        protected override void OnEndMission()
        {
            _active = false;
            Torches.Clear();
        }
    }
}
