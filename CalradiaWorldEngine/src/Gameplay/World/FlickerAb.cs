using System;
using System.Collections.Generic;
using TaleWorlds.Engine;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// Live A/B for "buildings and walls flickering in and out" while walking in a town (playtest 2026-10-21,
    /// Epicrotea). Keys, in the open world:
    /// - Ctrl+Shift+O: the settlements' pieces are never occlusion-culled (EntityFlags.NoOcclusionCulling on every
    ///   entity under each loaded group root, and on pieces that come in while it is off) / back to native.
    ///   battle_settings occlusion_culling=0 starts with it off.
    /// - Ctrl+Shift+P: the scene's occlusion mode (Scene.SetOcclusionMode; the campaign map turns it on) off / on.
    /// - Ctrl+Shift+T: the tick gate (TickGate.Active) off / on.
    /// - Ctrl+Shift+F: the running fades (StreamFade) dropped and every loaded settlement root set to alpha 1.
    /// Each press logs and shows what it set. Every 2 s the stand-ins are checked: a far stand-in still visible while its
    /// settlement's pieces are all in draws the town twice (the two z-fight) and is logged once per settlement.
    /// </summary>
    public class FlickerAb : MissionBehavior
    {
        private static bool _noOcclusion;
        private static int _flagged;
        private bool _sceneOcclusion = true, _armed;
        private float _check;
        private readonly HashSet<string> _reported = new HashSet<string>();

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        /// <summary>A piece just went into the world (NativeSettlementLoader.LoadPiece).</summary>
        public static void PieceIn(GameEntity root)
        {
            if (root == null) return;
            if (BattleSettings.PieceBoundsRefresh)
            {
                try
                {
                    BoundsAudit.Result r = BoundsAudit.Audit(new[] { root }, true);
                    BoundsPieces++; BoundsStale += r.Stale; BoundsHierarchy += r.HierarchyBad;
                }
                catch (Exception) { }
            }
            if (_noOcclusion) _flagged += Flag(root, true);
        }

        /// <summary>piece_bounds_refresh: pieces refreshed so far, boxes that moved on the refresh, parents left not
        /// containing a child after it.</summary>
        public static int BoundsPieces, BoundsStale, BoundsHierarchy;

        private bool _failed;

        public override void OnMissionTick(float dt)
        {
            if (_failed) return;
            if (!_armed)
            {
                _armed = true;
                _noOcclusion = false;
                _flagged = 0;
                if (!BattleSettings.OcclusionCulling) SetPieces(true, "settings");
            }
            try
            {
                bool mods = (Input.IsKeyDown(InputKey.LeftControl) || Input.IsKeyDown(InputKey.RightControl))
                            && (Input.IsKeyDown(InputKey.LeftShift) || Input.IsKeyDown(InputKey.RightShift));
                if (mods && Input.IsKeyPressed(InputKey.O)) SetPieces(!_noOcclusion, "key");
                if (mods && Input.IsKeyPressed(InputKey.P))
                {
                    _sceneOcclusion = !_sceneOcclusion;
                    Mission.Scene.SetOcclusionMode(_sceneOcclusion);
                    Say($"scene occlusion mode {(_sceneOcclusion ? "on" : "off")}");
                }
                if (mods && Input.IsKeyPressed(InputKey.T))
                {
                    TickGate.Active = !TickGate.Active;
                    Say($"tick gate {(TickGate.Active ? "on" : "off")}");
                }
                if (mods && Input.IsKeyPressed(InputKey.F))
                {
                    int fading = StreamFade.Running;
                    StreamFade.Clear();
                    int n = 0;
                    foreach ((string _, GameEntity root) in NativeSettlementLoader.LoadedRoots()) { root.SetAlpha(1f); n++; }
                    Say($"fades dropped ({fading} running): alpha 1 on {n} settlement roots");
                }
                _check -= dt;
                if (_check <= 0f)
                {
                    _check = 2f;
                    CheckStandIns();
                }
            }
            catch (Exception e)
            {
                _failed = true;
                WorldHealth.Fail(nameof(FlickerAb), e);
            }
        }

        protected override void OnEndMission()
        {
            _noOcclusion = false;
        }

        private void SetPieces(bool off, string why)
        {
            _noOcclusion = off;
            var w = System.Diagnostics.Stopwatch.StartNew();
            int roots = 0, n = 0;
            foreach ((string _, GameEntity root) in NativeSettlementLoader.LoadedRoots())
            {
                n += Flag(root, off);
                roots++;
            }
            _flagged = off ? n : 0;
            Say($"settlement pieces occlusion culling {(off ? "OFF" : "on")} ({why}): {n:N0} entities under {roots} roots, {w.ElapsedMilliseconds} ms");
        }

        /// <summary>frameab: the loaded settlements' pieces never occlusion-culled (true) / back to native; entities touched.</summary>
        internal static int PiecesNoOcclusion(bool off)
        {
            _noOcclusion = off;
            int n = 0;
            foreach ((string _, GameEntity root) in NativeSettlementLoader.LoadedRoots()) n += Flag(root, off);
            _flagged = off ? n : 0;
            return n;
        }

        /// <summary>NoOcclusionCulling on or off over an entity tree (TickGate's gated roots); the count touched.</summary>
        internal static int FlagTree(GameEntity e, bool on)
        {
            try { return e == null ? 0 : Flag(e, on || _noOcclusion); } catch (Exception) { return 0; }
        }

        /// <summary>Sets or clears NoOcclusionCulling on the entity and everything under it; the count touched.</summary>
        private static int Flag(GameEntity e, bool on)
        {
            int n = 0;
            var stack = new Stack<GameEntity>();
            stack.Push(e);
            while (stack.Count > 0)
            {
                GameEntity x = stack.Pop();
                EntityFlags f = x.EntityFlags;
                EntityFlags want = on ? f | EntityFlags.NoOcclusionCulling : f & ~EntityFlags.NoOcclusionCulling;
                if (want != f) x.EntityFlags = want;
                n++;
                foreach (GameEntity c in x.GetChildren()) stack.Push(c);
            }
            return n;
        }

        private void CheckStandIns()
        {
            foreach ((string id, GameEntity far, bool shown) in NativeSettlementLoader.StandIns())
            {
                if (!shown || far.Scene == null || _reported.Contains(id)) continue;
                if (!far.GetVisibilityExcludeParents() || StreamFade.IsFading(far)) continue;
                _reported.Add(id);
                Log.Info($"flicker a/b: {id}'s far stand-in {far.Name} is visible while all its pieces are in (drawn twice)");
            }
        }

        /// <summary>Tests: stand-ins visible while their settlement's pieces are all in (drawn twice), now.</summary>
        public static string StandInReport
        {
            get
            {
                int twice = 0, shown = 0;
                foreach ((string _, GameEntity far, bool s) in NativeSettlementLoader.StandIns())
                {
                    if (!s || far.Scene == null) continue;
                    shown++;
                    if (far.GetVisibilityExcludeParents() && !StreamFade.IsFading(far)) twice++;
                }
                return $"stand-ins: {twice} visible while their pieces are all in, of {shown} settlements with pieces in";
            }
        }

        private static void Say(string line)
        {
            Log.Info("flicker a/b: " + line);
            InformationManager.DisplayMessage(new InformationMessage(line));
        }
    }
}
