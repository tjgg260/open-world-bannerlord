using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Conversation;
using CalradiaWorldEngine.Gameplay.Logic;
using CalradiaWorldEngine.Gameplay.Party;
using CalradiaWorldEngine.Gameplay.Sieges;
using CalradiaWorldEngine.Gameplay.Wilderness;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>"play:road_posts" (R-156 4c, owner R-134; wilderness on, and the world built with --watch-sight):
        /// 1. the chain by sight: BeaconChain's links agree with watch_chain_&lt;scene&gt;.tsv (owner / station / blind);
        /// 2. a seen station lit beside the player sounds its horn, and its fire reaches the owner (Reached +1); with a hostile
        ///    host and siege_alarm_news, SiegeNews sends word (Sent +1) when the owner is a fortification;
        /// 3. a blind station lights and goes no further (Reached unchanged);
        /// 4. at a toll, the guard's talk offers "talk past"; the player takes it; it comes out either way, once a day;
        /// 5. at a relay post, the ostler sells remounts and changes blown horses, through the talk the player opens.
        /// Off arm: "play:road_posts_off" pins beacon_chain_sight, beacon_chain_horn and road_post_talk to 0, and must fail at
        /// "talk past" and at the remounts.</summary>
        private IEnumerable<float> RoadPostsTest(bool on)
        {
            BattleSettings.Override("wilderness", "1");
            BattleSettings.Override("beacon_chain", "1");
            foreach (string k in new[] { "beacon_chain_sight", "beacon_chain_horn", "road_post_talk" }) BattleSettings.Override(k, on ? "1" : "0");
            var sites = WildSites.All(_world.SceneName);
            WildernessLife life = WildernessLife.Instance;
            BeaconChain chain = BeaconChain.Instance;
            Check(life != null && chain != null && sites.Count > 0, $"road posts: {sites.Count} sites, wilderness life {life != null}, beacon chain {chain != null}");
            if (life == null || chain == null || sites.Count == 0) yield break;
            chain.Rebuild();   // (the links follow beacon_chain_sight as the chain is worked out)
            Agent me = _world.MainAgent;
            Vec2 here = me.Position.AsVec2;

            // 1. the chain by sight
            string table = Path.Combine(ModulePaths.Data, $"watch_chain_{_world.SceneName}.tsv");
            Dictionary<string, string> rows = WatchChainRules.Parse(File.Exists(table) ? File.ReadAllLines(table) : new string[0]);
            int agree = 0, differ = 0;
            foreach (var kv in rows)
            {
                string link = chain.LinkOf(kv.Key);
                if (link == null) continue;
                string want = kv.Value == "owner" ? "owner" : kv.Value.Length == 0 ? "blind" : kv.Value;
                if (link == want) agree++; else { differ++; Record($"  chain: {kv.Key} is {link}, the table says {want}"); }
            }
            Check(rows.Count > 0 && (on ? differ == 0 : true), $"the chain by sight: {rows.Count} rows in {Path.GetFileName(table)}, {agree} agree, {differ} differ{(on ? "" : " (off arm)")}");

            // 2. a seen station, lit beside the player, with a hostile host if there is one
            WildSite seen = sites.Where(s => rows.TryGetValue(s.Id, out string n) && n == "owner").OrderBy(s => (s.At - here).LengthSquared).FirstOrDefault();
            if (seen != null)
            {
                me.TeleportToPosition(Ground(seen.At + new Vec2(60f, 0f)));
                yield return 3f;
                MobileParty host = MobileParty.All.FirstOrDefault(p => p.IsActive && p.LeaderHero != null && p.MapFaction != null
                                                                       && seen.Owner?.MapFaction != null && p.MapFaction.IsAtWarWith(seen.Owner.MapFaction));
                int horns0 = chain.Horns, reached0 = chain.Reached, sent0 = SiegeNews.Instance?.Sent ?? 0;
                chain.LightNow(seen.Id, host);
                for (int i = 0; i < 80 && chain.Reached == reached0; i++) yield return 1f;
                Check(chain.Horns > horns0 == on, $"{seen.Id}: a horn as it lights ({chain.Horns - horns0} heard, want {(on ? "1+" : "0")})");
                Check(chain.Reached > reached0, $"{seen.Id}: the fire reaches {seen.Owner?.Name} ({chain.LastReport})");
                if (on && host != null && seen.Owner?.IsFortification == true && SiegeNews.On)
                    Check((SiegeNews.Instance?.Sent ?? 0) > sent0, $"{seen.Owner.Name} hears of {host.Name} by the beacon ({SiegeNews.Instance?.Last})");
                else Record($"  word by the beacon not checked: host {host?.Name}, owner {seen.Owner?.Name} fortification {seen.Owner?.IsFortification}, siege news {SiegeNews.On}");
            }
            else Record("  no station sees its owner in the table");

            // 3. a blind station
            WildSite blind = sites.Where(s => rows.TryGetValue(s.Id, out string n) && n.Length == 0 && s.Owner != null).OrderBy(s => (s.At - here).LengthSquared).FirstOrDefault();
            if (blind != null && on)
            {
                int reached0 = chain.Reached;
                chain.LightNow(blind.Id);
                for (int i = 0; i < 70; i++) yield return 1f;
                Check(chain.IsLit(blind.Id) && chain.Reached == reached0, $"{blind.Id}: lit and blind, the warning goes no further ({chain.LastReport})");
            }

            ConversationManager cm = Campaign.Current.ConversationManager;
            // 4. a toll: the player talks to the guard and tries his tongue
            WildSite toll = sites.Where(s => s.Kind == "toll" && s.Owner != null).OrderBy(s => (s.At - here).LengthSquared).FirstOrDefault();
            if (toll != null)
            {
                me = _world.MainAgent;
                me.TeleportToPosition(Ground(toll.At + new Vec2(toll.Radius + 6f, 0f)));
                WildernessLife.Live l = null;
                for (int i = 0; i < 10 && (l = life.Shown.FirstOrDefault(x => x.Site == toll)) == null; i++) yield return 0.5f;
                Agent guard = l?.People.FirstOrDefault(a => a.IsActive());
                if (guard != null) StandBy(_world.MainAgent, guard);
                if (guard != null && OpenWorldConversations.Instance != null && OpenWorldConversations.Instance.StartTalk(guard))
                {
                    yield return 1.5f;
                    var ids = (cm.CurOptions ?? new List<ConversationSentenceOption>()).Select(o => o.Id).ToList();
                    Record($"  [toll] {cm.CurrentSentenceText} | options: {string.Join(", ", ids)}");
                    int talk = ids.IndexOf("cwe_wild_toll_talk");
                    Check(talk >= 0, $"{toll.Id}: the guard can be talked to (talk past offered)");
                    if (talk >= 0)
                    {
                        int won0 = WildDialogue.TollsTalked, lost0 = WildDialogue.TollTalksFailed;
                        cm.DoOption(talk);
                        yield return 1.5f;
                        Record($"  [toll] {cm.CurrentSentenceText}");
                        bool won = WildDialogue.TollsTalked > won0, lost = WildDialogue.TollTalksFailed > lost0;
                        Check(won != lost, $"{toll.Id}: talked past {won}, sent back {lost} (Charm {Hero.MainHero.GetSkillValue(DefaultSkills.Charm)}, chance {RoadPostRules.TalkChance(Hero.MainHero.GetSkillValue(DefaultSkills.Charm)):P0})");
                        var after = (cm.CurOptions ?? new List<ConversationSentenceOption>()).Select(o => o.Id).ToList();
                        Check(!after.Contains("cwe_wild_toll_talk"), $"{toll.Id}: once a day (options after: {string.Join(", ", after)})");
                    }
                    foreach (float w in DriveConversation("toll")) yield return w;
                }
                else Check(false, $"{toll.Id}: no guard to talk to ({l?.People.Count} people)");
            }
            else Record("  no toll in the sites");

            // 5. a relay post: remounts and rested horses
            WildSite relay = sites.Where(s => s.Kind == "relay_post" && s.Owner != null).OrderBy(s => (s.At - here).LengthSquared).FirstOrDefault();
            if (relay != null)
            {
                // riders without spares, and horses blown (as after an all-out ride): the party the ostler is for
                // vc16 (run 20261202_143732): the rider pick could miss and spare horses could cover every rider, so the
                // ostler rightly had nothing to sell. Make the state the check claims: riders = spare horses + 4, and log it.
                CharacterObject rider = CharacterObject.All.Where(c => c.IsMounted && !c.IsHero && c.Occupation == Occupation.Soldier)
                                        .OrderBy(c => c.Culture == Hero.MainHero.Culture ? 0 : 1).ThenBy(c => System.Math.Abs(c.Tier - 3)).FirstOrDefault();
                Check(rider != null, $"{relay.Id}: a mounted soldier to ride with ({rider?.StringId})");
                int spare = MobileParty.MainParty.ItemRoster.NumberOfMounts, riders = RidersOf(MobileParty.MainParty);
                int need = System.Math.Max(0, spare + 4 - riders);
                if (rider != null && need > 0) MobileParty.MainParty.MemberRoster.AddToCounts(rider, need);
                riders = RidersOf(MobileParty.MainParty);
                Record($"  [relay] riders {riders}, spare horses {spare}, pen {RoadPostRules.PenHorses}: remounts due {RoadPostRules.Remounts(riders, spare)}");
                if (Hero.MainHero.Gold < 5000) TaleWorlds.CampaignSystem.Actions.GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, 5000, true);
                // blown horses as after an all-out ride: seed march_paces' state for the party if it has none yet
                MarchPaces.State ms = MarchPaces.StateOf(MobileParty.MainParty, true);
                ms.Tired.Blown = 2f;
                MarchPaces.MarkDirty();
                bool blown = MarchPaces.TiredOf(MobileParty.MainParty).Blown > 0f;
                Check(blown, $"{relay.Id}: the party's horses are blown for the check");
                me = _world.MainAgent;
                me.TeleportToPosition(Ground(relay.At + new Vec2(relay.Radius + 6f, 0f)));
                WildernessLife.Live l = null;
                for (int i = 0; i < 10 && (l = life.Shown.FirstOrDefault(x => x.Site == relay)) == null; i++) yield return 0.5f;
                Agent ostler = l?.People.FirstOrDefault(a => a.IsActive());
                if (ostler != null) StandBy(_world.MainAgent, ostler);
                if (ostler != null && OpenWorldConversations.Instance != null && OpenWorldConversations.Instance.StartTalk(ostler))
                {
                    yield return 1.5f;
                    var ids = (cm.CurOptions ?? new List<ConversationSentenceOption>()).Select(o => o.Id).ToList();
                    Record($"  [relay] {cm.CurrentSentenceText} | options: {string.Join(", ", ids)}");
                    int buy = ids.IndexOf("cwe_wild_relay_remounts");
                    Check(buy >= 0, $"{relay.Id}: the ostler sells remounts");
                    if (buy >= 0)
                    {
                        int mounts0 = MobileParty.MainParty.ItemRoster.NumberOfMounts, sold0 = WildDialogue.RemountsSold;
                        cm.DoOption(buy);
                        yield return 1.5f;
                        Check(WildDialogue.RemountsSold > sold0 && MobileParty.MainParty.ItemRoster.NumberOfMounts > mounts0,
                              $"{relay.Id}: remounts {mounts0} -> {MobileParty.MainParty.ItemRoster.NumberOfMounts} ({cm.CurrentSentenceText})");
                        yield return 1.5f;
                        ids = (cm.CurOptions ?? new List<ConversationSentenceOption>()).Select(o => o.Id).ToList();
                    }
                    Check(cm.IsConversationInProgress, $"{relay.Id}: the talk is still open after the remounts");
                    int change = OptionIndex(cm, "cwe_wild_relay_change");
                    if (blown)
                    {
                        Check(change >= 0, $"{relay.Id}: the ostler changes blown horses");
                        if (change >= 0)
                        {
                            cm.DoOption(change);
                            yield return 1.5f;
                            Check(MarchPaces.TiredOf(MobileParty.MainParty).Blown <= 0f, $"{relay.Id}: rested horses ({cm.CurrentSentenceText})");
                        }
                    }
                    foreach (float w in DriveConversation("relay")) yield return w;
                }
                else Check(false, $"{relay.Id}: no ostler to talk to ({l?.People.Count} people)");
                MarchPaces.RestHorses(MobileParty.MainParty);   // the test's blown horses don't outlive it (the off arm sells no change)
            }
            else Record("  no relay post in the sites");
            yield return 2f;
            Check(WorldRunning(), "road posts: world running");
        }

        /// <summary>Stands the player 2 m in front of a person to talk to, facing them (a player walks up to talk; the
        /// conversation watchdog ends a talk whose partner is over 25 m away).</summary>
        private void StandBy(Agent me, Agent who)
        {
            if (me == null || who == null || !who.IsActive()) return;
            Vec2 f = who.GetMovementDirection();
            if (f.LengthSquared < 0.01f) f = new Vec2(1f, 0f);
            f.Normalize();
            me.TeleportToPosition(Ground(who.Position.AsVec2 + f * 2f));
            me.SetMovementDirection(-f);
        }

        /// <summary>The index of an option by its id in the live option list, or -1 when the talk is over or the option
        /// is not offered (an index read before a reply can go stale).</summary>
        private static int OptionIndex(ConversationManager cm, string id)
        {
            if (cm == null || !cm.IsConversationInProgress || cm.CurOptions == null) return -1;
            return cm.CurOptions.FindIndex(o => o.Id == id);
        }

        /// <summary>Unwounded mounted soldiers, as the ostler counts them (WildDialogue.Riders).</summary>
        private static int RidersOf(MobileParty p)
        {
            int n = 0;
            TroopRoster r = p.MemberRoster;
            for (int i = 0; i < r.Count; i++)
            {
                CharacterObject c = r.GetCharacterAtIndex(i);
                if (c != null && !c.IsHero && c.IsMounted) n += r.GetElementNumber(i) - r.GetElementWoundedNumber(i);
            }
            return n;
        }
    }
}
