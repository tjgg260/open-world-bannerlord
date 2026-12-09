using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Settlements;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Settlements.Locations;
using TaleWorlds.CampaignSystem.Settlements.Workshops;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Properties
{
    /// <summary>
    /// Owning a workshop shows at its place (workshop_workers; parity phase 5, campaign E15). Native's WorkshopsCharactersCampaignBehavior puts shop workers on the workshop's usable
    /// points; the bake has none, so <see cref="PropertiesBehavior"/>'s foreman stood wherever the town had room, and nobody worked. In the visited town, by day, each workshop of the
    /// player's has, in its quarter (WorkshopLook's data, native_workshops_&lt;world&gt;.tsv; the props there are its type's with workshop_look):
    /// <list type="bullet">
    /// <item>workers of the town at the work, and a carrier going between its ends;</item>
    /// <item>the foreman (the same LocationCharacter, the workshop's tag on him, so native's owner talk knows which shop he speaks for) brought to his post: out of sight at
    /// once, in sight by walking.</item>
    /// </list>
    /// They come out of sight only (PartyPresence's rule) and go at dusk, on sale, or when the player leaves the town.
    /// </summary>
    public class WorkshopWorkers : HourScene
    {
        public const int Hands = 2;

        public static WorkshopWorkers Instance => Mission.Current?.GetMissionBehavior<WorkshopWorkers>();
        public static bool Enabled => BattleSettings.WorkshopWorkers;

        private sealed class Shop
        {
            public Workshop Workshop;
            public Vec3 At;
            public float Radius;
            public readonly List<Agent> Crew = new List<Agent>();
            public Agent Carrier;
            public int Leg;
            public Agent Foreman;
            public bool Reached;
        }

        private readonly List<Shop> _shops = new List<Shop>();
        private readonly List<Agent> _leaving = new List<Agent>();
        private Settlement _town;
        private float _nextScan;

        protected override float Period => 1f;

        /// <summary>Tests: what the shops show.</summary>
        public int ShopsShown => _shops.Count(x => x.Crew.Count > 0);
        public int CrewOut => _shops.Sum(x => x.Crew.Count(a => a.IsActive()) + (x.Carrier != null && x.Carrier.IsActive() ? 1 : 0));
        public int ForemenAtPost => _shops.Count(x => x.Reached);
        public int LeavingNow => _leaving.Count;
        public string LastReport { get; private set; } = "";

        /// <summary>Tests: the people of the shop in that quarter, within its reach.</summary>
        internal IEnumerable<Agent> CrewOf(Workshop w) =>
            _shops.Where(x => x.Workshop == w).SelectMany(x => x.Crew.Concat(new[] { x.Carrier })).Where(a => a != null && a.IsActive());

        internal Agent ForemanOf(Workshop w) => _shops.FirstOrDefault(x => x.Workshop == w)?.Foreman;
        internal bool QuarterOf(Workshop w, out Vec3 at, out float radius)
        {
            Shop shop = _shops.FirstOrDefault(x => x.Workshop == w);
            at = shop?.At ?? Vec3.Invalid;
            radius = shop?.Radius ?? 0f;
            return shop != null;
        }

        protected override void Update()
        {
            if (_leaving.Count > 0) Fade(_leaving);
            Settlement s = Enabled ? SettlementPresence.Instance?.Inside : null;
            Agent me = Mission.MainAgent;
            bool open = s != null && s.IsTown && s.Town?.Workshops != null && CampaignTime.Now.IsDayTime && me != null && me.IsActive();
            if (!open || s != _town)
            {
                Dismiss(null);
                _town = open ? s : null;
                if (!open) return;
            }
            foreach (Shop gone in _shops.Where(x => x.Workshop.Owner != Hero.MainHero || x.Workshop.WorkshopType == null || x.Workshop.WorkshopType.IsHidden).ToList()) Dismiss(gone);
            foreach (Shop shop in _shops) Tend(shop);
            if (T < _nextScan) return;
            _nextScan = T + 5f;
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            WorkshopLook look = WorkshopLook.Instance;
            if (loader == null || look == null || !loader.StreamComplete(s.StringId)) return;
            Workshop[] all = s.Town.Workshops;
            for (int i = 0; i < all.Length; i++)
            {
                Workshop w = all[i];
                if (w?.Owner != Hero.MainHero || w.WorkshopType == null || w.WorkshopType.IsHidden) continue;
                Shop shop = _shops.FirstOrDefault(x => x.Workshop == w);
                if (shop == null)
                {
                    if (!look.QuarterOf(s, i, loader, out Vec3 at, out float radius))
                    {
                        LastReport = $"{s.Name}: no quarter for {w.Name} in the world data";
                        continue;
                    }
                    shop = new Shop { Workshop = w, At = at, Radius = radius };
                    _shops.Add(shop);
                    Log.Info($"workshops: {w.Name} of {s.Name} ({w.WorkshopType.Name}): quarter at ({at.x:F0},{at.y:F0}), {radius:F0} m");
                }
                Crew(shop, s);
                Foreman(shop, s);
                LastReport = $"{s.Name}: {ShopsShown} shops, {CrewOut} at work, {ForemenAtPost} foremen at their posts";
            }
        }

        private void Tend(Shop shop)
        {
            shop.Crew.RemoveAll(a => !a.IsActive());
            if (shop.Carrier != null && !shop.Carrier.IsActive()) shop.Carrier = null;
            if (shop.Carrier != null && (shop.Carrier.Position - PointOf(shop, shop.Leg)).AsVec2.Length < 2f)
            {
                shop.Leg = 1 - shop.Leg;
                TownLife.GoTo(Mission, shop.Carrier, PointOf(shop, shop.Leg), 1.2f);
            }
            if (shop.Foreman != null && shop.Foreman.IsActive() && !shop.Reached && (shop.Foreman.Position.AsVec2 - shop.At.AsVec2).Length < Math.Max(4f, shop.Radius * 0.4f))
            {
                shop.Reached = true;
                Log.Info($"workshops: the foreman of {shop.Workshop.Name} is at his post");
            }
        }

        private Vec3 PointOf(Shop shop, int leg) => shop.At + new Vec3(leg == 0 ? shop.Radius * 0.45f : -shop.Radius * 0.45f, leg == 0 ? -2f : 2f, 0f);

        private void Crew(Shop shop, Settlement s)
        {
            for (int i = shop.Crew.Count; i < Hands; i++)
            {
                float ang = (i * 2.4f + Stable(shop.Workshop.Tag) % 7) % 6.28f;
                Vec3 p = AlivePeople.Ground(Mission, shop.At + new Vec3((float)Math.Cos(ang), (float)Math.Sin(ang), 0f) * (shop.Radius * 0.35f));
                if (!OnMesh(p) || !AlivePeople.Hidden(p)) continue;
                Agent a = Add(AlivePeople.Spawn(Mission, s, AlivePeople.Kind.Adult, p, (shop.At - p).AsVec2, male: true));
                if (a == null) continue;
                shop.Crew.Add(a);
                TownLife.Pose(a, "act_repair", "act_gossip_2");
            }
            if (shop.Carrier == null)
            {
                Vec3 p = AlivePeople.Ground(Mission, PointOf(shop, 0));
                if (!OnMesh(p) || !AlivePeople.Hidden(p)) return;
                shop.Carrier = Add(AlivePeople.Spawn(Mission, s, AlivePeople.Kind.Carrier, p, (shop.At - p).AsVec2,
                    load: CarryLoads.ForWorkshop(shop.Workshop.WorkshopType?.StringId, (int)(p.x * 7f + p.y))));   // (carry_loads: his trade's goods)
                shop.Leg = 1;
                if (shop.Carrier != null) TownLife.GoTo(Mission, shop.Carrier, PointOf(shop, 1), 1.2f);
            }
        }

        private bool OnMesh(Vec3 at) => new WorldPosition(Mission.Scene, at).GetNavMesh() != UIntPtr.Zero;

        /// <summary>The foreman: PropertiesBehavior's LocationCharacter of the workshop's tag, wherever the town's people placed him.</summary>
        private void Foreman(Shop shop, Settlement s)
        {
            if (shop.Foreman != null && shop.Foreman.IsActive()) return;
            shop.Reached = false;
            CharacterObject worker = s.Culture?.ShopWorker;
            LocationComplex complex = s.LocationComplex;
            if (worker == null || complex == null) return;
            Agent foreman = Mission.Agents.FirstOrDefault(a => a.IsActive() && a.Character == worker && complex.FindCharacter(a)?.SpecialTargetTag == shop.Workshop.Tag);
            if (foreman == null) return;
            shop.Foreman = foreman;
            Vec3 post = AlivePeople.Ground(Mission, shop.At + new Vec3(0f, 1.5f, 0f));
            if (AlivePeople.Hidden(foreman.Position) && AlivePeople.Hidden(post)) foreman.TeleportToPosition(post);
            TownLife.GoTo(Mission, foreman, post, 1.3f);
            Log.Info($"workshops: the foreman of {shop.Workshop.Name} goes to his post, {(foreman.Position - post).Length:F0} m");
        }

        /// <summary>One shop's people go (null: every shop's). The foreman is left free: he is the town's.</summary>
        private void Dismiss(Shop only)
        {
            foreach (Shop shop in _shops.Where(x => only == null || x == only).ToList())
            {
                foreach (Agent a in shop.Crew.Concat(new[] { shop.Carrier }))
                {
                    if (a == null || !a.IsActive()) continue;
                    TownLife.Stop(a);
                    Vec3 away = shop.At + new Vec3(shop.Radius * 3f + 40f, 0f, 0f);
                    TownLife.GoTo(Mission, a, away, 1.3f);
                    _leaving.Add(a);
                    Cast.Remove(a);
                }
                if (shop.Foreman != null && shop.Foreman.IsActive()) shop.Foreman.DisableScriptedMovement();
                _shops.Remove(shop);
            }
        }

        protected override void Ended()
        {
            foreach (Agent a in _leaving) { try { if (a.IsActive()) a.FadeOut(true, true); } catch (Exception) { } }
            _leaving.Clear();
            _shops.Clear();
        }
    }
}
