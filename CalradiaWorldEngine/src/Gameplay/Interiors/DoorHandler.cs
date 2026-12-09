using CalradiaWorldEngine.Gameplay.Interaction;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Interiors
{
    /// <summary>
    /// "Enter" on a settlement's door and "Leave" on an interior's exit, through the interaction framework. Both are the
    /// native passage prefabs' PassageUsePoint (a town's _barrier_passage_tavern / _castle / _prison, an interior's
    /// _barrier_passage_center): the native focus system already targets them, but their own use is off in the open world
    /// (no LocationEncounter, so no ToLocation) -- and would end the mission -- so the hub hands the use key to this.
    /// </summary>
    public class DoorHandler : IInteractionHandler
    {
        public string Id => "door";

        public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
        {
            verb = null;
            if (!(target is UsableMissionObject door) || !door.GameEntity.IsValid || Interiors.Loader == null) return false;
            Mission m = Mission.Current;
            if (m == null || m.Mode == MissionMode.Battle || m.Mode == MissionMode.Conversation || m.Mode == MissionMode.Deployment) return false;
            Vec3 at = door.GameEntity.GlobalPosition;
            // Portal doors: a ready interior is walked into through its doorway; this stays as the fallback for a doorway
            // a walker cannot reach (town_EN1's dungeon: something stops the player 1.2 m short of the door).
            if (Interiors.IsInside)
            {
                InteriorInfo i = Interiors.Current;
                if (i == null || !i.ExitDoor.IsValid || (i.ExitDoor - at).Length > 3f) return false;
                verb = new TextObject("{=!}Leave");
                return true;
            }
            var near = Interiors.DoorNear(at, 3f);
            if (!near.HasValue) return false;
            verb = Interiors.IsClosedRoom(near.Value.Settlement, near.Value.Location) ? new TextObject("{=!}The " + Name(near.Value.Location) + " door (shut)")
                                                               : new TextObject("{=!}Enter the " + Name(near.Value.Location));
            return true;
        }

        public bool Interact(Agent player, IFocusable target)
        {
            if (!(target is UsableMissionObject door)) return false;
            if (Interiors.IsInside) return Interiors.Loader.Exit();   // (held while Interiors.ExitHold says so)
            var near = Interiors.DoorNear(door.GameEntity.GlobalPosition, 3f);
            if (!near.HasValue) return false;
            if (Interiors.IsClosedRoom(near.Value.Settlement, near.Value.Location)) return Shut(near.Value.Settlement, near.Value.Location);
            EnterResult r = Interiors.Enter(near.Value.Settlement, near.Value.Location);
            if (r == EnterResult.Loading) InformationManager.DisplayMessage(new InformationMessage($"The {Name(near.Value.Location)} is not ready yet -- going in shortly."));
            return r == EnterResult.Entered || r == EnterResult.Loading;
        }

        public static int ShutTries;
        private static float _lastShut = -100f;

        /// <summary>interiors_closed: a shut door. At the hall and dungeon, where native would refuse the player, the guards
        /// answer and take a bribe as before (after which the hall's people come out to the door); otherwise a line.</summary>
        private static bool Shut(string settlement, string location)
        {
            ShutTries++;
            if ((location == "lordshall" || location == "prison") && !InteriorAccess.Check(settlement, location).Allowed)
            {
                InteriorAccess.TryPass(settlement, location);
                return true;
            }
            float now = Mission.Current?.CurrentTime ?? 0f;
            if (now - _lastShut < 3f) return true;
            _lastShut = now;
            string line = location == "tavern" ? "The tavern's door is shut. Its keeper and patrons are out in the yard."
                : location == "lordshall" ? "The hall's doors are shut. The lord receives visitors before them."
                : "The dungeon is locked. Its prisoners are held under guard outside the door.";
            MBInformationManager.AddQuickInformation(new TextObject("{=!}" + line));
            return true;
        }

        private static string Name(string location) =>
            location == "lordshall" ? "lord's hall" : location == "prison" ? "dungeon" : location.StartsWith("house_") ? "house" : location;
    }
}
