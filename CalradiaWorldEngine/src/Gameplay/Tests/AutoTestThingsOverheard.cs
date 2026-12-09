using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Audio;
using CalradiaWorldEngine.Gameplay.Conversation;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// "play:things_overheard" (R-94, relay 11-27: "0.2 cannot ship unless someone speaks aloud within two minutes of the start"; run with
        /// set:ambient_talk=1 set:ambient_talk_3d=1 set:ambient_talk_subtitles=1 set:voice_lines=1 and the valley voice pack, its table included:
        /// tools/voice/check_voice_table.py). Cause it guards against: the voice table the module shipped listed 33 lines, so no overheard line had a clip
        /// and AmbientTalk never began a scene (8 runs, 0 "begins:" lines). Nothing is told to talk. Two legs, each passing only if a voiced line is heard
        /// (a HeardLine that Started, was on disk and had lip sync) and logged ("ambient talk: #n ..." lines):
        ///  1. on foot through the town's market (start the run in Sargot, "livingnew town_V1 ..."): the gate to the centre and round the market, up to 4 minutes;
        ///  2. ridden past the nearest working field gang and paused by it, up to 3 minutes.
        /// </summary>
        private IEnumerable<float> ThingsOverheard()
        {
            AmbientTalk talk = AmbientTalk.Instance;
            PlaceSounds ps = PlaceSounds.Instance;
            Check(BattleSettings.AmbientTalk && BattleSettings.VoiceLines, "ambient_talk and voice_lines on (set: on the mode line)");
            Check(talk != null && AmbientTalk.Enabled, "AmbientTalk is running and enabled (the voice pack is registered)");
            Check(VoiceLines.ClipCount >= 1000, $"the voice table lists the valley's clips ({VoiceLines.ClipCount}; the 33-line table lists 156: every overheard line then has no clip)");
            if (talk == null || !AmbientTalk.Enabled) yield break;
            CampaignTicker.ForcedHour = 11f;   // a market hour: stalls open, the day tag on
            Agent me = _world.MainAgent;

            // 1. The market on foot.
            NativeSettlementLoader loader = _world.GetMissionBehavior<NativeSettlementLoader>();
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            Settlement town = Settlement.All.Where(s => s.IsTown && !s.IsUnderSiege).OrderBy(s => (s.Position.ToVec2() - here).LengthSquared).First();
            Vec2 centre = loader != null ? loader.Centre(town.StringId) : Vec2.Invalid;
            Check(centre.IsValid, $"{town.Name}'s centre is known");
            if (centre.IsValid)
            {
                int heard0 = talk.Heard.Count, convos0 = talk.Convos, barks0 = talk.Barks;
                // The way a player strolls: from where the run begins to the centre, then once round the market at a walking pace.
                var route = new List<Vec2> { me.Position.AsVec2 };
                route.Add(centre);
                for (int i = 0; i < 8; i++) { double a = i * Math.PI / 4.0; route.Add(centre + new Vec2((float)Math.Cos(a) * 18f, (float)Math.Sin(a) * 18f)); }
                route.Add(centre);
                float t = 0f;
                int leg = 1;
                for (; t < 240f && talk.Heard.Count == heard0; )
                {
                    foreach (float w in Glide(route, 1.6f, () => talk.Heard.Count > heard0, 60f, leg)) { t += w; yield return w; }
                    leg = 1;   // round again until a line is heard or the four minutes are over
                }
                List<AmbientTalk.HeardLine> heard = talk.Heard.Skip(heard0).ToList();
                Record($"  market: inside {TownLife.Inside?.Name?.ToString() ?? "no settlement"}, {talk.Convos - convos0} scenes began, {talk.Barks - barks0} barks, {heard.Count} lines heard in {t:F0} s; last duck: {talk.LastDuck ?? "none"}");
                foreach (AmbientTalk.HeardLine h in heard.Take(4)) Record("  market line: " + h);
                Check(heard.Count > 0, $"a voiced line was overheard walking through {town.Name}'s market within 4 minutes ({heard.Count})");
                Check(heard.All(h => h.Started && h.OnDisk && h.LipSync), $"every market line played, was on disk and had lip sync ({heard.Count(h => !h.Started)} silent)");
            }

            // 2. A field gang from the saddle.
            WorkLife life = WorkLife.Instance;
            WorkLife.Place gang = life?.Places.Where(p => p.Site != null && p.Workers.Any(w => !w.Leaving && w.Agent != null && w.Agent.IsActive() && WorkLife.IsWorking(w)))
                                                .OrderBy(p => (p.Centre - _world.MainAgent.Position.AsVec2).LengthSquared).FirstOrDefault();
            Record($"  gang: {(gang == null ? "none working at this hour" : $"{gang.Id} ({gang.Site.Kind}/{gang.Site.Crop}), {gang.Workers.Count} workers")}");
            Check(gang != null, "a gang is at work at a countryside site");
            if (gang == null) { foreach (float w in OverheardBattania(talk)) yield return w; yield break; }
            int heardG = talk.Heard.Count;
            Vec2 from = _world.MainAgent.Position.AsVec2 - gang.Centre;
            from = from.LengthSquared > 1f ? from.Normalized() : new Vec2(1f, 0f);
            var ride = new List<Vec2> { gang.Centre + from * 250f, gang.Centre + from * 8f };
            _world.MainAgent.TeleportToPosition(Ground(ride[0]));
            yield return 4f;
            if (Interiors.Interiors.IsInside) { Interiors.Interiors.Exit(); yield return 3f; }
            foreach (float s in Glide(ride, Canter, () => false, 60f, 1)) yield return s;
            for (int i = 0; i < 180 && talk.Heard.Count == heardG; i++) yield return 1f;
            List<AmbientTalk.HeardLine> hg = talk.Heard.Skip(heardG).ToList();
            Record($"  gang: {hg.Count} lines heard ({string.Join(", ", hg.GroupBy(h => h.Set).Select(g => $"{g.Count()} {g.Key}"))}); last duck: {talk.LastDuck ?? "none"}; place sounds gate {ps?.Gate ?? "open"}");
            foreach (AmbientTalk.HeardLine h in hg.Take(4)) Record("  gang line: " + h);
            Check(hg.Count > 0, $"a voiced line was overheard at the field gang within 3 minutes ({hg.Count})");
            Check(hg.All(h => h.Started && h.OnDisk && h.LipSync), $"every gang line played, was on disk and had lip sync ({hg.Count(h => !h.Started)} silent)");
            foreach (float w in OverheardBattania(talk)) yield return w;
        }

        /// <summary>
        /// Second leg (R-94, relay 11-27): the three Battanian villages or castles nearest the player, each stood in for up to 2.5 minutes; passes if a line is heard in a
        /// Battanian voice at each (needs the Battanian pack: tools/voice/ambient_slice_battania.txt voiced, valley_pack manifest updated). Before the pack exists
        /// the leg reports "silent" honestly: those people have no voice.
        /// </summary>
        private IEnumerable<float> OverheardBattania(AmbientTalk talk)
        {
            NativeSettlementLoader loader = _world.GetMissionBehavior<NativeSettlementLoader>();
            if (loader == null) yield break;
            Vec2 here = _world.MainAgent.Position.AsVec2;
            var places = Settlement.All.Where(s => (s.IsVillage || s.IsCastle) && s.Culture?.StringId == "battania" && loader.Centre(s.StringId).IsValid)
                                       .OrderBy(s => (loader.Centre(s.StringId) - here).LengthSquared).Take(3).ToList();
            Record($"  Battanian places: {string.Join(", ", places.Select(p => $"{p.StringId} {(loader.Centre(p.StringId) - here).Length:F0} m"))}");
            Check(places.Count > 0, "Battanian villages or castles stand in this world");
            foreach (Settlement p in places)
            {
                int n0 = talk.Heard.Count;
                _world.MainAgent.TeleportToPosition(Ground(loader.Centre(p.StringId)));
                for (int i = 0; i < 20 && TownLife.Inside != p; i++) yield return 0.5f;
                for (int i = 0; i < 150 && !talk.Heard.Skip(n0).Any(h => h.Voice != null && h.Voice.StartsWith("battanian/")); i++) yield return 1f;
                List<AmbientTalk.HeardLine> hb = talk.Heard.Skip(n0).Where(h => h.Voice != null && h.Voice.StartsWith("battanian/")).ToList();
                Record($"  {p.StringId}: inside {TownLife.Inside?.StringId ?? "no settlement"}, culture table {talk.Culture ?? "none"}, {hb.Count} Battanian-voiced lines heard; last duck {talk.LastDuck ?? "none"}");
                foreach (AmbientTalk.HeardLine h in hb.Take(2)) Record("  line: " + h);
                Check(hb.Count > 0 && hb.All(h => h.Started && h.OnDisk && h.LipSync), $"a Battanian-voiced line was overheard at {p.StringId} within 2.5 minutes ({hb.Count})");
            }
        }
    }
}
