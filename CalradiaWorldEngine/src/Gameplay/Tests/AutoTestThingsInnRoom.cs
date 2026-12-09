using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Logic;
using CalradiaWorldEngine.Gameplay.Wilderness;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>"play:things_innroom" (R-88, ROADSIDE_INNS.md "Rooms inside the valley's inns"; launch with set:inn_rooms=1): the room inside one of the valley's inns
        /// (the inn by Wayhyll, lp_inn_6, if this world has it) as a player meets it: come up to the inn at dusk, the room set out inside its house before he reaches
        /// the door, the door's own prompt by the use key, in through it, the keeper, the maid, the musician and the drinkers inside on the room's own navmesh, the
        /// tavern's board and music in the room, out again, and the room taken down once he rides off. Four stills for the evening's pictures (screens/things_town):
        /// the door, the hall from the door, the bar, the room from the hearth. Forced: the hour (dusk), the player put 120 m out (the ride itself is R1's).</summary>
        private IEnumerable<float> ThingsInnRoom()
        {
            InnRooms rooms = InnRooms.Instance;
            InteractionHub hub = InteractionHub.Instance;
            Record($"  inn_rooms={(BattleSettings.InnRooms ? 1 : 0)}; alive_tavern_inns={(BattleSettings.AliveTavernInns ? 1 : 0)}; alive_tavern_inn_extras={(BattleSettings.AliveTavernInnExtras ? 1 : 0)}; " +
                   $"wilderness={(BattleSettings.Wilderness ? 1 : 0)}");
            if (rooms == null || hub == null) { Fail("inn rooms or the interaction hub is missing"); yield break; }
            Record($"  {rooms.Inns.Count} inns with a room: {string.Join(", ", rooms.Inns.Select(i => $"{i.Id} ({i.Model}{(i.Shut ? ", shut" : "")})"))}");
            Check(rooms.Inns.Count > 0, "the world's inns with a room design were found (custom asset placements matched to their sites)");
            InnRooms.Inn inn = rooms.Inns.FirstOrDefault(i => i.Id == "lp_inn_6" && !i.Shut) ?? rooms.Inns.FirstOrDefault(i => !i.Shut && i.Kind == "inn") ?? rooms.Inns.FirstOrDefault(i => !i.Shut);
            if (inn == null) { Fail("no inn room that opens"); yield break; }
            foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;
            CampaignTicker.ForcedHour = 19.5f;   // dusk: the inn's people go in

            // 120 m out, on the side the door faces (unknown until the room stands: any side that has ground), then to the door.
            Agent me = _world.MainAgent;
            Vec2 from = inn.At + new Vec2(0f, -1f) * 120f;
            me.TeleportToPosition(Ground(from));
            InnRooms.Shown room = null;
            for (int i = 0; i < 60 && (room = rooms.RoomFor(inn.Id)) == null && !inn.Shut; i++) yield return 0.5f;
            if (inn.Shut) { Fail($"{inn.Id} stays shut (see the log's inn rooms line: the ground inside is too high)"); CampaignTicker.ForcedHour = -1f; yield break; }
            Check(room != null, $"the room inside {inn.Id} was set out before the player reached the door ({rooms.LastReport})");
            if (room == null) { CampaignTicker.ForcedHour = -1f; yield break; }
            Check(rooms.LastReport.Contains("spots on the room's navmesh") && !rooms.LastReport.Contains("(off:"), $"every spot and the inside door stand on the room's own navmesh: {rooms.LastReport}");
            Check(room.OutsideAt.IsValid, "the outside door spot is on the world's navmesh");

            // The door, from outside: a still, then its prompt and the step in.
            Vec3 outside = room.OutsideAt.IsValid ? room.OutsideAt : room.World(room.Room.OutX, room.Room.OutY);
            Vec3 door = room.DoorOut != null ? room.DoorOut.GameEntity.GlobalPosition : room.World(room.Room.InX, room.Room.WallY);
            Vec2 outward = (outside.AsVec2 - door.AsVec2).Normalized();
            foreach (float s in StillShot("inn_door_" + inn.Id, Ground(door.AsVec2 + outward * 9f + outward.LeftVec() * 3f) + new Vec3(0f, 0f, 1.7f), door + new Vec3(0f, 0f, 1.6f))) yield return s;
            me = _world.MainAgent;
            me.TeleportToPosition(outside + new Vec3(0f, 0f, 0.2f));
            me.LookDirection = new Vec3(-outward.x, -outward.y, 0f);
            yield return 1.5f;
            string prompt = room.DoorOut != null ? hub.Prompt(room.DoorOut) : null;
            Check(prompt != null && prompt.Contains("Enter"), $"the inn's door offers \"{prompt}\" (the door point {(room.DoorOut != null ? "set" : "MISSING")})");
            if (prompt == null) { CampaignTicker.ForcedHour = -1f; yield break; }
            hub.TryInteract(room.DoorOut);
            yield return 1f;
            me = _world.MainAgent;
            Check(rooms.PlayerInside && room.Holds(me.Position), $"in through the door (inside {rooms.PlayerInside}; {(me.Position - door).Length:F1} m from the door)");
            if (!rooms.PlayerInside) { CampaignTicker.ForcedHour = -1f; yield break; }
            float floor = room.World(0f, 0f).z;
            Check(Math.Abs(me.Position.z - floor) < 0.4f, $"the player stands on the room's floor ({me.Position.z - floor:+0.00;-0.00} m off it; the floor {room.Rise:F2} m over the house's base)");
            yield return 3f;   // (the tavern sets its music and board in once the room is ready: every 3 s)

            // Who is inside, on the floor.
            me = _world.MainAgent;
            var cast = _world.Agents.Where(a => a.IsActive() && a.IsHuman && !a.IsMainAgent && room.Holds(a.Position)).ToList();
            Record($"  inside ({cast.Count}): {string.Join(", ", cast.Select(a => $"{(a.Character as CharacterObject)?.Occupation} {a.Position.z - floor:+0.0;-0.0}"))}");
            Check(cast.Any(a => (a.Character as CharacterObject)?.Occupation == Occupation.Tavernkeeper), "the keeper is inside");
            Check(cast.Count >= 3, $"three or more people inside at dusk ({cast.Count})");
            Check(cast.All(a => Math.Abs(a.Position.z - floor) < 1.0f), $"everyone stands or sits on the floor ({cast.Count(a => Math.Abs(a.Position.z - floor) >= 1.0f)} off it by a metre or more)");
            TavernLife tl = TavernLife.Instance;
            if (inn.Kind == "inn" && tl != null && BattleSettings.AliveTavernInns)
            {
                Check(TavernLife.PlayerAtTavern, $"the tavern's things know the player is at a tavern (inn open {tl.InnOpen})");
                Check(tl.LastReport.Contains("in the room inside the house"), $"the tavern set its music and board inside: {tl.LastReport}");
                Agent patron = cast.FirstOrDefault(a => TavernBrawl.IsPatron(a));
                string pp = patron != null ? hub.Prompt(patron) : null;
                Check(patron != null && pp != null, $"a patron inside can be spoken to (\"{pp}\")");
            }
            Agent keeper = cast.FirstOrDefault(a => (a.Character as CharacterObject)?.Occupation == Occupation.Tavernkeeper);
            if (keeper != null)
            {
                string kp = hub.Prompt(keeper);
                Check(kp != null, $"the keeper answers the use key (\"{kp}\")");
            }

            // The evening's pictures from inside.
            me = _world.MainAgent;
            Vec3 eye = me.GetEyeGlobalPosition();
            InnRoomRules.Room r = room.Room;
            float midX = (r.Inner.X0 + r.Inner.X1) / 2f, midY = (r.Inner.Y0 + r.Inner.Y1) / 2f;
            foreach (float s in StillShot("inn_hall_" + inn.Id, eye, room.World(midX, r.Inner.Y1 - 1f, 1.4f))) yield return s;
            InnRoomRules.Spot ks = r.Spots.FirstOrDefault(q => q.Role == "keeper");
            if (ks != null) foreach (float s in StillShot("inn_bar_" + inn.Id, room.World(ks.X + 3.2f, ks.Y - 1.2f, 1.65f), room.World(ks.X, ks.Y, 1.3f))) yield return s;
            InnRoomRules.Prop hearth = r.Props.FirstOrDefault(p => p.Tag == "hearth");
            if (hearth != null) foreach (float s in StillShot("inn_hearth_" + inn.Id, room.World(hearth.X - 1.6f, hearth.Y - 1.0f, 1.65f), room.World(r.InX, r.InY, 1.4f))) yield return s;

            // Out again.
            prompt = room.DoorIn != null ? hub.Prompt(room.DoorIn) : null;
            Check(prompt != null && prompt.Contains("Leave"), $"the door inside offers \"{prompt}\"");
            if (prompt != null) hub.TryInteract(room.DoorIn);
            yield return 1f;
            me = _world.MainAgent;
            Check(!rooms.PlayerInside && !room.Holds(me.Position) && (me.Position - outside).Length < 3f, $"out through the door ({(me.Position - outside).Length:F1} m from the outside spot)");

            // Ride off: the room comes down and its people go back out.
            me.TeleportToPosition(Ground(inn.At + new Vec2(0f, -1f) * 260f));
            for (int i = 0; i < 20 && rooms.Current != null; i++) yield return 0.5f;
            Check(rooms.Current == null, "the room was taken down once the player was away");
            Record($"  rooms set out this game {InnRooms.RoomsSetOut}, entries {InnRooms.Entries}");
            CampaignTicker.ForcedHour = -1f;
        }
    }
}
