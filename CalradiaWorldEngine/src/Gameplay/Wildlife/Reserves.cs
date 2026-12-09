using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Wildlife
{
    /// <summary>
    /// Where the game belongs to a lord (WISHLIST_WORLD 4 / WILDERNESS 2.2, decision D11 "forest law"): forest within
    /// <see cref="RoyalRadius"/> m of a town held by its realm's ruling clan is the <b>royal forest</b>; forest within
    /// <see cref="ChaseRadius"/> m of any other town or castle held by a lord is <b>his chase</b>. Deer and boar killed
    /// there are poached (Hunting); the wild forest farther out, hares and wolves anywhere are free. The player's own
    /// clan's forests are theirs. Forest is the campaign map's terrain under the spot. Also the cached settlement
    /// positions the wildlife planner asks for (scene metres).
    /// </summary>
    public static class Reserves
    {
        public const float RoyalRadius = 2500f, ChaseRadius = 1500f;

        public sealed class Place
        {
            public Settlement Settlement;
            public Vec2 At;
        }

        public sealed class Reserve
        {
            public Settlement Seat;
            public Clan Owner;
            public bool Royal;
            public string Name => Royal ? $"the royal forest of {Seat.Name}" : $"the forest of {Seat.Name}, {Owner?.Leader?.Name?.ToString() ?? Owner?.Name?.ToString()}'s chase";
        }

        private static List<Place> _forts, _villages;
        private static Campaign _for;

        public static IReadOnlyList<Place> Forts { get { Build(); return _forts; } }
        public static IReadOnlyList<Place> Villages { get { Build(); return _villages; } }

        private static void Build()
        {
            if (_forts != null && _for == Campaign.Current) return;
            _for = Campaign.Current;
            _forts = new List<Place>();
            _villages = new List<Place>();
            foreach (Settlement s in Settlement.All)
            {
                if (!(s.IsTown || s.IsCastle || s.IsVillage)) continue;
                var p = new Place { Settlement = s, At = LivingWorld.MapToScene(s.Position.ToVec2()) };
                if (s.IsVillage) _villages.Add(p); else _forts.Add(p);
            }
        }

        public static Place Nearest(IReadOnlyList<Place> list, Vec2 at, out float dist)
        {
            Place best = null;
            float bd = float.MaxValue;
            for (int i = 0; i < list.Count; i++)
            {
                float d = (list[i].At - at).LengthSquared;
                if (d < bd) { bd = d; best = list[i]; }
            }
            dist = best == null ? float.MaxValue : (float)Math.Sqrt(bd);
            return best;
        }

        /// <summary>The reserve a spot is in, or null (not forest, too far from a seat, the player's own).</summary>
        public static Reserve At(Vec2 scene)
        {
            try
            {
                if (WildlifeLogic.TerrainAt(scene) != TerrainType.Forest) return null;
                Reserve best = null;
                float bd = float.MaxValue;
                foreach (Place p in Forts)
                {
                    Settlement s = p.Settlement;
                    Clan owner = s.OwnerClan;
                    if (owner == null || owner == Clan.PlayerClan || owner.IsBanditFaction) continue;
                    bool royal = s.IsTown && owner.Kingdom != null && owner.Kingdom.RulingClan == owner;
                    float r = royal ? RoyalRadius : ChaseRadius;
                    float d = (p.At - scene).Length;
                    if (d > r || d >= bd) continue;
                    bd = d;
                    best = new Reserve { Seat = s, Owner = owner, Royal = royal };
                }
                return best;
            }
            catch (Exception)
            {
                return null;
            }
        }

        public static void Reset() => _forts = _villages = null;
    }
}
