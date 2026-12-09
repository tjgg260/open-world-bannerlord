using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Siege;
using TaleWorlds.Engine;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using CampaignSettlement = TaleWorlds.CampaignSystem.Settlements.Settlement;

namespace CalradiaWorldEngine.Gameplay.Sieges.Breach
{
    /// <summary>
    /// B4, choosing breach points in the siege camp (tools/design/SIEGE_WISHLIST_PLAN.md): the spots planned per besieged
    /// settlement, saved with the campaign (plain strings, "settlement|x|y|kind": no new save types) and dropped when the
    /// siege ends. Decisions taken (the plan's open ones): a ladder spot costs nothing (native: ladders come with the
    /// preparations), a tower spot stands in for a tower the camp built; at most siege_breach_max spots (6) a siege; the
    /// AI keeps native's lanes for its own sieges.
    /// </summary>
    public class BreachPlan : CampaignBehaviorBase
    {
        public sealed class Spot
        {
            public string Settlement;
            public Vec2 At;
            public string Kind;
        }

        private static readonly List<Spot> Spots = new List<Spot>();
        private List<string> _rows = new List<string>();

        public static IEnumerable<Spot> SpotsOf(string settlementId) => Spots.Where(s => s.Settlement == settlementId).ToList();

        public static bool Add(string settlementId, Vec2 at, string kind)
        {
            if (Spots.Count(s => s.Settlement == settlementId) >= BattleSettings.SiegeBreachMax) return false;
            Spots.Add(new Spot { Settlement = settlementId, At = at, Kind = kind == "tower" ? "tower" : "ladder" });
            Log.Info($"breach plan: {kind} spot at ({at.x:F0},{at.y:F0}) for {settlementId} ({Spots.Count(s => s.Settlement == settlementId)} planned)");
            return true;
        }

        public static bool Remove(string settlementId, Vec2 near, float radius = 4f)
        {
            Spot s = Spots.Where(x => x.Settlement == settlementId).OrderBy(x => (x.At - near).LengthSquared).FirstOrDefault();
            if (s == null || (s.At - near).Length > radius) return false;
            Spots.Remove(s);
            return true;
        }

        public static void Clear(string settlementId) => Spots.RemoveAll(s => s.Settlement == settlementId);

        public override void RegisterEvents()
        {
            Spots.Clear();
            CampaignEvents.OnSiegeEventEndedEvent.AddNonSerializedListener(this, e =>
            {
                if (e?.BesiegedSettlement != null) Clear(e.BesiegedSettlement.StringId);
            });
        }

        public override void SyncData(IDataStore dataStore)
        {
            var inv = CultureInfo.InvariantCulture;
            if (dataStore.IsSaving) _rows = Spots.Select(s => $"{s.Settlement}|{s.At.x.ToString("F2", inv)}|{s.At.y.ToString("F2", inv)}|{s.Kind}").ToList();
            dataStore.SyncData("cwe_breach_spots", ref _rows);
            if (dataStore.IsLoading) Load(_rows);
        }

        /// <summary>The save rows back into spots (tests call it with their own rows).</summary>
        public static int Load(List<string> rows)
        {
            var inv = CultureInfo.InvariantCulture;
            Spots.Clear();
            foreach (string r in rows ?? new List<string>())
            {
                string[] p = r.Split('|');
                if (p.Length != 4 || !float.TryParse(p[1], NumberStyles.Float, inv, out float x) || !float.TryParse(p[2], NumberStyles.Float, inv, out float y)) continue;
                Spots.Add(new Spot { Settlement = p[0], At = new Vec2(x, y), Kind = p[3] });
            }
            return Spots.Count;
        }

        public static List<string> Rows()
        {
            var inv = CultureInfo.InvariantCulture;
            return Spots.Select(s => $"{s.Settlement}|{s.At.x.ToString("F2", inv)}|{s.At.y.ToString("F2", inv)}|{s.Kind}").ToList();
        }
    }

    /// <summary>
    /// In the siege camp (the player's party besieging a settlement whose siege layer is loaded), Ctrl+K marks the wall
    /// stretch the player looks at (within 60 m): the probe says whether a ladder fits and why not, with the native
    /// ladder's ghost at the spot; Ctrl+K again within 6 s marks it (Ctrl+Shift+K: a tower, with siege_breach_towers). The
    /// engines are built together when the assault is set up. Ctrl+K at a marked spot takes it back.
    /// </summary>
    public class BreachPlanner : MissionLogic
    {
        private BreachSpot _pending;
        private string _pendingKind;
        private float _pendingUntil;
        private GameEntity _ghost;
        private float _ghostUntil;

