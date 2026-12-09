using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Audio;
using CalradiaWorldEngine.Gameplay.Pacing;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// "play:things_valley_ear" (R-94, tools/design/VALLEY_SOUND_TALK.md; run with set:place_sounds=1 set:place_sounds_flocks=1 set:ambient_talk=1
        /// set:ambient_talk_3d=1 set:ambient_talk_subtitles=1 set:voice_lines=1 set:ambient_base_layer=1 and the valley voice pack in the module's ModuleData\Voice).
        /// Why it exists: batch 2's plain R1 ride (20261126_193700) went down a line that passed no mill, inn, farm or gang (nearest inn 229 m off, nearest
        /// cottage 33 m), so no place sound and no valley talk could start. This word rides the way a player would, to a mill, an inn or alehouse, a farm
        /// or hamlet and a working gang, at 16:00 (an inn's, an alehouse's, a windmill's and a farm's hours all open), past each at a canter and pausing
        /// by it as a player stops to look. Nothing is told to sound or to talk; the word reads what PlaceSounds and AmbientTalk did on their own.
        /// Checks: the places were read; a sound started within each place's reach; no event the engine refused; a valley_ line heard at the gang (Started,
        /// on disk, lip sync). Read with python -I tools/voice/check_valley_log.py &lt;cwe_log&gt; as well.
        /// </summary>
        private IEnumerable<float> ThingsValleyEar()
        {
            Check(BattleSettings.PlaceSounds && BattleSettings.PlaceSoundsFlocks && BattleSettings.AmbientTalk, "place_sounds, place_sounds_flocks and ambient_talk on (set: on the mode line)");
            PlaceSounds ps = PlaceSounds.Instance;
            AmbientTalk talk = AmbientTalk.Instance;
            Check(ps != null && talk != null, "PlaceSounds and AmbientTalk are running");
            if (ps == null || talk == null) yield break;
            CampaignTicker.ForcedHour = 16f;
            foreach (float w in ValleyEarOutdoors(ps, "start")) yield return w;
            for (int i = 0; i < 20 && ValleyPlaces.Get().Count == 0; i++) yield return 1f;
            List<SoundPlace> places = ValleyPlaces.Get();
            Check(places.Count > 0 && ps.PlacesWithSound > 0, $"the land places were read: {places.Count} places, {ps.PlacesWithSound} with a sound");
            if (places.Count == 0) yield break;
            Vec2 here = _world.MainAgent.Position.AsVec2;
            var targets = new List<(string Name, SoundPlace Place, Vec2 At)>();
            foreach (string[] kinds in new[] { new[] { "windmill", "mill" }, new[] { "inn", "alehouse" }, new[] { "farmstead", "hamlet" } })
            {
                List<SoundPlace> found = places.Where(x => kinds.Contains(x.Kind) && (x.Kind != "farmstead" && x.Kind != "hamlet" || x.Lived))
                                               .OrderBy(x => (new Vec2(x.X, x.Y) - here).LengthSquared).Take(1).ToList();
                if (found.Count == 0) { Record($"  no {string.Join("/", kinds)} in this world's land places"); continue; }
                SoundPlace p = found[0];
                targets.Add((string.Join("/", kinds), p, new Vec2(p.X, p.Y)));
            }
            Record($"  {targets.Count} places to ride past: {string.Join("; ", targets.Select(t => $"{t.Place.Id} ({t.Place.Kind}) {(t.At - here).Length:F0} m"))}");
            Check(targets.Count >= 2, $"at least two kinds of place with a sound stand in this world ({targets.Count})");
            Agent horse = _world.MainAgent.MountAgent;
            foreach (var t in targets)
            {
                int loops0 = ps.LoopsStarted, accents0 = ps.AccentsPlayed, flocks0 = ps.FlockBleats;
                Vec2 from = _world.MainAgent.Position.AsVec2 - t.At;
                from = from.LengthSquared > 1f ? from.Normalized() : new Vec2(1f, 0f);
                Vec2 side = from.LeftVec() * 25f;
                // From 250 m out, past it 25 m to one side, as a road would pass it; then a pause 20 m off, as a player stops to look.
                var line = new List<Vec2> { t.At + from * 250f + side, t.At + side, t.At + from * -20f + side };
                _world.MainAgent.TeleportToPosition(Ground(line[0]));
                yield return 4f;
                foreach (float w in ValleyEarOutdoors(ps, "before the ride")) yield return w;
                foreach (float s in Glide(line, Canter, () => false, 90f, 1)) yield return s;
                // The pause: a place's accents come after a part of a gap (up to ~2 minutes for a dog, 70 s for chickens, 25-70 s between).
                for (int i = 0; i < 90 && ps.LoopsStarted == loops0 && ps.AccentsPlayed == accents0; i++) yield return 1f;
                Check(ps.LoopsStarted > loops0 || ps.AccentsPlayed > accents0,
                      $"a sound began at the {t.Place.Kind} {t.Place.Id}: loops {ps.LoopsStarted - loops0}, accents {ps.AccentsPlayed - accents0}, flock bleats {ps.FlockBleats - flocks0}");
            }
            // A working gang: the nearest countryside work site with someone at work; ridden up to, and a pause of two minutes within the gang's reach.
            WorkLife life = WorkLife.Instance;
            WorkLife.Place gang = life?.Places.Where(p => p.Site != null && p.Workers.Any(w => !w.Leaving && w.Agent != null && w.Agent.IsActive() && WorkLife.IsWorking(w)))
                                                .OrderBy(p => (p.Centre - _world.MainAgent.Position.AsVec2).LengthSquared).FirstOrDefault();
            Record($"  gang: {(gang == null ? "none working at this hour" : $"{gang.Id} ({gang.Site.Kind}/{gang.Site.Crop}), {gang.Workers.Count} workers, {(gang.Centre - _world.MainAgent.Position.AsVec2).Length:F0} m")}");
            Check(gang != null, "a gang is at work at a countryside site (a work site with a worker using its spot)");
            if (gang != null)
            {
                int heard0 = talk.Heard.Count, loops0 = ps.LoopsStarted;
                Vec2 fromG = _world.MainAgent.Position.AsVec2 - gang.Centre;
                fromG = fromG.LengthSquared > 1f ? fromG.Normalized() : new Vec2(1f, 0f);
                var line = new List<Vec2> { gang.Centre + fromG * 250f, gang.Centre + fromG * 8f };
                _world.MainAgent.TeleportToPosition(Ground(line[0]));
                yield return 4f;
                foreach (float w in ValleyEarOutdoors(ps, "before the ride")) yield return w;
                foreach (float s in Glide(line, Canter, () => false, 60f, 1)) yield return s;
                // Stand among them for up to 3 minutes: a pair within 10 m begins its talk after the gap the director keeps.
                int valley = 0;
                for (int i = 0; i < 180 && valley == 0; i++)
                {
                    yield return 1f;
                    valley = talk.Heard.Skip(heard0).Count(h => h.Set != null && h.Set.StartsWith("valley_"));
                }
                List<AmbientTalk.HeardLine> heard = talk.Heard.Skip(heard0).ToList();
                Record($"  at the gang: {heard.Count} lines heard ({string.Join(", ", heard.GroupBy(h => h.Set).Select(g => $"{g.Count()} {g.Key}"))})");
                Check(valley > 0, $"valley talk was heard at the gang within 3 minutes: {valley} valley_ lines");
                Check(heard.All(h => h.Started && h.OnDisk && h.LipSync), $"every line heard played, was on disk and had lip sync ({heard.Count(h => !h.Started)} silent, {heard.Count(h => !h.OnDisk)} off disk, {heard.Count(h => !h.LipSync)} without lip sync)");
            }
            Check(ps.Dropped == 0, $"no sound the engine refused ({ps.Dropped})");
        }

        /// <summary>Batch 4 (20261127_164407) failed because an earlier word left the player in an interior pocket, which closes the place sounds and the valley talk: leave it, then name the gate.</summary>
        private IEnumerable<float> ValleyEarOutdoors(PlaceSounds ps, string where)
        {
            if (Interiors.Interiors.IsInside)
            {
                Record($"  [{where}] the player is inside an interior pocket (an earlier word left them there): leaving it");
                Interiors.Interiors.Exit();
                for (int i = 0; i < 12 && Interiors.Interiors.IsInside; i++) yield return 0.5f;
            }
            for (int i = 0; i < 8 && ps.Gate != null; i++) yield return 1f;   // PlaceSounds looks every 2 s
            Record($"  [{where}] place sounds gate: {ps.Gate ?? "open"}");
            Check(ps.Gate == null, $"[{where}] the place sounds are open (closed: {ps.Gate})");
        }
    }
}
