using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Interaction;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Survival
{
    /// <summary>
    /// Foraging on foot (ALIVE_WORLD 7.3, behind battle_settings alive_foraging; the camp's "Send men foraging" is Survival's).
    /// Patches of what the country gives lie about it, seeded by place (a 128 m cell either has one or not, the same every visit):
    /// greens on the plain and the steppe, berries and mushrooms in the forest, herbs on the hills, none in the desert or the
    /// snow. They show as a native prop (a basket of cabbage or apples, a mushroom, a plant) at least 80 m ahead, so nothing
    /// pops, and the use key beside one gathers it: a few native foods for the party's stores (what is gathered counts as
    /// food, never grain or meat), or from the herbs a poultice for the wounded (up to three men on their feet again). A
    /// gathered patch grows back in five days. Scouting XP for every gathering, Medicine for herbs. Only on foot, away from a
    /// settlement, not in a fight, a talk or a menu; six patches at most.
    /// </summary>
    public class Gathering : MissionLogic
    {
        public const float Cell = 128f, BuildMin = 80f, BuildMax = 125f, UseMetres = 2.2f, KeepMetres = 170f, RegrowDays = 5f;
        public const int MaxPatches = 6;

        private sealed class Patch
        {
            public string Key, Kind;
            public Vec3 At;
            public GameEntity Entity;
            public readonly List<GameEntity> Rest = new List<GameEntity>();   // the plants round it (alive_foraging_saddle)
            public bool Announced;   // the "[F] Gather" line is said once for a patch
            public bool Hinted;      // the line to a rider, once for a patch
        }

        private readonly Dictionary<string, Patch> _patches = new Dictionary<string, Patch>();
        private readonly HashSet<string> _empty = new HashSet<string>();
        private static readonly Dictionary<string, double> Gathered = new Dictionary<string, double>();
        private float _timer;
        private Patch _prompted;

        public override void AfterStart() => Gathered.Clear();   // (regrowth is per world mission: a load or a new campaign starts afresh)

        public static int Built { get; private set; }
        public static int Gatherings { get; private set; }
        public static int Hints { get; private set; }
        /// <summary>Tests and the log: of the hints, how many were from sight (past 14 m), how many sightings a wall or a rise hid, where the last patch told of lies and what was said.</summary>
        public static int SightHints { get; private set; }
        public static int SightBlocked { get; private set; }
        public static Vec2 LastHintAt { get; private set; }
        public static string LastHint { get; private set; } = "";

        /// <summary>The nearest patch standing within a distance, if any.</summary>
        public Vec3? NearestPatch(Vec2 at, float within)
        {
            Patch best = null;
            float bd = within;
            foreach (Patch p in _patches.Values)
            {
                float d = (p.At.AsVec2 - at).Length;
                if (d < bd) { bd = d; best = p; }
            }
            return best?.At;
        }
        public static int BuiltForRider { get; private set; }
        public static string LastGathered { get; private set; } = "";

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            bool on = (BattleSettings.AliveForaging || BattleSettings.WaterSources) && SurvivalBehavior.Enabled;
            Agent me = Mission.MainAgent;
            if (!on || me == null || !me.IsActive() || Campaign.Current == null || MobileParty.MainParty == null)
            {
                if (_patches.Count > 0) Clear();
                return;
            }
            try
            {
                if (_patches.Count > 0 && _prompted != null) Use(me);
                if ((_timer -= dt) > 0f) return;
                _timer = 0.5f;
                if (Interiors.Interiors.IsInside || MobileParty.MainParty.CurrentSettlement != null || MobileParty.MainParty.IsCurrentlyAtSea) { Clear(); return; }
                Tend(me, BattleSettings.AliveForaging);
            }
            catch (Exception e)
            {
                Log.Info($"foraging: {e.GetType().Name}: {e.Message}");
                _timer = 10f;
            }
        }

        private void Clear()
        {
            foreach (Patch p in _patches.Values) Remove(p);
            _patches.Clear();
            _prompted = null;
        }

        private static void Remove(Patch p)
        {
            try { p.Entity?.Remove(0); } catch (Exception) { }
            p.Entity = null;
            foreach (GameEntity e in p.Rest) { try { e?.Remove(0); } catch (Exception) { } }
            p.Rest.Clear();
        }

        protected override void OnEndMission() => Clear();

        // ---------------------------------------------------------------- the patches

        private static bool Busy(Agent me) => me.MountAgent != null || Occupied();

        private static bool Occupied() =>
            Mission.Current.Mode == MissionMode.Battle || Mission.Current.Mode == MissionMode.Conversation || Campaign.Current.CurrentMenuContext != null
            || Campaign.Current.ConversationManager.IsConversationInProgress || Context.OpenWorldCampaignContext.InPlayerFight;

        /// <summary>How far a rider is told of a patch ("get down to gather it").</summary>
        public const float HintMetres = 14f;

        private void Tend(Agent me, bool foraging)
        {
            Vec2 here = me.Position.AsVec2;
            if (BattleSettings.WaterSources && Alive.Fishing.Instance?.WaterWithin(here, 35f) == true) SurvivalBehavior.Instance?.Drink("the water's edge");
            if (!foraging) { if (_patches.Count > 0) Clear(); return; }
            // Far patches go, ones gathered are marked to grow back.
            foreach (Patch p in _patches.Values.Where(x => (x.At.AsVec2 - here).Length > KeepMetres).ToList()) { Remove(p); _patches.Remove(p.Key); }
            if (_prompted != null && !_patches.ContainsValue(_prompted)) _prompted = null;
            // The nearest patch in reach: the prompt.
            Patch near = null;
            float best = UseMetres;
            if (!Busy(me))
                foreach (Patch p in _patches.Values) { float d = (p.At.AsVec2 - here).Length; if (d < best) { best = d; near = p; } }
            if (near != _prompted)
            {
                _prompted = near;
                if (near != null && !near.Announced) { near.Announced = true; Say($"[{GameTexts.FindText("str_ui_agent_interaction_use")}] Gather {Describe(near.Kind)}"); }
            }
            // From the saddle (alive_foraging_saddle): patches are laid while riding too, a clump a rider can see, and he is told
            // of one he comes near. Before, none was built while mounted, so a rider never met a patch at all.
            bool saddle = BattleSettings.AliveForagingSaddle && me.MountAgent != null && !Occupied();
            if (saddle)
            {
                // alive_foraging_sight: told of a patch from 40 m, the one within 75 degrees of where he looks and in clear sight, which side and how far
                // (Logic/ForageSight; vc7 run 20261125_091805: patches are laid 80-125 m off and were told of only within 14 m, 17 laid and none told).
                bool sight = BattleSettings.AliveForagingSight;
                Vec2 look = me.LookDirection.AsVec2;
                bool haveLook = look.LengthSquared > 0.0001f;
                if (haveLook) look = look.Normalized();
                foreach (Patch p in _patches.Values)
                {
                    if (p.Hinted) continue;
                    Vec2 to = p.At.AsVec2 - here;
                    float d = to.Length;
                    if (d > (sight ? Logic.ForageSight.Far : HintMetres)) continue;
                    float dot = 1f, turn = 0f;
                    if (d > 0.5f && haveLook) { to *= 1f / d; dot = Vec2.DotProduct(look, to); turn = look.x * to.y - look.y * to.x; }
                    if (!Logic.ForageSight.InReach(d, dot, sight) || !Alive.MeetingDirector.May("herbs")) continue;
                    bool fromSight = d > HintMetres;
                    if (fromSight)
                    {
                        bool clear;
                        try { clear = Mission.Scene.CheckPointCanSeePoint(me.GetEyeGlobalPosition(), new Vec3(p.At.x, p.At.y, p.At.z + 0.8f), null); }
                        catch (Exception) { clear = true; }
                        if (!clear) { SightBlocked++; continue; }
                    }
                    Alive.MeetingDirector.Told("herbs");
                    p.Hinted = true;
                    Hints++;
                    if (fromSight) SightHints++;
                    LastHintAt = p.At.AsVec2;
                    LastHint = Logic.ForageSight.Said(Describe(p.Kind), d, turn);
                    Say(LastHint);
                    Log.Info($"foraging: a rider told of {Describe(p.Kind)} at ({p.At.x:F0},{p.At.y:F0}), {d:F0} m{(fromSight ? " (from sight)" : "")}");
                }
            }
            if ((Busy(me) && !saddle) || _patches.Count >= MaxPatches) return;
            int cx = (int)Math.Floor(here.x / Cell), cy = (int)Math.Floor(here.y / Cell);
            for (int dx = -1; dx <= 1; dx++)
            {
                for (int dy = -1; dy <= 1; dy++)
                {
                    string key = $"{cx + dx}_{cy + dy}";
                    if (_patches.ContainsKey(key) || _empty.Contains(key)) continue;
                    if (Gathered.TryGetValue(key, out double day) && CampaignTime.Now.ToDays - day < RegrowDays) continue;
                    Build(me, key, cx + dx, cy + dy, here);
                    if (_patches.Count >= MaxPatches) return;
                }
            }
        }

        private void Build(Agent me, string key, int cx, int cy, Vec2 here)
        {
            // Seeded by the place: the same patch in the same spot every time.
            var rng = new Random(unchecked(cx * 73856093 ^ cy * 19349663 ^ 0x5bd1e995));
            if (rng.NextDouble() > 0.55) { _empty.Add(key); return; }
            Vec2 at = new Vec2((cx + 0.15f + 0.7f * (float)rng.NextDouble()) * Cell, (cy + 0.15f + 0.7f * (float)rng.NextDouble()) * Cell);
            float d = (at - here).Length;
            if (d < BuildMin || d > BuildMax) return;   // not yet (in reach of the eye), or too far: asked again as the player moves
            Scene scene = Mission.Scene;
            float ground = scene.GetTerrainHeight(at, true);
            float water = scene.GetWaterLevelAtPosition(at, true, true);
            if (water > -1000f && water > ground - 0.5f) { _empty.Add(key); return; }
            Vec3 normal = scene.GetNormalAt(at);
            if (normal.z < 0.85f) { _empty.Add(key); return; }
            if (Society.LawLogic.SettlementHere(at) != null) { _empty.Add(key); return; }
            TerrainType terrain;
            var map = new CampaignVec2(LivingWorld.SceneToMap(at), true);
            if (!map.Face.IsValid()) { _empty.Add(key); return; }   // (a real face, whatever the campaign's navigation thinks of it: hills count)
            terrain = Campaign.Current.MapSceneWrapper.GetFaceTerrainType(map.Face);
            CampaignTime.Seasons season = CampaignTime.Now.GetSeasonOfYear;
            string kind;
            double roll = rng.NextDouble();
            switch (terrain)
            {
                case TerrainType.Forest: kind = season == CampaignTime.Seasons.Winter ? null : roll < 0.45 ? "mushrooms" : "berries"; break;
                case TerrainType.Plain:
                case TerrainType.Steppe: kind = season == CampaignTime.Seasons.Winter ? (roll < 0.3 ? "herbs" : null) : roll < 0.25 ? "herbs" : "greens"; break;
                case TerrainType.Mountain: kind = roll < 0.5 ? "herbs" : null; break;
                default: kind = null; break;
            }
            if (kind == null) { if (season != CampaignTime.Seasons.Winter) _empty.Add(key); return; }   // (a winter's bare ground may bear in spring)
            string[] prefabs = kind == "greens" ? new[] { "foods_basket_cabbage", "plant_cabbage" }
                : kind == "berries" ? new[] { "foods_basket_apple", "shrub_b" }
                : kind == "mushrooms" ? new[] { "mushroom_a1", "mushroom_b2" }
                : new[] { "flora_plant_d", "flora_plant_a" };
            string prefab = prefabs.FirstOrDefault(GameEntity.PrefabExists);
            if (prefab == null) { _empty.Add(key); return; }
            MatrixFrame f = MatrixFrame.Identity;
            f.rotation.RotateAboutUp((float)(rng.NextDouble() * Math.PI * 2));
            f.origin = new Vec3(at.x, at.y, ground);
            GameEntity e = GameEntity.Instantiate(scene, prefab, f);
            if (e == null) { _empty.Add(key); return; }
            var patch = new Patch { Key = key, Kind = kind, At = f.origin, Entity = e };
            if (BattleSettings.AliveForagingSaddle) Clump(scene, patch, prefab, rng);
            _patches[key] = patch;
            Built++;
            if (me.MountAgent != null) BuiltForRider++;
        }

        /// <summary>A few more of the plant round the first, so a rider can see the patch from the road.</summary>
        private static void Clump(Scene scene, Patch patch, string prefab, Random rng)
        {
            for (int i = 0; i < 4; i++)
            {
                double a = rng.NextDouble() * Math.PI * 2, r = 0.8 + rng.NextDouble() * 1.6;
                var at = new Vec2(patch.At.x + (float)(Math.Cos(a) * r), patch.At.y + (float)(Math.Sin(a) * r));
                MatrixFrame f = MatrixFrame.Identity;
                f.rotation.RotateAboutUp((float)(rng.NextDouble() * Math.PI * 2));
                f.origin = new Vec3(at.x, at.y, scene.GetTerrainHeight(at, true));
                GameEntity e = GameEntity.Instantiate(scene, prefab, f);
                if (e != null) patch.Rest.Add(e);
            }
        }

        private static string Describe(string kind) =>
            kind == "greens" ? "wild greens" : kind == "berries" ? "berries" : kind == "mushrooms" ? "mushrooms" : "healing herbs";

        // ---------------------------------------------------------------- gathering

        private void Use(Agent me)
        {
            if (_prompted == null || Busy(me) || (_prompted.At.AsVec2 - me.Position.AsVec2).Length > UseMetres + 0.5f) return;
            if (!(InteractionHub.Instance?.Focused == null && Mission.InputManager != null && Mission.InputManager.IsGameKeyPressed(13))) return;
            Gather(me, _prompted);
        }

        /// <summary>Tests: what the use key would meet now (run 20261105_151807: the key gathered nothing and the log said nothing).</summary>
        internal string TestState(Agent me) =>
            $"prompted {(_prompted == null ? "none" : $"{(_prompted.At.AsVec2 - me.Position.AsVec2).Length:F1} m away")} (use within {UseMetres + 0.5f:F1} m), " +
            $"{_patches.Count} patches, busy {Busy(me)}, mounted {me.MountAgent != null}, the hub's focus {InteractionHub.Instance?.Focused?.GetType().Name ?? "none"}";

        /// <summary>The patch gathered (tests call it): food for the stores, or herbs for the wounded.</summary>
        public void Gather(Agent me, object patch)
        {
            var p = patch as Patch;
            if (p == null || !_patches.ContainsKey(p.Key)) return;
            Pose(me);
            Audio.ActionSounds.Gathered(p.At);   // (D108, action_sounds: the hands in the bush, the sack)
            MobileParty party = MobileParty.MainParty;
            string told;
            if (p.Kind == "herbs")
            {
                int healed = Poultice(party, 3);
                Hero.MainHero.AddSkillXp(DefaultSkills.Medicine, 12f);
                told = healed > 0 ? $"You press the herbs into poultices: {healed} of your wounded are on their feet again." : "You gather a handful of healing herbs and keep them for the next wounded.";
                if (healed == 0) party.RecentEventsMorale += 0.5f;
            }
            else
            {
                // Native has no berry, green or mushroom item: grapes and olives, the nearest light fare, stand in.
                ItemObject food = MBObjectManager.Instance.GetObject<ItemObject>(p.Kind == "berries" ? "grape" : "olives") ?? DefaultItems.Grain;
                int n = 2 + new Random(p.Key.GetHashCode()).Next(3);
                if (party.HasPerk(DefaultPerks.Scouting.Foragers)) n += 2;   // (v1.5.6: the primary role, the party's scout, as native's Foragers)
                party.ItemRoster.AddToCounts(food, n);
                told = $"You gather {Describe(p.Kind)}: {n} portions for the stores.";
            }
            Hero.MainHero.AddSkillXp(DefaultSkills.Scouting, 6f);
            Gathered[p.Key] = CampaignTime.Now.ToDays;
            Remove(p);
            _patches.Remove(p.Key);
            _prompted = null;
            Gatherings++;
            LastGathered = told;
            Say(told);
            Log.Info("foraging: " + told);
        }

        private static int Poultice(MobileParty party, int max)
        {
            int healed = 0;
            foreach (TaleWorlds.CampaignSystem.Roster.TroopRosterElement e in party.MemberRoster.GetTroopRoster().Where(x => x.WoundedNumber > 0 && !x.Character.IsHero).ToList())
            {
                int n = Math.Min(e.WoundedNumber, max - healed);
                if (n <= 0) break;
                party.MemberRoster.AddToCounts(e.Character, 0, false, -n);
                healed += n;
            }
            return healed;
        }

        private static void Pose(Agent me)
        {
            try
            {
                var act = ActionIndexCache.act_pickup_down_begin;
                if (MBActionSet.CheckActionAnimationClipExists(me.ActionSet, in act)) me.SetActionChannel(0, in act, false);
            }
            catch (Exception) { }
        }

        private static void Say(string text) => InformationManager.DisplayMessage(new InformationMessage(text));
    }
}
