using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Pacing;
using SandBox.Objects.AnimationPoints;
using SandBox.Objects.Usables;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>The Alive world's wave 1 tests (tools/design/ALIVE_WORLD.md 1.9, 4.14, 7.8).</summary>
    public partial class AutoTestPlay
    {
        /// <summary>"play:roadside" (alive_encounters=2, alive_incidents=1): each kind forced on the road out of the
        /// start town, built ahead on the navmesh and not in view, talked to and a choice taken by its id, with its native
        /// effect (gold, food and relation, the merchant's relation or crime, a troop); then the director by itself on a
        /// 6 km ride (native incidents are play:incidents').</summary>
        private IEnumerable<float> RoadsideTest()
        {
            Pin("alive_encounters", TurnOn("alive_encounters") == "1" ? "2" : "0");
            Happenings h = Happenings.Instance;
            if (h == null || HappeningsBehavior.Instance == null) { Fail("Happenings MISSING"); yield break; }
            Record($"  roads: {h.Roads.Count} loaded");
            Agent me = _world.MainAgent;
            foreach (float w in OnFoot()) yield return w;
            Vec2 here = me.Position.AsVec2;
            if (h.Roads.Nearest(here, 600f, out int road, out float along, out float off))
            {
                // Stand on the road, facing along it.
                Vec2 p = h.Roads.PointAt(road, along, out Vec2 heading);
                me.TeleportToPosition(Ground(p));
                me.LookDirection = new Vec3(heading.x, heading.y, 0f).NormalizedCopy();
                yield return 2f;
                Record($"  on road {road} ({h.Roads.Length(road):F0} m), {off:F0} m from the start");
            }
            else Record("  no road within 600 m: the scenes are built along the heading");

            // 1. Pilgrims: alms.
            foreach (float w in Encounter(Happenings.Kind.Pilgrims, "cwe_alive_pilgrim_alms", () => Hero.MainHero.Gold, (a, b) => b == a - 20, "gold")) yield return w;
            // 2. Refugees from a looted village: food.
            Village v = Village.All.OrderBy(x => (LivingWorld.MapToScene(x.Settlement.Position.ToVec2()) - _world.MainAgent.Position.AsVec2).LengthSquared).First();
            if (v.VillageState != Village.VillageStates.Looted) ChangeVillageStateAction.ApplyBySettingToLooted(v.Settlement, MobileParty.MainParty);
            ItemObject grain = MBObjectManager.Instance.GetObject<ItemObject>("grain");
            MobileParty.MainParty.ItemRoster.AddToCounts(grain, 10);
            Hero notable = v.Settlement.Notables.FirstOrDefault();
            int rel0 = notable != null ? (int)notable.GetRelationWithPlayer() : 0;
            foreach (float w in Encounter(Happenings.Kind.Refugees, "cwe_alive_refugee_food", () => FoodCount(), (a, b) => b == a - 3, "food")) yield return w;
            if (notable != null) Check((int)notable.GetRelationWithPlayer() > rel0, $"refugees fed: {notable.Name} of {v.Name} {rel0} -> {(int)notable.GetRelationWithPlayer()}");
            ChangeVillageStateAction.ApplyBySettingToNormal(v.Settlement);
            // 3. A broken wagon: help mend it (the 20 s at the wheel skipped once it has started).
            foreach (float w in Encounter(Happenings.Kind.BrokenWagon, "cwe_alive_wagon_help", () => RoadsideTalk.Choices, (a, b) => true, "choices", null, true)) yield return w;
            for (int i = 0; i < 6 && !RoadsideTalk.Helping; i++) yield return 0.5f;
            bool helping = RoadsideTalk.Helping;
            int c0 = RoadsideTalk.Choices;
            RoadsideTalk.FinishHelpForTest();
            Check(helping && RoadsideTalk.Choices > c0, $"the wheel mended (at the wheel {helping}): {HappeningsBehavior.Instance.Outcomes.LastOrDefault()}");
            //    ...and a second one robbed: crime.
            IFaction realm = null;
            foreach (float w in Encounter(Happenings.Kind.BrokenWagon, "cwe_alive_wagon_rob", () => (int)(h.Current?.Near?.MapFaction?.MainHeroCrimeRating ?? 0f), (a, b) => b > a, "crime", l => realm = l.Near?.MapFaction)) yield return w;
            // 4. The wounded soldier of a (recorded) battle near: tended.
            Vec2 at = _world.MainAgent.Position.AsVec2;
            HappeningsBehavior.Instance.AddBattle(new HappeningsBehavior.Battle { X = at.x, Y = at.y, Hour = CampaignTime.Now.ToHours - 5, Winner = "Looters", Loser = "Caravan of the test", LoserCulture = Hero.MainHero.Culture.StringId, Troop = Hero.MainHero.Culture.BasicTroop.StringId });
            int men0 = MobileParty.MainParty.MemberRoster.TotalManCount;
            foreach (float w in Encounter(Happenings.Kind.Wounded, "cwe_alive_wounded_tend", () => MobileParty.MainParty.MemberRoster.TotalManCount, (a, b) => true, "men")) yield return w;
            Record($"  tended: {HappeningsBehavior.Instance.Outcomes.LastOrDefault()} (men {men0} -> {MobileParty.MainParty.MemberRoster.TotalManCount})");
            h.Remove();

            // 5. The director by itself: a 6 km ride along the road (alive_encounters=2: a roll a kilometre at 0.7).
            int built0 = h.Built, inView0 = h.BuiltInView, rolls0 = h.Rolls;
            me = _world.MainAgent;
            h.ResetCooldownForTest();
            // The world's roads come in short pieces (junction to junction): the longest within 3 km, ridden back and
            // forth (the director counts the distance along it either way).
            road = -1;
            for (int r2 = 0; r2 < h.Roads.Count; r2++)
            {
                if (h.Roads.Length(r2) < 800f || (road >= 0 && h.Roads.Length(r2) <= h.Roads.Length(road))) continue;
                bool near = false;
                for (float d2 = 0; d2 < h.Roads.Length(r2) && !near; d2 += 200f) near = (h.Roads.PointAt(r2, d2, out _) - me.Position.AsVec2).Length < 3000f;
                if (near) road = r2;
            }
            if (road >= 0)
            {
                float len = h.Roads.Length(road);
                Record($"  the ride: road {road} ({len:F0} m), back and forth");
                h.Remove();
                h.ResetCooldownForTest();
                float pos = 0f;
                int dir = 1;
                // At a gallop (10 m/s): the earlier 25 m jumps every 0.6 s (42 m/s, minutes of it) grew the engine's flora
                // render list to 1 GB and its next doubling (2 GB) failed: out of memory (run 20261019_145607).
                for (float ridden = 0; ridden < 6000f && h.Built == built0; ridden += 6f)
                {
                    pos += dir * 6f;
                    if (pos > len) { pos = len; dir = -1; }
                    if (pos < 0f) { pos = 0f; dir = 1; }
                    Vec2 p = h.Roads.PointAt(road, pos, out Vec2 hd);
                    _world.MainAgent.TeleportToPosition(Ground(p));
                    _world.MainAgent.LookDirection = new Vec3(hd.x * dir, hd.y * dir, 0f).NormalizedCopy();
                    yield return 0.6f;
                }
                Check(h.Built > built0 && h.BuiltInView == inView0, $"the director on the road: {h.Rolls - rolls0} rolls, {h.Built - built0} built ({h.Current?.Kind}), {h.BuiltInView - inView0} in view");
                h.Remove();
            }
            else Record("  no road of 800 m within 3 km for the ride");

            BattleSettings.Override("alive_encounters", "0");
            yield return 1f;
            Check(h.Current == null && WorldRunning(), "switched off: no scene; world running");
        }

        /// <summary>The player on foot. Not by fading the horse (as play:people does): that leaves the player mounted on a
        /// deleted horse (HasMount, the mount inactive with no animation state), and the next native query of the mount's
        /// action -- a conversation's start -- crashed the engine (Native+0x6E217E, the horse in rcx). Instead the horse
        /// leaves the hero's equipment, the player and horse fade together, and the player is spawned again where they
        /// stood, on foot (OpenWorldPlayer.Respawn).</summary>
        private IEnumerable<float> OnFoot()
        {
            Agent me = _world.MainAgent;
            if (me == null || !me.HasMount) yield break;
            foreach (Equipment eq in new[] { Hero.MainHero.BattleEquipment, Hero.MainHero.CivilianEquipment })
            {
                if (eq == null) continue;
                eq[EquipmentIndex.Horse] = EquipmentElement.Invalid;
                eq[EquipmentIndex.HorseHarness] = EquipmentElement.Invalid;
            }
            Vec3 at = me.Position;
            Vec3 look = me.LookDirection;
            me.FadeOut(true, true);
            for (int i = 0; i < 20 && _world.MainAgent != null && _world.MainAgent.IsActive(); i++) yield return 0.25f;
            _world.GetMissionBehavior<OpenWorldPlayer>()?.Respawn();
            for (int i = 0; i < 20 && (_world.MainAgent == null || !_world.MainAgent.IsActive()); i++) yield return 0.25f;
            me = _world.MainAgent;
            if (me == null) { Fail("the player was not spawned again on foot"); yield break; }
            me.TeleportToPosition(at);
            me.LookDirection = look;
            yield return 1f;
            Log.Info($"alive test: on foot -- spawned again {Happenings.Ptr(me)}, has mount {me.HasMount}");
        }

        private static int FoodCount()
        {
            var goods = MobileParty.MainParty.ItemRoster;
            int n = 0;
            for (int i = 0; i < goods.Count; i++) if (goods.GetElementCopyAtIndex(i).EquipmentElement.Item?.IsFood == true) n += goods.GetElementCopyAtIndex(i).Amount;
            return n;
        }

        /// <summary>"play:roadside_escort" (alive_roadside_escort_walk on; roadside_escort_off holds it off): refugees forced 260 m
        /// ahead (the kind is the stage, as play:roadside does), the escort taken in a real talk, then the player walks beside them
        /// for up to 7 minutes as a player would. Asserts: they go on over the road's junctions towards their town (or reach it),
        /// never standing more than 25 s at a road's end, and the escort ends -- in town, or by the stuck rule -- so a new scene
        /// can come.</summary>
        private IEnumerable<float> RoadsideEscort()
        {
            Pin("alive_encounters", TurnOn("alive_encounters") == "1" ? "2" : "0");
            Pin("alive_roadside_escort_walk", TurnOn("alive_roadside_escort_walk"));
            Happenings h = Happenings.Instance;
            if (h == null) { Fail("Happenings MISSING"); yield break; }
            CampaignTicker.ForcedHour = 10f;
            Happenings.Live l = h.Force(Happenings.Kind.Refugees, 260f);
            if (l == null || l.Goal == null) { Fail($"refugees with a town to reach not built ({(l == null ? "none" : "no goal")})"); yield break; }
            yield return 2f;
            float start = (Happenings.ScenePosition(l.Goal) - l.At).Length;
            Record($"  refugees near {l.Near?.Name}, going to {l.Goal.Name} ({l.Goal.StringId}), {start:F0} m off");
            foreach (float w in TalkTo(l, "cwe_alive_refugee_escort")) yield return w;
            Check(l.Escort, $"the escort taken in a talk: escort {l.Escort}; \"{RoadsideTalk.LastLine}\"");
            if (!l.Escort) { CampaignTicker.ForcedHour = -1f; yield break; }
            int roads = 1, lastRoad = l.Road;
            float still = 0f, worstStill = 0f;
            Vec2 was = l.At;
            for (float t = 0f; t < 420f && l.Escort && h.Current == l; t += 1f)
            {
                Agent me = _world.MainAgent;
                Vec2 beside = l.At + (me.Position.AsVec2 - l.At).Normalized() * 6f;
                if ((me.Position.AsVec2 - beside).Length > 4f) me.TeleportToPosition(Ground(beside));
                yield return 1f;
                if (l.Road != lastRoad) { roads++; lastRoad = l.Road; }
                still = (l.At - was).Length < 0.3f && !l.Halted ? still + 1f : 0f;
                worstStill = Math.Max(worstStill, still);
                was = l.At;
            }
            float left = (Happenings.ScenePosition(l.Goal) - l.At).Length;
            Record($"  walked with them: {roads} road pieces, {start - left:F0} m nearer {l.Goal.Name} ({left:F0} m left), longest stand {worstStill:F0} s; escort {l.Escort}; outcome {HappeningsBehavior.Instance?.Outcomes.LastOrDefault()}");
            Check(roads >= 2 || left < Happenings.FromSettlement + 40f, $"they go on over the junctions towards their town ({roads} pieces)");
            Check(worstStill <= 25f, $"never long at a road's end: longest stand {worstStill:F0} s");
            Check(!l.Escort || h.Current != l, $"the escort ends within 7 minutes, so a new scene can come (escort {l.Escort})");
            CampaignTicker.ForcedHour = -1f;
        }

        /// <summary>A kind forced ahead: built (on the navmesh, not in view within 200 m), walked up to, the choice taken,
        /// and a number read before and after (gold, food, ...).</summary>
        private IEnumerable<float> Encounter(Happenings.Kind kind, string choice, Func<int> measure, Func<int, int, bool> ok, string what, Action<Happenings.Live> seen = null, bool resolvesLater = false)
        {
            Happenings h = Happenings.Instance;
            int inView0 = h.BuiltInView;
            Happenings.Live l = h.Force(kind, 260f);
            if (l == null) { Fail($"{kind}: not built"); yield break; }
            yield return 2f;
            int offMesh = 0;
            foreach (Agent a in l.People.Where(a => a.IsActive()))
            {
                var face = PathFaceRecord.NullFaceRecord;
                _world.Scene.GetNavMeshFaceIndex(ref face, a.Position + new Vec3(0f, 0f, 0.3f), true);
                if (!face.IsValid() && a.GetCurrentNavigationFaceId() < 0) offMesh++;
            }
            Check(l.People.Count > 0 && offMesh == 0 && h.BuiltInView == inView0,
                  $"{kind} built {(l.At - _world.MainAgent.Position.AsVec2).Length:F0} m ahead near {l.Near?.Name}: {l.People.Count} people, {l.Props.Count} props, {offMesh} off the navmesh, in view {h.BuiltInView - inView0}");
            seen?.Invoke(l);
            int before = measure();
            foreach (float w in TalkTo(l, choice)) yield return w;
            int after = measure();
            Check(ok(before, after) && (l.Done || resolvesLater), $"{kind}: {choice} -> {what} {before} -> {after}; \"{RoadsideTalk.LastLine}\"; outcome {(resolvesLater ? "when it is done" : HappeningsBehavior.Instance.Outcomes.LastOrDefault())}");
        }

        /// <summary>Walk up to the scene's first person, talk, and take an option by id (answering through the rest).</summary>
        private IEnumerable<float> TalkTo(Happenings.Live l, string choice)
        {
            Agent who = l.People.FirstOrDefault(a => a.IsActive() && a.IsHuman);
            if (who == null) { Fail("nobody to talk to"); yield break; }
            Agent me = _world.MainAgent;
            Vec2 to = who.Position.AsVec2 + (me.Position.AsVec2 - who.Position.AsVec2).Normalized() * 2f;
            Happenings.Instance.Halt(l);
            me.TeleportToPosition(Ground(to));
            yield return 1.5f;
            bool ready0 = Happenings.AnimationReady(who);
            for (int i = 0; i < 40 && !Happenings.AnimationReady(who); i++) yield return 0.5f;
            Record($"  [{l.Kind}] {who.Name}'s animation state: {(ready0 ? "ready" : Happenings.AnimationReady(who) ? "came after waiting" : "STILL MISSING")} ({l.People.Count(Happenings.AnimationReady)} of {l.People.Count} ready)");
            if (!Happenings.AnimationReady(who)) { Fail($"{who.Name} has no animation state: no talk (it would crash the engine)"); yield break; }
            var near = _world.Agents.Where(a => (a.Position - me.Position).Length < 30f).Select(a => $"{a.Name}{(a.IsMount ? " (mount)" : "")} {Happenings.Ptr(a)}");
            Log.Info($"roadside test: before the talk -- player {Happenings.Ptr(me)}, mount {Happenings.Ptr(me.MountAgent)} (has mount {me.HasMount}), partner {Happenings.Ptr(who)}; within 30 m: {string.Join(", ", near)}");
            if (Conversation.OpenWorldConversations.Instance == null || !Conversation.OpenWorldConversations.Instance.StartTalk(who)) { Fail($"talk with {who.Name} did not start"); yield break; }
            ConversationManager cm = Campaign.Current.ConversationManager;
            yield return 1.5f;
            bool picked = false;
            var seen = new List<string>();
            for (int step = 0; step < 20 && cm.IsConversationInProgress; step++)
            {
                List<ConversationSentenceOption> options = cm.CurOptions ?? new List<ConversationSentenceOption>();
                if (options.Count == 0) { cm.ContinueConversation(); yield return 0.7f; continue; }
                seen.AddRange(options.Select(o => o.Id));
                int pick = picked ? options.FindIndex(o => o.Id != null && (o.Id.EndsWith("_bye") || o.Id.EndsWith("_away"))) : options.FindIndex(o => o.Id == choice);
                if (pick < 0) pick = options.Count - 1;
                if (!picked && options[pick].Id == choice) { picked = true; Record($"  [{l.Kind}] {cm.CurrentSentenceText} | {string.Join(", ", options.Select(o => o.Id))} -> {choice}"); }
                cm.DoOption(pick);
                yield return 0.8f;
            }
            if (cm.IsConversationInProgress) cm.EndConversation();
            if (!picked) Fail($"{l.Kind}: option {choice} not offered ({string.Join(", ", seen.Distinct())})");
            yield return 1f;
        }

        /// <summary>"play:hallstep" (12-08, quiet_gc): at the start town, on foot, into its lord's hall (a room placed in its
        /// building: the door's step and fade) and out again, each a door fade; quiet_gc logs the fade as a quiet moment.</summary>
        private IEnumerable<float> HallStepTest()
        {
            GoHome();
            yield return 3f;
            Settlement town = Settlement.All.Where(s => s.IsTown).OrderBy(s => (LivingWorld.MapToScene(s.Position.ToVec2()) - _world.MainAgent.Position.AsVec2).LengthSquared).First();
            foreach (float w in OnFoot()) yield return w;
            // The hall's guards may turn the player away (run 20261208_200827: "no one in the lord's hall to see you"): then the
            // arena, also a room placed in its building (a door step and fade).
            string room = null;
            Interiors.EnterResult r = Interiors.EnterResult.Unavailable;
            foreach (string loc in new[] { "lordshall", "arena", "prison" })
            {
                for (int i = 0; i < 60 && !Interiors.Interiors.IsReady(town.StringId, loc); i++) yield return 1f;
                r = Interiors.Interiors.Enter(town.StringId, loc);
                Record($"  [hallstep] {loc}: {r}");
                if (r == Interiors.EnterResult.Refused || r == Interiors.EnterResult.Unavailable) continue;
                room = loc;
                break;
            }
            if (room == null) { Fail($"into a room of {town.Name}: {r}"); yield break; }
            for (int i = 0; i < 120 && !(Interiors.Interiors.IsInside && Interiors.Interiors.Current?.LocationId == room); i++) yield return 0.5f;
            if (!Interiors.Interiors.IsInside) { Fail($"into {town.Name}'s {room}: {r}"); yield break; }
            Check(true, $"into {town.Name}'s {room} ({r})");
            yield return 3f;
            Check(Interiors.Interiors.Exit(), "out by its door");
            for (int i = 0; i < 20 && Interiors.Interiors.IsInside; i++) yield return 0.5f;
            Check(!Interiors.Interiors.IsInside, "outside again");
            yield return 2f;
        }

        /// <summary>"play:tavern" (alive_tavern=1), at the start town: into its tavern pocket; the musicians' group has a
        /// play list and its musicians, and a track plays; the culture's board game is set with the native logic, view
        /// and host; seated, the host's native lines start a game, which the AI then forfeits; leaving takes it all away.</summary>
        private IEnumerable<float> TavernTest()
        {
            Pin("alive_tavern", TurnOn("alive_tavern"));
            TavernLife t = TavernLife.Instance;
            if (t == null) { Fail("TavernLife MISSING"); yield break; }
            // Back at the start town's gate (an earlier feature may have taken the player far off), its interiors loaded.
            GoHome();
            yield return 3f;
            Settlement town = Settlement.All.Where(s => s.IsTown).OrderBy(s => (LivingWorld.MapToScene(s.Position.ToVec2()) - _world.MainAgent.Position.AsVec2).LengthSquared).First();
            foreach (float w in OnFoot()) yield return w;
            for (int i = 0; i < 90 && !Interiors.Interiors.IsReady(town.StringId, "tavern"); i++) yield return 1f;
            Interiors.EnterResult r = Interiors.Interiors.Enter(town.StringId, "tavern");
            for (int i = 0; i < 120 && !(Interiors.Interiors.IsInside && Interiors.Interiors.Current?.LocationId == "tavern"); i++) yield return 0.5f;
            if (!Interiors.Interiors.IsInside) { Fail($"into {town.Name}'s tavern: {r}"); yield break; }
            yield return 3f;
            Record($"  [tavern] {t.LastReport}");
            Check(t.Group != null && t.PlayList > 0 && t.Musicians > 0, $"{town.Name}'s tavern: music group {(t.Group != null)}, {t.PlayList} tracks, {t.Musicians} musicians");
            object track = null;
            for (int i = 0; i < 24 && track == null; i++)
            {
                yield return 0.5f;
                track = t.Group?.GetType().GetField("_trackEvent", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(t.Group);
            }
            int playing = t.Group != null ? ((IEnumerable<StandingPoint>)t.Group.StandingPoints).OfType<PlayMusicPoint>().Count(p => p.HasUser) : 0;
            Check(track != null, $"a track plays ({playing} musicians at their points)");

            // The board game.
            var logic = t.BoardGame;
            Check(logic != null && t.GameHost != null, $"board game logic {(logic != null)}, host {t.GameHost?.Name}");
            if (logic != null && t.GameHost != null)
            {
                bool sat = t.SitPlayer();
                for (int i = 0; i < 10 && !SandBox.CampaignBehaviors.BoardGameCampaignBehavior.taverngamehost_player_sitting_now_on_condition(); i++) yield return 0.5f;
                bool seated = SandBox.CampaignBehaviors.BoardGameCampaignBehavior.taverngamehost_player_sitting_now_on_condition();
                Record($"  [tavern] seated {seated} (sat down {sat})");
                if (Conversation.OpenWorldConversations.Instance != null && Conversation.OpenWorldConversations.Instance.StartTalk(t.GameHost))
                {
                    ConversationManager cm = Campaign.Current.ConversationManager;
                    yield return 1.5f;
                    string[] path = { "taverngamehost_player_start_game", "taverngamehost_player_start_playing_first", "taverngamehost_player_start_playing_first_2", "taverngamehost_player_start_playing_first_3",
                                      "taverngamehost_player_start_playing_first_4", "taverngamehost_player_start_playing_first_5", "taverngamehost_player_start_playing_first_6", "taverngamehost_player_start_playing_now" };
                    for (int step = 0; step < 12 && cm.IsConversationInProgress; step++)
                    {
                        var options = cm.CurOptions ?? new List<ConversationSentenceOption>();
                        if (options.Count == 0) { cm.ContinueConversation(); yield return 0.7f; continue; }
                        Record($"  [host] {cm.CurrentSentenceText} | {string.Join(", ", options.Select(o => o.Id))}");
                        int pick = options.FindIndex(o => path.Contains(o.Id));
                        if (pick < 0) { cm.EndConversation(); break; }
                        cm.DoOption(pick);
                        yield return 0.8f;
                    }
                }
                for (int i = 0; i < 10 && !logic.IsGameInProgress; i++) yield return 0.5f;
                bool started = logic.IsGameInProgress;
                Check(started, $"a game of {logic.CurrentBoardGame} started with {t.GameHost?.Name}");
                if (started)
                {
                    logic.AIForfeitGame();
                    yield return 3f;
                    Check(!logic.IsGameInProgress, $"the host forfeits: {logic.BoardGameFinalState}");
                    for (int i = 0; i < 10 && Campaign.Current.ConversationManager.IsConversationInProgress; i++) { Campaign.Current.ConversationManager.EndConversation(); yield return 0.5f; }
                }
            }
            Interiors.Interiors.Exit();
            yield return 3f;
            Check(t.Group == null && t.BoardGame == null && !Interiors.Interiors.IsInside, "out of the tavern: music and board game taken away");
            BattleSettings.Override("alive_tavern", "0");
            Check(WorldRunning(), "world running");
        }

        /// <summary>"play:fishing" (alive_fishing=1): at the nearest port's water, a fishing point at the edge; fishing
        /// there lands 3 fish on 3 bites and misses one left too long; walking off ends it; in camp by the water, "Send men
        /// fishing" brings fish after 4 camp hours; switched off, the point goes.</summary>
        private IEnumerable<float> FishingTest()
        {
            Pin("alive_fishing", TurnOn("alive_fishing"));
            Alive.Fishing f = Alive.Fishing.Instance;
            if (f == null) { Fail("Fishing MISSING"); yield break; }
            Agent me = _world.MainAgent;
            foreach (float w in OnFoot()) yield return w;
            // Water: the nearest port, else search outward from the start.
            bool placed = f.PlaceForTest(12f);
            foreach (Settlement port in Settlement.All.Where(s => s.HasPort).OrderBy(s => (LivingWorld.MapToScene(s.Position.ToVec2()) - _world.MainAgent.Position.AsVec2).LengthSquared).Take(4))
            {
                if (placed) break;
                Vec2 pp = LivingWorld.MapToScene(port.PortPosition.ToVec2());
                for (int k = 0; k < 8 && !placed; k++)
                {
                    Vec2 probe = pp + new Vec2((float)Math.Cos(k * Math.PI / 4), (float)Math.Sin(k * Math.PI / 4)) * 40f;
                    if (f.WaterEdge(probe, 80f, out Vec2 bank, out _))
                    {
                        _world.MainAgent.TeleportToPosition(Ground(bank));
                        yield return 3f;
                        placed = f.PlaceForTest(12f);
                        Record($"  water by {port.Name}: edge at ({bank.x:F0},{bank.y:F0}), point {placed}");
                    }
                }
            }
            if (!placed) { Fail("no water's edge found"); yield break; }
            yield return 1f;
            me = _world.MainAgent;
            Check(f.Start(me), $"fishing: quality {f.LastQuality:F2} (hour {CampaignTime.Now.CurrentHourInDay:F1}, {CampaignTime.Now.GetSeasonOfYear})");
            yield return 3f;
            Record($"  the player uses the point {me.CurrentlyUsedGameObject == f.Point}");
            ItemObject fish = MBObjectManager.Instance.GetObject<ItemObject>("fish");
            int fish0 = MobileParty.MainParty.ItemRoster.GetItemNumber(fish);
            for (int i = 0; i < 3; i++)
            {
                f.BiteNow();
                yield return 0.4f;
                f.Strike();
                yield return 0.5f;
            }
            int fish1 = MobileParty.MainParty.ItemRoster.GetItemNumber(fish);
            Check(f.Caught >= 3 && fish1 == fish0 + 3, $"3 bites struck: fish {fish0} -> {fish1}");
            int missed0 = f.Missed;
            f.BiteNow();
            yield return 2.5f;
            Check(f.Missed == missed0 + 1, "a bite left too long gets away");
            // (No point with alive_fishing held off: fishing_off's run 20261108_092506 threw here, and its cwe_crash.txt said so.)
            if (f.Point != null) _world.MainAgent.TeleportToPosition(Ground(_world.MainAgent.Position.AsVec2 - f.Point.GameEntity.GetGlobalFrame().rotation.f.AsVec2 * 6f));
            yield return 1.5f;
            Check(!f.Active, "walking off ends it");

            // Camp by the water: the men fish.
            string why = CampRest.TryRest();
            yield return 2f;
            bool camp = Campaign.Current.CurrentMenuContext?.GameMenu?.StringId == CampRest.CampMenu;
            Check(camp, $"camp made by the water ({why ?? "ok"})");
            if (camp)
            {
                FishingBehavior.ToggleForTest();
                int f0 = MobileParty.MainParty.ItemRoster.GetItemNumber(fish);
                FishingBehavior.HoursForTest(4);
                int f1 = MobileParty.MainParty.ItemRoster.GetItemNumber(fish);
                Check(FishingBehavior.CampFish > 0 && f1 > f0, $"send men fishing: after 4 camp hours fish {f0} -> {f1}");
                GameMenu.ExitToLast();
                yield return 2f;
            }
            BattleSettings.Override("alive_fishing", "0");
            yield return 1.5f;
            Check(f.Point == null && !f.Active && WorldRunning(), "switched off: the fishing point gone; world running");
        }
    }
}
