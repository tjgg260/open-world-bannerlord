using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CalradiaWorldEngine.Gameplay.Tests;
using NavalDLC.Missions.Objects;
using NavalDLC.View.MissionViews;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Naval;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// play:helmfp (War Sails world; R-108 (a), helm_first_person): first person at a ship's helm, unforced.
    /// <list type="number">
    /// <item>On foot, the camera key (native game key 27, pressed through simulated input) puts the player in first person.</item>
    /// <item>play:setsail's own steps to sea: the port menu's Set sail boards him onto his ship at the helm.</item>
    /// <item>At the helm: still first person (War Sails set third person there before), the camera at his eyes.</item>
    /// <item>The camera key at the helm: third person with War Sails' ship camera; again: first person.</item>
    /// <item>The ballista, if the ship carries one: the DLC's aim key (game key 115) puts him in War Sails' aim view (third
    /// person, the DLC's own aim), its fire key shoots, the aim key again ends it and he is back in first person.</item>
    /// </list>
    /// Nothing is forced: every step is a key a player presses. The ship itself, if the party has none, comes from play:setsail's
    /// set-up (a ship given to the party before the port's menu), as that word always did.
    /// </summary>
    public static class HelmFpTest
    {
        public static IEnumerable<float> Run(Mission world, Action<bool, string> check, Action<string> record)
        {
            check(BattleSettings.HelmFirstPerson && HelmFirstPerson.Applied, $"helm_first_person on and patched (switch {(BattleSettings.HelmFirstPerson ? 1 : 0)}, patched {HelmFirstPerson.Applied})");
            SimInput sim = SimInput.Install();
            if (sim == null) { check(false, "simulated input"); yield break; }
            sim.KeyboardMouse = true;
            InputKey cam = KeyFor(27), aim = KeyFor(115), fire = KeyFor(9);
            record($"  keys: camera {cam}, ballista aim {aim}, fire {fire}");

            // 1. First person on foot, by the key.
            if (!world.CameraIsFirstPerson)
            {
                sim.Press(cam, 2);
                yield return 1.5f;
            }
            check(world.CameraIsFirstPerson, $"first person on foot by the camera key ({cam})");
            if (!world.CameraIsFirstPerson) yield break;

            // 2. To sea at the helm: the port menu's Set sail from the quay, as play:setsail's step 2 (no dock first).
            foreach (float w in ToSea(world, check, record)) yield return w;
            yield return 2f;
            Agent me = world.MainAgent;
            MissionShipControlView view = world.MissionBehaviors.OfType<MissionShipControlView>().FirstOrDefault();
            MissionShip ship = view?.ControllerMachine?.AttachedShip;
            check(me != null && view?.ControllerMachine != null && view.ControllerMachine.PilotAgent == me,
                  $"at the helm (the DLC's steering view has it: {view?.ControllerMachine != null}; pilot the hero {view?.ControllerMachine?.PilotAgent == me})");
            if (me == null || view?.ControllerMachine == null) yield break;

            // 3. Still first person, the camera at his eyes.
            check(world.CameraIsFirstPerson, $"first person kept on taking the helm (kept {HelmFirstPerson.KeptOnTransition} time(s))");
            check(Eye(world) < 0.6f, $"first person at the helm: the camera at the player's eyes ({Eye(world):F2} m), {HelmFirstPerson.FirstPersonTicks} first-person ticks");

            // 4. The camera key at the helm: third person with the ship camera, then first person again.
            sim.Press(cam, 2);
            yield return 2.5f;
            float back = Eye(world);
            check(!world.CameraIsFirstPerson && back > 1.5f, $"the camera key at the helm: third person ({!world.CameraIsFirstPerson}), the camera {back:F1} m from the eyes (War Sails' ship camera)");
            sim.Press(cam, 2);
            yield return 2.5f;
            check(world.CameraIsFirstPerson && Eye(world) < 0.6f, $"the camera key again: first person ({world.CameraIsFirstPerson}), the camera {Eye(world):F2} m from the eyes");

            // 5. The ballista.
            PropertyInfo rp = typeof(MissionShipControlView).GetProperty("RangedSiegeWeapon", BindingFlags.Instance | BindingFlags.NonPublic);
            FieldInfo af = typeof(MissionShipControlView).GetField("IsAimingWithRangedWeapon", BindingFlags.Instance | BindingFlags.NonPublic);
            object weapon = rp?.GetValue(view);
            if (weapon == null || af == null)
            {
                // A hard FAIL, not a note: the set-up fits fore_ballista, so no weapon here means the proof is missing (R-108 merge gate).
                check(false, $"the ballista: {ship?.ShipOrigin?.Hull?.StringId} carries none here (weapon {(weapon != null ? "found" : "none")}, aim flag {(af != null ? "found" : "NOT found")})");
            }
            else
            {
                int switches = HelmFirstPerson.AimSwitches;
                sim.Press(aim, 2);
                yield return 2f;
                bool aiming = (bool)af.GetValue(view);
                check(aiming && !world.CameraIsFirstPerson && HelmFirstPerson.AimSwitches == switches + 1,
                      $"the aim key ({aim}): aiming {aiming}, in War Sails' third-person aim view ({!world.CameraIsFirstPerson}), switched {HelmFirstPerson.AimSwitches - switches}");
                int shotsBefore = Missiles(world);
                sim.Press(fire, 2);
                yield return 1.5f;
                record($"  the fire key ({fire}) while aiming: missiles in the air {shotsBefore} -> {Missiles(world)}");
                yield return 3f;
                sim.Press(aim, 2);
                yield return 2f;
                check(!(bool)af.GetValue(view) && world.CameraIsFirstPerson && Eye(world) < 0.6f,
                      $"the aim key again: aiming {(bool)af.GetValue(view)}, back in first person ({world.CameraIsFirstPerson}), the camera {Eye(world):F2} m from the eyes");
            }
            check(world.MainAgent != null && world.MainAgent.IsActive(), "the player alive and in the world");
        }

        /// <summary>play:setsail's step 2, with the quay looked for from the shipyard row the dock uses (PortQuays.Quay) before the
        /// port's map position: run 20261116_024505 found no land within 160 m of Charas's PortPosition. The set-up as play:setsail's:
        /// a ship for the party if it has none, the fleet anchored at the nearest port town, the hero at its gate while it streams.</summary>
        private static readonly string[] OpenSeaPorts = { "town_A4", "town_A6", "town_ES1", "town_ES3", "town_EW4" };

        private static IEnumerable<float> ToSea(Mission world, Action<bool, string> check, Action<string> record)
        {
            Agent me = world.MainAgent;
            Vec2 here = LivingWorld.SceneToMap(me.Position.AsVec2);
            // A port that joins the open sea at ship depth (S5's ports_sea_cwe_naval_hyw.tsv) and docked from its berth in run
            // 20261115_231339: Charas, the nearest port to Sargot, has no way out at ship depth (tracker row 37).
            Settlement port = Settlement.All
                .Where(s => s.IsTown && s.HasPort && OpenSeaPorts.Contains(s.StringId)).OrderBy(s => (s.PortPosition.ToVec2() - here).Length).FirstOrDefault();
            check(port != null, $"a port town: {port?.Name}");
            if (port == null) yield break;
            MobileParty party = MobileParty.MainParty;
            if (party.Ships.Count == 0)
                ChangeShipOwnerAction.ApplyByProduction(PartyBase.MainParty, new Ship(MBObjectManager.Instance.GetObject<ShipHull>("nord_mediumballista_ship")
                                                                                  ?? MBObjectManager.Instance.GetObject<ShipHull>("northern_medium_ship")));
            // (the Battle Knarr: a hull that mounts a ballista, for step 5; run 20261116_073028's northern_medium_ship has none)
            // Its fore slot is empty as built (run 20261121_152347: "carries none here"): fit War Sails' own fore_ballista piece
            // (ship_slots.xml: the fore slot takes it), as a shipyard would. Test set-up only.
            ShipUpgradePiece ballista = MBObjectManager.Instance.GetObject<ShipUpgradePiece>("fore_ballista");
            foreach (Ship s in party.Ships)
            {
                string tag = s.HasSlot("fore") ? "fore" : s.HasSlot("medium_fore") ? "medium_fore" : null;
                if (ballista == null || tag == null || s.GetPieceAtSlot(tag) != null) continue;
                s.AddToUnlockedPieces(ballista);
                s.EquipUpgradePiece(tag, ballista);
                record($"  set-up: {s.ShipHull?.StringId} fitted with fore_ballista at slot '{tag}' (now {s.GetPieceAtSlot(tag)?.StringId ?? "none"})");
            }
            party.Anchor.Settlement = port;
            Vec2 portAt = LivingWorld.MapToScene(port.PortPosition.ToVec2());
            Vec2 gateAt = LivingWorld.MapToScene(port.GatePosition.ToVec2());
            Vec2 rowAt = PortQuays.Quay(port);
            me.TeleportToPosition(new Vec3(gateAt.x, gateAt.y, world.Scene.GetTerrainHeight(gateAt, true) + 0.5f));
            NavalPortStreamer.Instance?.Refresh(port);
            Vec3 quay = Vec3.Invalid;
            string from = "";
            for (int i = 0; i < 40 && !quay.IsValid; i++)
            {
                yield return 0.5f;
                quay = Ferry.Land(rowAt, gateAt);
                from = "the shipyard row";
                if (!quay.IsValid) { quay = Ferry.Land(portAt, gateAt); from = "the port position"; }
            }
            check(quay.IsValid, $"the quay by {port.Name}'s port (from {from}, {(rowAt - portAt).Length:F0} m apart)");
            if (!quay.IsValid) yield break;
            me = world.MainAgent;
            me.TeleportToPosition(quay + new Vec3(0f, 0f, 0.5f));
            yield return 4f;
            int boarded = NavalAtSea.Boarded;
            party.SetSailAtPosition(port.PortPosition);   // native's "Set sail"
            for (int i = 0; i < 20 && NavalAtSea.Boarded == boarded; i++) yield return 0.5f;
            yield return 2f;
            check(NavalAtSea.Boarded > boarded && party.IsCurrentlyAtSea, $"set sail: {NavalAtSea.Last}; at sea {party.IsCurrentlyAtSea}");
        }

        private static float Eye(Mission world)
        {
            var ms = TaleWorlds.ScreenSystem.ScreenManager.TopScreen as TaleWorlds.MountAndBlade.View.Screens.MissionScreen;
            Agent me = world.MainAgent;
            if (ms?.CombatCamera == null || me == null) return float.MaxValue;
            return (ms.CombatCamera.Position - me.GetEyeGlobalPosition()).Length;
        }

        private static int Missiles(Mission world) => world.MissilesList?.Count() ?? 0;

        /// <summary>The keyboard (or mouse) key bound to a game key id, in whichever category registers it.</summary>
        private static InputKey KeyFor(int id)
        {
            foreach (GameKeyContext c in HotKeyManager.GetAllCategories())
            {
                if (c == null) continue;
                foreach (GameKey g in c.RegisteredGameKeys)
                    if (g != null && g.Id == id && g.KeyboardKey != null) return g.KeyboardKey.InputKey;
            }
            return InputKey.Invalid;
        }
    }
}
