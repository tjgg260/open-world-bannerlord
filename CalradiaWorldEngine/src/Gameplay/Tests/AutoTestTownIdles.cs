using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.People;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.CampaignSystem;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// "play:town_idles" (R-94, town_idles; TOWN_IDLES.md. Run with set:town_idles=1, starting in Sargot: "livingnew town_V1 ...").
        /// Nothing is told to idle: the player walks to the town's centre and stands in the market, first at 10:00, then at 19:00 (the
        /// hour only TownIdles reads, TownIdles.TestHour). Questions answered:
        ///  1. Does our action XML merge? Every action the rules can play has a clip in the action set of every town person present
        ///     (act_cwe_idle_m_1-6 and act_cwe_dance_norse are ours, added to as_human_warrior; the rest native's).
        ///  2. Do idles begin by themselves, and run their time? Begun, finished, cut short, refused for want of a clip, by name.
        ///  3. Anything strange: someone sliding while posed, an idle of ours left on someone no idle holds after the legs.
        /// The off arm, play:town_idles_off, pins town_idles=0 for the word and must fail at "idles begin".
        /// </summary>
        /// <remarks>"play:town_idles_pb" (R-144, town_idles_pb; the companion CalradiaWorldEnginePB staged by tools/assets/pb/stage_pb.ps1)
        /// pins town_idles, town_idles_pb and pb_assets on and asks besides: 4. do our act_cwe_pb_ actions resolve in the men's town
        /// sets (the companion's XML merged and animations_2.tpac loaded)? 5. do idles with their clips begin by themselves, with none
        /// fallen back to native for a missing clip? Its off arm is play:town_idles (the same load, PB clips never drawn).</remarks>
        /// <remarks>"play:carry_loads" (R-144, carry_loads) pins carry_loads on for the same load and asks besides: 6. does every load
        /// CarryLoads can hand out have its prefab and native's carrying walk, for men and women, in this game? 7. do the town's carriers
        /// (WorkLife's carters, DistrictCrowd's) come by themselves with more than one kind of load, none kept on the rolled bed for a
        /// missing prefab or walk? Its off arm, play:carry_loads_off, holds carry_loads off: every carrier on the rolled bed.</remarks>
        private IEnumerable<float> TownIdlesWord(bool pb = false)
        {
            TownIdles idles = TownIdles.Instance;
            SettlementPeople sp = SettlementPeople.Instance;
            var given0 = new Dictionary<string, int>(CarryLoads.Given);
            int fell0 = CarryLoads.FellBack;
            if (BattleSettings.CarryLoads)
            {
                // 6. Every load's prefab and walk, both sexes (the native monster the carriers get: _settlement).
                var bad = new List<string>();
                Monster mon = TaleWorlds.Core.FaceGen.GetMonsterWithSuffix(Hero.MainHero.CharacterObject.Race, "_settlement");
                foreach (string load in CarryLoads.All)
                {
                    if (!GameEntity.PrefabExists(load)) { bad.Add(load + " (no prefab)"); continue; }
                    foreach (bool f in new[] { false, true })
                    {
                        string set = ActionSetCode.GenerateActionSetNameWithSuffix(mon, f, CarryLoads.Walk(load));
                        if (!MBGlobals.GetActionSet(set).IsValid) bad.Add(set);
                    }
                }
                Check(bad.Count == 0, $"every load has its prefab and native's walk for men and women ({CarryLoads.All.Length} loads; bad: {string.Join(", ", bad)})");
            }
            Check(BattleSettings.TownIdles, "town_idles on (set:town_idles=1)");
            Check(idles != null && sp != null, "TownIdles and SettlementPeople are running");
            if (idles == null || sp == null) yield break;
            Agent me = _world.MainAgent;
            foreach (float s in MountTrace.Dismount(me, Record)) yield return s;

            // To the town's centre on foot.
            NativeSettlementLoader loader = _world.GetMissionBehavior<NativeSettlementLoader>();
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            Settlement town = Settlement.All.Where(s => s.IsTown && !s.IsUnderSiege).OrderBy(s => (s.Position.ToVec2() - here).LengthSquared).First();
            Vec2 centre = loader != null ? loader.Centre(town.StringId) : Vec2.Invalid;
            Check(centre.IsValid, $"{town.Name}'s centre is known");
            if (!centre.IsValid) yield break;
            foreach (float w in Glide(new List<Vec2> { me.Position.AsVec2, centre }, 1.6f, () => false, 120f, 1)) yield return w;
            for (int i = 0; i < 20 && TownLife.Inside == null; i++) yield return 1f;
            Check(TownLife.Inside != null, $"inside a settlement ({TownLife.Inside?.Name?.ToString() ?? "none"})");

            // 1. Every action in every town person's set.
            SortedSet<string> acts = TownIdleRules.AllActions(pb);
            var sets = new Dictionary<string, Agent>();
            foreach (SettlementPeople.Person p in sp.People)
            {
                if (p.Agent == null || !p.Agent.IsActive()) continue;
                if (TownIdleRules.RoleOf(p.Character?.ActionSetCode, p.Location, p.Character?.Character?.IsFemale == true) == IdleRole.None) continue;
                string n = p.Agent.ActionSet.GetName();
                if (!sets.ContainsKey(n)) sets[n] = p.Agent;
            }
            var missing = new List<string>();
            int cweFound = 0;
            foreach (KeyValuePair<string, Agent> kv in sets)
            foreach (string a in acts)
            {
                var act = ActionIndexCache.Create(a);
                bool ok = act.Index >= 0 && MBActionSet.CheckActionAnimationClipExists(kv.Value.ActionSet, in act);
                if (!ok && a.StartsWith("act_cwe_pb_") && kv.Value.IsFemale) continue;   // (women never draw PB clips)
                if (!ok) missing.Add($"{a}@{kv.Key}");
                else if (a.StartsWith("act_cwe_")) cweFound++;
            }
            Record($"  sets of idle-able people here: {sets.Count} ({string.Join(", ", sets.Keys.Take(10))}); {acts.Count} actions; missing {missing.Count}: {string.Join(", ", missing.Take(12))}");
            Check(sets.Count > 0, "idle-able people in the town");
            Check(cweFound > 0, $"our actions resolve in the town's sets (act_cwe_*: {cweFound} set-action pairs; 0 = the XML did not merge)");
            Check(missing.Count == 0, $"every idle action has a clip in every town set present ({missing.Count} missing)");

            // 2 and 3. Two legs stood in the market.
            int names0 = 0;
            var seen = new HashSet<string>();
            foreach (float hour in new[] { 10f, 19f })
            {
                TownIdles.TestHour = hour;
                int b0 = idles.Begun, f0 = idles.Finished, c0 = idles.Cut, n0 = idles.NoClip;
                var by0 = new Dictionary<string, int>(idles.ByName);
                var cut0 = new Dictionary<string, int>(idles.CutBy);
                int j0 = idles.JoinedTalk, r0 = idles.Relooped;
                var not0 = new Dictionary<string, int>(idles.NotIdled);
                int slides = 0, peak = 0;
                for (int i = 0; i < 90; i++)
                {
                    yield return 1f;
                    peak = Math.Max(peak, idles.PosedNow);
                    foreach (SettlementPeople.Person p in sp.People)
                        if (p.Agent != null && p.Agent.IsActive() && TownIdles.Holds(p.Agent) && p.Agent.MovementVelocity.Length > 0.6f) slides++;
                }
                var by = idles.ByName.Where(kv => kv.Value > (by0.TryGetValue(kv.Key, out int v) ? v : 0))
                                     .Select(kv => $"{kv.Key} {kv.Value - (by0.TryGetValue(kv.Key, out int v2) ? v2 : 0)}").ToList();
                // (Only the kinds begun in this word: the instance's counts outlive a word, run 20261130_071909's off arm showed the on arm's.)
                foreach (var kv in idles.ByName) if (kv.Value > (by0.TryGetValue(kv.Key, out int v3) ? v3 : 0)) seen.Add(kv.Key);
                var why = idles.CutBy.Where(kv => kv.Value > (cut0.TryGetValue(kv.Key, out int v4) ? v4 : 0))
                                     .Select(kv => $"{kv.Key} {kv.Value - (cut0.TryGetValue(kv.Key, out int v5) ? v5 : 0)}").ToList();
                var not = idles.NotIdled.Where(kv => kv.Value > (not0.TryGetValue(kv.Key, out int v6) ? v6 : 0))
                                     .OrderByDescending(kv => kv.Value - (not0.TryGetValue(kv.Key, out int v7) ? v7 : 0))
                                     .Select(kv => $"{kv.Key} {kv.Value - (not0.TryGetValue(kv.Key, out int v8) ? v8 : 0)}").ToList();
                int begun = idles.Begun - b0;
                Record($"  {hour:F0}:00 in the market: begun {begun}, finished {idles.Finished - f0}, cut short {idles.Cut - c0} ({string.Join(", ", why)}), stands joined by a talk {idles.JoinedTalk - j0}, no clip {idles.NoClip - n0}, most at once {peak}; {string.Join(", ", by)}; sliding samples {slides}; clips put back on {idles.Relooped - r0}; not idled (person-updates) {string.Join(", ", not)}");
                Check(begun >= 3, $"idles begin by themselves at {hour:F0}:00 ({begun} in 90 s)");
                Check(idles.NoClip - n0 == 0, $"no idle refused for want of a clip at {hour:F0}:00 ({idles.NoClip - n0})");
                Check(idles.Cut - c0 <= Math.Max(2, begun / 2), $"most idles run their time at {hour:F0}:00 (cut short {idles.Cut - c0} of {begun})");
                Check(slides <= 2, $"nobody slides while posed at {hour:F0}:00 ({slides} samples over 0.6 m/s)");
                Check(peak <= TownIdleRules.MaxPosed, $"at most {TownIdleRules.MaxPosed} posed at once ({peak})");
                names0 = seen.Count;
            }
            Check(names0 >= 3, $"three or more kinds of idle seen over the two legs ({string.Join(", ", seen)})");
            if (pb)
            {
                Record($"  PB clips: idles begun with one {idles.PbBegun}, fallen back to native {idles.PbFellBack}");
                Check(idles.PbBegun >= 2, $"idles with Persistent Bannerlord's clips begin by themselves ({idles.PbBegun})");
                Check(idles.PbFellBack == 0, $"no PB plan fell back for a missing clip ({idles.PbFellBack}; >0: animations_2.tpac or the companion XML not loaded)");
            }

            // 7. The carriers that came by themselves while we stood.
            var given = CarryLoads.Given.Where(kv => kv.Value > (given0.TryGetValue(kv.Key, out int g) ? g : 0))
                                        .Select(kv => $"{kv.Key.Replace("_to_carry_", "")} {kv.Value - (given0.TryGetValue(kv.Key, out int g2) ? g2 : 0)}").ToList();
            int givenN = CarryLoads.Given.Sum(kv => kv.Value - (given0.TryGetValue(kv.Key, out int g3) ? g3 : 0));
            Record($"  carry_loads {(BattleSettings.CarryLoads ? 1 : 0)}: loads given {givenN} ({string.Join(", ", given)}), kept the rolled bed {CarryLoads.FellBack - fell0}");
            if (BattleSettings.CarryLoads)
            {
                Check(givenN >= 2, $"carriers came by themselves with a load ({givenN} in the word)");
                Check(given.Count >= 2, $"more than one kind of load ({given.Count} kinds)");
                Check(CarryLoads.FellBack - fell0 == 0, $"no carrier kept the rolled bed for a missing prefab or walk ({CarryLoads.FellBack - fell0})");
            }

            // Nothing of ours left behind.
            TownIdles.TestHour = -1f;
            yield return 30f;
            int left = 0;
            ActionIndexCache[] ours = Enumerable.Range(1, 6).Select(k => ActionIndexCache.Create("act_cwe_idle_m_" + k))
                .Concat(pb ? acts.Where(x => x.StartsWith("act_cwe_pb_")).Select(x => ActionIndexCache.Create(x)) : Enumerable.Empty<ActionIndexCache>()).ToArray();
            foreach (SettlementPeople.Person p in sp.People)
            {
                Agent a = p.Agent;
                if (a == null || !a.IsActive() || TownIdles.Holds(a)) continue;
                ActionIndexCache cur = a.GetCurrentAction(0);
                if (ours.Any(o => o == cur)) left++;
            }
            Check(left == 0, $"no idle of ours left on someone no idle holds ({left})");
            Check(WorldRunning(), "world running");
        }
    }
}
