using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.WorldMap;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.BattleWreckages;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.WarMarks
{
    /// <summary>
    /// Battlefields in the world (WISHLIST_WORLD 2, "BattleSites"; battle_settings war_marks, off by default until
    /// play:warmarks passes). The campaign's own battle sites are the data -- native BattleWreckage (saved, its died
    /// rosters, native caps and lifetimes: small 6-9 days, normal 12-15, epic 24-30) -- and this is their picture in the
    /// world, ported from SandBox.View's BattleWreckageVisual at full size:
    /// <list type="bullet">
    /// <item>within <see cref="ShowMetres"/> of a site: its dead as AgentVisuals posed with act_wreckage_death_01/02 (the
    /// troops of its died rosters, true counts up to <see cref="MaxBodies"/>), dead horses (act_horse_fall_right_continue)
    /// for its fallen riders, weapon heaps, crows on the ground (the native Bird script) and a circling flock
    /// (flow_birds_a); built a few a frame, torn down past <see cref="HideMetres"/>;</item>
    /// <item>two campaign days after the battle, once out of sight, the dead give way to fresh graves -- a line per side,
    /// kitbashed from stone piles and an upright log for a marker (no native grave art: decision D4), until the
    /// wreckage expires;</item>
    /// <item>the player's own battles leave sites too (decision D4, recommended): a postfix on
    /// BattleWreckageCampaignBehavior.OnMapEventEnded runs native's own placement rules (caps, spacing, lifetimes) for
    /// a player field battle with at least <see cref="PlayerCasualties"/> fallen, which native skips;</item>
    /// <item>a site made by a fight the player is still standing in keeps the fight's real corpses until the player has
    /// walked <see cref="FreshMetres"/> away; the posed dead replace them only after (the engine's corpse cap is never
    /// the limit);</item>
    /// <item>war_mounds: six days on the graves grass over (moss-green piles, grass, the logs rotted: <see cref="MoundPlan"/>), and
    /// <see cref="BattleMoundsView"/> keeps the mounds after the native site has expired.</item>
    /// </list>
    /// </summary>
    public class BattleSites : MissionLogic
    {
        public static bool Enabled => BattleSettings.WarMarks;
        public static BattleSites Instance => Mission.Current?.GetMissionBehavior<BattleSites>();

        public const float ShowMetres = 500f, HideMetres = 650f, FreshMetres = 300f, GraveDays = 2f;
        public const int MaxBodies = 200, BodiesPerFrame = 4, PlayerCasualties = 6;

        public sealed class Site
        {
            public BattleWreckage Wreckage;
            public Vec2 Centre;
            public float Radius;
            public bool Built, Graves, Grassed;
            public readonly List<AgentVisuals> Bodies = new List<AgentVisuals>();
            public readonly List<GameEntity> Props = new List<GameEntity>();
            public readonly Queue<Action> Pending = new Queue<Action>();
            public int Crows;
            /// <summary>R-143 aftermath_loot_sacks: the sacks laid (they go with the dead when the graves come).</summary>
            public int Sacks;
        }

        private readonly Dictionary<BattleWreckage, Site> _sites = new Dictionary<BattleWreckage, Site>();
        private static readonly HashSet<BattleWreckage> Fresh = new HashSet<BattleWreckage>();
        private float _timer;

        public IEnumerable<Site> Sites => _sites.Values;
        public int BodiesShown => _sites.Values.Sum(s => s.Bodies.Count);
        public int GraveSites => _sites.Values.Count(s => s.Graves);
        public static int PlayerSitesMade { get; private set; }

        private static readonly HashSet<string> _missing = new HashSet<string>();

        /// <summary>A prefab placed in the world, or null (logged once) if the game has no prefab of that name: the
        /// engine's Instantiate of an unknown prefab is not safe (the integration run went down placing a town's sack,
        /// two of its debris prefabs did not exist).</summary>
        internal static GameEntity Make(string prefab, MatrixFrame f)
        {
            if (_missing.Contains(prefab)) return null;
            if (!GameEntity.PrefabExists(prefab))
            {
                _missing.Add(prefab);
                Log.Info($"war marks: no prefab {prefab} -- skipped");
                return null;
            }
            return GameEntity.Instantiate(Mission.Current.Scene, prefab, f, true);
        }

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void AfterStart()
        {
            WorldPlaces.Load(Mission.SceneName);   // settlement footprints (bodies stay outside) and the villages' centres (VillageScars)
        }

        public override void OnMissionTick(float dt)
        {
            if (!Enabled || Campaign.Current == null || OpenWorldCampaignContext.Current == null) return;
            foreach (Site s in _sites.Values)
            {
                for (int i = 0; i < BodiesPerFrame && s.Pending.Count > 0; i++)
                {
                    try { s.Pending.Dequeue()(); }
                    catch (Exception e) { Log.Info($"war marks: a site piece failed: {e.GetType().Name}: {e.Message}"); }
                }
            }
            if ((_timer -= dt) > 0f) return;
            _timer = 1f;
            Agent me = Mission.MainAgent;
            if (me == null) return;
            Vec2 here = me.Position.AsVec2;
            var live = new HashSet<BattleWreckage>(Campaign.Current.Wreckages.Where(w => w.Position.IsOnLand));
            foreach (Site s in _sites.Values.ToList())
            {
                if (!live.Contains(s.Wreckage) || (s.Centre - here).Length > HideMetres) Teardown(s);
            }
            foreach (BattleWreckage w in live)
            {
                Vec2 c = LivingWorld.MapToScene(w.Position.ToVec2());
                float d = (c - here).Length;
                if (Fresh.Contains(w))
                {
                    if (d > FreshMetres) Fresh.Remove(w);
                    else continue;
                }
                if (_sites.TryGetValue(w, out Site site))
                {
                    float age = (float)(CampaignTime.Now - w.BattleStartTime).ToDays;
                    if (!site.Graves && age >= GraveDays && OutOfSight(site)) ToGraves(site);
                    else if (site.Graves && !site.Grassed && BattleSettings.WarMounds && age >= MoundPlan.GrassDays && OutOfSight(site)) ToMounds(site);
                    continue;
                }
                if (d < ShowMetres) Build(w, c);
            }
        }

        protected override void OnEndMission()
        {
            foreach (Site s in _sites.Values.ToList()) Teardown(s);
            base.OnEndMission();
        }

        private static bool OutOfSight(Site s) => OutOfSight(s.Centre, s.Radius);

        /// <summary>A spot of the given reach out of the player's sight (far, or hidden by the ground and still some way off).</summary>
        internal static bool OutOfSight(Vec2 centre, float radius)
        {
            Party.PartyPresence pp = Party.PartyPresence.Instance;
            Agent me = Mission.Current?.MainAgent;
            if (me == null) return true;
            float d = (centre - me.Position.AsVec2).Length;
            return d > radius + 150f || (pp != null && pp.Hidden(new Vec3(centre.x, centre.y, me.Position.z)) && d > radius + 40f);
        }

        // ---------------------------------------------------------------- building a site

        private void Build(BattleWreckage w, Vec2 centre)
        {
            var site = new Site { Wreckage = w, Centre = centre, Built = true };
            _sites[w] = site;
            List<CharacterObject> dead = Dead(w);
            site.Radius = 10f + MathF.Sqrt(dead.Count) * 3f;
            double age = (CampaignTime.Now - w.BattleStartTime).ToDays;
            bool graves = age >= GraveDays;
            bool grassed = graves && BattleSettings.WarMounds && age >= MoundPlan.GrassDays;
            var rng = new Random(w.StringId?.GetHashCode() ?? (int)(centre.x * 31 + centre.y));
            if (graves)
            {
                QueueGraves(site, w, rng, grassed);
            }
            else
            {
                int riders = 0;
                foreach (CharacterObject c in dead)
                {
                    Vec2 at = Scatter(site, rng);
                    float yaw = (float)rng.NextDouble() * MathF.TwoPI;
                    CharacterObject who = c;
                    bool horse = c.IsMounted && riders < 20;
                    if (horse) riders++;
                    if (BattleSettings.AftermathClearGround)
                    {
                        // R-143 aftermath_clear_ground: each body (and its horse) settles on clear ground when its turn comes, a few a
                        // frame (the ground reads are spread with the pieces, not all at the build).
                        site.Pending.Enqueue(() =>
                        {
                            Vec2? ok = Settle(site, at, 1f, rng);
                            if (ok == null) return;
                            AddBody(site, who, ok.Value, yaw);
                            if (!horse) return;
                            Vec2? h = Settle(site, ok.Value + new Vec2(MathF.Cos(yaw), MathF.Sin(yaw)) * 2.5f, 1.4f, rng, retries: 0);
                            if (h != null) AddHorse(site, h.Value, yaw);
                        });
                        continue;
                    }
                    site.Pending.Enqueue(() => AddBody(site, who, at, yaw));
                    if (horse)
                    {
                        Vec2 h = at + new Vec2(MathF.Cos(yaw), MathF.Sin(yaw)) * 2.5f;
                        site.Pending.Enqueue(() => AddHorse(site, h, yaw));
                    }
                }
                string[] heaps = { "weapon_heap_sword_a", "weapon_heap_axe_a", "weapon_heap_bow_a", "weapon_heap_arrow_a" };
                Vec2 firstHeap = centre;
                for (int i = 0; i < Math.Max(1, dead.Count / 15); i++)
                {
                    Vec2 at = Scatter(site, rng);
                    if (i == 0) firstHeap = at;
                    Prop(site, heaps[rng.Next(heaps.Length)], at, (float)rng.NextDouble() * 6f, settle: 1f);
                }
                // R-143 aftermath_loot_sacks: the winners' looting gathered into sacks by the first heap, a purse among them on a big field.
                if (BattleSettings.AftermathLootSacks && BattleSettings.PbAssets)
                {
                    int sacks = Aftermath.AftermathRules.SacksFor(dead.Count);
                    for (int i = 0; i < sacks; i++)
                        Prop(site, "pb_loot", firstHeap + new Vec2((float)rng.NextDouble() * 3.6f - 1.8f, (float)rng.NextDouble() * 3.6f - 1.8f), (float)rng.NextDouble() * 6f, settle: 0.5f, ours: true);
                    if (Aftermath.AftermathRules.PurseFor(dead.Count)) Prop(site, "cwe_purse", firstHeap + new Vec2(0.6f, -0.4f), (float)rng.NextDouble() * 6f, settle: 0.3f, ours: true);
                    site.Sacks = sacks;
                    SacksLaid += sacks;
                }
                int crows = Math.Min(30, 5 + dead.Count / 8);
                for (int i = 0; i < crows; i++) Prop(site, "crow", Scatter(site, rng), (float)rng.NextDouble() * 6f, settle: 0.3f);
                site.Crows = crows;
                Prop(site, "flow_birds_a", centre, 0f, 18f);
            }
            site.Graves = graves;
            site.Grassed = grassed;
            Log.Info($"war marks: battle site {w.Name} ({w.WreckageTypeCategory}, {(CampaignTime.Now - w.BattleStartTime).ToDays:F1} days old) built at ({centre.x:F0},{centre.y:F0}): " +
                     (graves ? (grassed ? "grassed mounds" : "graves") : $"{dead.Count} dead, {site.Crows} crows") + $", radius {site.Radius:F0} m");
        }

        /// <summary>The dead of a site: its died rosters (true counts, capped), regulars only.</summary>
        private static List<CharacterObject> Dead(BattleWreckage w)
        {
            var list = new List<CharacterObject>();
            foreach (TroopRosterElement e in w.GetTotalDiedInBattle())
            {
                if (e.Character == null || e.Character.IsHero) continue;
                for (int i = 0; i < e.Number && list.Count < MaxBodies; i++) list.Add(e.Character);
            }
            return list;
        }

        private Vec2 Scatter(Site s, Random rng)
        {
            for (int k = 0; k < 6; k++)
            {
                float a = (float)rng.NextDouble() * MathF.TwoPI, r = s.Radius * MathF.Sqrt((float)rng.NextDouble());
                Vec2 p = s.Centre + new Vec2(MathF.Cos(a), MathF.Sin(a)) * r;
                // Not inside a settlement (sites near walls overlap their footprint).
                Place near = WorldPlaces.Nearest(p, q => q.Kind != "hideout");
                if (near == null || (near.Centre - p).Length > near.Radius * 1.1f) return p;
            }
            return s.Centre;
        }

        private MatrixFrame Ground(Vec2 at, float yaw, float lift = 0f)
        {
            MatrixFrame f = MatrixFrame.Identity;
            f.rotation.RotateAboutUp(yaw);
            f.origin = new Vec3(at.x, at.y, Mission.Scene.GetTerrainHeight(at, true) + lift);
            return f;
        }

        /// <summary>A piece queued for the site. <paramref name="settle"/> over 0 is its footprint radius: with
        /// aftermath_clear_ground on (and always for R-143's own pieces, <paramref name="ours"/>), it lies only where
        /// <see cref="Aftermath.AftermathRules.Spot"/> takes the ground, laid at its sit height, or is left out.</summary>
        private void Prop(Site s, string prefab, Vec2 at, float yaw, float lift = 0f, float settle = 0f, bool ours = false)
        {
            s.Pending.Enqueue(() =>
            {
                MatrixFrame f;
                if (settle > 0f && (ours || BattleSettings.AftermathClearGround))
                {
                    Vec2? ok = Settle(s, at, settle, null);
                    if (ok == null) return;
                    f = Aftermath.AftermathGround.Frame(ok.Value, yaw);
                    f.origin.z += lift;
                }
                else f = Ground(at, yaw, lift);
                GameEntity e = Make(prefab, f);
                if (e != null) s.Props.Add(e);
            });
        }

        /// <summary>R-143: <paramref name="at"/> if the ground takes a piece of <paramref name="radius"/> there, else the first of
        /// <paramref name="retries"/> spots within 4 m that does (seeded from the spot, so a site rebuilt lays out the same), else
        /// null (the piece is left out and counted in <see cref="PiecesRefused"/>).</summary>
        private Vec2? Settle(Site s, Vec2 at, float radius, Random rng, int retries = 3)
        {
            Scene scene = Mission.Scene;
            if (Aftermath.AftermathGround.Check(scene, at, radius) == Aftermath.AftermathRules.Refusal.None) return at;
            var r = rng ?? new Random((int)(at.x * 131f) ^ (int)(at.y * 977f));
            Vec2? p = retries > 0 ? Aftermath.AftermathGround.Find(scene, at, 4f, radius, r, retries + 1) : null;
            if (p == null) PiecesRefused++;
            return p;
        }

        /// <summary>R-143 counters for the test words and the census: pieces left out by the ground, sacks laid.</summary>
        public static int PiecesRefused { get; private set; }
        public static int SacksLaid { get; private set; }

        // Read at first use, not in the static initialiser: Apply runs at OnSubModuleLoad, and reading a native
        // ActionIndexCache.act_* field there runs native's initialiser before the engine has its actions, which leaves
        // act_inventory_idle and every other native action at -1 for the session (HOTFIX row 51). With
        // defer_anim_patches=0, Apply still reads them at load as 0.1.2 did (the pair's off arm).
        private static ActionIndexCache[] _deathPoses;
        private static ActionIndexCache[] DeathPoses => _deathPoses ?? (_deathPoses = ReadDeathPoses());
        private static ActionIndexCache[] ReadDeathPoses() => new[] { ActionIndexCache.act_wreckage_death_01, ActionIndexCache.act_wreckage_death_02 };

        private void AddBody(Site s, CharacterObject c, Vec2 at, float yaw)
        {
            if (!_sites.ContainsKey(s.Wreckage)) return;
            MatrixFrame frame = Ground(at, yaw);
            var data = new AgentVisualsData().UseMorphAnims(true).Equipment(c.Equipment.Clone()).BodyProperties(c.GetBodyProperties(c.Equipment))
                .SkeletonType(c.IsFemale ? SkeletonType.Female : SkeletonType.Male).Scale(1f).Frame(frame)
                .ActionSet(MBGlobals.GetActionSet("as_human_warrior")).Scene(Mission.Scene).Monster(TaleWorlds.Core.FaceGen.GetBaseMonsterFromRace(c.Race))
                .PrepareImmediately(false).UseScaledWeapons(true).ClothColor1(4291609515u).ClothColor2(4291609515u).CharacterObjectStringId(c.StringId).Race(c.Race);
            AgentVisuals v = AgentVisuals.Create(data, "battle site " + c.Name, false, false, false);
            if (v == null) return;
            WeakGameEntity e = v.GetWeakEntity();
            e.Skeleton.SetAgentActionChannel(0, DeathPoses[MBRandom.RandomInt(DeathPoses.Length)], MBRandom.NondeterministicRandomFloat * 0.7f);
            v.Tick(null, 0.0001f, false, 0.25f);
            e.Skeleton.ForceUpdateBoneFrames();
            s.Bodies.Add(v);
        }

        private void AddHorse(Site s, Vec2 at, float yaw)
        {
            if (!_sites.ContainsKey(s.Wreckage)) return;
            ItemObject horse = MBObjectManager.Instance.GetObject<ItemObject>("sumpter_horse");
            ItemObject harness = MBObjectManager.Instance.GetObject<ItemObject>("light_harness");
            if (horse?.HorseComponent == null) return;
            var eq = new Equipment();
            eq[EquipmentIndex.Horse] = new EquipmentElement(horse);
            if (harness != null) eq[EquipmentIndex.HorseHarness] = new EquipmentElement(harness);
            AgentVisuals v = AgentVisuals.Create(new AgentVisualsData().Equipment(eq).Scale(horse.ScaleFactor).Frame(Ground(at, yaw)).ActionSet(MBGlobals.GetActionSet("as_horse"))
                .Scene(Mission.Scene).Monster(horse.HorseComponent.Monster).PrepareImmediately(false).UseScaledWeapons(true)
                .MountCreationKey(MountCreationKey.GetRandomMountKeyString(horse, MBRandom.NondeterministicRandomInt)), "battle site horse", false, false, false);
            if (v == null) return;
            WeakGameEntity e = v.GetWeakEntity();
            e.Skeleton.SetAgentActionChannel(0, in ActionIndexCache.act_horse_fall_right_continue);
            e.Skeleton.ForceUpdateBoneFrames();
            s.Bodies.Add(v);
        }

        // ---------------------------------------------------------------- graves

        /// <summary>The dead give way to fresh graves (out of sight, two days on; tests call it).</summary>
        public void ToGraves(Site s)
        {
            ClearPieces(s);
            QueueGraves(s, s.Wreckage, new Random(s.Wreckage.StringId?.GetHashCode() ?? 7), false);
            s.Graves = true;
            Log.Info($"war marks: the dead of {s.Wreckage.Name} buried -- {s.Pending.Count} grave pieces");
        }

        /// <summary>The graves grass over (out of sight, six days on; tests call it).</summary>
        public void ToMounds(Site s)
        {
            ClearPieces(s);
            QueueGraves(s, s.Wreckage, new Random(s.Wreckage.StringId?.GetHashCode() ?? 7), true);
            s.Graves = s.Grassed = true;
            Log.Info($"war marks: the graves of {s.Wreckage.Name} grassed over -- {s.Pending.Count} pieces");
        }

        public void ForceGraves()
        {
            foreach (Site s in _sites.Values.Where(x => !x.Graves).ToList()) ToGraves(s);
        }

        private void QueueGraves(Site s, BattleWreckage w, Random rng, bool grassed)
        {
            foreach (MoundPlan.Piece p in MoundPlan.Plan(s.Centre, w.AttackerDiedInBattle.TotalRegulars, w.DefenderDiedInBattle.TotalRegulars, rng, grassed))
            {
                MoundPlan.Piece piece = p;
                s.Pending.Enqueue(() =>
                {
                    GameEntity e = MoundPlan.Place(piece);
                    if (e != null) s.Props.Add(e);
                });
            }
        }

        // ---------------------------------------------------------------- teardown

        private void ClearPieces(Site s)
        {
            s.Pending.Clear();
            foreach (AgentVisuals v in s.Bodies) { try { v.Reset(); } catch (Exception) { } }
            s.Bodies.Clear();
            foreach (GameEntity e in s.Props) { try { e.Remove(0); } catch (Exception) { } }
            s.Props.Clear();
            s.Crows = 0;
        }

        private void Teardown(Site s)
        {
            ClearPieces(s);
            _sites.Remove(s.Wreckage);
        }

        // ---------------------------------------------------------------- the player's battles leave sites

        private static MethodInfo _canByPosition, _destroyTime, _remove;

        public static void Apply(Harmony h)
        {
            if (!BattleSettings.DeferAnimPatches) _deathPoses = ReadDeathPoses();   // 0.1.2's load-time read (the off arm)
            var target = AccessTools.Method(typeof(BattleWreckageCampaignBehavior), "OnMapEventEnded");
            _canByPosition = AccessTools.Method(typeof(BattleWreckageCampaignBehavior), "CanBattleWreckageCreateBasedOnPosition");
            _destroyTime = AccessTools.Method(typeof(BattleWreckageCampaignBehavior), "GetWreckageDestroyTimeOnCreation");
            _remove = AccessTools.Method(typeof(BattleWreckageCampaignBehavior), "RemoveWreckageFromMap");
            try
            {
                if (target == null || _canByPosition == null || _destroyTime == null || _remove == null) throw new MissingMethodException("BattleWreckageCampaignBehavior internals");
                h.Patch(target, postfix: new HarmonyMethod(typeof(BattleSites), nameof(OnMapEventEndedPostfix)));
                GameplayHost.Patched.Add("BattleWreckageCampaignBehavior.OnMapEventEnded (postfix)");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add($"BattleWreckageCampaignBehavior.OnMapEventEnded: {e.Message}");
            }
        }

        /// <summary>Tests: sites within this many map units of a point taken off the map, the native way.</summary>
        internal static int ClearAround(Vec2 at, float units)
        {
            var behavior = Campaign.Current?.GetCampaignBehavior<BattleWreckageCampaignBehavior>();
            if (behavior == null || _remove == null) return 0;
            var near = Campaign.Current.Wreckages.Where(x => (x.Position.ToVec2() - at).Length < units).ToList();
            foreach (BattleWreckage w in near) _remove.Invoke(behavior, new object[] { w });
            return near.Count;
        }

        private static void OnMapEventEndedPostfix(BattleWreckageCampaignBehavior __instance, MapEvent mapEvent)
        {
            try
            {
                if (!Enabled || mapEvent == null || !mapEvent.IsPlayerMapEvent || !mapEvent.IsFieldBattle || !mapEvent.HasWinner || mapEvent.IsNavalMapEvent) return;
                int fallen = mapEvent.AttackerSide.Parties.Sum(x => x.WoundedInBattle.TotalRegulars + x.DiedInBattle.TotalRegulars) +
                             mapEvent.DefenderSide.Parties.Sum(x => x.WoundedInBattle.TotalRegulars + x.DiedInBattle.TotalRegulars);
                if (fallen < PlayerCasualties) { Log.Info($"war marks: the player's battle leaves no site -- {fallen} fallen, under {PlayerCasualties}"); return; }
                var model = Campaign.Current.Models.BattleWreckageModel;
                int cap = model.GetMaxWreckageCountForMapEventType(mapEvent);
                if (Campaign.Current.Wreckages.Count(x => x.Position.IsOnLand) >= cap) { Log.Info($"war marks: the player's battle leaves no site -- the map has its {cap} already"); return; }
                BattleWreckage.WreckageType type = model.GetWreckageTypeForMapEvent(mapEvent);
                if (type == BattleWreckage.WreckageType.Invalid) type = BattleWreckage.WreckageType.Small;
                object[] args = { mapEvent, type, null };
                if (!(bool)_canByPosition.Invoke(__instance, args))
                {
                    // (Native: none within 20 map units of another site, 10 of a settlement, nor on a river.)
                    float nearSite = Campaign.Current.Wreckages.Select(x => mapEvent.Position.Distance(x.Position)).DefaultIfEmpty(-1f).Min();
                    float nearPlace = Settlement.All.Select(x => mapEvent.Position.Distance(x.Position)).DefaultIfEmpty(-1f).Min();
                    Log.Info($"war marks: the player's battle leaves no site -- native spacing: nearest site {nearSite:F1}, nearest settlement {nearPlace:F1} map units");
                    return;
                }
                if (args[2] is IEnumerable<BattleWreckage> old) foreach (BattleWreckage w in old.ToList()) _remove.Invoke(__instance, new object[] { w });
                var destroy = (CampaignTime)_destroyTime.Invoke(__instance, new object[] { type });
                int before = Campaign.Current.Wreckages.Count;
                BattleWreckage.CreateWreckage(mapEvent, type, destroy);
                PlayerSitesMade++;
                BattleWreckage made = Campaign.Current.Wreckages.Count > before ? Campaign.Current.Wreckages[Campaign.Current.Wreckages.Count - 1] : null;
                Agent me = Mission.Current?.MainAgent;
                if (made != null && me != null && (LivingWorld.MapToScene(made.Position.ToVec2()) - me.Position.AsVec2).Length < FreshMetres) Fresh.Add(made);
                Log.Info($"war marks: the player's battle leaves a site ({type}, {fallen} fallen, lasts until {destroy}){(made != null && Fresh.Contains(made) ? " -- its corpses stay until you walk away" : "")}");
            }
            catch (Exception e)
            {
                Log.Info($"war marks: the player's battle site failed: {e.GetType().Name}: {(e.InnerException ?? e).Message}");
            }
        }
    }
}