        public override void OnMissionTick(float dt)
        {
            if (_ghost != null && Mission.CurrentTime > _ghostUntil) ClearGhost();
            if (!BattleSettings.SiegeBreachPoints || Mission.MainAgent == null) return;
            bool ctrl = Input.IsKeyDown(InputKey.LeftControl) || Input.IsKeyDown(InputKey.RightControl);
            if (!ctrl || !Input.IsKeyPressed(InputKey.K)) return;   // (K: no native mission key; Ctrl+B is the fleet launch ashore)
            bool tower = Input.IsKeyDown(InputKey.LeftShift) || Input.IsKeyDown(InputKey.RightShift);
            Mark(tower ? "tower" : "ladder");
        }

        /// <summary>What Ctrl+K does (tests call it with a point instead of the look).</summary>
        public string Mark(string kind, Vec2? at = null)
        {
            CampaignSettlement s = MobileParty.MainParty?.BesiegedSettlement;
            if (s == null) return Say("Breach points are chosen in your siege camp.");
            if (kind == "tower" && !BattleSettings.SiegeBreachTowers) return Say("Siege tower spots are off (siege_breach_towers).");
            SiegeLayer layer = CampaignAssault.Instance?.LayerOf(s.StringId);
            if (layer == null || !layer.Loaded) return Say("The siege works are not laid out yet: wait a little.");
            Vec2? p = at ?? Look();
            if (p == null) return Say("Look at a stretch of wall within 60 m.");
            if (BreachPlan.Remove(s.StringId, p.Value))
            {
                _pending = null;
                return Say("Breach point taken back (it goes with the next assault's set-up).");
            }
            if (_pending != null && Mission.CurrentTime < _pendingUntil && (_pending.At - p.Value).Length < 3f && _pendingKind == kind)
            {
                BreachSpot spot = _pending;
                _pending = null;
                ClearGhost();
                if (!BreachPlan.Add(s.StringId, spot.At, kind)) return Say($"No more breach points this siege (at most {BattleSettings.SiegeBreachMax}).");
                // Built with the others when the assault is set up: one navmesh import for them all (a connected attach
                // re-floods the whole map's navmesh for seconds each time).
                return Say($"Marked: a {kind} will go up here ({spot.Side} lane) when you lead the assault.");
            }
            BreachSpot probe = WallProbe.Probe(Mission, layer, p.Value, BreachPoints.Of(layer).Select(b => b.Spot.Foot));
            if (!probe.Ok) return Say($"No {kind} here: {probe.Reason}.");
            _pending = probe;
            _pendingKind = kind;
            _pendingUntil = Mission.CurrentTime + 6f;
            ShowGhost(probe, kind);
            return Say($"A {probe.Ladder} m wall stretch, {probe.Side} lane: press {(kind == "tower" ? "Ctrl+Shift+K" : "Ctrl+K")} again to mark it.");
        }

        private Vec2? Look()
        {
            Agent me = Mission.MainAgent;
            Vec3 eye = me.GetEyeGlobalPosition();
            Vec3 to = eye + me.LookDirection * 60f;
            if (!Mission.Scene.RayCastForClosestEntityOrTerrain(eye, to, out float d, 0.05f)) return null;
            return (eye + me.LookDirection * d).AsVec2;
        }

        private void ShowGhost(BreachSpot s, string kind)
        {
            ClearGhost();
            foreach (string prefab in kind == "tower" ? new[] { "siege_tower_9m_ghost" } : new[] { $"siege_ladder_{s.Ladder}m_ghost", "siege_ladder_8m_ghost" })
            {
                try
                {
                    MatrixFrame f = MatrixFrame.Identity;
                    f.origin = s.Foot;
                    f.rotation.RotateAboutUp((float)Math.Atan2(s.Inward.y, s.Inward.x) - (float)Math.PI / 2f);
                    _ghost = GameEntity.Instantiate(Mission.Scene, prefab, f, false);
                    if (_ghost != null) break;
                }
                catch (Exception) { _ghost = null; }
            }
            _ghostUntil = Mission.CurrentTime + 6f;
        }

        private void ClearGhost()
        {
            try { _ghost?.Remove(0); } catch (Exception) { }
            _ghost = null;
        }

        private static string Say(string text)
        {
            InformationManager.DisplayMessage(new InformationMessage(text));
            Log.Info("breach plan: " + text);
            return text;
        }
    }
}
