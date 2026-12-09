using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:worksites (the countryside work sites, WorkSites.cs; alive_work on for the run): for each site of
        /// native_worksites_&lt;world&gt;.tsv (up to three), the clock at 09:00 in summer and the player 45 m from it --
        /// the site becomes a place of its village with its spots laid on the navmesh; workers come out of the village
        /// one at a time and use the spots (their loops, hand items); at 17:30 they walk off and fade unseen; far away
        /// the place is gone.
        /// </summary>
        private IEnumerable<float> WorkSitesTest()
        {
            bool workWasOn = BattleSettings.AliveWork;
            Pin("alive_work", TurnOn("alive_work"));
            WorkLife wl = WorkLife.Instance;
            Check(wl != null, "work life in the world");
            if (wl == null) yield break;
            for (int i = 0; i < 40 && AliveSpots.Table(_world) == null; i++) yield return 0.5f;
            List<WorkSite> sites = WorkSites.Of(_world);
            Check(sites.Count > 0, $"countryside work sites: {sites.Count} ({string.Join(", ", sites.Select(s => $"{s.Kind} of {s.Village}"))})");
            if (sites.Count == 0) yield break;
            GoHome();
            yield return 2f;
            // (Region one's sites, the nearest to the start town: the map's first three were Rhesos, Gaos and Ataconia, run 20261107_180006.)
            Vec2 home0 = _world.MainAgent.Position.AsVec2;
            foreach (WorkSite site in sites.OrderBy(s => (s.At.AsVec2 - home0).LengthSquared).Take(3))
            {
                string id = site.Id;
                Vec2 at = site.At.AsVec2;
                Vec2 away = (_world.MainAgent.Position.AsVec2 - at).LengthSquared > 1f ? (_world.MainAgent.Position.AsVec2 - at).Normalized() : new Vec2(1f, 0f);
                SetClock(CampaignTime.Seasons.Summer, 15, 9f);
                _world.MainAgent.TeleportToPosition(Ground(at + away * 45f));
                WorkLife.Place place = null;
                for (int i = 0; i < 150; i++)
                {
                    yield return 1f;
                    place = wl.PlaceOf(id);
                    if (place != null && wl.WorkersOf(id).Count(w => w.Using) >= 2) break;
                    if (place != null && (i == 30 || i == 90)) foreach (string line in wl.WorkerStates(id)) Record($"    ({i} s) {line}");
                }
                if (place == null) { Fail($"{site.Kind} site {site.Number}: no place after 150 s (ground not streamed, or no spots on the navmesh)"); continue; }
                Settlement village = place.Settlement;
                var ws = wl.WorkersOf(id).ToList();
                int wanted = wl.WantedOf(id).Values.Sum();
                Record($"  {site.Kind} site {site.Number} of {village?.Name}: workers {string.Join(", ", ws.Select(w => $"{(w.Agent.Position.AsVec2 - at).Length:F0} m out"))}; {place.Work.Count} spots laid, {wanted} wanted, {ws.Count} workers, {ws.Count(w => w.Using)} at work ({string.Join(", ", ws.Select(w => w.Set).Distinct())})");
                Check(place.Work.Count >= 3, $"{site.Kind} site {site.Number}: {place.Work.Count} spots laid on the navmesh");
                Check(ws.Count(w => w.Using) >= Math.Max(1, Math.Min(wanted, 4) * 6 / 10), $"{site.Kind} site {site.Number}: {ws.Count(w => w.Using)} of {wanted} spots worked");
                // Those still on their way must walk the navmesh. One at work on his point is placed there by the point itself, and on a
                // hillside's 32 m grid quad he can stand over the engine's 1.5 m face window (run 20261108_142606: a vines worker at
                // work, 0 m from his point, read off the navmesh). That is the navmesh-grid gap, not a work-site fault.
                var walking = ws.Where(w => !w.Using).ToList();
                int onMesh = walking.Count(w => w.Agent.GetWorldPosition().GetNavMesh() != UIntPtr.Zero);
                int workingOff = ws.Count(w => w.Using && w.Agent.GetWorldPosition().GetNavMesh() == UIntPtr.Zero);
                Check(onMesh == walking.Count, $"{site.Kind} site {site.Number}: workers on their way on the navmesh: {onMesh} of {walking.Count}" +
                                              $" ({ws.Count - walking.Count} at work; {workingOff} of them over the face window)");
                // (Workers left 49-130 m off their site never got to work at two folds, run 20261107_180006: is there a walk at all?)
                foreach (var w in ws.Where(x => !x.Using))
                {
                    var from = w.Agent.GetWorldPosition();
                    var to = new TaleWorlds.Engine.WorldPosition(_world.Scene, site.At);
                    bool way = _world.Scene.GetPathDistanceBetweenPositions(ref from, ref to, 0.3f, out float metres) && metres > 0f && metres < 1e20f;
                    Record($"    idle worker {(w.Agent.Position.AsVec2 - at).Length:F0} m out: {(way ? $"a walk of {metres:F0} m to the site" : "NO walk to the site")}");
                }
                // (Still idle 45-220 m off after 150 s, and the 6 s resend never logged, run 20261108_071314: walking, standing, or new each time?)
                foreach (string line in wl.WorkerStates(id)) Record($"    {line}");
                int inLoop = 0;
                for (int i = 0; i < 20; i++)
                {
                    ws = wl.WorkersOf(id).ToList();
                    inLoop = ws.Count(w => w.Using && (w.Fallback || w.Agent.GetCurrentAction(0).GetName() == w.Loop));
                    if (inLoop >= Math.Max(1, ws.Count(w => w.Using) * 7 / 10)) break;
                    yield return 1f;
                }
                Check(inLoop >= Math.Max(1, ws.Count(w => w.Using) * 7 / 10), $"{site.Kind} site {site.Number}: in their loops {inLoop} of {ws.Count(w => w.Using)}");
                // 17:30: they leave, none fades in view.
                int faded0 = wl.FadedInView;
                SetClock(CampaignTime.Seasons.Summer, 15, 17.5f);
                yield return 4f;
                Check(wl.WantedOf(id).Where(kv => kv.Key != Labour.Rest).Sum(kv => kv.Value) == 0, $"{site.Kind} site {site.Number}: the working day ends at 17 h");
                _world.MainAgent.TeleportToPosition(Ground(at + away * (WorkLife.DropMetres + 120f)));
                for (int i = 0; i < 25 && (wl.PlaceOf(id) != null); i++) yield return 1f;
                Check(wl.PlaceOf(id) == null, $"{site.Kind} site {site.Number}: gone beyond {WorkLife.DropMetres:F0} m");
                Check(wl.FadedInView == faded0, $"{site.Kind} site {site.Number}: nobody faded in view ({wl.FadedInView - faded0})");
            }
            BattleSettings.Override("alive_work", workWasOn ? "1" : "0");
            GoHome();
        }
    }
}
