using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Conversation
{
    /// <summary>
    /// Which voice of a role's pool a person gets (R-94 voice variety, tools/design/VOICE_VARIETY.md; voice_neighbours). Pure, for the offline
    /// tests. The person's own stable seed picks a start in the pool; with voice_neighbours on, the first voice from there that no one standing
    /// near already has is taken, so two neighbours do not speak with one voice while the pool has another. A pool smaller than the crowd
    /// falls back to the seed's own voice.
    /// </summary>
    public static class VoicePick
    {
        public static string Pick(IList<string> pool, uint seed, ICollection<string> avoid)
        {
            if (pool == null || pool.Count == 0) return null;
            int n = pool.Count, start = (int)(seed % (uint)n);
            if (avoid == null || avoid.Count == 0) return pool[start];
            for (int i = 0; i < n; i++)
            {
                string v = pool[(start + i) % n];
                if (!avoid.Contains(v)) return v;
            }
            return pool[start];
        }
    }
}
