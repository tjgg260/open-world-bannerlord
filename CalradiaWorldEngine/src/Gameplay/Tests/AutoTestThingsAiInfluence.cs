using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Compat;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// things_aiinfluence (R-158, tools/design/AII_BRIDGE.md). Launch on MiniHy with AI Influence and its libraries:
    /// -ExtraModules "Bannerlord.ButterLib*Bannerlord.UIExtenderEx*Bannerlord.MBOptionScreen*AIInfluence" (the order that worked on
    /// 12-01) and "livingnew town_V1 1 play:things_aiinfluence". Its pair is the same word without AI Influence: the bridge must stay
    /// off and nothing of R-158 run. It works with any AI Influence backend, and sends no request unless compat_aii_test_talk=1 (the
    /// player's own credits: the user's call).
    /// <list type="bullet">
    /// <item>The bridge: loaded only with AI Influence, API 7+, registered.</item>
    /// <item>The snapshot near a resident: the player's turn names the real place (not "settlement scene, , realm: ."), places in
    /// sight are named, the resident has a name and notes, no two near people share a name, the rebuild is cheap.</item>
    /// <item>One voice (plumbing, forced): after AI Influence speaks for him, our pack may not voice him.</item>
    /// <item>Talk arm (compat_aii_test_talk=1 only): the player hails him through the prompt, as a player does, and asks "what is
    /// that building?" then "what news?" in AI Influence's circle. A reply must come, and the first must name a place from our turn
    /// text or say none is there.</item>
    /// </list>
    /// </summary>
    public partial class AutoTestPlay
    {
        private IEnumerable<float> ThingsAiInfluence()
        {
            bool loaded = AiiFacts.AiiLoaded;
            Pin("compat_aiinfluence_bridge", TurnOn("compat_aiinfluence_bridge"));
            AiiFacts.TryStart();
            Mission m = Mission.Current;
            if (AiiFacts.Bridge != null && m.GetMissionBehavior<AiiFactsLogic>() == null) m.AddMissionBehavior(new AiiFactsLogic());   // (setup: the world opened before the pin)
            Record($"AI Influence loaded {(loaded ? "yes" : "no (the pair's off arm)")}; bridge: {AiiFacts.StartedWhy}");
            if (!loaded)
            {
                Check(AiiFacts.Bridge == null, "without AI Influence the bridge stays off and nothing of R-158 runs");
                yield break;
            }
            Check(AiiFacts.Bridge != null, $"the bridge started ({AiiFacts.StartedWhy})");
            if (AiiFacts.Bridge == null) yield break;
            AiiPatchDump();
            AiiStackCheck();   // (R-158 wave 1: R-156's own_economy and AI Influence patch the same models)

            // A resident: the nearest townsman or villager (a hero is AI Influence's own). Setup: stand 3 m off him, facing him.
            Agent me = m.MainAgent;
            Agent him = null;
            for (int i = 0; i < 20 && him == null; i++)
            {
                him = m.Agents.Where(a => a != me && a.IsHuman && a.IsActive() && a.Character is TaleWorlds.CampaignSystem.CharacterObject co && !co.IsHero
                                          && a.MountAgent == null && (a.Position.AsVec2 - me.Position.AsVec2).Length < 800f)
                              .OrderBy(a => (a.Position.AsVec2 - me.Position.AsVec2).LengthSquared).FirstOrDefault();
                if (him == null) yield return 1f;
            }
            Check(him != null, "a resident within 800 m");
            if (him == null) yield break;
            Vec2 to = (him.Position.AsVec2 - me.Position.AsVec2).Normalized();
            Vec2 stand = him.Position.AsVec2 - to * 3f;
            me.TeleportToPosition(new Vec3(stand.x, stand.y, m.Scene.GetTerrainHeight(stand, true) + 0.1f));
            me.LookDirection = new Vec3(to.x, to.y, 0f);
            yield return 1.5f;
            AiiFacts.Missed();   // (forced: asks for a rebuild as AI Influence's provider would on its first look at him)
            yield return 1.5f;

            AiiRules.Snapshot s = AiiFacts.Current;
            string id = AiiRules.ResidentPrefix + him.Index;
            string turn = s.TurnFor(id), notes = s.NotesFor(id);
            Record($"  resident {id} ({him.Character?.Name}), {s.Count} near; rebuilds {AiiFacts.Rebuilds}, worst {AiiFacts.WorstRebuildMs:F2} ms");
            Record($"  turn: {turn}");
            Record($"  notes: {notes}");
            Check(turn.StartsWith("You stand") && !turn.Contains(", ,") && turn.Length <= AiiRules.WhereCap + AiiRules.SightCap + 1,
                  "his turn says where he stands, with nothing blank, under the cap");
            Check(turn.Contains("In sight:") || turn.Contains("Nothing built is in sight"), "his turn names what is in sight (or says nothing is)");
            Check(notes.StartsWith("Your name is "), "he has a name and notes");
            List<string> names = s.Names.ToList();
            Check(names.Count == names.Distinct().Count(), $"no two near people share a name ({string.Join(", ", names)})");
            Check(AiiFacts.WorstRebuildMs < 2.0, $"the snapshot is cheap: worst rebuild {AiiFacts.WorstRebuildMs:F2} ms (under 2)");

            if (BattleSettings.CompatAiiTestTalk)
            {
                // The talk arm: spends the player's AI backend. The player hails him through the prompt, as a player does.
                Interaction.InteractionHub hub = Interaction.InteractionHub.Instance;
                bool hailed = hub != null && hub.TryInteract(him);
                yield return 2f;
                Check(hailed, "hailed him through the prompt");
                int spokeBefore = AiiFacts.Spoke;
                bool said = AiiFacts.Bridge.SayLine("What is that building over there?");
                Check(said, "AI Influence took the player's line");
                for (int i = 0; i < 60 && AiiFacts.Spoke == spokeBefore; i++) yield return 1f;
                string reply = AiiFacts.LastLine ?? "";
                Record($"  reply ({AiiFacts.LastSpeaker}): {reply}");
                Check(AiiFacts.Spoke > spokeBefore, "a reply came within 60 s");
                List<string> places = PlacesNamedIn(turn);
                bool grounded = places.Any(p => reply.IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0)
                                || (places.Count == 0 && reply.IndexOf("granary", StringComparison.OrdinalIgnoreCase) < 0);
                Check(grounded, $"the reply names a place from our turn ({string.Join("; ", places)}), not an invented one");
                spokeBefore = AiiFacts.Spoke;
                AiiFacts.Bridge.SayLine("What news?");
                for (int i = 0; i < 60 && AiiFacts.Spoke == spokeBefore; i++) yield return 1f;
                Record($"  news reply: {AiiFacts.LastLine}");
                Check(AiiFacts.Spoke > spokeBefore, "the news reply came");
                if (Campaign.Current.ConversationManager.IsConversationInProgress) Campaign.Current.ConversationManager.EndConversation();
                yield return 1f;
                if (BattleSettings.CompatAiiFreezeProbe)
                {
                    Record($"  freeze probe: {AiiFacts.ProbeLong} long frames, {AiiFacts.ProbeLongWithAii} with an AI Influence event in them, " +
                           $"{AiiFacts.ProbeLongOurs} of those with 5 ms+ of ours (worst ours {AiiFacts.ProbeWorstOursMs:F1} ms); the \"aii probe\" lines list each");
                    Check(AiiFacts.ProbeLongOurs == 0, "no long frame by an AI Influence line has 5 ms or more of our timed work in it");
                }
            }
            else Record("  talk arm skipped (compat_aii_test_talk=0: no request sent)");

            // R-158 1b (plumbing, no request): a stable id, the Talk prompt on people no other talk takes, and memory in the notes.
            if (BattleSettings.CompatAiiTalkAll || BattleSettings.CompatAiiPersonMemory)
            {
                Check(AiiFacts.PersonIdOf(him) != null, $"he has a stable person id ({AiiFacts.PersonIdOf(him)})");
                Interaction.InteractionHub hub1 = Interaction.InteractionHub.Instance;
                int offered = 0, others = 0;
                foreach (Agent a in m.Agents.Where(x => x != me && x.IsHuman && x.IsActive() && x.Character is TaleWorlds.CampaignSystem.CharacterObject c && !c.IsHero
                                                         && (x.Position.AsVec2 - me.Position.AsVec2).Length < 300f).Take(60).ToList())
                {
                    Interaction.IInteractionHandler h = Interaction.InteractionHub.Registered.FirstOrDefault(x => x.CanInteract(me, a, out _));
                    if (h?.Id == "aii_talk") offered++; else if (h != null) others++;
                }
                Record($"  talk: {offered} near people offered AI Influence's talk, {others} taken by another talk or use");
                if (BattleSettings.CompatAiiTalkAll) Check(offered + others > 0, "near non-heroes are all talkable (ours or another talk)");
                if (BattleSettings.CompatAiiPersonMemory)
                {
                    AiiFacts.PlayerSpoke(id, "Who are the bandits up the valley?");   // (forced: as AI Influence's events would report a talk)
                    AiiFacts.NpcSpoke(id, "Men from the hills. They took two sheep from the Ilias strip.");
                    yield return 2f;
                    string mem = AiiFacts.Current.NotesFor(id);
                    Record($"  notes with memory: {mem}");
                    Check(mem.Contains("You have spoken with the player before") && mem.Contains("bandits"), "he remembers the exchange in his notes");
                }
            }

            // R-158 wave 1 (no request): the weather and work text, the board and its actions, the veto, local news.
            foreach (float w in AiiWave1Checks(m, me, him, id)) yield return w;

            // One voice per person (plumbing, forced: as if AI Influence had spoken for him).
            AiiFacts.NpcSpoke(id, "(test)");
            Check(!AiiFacts.MayVoice(him), "after AI Influence speaks for him, our pack does not voice him");
            Record($"  health: {AiiFacts.Bridge.Health}");
        }

        /// <summary>Audit AII-8: every method that AI Influence's assemblies and we both patch, with all its owners (AI Influence's Harmony
        /// id is not named in 7.1.3, so a patch is AI Influence's when its method's declaring assembly is).</summary>
        private void AiiPatchDump()
        {
            int shared = 0, theirs = 0;
            try
            {
                foreach (System.Reflection.MethodBase mb in HarmonyLib.Harmony.GetAllPatchedMethods().ToList())
                {
                    HarmonyLib.Patches info = HarmonyLib.Harmony.GetPatchInfo(mb);
                    if (info == null) continue;
                    var fixes = info.Prefixes.Concat(info.Postfixes).Concat(info.Transpilers).Concat(info.Finalizers).ToList();
                    bool aii = fixes.Any(f => f.PatchMethod?.DeclaringType?.Assembly.GetName().Name.StartsWith("AIInfluence", StringComparison.Ordinal) == true);
                    if (!aii) continue;
                    theirs++;
                    bool ours = fixes.Any(f => f.PatchMethod?.DeclaringType?.Assembly == typeof(AiiFacts).Assembly);
                    if (!ours) continue;
                    shared++;
                    Record($"  shared patch: {mb.DeclaringType?.FullName}.{mb.Name}: owners {string.Join(", ", info.Owners)}; " +
                           string.Join(", ", fixes.Select(f => f.PatchMethod.DeclaringType?.Name + "." + f.PatchMethod.Name)));
                }
            }
            catch (Exception e) { Record("  patch dump failed: " + e.Message); }
            Record($"  AI Influence patches {theirs} methods, {shared} of them shared with ours (listed above)");
        }

        /// <summary>The place names in a turn's "In sight:" list ("In sight: a, 110 m to your left; b, about 1 km ahead. Name only these.").</summary>
        private static List<string> PlacesNamedIn(string turn)
        {
            var list = new List<string>();
            int i = turn.IndexOf("In sight:", StringComparison.Ordinal);
            if (i < 0) return list;
            string body = turn.Substring(i + 9);
            int end = body.IndexOf(". Name only these.", StringComparison.Ordinal);
            if (end >= 0) body = body.Substring(0, end);
            foreach (string part in body.Split(';'))
            {
                string name = part.Trim();
                int comma = name.LastIndexOf(',');
                if (comma > 0) name = name.Substring(0, comma);
                if (name.Length > 0) list.Add(name);
            }
            return list;
        }
    }
}
