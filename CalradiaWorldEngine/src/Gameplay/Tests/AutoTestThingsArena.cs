using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Arena;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Pacing;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// The arena practice word and its leave arms (HOTFIX row 27, arena_leave_forfeit), for the 1.5.7 release: the same code as the
    /// town branch's AutoTestThingsTown.cs (things_arena, ArenaLeaveArms, ArenaLeave, BackIntoArena and the four helpers they use:
    /// StepBeside, OutByTheDoor, DoorUsePoint, OverGround), lifted whole so the release branch carries the proof word and nothing else
    /// of that file's other words.
    /// </summary>
    public partial class AutoTestPlay
    {
        /// <summary>The player set an arm's length and a half from someone, at that person's own height (a yard or a room can
        /// stand off the terrain, which the tests' ground points follow): on the side away from a table when one is given, else on
        /// the side the player came from.</summary>
        private IEnumerable<float> StepBeside(Agent who, Vec2 awayFrom, float gap = 1.5f)
        {
            Agent me = _world.MainAgent;
            if (me == null || who == null || !who.IsActive()) yield break;
            Vec2 dir = awayFrom.IsValid ? who.Position.AsVec2 - awayFrom : me.Position.AsVec2 - who.Position.AsVec2;
            dir = dir.LengthSquared > 0.01f ? dir.Normalized() : new Vec2(1f, 0f);
            Vec2 stand = who.Position.AsVec2 + dir * gap;
            if ((me.Position.AsVec2 - stand).Length > 0.5f || Math.Abs(me.Position.z - who.Position.z) > 0.8f)
                me.TeleportToPosition(new Vec3(stand.x, stand.y, who.Position.z + 0.05f));
            yield return 1.5f;
        }

        /// <summary>Out of the room the player is in by its own door: a pocket's by its use key ("Leave"); a room in its own building
        /// (portal doors) by walking through the doorway, which the step onto the door already does -- its use key is then the street
        /// side's "Enter", and batch 4 (20261127_164407) pressed it: things_tavern walked out at 16:29:43, went back in at 16:29:45
        /// and passed "out" (checked before the entry landed). The check waits 2 s for a late entry. Taken out if no door is found.</summary>
        private IEnumerable<float> OutByTheDoor()
        {
            Interiors.InteriorInfo inside = Interiors.Interiors.Current;
            InteractionHub hub = InteractionHub.Instance;
            if (inside == null) yield break;
            UsableMissionObject exit = inside.ExitDoor.IsValid ? DoorUsePoint(inside.ExitDoor) : null;
            if (exit != null && hub != null)
            {
                _world.MainAgent.TeleportToPosition(inside.ExitDoor + new Vec3(0f, 0f, 0.1f));
                yield return 1f;
                string how = "walked through the doorway";
                if (Interiors.Interiors.IsInside)
                {
                    string prompt = hub.Prompt(exit);
                    how = $"its door's \"{prompt}\"";
                    if (prompt != null) hub.TryInteract(exit);
                    for (int i = 0; i < 40 && Interiors.Interiors.IsInside; i++) yield return 0.5f;
                }
                yield return 2f;   // (a door's use can take the player back in on a later tick)
                Check(!Interiors.Interiors.IsInside, $"out of the {inside.LocationId} and still out 2 s later ({how})");
            }
            if (Interiors.Interiors.IsInside) { Record($"  (no way out of the {inside.LocationId} by its door found: taken out)"); Interiors.Interiors.Exit(); yield return 3f; }
        }

        /// <summary>A door's use point (its passage's PassageUsePoint, tagged "Pilot") within 3 m of the catalog's door: what the
        /// use key focuses there.</summary>
        private UsableMissionObject DoorUsePoint(Vec3 at)
        {
            UsableMissionObject best = null;
            float bd = 3f;
            foreach (TaleWorlds.Engine.GameEntity e in _world.Scene.FindEntitiesWithTag("Pilot"))
            {
                float dist = (e.GlobalPosition - at).Length;
                if (dist >= bd) continue;
                UsableMissionObject u = e.GetFirstScriptOfType<UsableMissionObject>();
                if (u == null) continue;
                bd = dist;
                best = u;
            }
            return best;
        }

        /// <summary>The ground under a point: the first surface below it (a floor, a street, the terrain), and its height over it.</summary>
        private float OverGround(Vec3 p)
        {
            float g = _world.Scene.GetGroundHeightAtPosition(p + new Vec3(0f, 0f, 0.3f));
            return float.IsNaN(g) || g < -1e5f ? float.NaN : p.z - g;
        }

        /// <summary>"play:things_arena": a practice round in the start town's arena as a player has it, nothing forced. In through
        /// the arena's door by its "Enter" prompt (as shipped Sargot's arena is its own grandstand ring, interiors_in_buildings; a
        /// pocket elsewhere); the height over the ground of every working piece the arena laid out (its spawns, sets, the player's
        /// and the master's places: the coordinator's 12-12 23:33 check, the shipped table may stand them 2.785 m high); the arena
        /// master asked for a practice fight in a real talk; the fighters' feet against the floor as they come; the player's arena
        /// body fought by the game's own AI (a test can't aim a mouse) until it is knocked down, which ends the practice by itself;
        /// the master's payout talk. Asserts: the door's prompt; in the arena; the pieces on the ground; the practice from the talk;
        /// the fighters on their feet on the floor; over by itself; the payout talk and its gold for men beaten; the player's own
        /// agent back.</summary>
        private IEnumerable<float> ThingsArena()
        {
            ArenaPractice practice = ArenaPractice.Instance;
            ArenaPocket pocket = ArenaPocket.Instance;
            InteractionHub hub = InteractionHub.Instance;
            if (practice == null || pocket == null || hub == null) { Fail($"a system is missing (practice {practice != null}, arena {pocket != null}, hub {hub != null})"); yield break; }
            Settlement town = StartTown();
            Interiors.InBuildings.Ring ring = Interiors.InBuildings.RingOf(town.StringId, "arena");
            string frameZ = Interiors.InBuildings.TryFrame(town.StringId, "arena", out MatrixFrame af) ? af.origin.z.ToString("F2") : "none";
            Record($"  {town.Name}'s arena: {(ring != null ? $"its own ring (radius {ring.RMax:F0} m, the table's frame z {frameZ})" : Interiors.InBuildings.IsPlaced(town.StringId, "arena") ? "in its building" : "a pocket")}");
            var door = Interiors.Interiors.DoorFrame(town.StringId, "arena");
            foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;
            CampaignTicker.ForcedHour = 11f;
            Settlements.SettlementPresence presence = Settlements.SettlementPresence.Instance;
            _world.MainAgent.TeleportToPosition(Ground(LivingWorld.MapToScene(town.GatePosition.ToVec2())));
            yield return 3f;
            if (!door.HasValue) { Fail($"{town.Name}'s arena has no door in the catalog"); CampaignTicker.ForcedHour = -1f; yield break; }
            Vec2 o = door.Value.Outward.LengthSquared > 1e-4f ? door.Value.Outward.Normalized() : new Vec2(0f, 1f);
            Vec3 d = door.Value.Door;
            Agent me = _world.MainAgent;
            Vec2 stand = d.AsVec2 + o * 1.6f;
            me.TeleportToPosition(new Vec3(stand.x, stand.y, d.z + 0.2f));
            me.LookDirection = new Vec3(-o.x, -o.y, 0f);
            for (int i = 0; i < 30 && presence != null && presence.Inside != town; i++) yield return 1f;
            for (int i = 0; i < 120 && People.SettlementPeople.Instance?.CastIn != true; i++) yield return 0.5f;
            UsableMissionObject use = null;
            for (int i = 0; i < 40 && (use = DoorUsePoint(d)) == null; i++) yield return 0.5f;
            string doorPrompt = use != null ? hub.Prompt(use) : null;
            Check(doorPrompt != null && doorPrompt.Contains("Enter"), $"the arena door offers \"{doorPrompt}\"");
            Interiors.InteriorInfo arena = null;
            for (int tries = 0; tries < 3 && arena == null && doorPrompt != null; tries++)
            {
                hub.TryInteract(use);   // (a pending entry gives up after 60 s; the door is used again, as a player would)
                for (int i = 0; i < 120 && (arena = ArenaPocket.ArenaOf(town.StringId)) == null; i++) yield return 0.5f;
            }
            Check(arena != null, $"in {town.Name}'s arena ({arena?.Scene ?? "not entered"})");
            if (arena == null) { CampaignTicker.ForcedHour = -1f; yield break; }
            yield return 3f;

            // The arena's working pieces against the ground under them.
            me = _world.MainAgent;
            float playerOver = OverGround(me.Position);
            string[] tags = { "sp_arena", "sp_arena_1", "sp_arena_2", "sp_arena_3", "sp_arena_4", "sp_arena_respawn", "arena_set", "tournament_practice", "sp_player_near_arena_master" };
            var pieces = ArenaPocket.Entities(arena).Where(e => tags.Any(e.HasTag)).ToList();
            var over = pieces.Select(e => OverGround(e.GlobalPosition)).Where(v => !float.IsNaN(v)).OrderBy(v => v).ToList();
            float median = over.Count > 0 ? over[over.Count / 2] : float.NaN;
            Record($"  the arena's working pieces: {pieces.Count} ({string.Join(", ", tags.Select(t => $"{t} {pieces.Count(e => e.HasTag(t))}").Where(x => !x.EndsWith(" 0")))}); " +
                   $"height over the ground under them: median {median:F2} m, min {(over.Count > 0 ? over[0] : float.NaN):F2}, max {(over.Count > 0 ? over[over.Count - 1] : float.NaN):F2}; the player stands {playerOver:F2} m over it");
            Check(over.Count > 0 && Math.Abs(median) < 1f, $"the arena's pieces stand on its floor (median {median:F2} m over the ground; 2.8 m is the 12-12 23:33 table fault)");

            // The master, a practice fight from his talk.
            // (The arena's cast comes in with the town's, which may still be streaming: run 20261113_071417 looked 3.4 s after the
            // door, the visit begun 1 s before it, and found none. Waited for up to 20 s; if none, who is there is logged.)
            Agent master = ArenaMasterOf(arena);
            for (int i = 0; i < 40 && master == null; i++) { yield return 0.5f; master = ArenaMasterOf(arena); }
            if (master == null)
                Record("  no arena master: within 40 m of the arena's entry stand " + string.Join(", ", _world.Agents.Where(a => a.IsActive() && a.IsHuman && (a.Position - arena.Entry).Length < 40f)
                    .Select(a => $"{(a.Character as CharacterObject)?.Occupation}/{a.Character?.StringId}{(People.SettlementPeople.Instance?.Of(a) != null ? " (cast)" : "")}").Take(12)));
            Check(master != null, $"the arena master is there ({master?.Name}, {(master != null ? OverGround(master.Position).ToString("F2") + " m over the ground" : "")})");
            if (master == null) { foreach (float s in OutByTheDoor()) yield return s; CampaignTicker.ForcedHour = -1f; yield break; }
            foreach (float s in StepBeside(master, Vec2.Invalid, 1.8f)) yield return s;
            Agent worldMe = _world.MainAgent;
            int gold0 = Hero.MainHero.Gold;
            var heard = new List<string>();
            string[] way = { "arena_master_ask_for_practice_fight_fight", "arena_master_enter_practice_fight_confirm", "arena_join_fight" };
            foreach (float s in RealTalk(master, o2 => way.Contains(o2.Id), heard)) yield return s;
            foreach (string line in heard.Take(4)) Record($"  [arena master] {line}");
            for (int i = 0; i < 12 && !practice.Active; i++) yield return 0.5f;
            Check(practice.Active, $"the practice began from the master's talk ({practice.Spawned} opponents)");
            if (!practice.Active) { foreach (float s in OutByTheDoor()) yield return s; CampaignTicker.ForcedHour = -1f; yield break; }

            // The fighters as they come: their feet against the floor.
            float worstOver = 0f;
            int seen = 0, offFloor = 0;
            for (int k = 0; k < 6; k++)
            {
                yield return 0.5f;
                me = _world.MainAgent;
                foreach (Agent a in _world.Agents.Where(x => x.IsActive() && x.IsHuman && x != me && x != master && (x.Position - me.Position).Length < 60f))
                {
                    float v = OverGround(a.Position);
                    if (float.IsNaN(v)) continue;
                    seen++;
                    if (Math.Abs(v) > 0.6f) offFloor++;
                    if (Math.Abs(v) > Math.Abs(worstOver)) worstOver = v;
                }
            }
            Record($"  the fighters' feet, sampled 6 times over 3 s: {seen} looks, {offFloor} more than 0.6 m off the ground, the worst {worstOver:F2} m");
            Check(seen > 0 && offFloor * 4 <= seen, $"the practice fighters stand on the floor ({offFloor} of {seen} looks off it, the worst {worstOver:F2} m)");

            // The fight: the player's arena body by the game's own AI, until it is knocked down.
            if (practice.Body != null)
            {
                practice.Body.Controller = AgentControllerType.AI;
                practice.Body.SetWatchState(Agent.WatchState.Alarmed);
                practice.Body.SetAutomaticTargetSelection(true);
            }
            float t0 = _world.CurrentTime;
            for (int i = 0; i < 480 && practice.Active; i++) yield return 0.5f;
            Record($"  the practice: {practice.Beaten} beaten in {_world.CurrentTime - t0:F0} s; over {!practice.Active}");
            Check(!practice.Active, $"the practice ended by itself ({practice.Beaten} beaten)");
            yield return 1.5f;
            bool talking = Campaign.Current.ConversationManager.IsConversationInProgress;
            Check(talking, "the arena master speaks after the practice (the payout)");
            if (talking) foreach (float s in DriveConversation("arena master, after")) yield return s;
            // native pays by tiers (ArenaMasterCampaignBehavior.conversation_arena_master_post_fight_on_condition, IL read 11-14): 1-2 beaten 0 denars, 3-5 five, 6-9 ten, 10-19 twenty-five, 20+ sixty, all of them 250
            Check(practice.Beaten < 3 || Hero.MainHero.Gold > gold0, $"paid for the men beaten (native pays from 3 beaten): {practice.Beaten} beaten, gold {gold0} -> {Hero.MainHero.Gold}");
            Check(_world.MainAgent == worldMe && worldMe.Controller == AgentControllerType.Player && pocket.Stashed == null, "the player's own agent back in control");
            foreach (float s in ArenaLeaveArms(practice, pocket, master, ring != null, d, o, town)) yield return s;
            foreach (float s in OutByTheDoor()) yield return s;
            if (ArenaPocket.ArenaOf(town.StringId) != null)
            {
                // (A ring arena has no inside to leave by a door: walk off its floor.)
                me = _world.MainAgent;
                me.TeleportToPosition(Ground(d.AsVec2 + o * 8f));
                yield return 2f;
            }
            CampaignTicker.ForcedHour = -1f;
        }

        /// <summary>things_arena's leave step (HOTFIX row 27; the NPC audit's item 13), both arms in one run (BattleSettings.Override, as
        /// set: does): A as shipped (arena_leave_forfeit=0), then B with the switch. Each: a practice from the master's talk, then the
        /// player leaves it mid-fight. A pocket arena: Ctrl+E by simulated keys (the key every door advertises; it works inside too). A
        /// ring (Sargot as shipped): the arena body put 40 m outside the arena's door (standing in for the walk off the floor). A expects
        /// the defect -- the practice runs on, and in a pocket the player's stashed world body falls from the hidden pocket -- and then
        /// stops the practice itself (ArenaPractice.Stop, the tests' own); B expects the forfeit: the practice over within 3 s, no
        /// fighter standing, the player's own body in control on the ground, the mission out of battle mode.</summary>
        private IEnumerable<float> ArenaLeaveArms(ArenaPractice practice, ArenaPocket pocket, Agent master, bool isRing, Vec3 door, Vec2 outward, Settlement town)
        {
            const string Key = "arena_leave_forfeit";
            string was = BattleSettings.Raw(Key);
            try
            {
                BattleSettings.Override(Key, "0");
                Record("-- the leave step, arm A: as shipped (arena_leave_forfeit=0)");
                foreach (float s in ArenaLeave(practice, pocket, master, isRing, door, outward, false)) yield return s;
                foreach (float s in BackIntoArena(town, door, outward)) yield return s;
                Interiors.InteriorInfo arena = ArenaPocket.ArenaOf(town.StringId);
                Agent master2 = arena != null ? ArenaMasterOf(arena) : null;
                BattleSettings.Override(Key, "1");
                Record("-- the leave step, arm B: arena_leave_forfeit=1");
                Check(arena != null && master2 != null, $"arm B: back in {town.Name}'s arena with its master ({arena?.Scene ?? "not in"})");
                if (arena != null && master2 != null) foreach (float s in ArenaLeave(practice, pocket, master2, isRing, door, outward, true)) yield return s;
            }
            finally { BattleSettings.Override(Key, was); }
        }

        /// <summary>In again by the arena door's own prompt when the player is outside it (arm A of the leave step left it).</summary>
        private IEnumerable<float> BackIntoArena(Settlement town, Vec3 door, Vec2 outward)
        {
            if (ArenaPocket.ArenaOf(town.StringId) != null) yield break;
            InteractionHub hub = InteractionHub.Instance;
            Agent me = _world.MainAgent;
            if (hub == null || me == null) yield break;
            Vec2 stand = door.AsVec2 + outward * 1.6f;
            me.TeleportToPosition(new Vec3(stand.x, stand.y, door.z + 0.2f));
            me.LookDirection = new Vec3(-outward.x, -outward.y, 0f);
            yield return 2f;
            UsableMissionObject use = null;
            for (int i = 0; i < 40 && (use = DoorUsePoint(door)) == null; i++) yield return 0.5f;
            for (int tries = 0; tries < 3 && use != null && ArenaPocket.ArenaOf(town.StringId) == null; tries++)
            {
                hub.TryInteract(use);
                for (int i = 0; i < 120 && ArenaPocket.ArenaOf(town.StringId) == null; i++) yield return 0.5f;
            }
            Record($"  back into the arena by its door: {ArenaPocket.ArenaOf(town.StringId) != null}");
            yield return 3f;
        }

        private IEnumerable<float> ArenaLeave(ArenaPractice practice, ArenaPocket pocket, Agent master, bool isRing, Vec3 door, Vec2 outward, bool fix)
        {
            string arm = fix ? "arm B" : "arm A";
            if (master == null || !master.IsActive()) { Check(false, $"{arm}: the arena master is there"); yield break; }
            foreach (float s in StepBeside(master, Vec2.Invalid, 1.8f)) yield return s;
            string[] way = { "arena_master_ask_for_practice_fight_fight", "arena_master_enter_practice_fight_confirm", "arena_join_fight" };
            foreach (float s in RealTalk(master, o2 => way.Contains(o2.Id), new List<string>())) yield return s;
            for (int i = 0; i < 12 && !practice.Active; i++) yield return 0.5f;
            Check(practice.Active, $"{arm}: a practice began from the master's talk");
            if (!practice.Active) yield break;
            yield return 4f;
            Agent body = practice.Body, world = pocket.Stashed;
            Vec3 bodyAt = body?.Position ?? Vec3.Invalid;
            float worldZ0 = world != null && world.IsActive() ? world.Position.z : float.NaN;
            if (isRing)
            {
                Record($"  {arm}: the arena body put 40 m outside the arena's door (Sargot's ring has no wall)");
                body?.TeleportToPosition(Ground(door.AsVec2 + outward * 40f));
            }
            else
            {
                SimInput sim = SimInput.Install();
                Check(sim != null, $"{arm}: simulated keys installed");
                if (sim != null)
                {
                    sim.Press(InputKey.LeftControl, 12);
                    yield return 0.05f;
                    sim.Press(InputKey.E, 3);
                    yield return 0.5f;
                    sim.ReleaseAll();
                    SimInput.Uninstall();
                }
                Record($"  {arm}: Ctrl+E pressed inside the pocket arena");
            }
            for (int i = 0; i < 6 && practice.Active; i++) yield return 0.5f;
            yield return 1f;
            if (!fix)
            {
                // The defect, as shipped: the practice runs on; in a pocket the stashed world body falls. Watched until it lies still
                // (at most 15 s), then the practice is stopped by the tests' own call so arm B can begin.
                bool running = practice.Active;
                float last = float.NaN, worldZ = float.NaN;
                for (int i = 0; i < 30; i++)
                {
                    yield return 0.5f;
                    worldZ = world != null && world.IsActive() ? world.Position.z : float.NaN;
                    if (!float.IsNaN(last) && Math.Abs(worldZ - last) < 0.05f && i >= 8) break;
                    last = worldZ;
                }
                int fighters = pocket.Fighters.Count(a => a != null && a.IsActive() && a.IsHuman && a != body);
                Record($"  {arm}: practice still running {running}; the stashed world body z {worldZ0:F1} -> {worldZ:F1} ({worldZ0 - worldZ:F0} m down), " +
                       $"{(world != null && world.IsActive() ? OverGround(world.Position).ToString("F1") + " m over the ground" : "gone")}; {fighters} opponents still in the fight");
                Check(running, $"{arm}: as shipped leaving does not end the practice (the defect)");
                if (!isRing) Check(!float.IsNaN(worldZ0) && (float.IsNaN(worldZ) || worldZ0 - worldZ > 10f), $"{arm}: as shipped the stashed world body falls from the hidden pocket ({worldZ0 - worldZ:F0} m)");
                practice.Stop();
                // (Stop ends it as a finished practice: the player put by the arena master and his talk begun. In a pocket the master
                // stands in the hidden pocket, so in this same step the player goes back to the street before the door, and the talk ends.)
                Agent back = _world.MainAgent;
                if (!isRing && back != null) back.TeleportToPosition(Ground(door.AsVec2 + outward * 3f));
                var cm = Campaign.Current.ConversationManager;
                if (cm.IsConversationInProgress) cm.EndConversation();
                yield return 2f;
                back = _world.MainAgent;
                Record($"  {arm}: practice stopped by the test; the player's agent at ({back?.Position.x:F0},{back?.Position.y:F0},{back?.Position.z:F1}), mode {_world.Mode}");
                yield break;
            }
            Agent me = _world.MainAgent;
            int standing = pocket.Fighters.Count(a => a != null && a.IsActive() && a.IsHuman);
            float over = me != null ? OverGround(me.Position) : float.NaN;
            Record($"  {arm}: practice active {practice.Active}; fighters standing {standing}; the player's agent {me?.Name} at ({me?.Position.x:F0},{me?.Position.y:F0},{me?.Position.z:F1}), {over:F2} m over the ground, " +
                   $"{(bodyAt.IsValid && me != null ? (me.Position - bodyAt).Length.ToString("F0") : "?")} m from where the arena body fought; stashed {pocket.Stashed != null}; mode {_world.Mode}");
            Check(!practice.Active, $"{arm}: leaving ended the practice (a forfeit)");
            Check(standing == 0, $"{arm}: no arena fighter left standing ({standing})");
            Check(me != null && me.Controller == AgentControllerType.Player && pocket.Stashed == null && me != body, $"{arm}: the player's own agent back in control");
            Check(!float.IsNaN(over) && Math.Abs(over) < 1.5f, $"{arm}: the player stands on the ground ({over:F2} m over it), not in a hidden pocket");
            Check(_world.Mode != MissionMode.Battle, $"{arm}: the mission out of battle mode ({_world.Mode})");
        }

    }
}
