using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Conversation;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.People
{
    public partial class AutoTestPeople
    {
        /// <summary>
        /// "people:ambient" (R-94, tools/design/AMBIENT_TALK.md; not in "all"; run with set:voice_lines=1 set:ambient_talk=1 and the pack's
        /// voice_pack.txt): ambient talk, UNFORCED. The player walks the town at a walking pace from one knot of townsfolk to the next and
        /// lingers by each, as a player looking about would; nobody is told to speak and no scene is started by the test. It then reads
        /// what AmbientTalk did on its own: each conversation (the pair, their voices, distances, lines in turn, gaps) and each bark, that
        /// no line repeated, every clip on disk and playing, the hearing radius kept. Last, while a pair is talking, the player talks to one
        /// of them: the scene must stop at once (the duck). Shots ambient_&lt;n&gt;.png while lines play.
        /// </summary>
        private IEnumerable<float> AmbientStep()
        {
            Check(BattleSettings.VoiceLines && BattleSettings.AmbientTalk, "voice_lines and ambient_talk on (set: on the mode line)");
            Check(VoiceLines.Registered, $"the pack is in native's voice table: {VoiceLines.KeyCount} lines, {VoiceLines.ClipCount} clips; cast {VoiceLines.CastSummary}");
            AmbientTalk talk = AmbientTalk.Instance;
            Check(talk != null && AmbientTalk.Table != null && talk.Rules != null, $"ambient talk is running ({AmbientTalk.Table?.All.Count ?? 0} lines, {AmbientTalk.Table?.Problems.Count ?? -1} table problems)");
            if (talk == null || talk.Rules == null || !VoiceLines.Registered) yield break;
            if (BattleSettings.TestLipStallMs > 0)
            {
                // D162's proof needs the pack's talk lengths (run 20261202_205856 ran new clips under an old table: no lengths, a crash)
                Check(VoiceLines.TalkCount >= VoiceLines.ClipCount, $"the pack's table gives {VoiceLines.TalkCount} of {VoiceLines.ClipCount} clips a talk length (all needed for the D162 proof)");
                if (VoiceLines.TalkCount < VoiceLines.ClipCount) yield break;
            }
            int voiced = AmbientTalk.Table.All.Count(l => new[] { "towns1", "towns2", "townsold1", "townsold2", "merchant1", "guard1", "keeper1" }.Any(v => VoiceLines.HasClip("vlandian/" + v, l.Key)));
            Check(voiced >= 60, $"{voiced} of {AmbientTalk.Table.All.Count} of Vlandia's ambient lines have a clip in some voice (only voiced lines play; the Sargot slice voices 67)");
            int fought = 0;
            for (; fought < 150 && TaleWorlds.CampaignSystem.Party.MobileParty.MainParty?.MapEvent != null; fought++) yield return 1f;
            foreach (float w in Quiet()) yield return w;
            foreach (float w in IntoTown()) yield return w;
            if (_failed) yield break;
            SettlementPeople people = SettlementPeople.Instance;
            for (int i = 0; i < 90 && people.People.Count(p => p.Location == "center" && p.Agent != null) < 6; i++) yield return 1f;
            yield return 3f;
            Record($"  {_town.Name}, hour {CampaignTime.Now.CurrentHourInDay:F1}; tags after the first look: (read below)");

            // The walk: up to 9 knots of people, nearest unvisited first, stopping 9-12 m short (where a player would stand to look),
            // lingering 25 s; at most 8 minutes. The player's agent walks there by its AI at a walking pace and is handed back after.
            Agent me = _world.MainAgent;
            var visited = new List<Vec3>();
            float walkStart = _world.CurrentTime;
            int shots = 0, heardBefore = talk.Heard.Count;
            me.Controller = AgentControllerType.AI;
            try
            {
                for (int leg = 0; leg < 9 && _world.CurrentTime - walkStart < 480f; leg++)
                {
                    Vec3 here = me.Position;
                    Agent knot = _world.Agents.Where(a => a.IsActive() && a.IsHuman && a != me && !a.HasMount && a.Age >= 16f &&
                                                          (a.Position - here).Length > 14f && (a.Position - here).Length < 70f &&
                                                          !visited.Any(v => (v - a.Position).Length < 15f) &&
                                                          _world.Agents.Count(b => b != a && b.IsActive() && b.IsHuman && (b.Position - a.Position).Length < 6f) >= 1)
                                              .OrderBy(a => (a.Position - here).Length).FirstOrDefault();
                    if (knot == null) { Record($"  leg {leg}: no knot of people left within 70 m"); break; }
                    visited.Add(knot.Position);
                    Vec3 to = knot.Position + (here - knot.Position).NormalizedCopy() * 10f;
                    var wp = new WorldPosition(_world.Scene, to);
                    me.SetMaximumSpeedLimit(1.4f, false);   // a walk (native walks about 1.3-1.5 m/s)
                    me.SetScriptedPosition(ref wp, false);
                    Record($"  leg {leg}: walking {(to - here).Length:F0} m towards a knot by {knot.Name} at ({knot.Position.x:F0},{knot.Position.y:F0})");
                    for (int i = 0; i < 60 && (me.Position.AsVec2 - to.AsVec2).Length > 2f; i++)
                    {
                        yield return 0.5f;
                        if (talk.Playing && shots < 6 && (shots == 0 || i % 6 == 0)) { AmbientShot($"ambient_{shots++}"); }
                    }
                    me.DisableScriptedMovement();
                    Vec3 look = knot.Position - me.Position;
                    look.z = 0f;
                    if (look.LengthSquared > 0.01f) me.LookDirection = look.NormalizedCopy();
                    for (int i = 0; i < 50; i++)
                    {
                        yield return 0.5f;
                        if (talk.Playing && shots < 6 && i % 8 == 0) AmbientShot($"ambient_{shots++}");
                    }
                }
            }
            finally
            {
                me.DisableScriptedMovement();
                me.SetMaximumSpeedLimit(-1f, false);
                me.Controller = AgentControllerType.Player;
            }
            Record($"  walked {(_world.CurrentTime - walkStart):F0} s; tags {string.Join(" ", talk.Tags)}");

            // What happened on its own.
            List<AmbientTalk.HeardLine> heard = talk.Heard.Skip(heardBefore).ToList();
            foreach (string e in talk.Events) Record("    " + e);
            foreach (AmbientTalk.HeardLine h in heard) Record("    " + h);
            int convoLines = heard.Count(h => h.Kind == "convo"), barkLines = heard.Count(h => h.Kind != "convo");
            Check(talk.Convos >= 1, $"{talk.Convos} conversations began on their own, {convoLines} of their lines played");
            Check(talk.Barks >= 1, $"{talk.Barks} barks or calls on their own");
            Check(heard.All(h => h.Started), $"every line's sound started ({heard.Count(h => !h.Started)} did not)");
            Check(heard.All(h => h.OnDisk), $"every line's clip on disk ({heard.Count(h => !h.OnDisk)} not)");
            if (BattleSettings.AmbientNoLips) Check(heard.All(h => !h.LipSync), $"ambient_no_lips: no line gave native's lip sync a sound ({heard.Count(h => h.LipSync)} did)");
            else Check(heard.All(h => h.LipSync), $"every line's Rhubarb lip sync file beside its clip, played on its speaker ({heard.Count(h => !h.LipSync)} not)");
            if (BattleSettings.TestLipStallMs > 0)
            {
                // D162's proof (lip_sync_guard=1, test_lip_stall_ms=1500): long frames landed on lines' ends, and the lips went before the
                // sound each time. The crash itself is read from the run's rgl_log ("Null sound event for lip sync", none) by the reader.
                Record($"  D162: {talk.LipStalls} frames stalled {BattleSettings.TestLipStallMs} ms at a line's end; lips let go at the words' end {talk.LipsLetEarly}; " +
                       $"lines with a talk length {heard.Count(h => VoiceLines.TalkSeconds(h.Path) > 0f)} of {heard.Count}");
                Check(heard.Count >= 30, $"{heard.Count} lines spoken (30 or more)");
                Check(talk.LipStalls >= 3, $"{talk.LipStalls} long frames landed on a line's end (3 or more)");
                Check(!BattleSettings.LipSyncGuard || talk.LipsLetEarly >= talk.LipStalls, $"the lips went at the words' end after each stall ({talk.LipsLetEarly} for {talk.LipStalls})");
            }
            // Audible at 10-15 m (the user, 11-14): which lines began there, and the level they were set to (the ear decides: checklist).
            var mid = heard.Where(h => h.Kind == "convo" && h.Dist >= 10f && h.Dist <= 15f).ToList();
            Record($"  conversation lines begun 10-15 m from the player: {mid.Count}; level {heard.FirstOrDefault()?.Level ?? "-"}; " +
                   $"distances of all lines {string.Join(" ", heard.Select(h => h.Dist.ToString("F0")))} m");
            Check(mid.Count >= 1, "a conversation line was heard from 10-15 m (the distance the user asked to be clearly audible)");
            Check(heard.All(h => h.Dist <= talk.Rules.HearMax + 0.5f), $"every line within {talk.Rules.HearMax} m of the player when it began (farthest {(heard.Count > 0 ? heard.Max(h => h.Dist) : 0):F1} m)");
            Check(heard.Where(h => h.Kind == "convo").All(h => h.PartnerDist <= 7f), $"every conversation line said to a partner within 7 m (farthest {(convoLines > 0 ? heard.Where(h => h.Kind == "convo").Max(h => h.PartnerDist) : 0):F1} m)");
            var repeats = heard.GroupBy(h => h.Text).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            Check(repeats.Count == 0, $"no line said twice ({string.Join(" | ", repeats)})");
            var voiceByAgent = heard.GroupBy(h => h.AgentIndex).Where(g => g.Select(h => h.Voice).Distinct().Count() > 1).ToList();
            Check(voiceByAgent.Count == 0, $"one voice per person ({heard.Select(h => h.AgentIndex).Distinct().Count()} speakers)");
            // turns alternate inside a conversation
            bool alternate = true;
            for (int i = 1; i < heard.Count; i++)
                if (heard[i].Kind == "convo" && heard[i - 1].Kind == "convo" && heard[i].Set == heard[i - 1].Set && heard[i].AgentIndex == heard[i - 1].AgentIndex && heard[i].Partner == heard[i - 1].Partner) alternate = false;
            Check(alternate, "a conversation's speakers take turns");

            // The duck: wait for a pair talking near, then talk to one of them.
            float waitFrom = _world.CurrentTime;
            while (_world.CurrentTime - waitFrom < 150f && !(talk.Playing && talk.Events.Count > 0)) yield return 1f;
            AmbientTalk.HeardLine last = talk.Heard.LastOrDefault(h => h.Kind == "convo" && _world.CurrentTime - h.At < 10f);
            Agent speaker = last != null ? _world.Agents.FirstOrDefault(a => a.Index == last.AgentIndex) : null;
            if (speaker != null && talk.Playing)
            {
                int ducks = talk.Ducks;
                var face = speaker.Position - me.Position;
                me.TeleportToPosition(speaker.Position - new Vec3(face.x, face.y, 0f).NormalizedCopy() * 1.6f);
                IEnumerator<float> t = TalkTo(speaker, "ambient speaker", o => false, 0).GetEnumerator();
                bool more = t.MoveNext();
                yield return 0.2f;
                Check(talk.Ducks > ducks && !talk.Playing, $"a conversation with {speaker.Name} stopped the ambient scene at once (ducks {ducks} -> {talk.Ducks}, why: {talk.LastDuck})");
                while (more) { yield return t.Current; more = t.MoveNext(); }
            }
            else Record("  (the duck was not tried: no pair talking near the player at the end)");
            foreach (float w in Quiet()) yield return w;
        }

        private void AmbientShot(string name)
        {
            try
            {
                string dir = Path.Combine(WorldData.Root, "screens");
                Directory.CreateDirectory(dir);
                Utilities.TakeScreenshotAsPng(Path.Combine(dir, name + ".png"));
                Record($"  shot {name}.png");
            }
            catch (Exception e) { Record($"  (shot {name} threw {e.GetType().Name})"); }
        }
    }
}
