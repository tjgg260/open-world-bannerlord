using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using CalradiaWorldEngine.Gameplay.Context;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.BattleWreckages;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.WarMarks
{
    /// <summary>
    /// The layout of a battle's graves and, once the grass has taken them, of its mounds (battle_settings war_mounds; WISHLIST_WORLD 2,
    /// "grass-over mounds after a site expires"). One mound a four men of a side, in a line a side, as <see cref="BattleSites"/> has
    /// always laid its graves: a fresh grave is a stone pile with a log standing at its head; <see cref="GrassDays"/> days after the
    /// fight (once out of sight) the pile is native's moss-green one (stone_pile_green_*), sunk a little, with clumps of grass round it
    /// (flora_grass_terrain_a/b) and no log -- it has rotted. The native wreckage lives six to thirty days; the mounds outlast it
    /// (<see cref="BattleMoundsBehavior"/>, <see cref="BattleMoundsView"/>) until <see cref="LifeDays"/> after the battle.
    /// </summary>
    public static class MoundPlan
    {
        public const float GrassDays = 6f, LifeDays = 90f;
        public const int MaxMounds = 40;

        public struct Piece
        {
            public string Prefab;
            public Vec2 At;
            public float Yaw, Lift, Scale;
            public bool Upright;
        }

        public static List<Piece> Plan(Vec2 centre, int attackers, int defenders, Random rng, bool grassed)
        {
            var list = new List<Piece>();
            string[] stones = grassed ? new[] { "stone_pile_green_a", "stone_pile_green_b" } : new[] { "stone_pile_a", "stone_pile_b", "stone_pile_c" };
            Vec2 along = new Vec2(1f, 0f), across = new Vec2(0f, 1f);
            int line = 0;
            foreach (int dead in new[] { attackers, defenders })
            {
                int mounds = Math.Min(MaxMounds, (dead + 3) / 4);
                for (int i = 0; i < mounds; i++)
                {
                    Vec2 at = centre + along * ((i % 25 - 12) * 2.2f) + across * ((line * 2 + i / 25) * 3.2f - 3f);
                    list.Add(new Piece { Prefab = stones[rng.Next(stones.Length)], At = at, Yaw = (float)rng.NextDouble() * 6f, Lift = grassed ? -0.12f : 0f, Scale = 1f });
                    if (!grassed)
                    {
                        // An upright log at the head of the mound (no native grave marker).
                        list.Add(new Piece { Prefab = "log_pine_a", At = at + across * 0.9f, Lift = 0.6f, Scale = 0.25f, Upright = true });
                        continue;
                    }
                    for (int k = 0; k < 2; k++)
                    {
                        float a = (float)rng.NextDouble() * MathF.TwoPI, r = 0.5f + (float)rng.NextDouble() * 0.9f;
                        list.Add(new Piece { Prefab = rng.Next(2) == 0 ? "flora_grass_terrain_a" : "flora_grass_terrain_b", At = at + new Vec2(MathF.Cos(a), MathF.Sin(a)) * r,
                                             Yaw = (float)rng.NextDouble() * 6f, Scale = 1f });
                    }
                }
                line++;
            }
            return list;
        }

        /// <summary>A piece set on the ground, or null (a prefab the game lacks is logged once by BattleSites.Make).</summary>
        public static GameEntity Place(Piece p)
        {
            Scene scene = Mission.Current.Scene;
            MatrixFrame f = MatrixFrame.Identity;
            f.rotation.RotateAboutUp(p.Yaw);
            f.origin = new Vec3(p.At.x, p.At.y, scene.GetTerrainHeight(p.At, true) + p.Lift);
            if (p.Upright) f.rotation.RotateAboutSide(MathF.PI / 2f);
            if (p.Scale > 0f && p.Scale != 1f) f.rotation.ApplyScaleLocal(p.Scale);
            return BattleSites.Make(p.Prefab, f);
        }
    }

    /// <summary>
    /// The ledger of battle sites that outlives their wreckage (war_mounds). Native's BattleWreckage is removed after six to thirty days;
    /// this notes each one on first sight (position, day, the dead of each side: one string, saved) and keeps it for
    /// <see cref="MoundPlan.LifeDays"/> days after the battle, so <see cref="BattleMoundsView"/> can show the grassed mounds once the
    /// wreckage is gone.
    /// </summary>
    public class BattleMoundsBehavior : CampaignBehaviorBase
    {
        public sealed class Entry
        {
            public string Id;
            public float X, Y;
            public double Born;
            public int Attackers, Defenders;
            public double Age => CampaignTime.Now.ToHours - Born;
            public float AgeDays => (float)(Age / 24.0);
        }

        public const int MaxEntries = 80;
        private readonly Dictionary<string, Entry> _ledger = new Dictionary<string, Entry>();
        private string _saved = "";

        public static BattleMoundsBehavior Instance => Campaign.Current?.GetCampaignBehavior<BattleMoundsBehavior>();
        public int Count => _ledger.Count;

        public override void RegisterEvents()
        {
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, Hourly);
        }

        public override void SyncData(IDataStore dataStore)
        {
            // One string ("id|x|y|born|attackers|defenders;..."): a dictionary would need its own save container definition.
            // (the format: MoundSave.cs, offline tests)
            if (dataStore.IsSaving)
                _saved = MoundSave.Write(_ledger.Values.Select(e => new MoundSave.Row { Id = e.Id, X = e.X, Y = e.Y, Born = e.Born, Attackers = e.Attackers, Defenders = e.Defenders }));
            dataStore.SyncData("cwe_battle_mounds", ref _saved);
            if (!dataStore.IsLoading) return;
            _ledger.Clear();
            foreach (MoundSave.Row r in MoundSave.Parse(_saved))
                _ledger[r.Id] = new Entry { Id = r.Id, X = r.X, Y = r.Y, Born = r.Born, Attackers = r.Attackers, Defenders = r.Defenders };
        }

        private void Hourly()
        {
            if (!BattleSettings.WarMounds || !BattleSettings.WarMarks || Campaign.Current == null) return;
            foreach (BattleWreckage w in Campaign.Current.Wreckages)
            {
                if (w == null || !w.Position.IsOnLand || string.IsNullOrEmpty(w.StringId) || _ledger.ContainsKey(w.StringId)) continue;
                int a = w.AttackerDiedInBattle.TotalRegulars, d = w.DefenderDiedInBattle.TotalRegulars;
                if (a + d < 4) continue;   // (under four dead: no mound)
                Vec2 at = w.Position.ToVec2();
                _ledger[w.StringId] = new Entry { Id = w.StringId, X = at.x, Y = at.y, Born = w.BattleStartTime.ToHours, Attackers = a, Defenders = d };
            }
            foreach (Entry e in _ledger.Values.Where(x => x.AgeDays > MoundPlan.LifeDays).ToList()) _ledger.Remove(e.Id);
            while (_ledger.Count > MaxEntries) _ledger.Remove(_ledger.Values.OrderBy(x => x.Born).First().Id);
        }

        /// <summary>Entries whose wreckage is gone from the map (the native site expired): what the mounds are shown for.</summary>
        public List<Entry> Orphans()
        {
            var live = new HashSet<string>();
            foreach (BattleWreckage w in Campaign.Current.Wreckages) if (w != null) live.Add(w.StringId);
            return _ledger.Values.Where(e => !live.Contains(e.Id)).ToList();
        }

        /// <summary>Tests: a ledger entry made by hand.</summary>
        internal Entry Note(string id, Vec2 mapPosition, double bornHours, int attackers, int defenders) =>
            _ledger[id] = new Entry { Id = id, X = mapPosition.x, Y = mapPosition.y, Born = bornHours, Attackers = attackers, Defenders = defenders };
    }

    /// <summary>The grassed mounds of battles whose native sites have expired, near the player (war_mounds): laid out of their sight.</summary>
    public class BattleMoundsView : MissionLogic
    {
        public const float ShowMetres = 450f, HideMetres = 600f;
        public const int PiecesPerFrame = 6;

        private sealed class Shown
        {
            public readonly List<GameEntity> Props = new List<GameEntity>();
            public readonly Queue<Action> Pending = new Queue<Action>();
        }

        private readonly Dictionary<string, Shown> _shown = new Dictionary<string, Shown>();
        private float _timer = 2f;

        public static BattleMoundsView Instance => Mission.Current?.GetMissionBehavior<BattleMoundsView>();
        public int Standing => _shown.Count;
        public int PiecesShown => _shown.Values.Sum(s => s.Props.Count);
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        protected override void OnEndMission()
        {
            foreach (string id in _shown.Keys.ToList()) Take(id);
            base.OnEndMission();
        }

        public override void OnMissionTick(float dt)
        {
            if (!BattleSettings.WarMounds || !BattleSites.Enabled || Campaign.Current == null || OpenWorldCampaignContext.Current == null) { if (_shown.Count > 0) { foreach (string id in _shown.Keys.ToList()) Take(id); } return; }
            foreach (Shown s in _shown.Values)
            {
                for (int i = 0; i < PiecesPerFrame && s.Pending.Count > 0; i++)
                {
                    try { s.Pending.Dequeue()(); }
                    catch (Exception e) { Log.Info($"war marks: a mound piece failed: {e.GetType().Name}: {e.Message}"); }
                }
            }
            if ((_timer -= dt) > 0f) return;
            _timer = 2f;
            Agent me = Mission.MainAgent;
            BattleMoundsBehavior ledger = BattleMoundsBehavior.Instance;
            if (me == null || ledger == null) return;
            Vec2 here = me.Position.AsVec2;
            var orphans = ledger.Orphans();
            var ids = new HashSet<string>(orphans.Select(o => o.Id));
            foreach (string id in _shown.Keys.ToList())
            {
                if (!ids.Contains(id)) Take(id);
            }
            foreach (BattleMoundsBehavior.Entry e in orphans)
            {
                Vec2 centre = LivingWorld.MapToScene(new Vec2(e.X, e.Y));
                float d = (centre - here).Length;
                bool show = e.AgeDays >= MoundPlan.GrassDays && e.AgeDays <= MoundPlan.LifeDays;
                if (_shown.ContainsKey(e.Id))
                {
                    if (!show || d > HideMetres) Take(e.Id);
                    continue;
                }
                if (!show || d > ShowMetres || !BattleSites.OutOfSight(centre, 30f)) continue;
                Build(e, centre);
            }
        }

        private void Build(BattleMoundsBehavior.Entry e, Vec2 centre)
        {
            var s = new Shown();
            _shown[e.Id] = s;
            var rng = new Random(e.Id.GetHashCode());
            List<MoundPlan.Piece> plan = MoundPlan.Plan(centre, e.Attackers, e.Defenders, rng, true);
            foreach (MoundPlan.Piece p in plan)
            {
                MoundPlan.Piece piece = p;
                s.Pending.Enqueue(() =>
                {
                    if (!_shown.ContainsKey(e.Id)) return;
                    GameEntity ge = MoundPlan.Place(piece);
                    if (ge != null) s.Props.Add(ge);
                });
            }
            Log.Info($"war marks: mounds of {e.Id} ({e.AgeDays:F0} days old, the site gone) at ({centre.x:F0},{centre.y:F0}): {plan.Count} pieces");
        }

        private void Take(string id)
        {
            if (!_shown.TryGetValue(id, out Shown s)) return;
            s.Pending.Clear();
            foreach (GameEntity ge in s.Props) { try { ge.Remove(0); } catch (Exception) { } }
            s.Props.Clear();
            _shown.Remove(id);
        }
    }
}
