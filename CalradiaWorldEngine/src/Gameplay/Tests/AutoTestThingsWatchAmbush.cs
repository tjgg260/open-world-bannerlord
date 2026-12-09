using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Ambush;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>"play:things_watchambush" (ambush_parties on for the word; things_watchambush_off holds it off and must fail at "a band
        /// lies in wait by itself"): terrain ambushes between parties, nothing forced -- no plan, spring or battle made by the test.
        /// Time passes as a player waits (two-hour rests, up to two days): a bandit band picks a caravan or villagers by itself and
        /// lies in wait at a road site ahead of them. If one is in cover with its quarry under 900 m off, the player goes to watch
        /// from 200 m across the road (the test puts him there) and waits up to 7 minutes: the hidden men, the spring, the fight
        /// shown in place. Otherwise time goes on until one springs out of sight. Then its battle is followed to its end in the
        /// campaign. Asserts: road sites; a band lies in wait by itself; an ambush springs by itself; its battle starts at the site,
        /// band against the quarry it waited for; the battle ends with a winner. Recorded: the surprise (disorganized), the seen-first
        /// and let-go counts, the men hidden in view, battles shown in place while watching; pictures with "thingshots".</summary>
        private IEnumerable<float> ThingsWatchAmbush()
        {
            Pin("ambush_parties", TurnOn("ambush_parties"));
            PartyAmbushes pa = _world.GetMissionBehavior<PartyAmbushes>();
            if (pa == null || !CalradiaWorldEngine.Gameplay.Ambush.Ambushes.Enabled) { Fail($"  FAIL party ambushes are in the world, ambushes on ({pa != null}, {CalradiaWorldEngine.Gameplay.Ambush.Ambushes.Enabled})"); yield break; }
            if (!AmbushSites.RoadsReady) AmbushSites.BuildRoads(_world.Scene, _world.SceneName);
            Record($"  {AmbushSites.RoadsReport}");
            Check(AmbushSites.Roads.Count > 0, $"road sites on every road ({AmbushSites.Roads.Count})");
            int planned0 = pa.Planned, sprung0 = pa.Sprung, seen0 = pa.SeenFirst, let0 = pa.Released;
            double start = CampaignTime.Now.ToDays;
            Func<MobileParty, Vec2> sceneOf = p => LivingWorld.MapToScene(p.Position.ToVec2());

            // Time passes until a wait is near its end (to watch), or one has sprung.
            PartyAmbushes.Plan watched = null;
            for (int look = 0; look < 24 && pa.Sprung == sprung0; look++)
            {
                watched = pa.Plans.FirstOrDefault(pl => pl.Arrived && pl.Target.IsActive && (sceneOf(pl.Target) - pl.Site.At).Length < 900f);
                if (watched != null) break;
                foreach (float w in RestUntil(CampaignTime.Now.ToDays + 1.0 / 12.0, 20f)) yield return w;
            }
            Record($"  {(CampaignTime.Now.ToDays - start) * 24:F1} h waited; plans made {pa.Planned - planned0}, sprung {pa.Sprung - sprung0}, seen first {pa.SeenFirst - seen0}, " +
                   $"let go {pa.Released - let0}, waiting now {pa.Plans.Count} (in cover {pa.Plans.Count(p => p.Arrived)}); hourly passes {pa.HourlyPasses}");
            if (pa.Released > let0) Record($"  last let go: {pa.LastLetGo}");
            Check(pa.Planned > planned0, $"a band lies in wait by itself: {pa.LastPlan}");
            if (pa.Planned == planned0) yield break;

            // Watched from across the road.
            OpenWorldBattles battles = _world.GetMissionBehavior<OpenWorldBattles>();
            int shownWhileWatching = -1;
            if (watched != null && pa.Sprung == sprung0)
            {
                Vec2 eye = watched.Site.At - watched.Site.Cover * 200f;
                _world.MainAgent.TeleportToPosition(Ground(eye));
                yield return 4f;
                Record($"  watching {watched.Name} from 200 m across the road; the quarry {(sceneOf(watched.Target) - watched.Site.At).Length:F0} m off");
                foreach (float s in ThingsShots.Take("party_ambush_cover", watched.Site.Off(15f), Record)) yield return s;
                DateTime until = DateTime.Now.AddSeconds(420);
                int hiddenSeen = 0;
                while (DateTime.Now < until && pa.Sprung == sprung0 && pa.Plans.Contains(watched))
                {
                    hiddenSeen = Math.Max(hiddenSeen, watched.Hidden.Count(a => a.IsActive()));
                    yield return 1f;
                }
                Record($"  while watching: {hiddenSeen} of the band's men crouched in cover in view; {(pa.Sprung > sprung0 ? "it sprang" : pa.Plans.Contains(watched) ? "it did not spring in 7 minutes" : $"let go: {pa.LastLetGo}")}");
                if (pa.Sprung > sprung0)
                {
                    yield return 6f;
                    shownWhileWatching = battles?.ShownBattles ?? -1;
                    foreach (float s in ThingsShots.Take("party_ambush_spring", watched.Site.At, Record)) yield return s;
                }
            }
            // Or out of sight.
            for (int look = 0; look < 24 && pa.Sprung == sprung0; look++)
                foreach (float w in RestUntil(CampaignTime.Now.ToDays + 1.0 / 12.0, 20f)) yield return w;
            Check(pa.Sprung > sprung0, $"an ambush springs by itself ({(CampaignTime.Now.ToDays - start) * 24:F1} h in): {pa.LastSpring}");
            if (pa.Sprung == sprung0) yield break;

            MapEvent ev = pa.LastEvent;
            MobileParty band = pa.LastBand, quarry = pa.LastTarget;
            float fromSite = ev != null ? (LivingWorld.MapToScene(ev.Position.ToVec2()) - pa.LastSpringAt).Length : -1f;
            bool pair = ev != null && ev.InvolvedParties.Any(p => p == band?.Party) && ev.InvolvedParties.Any(p => p == quarry?.Party);
            Check(ev != null && pair && fromSite < 150f, $"its battle starts at the site, the band against the quarry it waited for: {(ev == null ? "no battle" : $"{ev.EventType}, {fromSite:F0} m from the site, the pair in it {pair}")}");
            Record($"  surprise {pa.LastSurprise} (the quarry disorganized: {quarry?.IsDisorganized}); strengths: band {Hideouts.HideoutNative.Strength(band):F0}, quarry {Hideouts.HideoutNative.Strength(quarry):F0}; " +
                   $"men hidden in view at the spring {pa.LastHiddenShown}; battles shown in place while watching {(shownWhileWatching < 0 ? "(not watched)" : shownWhileWatching.ToString())}");
            if (ev == null) yield break;

            // To its end in the campaign.
            for (int look = 0; look < 12 && band != null && band.IsActive && band.MapEvent == ev; look++)
                foreach (float w in RestUntil(CampaignTime.Now.ToDays + 1.0 / 24.0, 15f)) yield return w;
            bool over = band == null || !band.IsActive || band.MapEvent != ev;
            Check(over && ev.WinningSide != BattleSideEnum.None, $"the battle ends with a winner: {ev.WinningSide} ({(ev.WinningSide == BattleSideEnum.Attacker ? "the band" : ev.WinningSide == BattleSideEnum.Defender ? "the quarry" : "none yet")}); " +
                  $"band {(band != null && band.IsActive ? $"{band.MemberRoster.TotalHealthyCount} men left" : "gone")}, quarry {(quarry != null && quarry.IsActive ? $"{quarry.MemberRoster.TotalHealthyCount} left" : "gone")}");
        }
    }
}
