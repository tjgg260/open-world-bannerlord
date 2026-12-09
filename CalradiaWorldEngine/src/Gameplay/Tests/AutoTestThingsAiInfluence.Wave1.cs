using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Compat;
using CalradiaWorldEngine.Gameplay.Knowledge;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// things_aiinfluence, R-158 wave 1 (tools/design/AII_BRIDGE.md "Wave 1"). No request is sent by any of it. The switches go on the
    /// run's word list as set: words (the bridge registers its actions once, at the campaign's start), for example
    /// "set:compat_aii_veto=1 set:compat_aii_weather_work=1 set:compat_aii_inn_news=1 set:compat_aii_point_way=1
    /// set:compat_aii_mark_place=1 set:compat_aii_give_lead=1 set:compat_aii_offer_work=1 set:compat_aii_local_news=1
    /// set:compat_aii_deeds=1". Each part is checked only when its switch is on.
    /// <list type="bullet">
    /// <item>Stacking (always): no method that AI Influence and another mod both patch has a skipping prefix or a transpiler on
    /// either side; the prosperity and hearth models (R-156 own_economy's) are named whether shared or not.</item>
    /// <item>Weather and work: the resident's turn carries a "Weather:" line that agrees with the sky now.</item>
    /// <item>The board: the places in his notes are the ones he may act on; an invented id is refused (forced calls, as AI
    /// Influence's Execute would make them); a resident's "attack" is taken out of a reply.</item>
    /// <item>Local news: a true raid fact at the nearest settlement goes out once, and not twice.</item>
    /// </list>
    /// </summary>
    public partial class AutoTestPlay
    {
        /// <summary>R-156's own_economy postfixes the prosperity and hearth models AI Influence also patches: do the patches stack?</summary>
        private void AiiStackCheck()
        {
            int shared = 0, faults = 0, models = 0;
            try
            {
                foreach (System.Reflection.MethodBase mb in HarmonyLib.Harmony.GetAllPatchedMethods().ToList())
                {
                    HarmonyLib.Patches info = HarmonyLib.Harmony.GetPatchInfo(mb);
                    if (info == null) continue;
                    var patches = new List<AiiWave1.PatchIn>();
                    void Add(IEnumerable<HarmonyLib.Patch> list, string kind)
                    {
                        foreach (HarmonyLib.Patch p in list)
                        {
                            bool aii = p.PatchMethod?.DeclaringType?.Assembly.GetName().Name.StartsWith("AIInfluence", StringComparison.Ordinal) == true;
                            patches.Add(new AiiWave1.PatchIn(aii ? "AI Influence" : p.owner, kind, kind == "prefix" && p.PatchMethod?.ReturnType == typeof(bool), aii));
                        }
                    }
                    Add(info.Prefixes, "prefix"); Add(info.Postfixes, "postfix"); Add(info.Transpilers, "transpiler"); Add(info.Finalizers, "finalizer");
                    if (!patches.Any(p => p.Aii)) continue;
                    string name = mb.DeclaringType?.Name + "." + mb.Name;
                    bool model = name.IndexOf("Prosperity", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("Hearth", StringComparison.OrdinalIgnoreCase) >= 0;
                    bool both = patches.Any(p => !p.Aii);
                    if (model)
                    {
                        models++;
                        Record($"  stacking: AI Influence patches {name}: {string.Join(", ", patches.Select(p => p.Owner + " " + p.Kind + (p.ReturnsBool ? " (can skip)" : "")))}");
                    }
                    if (!both) continue;
                    shared++;
                    string fault = AiiWave1.StackFault(patches);
                    if (fault.Length == 0) continue;
                    faults++;
                    Record($"  stacking FAULT on {name}: {fault}");
                }
            }
            catch (Exception e) { Record("  stacking check failed: " + e.Message); faults++; }
            Record($"  stacking: {shared} methods patched by AI Influence and another mod, {models} prosperity or hearth methods patched by AI Influence");
            Check(faults == 0, $"every method AI Influence shares with another mod stacks (no skipping prefix, no transpiler): {faults} faults of {shared}");
        }

        private IEnumerable<float> AiiWave1Checks(Mission m, Agent me, Agent him, string id)
        {
            bool any = BattleSettings.CompatAiiVeto || BattleSettings.CompatAiiWeatherWork || BattleSettings.CompatAiiInnNews || BattleSettings.CompatAiiPointWay
                       || BattleSettings.CompatAiiMarkPlace || BattleSettings.CompatAiiGiveLead || BattleSettings.CompatAiiOfferWork || BattleSettings.CompatAiiLocalNews
                       || BattleSettings.CompatAiiDeeds;
            if (!any) { Record("  wave 1: all its switches are 0 (nothing of it runs)"); yield break; }
            AiiFacts.Missed();
            yield return 1.5f;
            string turn = AiiFacts.Current.TurnFor(id), notes = AiiFacts.Current.NotesFor(id);
            Record($"  wave 1 turn: {turn}");
            Record($"  wave 1 notes: {notes}");
            Record($"  wave 1 world rules ({AiiFacts.WorldRulesNow.Length} chars): {AiiFacts.WorldRulesNow}");
            Check(AiiFacts.WorldRulesNow.Length <= AiiWave1.WorldRulesCap, "the world rules stay under their cap");

            if (BattleSettings.CompatAiiWeatherWork)
            {
                int kind = (int)World.WorldWeather.Current;
                Check(turn.Contains("Weather: "), "his turn carries the weather");
                Check(turn.Contains("it is raining") == (kind == AiiWave1.Rain) && turn.Contains("it is snowing") == (kind == AiiWave1.Snow),
                    $"the weather line agrees with the sky now ({World.WorldWeather.Current})");
            }

            AiiWave1.SpeakerOffers offers = AiiFacts.Board.Of(id);
            if (BattleSettings.CompatAiiPointWay || BattleSettings.CompatAiiMarkPlace)
            {
                List<string> ids = BracketIds(notes);
                Record($"  wave 1 board: {offers.Count} targets for him; ids in his notes: {string.Join(", ", ids)}");
                Check(ids.All(x => offers.Find(x) != null), "every id in his notes is on his board (only listed places may be acted on)");
                string action = BattleSettings.CompatAiiPointWay ? AiiWave1.PointWay : AiiWave1.MarkPlace;
                string par = AiiWave1.ParamOf(action);
                int refused = AiiFacts.ActionsRefused;
                AiiFacts.Act(action, id, k => k == par ? "the_granary" : null);   // (forced: as AI Influence's Execute would call, with an invented id)
                Check(AiiFacts.ActionsRefused == refused + 1, "an invented place id is refused");
                string real = ids.FirstOrDefault(x => offers.For(action, x) != null);
                if (real != null)
                {
                    int done = AiiFacts.Pointed + AiiFacts.Marked;
                    AiiFacts.Act(action, id, k => k == par ? real : null);          // (forced, with an id from his own list)
                    Check(AiiFacts.Pointed + AiiFacts.Marked == done + 1, $"a listed place is acted on: {AiiFacts.LastAct}");
                    refused = AiiFacts.ActionsRefused;
                    AiiFacts.Act(action, id, k => k == par ? real : null);
                    Check(AiiFacts.ActionsRefused == refused + 1, "the same action from the same person at once is refused (20 s)");
                }
                else Record("  wave 1: no place in his sight here, so no listed place to act on");
            }

            {
                // the veto and the validator (forced: a reply's command list as AI Influence's ReplyReceived hands it over)
                var cmds = new List<string> { "attack:main_hero", "mod:cwe_point_way,to:the_granary", "sit_down" };
                int before = AiiFacts.Vetoed;
                AiiFacts.ReplyReceived(id, false, cmds);
                Record($"  wave 1 veto: left {string.Join(" | ", cmds)} ({AiiFacts.Vetoed - before} removed)");
                Check(!cmds.Any(c => c.Contains("the_granary")), "an action of ours with an invented id is taken out of a reply");
                Check(cmds.Contains("sit_down"), "AI Influence's own scene commands are left alone");
                if (BattleSettings.CompatAiiVeto) Check(!cmds.Contains("attack:main_hero"), "a resident's attack is taken out of a reply");
                else Check(cmds.Contains("attack:main_hero"), "with compat_aii_veto=0 AI Influence's own commands are untouched");
            }

            if (BattleSettings.CompatAiiLocalNews)
            {
                KnowledgeBehavior k = KnowledgeBehavior.Instance;
                Settlement s = LogFacts.Nearest(LivingWorld.SceneToMap(me.Position.AsVec2));
                if (k != null && s != null)
                {
                    int sent = AiiFacts.NewsOut, held = AiiFacts.NewsRefused;
                    string text = $"Test: a cart was overturned on the road by {s.Name} ({(int)CampaignTime.Now.ToHours}).";
                    // (setup: a true local fact, as our own systems add them)
                    k.Add(new Fact { Kind = FactKind.Other, Importance = Importance.Local, Truth = Truth.True, Text = text, Settlement = s.StringId, X = s.Position.ToVec2().x, Y = s.Position.ToVec2().y });
                    Record($"  wave 1 local news: sent {AiiFacts.NewsOut - sent}, refused by AI Influence {AiiFacts.NewsRefused - held}: {AiiFacts.LastNews}");
                    Check(AiiFacts.NewsOut + AiiFacts.NewsRefused == sent + held + 1, "a true local fact is handed to AI Influence as local news");
                    Check(AiiFacts.NewsOut == sent + 1, "AI Influence took it");
                    int again = AiiFacts.NewsOut + AiiFacts.NewsRefused;
                    k.Add(new Fact { Kind = FactKind.Other, Importance = Importance.Local, Truth = Truth.True, Text = text, Settlement = s.StringId, X = s.Position.ToVec2().x, Y = s.Position.ToVec2().y });
                    Check(AiiFacts.NewsOut + AiiFacts.NewsRefused == again, "the same news is not handed over twice");
                }
                else Record("  wave 1 local news: no knowledge store or settlement here; not checked");
            }
            Record($"  wave 1: {AiiFacts.Wave1Health}");
        }

        /// <summary>The ids in square brackets in a person's notes ("[village_v3] Calioc, 400 m east").</summary>
        private static List<string> BracketIds(string notes)
        {
            var ids = new List<string>();
            for (int i = notes.IndexOf('['); i >= 0; i = notes.IndexOf('[', i + 1))
            {
                int j = notes.IndexOf(']', i);
                if (j < 0) break;
                ids.Add(notes.Substring(i + 1, j - i - 1));
            }
            return ids;
        }
    }
}
