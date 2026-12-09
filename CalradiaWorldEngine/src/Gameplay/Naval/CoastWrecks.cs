using System;
using System.Collections.Generic;
using System.Linq;
using NavalDLC.Missions.MissionLogics;
using NavalDLC.Missions.Objects;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// Things the sea gives back (battle_settings naval_shipwrecks):
    /// <list type="bullet">
    /// <item><b>Wrecks on the coast.</b> One 1.5 km stretch of shore in <see cref="WreckEvery"/> has a hull driven up the
    /// beach, heeled over and half buried (a native boat prefab: ship_a / ship_e), chosen by the cell, so the same
    /// wreck lies in the same place every visit. On foot beside it, "[F] Salvage the wreck": a few trade goods and some
    /// coin; a wreck salvaged stays empty for a season (saved: <see cref="SalvageBehavior"/>).</item>
    /// <item><b>Flotsam.</b> Where a ship goes down (NavalShipsLogic.ShipSunkEvent: sea fights) a scatter of barrels
    /// and crates floats; within reach, from a deck or swimming, "[F] Haul in the flotsam".</item>
    /// </list>
    /// </summary>
    public class CoastWrecks : MissionLogic
    {
        public const float Cell = 1500f, Reach = 1200f, Drop = 1700f, SalvageReach = 9f;
        public const int WreckEvery = 6;
        private static readonly string[] Hulls = { "ship_a", "ship_e", "fishing_boat" };
        private static readonly string[] Floats = { "bd_barrel_a", "bd_barrel_b", "crate_a", "crate_b", "bd_planks_a" };
        private static readonly string[] WreckGoods = { "tools", "linen", "wine", "oil", "iron", "fur", "pottery", "hardwood" };

        private sealed class Wreck
        {
            public long Key;
            public Vec3 At;
            public GameEntity Entity;
        }

        private sealed class Flot
        {
            public Vec2 At;
            public List<GameEntity> Pieces = new List<GameEntity>();
            public float Phase;
        }

        private readonly Dictionary<long, Wreck> _wrecks = new Dictionary<long, Wreck>();
        private readonly HashSet<long> _empty = new HashSet<long>();   // cells checked and found without a beach
        private readonly List<Flot> _flots = new List<Flot>();
        private NavalShipsLogic _ships;
        private float _next;
        private string _shown;
        private Action _act;

        public static int Salvaged { get; private set; }
        public static int Hauled { get; private set; }
        public int Shown => _wrecks.Values.Count(w => w.Entity != null);
        public static CoastWrecks Instance => Mission.Current?.GetMissionBehavior<CoastWrecks>();

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void AfterStart()
        {
            _ships = Mission.GetMissionBehavior<NavalShipsLogic>();
            if (_ships != null) _ships.ShipSunkEvent += OnShipSunk;
        }

        protected override void OnEndMission()
        {
            if (_ships != null) _ships.ShipSunkEvent -= OnShipSunk;
        }

        private void OnShipSunk(MissionShip ship)
        {
            if (!BattleSettings.NavalShipwrecks || ship == null) return;
            try
            {
                Scene scene = Mission.Scene;
                Vec2 at = ship.GlobalFrame.origin.AsVec2;
                var f = new Flot { At = at, Phase = MBRandom.RandomFloat * 6f };
                int n = 4 + MBRandom.RandomInt(4);
                for (int i = 0; i < n; i++)
                {
                    Vec2 p = at + new Vec2(MBRandom.RandomFloat * 24f - 12f, MBRandom.RandomFloat * 24f - 12f);
                    MatrixFrame fr = MatrixFrame.Identity;
                    fr.origin = new Vec3(p.x, p.y, WorldWater.SurfaceAt(scene, p) - 0.2f);
                    fr.rotation.RotateAboutUp(MBRandom.RandomFloat * 6.28f);
                    GameEntity e = GameEntity.Instantiate(scene, Floats[i % Floats.Length], fr);
                    if (e != null) f.Pieces.Add(e);
                }
                if (f.Pieces.Count > 0) _flots.Add(f);
                Log.Info($"coast wrecks: flotsam where {ship.ShipOrigin?.Name} went down ({f.Pieces.Count} pieces)");
            }
            catch (Exception e) { Log.Info($"coast wrecks: flotsam failed: {e.Message}"); }
        }

        public override void OnMissionTick(float dt)
        {
            if (!BattleSettings.NavalShipwrecks || Campaign.Current == null) return;
            try
            {
                Bob();
                if (_act != null && Mission.InputManager != null && Mission.InputManager.IsGameKeyPressed(13) && Free() && NavalFlags.ClaimUseKey())
                {
                    Action a = _act;
                    _act = null;
                    _shown = null;
                    ShipBoardPrompt.Instance?.KeepHelm();
                    a();
                    return;
                }
                if (Mission.CurrentTime < _next) return;
                _next = Mission.CurrentTime + 0.5f;
                Agent me = Mission.MainAgent;
                if (me == null || !me.IsActive()) return;
                Stream(me.Position.AsVec2);
                string text = Find(me, out Action act);
                _act = act;
                if (text != null && text != _shown) InformationManager.DisplayMessage(new InformationMessage($"[F] {text}", Colors.Yellow));
                _shown = text;
            }
            catch (Exception e)
            {
                Log.Info($"coast wrecks: {e.GetType().Name}: {e.Message}");
                _next = Mission.CurrentTime + 5f;
            }
        }

        private bool Free()
        {
            Agent me = Mission.MainAgent;
            return me != null && me.IsActive() && Mission.Mode != MissionMode.Conversation && Interaction.InteractionHub.Instance?.Focused == null &&
                   ShipBoardPrompt.Instance?.Current == null;
        }

        private void Bob()
        {
            if (_flots.Count == 0) return;
            Scene scene = Mission.Scene;
            float t = Mission.CurrentTime;
            foreach (Flot f in _flots)
            {
                for (int i = 0; i < f.Pieces.Count; i++)
                {
                    GameEntity e = f.Pieces[i];
                    if (e == null) continue;
                    MatrixFrame fr = e.GetGlobalFrame();
                    fr.origin.z = WorldWater.SurfaceAt(scene, fr.origin.AsVec2) - 0.25f + 0.08f * (float)Math.Sin(t * 1.3f + f.Phase + i);
                    e.SetGlobalFrame(in fr);
                }
            }
        }

        private static long Key(int i, int j) => ((long)i << 32) ^ (uint)j;

        private void Stream(Vec2 here)
        {
            Scene scene = Mission.Scene;
            int ci = (int)Math.Floor(here.x / Cell), cj = (int)Math.Floor(here.y / Cell);
            for (int i = ci - 1; i <= ci + 1; i++)
            {
                for (int j = cj - 1; j <= cj + 1; j++)
                {
                    long k = Key(i, j);
                    if (_wrecks.ContainsKey(k) || _empty.Contains(k)) continue;
                    // One cell in WreckEvery, by the cell itself (the same every visit).
                    uint h = (uint)(i * 73856093 ^ j * 19349663);
                    if (h % WreckEvery != 0) { _empty.Add(k); continue; }
                    Vec3 beach = Beach(scene, new Vec2(i * Cell, j * Cell), h);
                    if (!beach.IsValid) { _empty.Add(k); continue; }
                    _wrecks[k] = new Wreck { Key = k, At = beach };
                }
            }
            foreach (Wreck w in _wrecks.Values)
            {
                float d = (w.At.AsVec2 - here).Length;
                if (w.Entity == null && d < Reach) Place(w, scene);
                else if (w.Entity != null && d > Drop) { w.Entity.Remove(0); w.Entity = null; }
            }
            // Flotsam far behind is left to the sea.
            for (int i = _flots.Count - 1; i >= 0; i--)
            {
                if ((_flots[i].At - here).Length < 2500f) continue;
                foreach (GameEntity e in _flots[i].Pieces) e?.Remove(0);
                _flots.RemoveAt(i);
            }
        }

        /// <summary>A beach in the cell: dry ground 0.2-2.5 m over the water with water within 40 m (seaward), on the navmesh.</summary>
        private static Vec3 Beach(Scene scene, Vec2 corner, uint seed)
        {
            var rnd = new Random((int)seed);
            for (int n = 0; n < 40; n++)
            {
                Vec2 p = corner + new Vec2((float)rnd.NextDouble() * Cell, (float)rnd.NextDouble() * Cell);
                float water = WorldWater.LevelAt(scene, p);
                float h = scene.GetTerrainHeight(p, true);
                if (h < water + 0.2f || h > water + 2.5f) continue;
                bool wet = false;
                for (int k = 0; k < 8 && !wet; k++)
                {
                    float a = k * (float)Math.PI / 4f;
                    Vec2 q = p + new Vec2((float)Math.Cos(a), (float)Math.Sin(a)) * 40f;
                    wet = WorldWater.DepthAt(scene, q) > 1f;
                }
                if (!wet) continue;
                var face = PathFaceRecord.NullFaceRecord;
                scene.GetNavMeshFaceIndex(ref face, new Vec3(p.x, p.y, h + 0.3f), true);
                if (!face.IsValid()) continue;
                return new Vec3(p.x, p.y, h);
            }
            return Vec3.Invalid;
        }

        private void Place(Wreck w, Scene scene)
        {
            uint h = (uint)w.Key;
            MatrixFrame fr = MatrixFrame.Identity;
            fr.rotation.RotateAboutUp((h % 360) * (float)Math.PI / 180f);
            fr.rotation.RotateAboutForward(0.35f + (h % 7) * 0.03f);   // heeled over on the sand
            fr.rotation.RotateAboutSide(0.06f);
            fr.origin = new Vec3(w.At.x, w.At.y, w.At.z - 0.9f);         // half buried
            w.Entity = GameEntity.Instantiate(scene, Hulls[h % Hulls.Length], fr);
            if (w.Entity == null) Log.Info($"coast wrecks: no prefab {Hulls[h % Hulls.Length]}");
        }

        private string Find(Agent me, out Action act)
        {
            act = null;
            Vec2 here = me.Position.AsVec2;
            SalvageBehavior sb = SalvageBehavior.Instance;
            Wreck w = _wrecks.Values.Where(x => x.Entity != null).OrderBy(x => (x.At.AsVec2 - here).Length).FirstOrDefault();
            if (w != null && (w.At.AsVec2 - here).Length < SalvageReach && me.MountAgent == null)
            {
                if (sb != null && sb.Empty(w.Key)) return null;
                act = () => Salvage(w);
                return "Salvage the wreck";
            }
            Flot f = _flots.OrderBy(x => (x.At - here).Length).FirstOrDefault();
            if (f != null && (f.At - here).Length < 20f)
            {
                act = () => Haul(f);
                return "Haul in the flotsam";
            }
            return null;
        }

        private static void Give(string[] from, int kinds, int most, out string what)
        {
            var got = new List<string>();
            for (int i = 0; i < kinds; i++)
            {
                ItemObject it = MBObjectManager.Instance.GetObject<ItemObject>(from[MBRandom.RandomInt(from.Length)]);
                if (it == null) continue;
                int n = 1 + MBRandom.RandomInt(most);
                MobileParty.MainParty.ItemRoster.AddToCounts(it, n);
                got.Add($"{n} {it.Name}");
            }
            what = got.Count > 0 ? string.Join(", ", got) : "nothing worth the carrying";
        }

        private void Salvage(Wreck w)
        {
            Give(WreckGoods, 1 + MBRandom.RandomInt(3), 4, out string what);
            int coin = 20 + MBRandom.RandomInt(100);
            GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, coin, true);
            SalvageBehavior.Instance?.Mark(w.Key);
            Salvaged++;
            InformationManager.DisplayMessage(new InformationMessage($"From the wreck: {what}, and {coin} denars in a rotten purse.", Colors.Yellow));
            Log.Info($"coast wrecks: salvaged the wreck at ({w.At.x:F0},{w.At.y:F0}): {what}, {coin} denars");
        }

        private void Haul(Flot f)
        {
            Give(WreckGoods, 1 + MBRandom.RandomInt(2), 3, out string what);
            foreach (GameEntity e in f.Pieces) e?.Remove(0);
            _flots.Remove(f);
            Hauled++;
            InformationManager.DisplayMessage(new InformationMessage($"Hauled aboard from the water: {what}.", Colors.Yellow));
            Log.Info($"coast wrecks: flotsam hauled in: {what}");
        }

        /// <summary>Which wrecks have been salvaged, and when (empty for a season, 21 days).</summary>
        public sealed class SalvageBehavior : CampaignBehaviorBase
        {
            private List<string> _done = new List<string>();
            public static SalvageBehavior Instance { get; private set; }

            public SalvageBehavior() { Instance = this; }
            public override void RegisterEvents() { }
            public override void SyncData(IDataStore dataStore) => dataStore.SyncData("cwe_wrecks_salvaged", ref _done);

            public bool Empty(long key)
            {
                string k = key.ToString();
                string row = _done?.FirstOrDefault(r => r.StartsWith(k + ":"));
                return row != null && double.TryParse(row.Substring(k.Length + 1), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double day) &&
                       CampaignTime.Now.ToDays - day < 21.0;
            }

            public void Mark(long key)
            {
                if (_done == null) _done = new List<string>();
                string k = key.ToString();
                _done.RemoveAll(r => r.StartsWith(k + ":"));
                _done.Add(k + ":" + CampaignTime.Now.ToDays.ToString(System.Globalization.CultureInfo.InvariantCulture));
                if (_done.Count > 400) _done.RemoveAt(0);
            }
        }
    }
}
