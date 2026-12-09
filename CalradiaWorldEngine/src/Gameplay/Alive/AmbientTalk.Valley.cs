using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Audio;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    // Ambient talk in the valley (R-94; tools/design/VALLEY_SOUND_TALK.md): the gangs in the furlongs and vine plots, the shepherds, the mills and the
    // inns' yards. WorkLife knows who is using a work spot and at what; the land places table (ValleyPlaces) knows where the mills and inns stand.
    // Together they give the talk its valley tags (field, vines, pasture, mill, inn: ValleyTags) and mark who is at work, so that two people at their
    // spots talk while they work, standing as far apart as a ring of spots puts them, and nobody turns round to the other.
    public partial class AmbientTalk
    {
        private readonly HashSet<Agent> _atWork = new HashSet<Agent>();
        /// <summary>Tests and the log: the valley tags now true, and how many are at work within the ring.</summary>
        public int AtWorkNow => _atWork.Count;

        /// <summary>Every second, after the tags: who is at work, and the valley tags the work and the places near the player give.</summary>
        private void RefreshValley(Agent me)
        {
            foreach (string t in ValleyTags.All) _tags.Remove(t);
            _tags.Add("anywhere");   // (a line for every place: the weather, the children, the news, a greeting)
            _atWork.Clear();
            Vec2 at = me.Position.AsVec2;
            WorkLife life = WorkLife.Instance;
            if (life != null)
            {
                float gang2 = ValleyTags.GangReach * ValleyTags.GangReach, flock2 = ValleyTags.FlockReach * ValleyTags.FlockReach;
                foreach (WorkLife.Place p in life.Places)
                {
                    string tag = p.Site != null ? ValleyTags.ForSite(p.Site.Kind, p.Site.Crop) : null;
                    foreach (WorkLife.Worker w in p.Workers)
                    {
                        if (w.Leaving || w.Agent == null || !w.Agent.IsActive() || !WorkLife.IsWorking(w)) continue;
                        _atWork.Add(w.Agent);
                        if (tag != null && !_tags.Contains(tag) && (w.Agent.Position.AsVec2 - at).LengthSquared <= gang2) _tags.Add(tag);
                    }
                    Agent shepherd = p.Herd?.Shepherd;
                    if (shepherd != null && shepherd.IsActive() && (shepherd.Position.AsVec2 - at).LengthSquared <= flock2) _tags.Add("pasture");
                }
            }
            List<SoundPlace> places = ValleyPlaces.Get();
            for (int i = 0; i < places.Count; i++)
            {
                string tag = ValleyTags.ForPlace(places[i].Kind, out float reach);
                if (tag == null || _tags.Contains(tag)) continue;
                float dx = places[i].X - at.x, dy = places[i].Y - at.y;
                if (dx * dx + dy * dy <= reach * reach) _tags.Add(tag);
            }
        }
    }
}
