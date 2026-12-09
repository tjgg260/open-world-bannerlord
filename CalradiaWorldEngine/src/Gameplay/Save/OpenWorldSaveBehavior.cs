using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Save
{
    /// <summary>
    /// What a save needs beyond the campaign: whether the player was in the open world, and exactly where they stood
    /// and faced (the main party's map position already follows them, but only to map precision). Loading such a save
    /// opens the world again in place (<see cref="GameplayHost.OnApplicationTick"/> -> <see cref="TryReopen"/>).
    /// </summary>
    public class OpenWorldSaveBehavior : CampaignBehaviorBase
    {
        private bool _inWorld;
        private float _x, _y, _z, _dx, _dy = 1f;
        private string _scene = "";
        private bool _aboard;
        private float _shipX, _shipY, _shipDx, _shipDy;

        /// <summary>Forgets a pending reopen (GameplayHost: a new game, the game ending), so it cannot leak into the
        /// next campaign.</summary>
        internal static void Reset()
        {
            PendingOpen = false;
            PendingSpawn = null;
            PendingFacing = new Vec2(0f, 1f);
            _pendingShip = false;
            _otherWorld = null;
        }

        private static string _otherWorld;

        /// <summary>Gameplay/Start/WindowStart (window_guard), as the world opens: the scene a loaded save was made in when it is another world's (once); null otherwise.</summary>
        internal static string TakeOtherWorld()
        {
            string w = _otherWorld;
            _otherWorld = null;
            return w;
        }

        /// <summary>Gameplay/Start/WindowStart (window_guard): a saved spot beyond the world's land is not used (the party's place, moved into the land, instead).</summary>
        internal static void DropSpawn()
        {
            PendingSpawn = null;
            _pendingShip = false;
        }

        private static bool _pendingShip;
        private static Vec2 _pendingShipAt, _pendingShipHeading;

        /// <summary>Gameplay/Naval/NavalAtSea, after a load at sea: the ship's place and heading as saved (once).</summary>
        public static bool TakeShip(out Vec2 at, out Vec2 heading)
        {
            at = _pendingShipAt;
            heading = _pendingShipHeading;
            bool had = _pendingShip;
            _pendingShip = false;
            return had;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool ShipUnderPlayer(Mission world, out Vec2 at, out Vec2 heading) => Naval.NavalAtSea.ShipUnderPlayer(world, out at, out heading);

        /// <summary>Set by a load: the world is to be reopened, the player put here.</summary>
        public static Vec3? PendingSpawn { get; private set; }
        public static Vec2 PendingFacing { get; private set; } = new Vec2(0f, 1f);
        public static bool PendingOpen { get; private set; }
        public static int Reopened { get; private set; }

        public override void RegisterEvents()
        {
            CampaignEvents.OnSaveOverEvent.AddNonSerializedListener(this, OnSaveOver);
        }

        /// <summary>A save made from the world into the campaign's active slot makes the slot the world's own
        /// (<see cref="SaveService.SlotIsOurs"/>: a quicksave may go over it without asking).</summary>
        private void OnSaveOver(bool success, string name)
        {
            if (success && _inWorld && name != null && name == MBSaveLoad.ActiveSaveSlotName) SaveService.SlotIsOurs = true;
        }

        public override void SyncData(IDataStore dataStore)
        {
            if (dataStore.IsSaving)
            {
                // In the world is the world running, whatever the player's agent is doing (knocked down, between
                // respawns). Where: the agent; inside an interior (a pocket above the settlement), just outside its
                // door; with no agent, the main party's place.
                Mission world = Context.OpenWorldCampaignContext.Current?.Mission;
                _inWorld = world != null;
                _scene = _inWorld ? world.SceneName : "";
                if (_inWorld)
                {
                    Vec3 p = WhereToSave(world, out Vec2 d);
                    _x = p.x; _y = p.y; _z = p.z;
                    if (d.LengthSquared > 0.01f) { d = d.Normalized(); _dx = d.x; _dy = d.y; }
                }
                _aboard = _inWorld && Naval.NavalWorld.Enabled && ShipUnderPlayer(world, out Vec2 shipAt, out Vec2 shipHeading) && Keep(shipAt, shipHeading);
            }
            dataStore.SyncData("cwe_in_world", ref _inWorld);
            dataStore.SyncData("cwe_x", ref _x);
            dataStore.SyncData("cwe_y", ref _y);
            dataStore.SyncData("cwe_z", ref _z);
            dataStore.SyncData("cwe_dx", ref _dx);
            dataStore.SyncData("cwe_dy", ref _dy);
            dataStore.SyncData("cwe_scene", ref _scene);
            dataStore.SyncData("cwe_aboard", ref _aboard);
            dataStore.SyncData("cwe_ship_x", ref _shipX);
            dataStore.SyncData("cwe_ship_y", ref _shipY);
            dataStore.SyncData("cwe_ship_dx", ref _shipDx);
            dataStore.SyncData("cwe_ship_dy", ref _shipDy);
            if (dataStore.IsLoading)
            {
                Reset();
                PendingOpen = _inWorld;
                // A position is only good in the scene it was saved in (another world build: the party's place).
                bool sameScene = string.IsNullOrEmpty(_scene) || _scene == LivingWorld.Scene;
                PendingSpawn = _inWorld && sameScene ? new Vec3(_x, _y, _z) : (Vec3?)null;
                PendingFacing = new Vec2(_dx, _dy);
                _pendingShip = _aboard && _inWorld && sameScene;
                _pendingShipAt = new Vec2(_shipX, _shipY);
                _pendingShipHeading = new Vec2(_shipDx, _shipDy);
                _otherWorld = _inWorld && !sameScene ? _scene : null;
                if (_inWorld) SaveService.SlotIsOurs = true;   // (a save made in the world; one made on the campaign map is the player's to replace)
                if (_inWorld) Log.Info($"save: this save was made in the open world ({_scene}) at ({_x:F0},{_y:F0}) -- reopening it {(sameScene ? "there" : $"at the party's place ({LivingWorld.Scene} now)")}");
            }
        }

        private bool Keep(Vec2 shipAt, Vec2 shipHeading)
        {
            _shipX = shipAt.x; _shipY = shipAt.y; _shipDx = shipHeading.x; _shipDy = shipHeading.y;
            return true;
        }

        /// <summary>Where a save made now puts the player back: their agent; inside an interior (a pocket above the
        /// settlement), just outside its door; with no agent (knocked down), the main party's place.</summary>
        internal static Vec3 WhereToSave(Mission world, out Vec2 facing)
        {
            facing = Vec2.Zero;
            Agent me = world.MainAgent;
            Interiors.InteriorInfo inside = Interiors.Interiors.Current;
            if (inside != null)
            {
                var door = Interiors.Interiors.DoorFrame(inside.SettlementId, inside.LocationId);
                if (door != null) facing = door.Value.Outward;
                return inside.OutsideDoor;
            }
            if (me != null && me.IsActive())
            {
                facing = me.LookDirection.AsVec2;
                return me.Position;
            }
            Vec2 p = LivingWorld.MapToScene(TaleWorlds.CampaignSystem.Party.MobileParty.MainParty.Position.ToVec2());
            return new Vec3(p.x, p.y, 0f);
        }

        /// <summary>After a load: back into the world once the campaign map is up.</summary>
        internal static void TryReopen()
        {
            if (!PendingOpen || Campaign.Current == null || Mission.Current != null) return;
            if (!(Game.Current?.GameStateManager.ActiveState is TaleWorlds.CampaignSystem.GameState.MapState)) return;
            PendingOpen = false;
            Reopened++;
            try
            {
                LivingWorld.OpenWorldMission();
            }
            catch (System.Exception e)
            {
                Log.Info("save: reopening the open world failed: " + e);
            }
        }

        /// <summary>OpenWorldPlayer's spawn point after a load (once).</summary>
        public static Vec2? TakeSpawn(out Vec2 facing)
        {
            facing = PendingFacing;
            if (PendingSpawn == null) return null;
            Vec2 at = PendingSpawn.Value.AsVec2;
            PendingSpawn = null;
            return at;
        }
    }
}
