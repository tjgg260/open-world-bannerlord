using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// hideout_posts_roll (vc7 runs 20261125_005648 / 20261125_091805 and vc8 20261126_205141: "0 melee men hold the passes and 0 archers the raised
    /// spots" in every raid). The camp's posts are handed out 3 s into the raid (HideoutDefence.PostMen) from the camp's people; but as the battle
    /// starts HideoutPresence.TakeMen moves those people into the fight and empties the list, so the posts always found nobody. The roll keeps
    /// the men taken into the fight, whichever comes first, so the posts are handed out from them. Game-free, so the order is tested without the
    /// game.
    /// </summary>
    public sealed class PostRoll<T>
    {
        private readonly List<T> _taken = new List<T>();
        private static readonly EqualityComparer<T> Same = EqualityComparer<T>.Default;

        /// <summary>The men taken into the fight so far.</summary>
        public int Count => _taken.Count;

        /// <summary>A man taken from the camp into the fight (once each).</summary>
        public void Took(T man)
        {
            for (int i = 0; i < _taken.Count; i++) if (Same.Equals(_taken[i], man)) return;
            _taken.Add(man);
        }

        /// <summary>The raid is over: nobody on the roll.</summary>
        public void Clear() => _taken.Clear();

        /// <summary>The men to hand the posts to: those still in the camp's list, then (with the roll on) those taken into the fight, each once.
        /// Off: the camp's list alone, as it always was.</summary>
        public List<T> Men(bool rollOn, IEnumerable<T> inCamp)
        {
            var men = new List<T>();
            if (inCamp != null) foreach (T m in inCamp) Add(men, m);
            if (rollOn) for (int i = 0; i < _taken.Count; i++) Add(men, _taken[i]);
            return men;
        }

        private static void Add(List<T> men, T m)
        {
            for (int i = 0; i < men.Count; i++) if (Same.Equals(men[i], m)) return;
            men.Add(m);
        }
    }
}
