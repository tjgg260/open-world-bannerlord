using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using TaleWorlds.CampaignSystem;

namespace CalradiaWorldEngine.Gameplay.Wildlife
{
    /// <summary>
    /// Hunting pressure per 256 m world cell (WISHLIST_WORLD.md 4: "cap the yield per cell"): each animal butchered in a
    /// cell adds 1; it decays by a tenth a day. A cell over <see cref="NoSpawnAbove"/> shows no animals until it
    /// recovers, and one over <see cref="HalfYieldAbove"/> gives half the meat. Also the player's last kills (species,
    /// where in scene metres, when), which hunting contracts count (HuntingJobs). Saved with the campaign. No War Sails
    /// types; registered for every campaign.
    /// </summary>
    public class WildlifeBehavior : CampaignBehaviorBase
    {
        public static float NoSpawnAbove = 4f, HalfYieldAbove = 2.5f;
        public static WildlifeBehavior Instance { get; private set; }

        private Dictionary<string, float> _pressure = new Dictionary<string, float>();

        public sealed class Kill
        {
            public string S;
            public float X, Y;
            public double H;
        }

        private List<Kill> _kills = new List<Kill>();

        /// <summary>The player (or their men) killed a beast at a scene spot.</summary>
        public void Killed(string species, TaleWorlds.Library.Vec2 scene)
        {
            _kills.Add(new Kill { S = species, X = scene.x, Y = scene.y, H = CampaignTime.Now.ToHours });
            if (_kills.Count > 80) _kills.RemoveAt(0);
        }

        /// <summary>Kills of a species since a campaign hour within a radius (m) of a scene spot.</summary>
        public int KillsSince(double hours, string species, TaleWorlds.Library.Vec2 scene, float radius) =>
            _kills.Count(k => k.H >= hours && k.S == species && (new TaleWorlds.Library.Vec2(k.X, k.Y) - scene).Length <= radius);

        public WildlifeBehavior()
        {
            Instance = this;
        }

        public float Pressure(string cell) => cell != null && _pressure.TryGetValue(cell, out float p) ? p : 0f;

        public void Hunted(string cell)
        {
            if (cell == null) return;
            _pressure[cell] = Pressure(cell) + 1f;
        }

        public override void RegisterEvents()
        {
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, () =>
            {
                foreach (string k in _pressure.Keys.ToList())
                {
                    float v = _pressure[k] * 0.9f;
                    if (v < 0.05f) _pressure.Remove(k); else _pressure[k] = v;
                }
            });
        }

        public override void SyncData(IDataStore dataStore)
        {
            string json = dataStore.IsSaving ? JsonConvert.SerializeObject(_pressure) : null;
            dataStore.SyncData("cwe_wildlife_pressure", ref json);
            string kills = dataStore.IsSaving ? JsonConvert.SerializeObject(_kills) : null;
            dataStore.SyncData("cwe_wildlife_kills", ref kills);
            if (dataStore.IsLoading)
            {
                try { _kills = string.IsNullOrEmpty(kills) ? new List<Kill>() : JsonConvert.DeserializeObject<List<Kill>>(kills) ?? new List<Kill>(); }
                catch (Exception) { _kills = new List<Kill>(); }
            }
            if (dataStore.IsLoading)
            {
                Instance = this;
                try { _pressure = string.IsNullOrEmpty(json) ? new Dictionary<string, float>() : JsonConvert.DeserializeObject<Dictionary<string, float>>(json) ?? new Dictionary<string, float>(); }
                catch (Exception) { _pressure = new Dictionary<string, float>(); }
            }
        }
    }
}
