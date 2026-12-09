using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:controls (playtest 2, 2026-10-16): the order menu as the controller opens it (the native order view's data:
        /// initialised, formations selected, order sets offered), and getting off and back on the player's horse -- in the
        /// open, then inside a town -- by the same calls the use key makes, with the native conditions logged.
        /// </summary>
        private IEnumerable<float> Controls()
        {
            // 1. The order view.
            MissionBehavior ui = _world.MissionBehaviors.FirstOrDefault(b => b.GetType().Name == "MissionGauntletSingleplayerOrderUIHandler");
            Check(ui != null, $"the native order view is in the world ({ui?.GetType().Name ?? "MISSING"})");
            if (ui != null)
            {
                bool initialised = (bool?)AccessTools.Field(ui.GetType(), "_isInitialized")?.GetValue(ui) ?? false;
                object vm = AccessTools.Field(ui.GetType(), "_dataSource")?.GetValue(ui);
                Check(initialised, $"the order view initialised (OnMissionScreenActivate ran): {initialised}");
                if (vm != null)
                {
                    MobileParty.MainParty.MemberRoster.AddToCounts(Hero.MainHero.Culture.BasicTroop, 6);
                    yield return 8f;   // (the column spawns into its formation)
                    AccessTools.Method(vm.GetType(), "OpenToggleOrder").Invoke(vm, new object[] { false, true });
                    yield return 0.5f;
                    bool shown = (bool)AccessTools.Property(vm.GetType(), "IsToggleOrderShown").GetValue(vm);
                    var sets = (IList)AccessTools.Property(vm.GetType(), "OrderSets").GetValue(vm);
                    int selected = _world.PlayerTeam.PlayerOrderController.SelectedFormations.Count;
                    Check(shown && sets != null && sets.Count > 0 && selected > 0 && _world.IsOrderMenuOpen,
                          $"the order menu opens as L1 opens it: shown {shown}, {sets?.Count ?? 0} order sets, {selected} formations selected, mission order menu open {_world.IsOrderMenuOpen}");
                    // The order view takes the gamepad only when the scene layer or its own layer is hit this frame
                    // (GauntletOrderUIHandler.TickInput); a layer above them taking mouse buttons would take the hit, and the
                    // pad's X / circle would do nothing (playtest round 2). The layers as they stand, top first:
                    var layers = TaleWorlds.ScreenSystem.ScreenManager.SortedLayers.AsEnumerable().Reverse()
                        .Where(l => l != null && l.IsActive)
                        .Select(l => $"{l.Name}{(l.IsHitThisFrame ? " HIT" : "")}{(l.IsFocusLayer ? " focus" : "")} [{l.InputUsageMask}]").ToList();
                    Record($"  layers with the order menu open (top first): {string.Join(", ", layers)}; first hit {TaleWorlds.ScreenSystem.ScreenManager.FirstHitLayer?.Name ?? "none"}, " +
                           $"focused {TaleWorlds.ScreenSystem.ScreenManager.FocusedLayer?.Name ?? "none"}");
                    AccessTools.Method(vm.GetType(), "TryCloseToggleOrder").Invoke(vm, new object[] { false });
                    yield return 0.5f;
                    Record($"  closed: mission order menu open {_world.IsOrderMenuOpen}");
                }
            }

            // 2. Off the horse and back on: in the open, then in a town.
            foreach (float w in Remount("in the open")) yield return w;
            Settlement town = Settlement.All.Where(s => s.IsTown).OrderBy(s => (s.Position.ToVec2() - MobileParty.MainParty.Position.ToVec2()).LengthSquared).First();
            NativeSettlementLoader loader = _world.GetMissionBehavior<NativeSettlementLoader>();
            Vec2 centre = loader != null ? loader.Centre(town.StringId) : Vec2.Invalid;
            Agent me = _world.MainAgent;
            if (centre.IsValid && me != null)
            {
                Agent horse = me.MountAgent;
                me.TeleportToPosition(Ground(centre));
                for (int i = 0; i < 20 && Settlement.CurrentSettlement != town; i++) yield return 0.5f;
                Record($"  in {town.Name}: Settlement.CurrentSettlement {Settlement.CurrentSettlement?.Name}, mounted {me.HasMount}");
                if (!me.HasMount && horse != null && horse.IsActive())
                {
                    horse.TeleportToPosition(Ground(me.Position.AsVec2 + new Vec2(1.5f, 0f)));
                    yield return 0.5f;
                    MountTrace.Install();
                    MountTrace.Trace(30);
                    MountTrace.AtFocusCheck(() => _world.OnAgentInteraction(Agent.Main, horse, -1));
                    for (int i = 0; i < 8 && !me.HasMount; i++) yield return 0.5f;
                    Record($"  in {town.Name}: up on the horse first (as the use key): {(me.HasMount ? "mounted" : "NOT mounted -- " + MountState(me, horse))}");
                }
                foreach (float w in Remount($"inside {town.Name}")) yield return w;
            }
            MountTrace.Uninstall();
            Check(WorldRunning(), "world running");
        }

        private IEnumerable<float> Remount(string where)
        {
            Agent me = _world.MainAgent;
            if (me == null || !me.HasMount) { Fail($"  {where}: the player is not mounted -- nothing to get off"); yield break; }
            Agent horse = me.MountAgent;
            MountTrace.Install();
            // (Settled in the saddle first: a dismount asked during the mount animation is ignored by the engine.)
            for (int i = 0; i < 20 && me.GetCurrentAction(0).GetName() != "act_none"; i++) yield return 0.25f;
            // Off: the use key on one's own horse, inside the controller's frame as the key's own call (a call from
            // outside it is wiped by the controller's next frame before the engine reads it).
            MountTrace.Trace(30);
            MountTrace.AtFocusCheck(() => Agent.Main.Mount(Agent.Main.MountAgent));
            for (int i = 0; i < 16 && me.HasMount; i++) yield return 0.5f;
            Check(!me.HasMount, $"{where}: off the horse ({(me.HasMount ? "STILL MOUNTED" : "on foot")})");
            if (me.HasMount) yield break;
            yield return 2f;
            Check(horse.IsActive(), $"{where}: the horse is still there ({horse.State}, {(horse.Position - me.Position).Length:F1} m away)");
            if (!horse.IsActive()) yield break;
            if ((horse.Position - me.Position).Length > 2.5f) me.TeleportToPosition(horse.Position + (me.Position - horse.Position).NormalizedCopy() * 1.5f);
            yield return 0.5f;
            Record($"  {where}: before mounting -- {MountState(me, horse)}");
            // On: the use key on the focused horse (Mission.OnAgentInteraction -> Agent.Mount), in the same place.
            MountTrace.Trace(30);
            MountTrace.AtFocusCheck(() => _world.OnAgentInteraction(Agent.Main, horse, -1));
            for (int i = 0; i < 8 && !me.HasMount; i++) yield return 0.5f;
            bool on = me.HasMount && me.MountAgent == horse;
            Check(on, $"{where}: back on the horse as the use key does it ({(on ? "mounted" : "NOT mounted")}; action0 now {me.GetCurrentAction(0).GetName()})");
            if (on)
            {
                for (int i = 0; i < 20 && me.GetCurrentAction(0).GetName() != "act_none"; i++) yield return 0.25f;   // (the mount animation done)
                yield break;
            }
            Record($"  {where}: after the failed mount -- {MountState(me, horse)}");
            // Not on: what does get the engine to mount (each tried in turn, logged).
            var tries = new List<(string What, Action Do, bool AtFocus)>
            {
                ("Agent.Mount just before the engine's agent tick", () => Agent.Main.Mount(horse), false),
                ("the horse made Mountable again", () => { horse.SetAgentFlags(horse.GetAgentFlags() | AgentFlag.Mountable); Agent.Main.Mount(horse); }, true),
                ("the horse's movement freed (no scripted move, no speed limit)", () => { horse.DisableScriptedMovement(); horse.SetMaximumSpeedLimit(-1f, false); Agent.Main.Mount(horse); }, true),
                ("from the horse's left side", () =>
                {
                    Vec2 f = horse.LookDirection.AsVec2.Normalized();
                    Agent.Main.TeleportToPosition(horse.Position + new Vec3(-f.y, f.x, 0f) * 0.9f);
                    Agent.Main.Mount(horse);
                }, true),
            };
            foreach (var t in tries)
            {
                MountTrace.Trace(30);
                if (t.AtFocus) MountTrace.AtFocusCheck(t.Do); else MountTrace.BeforeAgentTick(t.Do);
                for (int i = 0; i < 8 && !me.HasMount; i++) yield return 0.5f;
                Record($"  {where}: try -- {t.What}: {(me.HasMount ? "MOUNTED" : "not mounted")}");
                if (me.HasMount) break;
            }
        }

        private static string MountState(Agent me, Agent horse)
        {
            string comps(Agent a) { try { return string.Join(",", a.Components.Select(c => c.GetType().Name)); } catch (Exception) { return "?"; } }
            return $"riding {me.Character.GetSkillValue(DefaultSkills.Riding)} vs difficulty {horse.GetAgentDrivenPropertyValue(DrivenProperty.MountDifficulty):F0}, " +
                   $"player flags {me.GetAgentFlags()}, controller {me.Controller}, action0 {me.GetCurrentAction(0).GetName()}, action1 {me.GetCurrentAction(1).GetName()}, " +
                   $"using object {me.IsUsingGameObject}, crouch {me.CrouchMode}, walk {me.WalkMode}, wielded {me.GetPrimaryWieldedItemIndex()}/{me.GetOffhandWieldedItemIndex()}, " +
                   $"player components {comps(me)}; horse flags {horse.GetAgentFlags()}, controller {horse.Controller}, action0 {horse.GetCurrentAction(0).GetName()}, " +
                   $"rider {horse.RiderAgent?.Name.ToString() ?? "none"}, lock {horse.MovementLockedState}, scripted {horse.GetScriptedFlags()}, speed {horse.Velocity.Length:F1}, " +
                   $"team {horse.Team?.Side.ToString() ?? "none"}, horse components {comps(horse)}, distance {(horse.Position - me.Position).Length:F1} m, mode {Mission.Current?.Mode}";
        }
    }
}
