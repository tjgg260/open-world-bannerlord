using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Ambush;
using CalradiaWorldEngine.Gameplay.Logic;
using CalradiaWorldEngine.Gameplay.Roads;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// R-125 (tools/design/LIVING_LAND.md section 11): the meetings at the land's places, on a window world with a table (its own, or the mode word
    /// landtable:&lt;file&gt;). "livingnew town_V1 1 12 play:things_land realpace set:land_meetings=1 set:ambush_lurks=1 landtable:C:/.../x.tsv". Nothing is forced:
    /// the events are those the places' rows and the campaign's own robberies give; a state that doesn't come up in the run is said, not made.
    /// </summary>
    public partial class AutoTestPlay
    {
        private IEnumerable<float> ThingsLand()
        {
            foreach (string k in new[] { "alive_wayside", "alive_wayside_tales", "land_meetings" }) Pin(k, "1");
            CampaignTicker.ForcedHour = 10f;
            GoHome();
            yield return 4f;
            for (int i = 0; i < 25 && (Wayside.Planned == null || !Wayside.Planned.Any(x => x.Land != null)); i++) yield return 1f;
            LandPlaceTable t = LandMeetings.Table;
            Check(t != null, $"the land's places are read: {t?.Places.Count ?? 0}, problems {t?.Problems.Count ?? 0}");
            if (t == null || Wayside.Planned == null) yield break;
            List<Wayside.Find> land = Wayside.Planned.Where(x => x.Land != null).ToList();
            Check(land.Count > 0, $"places an event could be about: {string.Join(", ", land.GroupBy(x => x.Kind).Select(g => $"{g.Count()} {g.Key}"))}");
            TalesBehavior b = TalesBehavior.Instance;
            Record($"  telling now, by kind: {string.Join(", ", land.GroupBy(x => x.Kind).Select(g => $"{g.Key}: {string.Join("/", g.Select(x => b.TaleFor(x) ?? "-").GroupBy(x => x).Select(n => $"{n.Count()} {n.Key}"))}"))}");
            if (BattleSettings.AmbushLurks) Check(AmbushSites.Ready && AmbushSites.Report.Contains("lonely stretches"), $"ambush sites: {AmbushSites.Report}");

            BlindStates(land, "at the start");

            Agent mount = _world.MainAgent.MountAgent;

            // 1. A lonely stretch: someone who won't go through alone is seen through it on foot.
            if (land.Any(x => b.TaleFor(x) == "land_company"))
                foreach (float w in TaleWay("land_company", "seen_through", null, null, ("start", "walk"), ("through", "nothing"))) yield return w;
            else Record("  no stretch tells of company now (flow or hour)");

            // 2. A cross of each sort that stands: its people, or its custom. Then a mill and a smithy, if one stands.
            foreach ((string Tale, string End, string Choice) c in new[]
            {
                ("land_cross_kin", "listened", "listen"), ("land_cross_old", "led", "lead"), ("land_cross_road", "stood", "stand"), ("land_cross_wood", "stood", "stand"),
                ("land_cross_water", "stone", "stone"), ("land_mill", "caught", "measure"), ("land_smithy", "shod", "shoe"),
                ("land_holder_harvest", "asked", "market"), ("land_holder_seed", "lent", "lend"), ("land_cottager", "sent", "house"), ("land_left", "stood_up", "stone"), ("land_hamlet", "listened", "sit"),
            })
            {
                if (!land.Any(x => b.TaleFor(x) == c.Tale)) { Record($"  no place tells {c.Tale} now"); continue; }
                string choice = c.Choice, end = c.End;
                if (c.Tale == "land_mill" && Hero.MainHero.GetSkillValue(TaleWorlds.Core.DefaultSkills.Trade) < 20) { choice = "coin"; end = "paid"; }
                foreach (float w in TaleWay(c.Tale, end, null, null, ("start", choice))) yield return w;
                if (_world.MainAgent.MountAgent == null && mount != null) foreach (float w in Remount(mount)) yield return w;   // (a way that failed half way left him on foot)
            }

            // 3. The campaign's own robberies: days pass in camp, and those near are kept.
            int had = LandRobberies.Instance?.Book.Count ?? 0;
            double until = CampaignTime.Now.ToDays + 3.0;
            foreach (float w in RestUntil(until, 420f)) yield return w;
            RobberyLog book = LandRobberies.Instance?.Book;
            Vec2 me = _world.MainAgent.Position.AsVec2;
            Check(book != null && book.Count > had, $"real robberies kept in {CampaignTime.Now.ToDays - until + 3.0:F1} days: {had} -> {book?.Count ?? 0}");
            if (book == null) yield break;
            foreach (Robbery r in book.All.OrderBy(r => (new Vec2(r.X, r.Y) - me).LengthSquared).Take(6))
                Record($"  robbed: {r.Kind} of {Settlement.Find(r.Home)?.Name?.ToString() ?? r.Home} at ({r.X:F0},{r.Y:F0}), {(new Vec2(r.X, r.Y) - me).Length:F0} m off, {CampaignTime.Now.ToDays - r.Day:F1} days ago, camp {r.Camp}; nearest stretch {land.Where(x => x.Kind == "lurk").Select(x => (x.Road - new Vec2(r.X, r.Y)).Length).DefaultIfEmpty(-1f).Min():F0} m");
            Record($"  stretches with a robbery within {LandMeetings.RobbedMetres:F0} m and three days: {land.Count(x => x.Kind == "lurk" && LandMeetings.RobberyNear(x.Land.X, x.Land.Y, LandMeetings.RobbedMetres, 3.0) != null)} of {land.Count(x => x.Kind == "lurk")}");
            BlindStates(land, "after three days");
            CampaignTicker.ForcedHour = 10f;
            yield return 2f;

            // 4. Someone robbed, only where a real robbery was: the nearest that is by a road is ridden towards, and its own place is there.
            foreach (Robbery r in book.All.Where(x => CampaignTime.Now.ToDays - x.Day <= LandMeetings.RobberyDays).OrderBy(x => (new Vec2(x.X, x.Y) - me).LengthSquared).Take(8).ToList())
            {
                Wayside.Find f = LandMeetings.RobberyFind(r, RoadNetwork.Current);
                if (f == null) continue;
                _world.MainAgent.TeleportToPosition(Ground(f.Road + f.Along * 600f));
                for (int i = 0; i < 14 && !Wayside.Planned.Any(x => x.Id == r.Id); i++) yield return 1f;
                bool made = Wayside.Planned.Any(x => x.Id == r.Id);
                Check(made, $"a real robbery ({r.Kind} of {Settlement.Find(r.Home)?.Name?.ToString() ?? r.Home}, {CampaignTime.Now.ToDays - r.Day:F1} days ago) has its own place by the road, {(f.Road - new Vec2(r.X, r.Y)).Length:F0} m from where it was");
                if (made) break;
            }
            if (Wayside.Planned.Any(x => x.Land != null && b.TaleFor(x) == "land_robbed"))
                foreach (float w in TaleWay("land_robbed", "paid", null, n => n == -20, ("start", "coat"))) yield return w;
            else Record($"  nobody robbed is by a road now: {Wayside.Planned.Count(x => x.Kind == "robbery")} robberies' places, {land.Count(x => x.Kind == "lurk")} stretches (a share of the time, or none near)");

            // 5. A wayside house, if one stands: its news is what there is.
            if (land.Any(x => b.TaleFor(x) == "land_house"))
            {
                Wayside.Find house = land.Where(x => b.TaleFor(x) == "land_house").OrderBy(x => (x.Road - me).LengthSquared).First();
                bool robbed = LandMeetings.RobberyNear(house.Road.x, house.Road.y, 3000f, 5.0) != null;
                Record($"  the nearest house {house.Id}: {(robbed ? "a robbery to tell of" : "no robbery to tell of")}");
                if (robbed) foreach (float w in TaleWay("land_house", "left_it", x => x.Id == house.Id, n => n == -2, ("start", "robbed"), ("found", "leave"))) yield return w;
                else foreach (float w in TaleWay("land_house", "drank", x => x.Id == house.Id, n => n == -2, ("start", "quiet"))) yield return w;
            }
            else Record("  no house stands here that an event is about");
            CampaignTicker.ForcedHour = -1f;
        }

        /// <summary>"play:land_patrol" (R-125, ambush_lurks_patrol's pair: run it with the switch off and on, same DLL and world): days pass in camp, the real way,
        /// and the campaign's own bandit battles on village parties and caravans are counted over the whole map and at the land's stretches, with how often
        /// a band took a stretch for its traffic. Nothing is forced: a count, not a step. The days: the word's argument "patroldays:N" (8 by default).</summary>
        private IEnumerable<float> LandPatrolCount()
        {
            foreach (string k in new[] { "land_meetings" }) Pin(k, "1");
            GoHome();
            yield return 4f;
            for (int i = 0; i < 25 && !AmbushSites.Ready; i++) yield return 1f;
            Check(AmbushSites.FromLurks, $"the sites are the land's stretches: {AmbushSites.Report}");
            string word = AutoTest.Arguments.FirstOrDefault(a => a.StartsWith("patroldays:"));
            int days = word != null && int.TryParse(word.Substring(11), out int d) ? d : 8;
            double from = CampaignTime.Now.ToDays;
            int took0 = AmbushPatches.TookStretch, left0 = AmbushPatches.LeftStretch;
            foreach (float w in RestUntil(from + days, 60f * days + 120f)) yield return w;
            double passed = CampaignTime.Now.ToDays - from;
            Check(passed >= days - 0.05, $"{passed:F1} days passed in camp");
            StretchAmbushes s = StretchAmbushes.Instance;
            RobberyLog book = LandRobberies.Instance?.Book;
            int kept = 0, keptAt = 0;
            foreach (Robbery r in book?.All ?? new List<Robbery>())
            {
                if (r.Day < from) continue;
                kept++;
                if (AmbushSites.Nearest(new Vec2(r.X, r.Y), StretchAmbushes.Reach) != null) keptAt++;
            }
            Record($"  patrol pair: ambush_lurks_patrol={(BattleSettings.AmbushLurksPatrol ? 1 : 0)}, {passed:F1} days: bandit battles on village parties and caravans {s?.Robberies ?? -1} over the map, {s?.AtStretch ?? -1} at a stretch; " +
                   $"robberies kept {kept}, {keptAt} at a stretch; a band took a stretch {AmbushPatches.TookStretch - took0} times, left one in reach {AmbushPatches.LeftStretch - left0}; last: {s?.Last}");
            if (BattleSettings.AmbushLurksPatrol) Check(AmbushPatches.TookStretch > took0, "some band took a stretch for its traffic");
            else Check(AmbushPatches.TookStretch == took0, "no band took a stretch (patrol off: native's own)");
        }

        /// <summary>What the states need of the campaign and whether it's there: parties worth robbing in the window, those on a road route, bands that could
        /// lie in wait near a stretch, plans made. A state whose parties are missing is blind in this run, and the result says so.</summary>
        private void BlindStates(List<Wayside.Find> land, string when)
        {
            List<Wayside.Find> lurks = land.Where(x => x.Kind == "lurk").ToList();
            if (lurks.Count == 0) { Record($"  {when}: no stretch in the table"); return; }
            Vec2 lo = new Vec2(lurks.Min(x => x.Road.x) - 2000f, lurks.Min(x => x.Road.y) - 2000f), hi = new Vec2(lurks.Max(x => x.Road.x) + 2000f, lurks.Max(x => x.Road.y) + 2000f);
            var near = MobileParty.All.Where(p => p.IsActive && p.CurrentSettlement == null).Select(p => (P: p, At: LivingWorld.MapToScene(p.Position.ToVec2())))
                .Where(x => x.At.x > lo.x && x.At.x < hi.x && x.At.y > lo.y && x.At.y < hi.y).ToList();
            int villagers = near.Count(x => x.P.IsVillager), caravans = near.Count(x => x.P.IsCaravan), bands = near.Count(x => x.P.IsBandit && !x.P.IsBanditBossParty);
            int onRoad = near.Count(x => (x.P.IsVillager || x.P.IsCaravan) && RoadRouting.OnRoadRoute.Contains(x.P));
            int reach = near.Count(x => x.P.IsBandit && !x.P.IsBanditBossParty && lurks.Any(l => (l.Road - x.At).Length < 4000f));
            Record($"  {when} (day {CampaignTime.Now.ToDays:F1}): in the valley {villagers} village parties and {caravans} caravans on the move, {onRoad} of them on a road route; {bands} bands, {reach} within 4 km of a stretch; {PartyAmbushes.Instance?.Planned ?? 0} plans made, {PartyAmbushes.Instance?.Sprung ?? 0} sprung, last: {PartyAmbushes.Instance?.LastPlan}");
            if (villagers + caravans == 0) Record($"  BLIND {when}: nobody worth robbing is on the move in the valley: 'robbed' and a band lying in wait can't come up");
            else if (onRoad == 0) Record($"  BLIND {when}: none of them is on a road route: a band's stretch on their way can't come up");
            if (bands == 0) Record($"  BLIND {when}: no bandit band in the valley");
        }

        /// <summary>Rides to a tale's lead on the land, the last 200 m at a canter.</summary>
        private IEnumerable<float> RideToLead(TaleRun run)
        {
            string[] f = (run.Lead ?? "").Split(':');
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            if (f.Length != 3) { Fail($"{run.Tale}: no lead to ride to"); yield break; }
            var at = new Vec2(float.Parse(f[1], inv), float.Parse(f[2], inv));
            string stage = run.Stage;
            Record($"  [{run.Tale}] riding to the {f[0]} at ({at.x:F0},{at.y:F0}), {(at - _world.MainAgent.Position.AsVec2).Length:F0} m");
            Vec2 from = at + (_world.MainAgent.Position.AsVec2 - at).Normalized() * 200f;
            _world.MainAgent.TeleportToPosition(Ground(from));
            yield return 3f;
            foreach (float w in Glide(new List<Vec2> { at }, Canter, () => run.Stage != stage, 60f)) yield return w;
            for (int i = 0; i < 4 && run.Stage == stage && TalesBehavior.Instance.Runs.Contains(run); i++) yield return 1f;
            Check(run.Stage != stage || !TalesBehavior.Instance.Runs.Contains(run), $"{run.Tale}: the lead is reached ({run.Stage})");
        }
    }
}
