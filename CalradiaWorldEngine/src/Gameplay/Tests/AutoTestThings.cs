using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Conversation;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Pacing;
using CalradiaWorldEngine.Gameplay.Roads;
using CalradiaWorldEngine.Gameplay.Survival;
using CalradiaWorldEngine.Gameplay.Wildlife;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Issues;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// Fails a test word if a step of it was forced: every method of the module named ...ForTest, Fishing.BiteNow,
    /// Happenings.Force and the native KillAgentCheat are counted while a word runs (THINGS_TO_DO_STATUS.md, "Each test must fail if
    /// the step is forced"). What a word may still do is set the stage: put the player near the place, give him men for a fight.
    /// </summary>
    internal static class ShortcutGuard
    {
        private static Harmony _h;
        private static readonly List<string> Used = new List<string>();

        public static IReadOnlyList<string> Calls => Used;

        public static void Arm()
        {
            Used.Clear();
            if (_h != null) return;
            _h = new Harmony("calradiaworldengine.shortcutguard");
            var seen = new HarmonyMethod(typeof(ShortcutGuard), nameof(Seen));
            int n = 0;
            foreach (Type t in AccessTools.GetTypesFromAssembly(typeof(ShortcutGuard).Assembly))
            {
                if (t.IsInterface || t.ContainsGenericParameters || t == typeof(ShortcutGuard)) continue;
                foreach (MethodInfo m in AccessTools.GetDeclaredMethods(t))
                {
                    if (m.IsAbstract || m.ContainsGenericParameters) continue;
                    bool shortcut = m.Name.EndsWith("ForTest") || (t == typeof(Fishing) && m.Name == nameof(Fishing.BiteNow)) || (t == typeof(Happenings) && m.Name == nameof(Happenings.Force));
                    if (!shortcut) continue;
                    try { _h.Patch(m, prefix: seen); n++; }
                    catch (Exception e) { Log.Info($"shortcut guard: {t.Name}.{m.Name}: {e.Message}"); }
                }
            }
            try { _h.Patch(AccessTools.Method(typeof(Mission), nameof(Mission.KillAgentCheat)), prefix: new HarmonyMethod(typeof(ShortcutGuard), nameof(SeenKill))); n++; }
            catch (Exception e) { Log.Info($"shortcut guard: KillAgentCheat: {e.Message}"); }
            Log.Info($"shortcut guard: {n} shortcuts watched");
        }

        private static void Seen(MethodBase __originalMethod) => Used.Add($"{__originalMethod.DeclaringType?.Name}.{__originalMethod.Name}");

        /// <summary>Native's KillAgentCheat counts only when test code calls it: the game kills with it too (the roadside's wounded man
        /// who dies of his wounds, executions, the pocket duel), and run 20261113_064420 failed things_road on "forced steps:
        /// Mission.KillAgentCheat" when the wounded soldier the rider tended died.</summary>
        private static void SeenKill(MethodBase __originalMethod)
        {
            try
            {
                // The direct caller only: the first frame past this prefix and Harmony's replacement of KillAgentCheat. (Not anything up
                // the stack: a test's talk takes the "tend him" line, and the game's own consequence inside it may kill him.)
                foreach (System.Diagnostics.StackFrame f in new System.Diagnostics.StackTrace(1, false).GetFrames() ?? new System.Diagnostics.StackFrame[0])
                {
                    MethodBase m = f.GetMethod();
                    Type t = m?.DeclaringType;
                    if (m == null || t == null || t == typeof(ShortcutGuard) || m.Name.Contains(nameof(Mission.KillAgentCheat))) continue;
                    for (Type o = t; o != null; o = o.DeclaringType)   // (an iterator's step is a nested type of the test class)
                    {
                        if (o.Name.StartsWith("AutoTest") || o.Namespace == "CalradiaWorldEngine.Gameplay.Tests")
                        {
                            Used.Add($"{__originalMethod.DeclaringType?.Name}.{__originalMethod.Name} (from {o.Name})");
                            return;
                        }
                    }
                    return;   // the game's own code called it
                }
            }
            catch (Exception) { Used.Add($"{__originalMethod.DeclaringType?.Name}.{__originalMethod.Name} (caller unknown)"); }
        }
    }

    /// <summary>
    /// The things to do, start to finish (tools/design/THINGS_TO_DO_STATUS.md, the five picks). Run with realpace, one word to a
    /// batch: "livingnew town_EN1 1 play:things_road realpace". The stage may be set (the player near the place, men for a fight),
    /// but the step itself goes the way a player's does: real keys through SimInput, real talks through the interaction hub, real
    /// arrows through the air, bites and rolls as they come. <see cref="ShortcutGuard"/> fails a word that forces one.
    /// </summary>
    public partial class AutoTestPlay
    {
        private IEnumerable<float> ThingsWord(IEnumerable<float> body)
        {
            ShortcutGuard.Arm();
            foreach (float w in body) yield return w;
            Check(ShortcutGuard.Calls.Count == 0, ShortcutGuard.Calls.Count == 0 ? "no step was forced" : $"forced steps: {string.Join(", ", ShortcutGuard.Calls.Distinct())}");
            Check(WorldRunning(), "world running");
        }

        private const float Canter = 8f;
        private int _glideLeg;

        /// <summary>The player carried over the ground along a line at a canter (as the ride tours do): the world streams and the
        /// director counts the road as for a horse.</summary>
        private IEnumerable<float> Glide(List<Vec2> line, float speed, Func<bool> stop, float maxSeconds, int fromLeg = 0)
        {
            float t = 0f, step = speed * 0.25f;
            int leg = fromLeg;
            _glideLeg = leg;
            Agent me = _world.MainAgent;
            Vec2 pos = me.Position.AsVec2;
            while (leg < line.Count && t < maxSeconds && !stop())
            {
                float left = step;
                while (left > 0f && leg < line.Count)
                {
                    float to = (line[leg] - pos).Length;
                    if (to <= left) { pos = line[leg]; left -= to; leg++; continue; }
                    pos += (line[leg] - pos).Normalized() * left;
                    left = 0f;
                }
                _glideLeg = leg;
                me = _world.MainAgent;
                if (me == null) yield break;
                me.TeleportToPosition(Ground(pos));
                if (leg < line.Count)
                {
                    Vec2 d = (line[leg] - pos).Normalized();
                    if (d.IsNonZero())
                    {
                        me.LookDirection = new Vec3(d.x, d.y, -0.05f).NormalizedCopy();
                        // The camera too, as a rider looks where he rides: the player's look follows the camera, so without this
                        // whatever looks "ahead" (the fisher's pitch, places seen from the road) looked where the camera was left
                        // (things_gather on cwe_naval_hyw, run 20261113_015007: 52 looks, no ray met water, 18 m from the bank).
                        var ms = TaleWorlds.ScreenSystem.ScreenManager.TopScreen as TaleWorlds.MountAndBlade.View.Screens.MissionScreen;
                        if (ms != null) ms.CameraBearing = new Vec3(d.x, d.y, 0f).RotationZ;
                    }
                }
                t += 0.25f;
                yield return 0.25f;
            }
        }

        /// <summary>A real talk: through the hub (what the use key does on someone), each option chosen by a test on it.</summary>
        private IEnumerable<float> RealTalk(Agent who, Func<ConversationSentenceOption, bool> want, List<string> heard, int maxSteps = 24)
        {
            ConversationManager cm = Campaign.Current.ConversationManager;
            InteractionHub hub = InteractionHub.Instance;
            if (hub == null || !hub.TryInteract(who)) { Fail($"no talk with {who.Name} (prompt {hub?.Prompt(who) ?? "none"})"); yield break; }
            yield return 1.5f;
            for (int step = 0; step < maxSteps && cm.IsConversationInProgress; step++)
            {
                List<ConversationSentenceOption> options = cm.CurOptions ?? new List<ConversationSentenceOption>();
                if (options.Count == 0)
                {
                    // (a reply that ends the talk has no options: the rumour's answer, the bard's song -- its text was never kept, so a check on what was said saw only the greeting)
                    string said = cm.CurrentSentenceText;
                    if (!string.IsNullOrWhiteSpace(said)) heard.Add(said + " | (the talk goes on without a choice)");
                    cm.ContinueConversation(); yield return 0.7f; continue;
                }
                heard.Add($"{cm.CurrentSentenceText} | {string.Join(", ", options.Select(o => $"{o.Id}: {o.Text}"))}");
                int pick = options.FindIndex(o => want(o));
                if (pick < 0) pick = options.FindIndex(o => o.Id != null && (o.Id.EndsWith("_bye") || o.Id.EndsWith("_away") || o.Id.Contains("leave")));
                if (pick < 0) pick = options.Count - 1;
                cm.DoOption(pick);
                yield return 0.8f;
            }
            if (cm.IsConversationInProgress) cm.EndConversation();
            yield return 1f;
        }

        /// <summary>Back in the saddle the way the use key does it, beside the horse first (a word may have walked off from it).</summary>
        private IEnumerable<float> Remount(Agent horse)
        {
            for (int tries = 0; tries < 3; tries++)
            {
                Agent me = Agent.Main;
                if (me == null || horse == null || !horse.IsActive() || me.HasMount) yield break;
                if ((horse.Position - me.Position).Length > 2.5f) me.TeleportToPosition(Ground(horse.Position.AsVec2 + new Vec2(1.5f, 0f)));
                yield return 1f;
                MountToggle.AtUseKey(() => { if (Agent.Main != null && !Agent.Main.HasMount) Agent.Main.Mount(horse); });
                for (int i = 0; i < 12 && Agent.Main != null && !Agent.Main.HasMount; i++) yield return 0.5f;
            }
            Record($"  back in the saddle: {Agent.Main?.HasMount}");
        }

        /// <summary>Whether a point (scene metres) is on the ground this scene has, 100 m in from its box. A full-map world: always (and a scene whose box
        /// reads under 2 km each way is taken as having no usable box). The window worlds (the valley) hold a few settlements of the map's many.</summary>
        private Func<Vec2, bool> SceneHolds()
        {
            Vec3 bbMin = new Vec3(float.MinValue, float.MinValue, 0f), bbMax = new Vec3(float.MaxValue, float.MaxValue, 0f);
            try { _world.Scene.GetBoundingBox(out bbMin, out bbMax); } catch (Exception) { }
            if (bbMax.x - bbMin.x < 2000f || bbMax.y - bbMin.y < 2000f) { bbMin = new Vec3(float.MinValue, float.MinValue, 0f); bbMax = new Vec3(float.MaxValue, float.MaxValue, 0f); }   // (no usable box: no limit, as before)
            Record($"  (the scene's box: {(bbMin.x <= -1e30f ? "none" : $"{bbMin.x:F0},{bbMin.y:F0} to {bbMax.x:F0},{bbMax.y:F0}")})");
            return p => p.x > bbMin.x + 100f && p.x < bbMax.x - 100f && p.y > bbMin.y + 100f && p.y < bbMax.y - 100f;
        }

        private List<Vec2> TownRoads(float metres)
        {
            RoadNetwork net = RoadNetwork.Current;
            var line = new List<Vec2>();
            if (net == null) return line;
            // (R-125, the valley: the road files carry every town of the whole map, but a window scene holds one, and a ride to a gate outside the window leaves
            // the ground. Gates inside the scene's box only; when the towns run out before the ride is long enough, the castles' and villages' gates go on from the
            // last one. A full-map world has the box round everything and rides town to town as before.)
            Func<Vec2, bool> Inside = SceneHolds();
            var gates = net.Nodes.Where(n => n.Settlement != null && n.Settlement.StartsWith("town_") && !n.Settlement.EndsWith("_port") && Inside(n.Pos)).ToList();
            var minor = net.Nodes.Where(n => n.Settlement != null && (n.Settlement.StartsWith("castle_") || n.Settlement.StartsWith("village_")) && !n.Settlement.EndsWith("_port") && Inside(n.Pos)).ToList();
            if (gates.Count == 0) gates = net.Nodes.Where(n => n.Settlement != null && n.Settlement.StartsWith("town_") && !n.Settlement.EndsWith("_port")).ToList();   // (none inside the box: the whole map's, as before)
            Vec2 here = _world.MainAgent.Position.AsVec2;
            RoadNetwork.Node at = gates.OrderBy(g => (g.Pos - here).LengthSquared).FirstOrDefault();
            var used = new HashSet<RoadNetwork.Node> { at };
            float length = 0f;
            while (at != null && length < metres)
            {
                RoadNetwork.Node from = at;
                RoadNetwork.Node next = gates.Where(g => !used.Contains(g)).OrderBy(g => (g.Pos - from.Pos).LengthSquared).FirstOrDefault(g => net.Route(from.Id, g.Id) != null)
                    ?? minor.Where(g => !used.Contains(g)).OrderBy(g => (g.Pos - from.Pos).LengthSquared).FirstOrDefault(g => net.Route(from.Id, g.Id) != null);
                if (next == null) break;
                List<Vec2> pts = net.RoutePoints(from.Id, net.Route(from.Id, next.Id));
                for (int i = 1; i < pts.Count; i++) length += (pts[i] - pts[i - 1]).Length;
                line.AddRange(pts);
                used.Add(next);
                at = next;
            }
            return line;
        }

        // ---------------------------------------------------------------- 1. travellers on the road

        /// <summary>"play:things_road" (with alive_roadside_hold, alive_wayside, alive_foraging_saddle and alive_fishing_saddle): 11
        /// minutes at a canter along the town roads, nothing forced. What it measures: the director's rolls and scenes and the time
        /// between things a rider is told of or shown. The first scene the director builds is met and a choice taken, by talk.
        /// Asserts: a scene came by itself, over 200 m from the player and out of view; the talk's choice has its effect and is
        /// recorded; no 3 minutes' riding without something to stop for.</summary>
        /// <summary>"play:things_roadall": things_road's ride, 14 minutes, with the director's rest between scenes cut to 90 s
        /// (alive_encounters_cooldown: its rate, not a scene forced), and EVERY scene that comes met and a choice taken, so the
        /// kinds no unforced run has met (deserters, a lost child, a duel, a funeral) can come. Asserts as things_road for each
        /// scene, and at least two kinds met.</summary>
        private IEnumerable<float> ThingsRoadAll() => ThingsRoad(true);

        private IEnumerable<float> ThingsRoad(bool every = false)
        {
            // (things_road_off holds all five off. alive_places_saddle: a shrine, ruin or lookout pointed out from the saddle is a sign like a find or a patch; vc7 run
            // 20261125_091805 had the worst gap 3.3 min over a stretch with no find, patch or pitch, and the word did not count the places a rider is told of.)
            foreach (string k in new[] { "alive_roadside_hold", "alive_wayside", "alive_foraging_saddle", "alive_foraging_sight", "alive_fishing_saddle", "alive_places_saddle" }) Pin(k, TurnOn(k));
            if (every) Pin("alive_encounters_cooldown", "90");
            Happenings h = Happenings.Instance;
            Wayside way = Wayside.Instance;
            Fishing fish = Fishing.Instance;
            if (h == null || way == null || fish == null) { Fail("a system is missing"); yield break; }
            if (every) Record($"  the director at alive_encounters {BattleSettings.AliveEncounters}, its rest cut to {BattleSettings.AliveEncountersCooldown:F0} s for this word");
            else Check(BattleSettings.AliveEncounters == 1, $"the director at its shipping setting (alive_encounters {BattleSettings.AliveEncounters}, cooldown {BattleSettings.AliveEncountersCooldown:F0} s)");
            CampaignTicker.ForcedHour = 9f;
            GoHome();
            yield return 4f;
            Agent horse = _world.MainAgent?.MountAgent;
            Record($"  mounted {horse != null}{(horse == null ? " (on foot: wayside finds and patches are told to a rider only, so their signs cannot come; run 20261107_220948 rode after play:roadside, which leaves the hero no horse)" : "")}");
            List<Vec2> line = TownRoads(Canter * (every ? 900f : 700f));
            if (line.Count < 2) { Fail("no town road to ride"); yield break; }
            Vec2 c0 = line[0];
            _world.MainAgent.TeleportToPosition(Ground(c0));
            yield return 2f;
            int built0 = h.Built, inView0 = h.BuiltInView, near0 = h.BuiltTooNear, rolls0 = h.Rolls, deferred0 = h.Deferred;
            float missOdds0 = h.MissOdds;
            float t0 = _world.CurrentTime, last = t0, worstGap = 0f, met = 0f;
            int signs = -1;
            var when = new List<string>();
            Places places = Places.Instance;
            int placesTold0 = places?.Sighted ?? 0;
            int Signs() => way.Hints + Gathering.Hints + fish.Hints + h.Built + (places?.Sighted ?? 0);
            bool sceneDone = false;
            Happenings.Live metLast = null;
            var kinds = new List<string>();
            float budget = every ? 840f : 660f;
            bool Tick()
            {
                if (signs != Signs())
                {
                    if (signs >= 0)
                    {
                        worstGap = Math.Max(worstGap, _world.CurrentTime - last);
                        when.Add($"{(_world.CurrentTime - t0 - met) / 60f:F1}");
                    }
                    signs = Signs();
                    last = _world.CurrentTime;
                }
                Happenings.Live c = h.Current;
                return c != null && !sceneDone && c != metLast && c.People.Count > 0;
            }
            _glideLeg = 0;
            while (_world.CurrentTime - t0 - met < budget && _glideLeg < line.Count)
            {
                foreach (float w in Glide(line, Canter, Tick, budget - (_world.CurrentTime - t0 - met), _glideLeg)) yield return w;
                Happenings.Live l = h.Current;
                if (l == null || sceneDone || l == metLast || l.People.Count == 0) continue;

                // The director built something: met, a choice taken by talk.
                sceneDone = !every;
                metLast = l;
                kinds.Add(l.Kind.ToString());
                int resume = _glideLeg;
                float started = _world.CurrentTime;
                Vec2 now = _world.MainAgent.Position.AsVec2;
                Record($"  [{l.Kind}] built by itself {(_world.CurrentTime - t0) / 60f:F1} min into the ride, near {l.Near?.Name}, {(l.At - now).Length:F0} m off");
                foreach (float w in MeetScene(l)) yield return w;
                foreach (float w in Remount(horse)) yield return w;
                _glideLeg = resume;
                met += _world.CurrentTime - started;
                last = _world.CurrentTime;
            }
            float ridden = (_world.CurrentTime - t0 - met) / 60f;
            Record($"  the ride: {ridden:F1} min; {h.Rolls - rolls0} rolls, {h.Built - built0} scenes, {h.Deferred - deferred0} put off; signs at min {string.Join(" ", when)}");
            Record($"  told: {way.Hints} wayside ({way.Placed} placed, {way.Dropped} dropped of {Wayside.PlanCount} planned), {Gathering.Hints} patches ({Gathering.BuiltForRider} laid for a rider), {fish.Hints} fishing ({fish.Pitches} pitches), {(places?.Sighted ?? 0) - placesTold0} places ({Places.All.Count} in the table{(places == null ? "; Places MISSING" : $"; the last: {places.LastSighted}")})");
            // (A roll a kilometre, 0.35 on a main road: six lost in a row is 7.5 % of rides and the dice are seeded by road, kilometre and day, so the same ride
            // on the same day throws the same. vc6 run 20261125_005648 lost six. Not a fault until the odds of that many losses are under 5 %; things_roadall
            // rolls more often and meets every scene that comes. The odds are in the line, and the director's "chance X, nothing" lines show each roll.)
            float lostOdds = h.MissOdds / Math.Max(1e-6f, missOdds0);
            Check(h.Built > built0 || lostOdds >= 0.05f, h.Built > built0 ? $"a scene came by itself in {ridden:F1} min ({h.Rolls - rolls0} rolls)"
                : $"no scene in {ridden:F1} min: {h.Rolls - rolls0} rolls, every one lost on the dice, which does that {lostOdds * 100f:F1} % of the time (a fault only under 5 %)");
            Check(h.BuiltTooNear == near0 && h.BuiltInView == inView0, $"no scene near or in view (under 200 m {h.BuiltTooNear - near0}, in view {h.BuiltInView - inView0})");
            Check(worstGap <= 180f, $"no 3 minutes' riding without a sign: worst {worstGap / 60f:F1} min between signs");
            Check(way.Dropped <= way.Placed / 4 + 1, $"most finds on this road have ground to stand on ({way.Placed} placed, {way.Dropped} dropped)");
            if (every) Check(kinds.Distinct().Count() >= 2, $"kinds met by themselves: {string.Join(", ", kinds)} ({kinds.Distinct().Count()} kinds in {kinds.Count} scenes)");
            CampaignTicker.ForcedHour = -1f;
        }

        private IEnumerable<float> MeetScene(Happenings.Live l)
        {
            Happenings h = Happenings.Instance;
            Agent who = l.People.FirstOrDefault(a => a.IsActive() && a.IsHuman);
            if (who == null) { Fail($"{l.Kind}: nobody to talk to"); yield break; }
            foreach (float w in Glide(new List<Vec2> { who.Position.AsVec2 + (_world.MainAgent.Position.AsVec2 - who.Position.AsVec2).Normalized() * 15f }, Canter, () => false, 180f)) yield return w;
            foreach (float w in MountTrace.Dismount(_world.MainAgent, Record)) yield return w;
            who = l.People.FirstOrDefault(a => a.IsActive() && a.IsHuman);
            if (who == null) { Fail($"{l.Kind}: gone"); yield break; }
            Agent me = _world.MainAgent;
            me.TeleportToPosition(Ground(who.Position.AsVec2 + (me.Position.AsVec2 - who.Position.AsVec2).Normalized() * 2f));
            yield return 1.5f;
            for (int i = 0; i < 40 && !Happenings.AnimationReady(who); i++) yield return 0.5f;
            int gold = Hero.MainHero.Gold, food = FoodCount(), men = MobileParty.MainParty.MemberRoster.TotalManCount;
            int outcomes = HappeningsBehavior.Instance?.Outcomes.Count ?? 0;
            string choice;
            switch (l.Kind)
            {
                case Happenings.Kind.Pilgrims: choice = "cwe_alive_pilgrim_alms"; break;
                case Happenings.Kind.Refugees: choice = food >= 3 ? "cwe_alive_refugee_food" : "cwe_alive_refugee_hire"; break;
                case Happenings.Kind.BrokenWagon: choice = "cwe_alive_wagon_help"; break;
                case Happenings.Kind.Wounded: choice = "cwe_alive_wounded_tend"; break;
                case Happenings.Kind.Deserters: choice = "cwe_alive_deserter_hire"; break;
                case Happenings.Kind.LostChild: choice = "cwe_alive_child_point"; break;
                case Happenings.Kind.Duel: choice = "cwe_alive_duel_watch"; break;
                default: choice = "cwe_alive_funeral_condole"; break;
            }
            var heard = new List<string>();
            bool chosen = false;
            foreach (float w in RealTalk(who, o => { if (chosen || o.Id != choice) return false; chosen = true; return true; }, heard)) yield return w;
            foreach (string line in heard.Take(3)) Record($"  [{l.Kind}] {line}");
            Check(chosen, $"{l.Kind}: {choice} was offered");
            for (int i = 0; i < 60 && !l.Done; i++) yield return 1f;   // (a wheel takes 20 s at it)
            int gold1 = Hero.MainHero.Gold, food1 = FoodCount(), men1 = MobileParty.MainParty.MemberRoster.TotalManCount;
            Check(l.Done && (HappeningsBehavior.Instance?.Outcomes.Count ?? 0) > outcomes, $"{l.Kind}: {choice} done; outcome {HappeningsBehavior.Instance?.Outcomes.LastOrDefault()}");
            bool effect = true;
            if (l.Kind == Happenings.Kind.Pilgrims) effect = gold1 == gold - 20;
            else if (choice == "cwe_alive_refugee_food") effect = food1 == food - 3;
            else if (choice == "cwe_alive_refugee_hire" || l.Kind == Happenings.Kind.Deserters) effect = men1 > men;
            Check(effect, $"{l.Kind}: its effect: gold {gold} -> {gold1}, food {food} -> {food1}, men {men} -> {men1}; \"{RoadsideTalk.LastLine}\"");
        }

        // ---------------------------------------------------------------- 2. hunting

        /// <summary>"play:things_hunt" (wildlife as shipped, wildlife_open_game on): into a forest at dawn; what lives there comes
        /// by itself. Deer, then boar: stalked to bowshot, real arrows flown at them (Mission.AddCustomMissile: native flight,
        /// collision and damage; they can miss and the animal can run); the kill must be by missile. At the body, the use key by
        /// SimInput; the butchering takes its seconds. Asserts: the animal is dead, meat and hides in the goods, Scouting XP.</summary>
        private IEnumerable<float> ThingsHunt()
        {
            Pin("wildlife_open_game", "1");
            WildlifeLogic w = WildlifeLogic.Instance;
            if (w == null) { Fail("WildlifeLogic MISSING"); yield break; }
            Vec2? forest = FindSpot(_world.MainAgent.Position.AsVec2, 8000f, p => WildlifeLogic.TerrainAt(p) == TerrainType.Forest && Reserves.At(p) == null && FortFar(p, 900f) && VillageFar(p, 700f));
            if (forest == null) { Fail("no wild forest within 8 km"); yield break; }
            CampaignTicker.ForcedHour = 7f;
            _world.MainAgent.TeleportToPosition(Ground(forest.Value));
            yield return 2f;
            // Down in the wild, not at the town gate (2026-11-04: three tries at Epicrotea's gate never took; at Sargot it did).
            foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;
            foreach (string species in new[] { "deer", "boar" })
            {
                // The nearest group of this kind that came by itself (groups made around the start town are kilometres off).
                Func<WildlifeLogic.Group> nearest = () => w.Groups.Where(x => x.Species == species && x.Members.Any(a => a.IsActive()))
                    .OrderBy(x => (x.Centre - _world.MainAgent.Position.AsVec2).LengthSquared).FirstOrDefault();
                WildlifeLogic.Group g = null;
                for (int i = 0; i < 90; i++)
                {
                    g = nearest();
                    if (g != null && (g.Centre - _world.MainAgent.Position.AsVec2).Length < 1500f) break;
                    yield return 1f;
                }
                if (g == null || (g.Centre - _world.MainAgent.Position.AsVec2).Length >= 1500f)
                {
                    Fail($"no {species} within 1.5 km in 90 s ({string.Join(", ", w.Groups.GroupBy(x => x.Species).Select(x => $"{x.Count()} {x.Key}"))}); moving on");
                    _world.MainAgent.TeleportToPosition(Ground(forest.Value + new Vec2(900f, 0f)));
                    continue;
                }
                Record($"  {g.Members.Count} {species} by themselves at {(g.Centre - _world.MainAgent.Position.AsVec2).Length:F0} m ({g.State})");
                int kills0 = w.Kills, hits0 = w.PlayerHits, shots = 0;
                float stalked = 0f;
                int missed = 0, resteps = 0;
                var near = new List<string>();
                while (shots < 30 && w.Kills == kills0 && stalked < 300f)
                {
                    Agent prey = g.Members.Where(a => a.IsActive()).OrderBy(a => (a.Position - _world.MainAgent.Position).LengthSquared).FirstOrDefault();
                    if (prey == null)
                    {
                        g = nearest();
                        if (g == null) break;
                        continue;
                    }
                    Agent me = _world.MainAgent;
                    Vec2 toPrey = prey.Position.AsVec2 - me.Position.AsVec2;
                    if (toPrey.Length > 35f)
                    {
                        // Up to bowshot: the stalk itself is play:hunting's; a hunter on foot closes at a run. No arrow is spent out of range.
                        Vec2 stand = prey.Position.AsVec2 - toPrey.Normalized() * 24f;
                        float t0 = _world.CurrentTime;
                        foreach (float s in Glide(new List<Vec2> { stand }, 12f, () => false, 20f)) yield return s;
                        stalked += Math.Max(1f, _world.CurrentTime - t0);
                        continue;
                    }
                    if (missed >= 3)
                    {
                        // Three misses in a row from one spot (20261105_121310: 30 arrows at the boar from 20 m, none hit -- the
                        // line blocked, by the slope or a trunk): round 60 degrees and in to 12 m, then shoot again.
                        Vec2 back = (me.Position.AsVec2 - prey.Position.AsVec2).Normalized();
                        float a60 = (float)(Math.PI / 3.0 * (resteps % 2 == 0 ? 1 : -1));
                        Vec2 side = new Vec2(back.x * (float)Math.Cos(a60) - back.y * (float)Math.Sin(a60), back.x * (float)Math.Sin(a60) + back.y * (float)Math.Cos(a60));
                        float t1 = _world.CurrentTime;
                        foreach (float s in Glide(new List<Vec2> { prey.Position.AsVec2 + side * 12f }, 12f, () => false, 10f)) yield return s;
                        stalked += Math.Max(1f, _world.CurrentTime - t1);
                        missed = 0;
                        resteps++;
                        continue;
                    }
                    float range = (prey.Position - me.Position).Length;
                    int h = w.PlayerHits;
                    AimedArrow(me, prey, 1.0f);   // (led and held over for the drop: the old straight aim struck the turf in front of every animal past ~10 m)
                    shots++;
                    yield return 1.2f;
                    missed = w.PlayerHits > h ? 0 : missed + 1;
                    if (near.Count < 8) near.Add($"{range:F0} m{(w.PlayerHits > h ? " hit" : "")}");
                }
                string killed = w.Kills > kills0 ? w.LastKill : "no kill";   // (LastKill is the last of any word: an earlier word's wolf, vc6 run 20261125_014037)
                Record($"  {shots} arrows ({string.Join(", ", near)}{(shots > near.Count ? ", ..." : "")}); hits {w.PlayerHits - hits0}{(w.PlayerHits > hits0 ? $" ({w.LastHit})" : "")}; stalked {stalked:F0} s");
                Check(w.Kills > kills0 && w.LastKill.Contains(" with a "), $"{species}: killed with an arrow in the air after {shots} arrows, {w.PlayerHits - hits0} hits: {killed}");
                if (w.Kills == kills0) continue;

                // At the body, the use key.
                Vec3? body = w.NearestCarcass(_world.MainAgent.Position, 250f);
                if (body == null) { Fail($"{species}: no carcass"); continue; }
                foreach (float s in Glide(new List<Vec2> { body.Value.AsVec2 + new Vec2(1.2f, 0f) }, 6f, () => false, 40f)) yield return s;
                yield return 1.5f;
                int meat0 = MobileParty.MainParty.ItemRoster.GetItemNumber(DefaultItems.Meat), hides0 = MobileParty.MainParty.ItemRoster.GetItemNumber(DefaultItems.Hides);
                float scout0 = Hero.MainHero.HeroDeveloper.GetSkillXp(DefaultSkills.Scouting), bow0 = Hero.MainHero.HeroDeveloper.GetSkillXp(DefaultSkills.Bow);
                int butchered0 = w.Butchered;
                SimInput sim = SimInput.Install();
                sim.Gamepad = false;
                sim.KeyboardMouse = true;
                // (vc8 run 20261126_211845: a deer's key did nothing, "" after 10 s, while the boar's and the wolf's in the same run worked. A rider whose key did nothing
                // presses it again; the first press's state is recorded either way, and the check says how many presses it took.)
                // (Review 11-26, medieval-research: a first press that did nothing with the body in reach and the hub's focus on something else is what a
                // player meets -- the key goes to the hub, not the body -- so it FAILS the word, whatever the second press does.)
                int presses = 0;
                bool firstStolen = false;
                string firstState = null;
                for (int attempt = 0; attempt < 2 && w.Butchered == butchered0; attempt++)
                {
                    Agent butcher = _world.MainAgent;
                    bool inReach = butcher != null && w.NearestCarcass(butcher.Position, WildlifeLogic.ButcherReach) != null;
                    string focus = InteractionHub.Instance?.Focused?.GetType().Name;
                    sim.Press(Bound(Combat, 13, false), 2);
                    presses++;
                    for (int i = 0; i < 10 && w.Butchered == butchered0; i++) yield return 0.5f;
                    if (w.Butchered != butchered0) break;
                    string state = w.ButcherState(_world.MainAgent);
                    Record($"  (the use key at the {species}'s body, press {presses} did nothing: {state}; at the press, the body in reach {inReach}, the hub's focus {focus ?? "none"})");
                    if (presses == 1) { firstStolen = inReach && focus != null; firstState = $"in reach, the hub's focus on {focus}: {state}"; }
                }
                if (firstStolen) Fail($"{species}: the first press of the use key at the body did nothing ({firstState})");
                int meat1 = MobileParty.MainParty.ItemRoster.GetItemNumber(DefaultItems.Meat), hides1 = MobileParty.MainParty.ItemRoster.GetItemNumber(DefaultItems.Hides);
                float scout1 = Hero.MainHero.HeroDeveloper.GetSkillXp(DefaultSkills.Scouting), bow1 = Hero.MainHero.HeroDeveloper.GetSkillXp(DefaultSkills.Bow);
                bool learnsBow = Hero.MainHero.HeroDeveloper.GetFocusFactor(DefaultSkills.Bow) > 0f;   // (an arrow's kill: the butchering gives Bow XP)
                Check(w.Butchered > butchered0 && meat1 > meat0 && hides1 >= hides0 && scout1 >= scout0 && (!learnsBow || bow1 > bow0),
                      $"{species}: butchered by the use key ({presses} press{(presses == 1 ? "" : "es")}): \"{w.LastButcher}\"; meat {meat0} -> {meat1}, hides {hides0} -> {hides1}, Scouting xp {scout0:F0} -> {scout1:F0}, Bow xp {bow0:F0} -> {bow1:F0}");
            }
            CampaignTicker.ForcedHour = -1f;
        }

        // ---------------------------------------------------------------- 3. odd jobs from the board

        /// <summary>"play:things_jobs": the nearest towns' notice boards read through their prompt (the town's own board, placed by
        /// itself on coming to the gate), until one offers a courier's job that came up by itself; its giver found in the town and
        /// the job taken in a talk (native's issue lines, "I'll do it"); the receiver found in his town and the letter handed over
        /// in a talk. Asserts: the quest finished and the gold paid.</summary>
        private IEnumerable<float> ThingsJobs()
        {
            NoticeBoards nb = NoticeBoards.Instance;
            InteractionHub hub = InteractionHub.Instance;
            if (nb == null || hub == null) { Fail("a system is missing"); yield break; }
            foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;
            Vec2 here = _world.MainAgent.Position.AsVec2;
            CampaignTicker.ForcedHour = 10f;
            // What has come up by itself over the whole map (the census says how often each kind is met), and the towns whose board
            // carries a courier's letter first, nearest first: walking to them is setting the stage; the board, the talk and the
            // delivery stay the player's. (Run 20261112_234926: none in the 8 nearest towns, so the word never got past the boards.)
            var ours = Campaign.Current.IssueManager.Issues.Values.Where(i => i is JobIssueBase && !i.IsSolvingWithQuest).GroupBy(i => i.GetType().Name).Select(g => $"{g.Count()} {g.Key}");
            Record($"  our jobs on offer over the map: {string.Join(", ", ours)}");
            // (R-125, the valley window: only the towns this scene holds can be walked to; a gate outside it is void, and so is the receiver's town.)
            Func<Vec2, bool> holds = SceneHolds();
            var peace = Settlement.All.Where(s => s.IsTown && s.MapFaction != null && !s.MapFaction.IsAtWarWith(Hero.MainHero.MapFaction) && holds(LivingWorld.MapToScene(s.GatePosition.ToVec2()))).ToList();
            Record($"  towns this scene holds: {(peace.Count > 0 ? string.Join(", ", peace.Select(s => s.Name.ToString())) : "none")}");
            if (peace.Count == 0) { Fail("no town inside this scene to read a board in (a window world: run this word on a full-map world)"); yield break; }
            var withLetter = peace.Where(s => Campaign.Current.IssueManager.Issues.Values.Any(i => i is CourierJobIssue && !i.IsSolvingWithQuest && i.IssueOwner?.CurrentSettlement == s))
                .OrderBy(s => (LivingWorld.MapToScene(s.Position.ToVec2()) - here).LengthSquared).Take(3).ToList();
            var towns = withLetter.Concat(peace.Where(s => !withLetter.Contains(s)).OrderBy(s => (LivingWorld.MapToScene(s.Position.ToVec2()) - here).LengthSquared)).Take(8).ToList();
            Record($"  towns with a courier's letter on the board: {(withLetter.Count > 0 ? string.Join(", ", withLetter.Select(s => s.Name)) : "none on the whole map")}");
            IssueBase courier = null;
            Settlement at = null;
            var census = new List<string>();
            foreach (Settlement town in towns)
            {
                _world.MainAgent.TeleportToPosition(Ground(LivingWorld.MapToScene(town.GatePosition.ToVec2())));
                for (int i = 0; i < 30 && !(nb.Point != null && nb.Town == town); i++) yield return 1f;
                if (nb.Point == null || nb.Town != town) { census.Add($"{town.Name}: no board"); continue; }
                _world.MainAgent.TeleportToPosition(nb.Point.GameEntity.GlobalPosition + new Vec3(0.8f, 0f, 0.2f));
                yield return 1f;
                string prompt = hub.Prompt(nb.Point);
                Check(prompt != null, $"{town.Name}: the board's prompt: {prompt}");
                hub.TryInteract(nb.Point);
                yield return 1.5f;
                InformationManager.HideInquiry();
                List<IssueBase> notices = NoticeBoards.Notices(town);
                census.Add($"{town.Name}: {notices.Count} notices ({string.Join(", ", notices.Select(n => n.GetType().Name).Distinct())})");
                courier = notices.FirstOrDefault(n => n is CourierJobIssue && n.IssueOwner?.CurrentSettlement == town);
                if (courier == null) continue;
                at = town;
                nb.Choose(courier);   // (what picking it on the inquiry calls)
                Record($"  chosen: {nb.LastChosen}");
                break;
            }
            foreach (string c in census) Record($"  {c}");
            if (courier == null) { Fail($"no courier's job had come up in {towns.Count} towns"); yield break; }

            // The giver, in his town, in a talk.
            Hero giver = courier.IssueOwner;
            int gold0 = Hero.MainHero.Gold;
            Agent him = null;
            foreach (float s in FindPerson(giver, at, a => him = a)) yield return s;
            if (him == null) { Fail($"{giver.Name} can't be found in {at.Name}'s streets"); yield break; }
            var heard = new List<string>();
            foreach (float s in RealTalk(him, o => o.Id != null && o.Id.Contains("issue") && !o.Id.Contains("reject") && !o.Id.Contains("alternative") && !o.Id.Contains("lord"), heard)) yield return s;
            foreach (string line in heard.Take(6)) Record($"  [{giver.Name}] {line}");
            CourierJobQuest q = Campaign.Current.QuestManager.Quests.OfType<CourierJobQuest>().FirstOrDefault(x => x.IsOngoing && x.QuestGiver == giver);
            Check(q != null, $"the job taken in a talk with {giver.Name}: {q?.Title}");
            if (q == null) yield break;

            // The letter delivered.
            Hero target = q.Target;
            Settlement there = target.CurrentSettlement ?? target.HomeSettlement;
            if (there != null && !holds(LivingWorld.MapToScene(there.GatePosition.ToVec2()))) { Fail($"the letter goes to {target.Name} in {there.Name}, outside this scene (a window world: run this word on a full-map world)"); yield break; }
            Agent them = null;
            foreach (float s in FindPerson(target, there, a => them = a)) yield return s;
            if (them == null) { Fail($"{target.Name} can't be found in {there?.Name}'s streets"); yield break; }
            heard.Clear();
            foreach (float s in RealTalk(them, o => o.Text != null && o.Text.ToString().StartsWith("I carry a letter") && !o.Text.ToString().Contains("You read it"), heard)) yield return s;
            foreach (string line in heard.Take(4)) Record($"  [{target.Name}] {line}");
            Check(q.IsFinalized && Hero.MainHero.Gold > gold0, $"the letter delivered to {target.Name} in {there?.Name}: finished {q.IsFinalized}; gold {gold0} -> {Hero.MainHero.Gold}; {JobsLog.Last}");
            CampaignTicker.ForcedHour = -1f;
        }

        /// <summary>A hero's own agent in a settlement's streets: the player walks the town (stands at its middle) up to a minute.
        /// Its middle is its visit area's (SettlementPresence.CentreOf), where walking in starts the visit that brings its people out: the map position
        /// of Usanc lay ~70 m from it, outside the village's 65 m circle, so the visit never began and its notable never came (things_worldquest, vc9 L1
        /// 20261127_074415: "not among 79 people near Usanc", no "settlements: entered" line).</summary>
        private IEnumerable<float> FindPerson(Hero hero, Settlement s, Action<Agent> found)
        {
            if (s == null) yield break;
            _world.MainAgent.TeleportToPosition(Ground(LivingWorld.MapToScene(s.GatePosition.ToVec2())));
            yield return 3f;
            Vec2 middle = Settlements.SettlementPresence.CentreOf(s) ?? LivingWorld.MapToScene(s.Position.ToVec2());
            _world.MainAgent.TeleportToPosition(Ground(middle));
            for (int i = 0; i < 60; i++)
            {
                Agent a = _world.Agents.FirstOrDefault(x => x.IsActive() && x.Character == hero.CharacterObject);
                if (a != null)
                {
                    _world.MainAgent.TeleportToPosition(Ground(a.Position.AsVec2 + new Vec2(1.5f, 0f)));
                    yield return 1.5f;
                    found(a);
                    yield break;
                }
                yield return 1f;
            }
            Settlement inside = Settlements.SettlementPresence.Instance?.Inside;
            Record($"  {hero.Name}: not among {_world.Agents.Count(x => x.IsHuman)} people near {s.Name} (the visit: {(inside == s ? "on" : $"NOT begun, in {inside?.Name?.ToString() ?? "none"}")}; " +
                   $"{(_world.MainAgent.Position.AsVec2 - middle).Length:F0} m from its middle; his own settlement {hero.CurrentSettlement?.Name?.ToString() ?? "none"})");
        }

        /// <summary>"play:things_camp_ride_off" (camp_waits_for_column held off): things_camp with a plain ride-in -- no jumps, no wait for the column -- and the men
        /// must be with the player (three in four within 60 m) inside 60 s of the fight's start; the old off arm, failing at the shipping settings in batches 3-5.</summary>
        private IEnumerable<float> ThingsCampRide()
        {
            foreach (float s in new Hideouts.AutoTestHideout(_world, Check, Record).RunThings(plainRide: true)) yield return s;
        }

        /// <summary>"play:things_camp_hold" (40 men) and "play:things_camp_hold_start" (the new game's party): camp_waits_for_column on, the player mortal, one
        /// named camp (hideout:&lt;id&gt;); their _off arms hold it off. AutoTestHideout.RunCampHold; shared notes roadmap/CAMP_FIGHT_PLAN.md.</summary>
        private IEnumerable<float> ThingsCampHold(bool start)
        {
            Pin("camp_waits_for_column", TurnOn("camp_waits_for_column"));
            foreach (float s in new Hideouts.AutoTestHideout(_world, Check, Record).RunCampHold(start)) yield return s;
        }

        /// <summary>"play:things_camp_stall" (fight_stall_men_clock; its off arm is things_camp_ride_off): the same plain ride-in with column_hurries_to_fight held
        /// off, so the men may lag as they did in vc8 20261126_205141 -- and the fight must still end by itself and the camp be cleared, the stall rule walking the
        /// men in while the camp strikes the player. No join check (the hurry is not on); the record says whether the close-in came.</summary>
        private IEnumerable<float> ThingsCampStall()
        {
            Pin("fight_stall_men_clock", TurnOn("fight_stall_men_clock"));
            foreach (float s in new Hideouts.AutoTestHideout(_world, Check, Record).RunThings(plainRide: true, joinCheck: false)) yield return s;
        }

        /// <summary>"play:things_camp_posts" (hideout_posts_roll; its off arm is things_camp, whose record says "the camp's posts 0 men"): things_camp as it is, and
        /// a few seconds into the raid the camp's melee men hold the passes and its archers the raised spots -- more than nobody, from the men the fight took --
        /// and the raid is still won and the camp cleared with the posts held.</summary>
        private IEnumerable<float> ThingsCampPosts()
        {
            Pin("hideout_posts_roll", TurnOn("hideout_posts_roll"));
            foreach (float s in new Hideouts.AutoTestHideout(_world, Check, Record).RunThings(postsCheck: true)) yield return s;
        }

        // ---------------------------------------------------------------- 5. herbs, fishing, wayside finds

        /// <summary>"play:things_gather" (alive_foraging_saddle, alive_fishing_saddle, alive_wayside on): from the saddle, a ride
        /// over open country until a patch is laid and the rider told of it; down, walked to, the use key by SimInput. A ride to
        /// water until a pitch shows; down at the bank, "Fish" through its prompt, a bite waited for as it comes, the key in time.
        /// A ride up a road until a find is told of; down, the use key. Asserts: food or a poultice and XP, a fish in the goods, the
        /// find's reward.</summary>
        private IEnumerable<float> ThingsGather()
        {
            foreach (string k in new[] { "alive_foraging_saddle", "alive_foraging_sight", "alive_fishing_saddle", "alive_wayside", "alive_fishing_strike_key" }) Pin(k, TurnOn(k));   // (things_gather_off holds all five off)
            Gathering g = _world.GetMissionBehavior<Gathering>();
            Fishing f = Fishing.Instance;
            Wayside way = Wayside.Instance;
            InteractionHub hub = InteractionHub.Instance;
            if (g == null || f == null || way == null || hub == null) { Fail("a system is missing"); yield break; }
            CampaignTicker.ForcedHour = 9f;
            SimInput sim = SimInput.Install();
            sim.Gamepad = false;
            sim.KeyboardMouse = true;
            InputKey use = Bound(Combat, 13, false);
            GoHome();
            yield return 4f;
            Agent horse = _world.MainAgent?.MountAgent;
            Check(horse != null, "the player starts in the saddle");

            // Herbs.
            Vec2 here = _world.MainAgent.Position.AsVec2;
            Vec2? open = FindSpot(here, 6000f, p => { TerrainType t = WildlifeLogic.TerrainAt(p); return (t == TerrainType.Plain || t == TerrainType.Forest || t == TerrainType.Steppe) && FortFar(p, 900f) && VillageFar(p, 500f); });
            if (open == null) { Fail("no open country within 6 km"); yield break; }
            _world.MainAgent.TeleportToPosition(Ground(open.Value));
            yield return 3f;
            int hints0 = Gathering.Hints, gathered0 = Gathering.Gatherings;
            Vec3? patch = null;
            // (vc6 run 20261125_005648: the ride stopped at the first patch within reach, and that was 38 s after things_road's last "wild greens": the director
            // lets no kind speak straight after itself within MeetingRules.SameKind (240 s), so the patch was held back and "told 0". That is its rule, a player's
            // too; the ride goes on to the first patch he IS told of, and has the 240 s and the gap besides: 420 s in all.
            // vc7 run 20261125_091805: 417 s along this spiral, 17 patches laid for the rider, none told: a patch is laid 80-125 m off anywhere round him and was told of
            // only within 14 m, so a straight ride met one about once in nine. That is the game's fault, not the word's (Relay 11-25): alive_foraging_sight, pinned
            // for this word, tells him of one from 40 m. The ride stays a plain one: nothing is steered at a patch; he rides up to it only AFTER he is told.)
            int heldBack0 = MeetingDirector.Instance?.HeldBack ?? 0;
            var line = new List<Vec2>();
            for (int i = 1; i < 30; i++) line.Add(open.Value + new Vec2((float)Math.Cos(i * 0.9f), (float)Math.Sin(i * 0.9f)) * (i * 60f));
            float rode = 0f;
            foreach (float s in Glide(line, Canter, () => Gathering.Hints > hints0, 420f))
            {
                rode += s;
                yield return s;
            }
            yield return 1.5f;
            bool toldOfPatch = Gathering.Hints > hints0;
            patch = toldOfPatch ? g.NearestPatch(Gathering.LastHintAt, 3f) : null;
            float toldAt = toldOfPatch ? (_world.MainAgent.Position.AsVec2 - Gathering.LastHintAt).Length : -1f;
            int heldBack = (MeetingDirector.Instance?.HeldBack ?? 0) - heldBack0;
            Check(patch != null && toldOfPatch && Gathering.BuiltForRider > 0, $"a rider sees a patch and is told, {toldAt:F0} m off: \"{Gathering.LastHint}\" ({Gathering.SightHints} of {Gathering.Hints - hints0} from sight range, " +
                  $"{Gathering.SightBlocked} sightings hidden by the ground; {Gathering.BuiltForRider} laid for a rider; rode {rode:F0} s; {heldBack} questions the director held back; the last kind told: {MeetingDirector.Instance?.LastTold})");
            if (patch != null)
            {
                foreach (float s in ThingsShots.Take("herbs_from_saddle", patch.Value.AsVec2, Record)) yield return s;
                // Up to it in the saddle, as a rider does who has been told, and down beside it.
                foreach (float s in Glide(new List<Vec2> { patch.Value.AsVec2 + new Vec2(4f, 0f) }, Canter, () => false, 30f)) yield return s;
                foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;
                foreach (float s in Glide(new List<Vec2> { patch.Value.AsVec2 + new Vec2(1f, 0f) }, 2f, () => false, 25f)) yield return s;
                yield return 1.5f;
                int food0 = FoodCount();
                float scout0 = Hero.MainHero.HeroDeveloper.GetSkillXp(DefaultSkills.Scouting);
                Record($"  at the patch, before the key ({use}): {g.TestState(_world.MainAgent)}");
                int gatherSound0 = Audio.ActionSounds.Of("gather");
                sim.Press(use, 2);
                for (int i = 0; i < 10 && Gathering.Gatherings == gathered0; i++) yield return 0.5f;
                if (Gathering.Gatherings == gathered0) Record($"  nothing gathered: {g.TestState(_world.MainAgent)}");
                else SoundCheck("gathering rustles the bush", Audio.ActionSounds.Of("gather") - gatherSound0);
                Check(Gathering.Gatherings > gathered0 && (FoodCount() > food0 || Gathering.LastGathered.Contains("herbs") || Gathering.LastGathered.Contains("poultice")), $"gathered by the use key: \"{Gathering.LastGathered}\"; food {food0} -> {FoodCount()}");
                Check(Hero.MainHero.HeroDeveloper.GetSkillXp(DefaultSkills.Scouting) > scout0, $"Scouting xp {scout0:F0} -> {Hero.MainHero.HeroDeveloper.GetSkillXp(DefaultSkills.Scouting):F0}");
                foreach (float s in Remount(horse)) yield return s;
            }

            // Fishing.
            Vec2 bankProbe = _world.MainAgent.Position.AsVec2;
            Vec2? nearWater = FindSpot(bankProbe, 6000f, p => f.WaterWithin(p, 60f) && f.WaterEdge(p, 24f, out _, out _));
            if (nearWater == null) { Fail("no water within 6 km"); }
            else
            {
                f.WaterEdge(nearWater.Value, 24f, out Vec2 bank, out Vec2 toWater);
                // Settled in the saddle first: Remount returns as the mount begins, and run 20261108_154613 teleported the rider 1.7 km
                // mid-mount (the mount ended 1.5 s after) and no pitch came on the ride to the sea. A hail is let pass first, too.
                for (int i = 0; i < 24 && _world.MainAgent != null && (!_world.MainAgent.HasMount || _world.MainAgent.GetCurrentAction(0).GetName() != "act_none"); i++) yield return 0.25f;
                foreach (float s in Settle()) yield return s;
                int pitches0 = f.Pitches, fh0 = f.Hints;
                Vec2 away = bank - toWater * 400f;
                _world.MainAgent.TeleportToPosition(Ground(away));
                yield return 3f;
                Vec2 stopShort = bank - toWater * 18f;
                foreach (float s in Glide(new List<Vec2> { stopShort }, Canter, () => false, 60f)) yield return s;
                yield return 5f;
                Agent rider = _world.MainAgent;
                Check(f.Pitches > pitches0, $"a rider sees a fisher's pitch by the water ahead: {f.LastPitch} (pitches {f.Pitches - pitches0}, told {f.Hints - fh0}; " +
                      $"{(rider?.HasMount == true ? "mounted" : "ON FOOT")}, {(rider != null ? (rider.Position.AsVec2 - bank).Length.ToString("F0") : "?")} m from the bank; {f.SaddleReport()})");
                if (f.Pitches > pitches0) foreach (float s in ThingsShots.Take("fishing_pitch", ThingsShots.Parse(f.LastPitch), Record)) yield return s;
                foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;
                foreach (float s in Glide(new List<Vec2> { bank - toWater * 3f }, 2f, () => false, 15f)) yield return s;
                for (int i = 0; i < 8 && f.Point == null; i++) yield return 0.5f;
                Check(f.Point != null, "on foot at the bank: the fishing point");
                if (f.Point != null)
                {
                    ItemObject fish = MBObjectManager.Instance.GetObject<ItemObject>("fish");
                    int fish0 = MobileParty.MainParty.ItemRoster.GetItemNumber(fish), caught0 = f.Caught;
                    string prompt = hub.Prompt(f.Point);
                    Check(prompt != null && hub.TryInteract(f.Point), $"fishing through its prompt: {prompt}");
                    float waited = 0f;
                    // alive_fishing_strike_key: the strike by a pad's use button, in pad mode (0.1 read the keyboard's F only).
                    bool pad = BattleSettings.AliveFishingStrikeKey || HeldOff.Contains("alive_fishing_strike_key");
                    InputKey strikeKey = pad ? Bound(Combat, 13, true) : InputKey.F;
                    if (pad) { sim.Gamepad = true; sim.KeyboardMouse = false; }
                    for (int i = 0; i < 900 && f.Caught == caught0 && f.Active; i++)
                    {
                        if (f.Biting) sim.Press(strikeKey, 2);
                        yield return 0.1f;
                        waited += 0.1f;
                    }
                    if (pad) { sim.Gamepad = false; sim.KeyboardMouse = true; }
                    Check(f.Caught > caught0 && MobileParty.MainParty.ItemRoster.GetItemNumber(fish) == fish0 + (f.Caught - caught0), $"a fish landed by {(pad ? $"a pad's use button ({strikeKey})" : "the key")} on a bite as it came, after {waited:F0} s: fish {fish0} -> {MobileParty.MainParty.ItemRoster.GetItemNumber(fish)}");
                    Vec2 off = _world.MainAgent.Position.AsVec2 - toWater * 7f;
                    _world.MainAgent.TeleportToPosition(Ground(off));
                    yield return 2f;
                    Check(!f.Active, "walking off ends it");
                }
                foreach (float s in Remount(horse)) yield return s;
            }

            // A wayside find.
            List<Vec2> road = TownRoads(Canter * 380f);
            if (road.Count < 2) { Fail("no road"); }
            else
            {
                _world.MainAgent.TeleportToPosition(Ground(road[0]));
                yield return 3f;
                int told0 = way.Hints, used0 = way.Used;
                Wayside.Find told = null;
                // (vc8 run 20261126_211845: the first find told of was a land place, lp_cottage_103, a tale's: its key starts the tale's person, not Wayside.Use, so "used" never
                // counted. This word is for the plain finds (a cart, a camp, berries, a shrine); the land's tales are things_land's and things_tales'. 360 s: a ride past
                // the land's places goes on to a plain find.)
                foreach (float s in Glide(road, Canter, () => (told = way.Shown.FirstOrDefault(x => x.Hinted && x.Land == null)) != null && way.Hints > told0, 360f)) yield return s;
                Check(told != null, $"a rider told of a find: {told?.Id} ({told?.Kind}); {way.Placed} placed, {way.Dropped} dropped of {Wayside.PlanCount}");
                if (told != null)
                {
                    foreach (float s in ThingsShots.Take("wayside_" + told.Kind, told.At.AsVec2, Record)) yield return s;
                    foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;
                    int gold0 = Hero.MainHero.Gold, food0 = FoodCount();
                    float morale0 = MobileParty.MainParty.RecentEventsMorale;
                    // Twice at most: a lord's hail at the bush (run 20261108_094910: Romund's party met the player there, and the
                    // find takes no key in a conversation) is waited out or played through first, then the find walked to again.
                    for (int attempt = 0; attempt < 2 && way.Used == used0; attempt++)
                    {
                        foreach (float s in Settle()) yield return s;
                        foreach (float s in Glide(new List<Vec2> { told.At.AsVec2 + new Vec2(1.2f, 0f) }, 3f, () => false, 25f)) yield return s;
                        yield return 2f;
                        if (Busy() != null) { Record($"  (at the find, busy: {Busy()})"); continue; }
                        sim.Press(use, 2);
                        for (int i = 0; i < 10 && way.Used == used0; i++) yield return 0.5f;
                    }
                    bool got = told.Kind == "cart" ? Hero.MainHero.Gold > gold0 : told.Kind == "camp" || told.Kind == "berries" ? FoodCount() > food0 : told.Kind == "shrine" ? MobileParty.MainParty.RecentEventsMorale > morale0 : true;
                    Check(way.Used > used0 && got, $"used by the key ({told.Kind}): \"{way.LastUse}\"; gold {gold0} -> {Hero.MainHero.Gold}, food {food0} -> {FoodCount()}, morale {morale0:F1} -> {MobileParty.MainParty.RecentEventsMorale:F1}");
                }
            }
            CampaignTicker.ForcedHour = -1f;
        }

        // ---------------------------------------------------------------- wayside tales

        /// <summary>"play:things_tales", "things_tales2", "things_tales3" (alive_wayside and alive_wayside_tales on): tales played start to
        /// finish, a way through each, at the finds the plan gave them. The rider is told of it; off the horse; talks through the
        /// hub, the line chosen as a player would; the use key at a thing to look at; a notable found in his town; three shrines
        /// paused at with the key; an old woman walked to her village, at her pace; days passed in camp, and the person met again at
        /// the next find; a real camp raided. Asserts: each tale ends in that outcome, its effect shows.</summary>
        private IEnumerable<float> ThingsTales(int set)
        {
            foreach (string k in new[] { "alive_wayside", "alive_wayside_tales" }) Pin(k, "1");
            CampaignTicker.ForcedHour = 10f;
            GoHome();
            yield return 4f;
            for (int i = 0; i < 20 && Wayside.Planned == null; i++) yield return 1f;
            if (Wayside.Planned == null) { Fail("no plan of finds"); yield break; }
            float share = Wayside.TaleFinds / (float)Math.Max(1, Wayside.PlanCount);
            Check(share >= 0.25f, $"{Wayside.TaleFinds} of {Wayside.PlanCount} finds have a tale ({share * 100f:F0} %), by tale: {string.Join(", ", Wayside.Planned.Where(f => f.Tale != null).GroupBy(f => f.Tale).Select(g => $"{g.Count()} {g.Key}"))}");
            Check(TaleBook.All.Count >= 20, $"{TaleBook.All.Count} tales in the book");
            if (set == 1)
            {
                foreach (float w in TaleWay("axle", "friend", null, g => g > 0, ("start", "haul"), ("haul", "honest"), ("thanks", "ok"))) yield return w;
                foreach (float w in TaleWay("courier", "delivered", null, g => g > 0, ("start", "deliver"), ("hand", "give"), ("told", "ok"))) yield return w;
                foreach (float w in TaleWay("traveller", "home", NearVillage, null, ("start", "walk"), ("home", "take"))) yield return w;
                foreach (float w in TaleWay("shrines", "silent", null, g => g > 0, ("start", "yes"), ("selling", "silent"))) yield return w;
            }
            else if (set == 2)
            {
                foreach (float w in TaleWay("axle", "grudge", null, null, ("start", "rob"), ("robbed", "ride"))) yield return w;
                foreach (float w in TaleWay("courier", "delivered", null, g => g >= 100, ("start", "gang"), ("sell", "yes"), ("told", "ok"))) yield return w;
                foreach (float w in TaleWay("traveller", "robbed", null, g => g == 25, ("start", "purse"))) yield return w;
                foreach (float w in TaleWay("poachers", "denied", null, null, ("start", "take"), ("traced", "deny"))) yield return w;
            }
            else if (set == 3)
            {
                foreach (float w in TaleWay("poachers", "cleared", null, g => g > 0, ("start", "follow"), ("thanks", "take"))) yield return w;
            }
            else if (set == 4)
            {
                foreach (float w in TaleWay("boundary", "peace", null, null, ("start", "ours"), ("grows", "headman"), ("settle", "first"), ("other", "yes"))) yield return w;
                foreach (float w in TaleWay("letter", "kept", null, null, ("start", "read"), ("read", "lie"), ("kept", "sit"))) yield return w;
                foreach (float w in TaleWay("bell", "rung", null, null, ("start", "carry"), ("hang", "ok"))) yield return w;
            }
            else if (set == 5)
            {
                foreach (float w in TaleWay("runaway", "free", null, null, ("start", "silent"), ("town", "glad"))) yield return w;
                foreach (float w in TaleWay("sick", "lived", null, null, ("start", "speak"), ("speak", "barn"), ("after", "good"))) yield return w;
                foreach (float w in TaleWay("lambing", "lamb", null, null, ("start", "try"))) yield return w;
                foreach (float w in TaleWay("reapers", "reaped", null, null, ("start", "help"))) yield return w;
            }
            else if (set == 6)
            {
                foreach (float w in TaleWay("deserter", "home", null, null, ("start", "home"), ("mother", "take"))) yield return w;
                foreach (float w in TaleWay("ashes", "rebuilt", null, null, ("start", "men"), ("again", "good"))) yield return w;
                foreach (float w in TaleWay("sled", "saved", null, null, ("start", "fire"), ("after", "take"))) yield return w;
            }
            else if (set == 7)
            {
                foreach (float w in TaleWay("water", "judged", null, null, ("start", "count"), ("after", "ok"))) yield return w;
                foreach (float w in TaleWay("rag", "carried", null, null, ("start", "carry"), ("carry", "ok"), ("back", "sorry"))) yield return w;
                foreach (float w in TaleWay("mare", "told", null, null, ("start", "look"), ("found", "tell"))) yield return w;
                foreach (float w in TaleWay("tithe", "reported", null, g => g >= 40, ("start", "inform"), ("tell", "yes"))) yield return w;
                foreach (float w in TaleWay("veteran", "heard", null, null, ("start", "sit"))) yield return w;
            }
            else if (set == 8)
            {
                foreach (float w in TaleWay("vow", "walked", null, null, ("start", "cart"), ("cart", "ok"), ("home", "drink"))) yield return w;
                foreach (float w in TaleWay("foundling", "housed", null, null, ("start", "carry"), ("hand", "word"), ("mother", "fed"))) yield return w;
            }
            TalesBehavior.ForcedSeason = null;
            CampaignTicker.ForcedHour = -1f;
        }

        private static bool NearVillage(Wayside.Find f) =>
            Settlement.All.Where(s => s.IsVillage).Min(s => (LivingWorld.MapToScene(s.Position.ToVec2()) - f.Road).Length) < 1500f;

        /// <summary>The world as this tale wants it, by the world's own means, at the nearest find the plan gave it: a season can't be
        /// waited for in a run, so it's set; a war is declared if the realm has none; the village is looted.</summary>
        private void PrepareTale(TaleDef def, Vec2 here)
        {
            TalesBehavior.ForcedSeason = def.Seasons?.OrderBy(s => s, StringComparer.Ordinal).First();
            Wayside.Find f = Wayside.Planned.Where(x => x.Tale == def.Id && !x.Dropped).OrderBy(x => (x.Road - here).LengthSquared).FirstOrDefault();
            if (f == null) return;
            TalesBehavior.Locate(f);
            if (def.War)
            {
                IFaction realm = Settlement.Find(f.Town ?? "")?.MapFaction;
                Kingdom other = Kingdom.All.FirstOrDefault(k => k != realm && !k.IsEliminated);
                if (realm != null && other != null && !Kingdom.All.Any(k => k != realm && !k.IsEliminated && realm.IsAtWarWith(k))) DeclareWarAction.ApplyByDefault(realm, other);
            }
            if (def.Raided && TalesBehavior.RaidedNear(f.Road) == null)
            {
                Settlement v = Settlement.Find(f.Village ?? "");
                if (v != null) ChangeVillageStateAction.ApplyBySettingToLooted(v, MobileParty.MainParty);
            }
        }

        private static bool IsPlaceEffect(string key) => key == "hearth" || key == "prosperity" || key == "security" || key == "loyalty";

        private static float WorldValue(TaleDef def, Wayside.Find f, TaleRun run, string key, string place)
        {
            TalesBehavior.Locate(f);
            string id = place == "town" ? f.Town : place == "town2" ? f.Town2 : place == "village2" ? f.Village2 : def.Raided ? TalesBehavior.RaidedNear(f.Road)?.StringId ?? f.Village : f.Village;
            Settlement s = run != null ? TalesBehavior.Place(run, place) : Settlement.Find(id ?? "");
            if (s == null) return float.NaN;
            return key == "hearth" ? s.Village?.Hearth ?? float.NaN : key == "prosperity" ? s.Town?.Prosperity ?? float.NaN : key == "security" ? s.Town?.Security ?? float.NaN : s.Town?.Loyalty ?? float.NaN;
        }

        /// <summary>Someone of the tales goes by their own name: on the agent, in the prompt, on the talk's title.</summary>
        private void CheckPlate(Tales tales, string tale, Agent who, string name, string troop)
        {
            Check(!string.IsNullOrEmpty(name) && name != troop && who.Name == name && tales.LastPlate == name, $"{tale}: goes by a name, not \"{troop}\": agent \"{who.Name}\", talk's title \"{tales.LastPlate}\"");
        }

        private IEnumerable<float> RestUntil(double until, float maxSeconds = 180f)
        {
            if (CampaignTime.Now.ToDays >= until) yield break;
            CampRest.TryRest();
            for (int i = 0; i < maxSeconds && CampaignTime.Now.ToDays < until; i++) yield return 1f;
            if (Campaign.Current.CurrentMenuContext != null) TaleWorlds.CampaignSystem.GameMenus.GameMenu.ExitToLast();
            yield return 2f;
        }

        /// <summary>"play:things_again": a told tale comes round in another form. The first telling ends; a find the plan gave it now tells
        /// another of its kind rather than go plain; where it ended, what it left, until another tale comes there. Days pass in camp:
        /// the rider is told the new hook, a different person says the new opening, and that telling can end too.</summary>
        private IEnumerable<float> TaleAgain()
        {
            foreach (string k in new[] { "alive_wayside", "alive_wayside_tales" }) Pin(k, "1");
            CampaignTicker.ForcedHour = 10f;
            GoHome();
            yield return 4f;
            for (int i = 0; i < 20 && Wayside.Planned == null; i++) yield return 1f;
            TalesBehavior b = TalesBehavior.Instance;
            Tales tales = Tales.Instance;
            Wayside way = Wayside.Instance;
            if (Wayside.Planned == null || b == null || tales == null || way == null) { Fail("a system is missing"); yield break; }
            const string tale = "traveller";
            TaleDef def = TaleBook.All[tale];
            Check(b.Told(tale) == 0 && b.NextForm(def) == 0, "not told yet: its own form comes first");
            foreach (float w in TaleWay(tale, "robbed", null, g => g == 25, ("start", "purse"))) yield return w;
            Check(b.Told(tale) == 1 && b.NextForm(def) == 1, $"told once ({b.Told(tale)}): the next telling is its other form ({b.NextForm(def)})");
            string firstId = b.Finished.FirstOrDefault(kv => kv.Value == tale + "|robbed").Key;
            Wayside.Find first = Wayside.Planned.FirstOrDefault(x => x.Id == firstId);
            if (first == null) { Fail("no find where it ended"); yield break; }
            Check(b.TaleFor(first) == null, "where it ended, nothing to tell for now");
            Vec2 here = _world.MainAgent.Position.AsVec2;
            Wayside.Find other = Wayside.Planned.Where(x => x.Tale == tale && x != first && !x.Dropped).OrderBy(x => (x.Road - here).LengthSquared).FirstOrDefault();
            if (other == null) { Fail("the plan gave this tale only one find"); yield break; }
            string instead = b.TaleFor(other);
            Check(instead != null && instead != tale, $"{other.Id}, planned for {tale}, tells {instead ?? "nothing"} while {tale} rests");
            double ended = CampaignTime.Now.ToDays;

            foreach (float w in RestUntil(ended + b.Again(def) + 0.1)) yield return w;
            Check(b.TaleFor(other) == tale, $"{b.Again(def):F0} days on, {other.Id} tells {b.TaleFor(other)}");
            Agent horse = _world.MainAgent.MountAgent;
            _world.MainAgent.TeleportToPosition(Ground(other.Road + other.Along * 460f));
            yield return 3f;
            _world.MainAgent.TeleportToPosition(Ground(other.Road + other.Along * 340f));
            yield return 3f;
            foreach (float w in Glide(new List<Vec2> { other.Road + other.Along * 6f }, Canter, () => false, 60f)) yield return w;
            for (int i = 0; i < 6 && !other.Placed && !other.Dropped; i++) yield return 1f;
            if (horse != null) Check(way.LastHint == def.Forms[0].Hook, $"the rider is told the other hook: \"{way.LastHint}\"");
            foreach (float w in MountTrace.Dismount(_world.MainAgent, Record)) yield return w;
            Agent who = tales.PersonAt(other.Id);
            for (int i = 0; i < 10 && who == null; i++) { yield return 1f; who = tales.PersonAt(other.Id); }
            if (who == null) { Fail($"nobody at {other.Id}"); yield break; }
            Check(!who.IsFemale, "the other form's person is a man; the first was a woman");
            _world.MainAgent.TeleportToPosition(Ground(who.Position.AsVec2 + new Vec2(1.6f, 0f)));
            yield return 1.5f;
            for (int i = 0; i < 20 && !Happenings.AnimationReady(who); i++) yield return 0.5f;
            var heard = new List<string>();
            int purse = def.Stages["start"].Choices.FindIndex(c => c.Id == "purse");
            foreach (float w in RealTalk(who, o => o.Id == $"cwe_tale_opt_{purse}", heard)) yield return w;
            string opening = def.Forms[0].Text;
            Check(heard.Count > 0 && heard[0].StartsWith(opening.Substring(0, 30)), $"the other opening: \"{heard.FirstOrDefault()}\"");
            Check(b.Told(tale) == 2, $"told twice now ({b.Told(tale)})");

            foreach (float w in RestUntil(ended + TalesBehavior.RehostDays + 0.1, 300f)) yield return w;
            Check(CampaignTime.Now.ToDays >= ended + TalesBehavior.RehostDays, $"{TalesBehavior.RehostDays:F0} days passed in camp");
            string again = b.TaleFor(first);
            Check(again != null && !b.Finished.ContainsKey(first.Id), $"{TalesBehavior.RehostDays:F0} days on, where it first ended tells {again ?? "nothing"}");
            foreach (float w in Remount(horse)) yield return w;
            CampaignTicker.ForcedHour = -1f;
        }

        /// <summary>"play:things_share": a ride along the town roads at a canter, nothing taken. The share is logged as it would be in a
        /// game. In a fresh game every kind of find has a tale that fits anywhere, so a find with a tale planned isn't plain (one in
        /// sight of another with the same tale can be). The plan's own share is ThingsTales's check.</summary>
        private IEnumerable<float> TaleShareRide()
        {
            foreach (string k in new[] { "alive_wayside", "alive_wayside_tales" }) Pin(k, "1");
            CampaignTicker.ForcedHour = 10f;
            GoHome();
            yield return 4f;
            for (int i = 0; i < 20 && Wayside.Planned == null; i++) yield return 1f;
            Wayside way = Wayside.Instance;
            if (Wayside.Planned == null || way == null || Tales.Instance == null) { Fail("a system is missing"); yield break; }
            List<Vec2> line = TownRoads(Canter * 600f);
            if (line.Count < 2) { Fail("no town road to ride"); yield break; }
            _world.MainAgent.TeleportToPosition(Ground(line[0]));
            yield return 2f;
            foreach (float w in Glide(line, Canter, () => false, 640f)) yield return w;
            way.LogShare();
            Check(way.Hints >= 4, $"{way.Hints} finds told of on the ride");
            Check(way.PlainPlanned <= 1, $"{way.TaleHints} led somewhere, {way.PlainPlanned} plain though a tale was planned, of {way.Hints}");
            Record($"  share on this ride: {way.TaleHints * 100f / Math.Max(1, way.Hints):F0} % (a short ride: the plan's {Wayside.TaleFinds * 100f / Math.Max(1, Wayside.PlanCount):F0} % is the steadier number)");
            CampaignTicker.ForcedHour = -1f;
        }

        /// <summary>"play:things_overtaken": native actions change the world under tales already begun, and an hour of real campaign time
        /// passes in camp. A gang leader the tale waits on is murdered: the next notable there takes it, and hears it. A village
        /// the tale must go to is looted: it's over, unblamed, the journal closed; a tale begun there afterwards goes to the next village.
        /// A town changes hands: told, and the person is still met at its gate; the old watch's crime is gone. (A siege isn't set up here.)</summary>
        private IEnumerable<float> TaleOvertaken()
        {
            foreach (string k in new[] { "alive_wayside", "alive_wayside_tales" }) Pin(k, "1");
            CampaignTicker.ForcedHour = 10f;
            GoHome();
            yield return 4f;
            for (int i = 0; i < 20 && Wayside.Planned == null; i++) yield return 1f;
            TalesBehavior b = TalesBehavior.Instance;
            Tales tales = Tales.Instance;
            if (Wayside.Planned == null || b == null || tales == null) { Fail("a system is missing"); yield break; }

            // A notable dead.
            foreach (float w in TaleWay("courier", null, null, null, ("start", "gang"))) yield return w;
            TaleRun run = b.Runs.FirstOrDefault(r => r.Tale == "courier");
            Check(run?.Stage == "sell", $"courier: waiting on the gang leader ({run?.Stage})");
            if (run == null) yield break;
            Hero was = run.HeroH;
            if (was == null) { Fail("courier: nobody to see"); yield break; }
            KillCharacterAction.ApplyByMurder(was, null, false);
            Check(!was.IsAlive, $"{was.Name} is dead");
            int recast0 = b.Recast;
            foreach (float w in RestUntil(CampaignTime.Now.ToDays + 0.1)) yield return w;
            Check(b.Recast == recast0 + 1 && run.HeroH != null && run.HeroH != was && run.Stage == "sell", $"courier: {run.HeroH?.Name} takes {was.Name}'s place, the tale at {run.Stage}");
            Hero next = run.HeroH;
            if (next != null)
            {
                Agent him = null;
                foreach (float w in FindPerson(next, run.TownS, a => him = a)) yield return w;
                if (him == null) Fail($"courier: {next.Name} can't be found in {run.TownS?.Name}");
                else
                {
                    var talk = new List<string>();
                    int yes = run.Def.Stages["sell"].Choices.FindIndex(c => c.Id == "yes");
                    foreach (float w in RealTalk(him, o => o.Id == "cwe_tale_hero" || o.Id == $"cwe_tale_opt_{yes}", talk)) yield return w;
                    Check(run.Stage == "told", $"courier: {next.Name} hears it: at {run.Stage}");
                }
            }

            // A village raided.
            foreach (float w in TaleWay("letter", null, null, null, ("start", "fetch"))) yield return w;
            TaleRun letter = b.Runs.FirstOrDefault(r => r.Tale == "letter");
            Check(letter?.Stage == "fetch", $"letter: waiting on the headman ({letter?.Stage})");
            if (letter == null) yield break;
            Settlement village = letter.VillageS;
            string quest = letter.QuestId;
            string findId = letter.Find;
            ChangeVillageStateAction.ApplyBySettingToLooted(village, MobileParty.MainParty);
            foreach (float w in RestUntil(CampaignTime.Now.ToDays + 0.1)) yield return w;
            b.Finished.TryGetValue(findId, out string ended);
            Check(ended == "letter|" + TalesBehavior.OvertakenOutcome, $"letter: over when {village.Name} is looted ({ended ?? "not over"})");
            Check(!Campaign.Current.QuestManager.Quests.OfType<TaleQuest>().Any(q => q.IsOngoing && q.StringId == quest), "letter: its journal entry is closed");
            Wayside.Find there = Wayside.Planned.First(x => x.Id == findId);
            TaleRun later = b.Begin(TaleBook.All["bell"], there);
            Check(later.Village != village.StringId && later.VillageS != null, $"a tale begun here now goes to {later.VillageS?.Name}, not {village.Name}");
            b.Runs.Remove(later);
            if (village.Village.VillageState == Village.VillageStates.Looted) ChangeVillageStateAction.ApplyBySettingToNormal(village);

            // A town changing hands.
            foreach (float w in TaleWay("deserter", null, null, null, ("start", "home"))) yield return w;
            TaleRun boy = b.Runs.FirstOrDefault(r => r.Tale == "deserter");
            Check(boy?.Stage == "mother", $"deserter: his mother to be met at the gate ({boy?.Stage})");
            if (boy == null) yield break;
            Settlement town = boy.TownS;
            IFaction before = town.MapFaction;
            Kingdom taker = Kingdom.All.FirstOrDefault(k => k != before && !k.IsEliminated && k.Leader != null);
            if (taker == null) { Fail("nobody to take the town"); yield break; }
            int masters0 = b.NewMasters;
            ChangeOwnerOfSettlementAction.ApplyByDefault(taker.Leader, town);
            Check(town.MapFaction != before, $"{town.Name} held for {town.MapFaction?.Name}");
            foreach (float w in RestUntil(CampaignTime.Now.ToDays + 0.1)) yield return w;
            Check(b.NewMasters == masters0 + 1 && b.Runs.Contains(boy) && boy.Flags.Contains(TalesBehavior.NewMastersFlag), $"deserter: told of it, and goes on ({boy.Stage})");
            double due = boy.StageDay + boy.Cur.Days;
            foreach (float w in RestUntil(due)) yield return w;
            Vec2 gate = Tales.GateOf(town);
            Wayside.Find from = Wayside.Planned.First(x => x.Id == boy.Find);
            _world.MainAgent.TeleportToPosition(Ground(gate + (from.Road - gate).Normalized() * 120f));
            Agent ma = null;
            for (int i = 0; i < 15 && ma == null; i++) { yield return 1f; ma = tales.PersonOf(boy); }
            Check(ma != null, $"deserter: still met at the gate of {town.Name}");
            if (ma != null)
            {
                _world.MainAgent.TeleportToPosition(Ground(ma.Position.AsVec2 + new Vec2(1.6f, 0f)));
                yield return 1.5f;
                for (int i = 0; i < 20 && !Happenings.AnimationReady(ma); i++) yield return 0.5f;
                var said = new List<string>();
                int take = boy.Def.Stages["mother"].Choices.FindIndex(c => c.Id == "take");
                foreach (float w in RealTalk(ma, o => o.Id == $"cwe_tale_opt_{take}", said)) yield return w;
                b.Finished.TryGetValue(boy.Find, out string home);
                Check(home == "deserter|home", $"deserter: ends at home ({home ?? "not over"})");
            }
            TalesBehavior.ForcedSeason = null;
            CampaignTicker.ForcedHour = -1f;
        }

        private IEnumerable<float> TaleWay(string tale, string outcome, Func<Wayside.Find, bool> fit, Func<int, bool> goldOk, params (string Stage, string Choice)[] path)
        {
            Record($"  --- {tale}, to {outcome ?? "partway"}: {string.Join(" > ", path.Select(p => p.Choice))}");
            TalesBehavior b = TalesBehavior.Instance;
            Tales tales = Tales.Instance;
            Wayside way = Wayside.Instance;
            if (b == null || tales == null || way == null) { Fail("a system is missing"); yield break; }
            if (!TaleBook.All.TryGetValue(tale, out TaleDef def)) { Fail($"no tale {tale}"); yield break; }
            Vec2 here = _world.MainAgent.Position.AsVec2;
            PrepareTale(def, here);
            // (One tale isn't on offer twice in sight: run 20261123_001141 went for lp_lurk_7 while lp_lurk_5 in sight had it.)
            // (A place the ride in lands within a village's or a castle's reach is a settlement's entry, not the road: vc6 run 20261125_014037, land_left at
            // lp_deserted_46 teleported the player to its approach, 340 m out, and "entered Talivel on foot" 0.1 s later, which ended the tale before it began.
            // So the places clear of every settlement come first; one that is not is taken only when none is.)
            Func<Wayside.Find, bool> clear = x => VillageFar(x.Road, 450f) && VillageFar(x.Road + x.Along * 340f, 450f) && FortFar(x.Road, 450f) && FortFar(x.Road + x.Along * 340f, 450f);
            Func<IEnumerable<Wayside.Find>, Wayside.Find> nearest = src => src.OrderBy(x => (x.Road - here).LengthSquared).FirstOrDefault();
            var shown = way.Shown.Where(x => x.Land != null && x.TaleNow == tale && !x.Dropped && (fit == null || fit(x))).ToList();
            var planned = Wayside.Planned.Where(x => (x.Tale == tale || x.Land != null) && !x.Dropped && (fit == null || fit(x)) && b.TaleFor(x) == tale).ToList();
            Wayside.Find f = nearest(shown.Where(clear)) ?? nearest(planned.Where(clear)) ?? nearest(shown) ?? nearest(planned);
            if (f != null && !clear(f)) Record($"  [{tale}] every place that tells it is within 450 m of a settlement: {f.Id} taken");
            if (f == null) { Fail($"{tale}: no find can offer it now"); yield break; }
            int gold0 = Hero.MainHero.Gold;
            Agent horse = _world.MainAgent.MountAgent;
            SimInput sim = SimInput.Install();
            sim.Gamepad = false;
            sim.KeyboardMouse = true;
            InputKey use = Bound(Combat, 13, false);

            // Riding up to it.
            int hints0 = way.Hints, held0 = MeetingDirector.On ? MeetingDirector.Instance?.HeldBack ?? 0 : 0;
            if (f.Tried)
            {
                // (In sight since before this tale was prepared: out of range first, so it's looked at afresh.)
                _world.MainAgent.TeleportToPosition(Ground(f.Road + f.Along * 460f));
                yield return 3f;
            }
            _world.MainAgent.TeleportToPosition(Ground(f.Road + f.Along * 340f));
            yield return 3f;
            foreach (float w in Glide(new List<Vec2> { f.Road + f.Along * 6f }, Canter, () => false, 60f)) yield return w;
            for (int i = 0; i < 6 && !f.Placed && !f.Dropped; i++) yield return 1f;
            if (f.Land != null && f.TaleNow != tale && way.Shown.FirstOrDefault(x => x.Land != null && x.TaleNow == tale) is Wayside.Find other)
            {
                Record($"  [{tale}] on offer at {other.Id} in sight instead of {f.Id}: ridden on to it");
                foreach (float w in Glide(new List<Vec2> { other.At.AsVec2 }, Canter, () => false, 90f)) yield return w;
                f = other;
            }
            if (horse != null)
            {
                // (The arbiter may hold a telling back for another told a moment before: that is its job, not a missing hint.)
                bool told = way.Hints > hints0 && way.LastHint == b.HookOf(def), held = MeetingDirector.On && MeetingDirector.Instance != null && MeetingDirector.Instance.HeldBack > held0;
                Check(told || held, $"{tale}: a rider is told as he comes up{(told ? "" : $" (held back: {MeetingDirector.Instance?.LastTold} told first)")} ({f.Id}, {f.Kind}): \"{way.LastHint}\"");
            }
            if (f.Dropped) { Fail($"{tale}: {f.Id} has no ground"); yield break; }
            Check(f.TaleNow == tale, $"{tale}: {f.Id} is telling it ({f.TaleNow})");
            foreach (float w in MountTrace.Dismount(_world.MainAgent, Record)) yield return w;

            TaleRun run = null;
            foreach ((string Stage, string Choice) step in path)
            {
                // What comes between: walking, shrines, a camp.
                run = b.Runs.FirstOrDefault(r => r.Tale == tale && r.Find == f.Id) ?? run;
                for (int guard = 0; guard < 4 && run != null && run.Stage != step.Stage && b.Runs.Contains(run); guard++)
                {
                    string kind = run.Cur?.Kind;
                    if (kind == "follow") { foreach (float w in WalkAlong(run, step.Stage)) yield return w; }
                    else if (kind == "shrines") { foreach (float w in PauseAtShrines(run, f, use, sim)) yield return w; }
                    else if (kind == "seek") { foreach (float w in RideToLead(run)) yield return w; }
                    else if (kind == "hideout") { foreach (float w in new Hideouts.AutoTestHideout(_world, Check, Record).RunThings(run.HideoutS)) yield return w; for (int i = 0; i < 6 && run.Stage != step.Stage; i++) yield return 1f; }
                    else break;
                }
                TaleStage stage = def.Stages[step.Stage];
                int k = stage.Choices.FindIndex(c => c.Id == step.Choice);
                if (k < 0) { Fail($"{tale}: {step.Stage} has no choice {step.Choice}"); yield break; }
                if (run != null) Check(run.Stage == step.Stage, $"{tale}: at stage {step.Stage} (is at {run.Stage})");
                var heard = new List<string>();
                string opt = $"cwe_tale_opt_{k}";
                TaleChoice picked = stage.Choices[k];
                var places = picked.Do.Where(kv => IsPlaceEffect(kv.Key.TrimEnd('2'))).Select(kv => (Key: kv.Key.TrimEnd('2'), Place: kv.Value.Split(':')[0], N: int.Parse(kv.Value.Split(':')[1]), Was: WorldValue(def, f, run, kv.Key.TrimEnd('2'), kv.Value.Split(':')[0]))).ToList();
                int men0 = MobileParty.MainParty.MemberRoster.TotalManCount;
                tales.LastPlate = "";
                switch (stage.Kind)
                {
                    case "object":
                        if (step.Stage == TaleBook.Start)
                        {
                            _world.MainAgent.TeleportToPosition(Ground(f.At.AsVec2 + new Vec2(1.2f, 0f)));
                            yield return 2f;
                            sim.Press(use, 2);
                        }
                        for (int i = 0; i < 10 && tales.ObjectRun == null; i++) yield return 0.5f;
                        Check(tales.ObjectRun != null, $"{tale}: the use key shows it: \"{tales.LastObject}\"");
                        if (tales.ObjectRun == null) yield break;
                        InformationManager.HideInquiry();
                        tales.ChooseObject(step.Choice);   // (what picking the line calls)
                        yield return 1f;
                        break;
                    case "talk":
                    {
                        Agent who = tales.PersonAt(f.Id);
                        for (int i = 0; i < 10 && who == null; i++) { yield return 1f; who = tales.PersonAt(f.Id); }
                        if (who == null) { Fail($"{tale}: nobody at {f.Id} for {step.Stage}"); yield break; }
                        _world.MainAgent.TeleportToPosition(Ground(who.Position.AsVec2 + new Vec2(1.6f, 0f)));
                        yield return 1.5f;
                        for (int i = 0; i < 20 && !Happenings.AnimationReady(who); i++) yield return 0.5f;
                        string plate = tales.NameOf(who), troop = who.Character?.Name?.ToString();
                        foreach (float w in RealTalk(who, o => o.Id == opt, heard)) yield return w;
                        CheckPlate(tales, tale, who, plate, troop);
                        break;
                    }
                    case "hero":
                    {
                        Hero h = run?.HeroH;
                        Settlement at = run == null ? null : TalesBehavior.PlaceOf(run, stage.Who);
                        if (h == null) { Fail($"{tale}: no {stage.Who}"); yield break; }
                        Agent him = null;
                        foreach (float w in FindPerson(h, at, a => him = a)) yield return w;
                        if (him == null) { Fail($"{tale}: {h.Name} can't be found in {at?.Name}"); yield break; }
                        foreach (float w in RealTalk(him, o => o.Id == "cwe_tale_hero" || o.Id == opt, heard)) yield return w;
                        break;
                    }
                    case "meet":
                    {
                        // Days pass in camp, the real way, then the next find has them.
                        double until = (run?.StageDay ?? 0) + stage.Days;
                        foreach (float w in RestUntil(until)) yield return w;
                        Check(CampaignTime.Now.ToDays >= until, $"{tale}: {stage.Days:F0} days passed in camp");
                        Agent who = null;
                        if (stage.Where != null)
                        {
                            // At a settlement's gate: nobody there until the player comes near.
                            Settlement at = run == null ? null : TalesBehavior.Place(run, stage.Where);
                            if (at == null) { Fail($"{tale}: no {stage.Where}"); yield break; }
                            Vec2 gate = Tales.GateOf(at);
                            Check(tales.PersonOf(run) == null, $"{tale}: nobody waiting at {at.Name} while the player's away");
                            _world.MainAgent.TeleportToPosition(Ground(gate + (f.Road - gate).Normalized() * 120f));
                            for (int i = 0; i < 15 && who == null; i++) { yield return 1f; who = tales.PersonOf(run); }
                            Check(who != null, $"{tale}: met again at the gate of {at.Name}");
                        }
                        else
                        {
                            Vec2 me = _world.MainAgent.Position.AsVec2;
                            foreach (Wayside.Find next in Wayside.Planned.Where(x => x != f && !x.Tried).OrderBy(x => (x.Road - me).LengthSquared).Take(6).ToList())
                            {
                                _world.MainAgent.TeleportToPosition(Ground(next.Road));
                                yield return 3f;
                                who = tales.PersonAt(next.Id);
                                if (who != null && tales.RunOf(who) == run) break;
                                who = null;
                            }
                            Check(who != null, $"{tale}: met again at the next find");
                        }
                        if (who == null) yield break;
                        _world.MainAgent.TeleportToPosition(Ground(who.Position.AsVec2 + new Vec2(1.6f, 0f)));
                        yield return 1.5f;
                        for (int i = 0; i < 20 && !Happenings.AnimationReady(who); i++) yield return 0.5f;
                        string plate = tales.NameOf(who), troop = who.Character?.Name?.ToString();
                        foreach (float w in RealTalk(who, o => o.Id == opt, heard)) yield return w;
                        CheckPlate(tales, tale, who, plate, troop);
                        break;
                    }
                    default: Fail($"{tale}: can't play a {stage.Kind} stage"); yield break;
                }
                foreach (string line in heard.Take(3)) Record($"  [{tale}] {line}");
                Record($"  [{tale}] {step.Stage}: {step.Choice}: \"{b.LastAnswer}\"");
                foreach (var p in places)
                {
                    float now = WorldValue(def, f, run, p.Key, p.Place);
                    bool capped = (p.Key == "security" || p.Key == "loyalty") && p.Was >= 99f && p.N > 0;
                    Check(capped || (now - p.Was) * p.N > 0f, $"{tale}: {p.Key} at {p.Place} moves by {p.N}: {p.Was:F1} -> {now:F1}");
                }
                if (picked.Do.TryGetValue("troop", out string troops)) Check(MobileParty.MainParty.MemberRoster.TotalManCount - men0 == int.Parse(troops), $"{tale}: {troops} joined: {men0} -> {MobileParty.MainParty.MemberRoster.TotalManCount}");
                run = b.Runs.FirstOrDefault(r => r.Tale == tale && r.Find == f.Id) ?? run;
            }
            if (outcome == null) { foreach (float w in Remount(horse)) yield return w; yield break; }   // (the word goes on from here itself)
            for (int i = 0; i < 5 && !b.Finished.ContainsKey(f.Id); i++) yield return 1f;
            b.Finished.TryGetValue(f.Id, out string got);
            Check(got == tale + "|" + outcome, $"{tale}: ends in {outcome} (is {got ?? "not over"}; {b.LastEnd}); gold {gold0} -> {Hero.MainHero.Gold}");
            if (goldOk != null) Check(goldOk(Hero.MainHero.Gold - gold0), $"{tale}: the gold shows it: {Hero.MainHero.Gold - gold0:+0;-0;0}");
            Check(!Campaign.Current.QuestManager.Quests.OfType<TaleQuest>().Any(q => q.IsOngoing && q.StringId == run?.QuestId), $"{tale}: its journal entry is closed");
            foreach (float w in Remount(horse)) yield return w;
        }

        /// <summary>Walks to the tale's place at a walker's pace: the person comes along on her own legs or the stage fails.</summary>
        private IEnumerable<float> WalkAlong(TaleRun run, string until)
        {
            Settlement goal = TalesBehavior.Place(run, run.Cur.To);
            bool far = run.Cur.To == "far";   // (R-125: through a lonely stretch)
            if (goal == null && !far) { Fail($"{run.Tale}: nowhere to walk to"); yield break; }
            string stage = run.Stage;
            Vec2 from = _world.MainAgent.Position.AsVec2;
            Vec2 to;
            if (far)
            {
                Wayside.Find f = Wayside.Planned.First(x => x.Id == run.Find);
                // (at least 25 m past the far side, which LandMeetings measures from the place, not the road: she stops 3 m behind the player)
                Vec2 place = new Vec2(run.AtX, run.AtY);
                float far0 = LandMeetings.FarOf(run);
                to = f.Road + (f.Road - place).Normalized() * Math.Max(far0 * 0.6f + 40f, far0 + 25f - (f.Road - place).Length);
            }
            else to = LivingWorld.MapToScene(goal.Position.ToVec2());
            Record($"  [{run.Tale}] walking {(to - from).Length:F0} m to {(far ? "the far side of the stretch" : goal.Name.ToString())}");
            foreach (float w in Glide(new List<Vec2> { to }, 1.5f, () => run.Stage != stage, 480f)) yield return w;
            // (Run 20261124_194505: she walks 3 m behind and crossed the far side 1.4 s after the player stopped there; the check came first. She has a moment to come up.)
            for (int i = 0; i < 20 && run.Stage == stage; i++) yield return 0.5f;
            Check(run.Stage == until, $"{run.Tale}: she walked all the way ({run.Stage})");
        }

        private IEnumerable<float> PauseAtShrines(TaleRun run, Wayside.Find from, InputKey use, SimInput sim)
        {
            Wayside way = Wayside.Instance;
            int need = run.Cur.Count;
            string stage = run.Stage;
            Vec2 here = _world.MainAgent.Position.AsVec2;
            var shrines = Wayside.Planned.Where(x => x.Standing && x != from).OrderBy(x => (x.Road - here).LengthSquared).Take(need + 3).ToList();
            foreach (Wayside.Find s in shrines)
            {
                if (run.Stage != stage) break;
                _world.MainAgent.TeleportToPosition(Ground(s.Road + new Vec2(2.5f, 0f)));
                yield return 3f;
                int used0 = way.Used;
                sim.Press(use, 2);
                for (int i = 0; i < 8 && way.Used == used0; i++) yield return 0.5f;
                Record($"  [{run.Tale}] paused at {s.Id}: {way.LastUse} ({run.Prayed.Count} of {need})");
            }
            Check(run.Stage != stage, $"{run.Tale}: {need} shrines paused at with the key");
        }
    }
}
