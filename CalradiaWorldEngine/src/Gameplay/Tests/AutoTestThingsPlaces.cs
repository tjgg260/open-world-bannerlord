using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Pacing;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>"play:things_places" (alive_places as shipped, alive_places_saddle on; run with set:alive_places_load_fix=1 on the
        /// mode line, or 0.1's empty list stands from campaign creation and the first check fails; things_places_off holds it off and must
        /// fail at the telling): a shrine and a lookout met from the saddle, nothing forced (no Discover, Search or Pray by the test).
        /// For each, the nearest one that stands in this world and is not yet found: the rider passes it at a canter on a line
        /// 60 m to one side, from 300 m out, looking where he rides. He must be told of it before he is near; then he rides
        /// over and it is found by itself. At the shrine he gets down and prays through the hub's prompt; at the lookout the
        /// country round is sketched on his map. Asserts: places stand in this world; told from the saddle, with the place
        /// pencilled on the map; found on riding over; the prayer lifts the men; the lookout sketches what is round it.</summary>
        private IEnumerable<float> ThingsPlaces()
        {
            Pin("alive_places_saddle", TurnOn("alive_places_saddle"));
            Places places = Places.Instance;
            PlacesBehavior pb = PlacesBehavior.Instance;
            InteractionHub hub = InteractionHub.Instance;
            if (places == null || pb == null || hub == null) { Fail("a system is missing"); yield break; }
            CampaignTicker.ForcedHour = 10f;
            Vec2 here = _world.MainAgent.Position.AsVec2;
            Agent horse = _world.MainAgent.MountAgent;
            List<Places.Place> standing = Places.All.Where(x => Places.Stands(x)).ToList();
            Record($"  places: {Places.All.Count} in the table, {standing.Count} standing in this world ({string.Join(", ", standing.GroupBy(x => x.Class).Select(g => $"{g.Count()} {g.Key}"))})");
            Check(standing.Count > 0, $"places stand in this world ({standing.Count} of {Places.All.Count})");
            // (Not a ruin: placement.tsv builds none, so on the shipped world every ruin is a table row with nothing standing --
            // 0 of 60 by Places.Stands; 88 of 88 shrines and 41 of 71 lookouts stand. Offline count, 11-13.)
            foreach (string cls in new[] { "shrine", "lookout" })
            {
                // (vc8 run 20261126_205141: the standing stone and the summit cairn both lay by Ab Comer, so the cairn was told of from the stone, during the shrine's part;
                // the ride at it then found it already heard of, told nothing new, and the check failed on a place the rider HAD been told of. One not yet heard of is chosen,
                // the ride stops when THIS place is told of, and a sighting of some other place no longer counts.)
                Places.Place place = standing.Where(x => x.Class == cls && !pb.IsFound(x.Id) && !pb.IsHeard(x.Id)).OrderBy(x => (x.At - here).LengthSquared).FirstOrDefault();
                if (place == null)
                {
                    // (vc6 run 20261125_005648: the valley's table held 15 shrines and no lookout. The land's own are the summits a road passes: set:alive_places_land_lookouts=1
                    // at launch, with land_lookouts_<scene>.tsv from tools/design/things_to_do/lookouts_table.py in the world's data folder.)
                    int land = Places.All.Count(x => LandLookouts.Is(x));
                    Fail($"no standing {cls} that is not yet found ({Places.All.Count(x => x.Class == cls)} in the table, {Places.All.Count(x => x.Class == cls && pb.IsFound(x.Id))} found already" +
                         (cls == "lookout" ? $"; the land's lookouts: {land} read, alive_places_land_lookouts {(BattleSettings.AlivePlacesLandLookouts ? 1 : 0)} as launched" : "") + ")");
                    continue;
                }
                // Past it as a road passes it. A land lookout (v2 table): along the road it is seen from (vc9 L1 20261127_074415: the old line, 60 m to one
                // side of lk_1 on a bearing from wherever the word began, ran up the hill's far flank, where its brow hid the top from every one of 18 checks --
                // the heights agree, tools/design/things_to_do/lookouts_table.py; from its road it is seen 162 m out). Otherwise the old line.
                Vec2 back = here - place.At;
                back = back.LengthSquared > 1f ? back.Normalized() : new Vec2(1f, 0f);
                Vec2 side = back.LeftVec() * 60f;
                string how = null;
                List<Vec2> line = null;
                if (LandLookouts.RoadPast(place, out Logic.LookoutRules.Row road)) line = RoadRide(road, out how);
                if (line == null)
                {
                    line = new List<Vec2> { place.At + back * 300f + side, place.At + side, place.At - back * 120f + side };
                    how = "a line 60 m to one side, from 300 m out";
                }
                if (LandLookouts.Is(place)) Record($"  (a land lookout: {place.Id}; ridden {how})");
                _world.MainAgent.TeleportToPosition(Ground(line[0]));
                yield return 4f;
                Record($"  the {place.Name} ({place.Template}, radius {place.Radius:F0} m), {(place.At - here).Length:F0} m from the start; mounted {_world.MainAgent.HasMount}");
                int sighted0 = places.Sighted, found0 = places.Found;
                bool heard0 = pb.IsHeard(place.Id);
                foreach (float s in Glide(line, Canter, () => pb.IsHeard(place.Id) || pb.IsFound(place.Id), 90f, 1)) yield return s;
                float toldAt = (_world.MainAgent.Position.AsVec2 - place.At).Length;
                Check(places.Sighted > sighted0 && pb.IsHeard(place.Id) && !pb.IsFound(place.Id), $"a rider is told of the {cls} before he is near, {toldAt:F0} m off: \"{places.LastSighted}\" ({places.SightReport})");
                Check(pb.IsHeard(place.Id) || pb.IsFound(place.Id), $"it is pencilled on the map (heard of before {heard0}, now {pb.IsHeard(place.Id)})");
                foreach (float s in ThingsShots.Take(cls + "_from_saddle", place.At, Record)) yield return s;
                // Over to it. (What the top can still tell is counted now, before it is found: batch 4 vc10 run 20261127_155651 counted the 2 places
                // within 1.5 km of lk_2, both known already -- the cross this word had just found and lk_3, told of on the way to it -- so "0 more sketched" failed
                // a lookout that had nothing left to tell. alive_places_lookout_land adds the land's own places in sight, Logic/LookoutView.)
                int pencilled0 = places.Pencilled, land0 = places.LandSketched;
                int round = Places.All.Count(o => o != place && (o.At - place.At).Length < 1500f);
                int unknown = Places.All.Count(o => o != place && (o.At - place.At).Length < 1500f && !pb.IsFound(o.Id) && !pb.IsHeard(o.Id));
                Vec2 from = _world.MainAgent.Position.AsVec2 - place.At;
                from = from.LengthSquared > 1f ? from.Normalized() : back;
                foreach (float s in Glide(new List<Vec2> { place.At + from * (place.Radius + 3f) }, Canter, () => pb.IsFound(place.Id), 60f)) yield return s;
                for (int i = 0; i < 8 && !pb.IsFound(place.Id); i++) yield return 0.5f;
                Check(pb.IsFound(place.Id) && places.Found > found0, $"found on riding over: \"{places.LastLore}\"");
                if (!pb.IsFound(place.Id)) continue;
                if (cls == "lookout")
                {
                    // A lookout has no point to use: at its top the country round is sketched on the map. With alive_places_lookout_land the land's own
                    // places in sight must be among them (vc10 offline: 3 to 12 from each summit); without it, only the places not yet known can be.
                    bool landOn = BattleSettings.AlivePlacesLookoutLand;
                    int land = places.LandSketched - land0;
                    Record($"  alive_places_lookout_land {(landOn ? 1 : 0)} as launched; the top said: \"{places.LastLook}\"");
                    Check(landOn ? land > 0 : places.Pencilled > pencilled0 || unknown == 0,
                          $"from the lookout: {places.Pencilled - pencilled0} more places sketched on the map ({land} of the land's in sight; of the {round} places within 1.5 km, {unknown} not yet known)");
                    continue;
                }
                // Down, and its point through the prompt.
                foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;
                for (int i = 0; i < 10 && (places.Point == null || places.PointPlace != place); i++) yield return 0.5f;
                if (places.Point == null || places.PointPlace != place) { Fail($"no point to use at the {cls} ({places.PointPlace?.Id ?? "none"})"); foreach (float s in Remount(horse)) yield return s; continue; }
                Vec3 at = places.Point.GameEntity.GlobalPosition;
                foreach (float s in Glide(new List<Vec2> { at.AsVec2 + new Vec2(1f, 0f) }, 3f, () => false, 30f)) yield return s;
                yield return 1f;
                int gold0 = Hero.MainHero.Gold;
                int goods0 = MobileParty.MainParty.ItemRoster.Sum(e => e.Amount);
                float morale0 = MobileParty.MainParty.RecentEventsMorale;
                string cache0 = places.LastCache;
                string prompt = hub.Prompt(places.Point);
                bool used = prompt != null && hub.TryInteract(places.Point);
                for (int i = 0; i < 16; i++)
                {
                    if (cls == "ruin" ? Hero.MainHero.Gold > gold0 || places.LastCache != cache0 : MobileParty.MainParty.RecentEventsMorale > morale0) break;
                    yield return 0.5f;
                }
                if (cls == "ruin")
                    Check(used && (Hero.MainHero.Gold > gold0 || MobileParty.MainParty.ItemRoster.Sum(e => e.Amount) > goods0),
                          $"the ruin searched through its prompt \"{prompt}\": \"{places.LastCache}\"; gold {gold0} -> {Hero.MainHero.Gold}, goods {goods0} -> {MobileParty.MainParty.ItemRoster.Sum(e => e.Amount)}");
                else
                    Check(used && MobileParty.MainParty.RecentEventsMorale > morale0, $"a prayer at the shrine through its prompt \"{prompt}\": morale {morale0:F1} -> {MobileParty.MainParty.RecentEventsMorale:F1}");
                foreach (float s in Remount(horse)) yield return s;
            }
            CampaignTicker.ForcedHour = -1f;
        }

        /// <summary>The road past a land lookout as a rider on it goes: from 160 m back beyond the point the table says he is first told of it, along the
        /// road (Roads.RoadNetwork) past its nearest point and 130 m on; the road's straight chord (LookoutRules.ChordRide) when the network cannot walk it.</summary>
        private static List<Vec2> RoadRide(Logic.LookoutRules.Row r, out string how)
        {
            var pass = new Vec2(r.PassX, r.PassY);
            var told = new Vec2(r.ToldX, r.ToldY);
            Vec2 heading = pass - told;
            heading = heading.LengthSquared > 1f ? heading.Normalized() : new Vec2(1f, 0f);
            Roads.RoadNetwork net = Roads.RoadNetwork.Current;
            List<Vec2> behind = net?.BehindAlongRoad(pass, heading, (told - pass).Length + 160f, out _);
            List<Vec2> ahead = net?.BehindAlongRoad(pass, -heading, 130f, out _);
            if (behind != null && behind.Count > 2 && ahead != null && ahead.Count > 2)
            {
                var line = new List<Vec2>();
                for (int i = behind.Count - 1; i > 0; i -= 8) line.Add(behind[i]);   // (every 8 m or so, from the far end in)
                line.Add(behind[0]);
                for (int i = 8; i < ahead.Count; i += 8) line.Add(ahead[i]);
                line.Add(ahead[ahead.Count - 1]);
                how = $"along its road ({behind.Count + ahead.Count} points; the table: told {r.ToldMetres:F0} m out, the road nearest at ({r.PassX:F0},{r.PassY:F0}))";
                return line;
            }
            List<(float X, float Y)> chord = Logic.LookoutRules.ChordRide(r);
            if (chord.Count == 0) { how = null; return null; }
            how = $"along its road's chord (the network walked {(behind == null ? "no road back" : $"{behind.Count} back")}, {(ahead == null ? "no road on" : $"{ahead.Count} on")}; told {r.ToldMetres:F0} m out)";
            return chord.Select(p => new Vec2(p.X, p.Y)).ToList();
        }
    }
}
