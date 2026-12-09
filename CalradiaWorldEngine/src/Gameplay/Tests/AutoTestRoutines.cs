using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Festivals;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Night;
using CalradiaWorldEngine.Gameplay.People;
using CalradiaWorldEngine.Gameplay.Routines;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using FestivalDays = CalradiaWorldEngine.Gameplay.Festivals.Festivals;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>The nearest town at peace with the player, and into it (the native visit); null if none could be entered.</summary>
        private Settlement RoutineTown()
        {
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            return Settlement.All.Where(s => s.IsTown && !s.IsUnderSiege && !s.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction))
                .OrderBy(s => (s.Position.ToVec2() - here).LengthSquared).FirstOrDefault();
        }

        private IEnumerable<float> IntoTown(Settlement town)
        {
            Settlements.SettlementPresence presence = Settlements.SettlementPresence.Instance;
            NativeSettlementLoader loader = _world.GetMissionBehavior<NativeSettlementLoader>();
            Vec2 centre = loader != null ? loader.Centre(town.StringId) : Vec2.Invalid;
            if (presence == null || !centre.IsValid) yield break;
            _world.MainAgent.TeleportToPosition(Ground(centre));
            for (int i = 0; i < 40 && presence.Inside != town; i++) yield return 0.5f;
            for (int i = 0; i < 20 && SettlementPeople.VisitedId != town.StringId; i++) yield return 0.5f;
            // The cast follows the town's streaming: after a far teleport tens of seconds later (group C 2026-10-19: Varcheg's
            // and Seonon's casts came 38 and 50 s after the visit began, and the checks found no one).
            for (int i = 0; i < 180 && SettlementPeople.Instance?.CastIn != true; i++) yield return 0.5f;
            yield return 3f;
        }

        /// <summary>
        /// play:curfewcost (performance run 2026-10-20 07:22: dusk and dawn froze the game 1.2-1.4 s per gated settlement):
        /// dusk and dawn forced at Epicrotea's gate, then 2 km out in open country -- the worst frame in each 8 s, and the
        /// curfew's gate passage switches: none anywhere (the doors only), and no frame over 400 ms.
        /// </summary>
        private IEnumerable<float> CurfewCost()
        {
            CurfewGates gates = CurfewGates.Instance;
            NativeSettlementLoader loader = _world.GetMissionBehavior<NativeSettlementLoader>();
            Settlements.SettlementPresence presence = Settlements.SettlementPresence.Instance;
            Settlement town = RoutineTown();
            if (gates == null || loader == null || presence == null || town == null) { Fail($"curfew {gates != null}, loader {loader != null}, town {town?.Name}"); yield break; }
            if (!presence.GateOf(town, out Vec2 centre, out Vec2 gate)) { Fail($"{town.Name}: no gate"); yield break; }
            Vec2 outward = (gate - centre).LengthSquared > 1f ? (gate - centre).Normalized() : new Vec2(1f, 0f);
            float hourBefore = CampaignTicker.ForcedHour;
            foreach (bool atTown in new[] { true, false })
            {
                Vec2 stand = atTown ? gate + outward * 20f : gate + outward * 2000f;
                _world.MainAgent.TeleportToPosition(Ground(stand));
                CampaignTicker.ForcedHour = 12f;
                yield return 12f;   // (the world streams in round the player, by day)
                foreach (float hour in new[] { 23f, 7f })
                {
                    int switches0 = gates.FaceSwitches, shut0 = gates.Shut, opened0 = gates.Opened;
                    CampaignTicker.TestWorstWallMs = 0;
                    CampaignTicker.ForcedHour = hour;
                    foreach (float w in MeasureFrames(8f)) yield return w;
                    float worst = (float)CampaignTicker.TestWorstWallMs;   // (wall clock: the application dt is clamped at 67 ms)
                    int switches = gates.FaceSwitches - switches0;
                    string what = $"{(atTown ? $"at {town.Name}'s gate" : "2 km out")}, {(hour > 12f ? "dusk" : "dawn")}: worst frame {worst:F0} ms ({_frameStats}); " +
                                  $"doors {gates.Shut - shut0} shut, {gates.Opened - opened0} opened; passage switches {switches}; {town.Name} doors {(loader.GatesOpen(town.StringId) ? "open" : "shut")}, passage {(loader.FacesOpen(town.StringId) ? "open" : "shut")}";
                    Check(switches == 0 && (hour > 12f ? !loader.GatesOpen(town.StringId) : loader.GatesOpen(town.StringId)) && loader.FacesOpen(town.StringId), what);
                    Check(worst < 400f, $"  no curfew freeze ({worst:F0} ms worst frame, wall clock)");
                }
            }
            CampaignTicker.ForcedHour = hourBefore;
            Check(WorldRunning(), "world running");
        }

        /// <summary>The clock forced to an hour, and long enough for the routines' one-second tick to see it.</summary>
        private IEnumerable<float> At(float hour)
        {
            CampaignTicker.ForcedHour = hour;
            yield return 2.5f;
        }

        /// <summary>
        /// play:routines (WISHLIST_WORLD 1, part 1): one visited town through the day with the clock forced -- the part of
        /// the day follows the hour, the crowd follows the part of the day (fewer out at night), the cast is redone at
        /// dusk and dawn (merchants home, the night's few), the 14:00 guard shift, and the curfew: the gate shuts after
        /// dark, opens for the watch's price (a guard's talk, or the watch directly when no guard stands by), opens while
        /// the player is at it and shuts behind them, and opens at dawn.
        /// </summary>
        private IEnumerable<float> Routines()
        {
            RoutineDirector director = RoutineDirector.Instance;
            Pin("routines", TurnOn("routines")); Pin("curfew", TurnOn("curfew"));   // (routines_off holds both off)
            CurfewGates gates = CurfewGates.Instance;
            Check(director != null && gates != null, $"routine behaviours in the world (director {director != null}, curfew {gates != null})");
            // Ahead of the talk handlers (other narrow first-handlers -- a house door, a courier -- may come before it).
            var ids = InteractionHub.Registered.Select(h => h.Id).ToList();
            int curfewAt = ids.IndexOf("curfew"), talkAt = ids.IndexOf("talk"), peopleAt = ids.IndexOf("people");
            Check(curfewAt >= 0 && (talkAt < 0 || curfewAt < talkAt) && (peopleAt < 0 || curfewAt < peopleAt),
                  $"the watch's handler is ahead of talk ({string.Join(", ", ids)})");
            if (director == null || gates == null) yield break;
            // The clock's rules, without the world.
            Check(RoutineClock.PhaseOf(6.5f, false) == DayPhase.Dawn && RoutineClock.PhaseOf(9f, false) == DayPhase.Morning &&
                  RoutineClock.PhaseOf(15f, false) == DayPhase.Afternoon && RoutineClock.PhaseOf(19f, false) == DayPhase.Evening &&
                  RoutineClock.PhaseOf(19f, true) == DayPhase.Night, "parts of the day: dawn, morning, afternoon, evening, night");
            Check(RoutineClock.Crossed(13.9f, 14.1f, 14f) && RoutineClock.Crossed(21.5f, 0.5f, 22f) && !RoutineClock.Crossed(14.1f, 13.9f, 14f) &&
                  !RoutineClock.Crossed(5f, 4f, 6f), "shift marks crossed forwards (and over midnight), never on a jump back");

            Settlement town = RoutineTown();
            if (town == null) { Fail("no town at peace to visit"); yield break; }
            NativeSettlementLoader loader = _world.GetMissionBehavior<NativeSettlementLoader>();
            Townsfolk folk = _world.GetMissionBehavior<Townsfolk>();
            foreach (float w in At(10f)) yield return w;
            foreach (float w in IntoTown(town)) yield return w;
            SettlementPeople people = SettlementPeople.Instance;
            Check(Settlement.CurrentSettlement == town && people != null && SettlementPeople.VisitedId == town.StringId,
                  $"visiting {town.Name} (current {Settlement.CurrentSettlement?.Name}, cast of {SettlementPeople.VisitedId ?? "none"})");
            Check(RoutineClock.Known && RoutineClock.Phase == DayPhase.Morning, $"10:00 is morning (phase {RoutineClock.Phase}, dark {RoutineClock.Dark})");
            int castMorning = people?.People.Count(p => p.Agent != null && p.Agent.IsActive()) ?? 0;
            int folkMorning = folk?.TargetCount(town.StringId) ?? 0;
            Record($"  morning: cast {castMorning}, townsfolk crowd {folkMorning}");

            // The 14:00 guard shift.
            int shifts = RoutineClock.Shifts, relieved = people?.GuardChanges ?? 0;
            foreach (float w in At(13.8f)) yield return w;
            foreach (float w in At(14.3f)) yield return w;
            Check(RoutineClock.Shifts == shifts + 1, $"the 14:00 shift came round once ({RoutineClock.Shifts - shifts})");
            yield return 8f;
            Record($"  14:00 shift: {(people?.GuardChanges ?? 0) - relieved} guards relieved, {director.GuardShifts} shifts with guards so far");

            // Dusk: the cast is redone for the night, the crowd thins.
            int refreshes = director.CastRefreshes;
            foreach (float w in At(23f)) yield return w;
            Check(RoutineClock.Dark && RoutineClock.Phase == DayPhase.Night, $"23:00 is night (dark {RoutineClock.Dark}, phase {RoutineClock.Phase})");
            Check(director.CastRefreshes == refreshes + 1, $"the cast was redone at dusk ({people?.LastRefresh})");
            int folkNight = folk?.TargetCount(town.StringId) ?? 0;
            if (folkMorning > 0) Check(folkNight < folkMorning, $"fewer townsfolk out at night ({folkNight} against {folkMorning} in the morning)");
            else Record("  (no townsfolk place for the town: crowd not compared)");
            int departures = people?.Departures ?? 0;
            yield return 20f;
            int castNight = people?.People.Count(p => p.Agent != null && p.Agent.IsActive()) ?? 0;
            Record($"  night: cast {castNight} (morning {castMorning}), {(people?.Departures ?? 0) - departures} walked home through doors, {people?.Arrivals ?? 0} arrivals so far");

            // The curfew: out to the gate.
            if (!Settlements.SettlementPresence.Instance.GateOf(town, out Vec2 centre, out Vec2 gate) || loader == null || loader.GateCount(town.StringId) == 0)
            {
                Record($"  {town.Name}: no gates in the world -- curfew not tried");
            }
            else
            {
                Vec2 outward = (gate - centre).LengthSquared > 1f ? (gate - centre).Normalized() : new Vec2(1f, 0f);
                // A talk someone started meanwhile (VC4: an alley's thug walks up at night) is played through first: the
                // watch is not asked mid-conversation (integration run 2026-10-19, "mode Conversation").
                if (Campaign.Current.ConversationManager.IsConversationInProgress)
                {
                    Record($"  (a talk on before the gate: {Campaign.Current.ConversationManager.OneToOneConversationCharacter?.Name} -- played through)");
                    foreach (float w in DriveConversation("curfew")) yield return w;
                    if (Campaign.Current.ConversationManager.IsConversationInProgress) EndConversationForcibly();
                    yield return 1f;
                }
                _world.MainAgent.TeleportToPosition(Ground(gate + outward * 32f));
                for (int i = 0; i < 20 && loader.GatesOpen(town.StringId); i++) yield return 0.5f;
                bool trusted = CurfewGates.Trusted(town);
                Check(trusted || !loader.GatesOpen(town.StringId), $"{town.Name}'s gates shut after dark (shut {gates.Shut}, trusted {trusted})");
                int price = CurfewGates.Price(town);
                if (Hero.MainHero.Gold < price + 100) GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, price + 100 - Hero.MainHero.Gold, true);
                int gold = Hero.MainHero.Gold;
                Agent guard = _world.Agents.FirstOrDefault(a => CurfewGates.IsGuard(a) && gates.ShutGateBy(a) == town);
                bool paid;
                if (guard != null)
                {
                    IInteractionHandler h = InteractionHub.Instance?.HandlerFor(guard, out _);
                    Check(h?.Id == "curfew", $"a guard by the shut gate offers the watch's price (handler {h?.Id ?? "none"}; mode {_world.Mode}, at war {CurfewGates.Enemy(town)}, " +
                          $"guard of {gates.ShutGateBy(guard)?.Name.ToString() ?? "none"}, player mounted {_world.MainAgent?.HasMount}, {(guard.Position - _world.MainAgent.Position).Length:F0} m)");
                    paid = InteractionHub.Instance != null && InteractionHub.Instance.TryInteract(guard);
                }
                else
                {
                    Record("  no guard stands by the gate: the watch asked directly");
                    paid = gates.Pay(town);
                }
                Check(paid && gates.HasPass(town), $"the watch lets the player through tonight ({gates.LastPass})");
                Check(CurfewGates.Trusted(town) || Hero.MainHero.Gold == gold - price, $"the price paid: {gold - Hero.MainHero.Gold} of {price} denars");
                for (int i = 0; i < 10 && !loader.GatesOpen(town.StringId); i++) yield return 0.5f;
                Check(loader.GatesOpen(town.StringId), "the gate opens for the player standing at it");
                _world.MainAgent.TeleportToPosition(Ground(gate + outward * 160f));
                for (int i = 0; i < 10 && loader.GatesOpen(town.StringId); i++) yield return 0.5f;
                Check(!loader.GatesOpen(town.StringId), "it shuts behind the player");
                foreach (float w in At(9f)) yield return w;
                for (int i = 0; i < 10 && !loader.GatesOpen(town.StringId); i++) yield return 0.5f;
                Check(!RoutineClock.Dark && loader.GatesOpen(town.StringId), $"the gates open at dawn (dark {RoutineClock.Dark}, opened {gates.Opened})");
                Check(!gates.HasPass(town), "the night's pass is gone by day");
            }
            CampaignTicker.ForcedHour = -1f;
            GoHome();
            yield return 3f;
        }

        /// <summary>
        /// play:festival (WISHLIST_WORLD 5, D9 lightweight): a town's market day and its culture's feast day (both forced
        /// for the test), the arrival message, bigger crowds (market mornings, all day on the feast), bells at noon.
        /// </summary>
        private IEnumerable<float> Festival()
        {
            RoutineDirector director = RoutineDirector.Instance;
            if (director == null) { Fail("routine director MISSING"); yield break; }
            Settlement town = RoutineTown();
            if (town == null) { Fail("no town at peace to visit"); yield break; }
            string id = town.StringId, culture = town.Culture?.StringId ?? "";
            Check(FestivalDays.Stable("vlandia") == FestivalDays.Stable("vlandia") && FestivalDays.Stable("a") != FestivalDays.Stable("b"), "the day hash is stable");
            float plainMorning = FestivalDays.CrowdScale(id, "town", DayPhase.Morning), plainAfternoon = FestivalDays.CrowdScale(id, "town", DayPhase.Afternoon);
            bool wasMarket = FestivalDays.IsMarketDay(town), wasFeast = FestivalDays.HolyDay(town) != null;
            Record($"  {town.Name} today: market {wasMarket}, feast {wasFeast}, tournament {FestivalDays.HasTournament(town)}; crowd x{plainMorning:F2} morning, x{plainAfternoon:F2} afternoon");
            FestivalDays.ForcedMarketDays.Add(id);
            FestivalDays.ForcedHolyDays.Add(culture);
            try
            {
                Check(FestivalDays.IsMarketDay(town) && FestivalDays.HolyDay(town) != null, $"market and feast day forced ({FestivalDays.HolyDay(town)})");
                string occasion = FestivalDays.Occasion(town);
                Check(occasion != null && occasion.Contains("market day") && occasion.Contains("feast"), $"what is on: {occasion}");
                float m = FestivalDays.CrowdScale(id, "town", DayPhase.Morning), a = FestivalDays.CrowdScale(id, "town", DayPhase.Afternoon), n = FestivalDays.CrowdScale(id, "town", DayPhase.Night);
                Check((wasMarket || m > plainMorning) && (wasFeast || a > plainAfternoon) && n < a, $"crowds: morning x{m:F2} (plain x{plainMorning:F2}), afternoon x{a:F2} (x{plainAfternoon:F2}), night x{n:F2}");
                // Into the town: the arrival message, then noon's bells.
                foreach (float w in At(11.5f)) yield return w;
                Settlements.SettlementPresence presence = Settlements.SettlementPresence.Instance;
                if (presence?.Inside == town)
                {
                    // Already in from an earlier feature: out and in again for the arrival.
                    _world.MainAgent.TeleportToPosition(Ground(town.Position.ToVec2() + new Vec2(600f, 0f)));
                    for (int i = 0; i < 20 && presence.Inside != null; i++) yield return 0.5f;
                }
                foreach (float w in IntoTown(town)) yield return w;
                Check(director.LastOccasion != null && director.LastOccasion.Contains(town.Name.ToString()), $"arriving: \"{director.LastOccasion}\"");
                Townsfolk folk = _world.GetMissionBehavior<Townsfolk>();
                Record($"  townsfolk crowd now {folk?.TargetCount(id) ?? 0} (out {folk?.Count(id) ?? 0})");
                int bells = director.BellAttempts, rung = FestivalDays.BellsRung;
                foreach (float w in At(12.2f)) yield return w;
                Check(director.BellAttempts > bells, $"the feast's noon bells ({director.BellAttempts - bells} rung, sound {(FestivalDays.BellsRung > rung ? "played" : "event missing: " + BattleSettings.HolyDayBells)})");
            }
            finally
            {
                FestivalDays.ForcedMarketDays.Remove(id);
                FestivalDays.ForcedHolyDays.Remove(culture);
                CampaignTicker.ForcedHour = -1f;
            }
            GoHome();
            yield return 3f;
        }

        /// <summary>
        /// play:night (WISHLIST_WORLD 8, torches and D12): after dark the player lights a torch (the native item in the off
        /// hand, a point light on it), the column's torch-bearers light theirs, a hostile party near the player sees it
        /// farther lit and less far dark, the torch goes out, and by day the column's are out.
        /// </summary>
        private IEnumerable<float> NightTorches()
        {
            Torches torches = Torches.Instance;
            Pin("torches", TurnOn("torches"));   // (night_off holds it off: no torch, no spotting by it)
            if (torches == null) { Fail("torches MISSING"); yield break; }
            Check(GameplayHost.Patched.Any(p => p.Contains("GetPartySpottingRange")), "the spotting-range postfix is applied");
            GoHome();
            foreach (float w in At(23f)) yield return w;
            Check(Torches.Night, $"23:00 is dark for torches (dark {RoutineClock.Dark})");
            Agent me = _world.MainAgent;
            Check(torches.Light(me) && torches.PlayerLit, $"the player lights a torch ({me.Equipment[EquipmentIndex.ExtraWeaponSlot].Item?.StringId ?? "nothing"} in the extra slot)");
            yield return 5f;
            Check(torches.Lights >= 1 && torches.Lights <= Torches.LightCap, $"torchlight: {torches.Lights} point lights on {torches.Lit} torches");
            int men = Party.PartyPresence.Instance?.PlayerMen.Count(a => a != me) ?? 0;
            int every = BattleSettings.TorchColumnEvery;
            if (every > 0 && men >= every) Check(torches.ColumnLit >= men / every, $"the column's torch-bearers: {torches.ColumnLit} of {men} men (one in {every})");
            else Record($"  column of {men}: too few for a torch-bearer (one in {every})");
            // D12 against the nearest hostile party (reach ignored: its distance is the campaign's).
            MobileParty foe = MobileParty.All.Where(p => p != MobileParty.MainParty && p.IsActive && p.MapFaction != null && p.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction))
                .OrderBy(p => (p.Position.ToVec2() - MobileParty.MainParty.Position.ToVec2()).LengthSquared).FirstOrDefault();
            if (foe != null)
            {
                float lit = Torches.SpottingFactor(foe, 1e6f);
                Torches.ColumnHeld = true;
                torches.Douse(me);
                foreach (Agent a in _world.Agents.ToList()) torches.Douse(a);
                yield return 2.5f;
                float dark = Torches.SpottingFactor(foe, 1e6f);
                Check(lit > 0f && dark < 0f, $"{foe.Name} sees a lit party farther (x{1f + lit:F1}) and a dark one less far (x{1f + dark:F1}); range now {Campaign.Current.Models.MapVisibilityModel.GetPartySpottingRange(foe).ResultNumber:F1}, adjusted {Torches.SpottingAdjusted} times");
            }
            else
            {
                Record("  no hostile party in the campaign: spotting not compared");
                torches.Douse(me);
            }
            Check(!torches.PlayerLit && me.Equipment[EquipmentIndex.ExtraWeaponSlot].IsEmpty, "the torch is out and gone from the hand");
            Torches.ColumnHeld = false;
            foreach (float w in At(12f)) yield return w;
            yield return 3f;
            Check(torches.ColumnLit == 0 && Torches.SpottingFactor(foe, 1e6f) == 0f, $"by day no torches and no night spotting ({torches.ColumnLit} lit)");
            CampaignTicker.ForcedHour = -1f;
            yield return 2f;
        }
    }
}
