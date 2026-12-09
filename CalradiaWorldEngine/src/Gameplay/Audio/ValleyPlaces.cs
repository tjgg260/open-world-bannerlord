using System;
using System.Collections.Generic;
using System.IO;
using CalradiaWorldEngine.Gameplay.Logic;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.Audio
{
    /// <summary>
    /// The land places of the world being played (land_places_&lt;world&gt;.tsv, the table LandMeetings reads: inns, alehouses, mills, farms, hamlets,
    /// deserted holdings), as the sound and talk of the valley see them (R-94, tools/design/VALLEY_SOUND_TALK.md). Read once a world; none when the
    /// world has no such file (then nothing here plays or tags). Scene metres, compared directly with the player's position, as LandMeetings does.
    /// </summary>
    internal static class ValleyPlaces
    {
        private static string _scene;
        private static List<SoundPlace> _places = new List<SoundPlace>();
        internal static readonly bool WorldState = WorldStatics.Register("ValleyPlaces.List", () => { _scene = null; _places = new List<SoundPlace>(); }, () => _places.Count);

        /// <summary>The world the list was read for (null: not read yet).</summary>
        public static string Scene => _scene;

        /// <summary>The current world's places (read on first use for each world).</summary>
        public static List<SoundPlace> Get()
        {
            string scene = LivingWorld.Scene;
            if (scene == _scene) return _places;
            _scene = scene;
            var list = new List<SoundPlace>();
            try
            {
                string file = string.IsNullOrEmpty(scene) ? null : Path.Combine(WorldData.Root, $"land_places_{scene}.tsv");
                if (file == null || !File.Exists(file)) Log.Info($"valley places: no land places file for {scene ?? "(no world)"}");
                else
                {
                    LandPlaceTable t = LandPlaceTable.Read(File.ReadAllLines(file));
                    foreach (LandPlace p in t.Places)
                        list.Add(new SoundPlace { Id = p.Id, Kind = p.Kind, Fate = p.Fate, X = p.X, Y = p.Y, Z = p.Z, Households = p.Households });
                }
            }
            catch (Exception e) { Log.Info($"valley places: reading threw {e.GetType().Name}: {e.Message}"); }
            _places = list;
            Log.Info($"valley places: {list.Count} in {scene}");
            return _places;
        }
    }
}
