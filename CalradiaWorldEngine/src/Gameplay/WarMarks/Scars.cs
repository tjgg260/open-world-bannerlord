using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.WorldMap;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.WarMarks
{
    /// <summary>
    /// Burning and rebuilt villages (WISHLIST_WORLD 2, "VillageScars"; battle_settings war_marks), driven only by the
    /// village's native state and hit points (RaidEventComponent drains them, VillageHealCampaignBehavior's 0.06-0.12 a
    /// day brings them back to 1 and the village to Normal), so nothing is saved:
    /// <list type="table">
    /// <item>BeingRaided: a fire per native 0.05 hit-point chunk (at most 12), nearest the middle first, a smoke column
    /// (seen up to <see cref="SmokeMetres"/>);</item>
    /// <item>Looted, hit points under 0.2: ruins -- burnt wood and ashes at every house, smoke at a third while under 0.1,
    /// the houses' colour factor darkened (the untested charring of the doc; the overlays carry it if the shader
    /// ignores it);</item>
    /// <item>0.2-0.7: rebuilding -- scaffolds at four houses in ten, timber heaps and logs beside them;</item>
    /// <item>0.7-1: new timber -- the last scaffolds; then Normal: as before.</item>
    /// </list>
    /// Houses are the village's building props by prefab name (house, hut, barn, shed, storage) until the builder's burn
    /// kit marks them. Crops, animals and refugees wait for that kit and Wilderness C.
    /// war_burned_swaps: where native has a <c>_burned</c> mesh for a house (the Battanian pict houses: <see cref="BurnedSwaps"/>), the
    /// ruined village's houses are swapped for it (all of them in the ruins, half while it is rebuilt) and restored with it.
    /// </summary>
    public class VillageScars : MissionLogic
    {
        public const float ShowMetres = 700f, SmokeMetres = 4000f;
        public const int MaxFires = 12, MaxHouses = 40;
        public const uint Charred = 0xFF4A4038u, Clean = 0xFFFFFFFFu;

        public enum Phase { None, Burning, Ruins, Rebuilding, NewTimber, Smoke }

        public sealed class Scar
        {
            public Settlement Village;
            public Phase Phase;
            public int Fires;
            public float HitPoints;
            public readonly List<GameEntity> Props = new List<GameEntity>();
            public readonly List<GameEntity> Charred = new List<GameEntity>();
            public readonly List<GameEntity> Hidden = new List<GameEntity>();
            public readonly List<GameEntity> Burned = new List<GameEntity>();
            public bool Swapped;
            /// <summary>R-143 aftermath_livestock: the carcasses laid in these ruins.</summary>
            public int Carcasses;
        }

        private readonly Dictionary<Settlement, Scar> _scars = new Dictionary<Settlement, Scar>();
        private readonly Dictionary<string, List<Vec3>> _houses = new Dictionary<string, List<Vec3>>();
        private float _timer;

        public static VillageScars Instance => Mission.Current?.GetMissionBehavior<VillageScars>();
        public Scar Of(Settlement s) => _scars.TryGetValue(s, out Scar x) ? x : null;
        public int PropsShown => _scars.Values.Sum(s => s.Props.Count);

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            if (!BattleSites.Enabled || Campaign.Current == null || OpenWorldCampaignContext.Current == null) return;
            if ((_timer -= dt) > 0f) return;
            _timer = 1f;
            Agent me = Mission.MainAgent;
            if (me == null) return;
            Vec2 here = me.Position.AsVec2;
            foreach (Place p in WorldPlaces.All)
            {
                Settlement s = p.Settlement;
                if (s?.Village == null) continue;
                float d = (p.Centre - here).Length;
                Phase want = PhaseOf(s, d);
                _scars.TryGetValue(s, out Scar scar);
                if (want == Phase.None)
                {
                    if (scar != null) Clear(scar, remove: true);
                    continue;
                }
                if (scar == null) _scars[s] = scar = new Scar { Village = s };
                int fires = want == Phase.Burning ? Math.Min(MaxFires, (int)((1f - s.SettlementHitPoints) / 0.05f)) : 0;
                if (scar.Phase != want || scar.Fires != fires) Dress(scar, p, want, fires);
                else if (!scar.Swapped && (scar.Phase == Phase.Ruins || scar.Phase == Phase.Rebuilding)) Swap(scar);   // (the village streamed in after the scars were laid)
            }
        }

        /// <summary>The houses native has a burned mesh for, swapped: all of them in the ruins, half while rebuilding.</summary>
        private void Swap(Scar scar)
        {
            if (!BattleSettings.WarBurnedSwaps || (scar.Phase != Phase.Ruins && scar.Phase != Phase.Rebuilding)) return;
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            if (loader == null || !loader.StreamComplete(scar.Village.StringId)) return;
            scar.Swapped = true;   // (once the village is in: the retry is for a village still streaming)
            int n = BurnedSwaps.Apply(scar.Village.StringId, scar.Phase == Phase.Ruins ? 1f : 0.5f, scar.Village.StringId.GetHashCode(), scar.Hidden, scar.Burned);
            if (n > 0) Log.Info($"war marks: {scar.Village.Name} -- {n} houses swapped for their burned meshes");
        }

        protected override void OnEndMission()
        {
            foreach (Scar s in _scars.Values.ToList()) Clear(s, remove: true);
            base.OnEndMission();
        }

        public static Phase PhaseOf(Settlement s, float metres)
        {
            Village v = s.Village;
            if (v == null) return Phase.None;
            float hp = s.SettlementHitPoints;
            bool near = metres < ShowMetres;
            switch (v.VillageState)
            {
                case Village.VillageStates.BeingRaided:
                    if (near && Raids.RaidPresence.Enabled) return Phase.None;   // RaidPresence burns it, house by house
                    return near ? Phase.Burning : metres < SmokeMetres ? Phase.Smoke : Phase.None;
                case Village.VillageStates.Looted:
                    if (!near) return hp < 0.05f && metres < SmokeMetres ? Phase.Smoke : Phase.None;
                    return hp < 0.2f ? Phase.Ruins : hp < 0.7f ? Phase.Rebuilding : Phase.NewTimber;
                default:
                    return Phase.None;
            }
        }

        private List<Vec3> Houses(Settlement s)
        {
            if (_houses.TryGetValue(s.StringId, out var list) && list.Count > 0) return list;
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            list = (loader?.PropPositions(s.StringId, IsHouse) ?? new List<Vec3>()).Take(MaxHouses).ToList();
            _houses[s.StringId] = list;
            return list;
        }

        internal static bool IsHouse(string prefab) =>
            !prefab.StartsWith("sp_") && !prefab.Contains("fence") && !prefab.Contains("basement") &&
            (prefab.Contains("house") || prefab.StartsWith("hut_") || prefab.Contains("barn") || prefab.Contains("shed") || prefab.Contains("storage"));

        private void Dress(Scar scar, Place p, Phase phase, int fires)
        {
            Clear(scar, remove: false);
            scar.Phase = phase;
            scar.Fires = fires;
            scar.HitPoints = scar.Village.SettlementHitPoints;
            // (Smoke far off uses no houses: reading a village's rows from disk on the main thread is for those near enough to burn.)
            List<Vec3> houses = phase == Phase.Smoke ? new List<Vec3>() : Houses(scar.Village).OrderBy(h => (h.AsVec2 - p.Centre).LengthSquared).ToList();
            var rng = new Random(scar.Village.StringId.GetHashCode());
            switch (phase)
            {
                case Phase.Smoke:
                    Put(scar, "battleground_smoke_far", p.Centre);
                    break;
                case Phase.Burning:
                    for (int i = 0; i < fires && i < houses.Count; i++) Put(scar, "outdoor_fire_large", houses[i].AsVec2);
                    Put(scar, "battleground_smoke_far", p.Centre);
                    break;
                case Phase.Ruins:
                    string[] burnt = { "burned_wood_a", "burned_wood_b", "burned_wood_c", "burned_wood_d", "burned_wood_e", "burned_wood_f" };
                    for (int i = 0; i < houses.Count; i++)
                    {
                        Vec2 h = houses[i].AsVec2;
                        Put(scar, burnt[rng.Next(burnt.Length)], h + Jitter(rng, 2f));
                        Put(scar, rng.Next(2) == 0 ? "ashes_a" : "ashes_b", h + Jitter(rng, 3f));
                        if (scar.Village.SettlementHitPoints < 0.1f && i % 3 == 0) Put(scar, "burned_smoke_a", h);
                    }
                    Char(scar, p, true);
                    Swap(scar);
                    if (BattleSettings.AftermathLivestock && BattleSettings.PbAssets) Livestock(scar, p, houses);
                    break;
                case Phase.Rebuilding:
                case Phase.NewTimber:
                    float share = phase == Phase.Rebuilding ? 0.4f : 0.15f;
                    string[] timber = { "bd_wood_heap_a", "bd_wood_heap_b", "bd_wood_heap_c", "log_pine_a", "log_pine_b" };
                    for (int i = 0; i < houses.Count; i++)
                    {
                        if (rng.NextDouble() > share) continue;
                        Vec2 h = houses[i].AsVec2;
                        Put(scar, rng.Next(2) == 0 ? "castle_scaffold_a" : "castle_scaffold_b", h + Jitter(rng, 1.5f));
                        Put(scar, timber[rng.Next(timber.Length)], h + Jitter(rng, 5f));
                    }
                    if (phase == Phase.Rebuilding) Swap(scar);
                    break;
            }
            Log.Info($"war marks: {scar.Village.Name} -- {phase} (state {scar.Village.Village.VillageState}, hit points {scar.Village.SettlementHitPoints:F2}): {scar.Props.Count} pieces, {scar.Charred.Count} houses charred");
        }

        /// <summary>R-143 aftermath_livestock: the beasts the raiders killed, by the houses and in the open between them
        /// (AftermathRules.RaidedLivestock: the herd by village type, fewer as the village heals). Its own seed, so the ruins'
        /// shipped lay-out draws the same as before; each spot passes the ground rules (no road, water, slope, uneven ground) or
        /// the beast is left out.</summary>
        private void Livestock(Scar scar, Place p, List<Vec3> houses)
        {
            Settlement v = scar.Village;
            int seed = v.StringId.GetHashCode() ^ 0x5143;
            List<Aftermath.AftermathRules.Beast> beasts = Aftermath.AftermathRules.RaidedLivestock(v.Village?.VillageType?.StringId, v.SettlementHitPoints, seed);
            var rng = new Random(seed);
            int laid = 0;
            for (int i = 0; i < beasts.Count; i++)
            {
                Aftermath.AftermathRules.Beast b = beasts[i];
                Vec2 near = houses.Count > 0 ? houses[i % houses.Count].AsVec2 : p.Centre;
                float a = (float)rng.NextDouble() * MathF.TwoPI, out_ = 6f + (float)rng.NextDouble() * 6f;
                near += new Vec2(MathF.Cos(a), MathF.Sin(a)) * out_;
                Vec2? at = Aftermath.AftermathGround.Find(Mission.Scene, near, 4f, Aftermath.AftermathRules.Radius(b), rng, 5, inSettlementOk: true);
                if (at == null) continue;
                GameEntity e = BattleSites.Make(Aftermath.AftermathRules.Prefab(b), Aftermath.AftermathGround.Frame(at.Value, (float)rng.NextDouble() * MathF.TwoPI));
                if (e == null) continue;
                scar.Props.Add(e);
                laid++;
            }
            scar.Carcasses = laid;
            CarcassesLaid += laid;
        }

        /// <summary>R-143: carcasses laid in all villages this session (the test words' census).</summary>
        public static int CarcassesLaid { get; private set; }

        private static Vec2 Jitter(Random rng, float r) => new Vec2((float)(rng.NextDouble() - 0.5) * 2f * r, (float)(rng.NextDouble() - 0.5) * 2f * r);

        private void Put(Scar scar, string prefab, Vec2 at)
        {
            try
            {
                MatrixFrame f = MatrixFrame.Identity;
                f.rotation.RotateAboutUp((at.x * 13f + at.y * 7f) % MathF.TwoPI);
                f.origin = new Vec3(at.x, at.y, Mission.Scene.GetTerrainHeight(at, true));
                GameEntity e = BattleSites.Make(prefab, f);
                if (e != null) scar.Props.Add(e);
            }
            catch (Exception ex)
            {
                Log.Info($"war marks: {prefab} not placed: {ex.Message}");
            }
        }

        /// <summary>The village's house entities (streamed pieces) darkened, or back to their colour.</summary>
        private void Char(Scar scar, Place p, bool on)
        {
            if (!on)
            {
                foreach (GameEntity e in scar.Charred) { try { e.SetFactorColor(Clean); } catch (Exception) { } }
                scar.Charred.Clear();
                return;
            }
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            foreach (GameEntity e in loader?.StreamedEntities(scar.Village.StringId) ?? new List<GameEntity>())
            {
                string name = e.Name ?? "";
                if (!IsHouse(name)) continue;
                try { e.SetFactorColor(Charred); scar.Charred.Add(e); } catch (Exception) { }
            }
        }

        private void Clear(Scar scar, bool remove)
        {
            foreach (GameEntity e in scar.Props) { try { e.Remove(0); } catch (Exception) { } }
            scar.Props.Clear();
            BurnedSwaps.Restore(scar.Hidden, scar.Burned);
            scar.Swapped = false;
            Char(scar, null, false);
            scar.Phase = Phase.None;
            scar.Fires = 0;
            if (remove) _scars.Remove(scar.Village);
        }
    }

    /// <summary>
    /// Sacked towns (WISHLIST_WORLD 2, "TownScars"; battle_settings war_marks): CampaignEvents.OnSiegeAftermathApplied
    /// (v1.5.5: attacker, settlement, Devastate / Pillage / ShowMercy, previous owner clan, contributions) is recorded
    /// (saved); for a week after a pillage, two after a devastation (three days after mercy), the town's centre shows
    /// burnt timber and rubble at a share of its street spots, broken carts, smoke for the first two days and ashes and
    /// dropped weapons for the first (not the game's corpse prefabs: dead_body and corpse_attacker are editor rigs -- a
    /// ragdoll, an editor-only script -- and the integration build went down placing them). Native prosperity already thins its people. Broken walls stay the siege layer's
    /// (they show solid again as the native 4% a day repairs them).
    /// </summary>
    public class TownScarsBehavior : CampaignBehaviorBase
    {
        private readonly Dictionary<string, CampaignTime> _when = new Dictionary<string, CampaignTime>();
        private readonly Dictionary<string, int> _how = new Dictionary<string, int>();
        private string _saved = "";

        public static TownScarsBehavior Instance => Campaign.Current?.GetCampaignBehavior<TownScarsBehavior>();

        public override void RegisterEvents()
        {
            CampaignEvents.OnSiegeAftermathAppliedEvent.AddNonSerializedListener(this, (attacker, settlement, aftermath, clan, shares) => Record(settlement, aftermath));
        }

        public override void SyncData(IDataStore dataStore)
        {
            // One string ("id|hours|how;..."): a dictionary would need its own save container definition.
            if (dataStore.IsSaving)
                _saved = string.Join(";", _when.Select(kv => $"{kv.Key}|{kv.Value.ToHours.ToString(System.Globalization.CultureInfo.InvariantCulture)}|{_how[kv.Key]}"));
            dataStore.SyncData("cwe_town_scars", ref _saved);
            if (dataStore.IsLoading)
            {
                _when.Clear();
                _how.Clear();
                foreach (string row in (_saved ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] f = row.Split('|');
                    if (f.Length < 3 || !double.TryParse(f[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double h)) continue;
                    _when[f[0]] = CampaignTime.Hours((float)h);
                    _how[f[0]] = int.TryParse(f[2], out int k) ? k : 1;
                }
            }
        }

        /// <summary>A sack recorded (the event; tests call it).</summary>
        public void Record(Settlement s, SiegeAftermathAction.SiegeAftermath how)
        {
            if (s == null) return;
            _when[s.StringId] = CampaignTime.Now;
            _how[s.StringId] = (int)how;
            Log.Info($"war marks: {s.Name} sacked ({how}) -- scars for {Days(how):F0} days");
        }

        public void Forget(Settlement s)
        {
            _when.Remove(s.StringId);
            _how.Remove(s.StringId);
        }

        public static float Days(SiegeAftermathAction.SiegeAftermath how) =>
            how == SiegeAftermathAction.SiegeAftermath.Devastate ? 14f : how == SiegeAftermathAction.SiegeAftermath.Pillage ? 7f : 3f;

        /// <summary>Days since the sack and how long it shows, or false.</summary>
        public bool Scarred(Settlement s, out float age, out float lasts)
        {
            age = lasts = 0f;
            if (s == null || !_when.TryGetValue(s.StringId, out CampaignTime t)) return false;
            age = (float)(CampaignTime.Now - t).ToDays;
            lasts = Days((SiegeAftermathAction.SiegeAftermath)_how[s.StringId]);
            if (age < lasts) return true;
            _when.Remove(s.StringId);
            _how.Remove(s.StringId);
            return false;
        }
    }

    /// <summary>The sacked towns' look near the player (<see cref="TownScarsBehavior"/>).</summary>
    public class TownScars : MissionLogic
    {
        public const float ShowMetres = 600f;
        private readonly Dictionary<Settlement, (int Stage, List<GameEntity> Props)> _shown = new Dictionary<Settlement, (int, List<GameEntity>)>();
        private readonly Dictionary<Settlement, (List<GameEntity> Hidden, List<GameEntity> Burned, bool Done)> _burned = new Dictionary<Settlement, (List<GameEntity>, List<GameEntity>, bool)>();
        private float _timer;

        public static TownScars Instance => Mission.Current?.GetMissionBehavior<TownScars>();
        public int PropsShown => _shown.Values.Sum(x => x.Props.Count);

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            if (!BattleSites.Enabled || Campaign.Current == null || OpenWorldCampaignContext.Current == null) return;
            if ((_timer -= dt) > 0f) return;
            _timer = 2f;
            Agent me = Mission.MainAgent;
            TownScarsBehavior b = TownScarsBehavior.Instance;
            if (me == null || b == null) return;
            foreach (Place p in WorldPlaces.All.Where(x => x.Kind == "town" || x.Kind == "castle"))
            {
                bool near = (p.Centre - me.Position.AsVec2).Length < ShowMetres;
                int stage = near && b.Scarred(p.Settlement, out float age, out _) ? (age < 1f ? 3 : age < 2f ? 2 : 1) : 0;
                _shown.TryGetValue(p.Settlement, out var had);
                if (stage == (had.Props == null ? 0 : had.Stage))
                {
                    if (stage > 0) SwapHouses(p, stage);   // (the town streamed in after the scars were laid)
                    continue;
                }
                if (had.Props != null) foreach (GameEntity e in had.Props) { try { e.Remove(0); } catch (Exception) { } }
                _shown.Remove(p.Settlement);
                ReturnHouses(p.Settlement);
                if (stage > 0) { _shown[p.Settlement] = (stage, Dress(p, stage)); SwapHouses(p, stage); }
            }
        }

        /// <summary>war_burned_swaps: a share of the town's houses that native has a burned mesh for, swapped while it shows its sack.</summary>
        private void SwapHouses(Place p, int stage)
        {
            if (!BattleSettings.WarBurnedSwaps) return;
            if (!_burned.TryGetValue(p.Settlement, out var b)) b = (new List<GameEntity>(), new List<GameEntity>(), false);
            if (b.Done) return;
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            if (loader == null || !loader.StreamComplete(p.Id)) return;
            int n = BurnedSwaps.Apply(p.Id, stage == 3 ? 0.45f : stage == 2 ? 0.35f : 0.25f, p.Id.GetHashCode(), b.Hidden, b.Burned);
            _burned[p.Settlement] = (b.Hidden, b.Burned, true);
            if (n > 0) Log.Info($"war marks: {p.Settlement.Name} -- {n} houses swapped for their burned meshes");
        }

        private void ReturnHouses(Settlement s)
        {
            if (!_burned.TryGetValue(s, out var b)) return;
            BurnedSwaps.Restore(b.Hidden, b.Burned);
            _burned.Remove(s);
        }

        protected override void OnEndMission()
        {
            foreach (var x in _shown.Values) foreach (GameEntity e in x.Props) { try { e.Remove(0); } catch (Exception) { } }
            _shown.Clear();
            foreach (var x in _burned.Values) BurnedSwaps.Restore(x.Hidden, x.Burned);
            _burned.Clear();
            base.OnEndMission();
        }

        private static readonly string[] Fresh = { "ashes_a", "ashes_b", "weapon_heap_sword_a", "weapon_heap_axe_a", "weapon_heap_arrow_a" };

        private List<GameEntity> Dress(Place p, int stage)
        {
            var list = new List<GameEntity>();
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            var spots = loader?.PropPositions(p.Id, n => n.StartsWith("sp_npc_") || n == "sp_shop_seller") ?? new List<Vec3>();
            string culture = p.Settlement.Culture?.StringId ?? "empire";
            // (Rubble: the game has no top-level debris prefab -- debris_empire_l1 / debris_aserai_l1 do not exist.)
            string[] rubble = { "stone_pile_a", "stone_pile_b", "stone_pile_c" };
            string[] burnt = { "burned_wood_a", "burned_wood_c", "burned_wood_e" };
            var rng = new Random(p.Id.GetHashCode());
            int i = 0;
            foreach (Vec3 s in spots.OrderBy(_ => rng.Next()).Take(24))
            {
                string prefab = i % 4 == 0 ? rubble[rng.Next(rubble.Length)] : i % 4 == 1 ? "bd_cartbroken_" + (char)('a' + rng.Next(4)) : burnt[rng.Next(burnt.Length)];
                Add(list, prefab, s.AsVec2 + new Vec2(2f, 1f), rng);
                if (stage >= 2 && i % 5 == 0) Add(list, "burned_smoke_a", s.AsVec2, rng);
                if (stage >= 3 && i % 3 == 0) Add(list, Fresh[rng.Next(Fresh.Length)], s.AsVec2 + new Vec2(-1.5f, 0.5f), rng);
                i++;
            }
            Log.Info($"war marks: {p.Settlement.Name} shows its sack (stage {stage}): {list.Count} pieces");
            return list;
        }

        private void Add(List<GameEntity> list, string prefab, Vec2 at, Random rng)
        {
            try
            {
                MatrixFrame f = MatrixFrame.Identity;
                f.rotation.RotateAboutUp((float)rng.NextDouble() * MathF.TwoPI);
                f.origin = new Vec3(at.x, at.y, Mission.Scene.GetTerrainHeight(at, true));
                GameEntity e = BattleSites.Make(prefab, f);
                if (e != null) list.Add(e);
            }
            catch (Exception ex)
            {
                Log.Info($"war marks: {prefab} not placed: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Burned house swaps (battle_settings war_burned_swaps). Native ships a <c>_burned</c> mesh for a few house prefabs (pict_houses_b,
    /// pict_houses_e, pict_houses_m, pict_town_house_b: the Battanian ones; the game's own Battanian hideouts and castles carry them as
    /// ruins). A streamed house with such a counterpart is hidden (and its collision switched off) and the burned prefab set in its
    /// place, at its frame; <see cref="Restore"/> reverses it. Other cultures have no burned meshes and are left to the scars' ash,
    /// charring and scaffolds.
    /// </summary>
    internal static class BurnedSwaps
    {
        private static readonly Dictionary<string, bool> Known = new Dictionary<string, bool>();

        internal static bool HasBurned(string prefab)
        {
            if (string.IsNullOrEmpty(prefab)) return false;
            if (!Known.TryGetValue(prefab, out bool ok)) Known[prefab] = ok = !prefab.EndsWith("_burned") && GameEntity.PrefabExists(prefab + "_burned");
            return ok;
        }

        private static string Match(GameEntity e)
        {
            string a = e.GetPrefabName();
            if (HasBurned(a)) return a;
            string b = e.Name;
            return HasBurned(b) ? b : null;
        }

        /// <summary>Swaps a share of the settlement's streamed houses; returns how many.</summary>
        public static int Apply(string settlementId, float share, int seed, List<GameEntity> hidden, List<GameEntity> burned)
        {
            NativeSettlementLoader loader = Mission.Current?.GetMissionBehavior<NativeSettlementLoader>();
            if (loader == null || share <= 0f) return 0;
            var rng = new Random(seed);
            var done = new HashSet<GameEntity>(hidden);
            int n = 0;
            foreach (GameEntity e in loader.StreamedEntities(settlementId))
            {
                try
                {
                    if (e == null || e.Scene == null || done.Contains(e)) continue;
                    string name = Match(e);
                    if (name == null || rng.NextDouble() > share) continue;
                    GameEntity ruin = GameEntity.Instantiate(Mission.Current.Scene, name + "_burned", e.GetGlobalFrame(), true);
                    if (ruin == null) continue;
                    e.SetVisibilityExcludeParents(false);
                    try { e.SetPhysicsState(false, true); } catch (Exception) { }
                    hidden.Add(e);
                    burned.Add(ruin);
                    n++;
                }
                catch (Exception ex) { Log.Info($"war marks: a burned swap failed: {ex.GetType().Name}: {ex.Message}"); }
            }
            return n;
        }

        public static void Restore(List<GameEntity> hidden, List<GameEntity> burned)
        {
            foreach (GameEntity e in burned) { try { e.Remove(0); } catch (Exception) { } }
            burned.Clear();
            foreach (GameEntity e in hidden)
            {
                try
                {
                    if (e.Scene == null) continue;   // (streamed out meanwhile)
                    e.SetVisibilityExcludeParents(true);
                    e.SetPhysicsState(true, true);
                }
                catch (Exception) { }
            }
            hidden.Clear();
        }
    }
}
