using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Arena;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Pacing;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Issues;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>The town and village things to do, start to finish with nothing forced (THINGS_TO_DO_STATUS.md; the words run
    /// under <see cref="ShortcutGuard"/> through ThingsWord).</summary>
    public partial class AutoTestPlay
    {
        /// <summary>What every town's notables offer by their own check (native's OnCheckForIssue, as JobsBehavior answers it now).</summary>
        private Dictionary<string, int> JobOffers(out int towns, out int townsWithGate)
        {
            var offers = new Dictionary<string, int>();
            towns = 0;
            townsWithGate = 0;
            foreach (Settlement s in Settlement.All.Where(x => x.IsTown))
            {
                towns++;
                bool gate = false;
                foreach (Hero n in s.Notables)
                {
                    JobsBehavior.OffersFor(n, (h, t, ok) =>
                    {
                        if (!ok) return;
                        offers[t.Name] = offers.TryGetValue(t.Name, out int c) ? c + 1 : 1;
                        if (t == typeof(GateDutyJobIssue)) gate = true;
                    });
                }
                if (gate) townsWithGate++;
            }
            return offers;
        }

        /// <summary>The nearest towns' boards read through their prompt until one carries a notice of this kind whose giver lives
        /// there; the notice taken down as the inquiry's choice does. Null when none had come up.</summary>
        private IEnumerable<float> BoardNotice(Func<IssueBase, bool> kind, int maxTowns, Action<IssueBase, Settlement> found)
        {
            NoticeBoards nb = NoticeBoards.Instance;
            InteractionHub hub = InteractionHub.Instance;
            Vec2 here = _world.MainAgent.Position.AsVec2;
            var towns = Settlement.All.Where(s => s.IsTown && s.MapFaction != null && !s.MapFaction.IsAtWarWith(Hero.MainHero.MapFaction))
                .OrderBy(s => (LivingWorld.MapToScene(s.Position.ToVec2()) - here).LengthSquared).Take(maxTowns).ToList();
            var census = new List<string>();
            foreach (Settlement town in towns)
            {
                _world.MainAgent.TeleportToPosition(Ground(LivingWorld.MapToScene(town.GatePosition.ToVec2())));
                for (int i = 0; i < 30 && !(nb.Point != null && nb.Town == town); i++) yield return 1f;
                if (nb.Point == null || nb.Town != town) { census.Add($"{town.Name}: no board"); continue; }
                _world.MainAgent.TeleportToPosition(nb.Point.GameEntity.GlobalPosition + new Vec3(0.8f, 0f, 0.2f));
                yield return 1f;
                string prompt = hub.Prompt(nb.Point);
                int reads = nb.Reads;
                bool used = prompt != null && hub.TryInteract(nb.Point);
                yield return 1.5f;
                InformationManager.HideInquiry();
                if (!used || nb.Reads == reads) { census.Add($"{town.Name}: the board's prompt did not read it ({prompt ?? "no prompt"})"); continue; }
                List<IssueBase> notices = NoticeBoards.Notices(town);
                census.Add($"{town.Name}: \"{prompt}\", {notices.Count} notices ({string.Join(", ", notices.Select(n => n.GetType().Name).Distinct())})");
                IssueBase hit = notices.FirstOrDefault(n => kind(n) && n.IssueOwner?.CurrentSettlement == town);
                if (hit == null) continue;
                nb.Choose(hit);   // (what picking it on the inquiry calls)
                foreach (string c in census) Record($"  {c}");
                Record($"  chosen: {nb.LastChosen}");
                found(hit, town);
                yield break;
            }
            foreach (string c in census) Record($"  {c}");
        }

        /// <summary>"play:things_gate", launched with set:alive_jobs_gate_share=1 on the mode line (so the campaign's own issue
        /// rolls are made under the switch): a gate shift found, taken and stood, nothing forced. The nearest towns' boards are read
        /// through their prompt until one carries a gate shift that came up by itself; its giver is found in the streets and the job
        /// taken in a talk; the player walks to the gate and stands there. Travellers come up by themselves (GateTraffic) and each
        /// is dealt with in a real talk ("Open your load", or the gate kept shut on a late one); the shift's hours pass on the
        /// campaign's own clock. Asserts: with the switch on gate duty is on offer in most towns (and counted with it off); a
        /// notice had come up by itself; taken by talk; travellers came and were spoken to; the quest succeeded on its own hourly
        /// tick; the pay, the travellers' coin and the giver's regard.</summary>
        private IEnumerable<float> ThingsGate()
        {
            NoticeBoards nb = NoticeBoards.Instance;
            InteractionHub hub = InteractionHub.Instance;
            GateTraffic traffic = GateTraffic.Instance;
            if (nb == null || hub == null || traffic == null) { Fail("a system is missing"); yield break; }
            bool launched = BattleSettings.AliveJobsGateShare;
            Dictionary<string, int> on = JobOffers(out int towns, out int withGate);
            Record($"  alive_jobs_gate_share as launched: {(launched ? 1 : 0)}; the notables' own offers in {towns} towns: {string.Join(", ", on.OrderByDescending(k => k.Value).Select(k => $"{k.Value} {k.Key}"))}; gate duty in {withGate} towns");
            Check(launched && withGate * 2 >= towns, $"gate duty is on offer in most towns ({withGate} of {towns}; the word needs set:alive_jobs_gate_share=1 on the mode line: {launched})");
            int came = Campaign.Current.IssueManager.Issues.Values.Count(i => i is GateDutyJobIssue);
            Record($"  gate shifts that have come up by themselves on the map: {came}");
            foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;
            CampaignTicker.ForcedHour = 10f;

            IssueBase shift = null;
            Settlement at = null;
            foreach (float s in BoardNotice(n => n is GateDutyJobIssue, 10, (i, t) => { shift = i; at = t; })) yield return s;
            if (shift == null) { Fail("no gate shift had come up on the boards of the 10 nearest towns"); CampaignTicker.ForcedHour = -1f; yield break; }

            // The giver, in his town, in a talk.
            Hero giver = shift.IssueOwner;
            Agent him = null;
            foreach (float s in FindPerson(giver, at, a => him = a)) yield return s;
            if (him == null) { Fail($"{giver.Name} can't be found in {at.Name}'s streets"); CampaignTicker.ForcedHour = -1f; yield break; }
            var heard = new List<string>();
            foreach (float s in RealTalk(him, o => o.Id != null && o.Id.Contains("issue") && !o.Id.Contains("reject") && !o.Id.Contains("alternative") && !o.Id.Contains("lord"), heard)) yield return s;
            foreach (string line in heard.Take(6)) Record($"  [{giver.Name}] {line}");
            GateDutyJobQuest q = Campaign.Current.QuestManager.Quests.OfType<GateDutyJobQuest>().FirstOrDefault(x => x.IsOngoing && x.QuestGiver == giver);
            Check(q != null, $"the shift taken in a talk with {giver.Name}: {q?.Title}");
            if (q == null) { CampaignTicker.ForcedHour = -1f; yield break; }

            // To the post, on foot.
            Vec2 gate = q.Gate, centre = LivingWorld.MapToScene(at.Position.ToVec2());
            Vec2 outward = (gate - centre).LengthSquared > 1f ? (gate - centre).Normalized() : new Vec2(1f, 0f);
            _world.MainAgent.TeleportToPosition(Ground(gate + outward * 30f));
            yield return 2f;
            foreach (float s in Glide(new List<Vec2> { gate + outward * 6f }, 2f, () => false, 30f)) yield return s;
            int gold0 = Hero.MainHero.Gold, done0 = JobsLog.Done, failed0 = JobsLog.Failed, spawned0 = traffic.Spawned;
            int pay = q.RewardGold;
            float regard0 = giver.GetRelationWithPlayer();
            double hour0 = CampaignTime.Now.ToHours;
            float t0 = _world.CurrentTime;
            int spoken = 0, noPrompt = 0;
            var said = new List<string>();
            // The shift: its hours on the campaign's clock (about two real minutes each at the walking pace), travellers as they come.
            while (q.IsOngoing && _world.CurrentTime - t0 < 840f)
            {
                GateTraffic.Arrival a = traffic.Arrivals.FirstOrDefault(x => x.Arrived && !x.Done && x.Man != null && x.Man.IsActive());
                if (a == null) { yield return 1f; continue; }
                string prompt = null;
                for (int i = 0; i < 20 && (prompt = hub.Prompt(a.Man)) == null; i++) yield return 0.5f;
                if (prompt == null) { noPrompt++; yield return 3f; continue; }
                Agent me = _world.MainAgent;
                if ((me.Position - a.Man.Position).Length > 2.5f)
                    foreach (float s in Glide(new List<Vec2> { a.Man.Position.AsVec2 + (me.Position.AsVec2 - a.Man.Position.AsVec2).Normalized() * 1.8f }, 2f, () => false, 6f)) yield return s;
                heard.Clear();
                bool chosen = false;
                foreach (float s in RealTalk(a.Man, o => { if (chosen || (o.Id != "cwe_gate_search" && o.Id != "cwe_gate_shut")) return false; chosen = true; return true; }, heard)) yield return s;
                if (chosen) spoken++;
                if (heard.Count > 0 && said.Count < 4) said.Add(heard[0]);
                if (!a.Done) yield return 2f;   // (the talk did not settle him: not again this second)
            }
            float minutes = (_world.CurrentTime - t0) / 60f;
            foreach (string line in said) Record($"  [traveller] {line}");
            Record($"  the shift: {minutes:F1} real minutes, {CampaignTime.Now.ToHours - hour0:F1} campaign hours; {traffic.Spawned - spawned0} travellers came, {spoken} spoken to, {q.Handled} turned back, {q.Lax} waved through with contraband, {noPrompt} without a prompt");
            Check(traffic.Spawned > spawned0 && spoken > 0, $"travellers came up by themselves and were dealt with in a talk ({traffic.Spawned - spawned0} came, {spoken} spoken to)");
            Check(q.IsFinalized && JobsLog.Done == done0 + 1 && JobsLog.Failed == failed0, $"the shift stood to its end on the campaign's hours ({q.Hours} of {GateDutyJobQuest.ShiftHours}): {JobsLog.Last}");
            Check(Hero.MainHero.Gold >= gold0 + pay, $"paid: gold {gold0} -> {Hero.MainHero.Gold} (the shift {pay}, 10 a traveller turned back)");
            Check(giver.GetRelationWithPlayer() > regard0, $"{giver.Name}'s regard {regard0:F0} -> {giver.GetRelationWithPlayer():F0}");
            // The travellers came and went out of sight (alive_jobs_gate_traffic_unseen; the NPC audit's item 41): the last walk off
            // after the shift, then the counts.
            if (BattleSettings.AliveJobsGateTrafficUnseen) for (int i = 0; i < 260 && traffic.Arrivals.Count > 0; i++) yield return 0.5f;
            Record($"  travellers in plain view: {traffic.SpawnedInView} of {traffic.Spawned} came into being where the player could see, {traffic.FadedInView} faded so; {traffic.Arrivals.Count} still about (alive_jobs_gate_traffic_unseen={(BattleSettings.AliveJobsGateTrafficUnseen ? 1 : 0)})");
            if (BattleSettings.AliveJobsGateTrafficUnseen)
                Check(traffic.SpawnedInView == 0 && traffic.FadedInView == 0 && traffic.Arrivals.Count == 0,
                      $"the travellers came and went out of the player's sight ({traffic.SpawnedInView} came, {traffic.FadedInView} faded in view; {traffic.Arrivals.Count} left)");
            CampaignTicker.ForcedHour = -1f;
        }

        /// <summary>A place a patron or a board named is a row of the land's table that stands.</summary>
        private static bool NamesAValleyPlace(CalradiaWorldEngine.Gameplay.Logic.PlaceLead l)
        {
            CalradiaWorldEngine.Gameplay.Logic.LandPlace p = LandMeetings.Table?.Get(l.PlaceId);
            return p != null && CalradiaWorldEngine.Gameplay.Logic.LandPlaceTable.Stands(p);
        }

        /// <summary>Choices in a real talk: the options with these ids taken in this order, once each (anything else left alone);
        /// what was heard is kept.</summary>
        private IEnumerable<float> TalkChoice(Agent who, List<string> heard, Action<bool> chosen, params string[] ids)
        {
            var left = new List<string>(ids);
            foreach (float s in RealTalk(who, o => { if (left.Count == 0 || o.Id != left[0]) return false; left.RemoveAt(0); return true; }, heard)) yield return s;
            chosen(left.Count == 0);
        }

        private TaleWorlds.Engine.Camera _thingsCam;

        /// <summary>Eye spots round a building's back, each a ground point and a height over it: ring distances from the door, bearings either side of straight back.</summary>
        private static List<(Vec2 At, float Up)> BackSpots(Vec2 door, Vec2 inward, params float[] ups)
        {
            var spots = new List<(Vec2, float)>();
            foreach (float r in new[] { 22f, 17f, 28f, 13f })
                foreach (float deg in new[] { 0f, 30f, -30f, 60f, -60f, 90f, -90f })
                    foreach (float up in ups)
                    {
                        float a = deg * (float)Math.PI / 180f, cs = (float)Math.Cos(a), sn = (float)Math.Sin(a);
                        spots.Add((door + new Vec2(inward.x * cs - inward.y * sn, inward.x * sn + inward.y * cs) * r, up));
                    }
            return spots;
        }

        /// <summary>The first of the spots from which a still sees the target: nothing within the first 60 % of the way to it (a still from among trees or inside a wall shows bark and stone:
        /// run 20261125_020713's tavern_up was the inside of a wall, tavern_back looked between trunks) and nothing over the eye. The target is on the wall to be seen, so the ray may end on it.
        /// Falls back to the first spot, and says so.</summary>
        private Vec3 ClearEye(string name, Vec3 target, List<(Vec2 At, float Up)> spots)
        {
            Vec3 first = Vec3.Zero;
            for (int i = 0; i < spots.Count; i++)
            {
                Vec3 eye = Ground(spots[i].At) + new Vec3(0f, 0f, spots[i].Up);
                if (i == 0) first = eye;
                Vec3 dir = target - eye;
                float len = dir.Length;
                if (len < 6f) continue;
                bool ahead = _world.Scene.RayCastForClosestEntityOrTerrain(eye, target, out float dist, 0.05f, TaleWorlds.Engine.BodyFlags.None);
                if (ahead && dist < 0.6f * len) continue;
                if (_world.Scene.RayCastForClosestEntityOrTerrain(eye, eye + new Vec3(0f, 0f, 1.5f), out float _, 0.05f, TaleWorlds.Engine.BodyFlags.None)) continue;
                Record($"  (still {name}: eye spot {i + 1} of {spots.Count} sees the wall{(ahead ? $", first thing met {dist:F0} of {len:F0} m out" : "")})");
                return eye;
            }
            Record($"  (still {name}: no spot of {spots.Count} was clear; the first is used)");
            return first;
        }

        /// <summary>A still from a set eye towards a point (the river-ship shot's convention), saved in the module's own screens
        /// folder (never the world data's: for MiniHy that is HyMap, read-only).</summary>
        private IEnumerable<float> StillShot(string name, Vec3 eye, Vec3 look)
        {
            var screen = TaleWorlds.ScreenSystem.ScreenManager.TopScreen as TaleWorlds.MountAndBlade.View.Screens.MissionScreen
                         ?? _world.MissionBehaviors.OfType<TaleWorlds.MountAndBlade.View.MissionViews.MissionView>().FirstOrDefault()?.MissionScreen;
            if (screen == null) { Record($"  (no mission screen: no shot {name})"); yield break; }
            if (_thingsCam == null) _thingsCam = TaleWorlds.Engine.Camera.CreateCamera();
            Vec3 dv = look - eye;
            float yaw = (float)Math.Atan2(dv.x, dv.y), pitch = (float)Math.Atan2(dv.z, Math.Max(0.1f, dv.AsVec2.Length));
            _thingsCam.Frame = TaleWorlds.Engine.Camera.ConstructCameraFromPositionElevationBearing(eye, pitch, -yaw);
            _thingsCam.SetFovVertical(60f * (float)Math.PI / 180f, TaleWorlds.Engine.Screen.AspectRatio, 0.1f, 12500f);
            screen.CustomCamera = _thingsCam;
            yield return 3f;   // (the view renders, its textures stream)
            string dir = System.IO.Path.Combine(ModulePaths.Own, "screens", "things_town");
            string file = System.IO.Path.Combine(dir, name + ".png");
            try { System.IO.Directory.CreateDirectory(dir); TaleWorlds.Engine.Utilities.TakeScreenshotAsPng(file); }
            catch (Exception e) { Record($"  (shot {name} failed: {e.Message})"); }
            yield return 1.5f;
            if (screen.CustomCamera == _thingsCam) screen.CustomCamera = null;
            Record($"  shot {name}: eye ({eye.x:F0},{eye.y:F0},{eye.z:F1}) towards ({look.x:F0},{look.y:F0},{look.z:F1}) -> {file}");
        }

        /// <summary>"play:things_tavern": an evening at the start town's tavern, nothing forced, whichever way it stands.
        /// <list type="bullet">
        /// <item>Open, its room in its own building (interiors_in_buildings=1 as the package ships Sargot): two street stills (the
        /// tavern's roof, the keep's wall); in by the door's own "Enter" through the use key; the room's floor against the street
        /// door, and the cast's height over that floor (the coordinator's 12-12 23:33 HOTFIX? check: the shipped table may stand the
        /// room 2.785 m high).</item>
        /// <item>Shut (interiors_closed: every other town as shipped) with alive_tavern_yard on: the drinkers' table before the door,
        /// come by itself, and the board game's host there someone the use key can speak to.</item>
        /// <item>Shut without it: nobody to drink with -- recorded, and the word fails (what players have there today).</item>
        /// </list>
        /// Then with one patron, each in a real talk through the use key's prompt: a drink stood; a rumour asked for; dice for ten
        /// denars as they fall; arm-wrestling for twenty, the push made by holding the attack button and letting go in the green,
        /// as the bar shows a player; the insult, and the fist fight fought with the attack key's own blows until someone is out or
        /// the watch breaks it up. Then the barmaid's round and the bard, where they stand. Asserts: each line was offered; the
        /// coin, morale, skill and renown each outcome pays or costs; the bout and the brawl ended by themselves with everyone's
        /// weapons and sides back.</summary>
        private IEnumerable<float> ThingsTavern()
        {
            TavernLife tl = TavernLife.Instance;
            InteractionHub hub = InteractionHub.Instance;
            TavernExtras tx = TavernExtras.Instance;
            ArmWrestle aw = ArmWrestle.Instance;
            FistFights ff = FistFights.Instance;
            if (tl == null || hub == null || tx == null || aw == null || ff == null) { Fail("a system is missing"); yield break; }
            Settlement town = StartTown();
            bool shut = Interiors.Interiors.IsClosedRoom(town.StringId, "tavern");
            bool placed = Interiors.InBuildings.IsPlaced(town.StringId, "tavern");
            Record($"  {town.Name}'s tavern: {(shut ? "shut, its people out before the door" : placed ? "open, its room in its own building" : "open, its room a pocket")} " +
                   $"(alive_tavern_yard {(BattleSettings.AliveTavernYard ? 1 : 0)}, interiors_in_buildings {(BattleSettings.InteriorsInBuildings ? 1 : 0)}, interiors_closed {(BattleSettings.InteriorsClosed ? 1 : 0)} as launched)");
            var door = Interiors.Interiors.DoorFrame(town.StringId, "tavern");
            if (!door.HasValue) { Fail($"{town.Name} has no tavern door in the catalog"); yield break; }
            foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;
            CampaignTicker.ForcedHour = 19f;

            // Into the town, then before the door.
            Settlements.SettlementPresence presence = Settlements.SettlementPresence.Instance;
            _world.MainAgent.TeleportToPosition(Ground(LivingWorld.MapToScene(town.GatePosition.ToVec2())));
            yield return 3f;
            Vec2 o = door.Value.Outward.LengthSquared > 1e-4f ? door.Value.Outward.Normalized() : new Vec2(0f, 1f);
            Vec3 d = door.Value.Door;
            Vec2 from = d.AsVec2 + o * 5f;   // (among the places before the door, at its height: farther out may be a house across the street)
            _world.MainAgent.TeleportToPosition(new Vec3(from.x, from.y, d.z + 0.3f));
            for (int i = 0; i < 30 && presence != null && presence.Inside != town; i++) yield return 1f;
            for (int i = 0; i < 120 && People.SettlementPeople.Instance?.CastIn != true; i++) yield return 0.5f;   // (the town's own people follow its streaming)
            Agent patron = null;
            Agent me = _world.MainAgent;
            Vec2 table = Vec2.Invalid;   // (the yard's drinkers' table: stand on its far side)
            string venue;
            if (!shut)
            {
                venue = "room";
                // The street: the tavern's roof and the keep's wall, as a passer-by sees them.
                Vec3 street = Ground(d.AsVec2 + o * 20f);
                foreach (float s in StillShot("tavern_roof_" + town.StringId, street + new Vec3(0f, 0f, 1.7f), d + new Vec3(0f, 0f, 6f))) yield return s;
                // D021's questions (does the room cross out of its house?), as R-98 run A asked them: the two front corners from the street, the back wall and the upper
                // floor from the terrace behind, and T01's roof camera (Sargot only: hyw's 56.6 m west, 7.7 m north and 26.1 m up of the door, looking east 24 deg down).
                // Named tavern_<spot>_<town> in screens/things_town; the interiors owner reads them (VALLEY_RPG_PLAN; interiors_extra_rows' proof).
                Vec2 left = o.LeftVec(), inward = -o;
                Vec3 doorAt = d + new Vec3(0f, 0f, 3f);
                foreach (float s in StillShot("tavern_street_l_" + town.StringId, Ground(d.AsVec2 + o * 14f + left * 9f) + new Vec3(0f, 0f, 1.7f), doorAt + new Vec3(left.x, left.y, 0f) * 7f + new Vec3(inward.x, inward.y, 0f) * 3f)) yield return s;
                foreach (float s in StillShot("tavern_street_r_" + town.StringId, Ground(d.AsVec2 + o * 14f - left * 9f) + new Vec3(0f, 0f, 1.7f), doorAt - new Vec3(left.x, left.y, 0f) * 7f + new Vec3(inward.x, inward.y, 0f) * 3f)) yield return s;
                // (the back and the upper floor from a spot with a clear sight: run 20261125_020713 stood the eye among trunks and inside a wall)
                Vec3 backAim = d + new Vec3(inward.x, inward.y, 0f) * 10f + new Vec3(0f, 0f, 2.5f), upAim = d + new Vec3(inward.x, inward.y, 0f) * 10f + new Vec3(0f, 0f, 5f);
                foreach (float s in StillShot("tavern_back_" + town.StringId, ClearEye("tavern_back", backAim, BackSpots(d.AsVec2, inward, 1.7f)), backAim)) yield return s;
                foreach (float s in StillShot("tavern_up_" + town.StringId, ClearEye("tavern_up", upAim, BackSpots(d.AsVec2, inward, 6f, 9f)), upAim)) yield return s;
                if (town.StringId == "town_V1")
                {
                    Vec3 roofEye = d + new Vec3(-56.55f, 7.70f, 26.09f);
                    foreach (float s in StillShot("tavern_roof_t01_" + town.StringId, roofEye, roofEye + new Vec3(50f, 0f, -22.3f))) yield return s;
                }
                var hall = Interiors.Interiors.DoorFrame(town.StringId, "lordshall");
                if (hall.HasValue)
                {
                    Vec2 ho = hall.Value.Outward.LengthSquared > 1e-4f ? hall.Value.Outward.Normalized() : new Vec2(0f, 1f);
                    Vec3 hs = Ground(hall.Value.Door.AsVec2 + ho * 24f);
                    foreach (float s in StillShot("keep_wall_" + town.StringId, hs + new Vec3(0f, 0f, 1.7f), hall.Value.Door + new Vec3(0f, 0f, 6f))) yield return s;
                }
                // In by the door, as the use key does it.
                me = _world.MainAgent;
                Vec2 stand = d.AsVec2 + o * 1.6f;
                me.TeleportToPosition(new Vec3(stand.x, stand.y, d.z + 0.2f));
                me.LookDirection = new Vec3(-o.x, -o.y, 0f);
                yield return 1.5f;
                UsableMissionObject use = null;
                for (int i = 0; i < 40 && (use = DoorUsePoint(d)) == null; i++) yield return 0.5f;
                string doorPrompt = use != null ? hub.Prompt(use) : null;
                float streetZ = _world.MainAgent.Position.z;
                Check(doorPrompt != null && doorPrompt.Contains("Enter"), $"the tavern door offers \"{doorPrompt}\" (use point {(use != null ? (use.GameEntity.GlobalPosition - d).Length.ToString("F1") + " m from the catalog's door" : "none")})");
                if (doorPrompt != null) hub.TryInteract(use);
                for (int i = 0; i < 120 && !(Interiors.Interiors.IsInside && Interiors.Interiors.Current?.LocationId == "tavern"); i++) yield return 0.5f;
                bool inside = Interiors.Interiors.IsInside && Interiors.Interiors.Current?.LocationId == "tavern";
                Check(inside, $"in through the door ({(inside ? "inside the tavern" : Interiors.Interiors.Current?.LocationId ?? "still outside")})");
                if (!inside) { CampaignTicker.ForcedHour = -1f; yield break; }
                yield return 2.5f;
                me = _world.MainAgent;
                float floor = me.Position.z;
                string frameZ = Interiors.InBuildings.TryFrame(town.StringId, "tavern", out MatrixFrame rf) ? rf.origin.z.ToString("F2") : "none";
                Record($"  the room: the player's floor z {floor:F2}; the street door z {d.z:F2} (the catalog), where he stood outside {streetZ:F2}; the room's placed frame z {frameZ}; the floor stands {floor - d.z:F2} m over the door");
                Check(Math.Abs(floor - d.z) < 1.2f, $"the room's floor is at its street door's height ({floor - d.z:F2} m apart; 2.8 m is the 12-12 23:33 table fault)");
                // The room's cast: who stands there, and at what height over the floor.
                List<Agent> patrons = new List<Agent>();
                for (int i = 0; i < 60; i++)
                {
                    me = _world.MainAgent;
                    patrons = _world.Agents.Where(a => TavernBrawl.IsPatron(a) && (a.Position - me.Position).Length < 40f).OrderBy(a => (a.Position - me.Position).LengthSquared).ToList();
                    if (patrons.Count > 0) break;
                    yield return 1f;
                }
                var cast = _world.Agents.Where(a => a.IsActive() && a.IsHuman && !a.IsMainAgent && (a.Position - me.Position).Length < 40f).ToList();
                Record($"  the room's cast ({cast.Count}): {string.Join(", ", cast.Take(12).Select(a => $"{(a.Character as CharacterObject)?.Occupation} {a.Position.z - floor:+0.0;-0.0}"))}" +
                       $"{(cast.Count > 12 ? " ..." : "")}; {cast.Count(a => Math.Abs(a.Position.z - floor) > 1f)} more than 1 m off the player's floor");
                // (One 6 m or more in from where the player came in, if there is one: run 20261113_071417's brawl, beside the door,
                // carried the player out across it mid-fight.)
                Vec3 cameIn = me.Position;
                patron = patrons.FirstOrDefault(a => (a.Position - cameIn).Length >= 6f) ?? patrons.FirstOrDefault();
                Check(patron != null, $"a patron in the room ({patrons.Count} patrons; this one {(patron != null ? (patron.Position - cameIn).Length.ToString("F1") : "?")} m in from the door)");
                // The room from inside, for the evening's pictures: from where the player stands (just in by the door) down the room, and at the patron.
                Vec3 inEye = me.GetEyeGlobalPosition();
                foreach (float s in StillShot("tavern_inside_door_" + town.StringId, inEye, inEye + new Vec3(inward.x, inward.y, 0f) * 8f)) yield return s;
                if (patron != null) foreach (float s in StillShot("tavern_inside_patron_" + town.StringId, inEye, patron.GetEyeGlobalPosition())) yield return s;
                me = _world.MainAgent;
                // (The stills take some 9 s: run 20261125_095943's patron, picked before them, was off his chair after them and no handler took him. He is picked again
                // now, among the room's people on its floor who answer the use key, the seated first, as a player looks round for someone to talk to.)
                Agent first = patron;
                var answering = _world.Agents.Where(a => TavernBrawl.IsPatron(a) && (a.Position - me.Position).Length < 40f && Math.Abs(a.Position.z - floor) < 1f && hub.Prompt(a) != null)
                    .OrderByDescending(a => a.IsUsingGameObject).ThenBy(a => (a.Position - cameIn).Length >= 6f ? 0 : 1).ThenBy(a => (a.Position - me.Position).LengthSquared).ToList();
                Record($"  after the stills: {answering.Count} patrons on the room's floor answer the use key; the first pick {first?.Name} ({(first?.Character as CharacterObject)?.Occupation}, " +
                       $"seated {first?.IsUsingGameObject}, {(first != null ? first.Position.z - floor : 0f):+0.0;-0.0} m over the floor, one of the town's people {(first != null && People.SettlementPeople.Instance?.Of(first) != null)}, " +
                       $"answers {(first != null && hub.Prompt(first) != null)})");
                if (answering.Count > 0) patron = answering[0];
            }
            else if (BattleSettings.AliveTavernYard)
            {
                venue = "yard";
                for (int i = 0; i < 40 && !(tl.YardOpen && tl.YardDrinkers.Count > 0); i++) yield return 0.5f;
                Record($"  the yard: {tl.LastReport}");
                Check(tl.YardOpen && tl.YardDrinkers.Count >= 2, $"the drinkers' table stood before the shut door when the player came ({tl.YardDrinkers.Count} drinkers, {(tl.DrinkersAt.IsValid ? (tl.DrinkersAt - d.AsVec2).Length.ToString("F0") + " m from the door" : "no table")})");
                if (tl.YardDrinkers.Count == 0) { CampaignTicker.ForcedHour = -1f; yield break; }
                yield return 3f;   // (they settle on their chairs)
                // The board game's host at the yard's other table: he must be someone the use key can speak to (a stand-in of
                // ours set there before the tavern's own host had come out could not be, nor could the real one).
                string hostPrompt = null;
                for (int i = 0; i < 60 && (tl.GameHost == null || (hostPrompt = hub.Prompt(tl.GameHost)) == null); i++) yield return 0.5f;
                Check(tl.GameHost != null && hostPrompt != null, $"the yard's game host can be asked for a game through the use key (\"{hostPrompt}\"; host {tl.GameHost?.Name}, the tavern's own host took the chair from a stand-in {TavernLife.HostsAdopted} times)");
                patron = tl.YardDrinkers[0];
                table = tl.DrinkersAt;
            }
            else
            {
                // As shipped in every town but the ones whose rooms stand in their buildings: who is out before the shut door.
                yield return 5f;
                me = _world.MainAgent;
                var outside = _world.Agents.Where(a => a.IsActive() && a.IsHuman && !a.IsMainAgent && (a.Position.AsVec2 - d.AsVec2).Length < 25f).ToList();
                Record($"  before the shut door ({outside.Count}): {string.Join(", ", outside.Take(12).Select(a => (a.Character as CharacterObject)?.Occupation.ToString() ?? "?"))}");
                Fail($"{town.Name}'s tavern is shut and nobody before its door will drink, dice, arm-wrestle or brawl: the patrons' lines need the room, or alive_tavern_yard");
                CampaignTicker.ForcedHour = -1f;
                yield break;
            }
            if (patron == null) { if (venue == "room") Interiors.Interiors.Exit(); CampaignTicker.ForcedHour = -1f; yield break; }
            me = _world.MainAgent;
            foreach (float s in StepBeside(patron, table)) yield return s;
            for (int i = 0; i < 20 && hub.Prompt(patron) == null; i++) yield return 0.5f;
            string prompt = hub.Prompt(patron);
            Check(prompt != null, $"a patron in the {venue} can be spoken to through the use key: \"{prompt}\" (seated {patron.IsUsingGameObject})");
            if (prompt == null) { if (venue == "room") Interiors.Interiors.Exit(); CampaignTicker.ForcedHour = -1f; yield break; }
            var heard = new List<string>();
            bool took = false;

            // 1. A drink.
            int gold = Hero.MainHero.Gold;
            float morale = MobileParty.MainParty.RecentEventsMorale;
            foreach (float s in TalkChoice(patron, heard, c => took = c, "cwe_brawl_drink")) yield return s;
            foreach (string line in heard.Take(1)) Record($"  [drinker] {line}");
            Check(took && Hero.MainHero.Gold == gold - 5 && MobileParty.MainParty.RecentEventsMorale >= morale + 0.99f,
                  $"a drink stood: gold {gold} -> {Hero.MainHero.Gold}, recent morale {morale:F0} -> {MobileParty.MainParty.RecentEventsMorale:F0}");

            // 2. A rumour.
            heard.Clear();
            int told0 = ValleyLeads.Tellings;
            foreach (float s in TalkChoice(patron, heard, c => took = c, "cwe_tavern_rumour")) yield return s;
            Check(took, "\"Heard anything worth hearing?\" was offered and answered");
            foreach (string line in heard.Take(2)) Record($"  [drinker] {line}");
            // tavern_place_rumours: asked again as a player would (up to six asks) until the patron names a place; the place is the table's, said with the way there,
            // and pencilled on the map. (Three asks in five name one when the town has news, so six asks miss with 0.4^6 = 0.4 %.)
            if (BattleSettings.TavernPlaceRumours)
            {
                for (int ask = 1; ask < 6 && ValleyLeads.Tellings == told0; ask++)
                {
                    heard.Clear();
                    foreach (float s in TalkChoice(patron, heard, c => took = c, "cwe_tavern_rumour")) yield return s;
                }
                CalradiaWorldEngine.Gameplay.Logic.PlaceLead named = ValleyLeads.Tellings > told0 ? ValleyLeads.LastTold : null;
                Check(named != null, $"a patron named a place of the land when asked (tavern_place_rumours): {(named == null ? "none in six asks; " + ValleyLeads.For(town).Count + " places to tell of" : named.What + ", " + named.Distance.ToString("F0") + " m")}");
                if (named != null)
                {
                    Check(heard.Any(h => h.Contains(named.Where)), $"the patron said the way there: \"{named.Where}\" (heard: {string.Join(" / ", heard.Take(2))})");
                    Check(NamesAValleyPlace(named), $"the place is one the table has, standing: {named.PlaceId}");
                }
            }

            // 3. Dice, as they fall.
            heard.Clear();
            gold = Hero.MainHero.Gold;
            int games = tx.DiceGames;
            foreach (float s in TalkChoice(patron, heard, c => took = c, "cwe_tavern_dice", "cwe_dice_10")) yield return s;
            int diceGold = Hero.MainHero.Gold - gold;
            bool diceOk = tx.DiceGames == games + 1 && (tx.LastDice.Contains("You win") ? diceGold == 10 : tx.LastDice.Contains("You lose") ? diceGold == -10 : diceGold == 0);
            Check(took && diceOk, $"dice for ten: \"{tx.LastDice}\" (gold {gold} -> {Hero.MainHero.Gold})");

            // 4. Arm-wrestling for twenty: the attack button held, let go in the green.
            heard.Clear();
            gold = Hero.MainHero.Gold;
            int bouts = aw.Bouts;
            float athl0 = Hero.MainHero.HeroDeveloper.GetSkillXp(DefaultSkills.Athletics);
            foreach (float s in TalkChoice(patron, heard, c => took = c, "cwe_arm_ask", "cwe_arm_20")) yield return s;
            foreach (string line in heard.Take(2)) Record($"  [drinker] {line}");
            for (int i = 0; i < 24 && aw.Now != ArmWrestle.Phase.Contest && (i < 4 || aw.Now != ArmWrestle.Phase.None); i++) yield return 0.5f;
            Check(took && aw.Now == ArmWrestle.Phase.Contest, $"the bout began from the talk, both at the table (phase {aw.Now}; the stake taken: gold {gold} -> {Hero.MainHero.Gold})");
            if (aw.Now == ArmWrestle.Phase.Contest)
            {
                SimInput sim = SimInput.Install();
                if (sim == null) Fail("simulated input not installed");
                else
                {
                    sim.Gamepad = false; sim.KeyboardMouse = true;
                    bool held = false;
                    int pushes = 0;
                    float t0 = _world.CurrentTime;
                    while (aw.Now == ArmWrestle.Phase.Contest && _world.CurrentTime - t0 < 80f)
                    {
                        if (!held) { sim.Press(InputKey.LeftMouseButton, 900); held = true; }
                        else if (aw.SweetNow) { sim.Release(InputKey.LeftMouseButton); held = false; pushes++; yield return 0.1f; }
                        else if (aw.Charge <= 0.001f && !aw.Holding) held = false;   // (it spilled over, or the hold was lost: again)
                        yield return 0.02f;
                    }
                    sim.ReleaseAll();
                    Record($"  the bout: {pushes} pushes let go in the green over {_world.CurrentTime - t0:F0} s");
                }
                for (int i = 0; i < 20 && aw.Now != ArmWrestle.Phase.None; i++) yield return 0.5f;
                bool wonBout = aw.LastResult.StartsWith("you put");
                float athl1 = Hero.MainHero.HeroDeveloper.GetSkillXp(DefaultSkills.Athletics);
                Check(aw.Bouts == bouts + 1 && Hero.MainHero.Gold == gold + (wonBout ? 20 : -20) && athl1 > athl0,
                      $"the bout ended by itself: {aw.LastResult}; gold {gold} -> {Hero.MainHero.Gold}; Athletics xp {athl0:F0} -> {athl1:F0}");
                yield return 1f;
                me = _world.MainAgent;
                Check(me != null && me.CurrentlyUsedGameObject == null && aw.Now == ArmWrestle.Phase.None, $"up from the table afterwards (the drinker back on his chair: {patron.IsActive() && patron.IsUsingGameObject})");
            }
            SimInput.Uninstall();

            // 5. The insult, and the fist fight with the attack key's blows.
            heard.Clear();
            me = _world.MainAgent;
            if (me == null || !patron.IsActive()) { Fail("the player or the patron is gone before the brawl"); if (venue == "room") Interiors.Interiors.Exit(); CampaignTicker.ForcedHour = -1f; yield break; }
            foreach (float s in StepBeside(patron, table)) yield return s;
            for (int i = 0; i < 20 && hub.Prompt(patron) == null; i++) yield return 0.5f;
            gold = Hero.MainHero.Gold;
            float renown = Clan.PlayerClan.Renown;
            int brawls = TavernBrawl.Brawls, won = TavernBrawl.Won, lost = TavernBrawl.Lost;
            var gear = new MissionEquipment();
            gear.FillFrom(me.Equipment);
            Team team0 = me.Team;
            foreach (float s in TalkChoice(patron, heard, c => took = c, "cwe_brawl_insult")) yield return s;
            for (int i = 0; i < 12 && TavernBrawl.Brawls == brawls; i++) yield return 0.5f;
            FistFights.Fight f = ff.Fights.LastOrDefault(x => !x.Over);
            me = _world.MainAgent;
            bool unarmed = me.Equipment[EquipmentIndex.Weapon0].IsEmpty && me.Equipment[EquipmentIndex.Weapon1].IsEmpty;
            Check(took && f != null && unarmed && me.Team != team0, $"the insult started a fist fight: {TavernBrawl.Brawls - brawls} started, the player unarmed {unarmed}, on the brawl's side {me.Team != team0}");
            if (f != null)
            {
                Record($"  the drinker's side: {string.Join(", ", f.SideB.Select(a => a.Name))}; the player's: {string.Join(", ", f.SideA.Select(a => a.Name))}");
                float theirs0 = f.SideB.Where(a => a.IsActive()).Sum(a => a.Health), mine0 = me.Health;
                var bout = new BoutLog();
                foreach (float s in FightByKeys(f, 75f, bout, breathe: true)) yield return s;
                for (int i = 0; i < 20 && !f.Over; i++) yield return 0.5f;
                yield return 1.5f;
                me = _world.MainAgent;
                float theirs1 = f.SideB.Where(a => a.IsActive()).Sum(a => a.Health);
                Record($"  the fight: {bout.Swings} swings in {bout.Seconds:F0} s; their health {theirs0:F0} -> {theirs1:F0}, the player's {mine0:F0} -> {me?.Health:F0}; blows between the fighters seen {ff.HitsSeen}, health taken off by fist_fights_damage {ff.HealthTaken:F0} (switch {(BattleSettings.FistFightsDamage ? 1 : 0)}); {TavernBrawl.LastOutcome}");
                if (!string.IsNullOrEmpty(f.Report)) Record($"  the AI fighters (fist_fights_ai_fight): {f.Report}");
                Check(theirs1 < theirs0 - 1f, $"the attack key's blows landed (their health {theirs0:F0} -> {theirs1:F0})");
                Check(me != null && me.Health < mine0 - 1f || f.Winner == 1, $"they hit back, or went down first (the player's health {mine0:F0} -> {me?.Health:F0}, winner {f.Winner})");
                bool restored = me != null && Enumerable.Range(0, 4).All(i => (gear[(EquipmentIndex)i].Item?.StringId ?? "") == (me.Equipment[(EquipmentIndex)i].Item?.StringId ?? ""));
                bool paid = f.Winner == 1 ? TavernBrawl.Won == won + 1 && Clan.PlayerClan.Renown >= renown + 0.99f
                          : f.Winner == 2 ? TavernBrawl.Lost == lost + 1 && Hero.MainHero.Gold == gold - Math.Min(50, gold / 10)
                          : Hero.MainHero.Gold == gold;
                Check(f.Over && paid, $"the fight ended by itself: {TavernBrawl.LastOutcome} (winner {f.Winner}; renown {renown:F0} -> {Clan.PlayerClan.Renown:F0}, gold {gold} -> {Hero.MainHero.Gold})");
                Check(restored && me != null && me.Team == team0 && patron.IsActive(), $"afterwards: the player's weapons back {restored}, side back {me != null && me.Team == team0}, the drinker alive {patron.IsActive()}");
            }

            // 6. The barmaid's round and the bard, where the tavern's people stand in the yard.
            me = _world.MainAgent;
            Agent Near(Occupation job) => _world.Agents.Where(a => a.IsActive() && a.IsHuman && (a.Character as CharacterObject)?.Occupation == job && (a.Position - me.Position).Length < 35f)
                .OrderBy(a => (a.Position - me.Position).LengthSquared).FirstOrDefault();
            Agent maid = me != null ? Near(Occupation.TavernWench) : null;
            if (maid != null)
            {
                foreach (float s in StepBeside(maid, Vec2.Invalid)) yield return s;
                heard.Clear();
                gold = Hero.MainHero.Gold;
                int rounds = tx.Rounds;
                morale = MobileParty.MainParty.RecentEventsMorale;
                foreach (float s in TalkChoice(maid, heard, c => took = c, "cwe_tavern_round")) yield return s;
                foreach (string line in heard.Take(2)) Record($"  [barmaid] {line}");
                Check(took && tx.Rounds == rounds + 1 && Hero.MainHero.Gold < gold && MobileParty.MainParty.RecentEventsMorale >= morale + 1.99f,
                      $"a round for the house from the barmaid in the {venue}: gold {gold} -> {Hero.MainHero.Gold}, recent morale {morale:F0} -> {MobileParty.MainParty.RecentEventsMorale:F0}");
            }
            else Record($"  no barmaid within 35 m in the {venue} (the round not tried)");
            me = _world.MainAgent;
            // The bard: a musician the use key can speak to (the ones on the music's points may be ours, offering none without
            // alive_tavern_fixes: runs 20261113_010025 / _010517).
            var musicians = me == null ? new List<Agent>() : _world.Agents.Where(a => a.IsActive() && a.IsHuman && (a.Character as CharacterObject)?.Occupation == Occupation.Musician && (a.Position - me.Position).Length < 35f).ToList();
            Record($"  musicians within 35 m: {musicians.Count} ({musicians.Count(a => People.SettlementPeople.Instance?.Of(a) != null)} of the town's cast, {musicians.Count(a => tl.IsOurMusician(a))} set out by the tavern; {musicians.Count(a => hub.Prompt(a) != null)} offer Talk)");
            Agent bard = musicians.Where(a => hub.Prompt(a) != null).OrderBy(a => (a.Position - me.Position).LengthSquared).FirstOrDefault();
            if (bard != null)
            {
                foreach (float s in StepBeside(bard, Vec2.Invalid)) yield return s;
                heard.Clear();
                int songs = tx.Songs;
                // (The newest deed is the one sung. As 0.1 shipped a Job, Helped, Contest or Crime deed made the line throw; with
                // alive_tavern_fixes it has its verses. A word run before this one that finished a quest gives a Job deed.)
                Companions.Deed latest = Companions.Deeds.All.Where(x => x.When.ElapsedDaysUntilNow <= 14f).LastOrDefault();
                Record($"  the newest deed the bard can sing: {latest?.Kind.ToString() ?? "none"} (alive_tavern_fixes {(BattleSettings.AliveTavernFixes ? 1 : 0)})");
                foreach (float s in TalkChoice(bard, heard, c => took = c, "cwe_bard_sing")) yield return s;
                foreach (string line in heard.Take(1)) Record($"  [bard] {line}");
                Check(took, $"the bard in the {venue} takes \"Sing of my deeds\" ({tx.Songs - songs} sung: {(tx.Songs > songs ? tx.LastSong : "no deed of the player's to sing yet")})");
            }
            else Record($"  no musician within 35 m in the {venue} that offers Talk (the bard not tried)");
            if (venue == "room") foreach (float s in OutByTheDoor()) yield return s;
            CampaignTicker.ForcedHour = -1f;
        }

        private sealed class BoutLog { public int Swings; public float Seconds; }

        /// <summary>A fist fight fought by the player with the attack key's own blows until it ends or the time is up. The stance
        /// is set (the nearest foe still up an arm's length ahead of where the player looks: a test does not turn the camera); every
        /// blow, its landing and the foe's reply are native's. breathe: a player's rhythm, not a swing every 0.9 s for a minute -- after
        /// every third swing he holds off 1.5 s (batch 3, L3 20261127_081859: the one man in reach blocked a blow a second for 60 s and threw none).</summary>
        private IEnumerable<float> FightByKeys(FistFights.Fight f, float maxSeconds, BoutLog log, bool breathe = false)
        {
            SimInput sim = SimInput.Install();
            if (sim == null) { Fail("simulated input not installed"); yield break; }
            sim.Gamepad = false; sim.KeyboardMouse = true;
            InputKey attack = Bound(Combat, 9, false);
            float t0 = _world.CurrentTime;
            while (!f.Over && _world.CurrentTime - t0 < maxSeconds)
            {
                Agent me = _world.MainAgent;
                if (me == null || !me.IsActive()) break;
                List<Agent> foes = f.SideA.Contains(me) ? f.SideB : f.SideA;
                Agent foe = foes.Where(a => a.IsActive() && !f.Out.Contains(a)).OrderBy(a => (a.Position - me.Position).LengthSquared).FirstOrDefault();
                if (foe == null) { yield return 0.2f; continue; }
                Vec2 look = me.LookDirection.AsVec2.LengthSquared > 0.01f ? me.LookDirection.AsVec2.Normalized() : new Vec2(0f, 1f);
                if (breathe)
                {
                    // The brawl: as a player squares up -- within reach on his floor he turns to his man and swings, no step; out of it he is
                    // put 0.9 m before him on his own side (not along his look, which batch 4 (20261127_164407) put across the room's tables
                    // and benches every swing: the townsfolk came no closer than 1.0 m and none of their 8 swings reached him).
                    Vec2 from = me.Position.AsVec2 - foe.Position.AsVec2;
                    float dist = from.Length;
                    Vec2 side = dist > 0.05f ? from * (1f / dist) : look * -1f;
                    if (dist > 1.4f || Math.Abs(foe.Position.z - me.Position.z) > 1f)
                    {
                        Vec2 near = foe.Position.AsVec2 + side * 0.9f;
                        me.TeleportToPosition(new Vec3(near.x, near.y, foe.Position.z + 0.05f));
                        yield return 0.15f;
                    }
                    Vec2 face = foe.Position.AsVec2 - me.Position.AsVec2;
                    if (face.LengthSquared > 0.01f) { face = face.Normalized(); me.LookDirection = new Vec3(face.x, face.y, -0.05f).NormalizedCopy(); }
                }
                else
                {
                    Vec2 stand = foe.Position.AsVec2 - look * 0.9f;
                    if ((stand - me.Position.AsVec2).Length > 0.35f)
                    {
                        me.TeleportToPosition(new Vec3(stand.x, stand.y, foe.Position.z + 0.05f));
                        yield return 0.15f;
                    }
                }
                sim.Press(attack, 10);
                log.Swings++;
                yield return breathe && log.Swings % 3 == 0 ? 2.4f : 0.9f;
            }
            sim.ReleaseAll();
            yield return 0.1f;
            SimInput.Uninstall();
            log.Seconds = _world.CurrentTime - t0;
        }

        /// <summary>"play:things_wrestle": the festival wrestling entered by talk with the shipped wager, every bout of the player's
        /// fought with the attack key, nothing forced. The stage: a tournament at the start town (native's calendar; one is made when
        /// there is none, as things_contest does), 18 h. The ride in until the herald is on the field by himself; down; "I'll try the
        /// wrestling" and "Twenty denars" in a real talk; each bout as it comes (the bracket's other bouts are rolled by the game);
        /// the contest ends by itself. Asserts: entered with the stake taken; bouts fought, blows landed; it ended by itself with its
        /// bracket; the purse and the wager paid on a win, the stake kept on a loss; the player's own weapons back, unhurt below a
        /// quarter of his health.</summary>
        private IEnumerable<float> ThingsWrestle()
        {
            Contests c = Contests.Instance;
            if (c == null || FistFights.Instance == null) { Fail("a system is missing"); yield break; }
            GoHome();
            yield return 4f;
            Agent horse = _world.MainAgent?.MountAgent;
            Settlement town = StartTown();
            if (!town.Town.HasTournament)
            {
                TaleWorlds.CampaignSystem.TournamentGames.TournamentGame game = Campaign.Current.Models.TournamentModel.CreateTournament(town.Town);
                Campaign.Current.TournamentManager.AddTournament(game);
            }
            Record($"  {town.Name} holds a tournament: {town.Town.HasTournament}; wagers {(BattleSettings.AliveContestsBets ? "on" : "off")} as launched");
            CampaignTicker.ForcedHour = 18f;
            Vec2 gate = LivingWorld.MapToScene(town.GatePosition.ToVec2()), centre = LivingWorld.MapToScene(town.Position.ToVec2());
            Vec2 outward = (gate - centre).LengthSquared > 1f ? (gate - centre).Normalized() : new Vec2(1f, 0f);
            _world.MainAgent.TeleportToPosition(Ground(gate + outward * 1400f));
            yield return 4f;
            foreach (float s in Glide(new List<Vec2> { gate + outward * 120f }, Canter, () => c.Herald != null, 200f)) yield return s;
            for (int i = 0; i < 10 && c.Herald == null; i++) yield return 1f;
            Check(c.Herald != null && c.Town == town, $"the herald on the field at {c.Town?.Name}, came by himself as the rider neared");
            if (c.Herald == null) { CampaignTicker.ForcedHour = -1f; yield break; }
            foreach (float s in Glide(new List<Vec2> { c.FieldAt + outward * 8f }, Canter, () => false, 40f)) yield return s;
            foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;
            foreach (float s in StepBeside(c.Herald, Vec2.Invalid)) yield return s;
            var gear = new MissionEquipment();
            gear.FillFrom(_world.MainAgent.Equipment);
            int gold = Hero.MainHero.Gold;
            float odds = BattleSettings.AliveContestsOdds ? c.OddsFor("wrestling") : 2f;
            var heard = new List<string>();
            bool took = false;
            if (BattleSettings.AliveContestsBets) foreach (float s in TalkChoice(c.Herald, heard, x => took = x, "cwe_contest_wrestling_b", "cwe_contest_stake_20")) yield return s;
            else foreach (float s in TalkChoice(c.Herald, heard, x => took = x, "cwe_contest_wrestling")) yield return s;
            foreach (string line in heard.Take(3)) Record($"  [herald] {line}");
            int stake = BattleSettings.AliveContestsBets ? 20 : 0;
            for (int i = 0; i < 10 && c.Running != "wrestling"; i++) yield return 0.5f;
            Check(took && c.Running == "wrestling" && Hero.MainHero.Gold == gold - stake, $"the wrestling began from the talk ({c.Running ?? "nothing running"}; gold {gold} -> {Hero.MainHero.Gold}, odds {odds:F1})");
            if (c.Running != "wrestling") { CampaignTicker.ForcedHour = -1f; yield break; }
            int bouts = 0, swings = 0;
            float t0 = _world.CurrentTime;
            while (c.Running == "wrestling" && _world.CurrentTime - t0 < 480f)
            {
                FistFights.Fight bout = c.Bout;
                if (bout == null || bout.Over) { yield return 0.5f; continue; }
                bouts++;
                var log = new BoutLog();
                foreach (float s in FightByKeys(bout, 95f, log)) yield return s;
                swings += log.Swings;
                Record($"  bout {bouts} (round {c.Round}): {log.Swings} swings in {log.Seconds:F0} s; {c.BracketLog.LastOrDefault()}");
                yield return 1.5f;
            }
            Record($"  the bracket: {string.Join("; ", c.BracketLog)}");
            Check(bouts > 0 && swings > 0, $"the player's bouts fought with the attack key ({bouts} bouts, {swings} swings)");
            Check(c.Running == null && c.BracketLog.Count > 0 && c.LastResult.Length > 0, $"the wrestling ended by itself: {c.LastResult}");
            bool won = c.LastResult.StartsWith("you won");
            int wager = (int)Math.Round(stake * odds);
            Check(won ? Hero.MainHero.Gold >= gold - stake + wager + 80 : Hero.MainHero.Gold == gold - stake,
                  won ? $"won: the purse and the wager at {odds:F1} to one paid (gold {gold} -> {Hero.MainHero.Gold})" : $"lost: the stake is the herald's (gold {gold} -> {Hero.MainHero.Gold})");
            Agent me2 = _world.MainAgent;
            bool restored = me2 != null && Enumerable.Range(0, 4).All(i => (gear[(EquipmentIndex)i].Item?.StringId ?? "") == (me2.Equipment[(EquipmentIndex)i].Item?.StringId ?? ""));
            Check(restored && me2.IsActive() && me2.Health >= me2.HealthLimit * FistFights.OutAt - 0.5f, $"the player's own weapons back {restored}, on his feet with {me2?.Health:F0} health");
            CampaignTicker.ForcedHour = -1f;
            if (horse != null && horse.IsActive()) foreach (float s in Remount(horse)) yield return s;
        }

        /// <summary>The camp menu's option of this id, if its conditions hold now; -1 otherwise.</summary>
        private static int MenuOption(TaleWorlds.CampaignSystem.GameState.MenuContext menu, string id)
        {
            if (menu == null) return -1;
            var gm = Campaign.Current.GameMenuManager;
            int n = gm.GetVirtualMenuOptionAmount(menu);
            for (int k = 0; k < n; k++)
                if (gm.GetVirtualGameMenuOption(menu, k).IdString == id) return gm.GetMenuOptionConditionsHold(menu, k) ? k : -1;
            return -1;
        }

        /// <summary>"play:things_campfire": an evening's camp with the companions, nothing forced. The stage: two companions in the
        /// party (wanderers recruited for the test if need be, as play:banter does), the player out of town with them at 20 h, on
        /// foot. The rest key (T) by SimInput makes camp; the camp menu's "Sit by the fire with your companions" chosen as its click
        /// does; at the fire, "Tell me how you came to be on the road." and then "Good night." in the real talk. Asserts: the camp
        /// from the key; the fire offered with companions near; the talk with them; a story told; good night raises the relation
        /// with the one who spoke; the camp made again after the talk by itself; broken by its own "Break camp".</summary>
        private IEnumerable<float> ThingsCampfire()
        {
            Record($"  campfire {(BattleSettings.Campfire ? 1 : 0)} as launched");
            foreach (float w in WithCompanions(2)) yield return w;
            List<Agent> near = Companions.Campfire.Companions();
            Check(near.Count > 0, $"companions near to sit with: {near.Count}");
            if (near.Count == 0) yield break;
            Hero first = ((CharacterObject)near[0].Character).HeroObject;
            Hero second = near.Count > 1 ? ((CharacterObject)near[1].Character).HeroObject : null;
            float relFirst = first.GetRelationWithPlayer(), relSecond = second?.GetRelationWithPlayer() ?? 0f;
            CampaignTicker.ForcedHour = 20f;
            foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;
            yield return 2f;

            // The rest key makes camp.
            SimInput sim = SimInput.Install();
            if (sim == null) { Fail("simulated input not installed"); CampaignTicker.ForcedHour = -1f; yield break; }
            sim.Gamepad = false; sim.KeyboardMouse = true;
            sim.Press(Pacing.CampRest.RestKey, 2);
            for (int i = 0; i < 24 && Campaign.Current.CurrentMenuContext?.GameMenu?.StringId != Pacing.CampRest.CampMenu; i++) yield return 0.5f;
            sim.ReleaseAll();
            yield return 0.1f;
            SimInput.Uninstall();
            var menu = Campaign.Current.CurrentMenuContext;
            Check(menu?.GameMenu?.StringId == Pacing.CampRest.CampMenu, $"the rest key ({Pacing.CampRest.RestKey}) made camp (menu {menu?.GameMenu?.StringId ?? "none"}; refusal {Pacing.CampRest.LastRefusal ?? "none"})");
            if (menu?.GameMenu?.StringId != Pacing.CampRest.CampMenu) { CampaignTicker.ForcedHour = -1f; yield break; }

            // "Sit by the fire with your companions".
            int fire = MenuOption(menu, "cwe_camp_fire");
            Check(fire >= 0, $"the camp offers \"Sit by the fire with your companions\" ({near.Count} near)");
            if (fire < 0) { int leave = MenuOption(menu, "cwe_camp_leave"); if (leave >= 0) menu.InvokeConsequence(leave); CampaignTicker.ForcedHour = -1f; yield break; }
            menu.InvokeConsequence(fire);
            var cm = Campaign.Current.ConversationManager;
            for (int i = 0; i < 20 && !cm.IsConversationInProgress; i++) yield return 0.5f;
            Check(cm.IsConversationInProgress && Companions.Campfire.Active, $"the fireside talk with {Companions.Campfire.First?.Name}{(Companions.Campfire.Second != null ? " and " + Companions.Campfire.Second.Name : "")} ({cm.ConversationAgents?.Count ?? 0} at the fire)");

            // The talk: a story, then good night.
            bool story = false, night = false;
            var heard = new List<string>();
            for (int step = 0; step < 30 && cm.IsConversationInProgress; step++)
            {
                List<TaleWorlds.CampaignSystem.Conversation.ConversationSentenceOption> options = cm.CurOptions ?? new List<TaleWorlds.CampaignSystem.Conversation.ConversationSentenceOption>();
                if (options.Count == 0) { heard.Add(cm.CurrentSentenceText); cm.ContinueConversation(); yield return 0.8f; continue; }
                int pick = story ? -1 : options.FindIndex(o2 => o2.Text != null && o2.Text.ToString().StartsWith("Tell me how"));
                if (pick >= 0) story = true;
                else
                {
                    pick = options.FindIndex(o2 => o2.Text != null && o2.Text.ToString() == "Good night.");
                    if (pick >= 0) night = true;
                }
                if (pick < 0) pick = options.Count - 1;
                cm.DoOption(pick);
                yield return 0.8f;
            }
            foreach (string line in heard.Where(x => !string.IsNullOrWhiteSpace(x)).Take(4)) Record($"  [fire] {(line.Length > 120 ? line.Substring(0, 120) + "..." : line)}");
            Hero spoke = first;
            Check(story && heard.Count(x => !string.IsNullOrWhiteSpace(x)) >= 2, $"a story asked for and told ({heard.Count} lines heard)");
            Check(night && spoke.GetRelationWithPlayer() > relFirst, $"good night: {spoke.Name}'s regard {relFirst:F0} -> {spoke.GetRelationWithPlayer():F0}{(second != null ? $"; {second.Name}'s {relSecond:F0} -> {second.GetRelationWithPlayer():F0}" : "")}");

            // The camp again, by itself; then broken by its own option.
            for (int i = 0; i < 24 && Campaign.Current.CurrentMenuContext?.GameMenu?.StringId != Pacing.CampRest.CampMenu; i++) yield return 0.5f;
            menu = Campaign.Current.CurrentMenuContext;
            Check(menu?.GameMenu?.StringId == Pacing.CampRest.CampMenu, $"the camp made again after the talk (menu {menu?.GameMenu?.StringId ?? "none"})");
            int breakCamp = MenuOption(menu, "cwe_camp_leave");
            if (breakCamp >= 0) menu.InvokeConsequence(breakCamp);
            for (int i = 0; i < 12 && Campaign.Current.CurrentMenuContext != null; i++) yield return 0.5f;
            Check(Campaign.Current.CurrentMenuContext == null, "the camp broken by its own \"Break camp\"");
            CampaignTicker.ForcedHour = -1f;
        }

        /// <summary>"play:things_house", launched with set:house_servant_at_once=1: a house rented at its door and used, nothing
        /// forced. In the nearest town at peace the player stands before a house that is to let; the door's own prompt offers it
        /// and its sheet is answered "Rent it"; the door then reads "Enter" and is walked through; the servant is there at once
        /// and is spoken to through the use key: how long the rent is paid, then the chest opened; out by the door's "Leave".
        /// Asserts: the prompt, the rent paid and the house the player's, inside it, the servant present on the first visit (the
        /// switch's claim: without it the house stood empty until its location was next filled), her lines and the chest's screen.</summary>
        private IEnumerable<float> ThingsHouse()
        {
            Properties.PropertiesBehavior p = Properties.PropertiesBehavior.Instance;
            InteractionHub hub = InteractionHub.Instance;
            if (p == null || hub == null) { Fail("a system is missing"); yield break; }
            Settlement town = RoutineTownForProperties();
            if (town == null) { Fail("no town at peace"); yield break; }
            Record($"  house_servant_at_once as launched: {(BattleSettings.HouseServantAtOnce ? 1 : 0)}");
            foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;
            CampaignTicker.ForcedHour = 14f;
            foreach (float s in IntoTownForProperties(town)) yield return s;
            string house = null;
            Vec3 doorAt = Vec3.Invalid;
            Vec2 outward = new Vec2(0f, 1f);
            foreach (string id in new[] { "house_1", "house_2", "house_3" })
            {
                var frame = Interiors.Interiors.DoorFrame(town.StringId, id);
                if (!frame.HasValue || p.ForSale(town, id) != id) continue;
                house = id;
                doorAt = frame.Value.Door;
                if (frame.Value.Outward.LengthSquared > 1e-4f) outward = frame.Value.Outward.Normalized();
                break;
            }
            int price = Properties.PropertiesBehavior.Price(town), rent = Properties.PropertiesBehavior.RentPrice(town);
            Check(house != null && p.HouseOf(town) == null, $"{town.Name} has a house to let with a door in the world: {house ?? "none"} (to buy {price}, to rent {rent}; the purse {Hero.MainHero.Gold})");
            if (house == null) { CampaignTicker.ForcedHour = -1f; yield break; }
            if (Hero.MainHero.Gold < rent) { Fail($"the purse ({Hero.MainHero.Gold}) does not cover the rent ({rent})"); CampaignTicker.ForcedHour = -1f; yield break; }

            // Before the door: its prompt, its sheet.
            _world.MainAgent.TeleportToPosition(new Vec3(doorAt.x + outward.x * 1.6f, doorAt.y + outward.y * 1.6f, doorAt.z + 0.2f));
            UsableMissionObject door = null;
            for (int i = 0; i < 60 && (door = DoorUsePoint(doorAt)) == null; i++) yield return 0.5f;
            if (door == null) { Fail($"no use point at {house}'s door"); CampaignTicker.ForcedHour = -1f; yield break; }
            yield return 1f;
            string prompt = hub.Prompt(door);
            Check(prompt != null && prompt.StartsWith("Buy this house"), $"the door's prompt: \"{prompt}\"");
            int gold = Hero.MainHero.Gold;
            bool used = prompt != null && hub.TryInteract(door);
            yield return 1.5f;
            InformationManager.HideInquiry();
            bool rented = used && p.Rent(town, house);   // (what "Rent it" on the door's sheet calls)
            Check(rented && Hero.MainHero.Gold == gold - rent && p.IsRented(town) && p.HouseOf(town) == house,
                  $"rented from the door's sheet: gold {gold} -> {Hero.MainHero.Gold} (rent {rent}), the house the player's {p.HouseOf(town) == house}, paid to day {p.RentPaidUntil(town)}");
            if (!rented) { CampaignTicker.ForcedHour = -1f; yield break; }
            yield return 1f;

            // In by the door.
            prompt = hub.Prompt(door);
            Check(prompt != null && prompt.StartsWith("Enter"), $"the door now reads: \"{prompt}\"");
            hub.TryInteract(door);
            for (int i = 0; i < 120 && !(Interiors.Interiors.IsInside && Interiors.Interiors.Current?.LocationId == house); i++) yield return 0.5f;
            Check(Interiors.Interiors.IsInside && Interiors.Interiors.Current?.LocationId == house, $"inside the house ({Interiors.Interiors.Current?.LocationId ?? "outside"})");
            if (!Interiors.Interiors.IsInside) { CampaignTicker.ForcedHour = -1f; yield break; }

            // The servant, there at once.
            Agent servant = null;
            for (int i = 0; i < 40 && servant == null; i++)
            {
                servant = Properties.Household.Present.Where(x => x.Role == Properties.HouseholdRole.Servant).Select(x => x.Agent).FirstOrDefault(a => a != null && a.IsActive());
                if (servant == null) yield return 0.5f;
            }
            Check(servant != null, $"the servant keeps the house on the first visit ({p.LastSpawn})");
            if (servant != null)
            {
                Agent me = _world.MainAgent;
                me.TeleportToPosition(servant.Position + (me.Position - servant.Position).NormalizedCopy() * 1.5f);
                yield return 1f;
                for (int i = 0; i < 20 && hub.Prompt(servant) == null; i++) yield return 0.5f;
                prompt = hub.Prompt(servant);
                Check(prompt != null, $"she can be spoken to through the use key: \"{prompt}\"");
                var heard = new List<string>();
                bool took = false;
                foreach (float s in TalkChoice(servant, heard, c => took = c, "cwe_servant_rent_q")) yield return s;
                foreach (string line in heard.Take(2)) Record($"  [servant] {line}");
                Check(took, "\"How long is the rent paid?\" was offered and answered");
                heard.Clear();
                foreach (float s in TalkChoice(servant, heard, c => took = c, "cwe_servant_chest")) yield return s;
                for (int i = 0; i < 10 && Game.Current.GameStateManager.ActiveState is MissionState; i++) yield return 0.5f;
                bool chest = !(Game.Current.GameStateManager.ActiveState is MissionState);
                Check(took && chest && Properties.Household.LastOpened == "house chest", $"\"Open my chest.\" opens the chest ({Game.Current.GameStateManager.ActiveState?.GetType().Name}, last opened {Properties.Household.LastOpened})");
                CloseScreensOverWorld();
                yield return 2f;
            }

            // Out by the door.
            Interiors.InteriorInfo inside = Interiors.Interiors.Current;
            UsableMissionObject exit = inside != null && inside.ExitDoor.IsValid ? DoorUsePoint(inside.ExitDoor) : null;
            if (exit != null)
            {
                _world.MainAgent.TeleportToPosition(inside.ExitDoor + new Vec3(0f, 0f, 0.1f));
                yield return 1f;
                prompt = hub.Prompt(exit);
                hub.TryInteract(exit);
                for (int i = 0; i < 40 && Interiors.Interiors.IsInside; i++) yield return 0.5f;
                Check(!Interiors.Interiors.IsInside, $"out by the door's \"{prompt}\"");
            }
            if (Interiors.Interiors.IsInside) { Record("  (no way out by the door found: taken out)"); Interiors.Interiors.Exit(); yield return 3f; }
            CampaignTicker.ForcedHour = -1f;
        }

        /// <summary>"play:things_feast", launched with set:alive_contests_feast=1 set:alive_contests_far_notice=1: a feast day's
        /// contests found, entered with a wager and shot, nothing forced. The stage: today is the feast day of the nearest town
        /// that holds no tournament (a season can't be waited for: the day alone is set), noon. A town of another land is
        /// visited first: its board, read through its prompt, says where contests are held and which way. Then the ride to the
        /// feast town from 1.4 km until the herald is on the field by himself; its own board names the feast's contests; down,
        /// "Put me down for the archery" and "Twenty denars" in a real talk (the wagers as shipped); ten real arrows at the butts,
        /// scored only by their impacts; the contest ends by itself. Asserts: the herald came for the feast with no tournament
        /// there; both boards' lines; the stake taken in the talk; hits scored by impacts; the board; the wager and purse paid on a
        /// win, the stake kept on a loss; the player's weapons back.</summary>
        private IEnumerable<float> ThingsFeast()
        {
            Contests c = Contests.Instance;
            NoticeBoards nb = NoticeBoards.Instance;
            InteractionHub hub = InteractionHub.Instance;
            if (c == null || nb == null || hub == null) { Fail("a system is missing"); yield break; }
            GoHome();
            yield return 4f;
            Agent horse = _world.MainAgent?.MountAgent;
            Vec2 here = _world.MainAgent.Position.AsVec2;
            Settlement town = Settlement.All.Where(s => s.IsTown && s.Town != null && !s.Town.HasTournament && s.Culture != null)
                .OrderBy(s => (LivingWorld.MapToScene(s.Position.ToVec2()) - here).LengthSquared).FirstOrDefault();
            if (town == null) { Fail("no town without a tournament"); yield break; }
            // alive_contests_market (without the feast switch): the stage is the town's market day, the same word otherwise (the valley's Sargot has one a week)
            bool market = BattleSettings.AliveContestsMarket && !BattleSettings.AliveContestsFeast;
            Check((BattleSettings.AliveContestsFeast || market) && BattleSettings.AliveContests, $"contests on feast or market days are on as launched (alive_contests_feast {(BattleSettings.AliveContestsFeast ? 1 : 0)}, alive_contests_market {(BattleSettings.AliveContestsMarket ? 1 : 0)})");
            if (market) Festivals.Festivals.ForcedMarketDays.Add(town.StringId); else Festivals.Festivals.ForcedHolyDays.Add(town.Culture.StringId);   // (the stage: the day of the season, or of the week)
            Action unstage = () => { Festivals.Festivals.ForcedMarketDays.Remove(town.StringId); Festivals.Festivals.ForcedHolyDays.Remove(town.Culture.StringId); };
            CampaignTicker.ForcedHour = 12f;
            string feast = market ? (Festivals.Festivals.IsMarketDay(town) ? Contests.Occasion(town) : null) : Festivals.Festivals.HolyDay(town);
            Record($"  {town.Name} keeps {feast ?? "no feast"} today, and holds no tournament ({!town.Town.HasTournament}); contests held there: {Contests.HeldAt(town)}");
            Check(feast != null && Contests.HeldAt(town), $"on its feast day {town.Name} holds contests without a tournament");

            // 1. A town of another land: its board says where the contests are.
            Settlement other = Settlement.All.Where(s => s.IsTown && s != town && !Contests.HeldAt(s) && s.MapFaction != null && !s.MapFaction.IsAtWarWith(Hero.MainHero.MapFaction) &&
                                                         Settlement.All.Any(x => x.IsTown && Contests.HeldAt(x) && (x.Position.ToVec2() - s.Position.ToVec2()).Length < 400f))
                .OrderBy(s => (s.Position.ToVec2() - town.Position.ToVec2()).LengthSquared).FirstOrDefault();
            if (other != null)
            {
                _world.MainAgent.TeleportToPosition(Ground(LivingWorld.MapToScene(other.GatePosition.ToVec2())));
                for (int i = 0; i < 30 && !(nb.Point != null && nb.Town == other); i++) yield return 1f;
                if (nb.Point != null && nb.Town == other)
                {
                    foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;
                    _world.MainAgent.TeleportToPosition(nb.Point.GameEntity.GlobalPosition + new Vec3(0.8f, 0f, 0.2f));
                    yield return 1f;
                    string prompt = hub.Prompt(nb.Point);
                    int reads = nb.Reads;
                    bool used = prompt != null && hub.TryInteract(nb.Point);
                    yield return 1.5f;
                    InformationManager.HideInquiry();
                    string cried = nb.LastNotices.FirstOrDefault(n => n.StartsWith("Cried on the roads"));
                    Check(used && nb.Reads == reads + 1 && (cried != null || !BattleSettings.AliveContestsFarNotice), $"{other.Name}'s board, read through \"{prompt}\", says where contests are held (alive_contests_far_notice {(BattleSettings.AliveContestsFarNotice ? 1 : 0)}): {cried ?? "nothing (" + string.Join(" | ", nb.LastNotices) + ")"}");
                    if (horse != null && horse.IsActive()) foreach (float s in Remount(horse)) yield return s;
                }
                else Fail($"{other.Name}: no board came by its gate");
            }
            else Record("  no town without contests within 20 km of a town holding them: the far notice not tried");

            // 2. The ride in to the feast town: the herald by himself.
            Vec2 gate = LivingWorld.MapToScene(town.GatePosition.ToVec2()), centre = LivingWorld.MapToScene(town.Position.ToVec2());
            Vec2 outward = (gate - centre).LengthSquared > 1f ? (gate - centre).Normalized() : new Vec2(1f, 0f);
            _world.MainAgent.TeleportToPosition(Ground(gate + outward * 1400f));
            yield return 4f;
            foreach (float s in Glide(new List<Vec2> { gate + outward * 120f }, Canter, () => c.Herald != null, 200f)) yield return s;
            for (int i = 0; i < 10 && c.Herald == null; i++) yield return 1f;
            Check(c.Herald != null && c.Town == town && !town.Town.HasTournament, $"the herald on the field at {c.Town?.Name} for the feast, came by himself as the rider neared (a tournament there: {town.Town.HasTournament})");
            if (c.Herald == null) { unstage(); CampaignTicker.ForcedHour = -1f; yield break; }

            // 3. The town's own board names the feast's contests.
            _world.MainAgent.TeleportToPosition(Ground(gate));
            for (int i = 0; i < 30 && !(nb.Point != null && nb.Town == town); i++) yield return 1f;
            if (nb.Point != null && nb.Town == town)
            {
                foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;
                _world.MainAgent.TeleportToPosition(nb.Point.GameEntity.GlobalPosition + new Vec3(0.8f, 0f, 0.2f));
                yield return 1f;
                bool used = hub.Prompt(nb.Point) != null && hub.TryInteract(nb.Point);
                yield return 1.5f;
                InformationManager.HideInquiry();
                string line = nb.LastNotices.FirstOrDefault(n => n.Contains("with contests"));
                Check(used && line != null, $"{town.Name}'s board names the feast's contests: {line ?? "nothing (" + string.Join(" | ", nb.LastNotices) + ")"}");
            }
            else Fail($"{town.Name}: no board came by its gate");

            // 4. To the herald on foot; the archery and a wager in a talk.
            foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;
            Agent me = _world.MainAgent;
            if (c.Herald == null || !c.Herald.IsActive()) { Fail("the herald left the field"); unstage(); CampaignTicker.ForcedHour = -1f; yield break; }
            me.TeleportToPosition(Ground(c.Herald.Position.AsVec2 + outward * 6f));
            yield return 1f;
            foreach (float s in Glide(new List<Vec2> { c.Herald.Position.AsVec2 + outward * 1.5f }, 2f, () => false, 30f)) yield return s;
            yield return 1f;
            var gear = new MissionEquipment();
            gear.FillFrom(_world.MainAgent.Equipment);
            int gold = Hero.MainHero.Gold;
            float renown = Clan.PlayerClan.Renown, bow0 = Hero.MainHero.HeroDeveloper.GetSkillXp(DefaultSkills.Bow);
            var heard = new List<string>();
            bool took = false;
            foreach (float s in TalkChoice(c.Herald, heard, x => took = x, "cwe_contest_archery_b", "cwe_contest_stake_20")) yield return s;
            foreach (string line in heard.Take(3)) Record($"  [herald] {line}");
            for (int i = 0; i < 10 && c.Running != "archery"; i++) yield return 0.5f;
            Check(took && c.Running == "archery" && Hero.MainHero.Gold == gold - 20, $"the archery started from the talk with twenty denars staked (running {c.Running ?? "nothing"}; gold {gold} -> {Hero.MainHero.Gold})");
            if (c.Running != "archery") { unstage(); CampaignTicker.ForcedHour = -1f; yield break; }
            float odds = BattleSettings.AliveContestsOdds ? c.OddsFor("archery") : 2f;
            yield return 1.5f;

            // 5. Ten arrows at the butts.
            IReadOnlyList<Vec3> butts = c.TargetCentres;
            ItemObject arrows = TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObject<ItemObject>("blunt_arrows") ?? TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObject<ItemObject>("default_arrows");
            if (butts.Count == 0 || arrows == null) Fail($"nothing to shoot at ({butts.Count} butts, arrows {arrows?.StringId})");
            else
            {
                var rnd = new Random(11);
                int hits0 = c.ArcheryHits;
                Vec3 eye0 = (_world.MainAgent ?? me).GetEyeGlobalPosition();
                Record($"  the butts: {c.TargetReport()}; the archer's eye at ({eye0.x:F1}, {eye0.y:F1}, {eye0.z:F1})");
                Record($"  rays from the archer's eye (alive_contests_pot_centre {(BattleSettings.AliveContestsPotCentre ? 1 : 0)}): {c.AimReport(eye0)}");
                for (int shot = 0; shot < 10 && c.Running == "archery"; shot++)
                {
                    me = _world.MainAgent;
                    if (me == null) break;
                    Vec3 butt = butts[shot % butts.Count];
                    Mission.Missile flying = ContestArrow(me, butt, rnd);
                    foreach (float s in FollowArrow(flying, butt, $"arrow {shot + 1} at {(butt.AsVec2 - me.Position.AsVec2).Length:F0} m")) yield return s;
                    yield return 1f;
                }
                Record($"  the butts after: {c.TargetReport()}");
                Record($"  hits {c.ArcheryHits - hits0} ({c.PotsBroken} pots broken), score {c.ArcheryScore}");
                for (int i = 0; i < 130 && c.Running == "archery"; i++) yield return 1f;
                Check(c.ArcheryHits > hits0, $"arrows struck the butts and were scored by their impacts: {c.ArcheryHits - hits0} hits, score {c.ArcheryScore}");
            }
            for (int i = 0; i < 130 && c.Running == "archery"; i++) yield return 1f;
            bool wonIt = c.LastResult.StartsWith("you won");
            float bow1 = Hero.MainHero.HeroDeveloper.GetSkillXp(DefaultSkills.Bow);
            int wager = (int)Math.Round(20 * odds);
            Check(c.Running == null && c.ArcheryBoard.Count > 1 && c.LastResult.Length > 0, $"the contest ended by itself: {string.Join(", ", c.ArcheryBoard.Select(x => $"{x.Name} {x.Score}"))}; {c.LastResult}");
            Check(wonIt ? Hero.MainHero.Gold >= gold - 20 + wager + 100 && Clan.PlayerClan.Renown >= renown + 1.99f && bow1 > bow0 : Hero.MainHero.Gold == gold - 20,
                  wonIt ? $"won: the wager at {odds:F1} to one ({wager}) and the purse paid (gold {gold} -> {Hero.MainHero.Gold}), renown {renown:F0} -> {Clan.PlayerClan.Renown:F0}, Bow xp {bow0:F0} -> {bow1:F0}"
                        : $"lost: the stake is the herald's (gold {gold} -> {Hero.MainHero.Gold})");
            Check(c.PlayerWeaponsRestored(gear), "the player's own weapons back");
            unstage();
            CampaignTicker.ForcedHour = -1f;
            if (horse != null && horse.IsActive()) foreach (float s in Remount(horse)) yield return s;
        }

        /// <summary>One arrow at a contest's target as an archer looses it: the contest bow's own missile speed, held over for the
        /// drop at that range, a hand's breadth of spread; native flight, collision and damage (ShootArrow).</summary>
        private Mission.Missile ContestArrow(Agent me, Vec3 target, Random rnd, float spread = 0.06f)
        {
            ItemObject bow = TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObject<ItemObject>("nordic_shortbow") ?? TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObject<ItemObject>("hunting_bow");
            ItemObject arrows = TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObject<ItemObject>("blunt_arrows");
            float speed = 60f;
            if (bow != null)
            {
                var w = new MissionWeapon(bow, null, null);
                float s = w.GetModifiedMissileSpeedForCurrentUsage();
                if (s > 10f) speed = s;
            }
            Vec3 aim = target + new Vec3((float)(rnd.NextDouble() - 0.5) * 2f * spread, (float)(rnd.NextDouble() - 0.5) * 2f * spread, (float)(rnd.NextDouble() - 0.5) * 2f * spread);
            Vec3 eye = me.GetEyeGlobalPosition();
            float flight = (aim - eye).Length / speed;
            aim.z += 0.5f * 9.81f * flight * flight;
            Vec3 dir = (aim - eye).NormalizedCopy();
            me.LookDirection = dir;
            return ShootArrow(me, ArrowFrom(me, dir), dir, arrows != null ? "blunt_arrows" : "default_arrows", bow?.StringId ?? "hunting_bow");
        }
    }
}
