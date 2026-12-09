using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Hideouts
{
    /// <summary>
    /// What the player knows of hideouts beyond native's spotted flag (HIDEOUTS_GAMEPLAY 5.4), saved with the
    /// campaign: rumoured camps (the native hourly spotting roll, which ignores line of sight, now only says "bandits
    /// about here": an offset point the world map rings), camps the player or a scout has had in sight (an abandoned
    /// one is "an old camp" on the map), and each spot's shown look (occupied or abandoned) so a camp loaded in view
    /// after a reload doesn't swap in front of the player.
    /// </summary>
    public sealed class HideoutRumours : CampaignBehaviorBase
    {
        public static HideoutRumours Instance { get; private set; }

        public sealed class Rumour
        {
            public float X, Y;          // the ring's centre (world metres), 200-500 m from the camp
            public double Hours;        // campaign hours when heard
        }

        private sealed class Data
        {
            public Dictionary<string, Rumour> Rumours = new Dictionary<string, Rumour>();
            public HashSet<string> Seen = new HashSet<string>();
            public Dictionary<string, bool> Shown = new Dictionary<string, bool>();
        }

        private Data D = new Data();

        public const double RumourDays = 30;

        public HideoutRumours() => Instance = this;

        public override void RegisterEvents()
        {
        }

        public override void SyncData(IDataStore dataStore)
        {
            string json = null;
            if (dataStore.IsSaving) json = JsonConvert.SerializeObject(D);
            dataStore.SyncData("cwe_hideouts_v1", ref json);
            if (dataStore.IsLoading)
            {
                Instance = this;
                try
                {
                    D = string.IsNullOrEmpty(json) ? new Data() : JsonConvert.DeserializeObject<Data>(json) ?? new Data();
                }
                catch (Exception e)
                {
                    Log.Info($"hideouts: saved rumours unreadable ({e.Message}); starting afresh");
                    D = new Data();
                }
            }
        }

        /// <summary>A rumour of the camp at <paramref name="centre"/>: a ring 200-500 m off it, fixed per rumour.</summary>
        public void AddRumour(string id, Vec2 centre)
        {
            if (D.Rumours.ContainsKey(id)) return;
            float a = MBRandom.RandomFloat * 2f * (float)Math.PI, r = 200f + 300f * MBRandom.RandomFloat;
            D.Rumours[id] = new Rumour { X = centre.x + (float)Math.Cos(a) * r, Y = centre.y + (float)Math.Sin(a) * r, Hours = CampaignTime.Now.ToHours };
        }

        public bool Rumoured(string id, out Vec2 at)
        {
            at = Vec2.Invalid;
            if (!D.Rumours.TryGetValue(id, out Rumour r)) return false;
            if (CampaignTime.Now.ToHours - r.Hours > RumourDays * 24)
            {
                D.Rumours.Remove(id);
                return false;
            }
            at = new Vec2(r.X, r.Y);
            return true;
        }

        public void Forget(string id) => D.Rumours.Remove(id);

        public int RumourCount => D.Rumours.Count;

        public void MarkSeen(string id) => D.Seen.Add(id);
        public bool Seen(string id) => D.Seen.Contains(id);
        public int SeenCount => D.Seen.Count;

        /// <summary>The look a spot was last shown with (null: never shown).</summary>
        public bool? ShownOccupied(string id) => D.Shown.TryGetValue(id, out bool b) ? b : (bool?)null;
        public void SetShown(string id, bool occupied) => D.Shown[id] = occupied;
    }
}
