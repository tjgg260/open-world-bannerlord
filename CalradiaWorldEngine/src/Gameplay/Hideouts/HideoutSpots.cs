using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Hideouts
{
    /// <summary>
    /// The hideout spots the world placed: the rows of kind <c>hideout</c> in native_settlements_&lt;world&gt;.tsv (id,
    /// kind, centre x/y, approach x/y, radius, outer reach; build_native_scene.py --hideouts). Each is a native
    /// <see cref="Hideout"/> (Hideout.All: 99 fixed spots sharing 12 scenes), its camp streamed by the settlement
    /// loader: the abandoned camp in state c, the occupied one in state s (NativeSettlementLoader.SetSiege).
    /// </summary>
    public sealed class HideoutSpot
    {
        public string Id;
        public Settlement Settlement;
        public Vec2 Centre, Approach;
        public float Radius, Reach;

        public Hideout Hideout => Settlement?.Hideout;

        /// <summary>Encounter ring (HIDEOUTS_GAMEPLAY 2.5): walking within it starts the native visit.</summary>
        public float EncounterRing => Math.Max(120f, Math.Min(Radius + 40f, Reach + 20f));
        /// <summary>Watch ring: inside it the camp may notice the player.</summary>
        public float WatchRing => Math.Max(EncounterRing + 40f, Radius + 60f);
    }

    public static class HideoutSpots
    {
        private static string _world;
        private static List<HideoutSpot> _all;

        /// <summary>Every placed spot of this world with its native hideout (empty when the world has none).</summary>
        public static List<HideoutSpot> All(string world)
        {
            if (_all != null && _world == world) return _all;
            _world = world;
            _all = new List<HideoutSpot>();
            string path = Path.Combine(WorldData.Root, $"native_settlements_{world}.tsv");
            if (!File.Exists(path)) return _all;
            var inv = CultureInfo.InvariantCulture;
            int missing = 0;
            foreach (string line in File.ReadAllLines(path))
            {
                string[] f = line.Split('\t');
                if (f.Length < 8 || f[1] != "hideout") continue;
                Settlement s = Settlement.Find(f[0]);
                if (s == null || !s.IsHideout)
                {
                    missing++;
                    continue;
                }
                _all.Add(new HideoutSpot
                {
                    Id = f[0],
                    Settlement = s,
                    Centre = new Vec2(float.Parse(f[2], inv), float.Parse(f[3], inv)),
                    Approach = new Vec2(float.Parse(f[4], inv), float.Parse(f[5], inv)),
                    Radius = float.Parse(f[6], inv),
                    Reach = float.Parse(f[7], inv),
                });
            }
            Log.Info($"hideouts: {_all.Count} placed spots in {world}{(missing > 0 ? $" ({missing} rows without a campaign hideout)" : "")}");
            return _all;
        }

        public static HideoutSpot Of(string world, Settlement s)
        {
            foreach (HideoutSpot h in All(world)) if (h.Settlement == s) return h;
            return null;
        }

        /// <summary>Tests and a new campaign: read again.</summary>
        public static void Reset()
        {
            _all = null;
            _world = null;
        }
    }
}
