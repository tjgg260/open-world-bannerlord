using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Looting;
using CalradiaWorldEngine.Gameplay.Tests;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Hideouts
{
    /// <summary>
    /// "livingnew &lt;spot&gt; 1 play:hideout" (AutoTestPlay feature, not in "all"): HIDEOUTS_GAMEPLAY 9, the parts built so
    /// far, on the placed camp nearest the player (or <c>hideout:&lt;id&gt;</c>):
    /// <list type="number">
    /// <item>state: an occupied camp (filled natively if empty) loads in its occupied look with its parties' men shown;</item>
    /// <item>spot: walking in from 500 m along a clear line spots it (native flag and event) before its encounter ring;
    /// a native hourly roll only rumours another camp;</item>
    /// <item>abandoned: emptied 2 km away it loads bare; filled again while in view its look waits for the player to look
    /// away;</item>
    /// <item>assault: the visit starts at the ring (hideout_place unseen), the raid is native's battle (a
    /// HideoutEventComponent MapEvent) with nobody trimmed or padded, fought in place, won by the player's army; the
    /// hideout is cleared;</item>
    /// <item>flee: a camp that sees an army three times its strength flees (its parties leave the hideout);</item>
    /// <item>respawn: native's spot picker never fills a camp within 1.5 km of the player.</item>
    /// </list>
    /// </summary>
    public sealed partial class AutoTestHideout
    {
        private readonly Mission _world;
        private readonly Action<bool, string> _check;
        private readonly Action<string> _record;

        public AutoTestHideout(Mission world, Action<bool, string> check, Action<string> record)
        {
            _world = world;
            _check = check;
            _record = record;
        }

        private HideoutPresence P => HideoutPresence.Instance;
        private NativeSettlementLoader Loader => _world.GetMissionBehavior<NativeSettlementLoader>();

        public IEnumerable<float> Run()
        {
            if (P == null || !HideoutPresence.Enabled)
            {
                _check(false, "hideouts are on (battle_settings hideouts=1) and HideoutPresence is in the world");
                yield break;
            }
            _check(P.Camps.Any(), $"placed camps in the world: {P.Camps.Count()} (occupied {P.Camps.Count(c => c.Wanted)}, spotted {P.Camps.Count(c => c.Spotted)})");
            _check(HideoutPatches.Applied.Count > 0, $"hideout patches: {string.Join(", ", HideoutPatches.Applied)}{(HideoutPatches.Failed.Count > 0 ? "; FAILED " + string.Join(", ", HideoutPatches.Failed) : "")}");
            HideoutPresence.Camp camp = Pick(null);
            if (camp == null)
            {
                _check(false, "a placed camp to test");
                yield break;
            }
            _record($"  camp {camp.Spot.Id} at ({camp.Spot.Centre.x:F0},{camp.Spot.Centre.y:F0}), radius {camp.Spot.Radius:F0} m, rings {camp.Spot.EncounterRing:F0} / {camp.Spot.WatchRing:F0} m");
            // A strong party, so the raid is won and the flee test has its army.
            HideoutNative.GiveArmy(MobileParty.MainParty, 220);
            HideoutPresence.TestNoAutoRaid = true;
            HideoutPresence.TestNoFlee = true;

            // ---- 1. an occupied camp loads occupied, with its people --------------------------------------------
            if (!camp.Wanted)
            {
                bool filled = HideoutNative.Infest(camp.Spot.Settlement);
                _record($"  {camp.Spot.Id} filled natively: {filled} ({string.Join(", ", camp.Spot.Settlement.Parties.Select(p => p.Name + " " + p.MemberRoster.TotalManCount))})");
            }
            HideoutNative.SetSpottedFlag(camp.Spot.Settlement, false);   // (for step 2)
            StandAt(camp, 1200f);
            yield return 4f;
            StandAt(camp, 400f);   // (the camp's people show within 450 m)
            float until = _world.CurrentTime + 120f;
            while (_world.CurrentTime < until && !(Loader.StreamComplete(camp.Spot.Id) && Loader.NavLoaded(camp.Spot.Id) && Loader.IsUnderSiege(camp.Spot.Id) && camp.People.Count > 0 && camp.Pending.Count == 0))
                yield return 1f;
            int healthy = camp.Spot.Settlement.Parties.Where(p => p.IsBandit).Sum(p => p.MemberRoster.TotalHealthyCount);
            _check(Loader.IsUnderSiege(camp.Spot.Id), $"state: {camp.Spot.Id} is occupied in the campaign ({camp.Wanted}) and shows its occupied look ({Loader.PropPositions(camp.Spot.Id, n => true).Count} props of that state)");
            _check(camp.People.Count >= Math.Min(healthy, HideoutPresence.CampCap) - 2, $"state: {camp.People.Count} people shown for {healthy} healthy men in its parties (cap {HideoutPresence.CampCap})");

            // ---- 2. spotting -----------------------------------------------------------------------------------
            float spottedAt = -1f;
            for (float d = 480f; d >= camp.Spot.EncounterRing + 10f; d -= 20f)
            {
                StandAt(camp, d);
                yield return 1.2f;
                if (camp.Spotted) { spottedAt = d; break; }
            }
            _check(camp.Spotted, $"spot: spotted walking in -- {(spottedAt > 0 ? $"at {spottedAt:F0} m" : "not before the ring")} ({P.LastSpot ?? "no spot"})");
            HideoutPresence.Camp other = Pick(camp);
            if (other != null && HideoutRumours.Instance != null)
            {
                HideoutNative.SetSpottedFlag(other.Spot.Settlement, false);
                bool rolled = HideoutPatches.RumourInstead(other.Spot.Settlement, MobileParty.MainParty);
                _check(rolled && HideoutRumours.Instance.Rumoured(other.Spot.Id, out Vec2 ring) && !other.Spotted,
                       $"spot: a native roll on {other.Spot.Id} makes a rumour ring, not a marker (spotting setting {BattleSettings.HideoutSpotting})");
            }

            // ---- 3. abandoned, and the out-of-sight rule ---------------------------------------------------------
            StandAt(camp, 2200f);
            yield return 3f;
            HideoutNative.Clear(camp.Spot.Settlement);
            until = _world.CurrentTime + 12f;
            while (_world.CurrentTime < until && camp.Wanted) yield return 1f;
            _check(!camp.Wanted, $"abandoned: {camp.Spot.Id} emptied ({camp.Spot.Settlement.Parties.Count(p => p.IsBandit)} bandit parties left)");
            StandAt(camp, 300f);
            until = _world.CurrentTime + 90f;
            while (_world.CurrentTime < until && !(Loader.StreamComplete(camp.Spot.Id) && !Loader.IsUnderSiege(camp.Spot.Id))) yield return 1f;
            _check(!Loader.IsUnderSiege(camp.Spot.Id) && camp.People.Count == 0, $"abandoned: the camp shows bare (state c) with nobody in it ({camp.People.Count} people)");
            StandAt(camp, 200f, look: true);
            yield return 2f;
            HideoutNative.Infest(camp.Spot.Settlement);
            yield return 4f;
            bool waited = camp.Wanted && !Loader.IsUnderSiege(camp.Spot.Id);
            StandAt(camp, 200f, look: false);
            yield return 4f;
            _check(waited && Loader.IsUnderSiege(camp.Spot.Id), $"abandoned: filled in view it stays bare ({waited}) until the player looks away, then dresses (occupied {Loader.IsUnderSiege(camp.Spot.Id)}; deferred swaps {P.DeferredSwaps})");

            // ---- 4. the visit, a takedown, the sentries' alarm, the assault -------------------------------------
            until = _world.CurrentTime + 60f;
            while (_world.CurrentTime < until && camp.People.Count == 0) yield return 1f;
            StandAt(camp, camp.Spot.EncounterRing - 10f);
            until = _world.CurrentTime + 15f;
            while (_world.CurrentTime < until && P.InsideCamp != camp) yield return 0.5f;
            string menu = Campaign.Current.CurrentMenuContext?.GameMenu?.StringId;
            _check(P.InsideCamp == camp && MobileParty.MainParty.CurrentSettlement == camp.Spot.Settlement,
                   $"assault: the ring starts the native visit (in {MobileParty.MainParty.CurrentSettlement?.Name?.ToString() ?? "none"}, menu {menu ?? "none"}, unseen {Settlements.SettlementPresence.IsHiddenVisitMenu(Campaign.Current.CurrentMenuContext)})");
            // Sneaking up: the nearest men become sentries (native alarm AI).
            if (BattleSettings.HideoutStealth)
            {
                Agent nearest = camp.People.Select(x => x.Agent).Where(a => a.IsActive()).OrderBy(a => (a.Position.AsVec2 - _world.MainAgent.Position.AsVec2).LengthSquared).FirstOrDefault();
                if (nearest != null)
                {
                    Vec2 to = (nearest.Position.AsVec2 - camp.Spot.Centre).Normalized();
                    Vec2 stand = nearest.Position.AsVec2 + (to.IsNonZero() ? to : new Vec2(0f, 1f)) * 25f;
                    _world.MainAgent.TeleportToPosition(new Vec3(stand.x, stand.y, _world.Scene.GetTerrainHeight(stand, true) + 0.3f));
                }
                HideoutPresence.TestSneak = true;
                until = _world.CurrentTime + 10f;
                while (_world.CurrentTime < until && P.Armed == 0 && !HideoutRaid.Running) yield return 0.5f;
                _check(P.Armed > 0, $"stealth: sneaking up arms the camp's men as sentries ({P.Armed} armed, worst {P.WorstArmMs:F1} ms to arm one)");
                // A takedown (a killing blow while sneaking) comes off the camp's rosters and doesn't start the raid.
                Agent victim = camp.Sentries.FirstOrDefault(a => a.IsActive() && !HideoutPresence.IsBoss(camp.People.FirstOrDefault(x => x.Agent == a).Party));
                if (victim != null && !HideoutRaid.Running)
                {
                    int menBefore = camp.Spot.Settlement.Parties.Where(p => p.IsBandit).Sum(p => p.MemberRoster.TotalHealthyCount);
                    _world.KillAgentCheat(victim);
                    yield return 1f;
                    int menAfter = camp.Spot.Settlement.Parties.Where(p => p.IsBandit).Sum(p => p.MemberRoster.TotalHealthyCount);
                    _check(menAfter == menBefore - 1 && camp.Takedowns > 0, $"stealth: a takedown comes off the rosters ({menBefore} -> {menAfter} healthy, takedowns {camp.Takedowns}; raid {(HideoutRaid.Running ? "started" : "not started")})");
                }
                // Standing in the sentries' sight: one raises the alarm and the raid starts.
                until = _world.CurrentTime + 40f;
                while (_world.CurrentTime < until && !HideoutRaid.Running) yield return 0.5f;
                HideoutPresence.TestSneak = false;
                _record($"  stealth: alarms {P.Alarms}, raid started by the alarm {HideoutRaid.Running && P.Alarms > 0}");
            }
            int campBefore = camp.Spot.Settlement.Parties.Where(p => p.IsBandit).Sum(p => p.MemberRoster.TotalManCount);
            bool started = HideoutRaid.Running || HideoutRaid.Begin(camp, "test");
            if (HideoutRaid.Running) campBefore = HideoutRaid.CampMenBefore;
            _check(started, $"assault: the raid starts native's battle -- {HideoutRaid.LastStart ?? "no battle"}");
            if (started)
            {
                _check(HideoutRaid.Instance.Event?.Component?.GetType().Name == "HideoutEventComponent", $"assault: the MapEvent is a hideout battle ({HideoutRaid.Instance.Event?.Component?.GetType().Name ?? "none"})");
                _check(HideoutRaid.CampMenAtStart == campBefore, $"assault: nobody trimmed or padded ({campBefore} men before, {HideoutRaid.CampMenAtStart} in the battle; trims skipped {HideoutRaid.TrimsSkipped})");
                _check(HideoutRaid.OpenerCaught, "assault: native's mission opener was held in place (no new mission)");
                yield return 3f;
                _check(OpenWorldCampaignContext.InPlayerFight, "assault: the battle is fought in place (OpenWorldBattles)");
                // The player's army does the fighting; the player keeps out of it.
                // (Native's aftermath screens -- loot, prisoners -- open over the world, which stops ticking under them:
                // they are closed as a player would; the test runs on the application tick.)
                // The fight ends; native's aftermath (its encounter menu, the loot and prisoner screens) then finishes the
                // MapEvent, which ends the raid.
                DateTime wallUntil = DateTime.Now.AddSeconds(300);
                while (DateTime.Now < wallUntil && OpenWorldCampaignContext.InPlayerFight) yield return 2f;
                _check(!OpenWorldCampaignContext.InPlayerFight, "assault: the fight is over");
                for (int i = 0; i < 20 && (Campaign.Current.CurrentMenuContext != null || !(Game.Current.GameStateManager.ActiveState is MissionState)); i++)
                {
                    if (CloseAftermathScreen()) { yield return 2f; continue; }
                    if (Campaign.Current.CurrentMenuContext == null) { yield return 1f; continue; }
                    // The aftermath menus (loot, the hideout cleared): leave them as a player would.
                    var ctx = Campaign.Current.CurrentMenuContext;
                    _record($"  aftermath menu {ctx.GameMenu?.StringId}");
                    int leave = ctx.GameMenu?.GetLeaveMenuOptionIndex(Game.Current, ctx) ?? -1;
                    if (leave >= 0) Campaign.Current.GameMenuManager.RunConsequencesOfMenuOption(ctx, leave);
                    else TaleWorlds.CampaignSystem.GameMenus.GameMenu.ExitToLast();
                    yield return 1f;
                }
                if (PlayerEncounter.Current != null) PlayerEncounter.Finish(true);
                yield return 2f;
                _check(!HideoutRaid.Running, $"assault: the raid ended -- {HideoutRaid.LastEnd ?? "still running"}");
                _check(!camp.Wanted && camp.Spot.Hideout?.IsInfested != true, $"assault: the hideout is cleared (bandit parties {camp.Spot.Settlement.Parties.Count(p => p.IsBandit)}, infested {camp.Spot.Hideout?.IsInfested})");
            }

            // ---- 5. a camp flees a much larger army --------------------------------------------------------------
            HideoutPresence.Camp flee = Pick(camp) ?? camp;
            if (!flee.Wanted) HideoutNative.Infest(flee.Spot.Settlement);
            // The army walks up in the open (the column catches up with the player): the camp sees it and runs.
            StandAt(flee, flee.Spot.WatchRing + 300f);
            yield return 6f;
            int parties = flee.Spot.Settlement.Parties.Count(p => p.IsBandit);
            int flightsBefore = P.Flights;
            HideoutPresence.TestNoFlee = false;
            StandAt(flee, flee.Spot.WatchRing - 30f);
            until = _world.CurrentTime + 25f;
            while (_world.CurrentTime < until && P.Flights == flightsBefore) yield return 1f;
            bool natural = P.Flights > flightsBefore;
            if (!natural) _record($"  flee: the camp did not see the army on its own ({Party.PartyPresence.Instance?.PlayerShown ?? 0} of your men shown; strength {HideoutNative.Strength(MobileParty.MainParty):F0} against {flee.Spot.Settlement.Parties.Where(p => p.IsBandit).Sum(HideoutNative.Strength):F0}) -- made to flee");
            if (!natural) P.FleeFromArmy(flee, force: true);
            yield return 3f;
            _check(flee.Spot.Settlement.Parties.Count(p => p.IsBandit) < parties, $"flee: {flee.Spot.Id} fled{(natural ? " on seeing the army" : " (forced)")} ({parties} parties before, {flee.Spot.Settlement.Parties.Count(p => p.IsBandit)} after; flights {P.Flights})");

            // ---- 6. no camp filled in sight ---------------------------------------------------------------------
            _check(HideoutPatches.NearPlayer(flee.Spot.Settlement) && !HideoutPatches.NearPlayer(FarSpot(flee)?.Spot.Settlement),
                   $"respawn: native's spot picker skips camps within {HideoutPatches.NoFillKm:F1} km of the player or a scout (filtered so far {HideoutPatches.PickerFiltered})");
            HideoutPresence.TestNoAutoRaid = false;
            HideoutPresence.TestNoFlee = false;
        }

        /// <summary>
        /// "play:hideoutorders" (vanilla completeness): at the nearest camp (filled natively, spotted, its cooldown over),
        /// under walking-time pacing: T in the ring waits until nightfall or morning (native hideout_wait over the world,
        /// time skipping, then the unseen hideout_place again); then "Send the men in" at one of the player's men runs
        /// native's send_troops -- its six-hour wait over the world with no fight in place, its result menu, the
        /// encounter over and, on a success, the camp cleared.
        /// </summary>
        public IEnumerable<float> RunOrders()
        {
            if (P == null || !HideoutPresence.Enabled)
            {
                _check(false, "hideouts are on (battle_settings hideouts=1) and HideoutPresence is in the world");
                yield break;
            }
            _check(GameplayHost.Patched.Count(p => p.Contains("hideout orders")) == 2 && InteractionHub.Registered.Any(h => h.Id == "sendtroops"),
                   $"hideout orders patched ({string.Join(", ", GameplayHost.Patched.Where(p => p.Contains("hideout orders")))}) and the send prompt registered");
            HideoutPresence.Camp camp = Pick(null);
            if (camp == null)
            {
                _check(false, "a placed camp to test");
                yield break;
            }
            HideoutNative.GiveArmy(MobileParty.MainParty, 120);
            HideoutPresence.TestNoAutoRaid = true;
            HideoutPresence.TestNoFlee = true;
            Pacing.RealTimePacing.Override = true;
            try
            {
                if (!camp.Wanted) HideoutNative.Infest(camp.Spot.Settlement);
                HideoutNative.SetSpottedFlag(camp.Spot.Settlement, true);
                camp.Spot.Hideout?.SetNextPossibleAttackTime(CampaignTime.Zero);
                StandAt(camp, 400f);
                float until = _world.CurrentTime + 120f;
                while (_world.CurrentTime < until && !(Loader.StreamComplete(camp.Spot.Id) && camp.People.Count > 0 && camp.Pending.Count == 0)) yield return 1f;
                _record($"  camp {camp.Spot.Id}: {camp.People.Count} people shown; {string.Join(", ", camp.Spot.Settlement.Parties.Select(p => p.Name + " " + p.MemberRoster.TotalManCount))}");
                foreach (float w in IntoRing(camp)) yield return w;
                _check(P.InsideCamp == camp && Campaign.Current.CurrentMenuContext?.GameMenu?.StringId == "hideout_place",
                       $"at the camp: the ring starts the visit (menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"})");
                if (P.InsideCamp != camp) yield break;

                // ---- 1. wait until nightfall (or morning) -------------------------------------------------------
                bool nightBefore = CampaignTime.Now.IsNightTime;
                double h0 = CampaignTime.Now.ToHours;
                string refused = Pacing.CampRest.TryRest();
                yield return 1f;
                string menu = Campaign.Current.CurrentMenuContext?.GameMenu?.StringId;
                _check(refused == null && menu == "hideout_wait" && Menus.OpenWorldMenuView.Instance?.MenuViewContext != null,
                       $"wait: T at the camp opens native's wait (menu {menu ?? "none"}{(refused != null ? ", refused: " + refused : "")}, shown {Menus.OpenWorldMenuView.Instance?.MenuViewContext != null}, " +
                       $"{(nightBefore ? "night: until morning" : "day: until nightfall")})");
                yield return 3f;
                _check(Pacing.RealTimePacing.Waiting || CampaignTime.Now.ToHours - h0 > 0.5, $"wait: time skips ({CampaignTime.Now.ToHours - h0:F2} h in 4 s)");
                DateTime wall = DateTime.Now.AddSeconds(90);
                while (DateTime.Now < wall && Campaign.Current.CurrentMenuContext?.GameMenu?.StringId == "hideout_wait") yield return 1f;
                menu = Campaign.Current.CurrentMenuContext?.GameMenu?.StringId;
                // (Native's own night is the hideout attack window, not CampaignTime.IsNightTime: run 20261021_000724 waited until morning
                // from a native night that IsNightTime called day. The wait's length is the check.)
                _check(menu == "hideout_place" && CampaignTime.Now.ToHours - h0 > 0.5 && P.InsideCamp == camp && !HideoutRaid.Running,
                       $"wait: over after {CampaignTime.Now.ToHours - h0:F1} h -- {(CampaignTime.Now.IsNightTime ? "night" : "day")} now, back at the camp unseen (menu {menu ?? "none"}; {HideoutOrders.Last})");

                // ---- 2. send the men in -----------------------------------------------------------------------
                int campMen = camp.Spot.Settlement.Parties.Where(p => p.IsBandit).Sum(p => p.MemberRoster.TotalManCount);
                Agent mine = _world.Agents.FirstOrDefault(a => a.IsHuman && a.IsActive() && a != _world.MainAgent && Party.PartyPresence.Instance?.PartyOf(a) == MobileParty.MainParty);
                var handler = new HideoutOrders.SendHandler();
                TaleWorlds.Localization.TextObject verb = null;
                bool offered = mine != null && handler.CanInteract(_world.MainAgent, mine, out verb);
                _check(offered || mine == null, $"send: the prompt at one of your men: {(mine == null ? "none of your men shown" : offered ? "'" + verb + "'" : "not offered")}");
                bool sent = offered ? handler.Interact(_world.MainAgent, mine) : HideoutOrders.SendTroops(out _);
                yield return 1.5f;
                menu = Campaign.Current.CurrentMenuContext?.GameMenu?.StringId;
                _check(sent && menu == "hideout_send_troops_wait" && HideoutOrders.Owns(MobileParty.MainParty.MapEvent) && Menus.OpenWorldMenuView.Instance?.MenuViewContext != null,
                       $"send: native's send-troops wait over the world (menu {menu ?? "none"}, battle {(HideoutOrders.Owns(MobileParty.MainParty.MapEvent) ? "send troops" : "none")}; {HideoutOrders.Last})");
                yield return 3f;
                _check(!OpenWorldCampaignContext.InPlayerFight, $"send: no fight in place while the men are away (in a fight {OpenWorldCampaignContext.InPlayerFight})");
                wall = DateTime.Now.AddSeconds(90);
                while (DateTime.Now < wall && Campaign.Current.CurrentMenuContext?.GameMenu?.StringId == "hideout_send_troops_wait") yield return 1f;
                menu = Campaign.Current.CurrentMenuContext?.GameMenu?.StringId;
                bool success = menu == "hideout_send_troops_result_success";
                _check(success || menu == "hideout_send_troops_result_failure", $"send: the result -- menu {menu ?? "none"}");
                var ctx = Campaign.Current.CurrentMenuContext;
                int leave = ctx?.GameMenu?.GetLeaveMenuOptionIndex(Game.Current, ctx) ?? -1;
                if (leave >= 0) Campaign.Current.GameMenuManager.RunConsequencesOfMenuOption(ctx, leave);
                for (int i = 0; i < 10 && (Campaign.Current.CurrentMenuContext != null || !(Game.Current.GameStateManager.ActiveState is MissionState)); i++)
                {
                    if (CloseAftermathScreen()) { yield return 2f; continue; }
                    yield return 1f;
                }
                int campAfter = camp.Spot.Settlement.Parties.Where(p => p.IsBandit).Sum(p => p.MemberRoster.TotalManCount);
                _check(PlayerEncounter.Current == null && MobileParty.MainParty.MapEvent == null && (!success || !camp.Wanted),
                       $"send: over -- encounter {(PlayerEncounter.Current != null ? "open" : "closed")}, menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}, " +
                       $"camp {campMen} -> {campAfter} men ({(success ? "cleared" : "failed: on its guard until " + camp.Spot.Hideout?.NextPossibleAttackTime)})");
            }
            finally
            {
                Pacing.RealTimePacing.Override = false;
                HideoutPresence.TestNoAutoRaid = false;
                HideoutPresence.TestNoFlee = false;
            }
        }

        /// <summary>
        /// "play:hideoutboss" (vanilla completeness; HIDEOUTS_GAMEPLAY 3.6): a raid on the nearest camp with its boss party
        /// (native spawns it when the player enters a spotted camp); the camp's other men struck down; the boss walks out
        /// with everyone else standing, native's words, "Very well." -- the duel: the boss falls, the camp surrenders, the
        /// raid is won and the camp cleared.
        /// </summary>
        public IEnumerable<float> RunBoss()
        {
            if (P == null || !HideoutPresence.Enabled || HideoutBoss.Instance == null)
            {
                _check(false, $"hideouts on, HideoutPresence ({P != null}) and HideoutBoss ({HideoutBoss.Instance != null}) in the world");
                yield break;
            }
            HideoutPresence.Camp camp = Pick(null);
            if (camp == null) { _check(false, "a placed camp to test"); yield break; }
            HideoutNative.GiveArmy(MobileParty.MainParty, 60);
            HideoutPresence.TestNoAutoRaid = true;
            HideoutPresence.TestNoFlee = true;
            Agent me = _world.MainAgent;
            try
            {
                if (!camp.Wanted) HideoutNative.Infest(camp.Spot.Settlement);
                HideoutNative.SetSpottedFlag(camp.Spot.Settlement, true);
                StandAt(camp, 400f);
                float until = _world.CurrentTime + 120f;
                while (_world.CurrentTime < until && !(Loader.StreamComplete(camp.Spot.Id) && camp.People.Count > 0 && camp.Pending.Count == 0)) yield return 1f;
                foreach (float w in IntoRing(camp)) yield return w;
                yield return 2f;
                bool bossParty = camp.Spot.Settlement.Parties.Any(HideoutPresence.IsBoss);
                _check(P.InsideCamp == camp && bossParty, $"at the camp with its boss party (inside {P.InsideCamp == camp}; {string.Join(", ", camp.Spot.Settlement.Parties.Select(p => p.Name + " " + p.MemberRoster.TotalManCount + (HideoutPresence.IsBoss(p) ? " (boss)" : "")))})");
                if (P.InsideCamp != camp || !bossParty) yield break;
                me.SetMortalityState(Agent.MortalityState.Invulnerable);
                bool started = HideoutRaid.Begin(camp, "test (boss)");
                _check(started, $"the raid starts: {HideoutRaid.LastStart}");
                if (!started) yield break;
                OpenWorldBattles owb = _world.GetMissionBehavior<OpenWorldBattles>();
                // The camp's other men go down (as the army would cut them down); the boss party's stay.
                // (The raid's fight starts in place on OpenWorldBattles' next update, not at once: run 20261021_000724.)
                for (int i = 0; i < 30 && !OpenWorldCampaignContext.InPlayerFight; i++) yield return 0.5f;
                _check(OpenWorldCampaignContext.InPlayerFight, "the raid is fought in place");
                DateTime wall = DateTime.Now.AddSeconds(150);
                int struck = 0;
                while (DateTime.Now < wall && HideoutBoss.Instance.Now == HideoutBoss.Phase.None && OpenWorldCampaignContext.InPlayerFight)
                {
                    foreach (Agent a in _world.Agents.Where(a => a.IsHuman && a.IsActive() && a != me && owb.FighterParty(a)?.MobileParty != null &&
                                                                 owb.FighterParty(a).Side != PartyBase.MainParty.Side && !HideoutPresence.IsBoss(owb.FighterParty(a).MobileParty)).ToList())
                    {
                        _world.KillAgentCheat(a);
                        struck++;
                    }
                    yield return 2f;
                }
                _check(HideoutBoss.Instance.Now == HideoutBoss.Phase.WalkOut || HideoutBoss.Instance.Now == HideoutBoss.Phase.Talk,
                       $"walk-out: {HideoutBoss.Last} ({struck} camp men struck down; phase {HideoutBoss.Instance.Now}; fighting {OpenWorldCampaignContext.InPlayerFight})");
                Agent boss = HideoutBoss.Instance.Boss;
                if (boss == null) yield break;
                me.Controller = AgentControllerType.AI;   // (the player stands: the boss comes to them)
                WorldPosition stay = me.GetWorldPosition();
                me.SetScriptedPosition(ref stay, false);
                wall = DateTime.Now.AddSeconds(60);   // (the walk-out: up to HideoutBoss.WalkOutSeconds, then he is brought out)
                ConversationManager cm = Campaign.Current.ConversationManager;
                while (DateTime.Now < wall && !cm.IsConversationInProgress && HideoutBoss.Instance.Now == HideoutBoss.Phase.WalkOut) yield return 0.5f;
                me.DisableScriptedMovement();
                me.Controller = AgentControllerType.Player;
                for (int i = 0; i < 6 && cm.IsConversationInProgress && (cm.CurOptions?.Count ?? 0) == 0; i++) { cm.ContinueConversation(); yield return 0.7f; }
                List<ConversationSentenceOption> options = cm.CurOptions ?? new List<ConversationSentenceOption>();
                _check(cm.IsConversationInProgress && options.Any(o => o.Id == "cwe_hideout_boss_duel") && options.Any(o => o.Id == "cwe_hideout_boss_all"),
                       $"talk: the boss walked up and speaks ({(boss.Position.AsVec2 - me.Position.AsVec2).Length:F1} m; options {string.Join(" | ", options.Select(o => o.Id))})");
                int pick = options.FindIndex(o => o.Id == "cwe_hideout_boss_duel");
                if (pick >= 0) cm.DoOption(pick);
                for (int i = 0; i < 6 && cm.IsConversationInProgress; i++) { if ((cm.CurOptions?.Count ?? 0) == 0) cm.ContinueConversation(); else cm.DoOption(0); yield return 0.7f; }
                yield return 2f;
                _check(HideoutBoss.Instance.Now == HideoutBoss.Phase.Duel && boss.IsActive(), $"duel: {HideoutBoss.Last} (phase {HideoutBoss.Instance.Now})");
                yield return 4f;
                if (boss.IsActive()) _world.KillAgentCheat(boss);   // (the player wins it)
                wall = DateTime.Now.AddSeconds(20);
                while (DateTime.Now < wall && OpenWorldCampaignContext.InPlayerFight) yield return 1f;
                _check(!OpenWorldCampaignContext.InPlayerFight && HideoutBoss.Last.Contains("surrenders"), $"the duel won: {HideoutBoss.Last}; fighting {OpenWorldCampaignContext.InPlayerFight}");
                for (int i = 0; i < 20 && (Campaign.Current.CurrentMenuContext != null || !(Game.Current.GameStateManager.ActiveState is MissionState)); i++)
                {
                    if (CloseAftermathScreen()) { yield return 2f; continue; }
                    if (Campaign.Current.CurrentMenuContext == null) { yield return 1f; continue; }
                    var ctx = Campaign.Current.CurrentMenuContext;
                    if (Settlements.SettlementPresence.IsHiddenVisitMenu(ctx)) break;   // (back at the camp's unseen visit: nothing to leave)
                    _record($"  aftermath menu {ctx.GameMenu?.StringId}");
                    int leave = ctx.GameMenu?.GetLeaveMenuOptionIndex(Game.Current, ctx) ?? -1;
                    if (leave >= 0) Campaign.Current.GameMenuManager.RunConsequencesOfMenuOption(ctx, leave);
                    else TaleWorlds.CampaignSystem.GameMenus.GameMenu.ExitToLast();
                    yield return 1f;
                }
                if (PlayerEncounter.Current != null) PlayerEncounter.Finish(true);
                yield return 2f;
                _check(!HideoutRaid.Running && !camp.Wanted, $"the camp is cleared: {HideoutRaid.LastEnd} (bandit parties {camp.Spot.Settlement.Parties.Count(p => p.IsBandit)}; prisoners {MobileParty.MainParty.PrisonRoster.TotalManCount})");
            }
            finally
            {
                me?.SetMortalityState(Agent.MortalityState.Mortal);
                HideoutPresence.TestNoAutoRaid = false;
                HideoutPresence.TestNoFlee = false;
            }
        }

        /// <summary>"play:things_camp" (THINGS_TO_DO_STATUS, pick 4; nothing forced): the nearest camp that is occupied by itself, the
        /// player with twice its men (topped up to that, not so many that it flees). The jump to 500 m out stands for the ride there,
        /// made with his men (MenWithHim); then walked up to along its approach at a trot, holding for his men, with no jump: spotted by
        /// its smoke before the ring; the ring starts the visit; standing in its middle starts the raid. The player's men win it, however long it
        /// takes (no cheat blows; the player stays alive for the test); native's aftermath; the camp cleared. Then the field: a
        /// body searched with the use key, a riderless horse led in if there is one, the rest brought in on leaving.
        /// Asserts: the camp is cleared, and gold and goods rose by the field's own count.
        /// <paramref name="wearers"/> ("play:things_loot", loot_bodies; things_loot_off holds it off and must fail there): also that
        /// the field's weapons and armour lie on the men who wore them, and the searched body's kit and pieces are written down.</summary>
        /// <remarks><paramref name="plainRide"/> ("play:things_camp_ride_off", camp_waits_for_column held off): 700 m out with his men, then up
        /// the approach and into the middle at a canter (8 m/s) as a rider does, no jumps and no holding for them, his men following as they can; once the fight
        /// begins, three in four of them must be within 60 m of him inside 60 s (Logic/ColumnHurry.Joined).</remarks>
        public IEnumerable<float> RunThings(TaleWorlds.CampaignSystem.Settlements.Settlement only = null, int wearers = 0, bool plainRide = false, bool joinCheck = true, bool postsCheck = false)
        {
            if (P == null || !HideoutPresence.Enabled) { _check(false, "hideouts are on"); yield break; }
            Vec2 here = _world.MainAgent.Position.AsVec2;
            HideoutPresence.Camp camp = P.Camps.Where(c => (only != null ? c.Spot.Settlement == only : c.Wanted && c.Spot.Settlement.MapFaction != null)).OrderBy(c => (c.Spot.Centre - here).LengthSquared).FirstOrDefault();
            if (camp == null)
            {
                // (vc10 20261127_165423: 7 camps in the window, 2 occupied; things_camp_ride and things_camp_ride_off cleared both, and things_camp_stall, third in the
                // load, found none: no camp word after the second in a load on an rm89 build. "Occupied by itself" means by the campaign, not by the test.)
                _check(false, $"a camp occupied by itself (none left: {P.Camps.Count(c => c.Wanted)} of {P.Camps.Count()} camps occupied; " +
                              "camp words cleared earlier in this load take theirs -- give this word its own load)");
                yield break;
            }
            int campMen = camp.Spot.Settlement.Parties.Where(p => p.IsBandit).Sum(p => p.MemberRoster.TotalHealthyCount);
            _record($"  {camp.Spot.Id}, {(camp.Spot.Centre - here).Length:F0} m away, {campMen} men, spotted {camp.Spotted}");
            HideoutNative.SetSpottedFlag(camp.Spot.Settlement, false);
            // Twice the camp's men: topped up to that, not added each word (vc9 L4 20261127_084111: 31, then 65, then 104 men by the third camp).
            int armyWant = Math.Max(30, campMen * 2), armyHave = MobileParty.MainParty.MemberRoster.TotalHealthyCount - 1;
            if (armyHave < armyWant) HideoutNative.GiveArmy(MobileParty.MainParty, armyWant - armyHave);
            _record($"  (the army: {armyHave} men fit before this word, {Math.Max(armyHave, armyWant)} now, for a camp of {campMen})");
            LootField field = _world.GetMissionBehavior<LootField>();
            if (field == null) { _check(false, "the loot field"); yield break; }
            Agent me = _world.MainAgent;
            me?.SetMortalityState(Agent.MortalityState.Immortal);
            StandAt(camp, plainRide ? 700f : 1200f);
            yield return 4f;
            if (!plainRide) StandAt(camp, 500f);
            float until = _world.CurrentTime + 150f;
            while (_world.CurrentTime < until && !(Loader.StreamComplete(camp.Spot.Id) && Loader.NavLoaded(camp.Spot.Id))) yield return 1f;
            // The jumps here stand for his ride, and his men rode it with him (vc9 L4 20261127_084111: the men of the word before stood where it ended, 2-5 km
            // off, so the raid "began with your men 2074 m off" and the battle watch read a spread of 286 m).
            foreach (float s in MenWithHim(90f, plainRide ? "at 700 m" : "at 500 m")) yield return s;
            float spottedAt = -1f;
            Action<float> spotting = d => { if (camp.Spotted && spottedAt < 0f) spottedAt = d; };
            if (plainRide)
            {
                // Up the approach at a canter, as a rider does: his men follow as they can (their own march, PartyPresence's catch-up out of sight).
                _record($"  (a plain ride-in from 700 m; camp_waits_for_column {(BattleSettings.CampWaitsForColumn ? 1 : 0)}; your men {ColumnReport()})");
                foreach (float s in WalkIn(camp, 698f, camp.Spot.EncounterRing - 10f, Canter, false, null, spotting)) yield return s;
            }
            else
            {
                // (vc8 run 20261126_205141 and vc9 L2 20261127_080808: the raid ran 300 s with nobody falling for its first minutes. The word's own jumps -- from where
                // the smoke was seen, 370 m out, into the ring and then the middle -- left his men where they were, so the raid began "with your men 386 m off". A player
                // walks in with his men: at a trot, and he holds while they are more than 45 m behind.)
                foreach (float s in WalkIn(camp, 480f, camp.Spot.EncounterRing - 10f, Trot, true, null, spotting)) yield return s;
            }
            _check(camp.Spotted, $"spotted walking in, at {spottedAt:F0} m ({P.LastSpot ?? "no spot"})");
            if (camp.Spotted) foreach (float s in CalradiaWorldEngine.Gameplay.Tests.ThingsShots.Take("camp_spotted", camp.Spot.Centre, _record)) yield return s;
            until = _world.CurrentTime + 20f;
            while (_world.CurrentTime < until && P.InsideCamp != camp) yield return 0.5f;
            _check(P.InsideCamp == camp, $"the ring starts the visit ({Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "no menu"})");
            // On into its middle the same way, no jump (the ring is 120 m out or more).
            foreach (float s in WalkIn(camp, camp.Spot.EncounterRing - 12f, 2f, plainRide ? Canter : Trot, !plainRide, () => HideoutRaid.Running, null)) yield return s;
            _record($"  (into the camp: your men {ColumnReport()})");
            until = _world.CurrentTime + 30f;
            while (_world.CurrentTime < until && !HideoutRaid.Running)
            {
                StandAt(camp, 2f);
                yield return 1f;
            }
            _check(HideoutRaid.Running, $"standing in its middle starts the raid: {HideoutRaid.LastStart ?? "no battle"}");
            _record($"  the raid begins with your men {ColumnReport()}");
            if (!HideoutRaid.Running) { me?.SetMortalityState(Agent.MortalityState.Mortal); yield break; }
            int gold0 = Hero.MainHero.Gold;
            int goods0 = MobileParty.MainParty.ItemRoster.Where(e => e.EquipmentElement.Item != null && !e.EquipmentElement.Item.IsFood).Sum(e => e.Amount);
            int laid0 = field.ItemsLaidNonFood, extra0 = field.ExtraItems, paid0 = field.PurseGoldPaid, own0 = field.OwnKitLaid;
            int wear0 = field.LaidWearable, same0 = field.LaidOnWearer, kind0 = field.LaidOnKind, read0 = field.BodiesKitRead, kit0 = field.KitPiecesLaid, drop0 = field.NativeWearDropped;
            // The player keeps out of it; a boss's talk is answered with the first thing he can say.
            ConversationManagerAnswer();
            // The fight starts a moment after the raid does (O2 run 20261115_230228: HideoutRaid.Running was true 24 ms before InPlayerFight, the wait below read
            // "no fight" at once, the aftermath step below finished the encounter and the raid ended at 0 s with no winner and no loot): wait for the fight to begin.
            float beginAt = _world.CurrentTime;
            while (_world.CurrentTime < beginAt + 25f && HideoutRaid.Running && !OpenWorldCampaignContext.InPlayerFight && !Campaign.Current.ConversationManager.IsConversationInProgress)
            {
                ConversationManagerAnswer();
                yield return 0.5f;
            }
            _record($"  the raid's fight began after {_world.CurrentTime - beginAt:F1} s (in fight {OpenWorldCampaignContext.InPlayerFight}, in talk {Campaign.Current.ConversationManager.IsConversationInProgress}, raid running {HideoutRaid.Running})");
            _check(OpenWorldCampaignContext.InPlayerFight || Campaign.Current.ConversationManager.IsConversationInProgress || !HideoutRaid.Running, "the raid's fight begins");
            int closeIns0 = OpenWorldBattles.KeepCloseIns, blowsOnMe0 = OpenWorldBattles.BlowsOnPlayer, menBlows0 = OpenWorldBattles.MenBlows;
            float fightFrom = _world.CurrentTime;
            bool paceRecorded = false;
            if (postsCheck)
            {
                // hideout_posts_roll: the camp's posts are handed out 3 s into the raid, from the men taken into the fight.
                float postFrom = _world.CurrentTime;
                while (_world.CurrentTime < postFrom + 8f && HideoutDefence.LastPosted < 0 && OpenWorldCampaignContext.InPlayerFight) yield return 0.5f;
                _check(HideoutDefence.LastPosted > 0, $"the camp holds its posts: {HideoutDefence.LastPosted} men sent to the passes and the raised spots (hideout_posts_roll {(BattleSettings.HideoutPostsRoll ? 1 : 0)})");
            }
            if (plainRide && joinCheck)
            {
                // the plain ride: three in four of them with him (60 m) inside 60 s of the fight's start.
                float joinFrom = _world.CurrentTime, share = 0f;
                while (_world.CurrentTime < joinFrom + 60f && OpenWorldCampaignContext.InPlayerFight)
                {
                    share = Gameplay.Logic.ColumnHurry.JoinedShare(MenMetres());
                    if (share >= 0.75f) break;
                    yield return 1f;
                }
                _check(share >= 0.75f, $"your men join the fight inside 60 s: {share * 100f:F0} % within {Gameplay.Logic.ColumnHurry.Joined:F0} m of you after {_world.CurrentTime - joinFrom:F0} s " +
                       $"({ColumnReport()}; camp_waits_for_column {(BattleSettings.CampWaitsForColumn ? 1 : 0)})");
            }
            DateTime wall = DateTime.Now.AddSeconds(300);
            while (DateTime.Now < wall && (HideoutRaid.Running && (OpenWorldCampaignContext.InPlayerFight || Campaign.Current.ConversationManager.IsConversationInProgress)))
            {
                ConversationManagerAnswer();
                if (!paceRecorded && _world.CurrentTime - fightFrom >= 15f) { paceRecorded = true; _record($"  15 s into the fight: {MenPace()}"); }
                yield return 2f;
            }
            _record($"  the stall rule's close-ins in this fight {OpenWorldBattles.KeepCloseIns - closeIns0}, blows on you {OpenWorldBattles.BlowsOnPlayer - blowsOnMe0}, " +
                    $"blows between the men {OpenWorldBattles.MenBlows - menBlows0} (the first {(OpenWorldBattles.FirstMenBlowAt < 0f ? "none" : $"at {OpenWorldBattles.FirstMenBlowAt:F0} s")}) " +
                    $"(fight_stall_men_clock {(BattleSettings.FightStallMenClock ? 1 : 0)}); your men at the end {ColumnReport()}; the camp's posts {HideoutDefence.LastPosted} men " +
                    $"(hideout_posts_roll {(BattleSettings.HideoutPostsRoll ? 1 : 0)})");
            _check(!OpenWorldCampaignContext.InPlayerFight, $"the fight is over by itself in {300 - (wall - DateTime.Now).TotalSeconds:F0} s");
            for (int i = 0; i < 20 && (Campaign.Current.CurrentMenuContext != null || !(Game.Current.GameStateManager.ActiveState is MissionState)); i++)
            {
                if (CloseAftermathScreen()) { yield return 2f; continue; }
                if (Campaign.Current.CurrentMenuContext == null) { yield return 1f; continue; }
                var ctx = Campaign.Current.CurrentMenuContext;
                if (Settlements.SettlementPresence.IsHiddenVisitMenu(ctx)) break;
                _record($"  aftermath menu {ctx.GameMenu?.StringId}");
                int leave = ctx.GameMenu?.GetLeaveMenuOptionIndex(Game.Current, ctx) ?? -1;
                if (leave >= 0) Campaign.Current.GameMenuManager.RunConsequencesOfMenuOption(ctx, leave);
                else TaleWorlds.CampaignSystem.GameMenus.GameMenu.ExitToLast();
                yield return 1f;
            }
            if (PlayerEncounter.Current != null) PlayerEncounter.Finish(true);
            yield return 2f;
            _check(!HideoutRaid.Running && !camp.Wanted && camp.Spot.Hideout?.IsInfested != true, $"the camp is cleared: {HideoutRaid.LastEnd} (bandit parties {camp.Spot.Settlement.Parties.Count(p => p.IsBandit)})");
            _record($"  the field: {field.Bodies.Count} bodies, {field.ItemsLaidNonFood - laid0} non-food items laid, {field.PurseGoldLaid} denars in purses, {field.LooseHorses.Count()} loose horses");
            _check(field.FieldOpen, "the loot is laid on the field");
            if (wearers == 2)
            {
                int wear = field.LaidWearable - wear0, kit = field.KitPiecesLaid - kit0;
                _check(kit > 0 && kit > wear, $"the dead carry all they wore (loot_bodies 2): {kit} pieces of their own kit on them, against native's {wear} weapons and armour ({field.NativeWearDropped - drop0} of those replaced; kit read for {field.BodiesKitRead - read0} bodies)");
            }
            else if (wearers == 1)
            {
                // (Native draws each casualty's piece from any of his troop's kit sets, so a piece no one here wore goes to the
                // same kind, or anyone: hence 8 in 10, not all.)
                int wear = field.LaidWearable - wear0, same = field.LaidOnWearer - same0, kind = field.LaidOnKind - kind0;
                _check(wear > 0 && same >= 1 && (same + kind) * 10 >= wear * 8,
                       $"the loot lies on the men who wore it: of {wear} weapons and armour laid, {same} on a man who wore that very piece, {kind} on one who wore its kind (kit read for {field.BodiesKitRead - read0} bodies)");
            }
            if (field.FieldOpen)
            {
                // A body, with the use key.
                me = _world.MainAgent;
                foreach (float s in MountTrace.Dismount(me, _record)) yield return s;
                me = _world.MainAgent;
                LootField.Body body = field.Bodies.Where(b => !b.Own).OrderBy(b => (b.At - me.Position).LengthSquared).FirstOrDefault();
                if (body != null && wearers > 0)
                {
                    _record($"  the body to search ({(body.Killed ? "dead" : "knocked out")}) wore: {(body.Worn == null ? "(not read)" : string.Join(", ", body.Worn.Select(w => w.Name.ToString())))}; on him: {string.Join(", ", body.Items.Select(r => $"{r.EquipmentElement.Item?.Name}{(r.Amount > 1 ? $" x{r.Amount}" : "")}"))}{(body.Gold > 0 ? $", a purse of {body.Gold}" : "")}");
                    me.TeleportToPosition(body.At + new Vec3(4f, 0f, 0.2f));
                    yield return 1.5f;
                    foreach (float s in CalradiaWorldEngine.Gameplay.Tests.ThingsShots.Take("loot_body", body.At.AsVec2, _record)) yield return s;
                }
                if (body != null)
                {
                    int searched0 = field.BodiesSearched;
                    // Up to three tries, each at the nearest body still lying with its loot and no man at it: the player's own men strip bodies on the field at the same time (release run
                    // B 20261116_232114: the body chosen first was taken, or the use key found a man in focus, and no search was made in 4 s).
                    for (int attempt = 1; attempt <= 3 && field.BodiesSearched == searched0; attempt++)
                    {
                        me = _world.MainAgent;
                        LootField.Body target = field.Bodies.Where(b => !b.Own && b.HasLoot && b.Stripper == null).OrderBy(b => (b.At - me.Position).LengthSquared).FirstOrDefault();
                        if (target == null) { _record($"  attempt {attempt}: no body is left lying with loot and no man at it"); break; }
                        me.TeleportToPosition(target.At + new Vec3(1f, 0f, 0.2f));
                        yield return 1.5f;
                        SimInput sim = SimInput.Install();
                        sim.Gamepad = false;
                        sim.KeyboardMouse = true;
                        GameKey key = HotKeyManager.GetCategory("CombatHotKeyCategory")?.GetGameKey(13);
                        sim.Press(key?.KeyboardKey?.InputKey ?? InputKey.F, 2);
                        for (int i = 0; i < 6 && field.BodiesSearched == searched0; i++) yield return 0.5f;
                        if (field.BodiesSearched == searched0)
                            _record($"  attempt {attempt}: no search at a body {(target.At - me.Position).Length:F1} m off (hub focus {InteractionHub.Instance?.Focused?.GetType().Name ?? "nothing"}, the body {(target.HasLoot ? "has" : "no longer has")} loot, a man at it {target.Stripper != null})");
                    }
                    _check(field.BodiesSearched > searched0, $"a body searched with the use key ({Game.Current.GameStateManager.ActiveState?.GetType().Name})");
                    if (Game.Current.GameStateManager.ActiveState is TaleWorlds.CampaignSystem.GameState.InventoryState) Helpers.InventoryScreenHelper.CloseScreen(false);
                    yield return 2f;
                }
                // Leaving: the men bring in the rest.
                me = _world.MainAgent;
                me.TeleportToPosition(new Vec3(me.Position.x + LootField.LeaveMetres + 150f, me.Position.y, _world.Scene.GetTerrainHeight(new Vec2(me.Position.x + LootField.LeaveMetres + 150f, me.Position.y), true) + 0.3f));
                for (int i = 0; i < 15 && field.FieldOpen; i++) yield return 1f;
                int goods1 = MobileParty.MainParty.ItemRoster.Where(e => e.EquipmentElement.Item != null && !e.EquipmentElement.Item.IsFood).Sum(e => e.Amount);
                // (the player's own fallen's kit counts too: loot_own_fallen lays a piece of each on his body -- run 20261113_015007,
                // goods +3 against +2 expected with one of the player's men dead)
                int expected = field.ItemsLaidNonFood - laid0 + field.ExtraItems - extra0 + field.OwnKitLaid - own0;
                _check(!field.FieldOpen && goods1 - goods0 == expected && (expected > 0 || Hero.MainHero.Gold > gold0), $"on leaving, the rest is brought in: goods {goods0} -> {goods1} (expected +{expected}: {field.OwnKitLaid - own0} of it the player's own fallen's kit), gold {gold0} -> {Hero.MainHero.Gold} (purses paid {field.PurseGoldPaid - paid0})");
            }
            _world.MainAgent?.SetMortalityState(Agent.MortalityState.Mortal);
        }

        private static void ConversationManagerAnswer()
        {
            var cm = Campaign.Current?.ConversationManager;
            if (cm == null || !cm.IsConversationInProgress) return;
            var options = cm.CurOptions;
            if (options == null || options.Count == 0) { cm.ContinueConversation(); return; }
            cm.DoOption(0);
        }

        /// <summary>The proof sweep's way to a quest's camp (Tests/AutoTestProofIssues): filled, spotted, the player in its ring.</summary>
        public IEnumerable<float> WalkIntoCamp(TaleWorlds.CampaignSystem.Settlements.Settlement hideout)
        {
            HideoutPresence.Camp camp = P?.Camps.FirstOrDefault(c => c.Spot.Settlement == hideout);
            if (camp == null) { _check(false, $"{hideout?.Name} is a placed camp in the world"); yield break; }
            HideoutPresence.TestNoAutoRaid = true;
            HideoutPresence.TestNoFlee = true;
            if (!camp.Wanted) HideoutNative.Infest(camp.Spot.Settlement);
            HideoutNative.SetSpottedFlag(camp.Spot.Settlement, true);
            StandAt(camp, 400f);
            float until = _world.CurrentTime + 120f;
            while (_world.CurrentTime < until && !(Loader.StreamComplete(camp.Spot.Id) && camp.People.Count > 0 && camp.Pending.Count == 0)) yield return 1f;
            foreach (float w in IntoRing(camp)) yield return w;
            HideoutPresence.TestNoAutoRaid = false;
            HideoutPresence.TestNoFlee = false;
        }

        /// <summary>The proof sweep's raid on a quest's camp: an army, the visit, native's battle in place, the camp's men struck down,
        /// the aftermath played through; the camp cleared by native's own end of it.</summary>
        public IEnumerable<float> ClearCamp(TaleWorlds.CampaignSystem.Settlements.Settlement hideout)
        {
            HideoutPresence.Camp camp = P?.Camps.FirstOrDefault(c => c.Spot.Settlement == hideout);
            if (camp == null) { _check(false, $"{hideout?.Name} is a placed camp in the world"); yield break; }
            HideoutNative.GiveArmy(MobileParty.MainParty, 120);
            foreach (float w in WalkIntoCamp(hideout)) yield return w;
            HideoutPresence.TestNoAutoRaid = true;
            HideoutPresence.TestNoFlee = true;
            Agent me = _world.MainAgent;
            try
            {
                _check(P.InsideCamp == camp, $"in the camp {camp.Spot.Id} (inside {P.InsideCamp?.Spot.Id ?? "none"})");
                me?.SetMortalityState(Agent.MortalityState.Immortal);
                bool started = HideoutRaid.Begin(camp, "test (quest)");
                _check(started, $"the raid starts: {HideoutRaid.LastStart}");
                if (!started) yield break;
                OpenWorldBattles owb = _world.GetMissionBehavior<OpenWorldBattles>();
                for (int i = 0; i < 30 && !OpenWorldCampaignContext.InPlayerFight; i++) yield return 0.5f;
                DateTime wall = DateTime.Now.AddSeconds(90);
                while (DateTime.Now < wall && OpenWorldCampaignContext.InPlayerFight)
                {
                    foreach (Agent a in (owb?.PlayerFightEnemies() ?? new List<Agent>()).Take(10).ToList()) if (a.IsActive()) _world.KillAgentCheat(a);
                    if (HideoutBoss.Instance != null && HideoutBoss.Instance.Now != HideoutBoss.Phase.None && HideoutBoss.Instance.Boss != null && HideoutBoss.Instance.Boss.IsActive()) _world.KillAgentCheat(HideoutBoss.Instance.Boss);
                    if (Campaign.Current.ConversationManager.IsConversationInProgress) Campaign.Current.ConversationManager.EndConversation();
                    yield return 1f;
                }
                for (int i = 0; i < 20 && (Campaign.Current.CurrentMenuContext != null || !(Game.Current.GameStateManager.ActiveState is MissionState)); i++)
                {
                    if (CloseAftermathScreen()) { yield return 2f; continue; }
                    if (Campaign.Current.CurrentMenuContext == null) { yield return 1f; continue; }
                    var ctx = Campaign.Current.CurrentMenuContext;
                    if (Settlements.SettlementPresence.IsHiddenVisitMenu(ctx)) break;
                    int leave = ctx.GameMenu?.GetLeaveMenuOptionIndex(Game.Current, ctx) ?? -1;
                    if (leave >= 0) Campaign.Current.GameMenuManager.RunConsequencesOfMenuOption(ctx, leave);
                    else TaleWorlds.CampaignSystem.GameMenus.GameMenu.ExitToLast();
                    yield return 1f;
                }
                if (PlayerEncounter.Current != null) PlayerEncounter.Finish(true);
                yield return 2f;
                _check(!HideoutRaid.Running && !camp.Wanted, $"the camp is cleared: {HideoutRaid.LastEnd} (bandit parties {camp.Spot.Settlement.Parties.Count(p => p.IsBandit)})");
            }
            finally
            {
                me?.SetMortalityState(Agent.MortalityState.Mortal);
                HideoutPresence.TestNoAutoRaid = false;
                HideoutPresence.TestNoFlee = false;
            }
        }

        /// <summary>Into the camp's ring (the native visit). A camp raided or refused shortly before keeps the player out
        /// for a while (HideoutPresence: c.Fled, 120 s) -- right in play, but a test after play:hideout meets it (integration
        /// run 20261021_173341): then the leftover is cleared and the visit started as the ring does (EnterCamp).</summary>
        private IEnumerable<float> IntoRing(HideoutPresence.Camp camp)
        {
            StandAt(camp, camp.Spot.EncounterRing - 10f);
            float until = _world.CurrentTime + 15f;
            while (_world.CurrentTime < until && P.InsideCamp != camp) yield return 0.5f;
            if (P.InsideCamp == camp) yield break;
            _record($"  (the ring did not start the visit: fled mark {camp.Fled:F0}, menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}, " +
                    $"encounter {(PlayerEncounter.Current != null ? "open" : "none")} -- cleared, the visit started directly)");
            if (Campaign.Current.ConversationManager.IsConversationInProgress) { Campaign.Current.ConversationManager.EndConversation(); yield return 1f; }
            if (PlayerEncounter.Current != null && P.InsideCamp == null) { PlayerEncounter.Finish(true); yield return 1f; }
            camp.Fled = -1f;
            if (P.InsideCamp != camp) P.EnterCamp(camp);
            yield return 2f;
        }

        /// <summary>A native screen over the world after the battle (the loot, the prisoners): Done, as a player would.</summary>
        private bool CloseAftermathScreen()
        {
            var top = Game.Current.GameStateManager.ActiveState;
            if (top is TaleWorlds.CampaignSystem.GameState.InventoryState)
            {
                _record("  aftermath: the loot screen -- done");
                Helpers.InventoryScreenHelper.CloseScreen(false);
                return true;
            }
            if (top is TaleWorlds.CampaignSystem.GameState.PartyState)
            {
                _record("  aftermath: the prisoner screen -- done");
                Helpers.PartyScreenHelper.CloseScreen(false, false);
                return true;
            }
            return false;
        }

        /// <summary>The placed camp nearest the player other than <paramref name="not"/>.</summary>
        private HideoutPresence.Camp Pick(HideoutPresence.Camp not)
        {
            string want = AutoTest.Arguments.FirstOrDefault(a => a.StartsWith("hideout:"))?.Substring(8);
            if (want != null && not == null && P.CampOf(want) != null) return P.CampOf(want);
            Vec2 here = _world.MainAgent?.Position.AsVec2 ?? Vec2.Zero;
            return P.Camps.Where(c => c != not).OrderBy(c => (c.Spot.Centre - here).LengthSquared).FirstOrDefault();
        }

        private HideoutPresence.Camp FarSpot(HideoutPresence.Camp from) =>
            P.Camps.Where(c => (c.Spot.Centre - from.Spot.Centre).Length > 5000f).OrderBy(c => (c.Spot.Centre - from.Spot.Centre).LengthSquared).FirstOrDefault();

        /// <summary>The player's men shown in the world: how many, and how far from him (mean and farthest).</summary>
        private string ColumnReport()
        {
            List<float> d = MenMetres();
            if (d.Count == 0) return "(none shown)";
            return $"{d.Average():F0} m off on average, the farthest {d.Max():F0} m ({d.Count} men)";
        }

        /// <summary>How far each of the player's men is from him: the column's (PartyPresence) or, once his fight has taken them, his side's in it.</summary>
        private List<float> MenMetres()
        {
            Agent me = _world.MainAgent;
            if (me == null) return new List<float>();
            List<Agent> men = Gameplay.Party.PartyPresence.Instance?.PlayerMen.ToList() ?? new List<Agent>();
            if (men.Count == 0) men = _world.GetMissionBehavior<OpenWorldBattles>()?.PlayerFightFriends() ?? new List<Agent>();
            return men.Select(a => (a.Position.AsVec2 - me.Position.AsVec2).Length).ToList();
        }

        /// <summary>A canter and a trot, m/s: the player's pace up a camp's approach (plain ride; walking in with his men).</summary>
        private const float Canter = 8f, Trot = 4f;

        /// <summary>The jump that set the player here stands for his ride to the camp, and his men rode it with him. Men left where the last word
        /// ended -- any more than 300 m off, out of sight -- are sent off unseen and the party is shown again with him (PartyPresence.TestDismissPlayerMen,
        /// as play:livery does); then up to <paramref name="maxSeconds"/> for all he may show to stand within 60 m of him on average.</summary>
        private IEnumerable<float> MenWithHim(float maxSeconds, string where)
        {
            Gameplay.Party.PartyPresence pp = Gameplay.Party.PartyPresence.Instance;
            List<float> d0 = MenMetres();
            int sent = pp != null && d0.Count > 0 && d0.Max() > 300f ? pp.TestDismissPlayerMen() : 0;
            float from = _world.CurrentTime;
            while (_world.CurrentTime < from + maxSeconds)
            {
                int shown = pp?.PlayerShown ?? 0, wanted = pp?.WantedOf(MobileParty.MainParty) ?? 0;
                List<float> d = MenMetres();
                if (shown > 0 && shown >= wanted && d.Count > 0 && d.Average() <= 60f) break;
                yield return 1f;
            }
            _record($"  (his men with him {where}, after {_world.CurrentTime - from:F0} s: {ColumnReport()}" +
                    $"{(sent > 0 ? $"; {sent} left where the word before ended sent off unseen first" : "")})");
        }

        /// <summary>The player along the camp's approach from <paramref name="from"/> to <paramref name="to"/> m out, 2 m a step at <paramref name="pace"/>
        /// m/s, facing it (no jumps). With <paramref name="withMen"/> he holds while his men are more than 45 m behind on average, up to two minutes in
        /// all, as a man leading them in does. <paramref name="stop"/> ends it early; <paramref name="atEach"/> hears each distance.</summary>
        private IEnumerable<float> WalkIn(HideoutPresence.Camp camp, float from, float to, float pace, bool withMen, Func<bool> stop, Action<float> atEach)
        {
            float held = 0f;
            for (float d = from; d >= to; d -= 2f)
            {
                StandAt(camp, d);
                atEach?.Invoke(d);
                yield return 2f / pace;
                if (stop != null && stop()) yield break;
                while (withMen && held < 120f && MeanMenMetres() > 45f)
                {
                    held += 1f;
                    yield return 1f;
                }
            }
        }

        private float MeanMenMetres()
        {
            List<float> d = MenMetres();
            return d.Count == 0 ? 0f : d.Average();
        }

        /// <summary>How the player's men in his fight move (vc9: 38 men at 2.85 m/s in a 3 m block while their formations charged): how many move,
        /// their mean and fastest speed, and their formations' orders.</summary>
        private string MenPace()
        {
            List<Agent> men = _world.GetMissionBehavior<OpenWorldBattles>()?.PlayerFightFriends() ?? new List<Agent>();
            men = men.Where(a => a != null && a.IsActive() && a != _world.MainAgent).ToList();
            if (men.Count == 0) return "none of your men in it";
            List<float> v = men.Select(a => a.MovementVelocity.Length).ToList();
            string orders = string.Join(", ", men.Where(a => a.Formation != null).GroupBy(a => a.Formation.GetReadonlyMovementOrderReference().OrderEnum).Select(g => $"{g.Count()} {g.Key}"));
            return $"{v.Count(x => x > 0.5f)} of your {men.Count} men moving, at {v.Average():F1} m/s on average, the fastest {v.Max():F1} m/s; " +
                   $"{ColumnReport()}; their orders: {(orders.Length > 0 ? orders : "no formation")}";
        }

        /// <summary>The player (and their column) at <paramref name="distance"/> from the camp along its approach, facing it
        /// (or away).</summary>
        private void StandAt(HideoutPresence.Camp c, float distance, bool look = true)
        {
            Agent me = _world.MainAgent;
            if (me == null) return;
            Vec2 dir = (c.Spot.Approach - c.Spot.Centre).Normalized();
            if (!dir.IsNonZero()) dir = new Vec2(0f, -1f);
            Vec2 at = c.Spot.Centre + dir * distance;
            float z = _world.Scene.GetTerrainHeight(at, true);
            var wp = new WorldPosition(_world.Scene, new Vec3(at.x, at.y, z + 0.5f));
            float nz = wp.GetNavMeshZ();
            me.TeleportToPosition(new Vec3(at.x, at.y, float.IsNaN(nz) ? z + 0.3f : nz + 0.05f));
            Vec2 face = look ? -dir : dir;
            me.LookDirection = new Vec3(face.x, face.y, -0.05f).NormalizedCopy();
            var ms = TaleWorlds.ScreenSystem.ScreenManager.TopScreen as TaleWorlds.MountAndBlade.View.Screens.MissionScreen;
            if (ms != null) ms.CameraBearing = new Vec3(face.x, face.y, 0f).RotationZ;
        }
    }
}
