using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Interiors;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// Extra life in the rooms the player stands in (battle_settings town_events_feast, tavern_night): people beside the native
    /// cast, spawned on the room's own spawn spots while it is shown and gone with it.
    /// <list type="bullet">
    /// <item>The wedding feast (town_events_feast): after a wedding held in a seat town (TownEvents), its lord's hall holds the
    /// feast till evening -- the couple at the high seat (the throne's or king's spot) and up to twelve guests cheering,
    /// listening and applauding round the hall.</item>
    /// <item>Other gatherings (HallGatherings; COMPAT_FEASTMOD.md F3): FeastMod's feasts, weddings, funerals and birthdays, and a
    /// Bellum rising's rally fill the hall the same way, in their own tone (HallRules: a funeral quiet, a rally in talk).</item>
    /// <item>The tavern's night (tavern_night): from 19 h to 2 h the tavern's crowd grows by up to twelve, more in a
    /// prosperous town, gossiping, cheering and listening.</item>
    /// </list>
    /// Where the native cast stands already (an agent within 0.8 m) a spot is not used; guards' and staff spots (guards,
    /// the keeper, wenches, musicians, prisoners) never. Spawned a few a second, never in the player's sight popping into
    /// existence: the room itself appears only as he comes through its door.
    /// </summary>
    public class RoomLife : MissionLogic
    {
        public static RoomLife Instance => Mission.Current?.GetMissionBehavior<RoomLife>();
        public static bool Enabled => BattleSettings.TownEventsFeast || BattleSettings.TavernNight || HallGatherings.Count > 0;

        private static readonly string[] StaffTags = { "sp_guard", "sp_prison", "sp_tavern", "spawnpoint_tavern", "musician", "sp_player", "sp_notable_", "sp_king", "sp_throne", "sp_prisoner" };

        private string _key = "";
        private string _what = "";
        private readonly List<Agent> _extras = new List<Agent>();
        private float _timer;

        public string Now => _what;
        public int ExtrasNow => _extras.Count(a => a.IsActive());
        public int FeastsHeld { get; private set; }
        public int TavernNights { get; private set; }

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            if ((_timer -= dt) > 0f) return;
            _timer = 0.7f;
            try { Update(); }
            catch (Exception e) { Log.Info($"alive: room life {e.GetType().Name}: {e.Message}"); _timer = 10f; }
        }

        protected override void OnEndMission()
        {
            Interiors.Interiors.Hiding -= OnPocketHiding;
            Clear();
            base.OnEndMission();
        }

        public override void AfterStart() => Interiors.Interiors.Hiding += OnPocketHiding;

        public override void OnRemoveBehavior()
        {
            Interiors.Interiors.Hiding -= OnPocketHiding;
            base.OnRemoveBehavior();
        }

        /// <summary>pocket_point_guard: none of the extras may still stand in a pocket when it is hidden (its floor loses
        /// collision; the tick's own clear can be 10 s late after an exception).</summary>
        private void OnPocketHiding(string settlementId, string location)
        {
            if (!BattleSettings.PocketPointGuard || _extras.Count == 0) return;
            if (_key != settlementId + "/" + location && _key != "") return;
            Clear();
            _key = "";
        }

        private void Clear()
        {
            foreach (Agent a in _extras) { try { if (a.IsActive()) a.FadeOut(true, true); } catch (Exception) { } }
            _extras.Clear();
            _what = "";
        }

        private void Update()
        {
            InteriorInfo cur = Enabled ? Interiors.Interiors.Current : null;
            string key = cur == null ? "" : cur.SettlementId + "/" + cur.LocationId;
            if (key != _key) { Clear(); _key = key; }
            if (cur == null) return;
            Settlement s = Settlement.Find(cur.SettlementId);
            if (s == null || s.IsUnderSiege) { Clear(); return; }
            int want = 0;
            string what = "";
            HallGathering g = null;
            if (cur.LocationId == "lordshall" && (g = GatheringOf(s)) != null) { want = HallRules.Want(g.Kind, g.Guests); what = g.Kind; }
            else if (cur.LocationId == "tavern" && BattleSettings.TavernNight && TavernWant(s, out int n)) { want = n; what = "night"; }
            if (what != _what && _extras.Count > 0) Clear();
            if (want == 0) { _what = ""; return; }
            if (_what != what)
            {
                _what = what;
                if (g != null) { FeastsHeld++; Log.Info($"alive: {g.Title} in {s.Name}'s hall ({g.Guests} guests, {want} more)"); }
                else { TavernNights++; Log.Info($"alive: the night crowd in {s.Name}'s tavern ({want} more)"); }
            }
            _extras.RemoveAll(a => !a.IsActive());
            for (int i = 0; i < 3 && _extras.Count < want; i++) if (!Spawn(cur, s, what, _extras.Count)) break;
        }

        /// <summary>The hall's gathering: our own wedding feast first, then the providers' (FeastMod's gatherings, Bellum's rally;
        /// HallGatherings).</summary>
        private static HallGathering GatheringOf(Settlement s)
        {
            TownEvent feast = BattleSettings.TownEventsFeast ? FeastOf(s) : null;
            if (feast != null) return new HallGathering { Kind = HallRules.Wedding, Title = $"the wedding feast of {feast.A?.Name} and {feast.B?.Name}" };
            return HallGatherings.For(s);
        }

        /// <summary>The wedding held in this seat whose feast is still on (within eight campaign hours of the ceremony).</summary>
        private static TownEvent FeastOf(Settlement s)
        {
            double now = CampaignTime.Now.ToHours;
            return TownEventsBehavior.Pending.FirstOrDefault(e => e.Wedding && e.Held && e.Seat == s && e.HeldAtHours > 0 && now - e.HeldAtHours < 8.0);
        }

        /// <summary>The tavern is fuller by night (19-2 h): 6 more, up to 12 in a rich town.</summary>
        private static bool TavernWant(Settlement s, out int want)
        {
            want = 0;
            float h = WorkCalendar.Hour;
            if (!(h >= 19f || h < 2f)) return false;
            float prosperity = s.Town != null ? s.Town.Prosperity : 3000f;
            want = 6 + (int)Math.Min(6f, prosperity / 1500f);
            return true;
        }

        private bool Spawn(InteriorInfo cur, Settlement s, string what, int index)
        {
            bool gathering = HallRules.IsGathering(what);
            var spots = cur.SpawnSpots?.Where(sp => sp.Tags != null && !sp.Tags.Any(t => StaffTags.Any(x => t.StartsWith(x)))).ToList();
            if (spots == null || spots.Count == 0) return false;
            Vec3 centre = spots.Aggregate(Vec3.Zero, (a, sp) => a + sp.Frame.origin) * (1f / spots.Count);
            Vec3 at = Vec3.Invalid;
            string[] poses;
            InteriorSpot? seat = null;
            if (HallRules.HighSeat(what) && index < 2)
                foreach (InteriorSpot sp in cur.SpawnSpots) if (sp.Tags != null && sp.Tags.Any(t => t.Contains("throne") || t.Contains("king"))) { seat = sp; break; }
            if (seat.HasValue)
            {
                // The high seat: the throne's or king's spot (not otherwise used), the pair side by side.
                MatrixFrame sf = seat.Value.Frame;
                Vec2 side = new Vec2(-sf.rotation.f.y, sf.rotation.f.x);
                at = sf.origin + (side * (index == 0 ? -0.8f : 0.8f)).ToVec3();
                poses = HallRules.Poses(what, index, true);
            }
            else
            {
                var free = new List<InteriorSpot>();
                foreach (InteriorSpot sp in spots)
                {
                    if (Occupied(sp.Frame.origin)) continue;
                    free.Add(sp);
                }
                if (free.Count == 0) return false;
                at = free[MBRandom.RandomInt(free.Count)].Frame.origin;
                poses = gathering
                    ? HallRules.Poses(what, index, false)
                    : new[] { index % 3 == 0 ? "act_cheer_1" : index % 3 == 1 ? "act_gossip_2" : "act_listen_1", "act_listen_1" };
            }
            Vec3 look = centre - at;
            Vec2 dir = look.AsVec2.LengthSquared > 0.01f ? look.AsVec2.Normalized() : new Vec2(0f, 1f);
            Agent a = AlivePeople.Spawn(Mission, s, AlivePeople.Kind.Adult, AlivePeople.Ground(Mission, at), dir, index % 2 == 0);
            if (a == null) return false;
            a.SetMaximumSpeedLimit(0.01f, false);
            foreach (string name in poses)
            {
                var act = ActionIndexCache.Create(name);
                if (!MBActionSet.CheckActionAnimationClipExists(a.ActionSet, in act)) continue;
                a.SetActionChannel(0, in act, true);
                break;
            }
            _extras.Add(a);
            return true;
        }

        private bool Occupied(Vec3 at)
        {
            var near = new MBList<Agent>();
            Mission.GetNearbyAgents(at.AsVec2, 0.8f, near);
            return near.Any(a => a.IsActive() && Math.Abs(a.Position.z - at.z) < 2f);
        }
    }
}
