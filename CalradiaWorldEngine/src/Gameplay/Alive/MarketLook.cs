using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Settlements;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// A market that shows its stocks (ALIVE_WORLD 8.3; battle_settings market_look and economy_shortage). In a town the player
    /// has entered, the goods on the market's stalls -- the loader's native props named for what they are (merchandise_fish,
    /// foods_bread, shop_prop_merchantarmory...), within 14 m of a stall's place -- are shown or hidden by the town's own market
    /// data: for the item category a prop stands for, the share shown is <c>Supply / Demand</c> (TownMarketData, native's own
    /// numbers) clamped to 0.15..1, the same props always the last to go (a seeded order). A shortage thins its stalls to bare
    /// boards; plenty leaves them heaped. A prop changes only while it is out of the player's view (nothing pops), re-checked
    /// every 2 s and at the first visit of each campaign day. With economy_shortage a stallkeeper calls out to a passer-by
    /// (a subtitle, once in two minutes): a scarce good dear and not for long, a plentiful one cheap. Props whose streamed copy
    /// carries no name this class can read are left alone (it then does nothing, as it does with the switch off).
    /// </summary>
    public class MarketLook : MissionLogic
    {
        public const float StallReach = 14f, BarkMetres = 5f, BarkGap = 120f;

        private sealed class Prop
        {
            public GameEntity Entity;
            public ItemCategory Category;
            public float Rank;
            public bool Shown = true;
            public Vec3 At;
        }

        private string _town;
        private int _day = -1;
        private readonly List<Prop> _props = new List<Prop>();
        private readonly List<Vec3> _stalls = new List<Vec3>();
        private float _timer, _t, _lastBark = -999f;

        public static MarketLook Instance => Mission.Current?.GetMissionBehavior<MarketLook>();
        public int Hidden { get; private set; }
        public int Considered => _props.Count;
        public string LastBark { get; private set; } = "";

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if ((_timer -= dt) > 0f) return;
            _timer = 2f;
            try
            {
                if (!BattleSettings.MarketLook && !BattleSettings.EconomyShortage) { if (_props.Count > 0) Reset(); return; }
                Settlement here = Settlement.CurrentSettlement;
                Agent me = Mission.MainAgent;
                if (here == null || !here.IsTown || here.Town?.MarketData == null || me == null || !me.IsActive() || Interiors.Interiors.IsInside)
                {
                    if (here == null && _town != null) Reset();   // left the town: the next visit builds afresh
                    return;
                }
                int day = (int)CampaignTime.Now.ToDays;
                if (_town != here.StringId || _props.Count == 0 && _day < 0)
                {
                    if (!Build(here)) return;
                    _day = day;
                }
                else if (day != _day) _day = day;
                if (BattleSettings.MarketLook) Apply(here);
                if (BattleSettings.EconomyShortage) Bark(here, me);   // one voice: the towns lane folded its vendors' yell into this bark (stall_barks removed)
            }
            catch (Exception e)
            {
                Log.Info($"market: {e.GetType().Name}: {e.Message}");
                _timer = 20f;
            }
        }

        protected override void OnEndMission() => Reset();

        private void Reset()
        {
            foreach (Prop p in _props) { try { if (!p.Shown && p.Entity?.Scene != null) p.Entity.SetVisibilityExcludeParents(true); } catch (Exception) { } }
            _props.Clear();
            _stalls.Clear();
            _town = null;
            _day = -1;
            Hidden = 0;
        }

        // ---------------------------------------------------------------- what is on the stalls

        private bool Build(Settlement town)
        {
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            if (loader == null || !loader.StreamComplete(town.StringId)) return false;
            Reset();
            _town = town.StringId;
            var table = AliveSpots.Table(Mission);
            if (table != null && table.TryGetValue(town.StringId, out List<Spot> spots))
                foreach (Spot s in spots) if (s.Set == "sp_npc_examine_stall") _stalls.Add(s.At);
            foreach (GameEntity e in loader.StreamedEntities(town.StringId))
            {
                string name = e.GetPrefabName();
                if (string.IsNullOrEmpty(name)) name = e.Name ?? "";
                ItemCategory cat = CategoryOf(name);
                if (cat == null) continue;
                Vec3 at = e.GlobalPosition;
                if (_stalls.Count > 0 && !_stalls.Any(st => (st.AsVec2 - at.AsVec2).LengthSquared < StallReach * StallReach)) continue;   // a prop of the market, not a sack in a yard
                unchecked
                {
                    int h = (int)(at.x * 73.1f) * 73856093 ^ (int)(at.y * 91.7f) * 19349663;
                    _props.Add(new Prop { Entity = e, Category = cat, At = at, Rank = (h & 0xffff) / 65535f });
                }
            }
            Log.Info($"market: {town.Name} -- {_props.Count} goods on {_stalls.Count} stalls ({string.Join(", ", _props.GroupBy(p => p.Category.GetName().ToString()).Select(g => $"{g.Key} {g.Count()}"))})");
            return true;
        }

        /// <summary>The item category a stall prop stands for, by its prefab's name; null: not market goods.</summary>
        public static ItemCategory CategoryOf(string n)
        {
            if (string.IsNullOrEmpty(n)) return null;
            if (n.StartsWith("merchandise_fish") || n.StartsWith("fish_basket")) return DefaultItemCategories.Fish;
            if (n.StartsWith("merchandise_meat") || n.StartsWith("foods_chicken") || n.StartsWith("market_hangedMeats") || n.StartsWith("market_ribs")) return DefaultItemCategories.Meat;
            if (n.StartsWith("merchandise_cheese")) return DefaultItemCategories.Cheese;
            if (n.StartsWith("kitchen_basket_grape")) return DefaultItemCategories.Grape;
            if (n.StartsWith("foods_") || n.StartsWith("market_") || n.StartsWith("kitchen_basket")) return DefaultItemCategories.Grain;
            if (n.StartsWith("merchandise_cloth") || n.StartsWith("merchandise_raw_silk")) return DefaultItemCategories.Cloth;
            if (n.StartsWith("merchandise_flax")) return DefaultItemCategories.Flax;
            if (n.StartsWith("merchandise_salt")) return DefaultItemCategories.Salt;
            if (n.StartsWith("merchandise_wood")) return DefaultItemCategories.Wood;
            if (n.StartsWith("merchandise_ironware")) return DefaultItemCategories.Tools;
            if (n.StartsWith("shop_prop_merchantarmory")) return DefaultItemCategories.MeleeWeapons2;
            if (n.StartsWith("shop_prop_merchantleather")) return DefaultItemCategories.Leather;
            if (n.StartsWith("shop_prop_merchantcarpenter")) return DefaultItemCategories.Planks;
            return null;
        }

        /// <summary>Supply over demand of a category in a town (1 when the market has no demand to speak of). With Living Economy loaded
        /// (compat_living_economy) a good it counts among the town's shortfalls takes its own number, stock over target.</summary>
        public static float Ratio(Settlement town, ItemCategory c)
        {
            try
            {
                if (Compat.LivingEconomyBridge.TryRatio(town, c, out float le)) return le;
                ItemData d = town.Town.MarketData.GetCategoryData(c);
                return d.Demand < 0.5f ? 1f : d.Supply / d.Demand;
            }
            catch (Exception) { return 1f; }
        }

        /// <summary>The share of the stalls' goods still out at an hour (market_close): all till half past five in the evening, packed away
        /// by seven, none through the night, set out again from half past five to seven in the morning.</summary>
        public static float OpenShare(float hour)
        {
            if (!BattleSettings.MarketClose) return 1f;
            if (hour >= 17.5f && hour < 19f) return 1f - (hour - 17.5f) / 1.5f;
            if (hour >= 19f || hour < 5.5f) return 0f;
            if (hour < 7f) return (hour - 5.5f) / 1.5f;
            return 1f;
        }

        private void Apply(Settlement town)
        {
            float open = OpenShare(WorkCalendar.Hour);
            int packedInView = 0;
            foreach (var group in _props.GroupBy(p => p.Category))
            {
                float share = Math.Max(0.15f, Math.Min(1f, Ratio(town, group.Key))) * open;
                var ordered = group.OrderBy(p => p.Rank).ToList();
                int keep = (int)Math.Ceiling(ordered.Count * share);
                for (int i = 0; i < ordered.Count; i++)
                {
                    Prop p = ordered[i];
                    bool want = i < keep;
                    if (p.Shown == want) continue;
                    if (p.Entity == null || p.Entity.Scene == null) continue;
                    // (Packing up at close: one in view at a time, so the stall empties as a keeper would empty it.)
                    if (!want && open < 1f && !AlivePeople.Hidden(p.At) && packedInView++ == 0) { p.Entity.SetVisibilityExcludeParents(false); p.Shown = false; Hidden++; continue; }
                    if (!AlivePeople.Hidden(p.At)) continue;   // nothing pops in view: tried again in two seconds
                    p.Entity.SetVisibilityExcludeParents(want);
                    p.Shown = want;
                    Hidden += want ? -1 : 1;
                }
            }
        }

        // ---------------------------------------------------------------- the stallkeepers' calls

        private void Bark(Settlement town, Agent me)
        {
            if (_t - _lastBark < BarkGap || Campaign.Current.ConversationManager.IsConversationInProgress || Campaign.Current.CurrentMenuContext != null && !SettlementPresence.IsHiddenVisitMenu(Campaign.Current.CurrentMenuContext)) return;
            Vec3 stall = _stalls.OrderBy(s => (s.AsVec2 - me.Position.AsVec2).LengthSquared).FirstOrDefault();
            if (!stall.IsValid || (stall.AsVec2 - me.Position.AsVec2).Length > BarkMetres) return;
            // The stall's own goods, by what its market is short of or full of.
            Prop near = _props.Where(p => (p.At.AsVec2 - stall.AsVec2).Length < 4f).OrderBy(p => Ratio(town, p.Category)).FirstOrDefault();
            if (near == null) return;
            float r = Ratio(town, near.Category);
            string item = near.Category.GetName().ToString().ToLowerInvariant();
            string bark = r < 0.5f ? Pick(near, $"Last of the {item} in {town.Name}! Dear, and dearer tomorrow!", $"{Capital(item)}! There is no more to be had, friend. Not for love!", $"Prices are what they are. {Capital(item)} is scarce, and I did not make the war.")
                : r > 1.6f ? Pick(near, $"{Capital(item)}, fresh and cheap! The cellars are full!", $"Come and take {item} off my hands, friend: I'll not see the price better this season!")
                : null;
            if (bark == null) return;
            _lastBark = _t;
            LastBark = bark;
            InformationManager.DisplayMessage(new InformationMessage($"A stallkeeper calls: \"{bark}\""));
            // (And a voice yell from the nearest shop keeper, as the street vendors' calls had.)
            try
            {
                Agent keeper = People.SettlementPeople.Instance?.People
                    .Where(x => x.Agent != null && x.Agent.IsActive() && x.SpotTag != null && x.SpotTag.StartsWith("sp_") && (x.Agent.Position.AsVec2 - stall.AsVec2).Length < 8f)
                    .OrderBy(x => (x.Agent.Position.AsVec2 - stall.AsVec2).LengthSquared).Select(x => x.Agent).FirstOrDefault();
                keeper?.MakeVoice(SkinVoiceManager.VoiceType.Yell, SkinVoiceManager.CombatVoiceNetworkPredictionType.NoPrediction);
            }
            catch (Exception) { }
        }

        private static string Pick(Prop p, params string[] options) => options[(int)((p.Rank * 997f)) % options.Length];

        private static string Capital(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);
    }
}

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// The square is decked on a feast day or when the town holds a tournament (WISHLIST_WORLD 5e; battle_settings town_decor):
    /// native's banners and gonfalons are set up round the market -- up to eight, spaced ten metres apart on the places the
    /// cast stands, nearest the town's centre -- and taken down when the occasion ends or the visit does. Only the visited
    /// town; seeded by the day.
    /// </summary>
    public class TownDecor : MissionLogic
    {
        public static bool Enabled => BattleSettings.TownDecor;
        private static readonly string[] Banners = { "gonfalon_banner", "swallowtail_banner", "bd_banner_b" };

        private string _town = "";
        private int _day = -1;
        private float _timer;
        private readonly List<GameEntity> _placed = new List<GameEntity>();

        public int PlacedNow => _placed.Count;
        public string Occasion { get; private set; } = "";

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            if ((_timer -= dt) > 0f) return;
            _timer = 5f;
            try { Update(); }
            catch (Exception e) { Log.Info($"alive: town decor {e.GetType().Name}: {e.Message}"); _timer = 20f; }
        }

        protected override void OnEndMission()
        {
            Clear();
            base.OnEndMission();
        }

        private void Clear()
        {
            foreach (GameEntity e in _placed) { try { e.Remove(0); } catch (Exception) { } }
            _placed.Clear();
        }

        private void Update()
        {
            Settlement s = Settlements.SettlementPresence.Instance?.Inside;
            string what = null;
            if (Enabled && s != null && s.IsTown)
            {
                string feast = Gameplay.Festivals.Festivals.HolyDay(s);
                what = feast ?? (Gameplay.Festivals.Festivals.HasTournament(s) ? "the tournament" : null);
            }
            string id = what != null ? s.StringId : "";
            int day = (int)CampaignTime.Now.ToDays;
            if (id.Length == 0) { if (_town.Length > 0) { Clear(); _town = ""; Occasion = ""; } return; }
            if (id == _town && day == _day) return;
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            var table = AliveSpots.Table(Mission);
            if (loader == null || table == null || !loader.StreamComplete(id) || !table.TryGetValue(id, out List<Spot> spots)) return;
            Clear();
            _town = id;
            _day = day;
            Occasion = what;
            var (centre, _) = AliveSpots.Of(id, spots);
            var chosen = new List<Vec3>();
            foreach (Spot sp in spots.Where(x => (x.Name.StartsWith("sp_npc") || x.Name == "sp_common") && (x.At.AsVec2 - centre).Length < 70f).OrderBy(x => (x.At.AsVec2 - centre).LengthSquared))
            {
                if (chosen.Count >= 8) break;
                if (chosen.Any(c => (c.AsVec2 - sp.At.AsVec2).Length < 10f)) continue;
                chosen.Add(sp.At);
            }
            int n = 0;
            foreach (Vec3 at in chosen)
            {
                string prefab = Banners[(n + day) % Banners.Length];
                if (!GameEntity.PrefabExists(prefab)) { n++; continue; }
                MatrixFrame f = MatrixFrame.Identity;
                f.rotation.RotateAboutUp(((n * 97 + day * 31) % 360) * MathF.PI / 180f);
                f.origin = at;
                GameEntity e = GameEntity.Instantiate(Mission.Scene, prefab, f, true);
                if (e != null) _placed.Add(e);
                n++;
            }
            Log.Info($"alive: {s.Name} is decked for {what}: {_placed.Count} banners");
        }
    }
}
