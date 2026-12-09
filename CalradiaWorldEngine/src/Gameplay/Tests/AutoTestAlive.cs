using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using SandBox;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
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
        /// play:worklife (ALIVE_WORLD 2.10; alive_work on for the run), the clock forced through WorkCalendar:
        /// a village near home at 09:00 in summer -- its work spots in use, each worker in his point's loop with its hand
        /// item, on the navmesh (the A1 spike's check: one runtime AnimationPoint and its user logged); autumn and winter
        /// change the labour; at dusk the workers walk off and none fades in view; a looted village does not work; at dawn
        /// the flock goes out with its shepherd and at dusk it comes home; in town the smith is at his anvil and carriers
        /// walk; frame time with it all, and memory over three passes.
        /// </summary>
        private IEnumerable<float> WorkLifeTest()
        {
            bool workWasOn = BattleSettings.AliveWork;   // (on by default since 2026-10-19: the run's setting is put back after)
            BattleSettings.Override("alive_work", "1");
            WorkLife wl = WorkLife.Instance;
            Check(wl != null, "work life in the world");
            if (wl == null) yield break;
            for (int i = 0; i < 40 && AliveSpots.Table(_world) == null; i++) yield return 0.5f;
            var table = AliveSpots.Table(_world);
            Check(table != null && table.Count > 0, $"the spot table: {table?.Count} settlements");
            if (table == null) yield break;
            GoHome();
            yield return 2f;
            Vec2 home = _world.MainAgent.Position.AsVec2;
            // The village near home with the most field work.
            var village = table.Where(kv => Settlement.Find(kv.Key)?.IsVillage == true)
                .Select(kv => (Id: kv.Key, Ext: AliveSpots.Of(kv.Key, kv.Value), Field: kv.Value.Count(s => s.Set == s.Name && WorkCalendar.Of(s.Set, out Labour l) && (l == Labour.Digging || l == Labour.Harvest))))
                .Where(x => x.Field >= 4 && (x.Ext.Centre - home).Length < 6000f)
                .OrderBy(x => (x.Ext.Centre - home).Length).FirstOrDefault();
            if (village.Id == null) { Fail("no village with field work within 6 km of home"); yield break; }
            Settlement vs = Settlement.Find(village.Id);
            Vec2 vc = village.Ext.Centre;
            Vec2 toHome = (home - vc).LengthSquared > 1f ? (home - vc).Normalized() : new Vec2(1f, 0f);
            Record($"  {vs.Name} ({village.Id}): {village.Field} field spots, reach {village.Ext.Reach:F0} m, {(vc - home).Length:F0} m from home");
            if (vs.Village.VillageState != Village.VillageStates.Normal) ChangeVillageStateAction.ApplyBySettingToNormal(vs);

            // 1. Summer, 09:00.
            SetClock(CampaignTime.Seasons.Summer, 15, 9f);
            _world.MainAgent.TeleportToPosition(Ground(vc + toHome * 40f));
            int want = 0;
            for (int i = 0; i < 90; i++)
            {
                yield return 1f;
                want = wl.WantedOf(village.Id).Values.Sum();
                if (want > 0 && wl.WorkersOf(village.Id).Count(w => w.Using) >= Math.Max(1, want * 6 / 10)) break;
            }
            var wanted = wl.WantedOf(village.Id);
            var ws = wl.WorkersOf(village.Id).ToList();
            int usingNow = ws.Count(w => w.Using);
            Record($"  summer 09:00 wanted: {string.Join(", ", wanted.Select(kv => $"{kv.Key} {kv.Value}"))}; workers {ws.Count}, at work {usingNow}; points placed {wl.PointsPlaced}, failed {wl.PointsFailed}, steep {wl.PointsSteep}, fallbacks {wl.FallbacksUsed}");
            Check(want > 0 && usingNow >= Math.Max(1, want * 6 / 10), $"summer morning: {usingNow} of {want} spots worked");
            int inLoop = 0;
            for (int i = 0; i < 20; i++)
            {
                ws = wl.WorkersOf(village.Id).ToList();
                usingNow = ws.Count(w => w.Using);
                inLoop = ws.Count(w => w.Using && (w.Fallback || w.Agent.GetCurrentAction(0).GetName() == w.Loop));
                if (inLoop >= Math.Max(1, usingNow * 7 / 10)) break;
                yield return 1f;   // (the point plays its arrive first; the loop follows)
            }
            Check(inLoop >= Math.Max(1, usingNow * 7 / 10), $"in their points' loops: {inLoop} of {usingNow} ({string.Join(", ", ws.Where(w => w.Using).Take(4).Select(w => $"{w.Set}: {w.Agent.GetCurrentAction(0).GetName()}"))})");
            var sample = ws.FirstOrDefault(w => w.Using && !w.Fallback);
            if (sample.Agent != null)
            {
                Agent a = sample.Agent;
                bool wielded = a.GetPrimaryWieldedItemIndex() != EquipmentIndex.None;
                bool prefab = sample.Hand.Length > 0 && a.GetComponent<CampaignAgentComponent>()?.AgentNavigator?.GetPrefabVisibility(a.Monster.MainHandItemBoneIndex, sample.Hand) == true;
                Record($"  spike: {sample.Set} placed at runtime, used by one agent with a navigator -- loop {sample.Loop}, now {a.GetCurrentAction(0).GetName()}, hand {sample.Hand}: wielded {wielded}, prefab on the bone {prefab}");
                Check(sample.Hand.Length == 0 || wielded || prefab, $"the point's hand item in hand ({sample.Hand})");
            }
            // (Walking ones: a point off the navmesh -- a field's edge -- has its worker set on it.)
            var walking = ws.Where(w => !w.Using).ToList();
            int onMesh = walking.Count(w => w.Agent.GetWorldPosition().GetNavMesh() != UIntPtr.Zero);
            Check(onMesh == walking.Count, $"walking on the navmesh: {onMesh} of {walking.Count}");
            WorkLife.Place vp = wl.PlaceOf(village.Id);
            for (int i = 0; i < 30 && (vp?.Children.Count ?? 0) == 0; i++) yield return 1f;
            Check((vp?.Children.Count ?? 0) > 0, $"children at play by day: {vp?.Children.Count}");
            foreach (float w in MeasureFrames(10f)) yield return w;
            Record($"  frame with {wl.WorkersNow} workers ({wl.Working} at work) and {vp?.Children.Count} children near: {_frameStats}");

            // 2. Autumn and winter.
            SetClock(CampaignTime.Seasons.Autumn, 3, 9f);
            yield return 3f;
            var autumn = wl.WantedOf(village.Id);
            SetClock(CampaignTime.Seasons.Winter, 5, 9f);
            yield return 3f;
            var winter = wl.WantedOf(village.Id);
            Record($"  autumn 09:00: {string.Join(", ", autumn.Select(kv => $"{kv.Key} {kv.Value}"))}; winter 09:00: {string.Join(", ", winter.Select(kv => $"{kv.Key} {kv.Value}"))}");
            Check(autumn.ContainsKey(Labour.Digging) && !winter.ContainsKey(Labour.Digging) && !winter.ContainsKey(Labour.Harvest),
                  "the seasons: ploughing in autumn, no ploughing or harvest in winter");

            // 3. Dusk: they walk off; none fades in view.
            SetClock(CampaignTime.Seasons.Summer, 15, 9f);
            for (int i = 0; i < 40 && wl.WorkersOf(village.Id).Count(w => w.Using) < Math.Max(1, want / 2); i++) yield return 1f;
            int faded0 = wl.FadedInView;
            SetClock(CampaignTime.Seasons.Summer, 15, 19.5f);
            yield return 4f;
            int leaving = wl.LeavingOf(village.Id), still = wl.WorkersOf(village.Id).Count();
            Record($"  19:30: {leaving} walking off, {still} still at work; wanted {wl.WantedOf(village.Id).Values.Sum()}");
            Check(wl.WantedOf(village.Id).Where(kv => kv.Key != Labour.Rest).Sum(kv => kv.Value) == 0 && still <= (wl.WantedOf(village.Id).TryGetValue(Labour.Rest, out int r) ? r : 0),
                  "at dusk the fields empty");
            _world.MainAgent.TeleportToPosition(Ground(vc + toHome * (village.Ext.Reach + 300f)));
            for (int i = 0; i < 20 && wl.LeavingOf(village.Id) > 0; i++) yield return 1f;
            Check(wl.FadedInView == faded0 && wl.LeavingOf(village.Id) == 0, $"they walked off and faded unseen ({wl.FadedInView - faded0} in view, {wl.LeavingOf(village.Id)} still walking)");

            // 4. A looted village.
            MobileParty raider = MobileParty.AllBanditParties.FirstOrDefault(p => p.IsActive);
            if (raider != null)
            {
                SetClock(CampaignTime.Seasons.Summer, 15, 9f);
                ChangeVillageStateAction.ApplyBySettingToLooted(vs, raider);
                _world.MainAgent.TeleportToPosition(Ground(vc + toHome * 40f));
                yield return 4f;
                Check(wl.WantedOf(village.Id).Values.Sum() == 0, $"looted ({WorkLife.Idle(vs)}): nobody works ({wl.WantedOf(village.Id).Values.Sum()} spots wanted)");
                ChangeVillageStateAction.ApplyBySettingToNormal(vs);
            }
            else Record("  no bandit party to stand in as the raider: the looted check skipped");

            // 5. The flock: out at dawn, home at dusk.
            // (A fresh start: the village torn down far away first, so the flock of the morning before is gone.)
            _world.MainAgent.TeleportToPosition(Ground(vc + toHome * (village.Ext.Reach + 700f)));
            yield return 6f;
            SetClock(CampaignTime.Seasons.Summer, 15, 6f);
            _world.MainAgent.TeleportToPosition(Ground(vc + toHome * 60f));
            for (int i = 0; i < 20 && wl.PlaceOf(village.Id)?.Herd?.Shepherd == null; i++) yield return 1f;
            WorkLife.Herd herd = wl.PlaceOf(village.Id)?.Herd;
            Check(herd?.Shepherd != null && herd.Flock.Count > 0, $"at dawn a shepherd and his flock ({herd?.Flock.Count} sheep)");
            if (herd?.Shepherd != null)
            {
                float d0 = (herd.Shepherd.Position - herd.Fold).Length, pasture = (herd.Pasture - herd.Fold).Length;
                yield return 20f;
                float d1 = (herd.Shepherd.Position - herd.Fold).Length;
                float sheepOut = herd.Flock.Count > 0 ? herd.Flock.Average(x => (x.Position - herd.Fold).Length) : 0f;
                Check(d0 < 30f && (d1 > d0 + 5f || d1 > pasture - 20f), $"the flock goes out to pasture from the fold: {d0:F0} -> {d1:F0} m (the sheep {sheepOut:F0} m; pasture {pasture:F0} m out)");
                SetClock(CampaignTime.Seasons.Summer, 15, 18f);
                yield return 2f;
                float e0 = (herd.Shepherd.Position - herd.Fold).Length;
                yield return 20f;
                float e1 = herd.Shepherd.IsActive() ? (herd.Shepherd.Position - herd.Fold).Length : 0f;
                Check(herd.Phase == "home" && (e1 < e0 - 5f || e1 < 10f), $"at dusk it comes home: {e0:F0} -> {e1:F0} m from the fold ({herd.Phase})");
            }

            // 6. Town: the smith, the carriers.
            string townId = table.Keys.Where(id => Settlement.Find(id)?.IsTown == true)
                .OrderBy(id => (AliveSpots.Of(id, table[id]).Centre - home).Length).FirstOrDefault();
            Spot smith = townId == null ? null : table[townId].FirstOrDefault(s => s.Set == "sp_blacksmith_with_smithing_machine" && s.Name == s.Set);
            if (smith != null)
            {
                SetClock(CampaignTime.Seasons.Summer, 15, 10f);
                Vec2 back = (home - smith.At.AsVec2).LengthSquared > 1f ? (home - smith.At.AsVec2).Normalized() : new Vec2(1f, 0f);
                _world.MainAgent.TeleportToPosition(Ground(smith.At.AsVec2 + back * 20f));
                bool atAnvil = false;
                for (int i = 0; i < 90 && !atAnvil; i++)
                {
                    yield return 1f;
                    atAnvil = wl.WorkersOf(townId).Any(w => w.Set == smith.Set && w.Using);
                }
                var sw = wl.WorkersOf(townId).FirstOrDefault(w => w.Set == smith.Set);
                Check(atAnvil, $"{Settlement.Find(townId).Name}'s smith at his anvil ({sw.Agent?.GetCurrentAction(0).GetName() ?? "nobody"})");
                for (int i = 0; i < 20 && (wl.PlaceOf(townId)?.Carriers.Count ?? 0) == 0; i++) yield return 1f;
                Check((wl.PlaceOf(townId)?.Carriers.Count ?? 0) > 0, $"carriers in town: {wl.PlaceOf(townId)?.Carriers.Count}");
                Record($"  {Settlement.Find(townId).Name} 10:00: wanted {string.Join(", ", wl.WantedOf(townId).Select(kv => $"{kv.Key} {kv.Value}"))}; at work {wl.WorkersOf(townId).Count(w => w.Using)}");
            }
            else Record("  no smithy spot in the town near home");

            // 7. Memory over three passes (the village shown and torn down).
            SetClock(CampaignTime.Seasons.Summer, 15, 9f);
            var mem = new List<long>();
            var agents = new List<int>();
            var ours = new List<int>();
            for (int pass = 0; pass < 5; pass++)
            {
                _world.MainAgent.TeleportToPosition(Ground(vc + toHome * (village.Ext.Reach + 700f)));
                yield return 10f;
                GC.Collect();
                GC.WaitForPendingFinalizers();
                mem.Add(Process.GetCurrentProcess().PrivateMemorySize64 / 1048576);
                agents.Add(_world.Agents.Count);
                ours.Add(wl.PlaceOf(village.Id) == null ? 0 : 1);
                _world.MainAgent.TeleportToPosition(Ground(vc + toHome * 40f));
                yield return 25f;
            }
            Record($"  private memory away from the village over five passes: {string.Join(" -> ", mem)} MB (the world streams around the spot too); all agents {string.Join(" -> ", agents)}; spawned {wl.Spawned}, faded in view {wl.FadedInView}");
            Check(ours.All(n => n == 0) && mem.Last() - mem[1] < 300, $"away from {vs.Name} it is torn down every pass ({string.Join(" -> ", ours)}; work life's agents elsewhere near: {wl.OwnAgents}); memory +{mem.Last() - mem[1]} MB after the first pass");

            SetClock(null, 0, null);
            BattleSettings.Override("alive_work", workWasOn ? "1" : "0");
            GoHome();
            yield return 5f;
        }

        private static void SetClock(CampaignTime.Seasons? season, int day, float? hour)
        {
            WorkCalendar.TestSeason = season;
            WorkCalendar.TestDayOfSeason = season == null ? (int?)null : day;
            WorkCalendar.TestHour = hour;
        }

        /// <summary>
        /// play:lifeevents (ALIVE_WORLD 9.12, the crier; alive_events on for the run): a war declared on home's realm --
        /// the proclamation queued for its towns; at home's town the crier walks to the preaching spot and reads it in the
        /// preacher's pose with listeners gathered; the player within 40 m hears it (the source logged); he and they walk
        /// off unseen; a peace made after it is read in turn.
        /// </summary>
        private IEnumerable<float> LifeEventsTest()
        {
            BattleSettings.Override("alive_events", "1");
            Crier.TestNow = true;
            Crier cr = Crier.Instance;
            Check(cr != null && Campaign.Current.GetCampaignBehavior<ProclamationsBehavior>() != null, "the crier in the world, proclamations in the campaign");
            if (cr == null) yield break;
            for (int i = 0; i < 40 && AliveSpots.Table(_world) == null; i++) yield return 0.5f;
            var table = AliveSpots.Table(_world);
            GoHome();
            yield return 2f;
            Vec2 home = _world.MainAgent.Position.AsVec2;
            string townId = table?.Keys.Where(id => Settlement.Find(id)?.IsTown == true && Settlement.Find(id).MapFaction is Kingdom)
                .OrderBy(id => (AliveSpots.Of(id, table[id]).Centre - home).Length).FirstOrDefault();
            if (townId == null) { Fail("no town of a realm near home"); yield break; }
            Settlement town = Settlement.Find(townId);
            Kingdom k = (Kingdom)town.MapFaction;
            Kingdom other = Kingdom.All.Where(x => x != k && !x.IsEliminated && !k.IsAtWarWith(x)).OrderBy(x => x.Name.ToString()).FirstOrDefault();
            if (other == null)
            {
                other = Kingdom.All.First(x => x != k && !x.IsEliminated);
                MakePeaceAction.Apply(k, other);
            }
            Spot stand = table[townId].Where(s => s.Set == "sp_notable_preaching_with_listeners" && s.Name == "sp_npc_instructor")
                .OrderBy(s => (s.At.AsVec2 - home).LengthSquared).FirstOrDefault();
            Vec2 near = stand != null ? stand.At.AsVec2 : AliveSpots.Of(townId, table[townId]).Centre;
            Record($"  {town.Name} of {k.Name}; {(stand != null ? "a preaching spot" : "no preaching spot: the centre")}; war with {other.Name}");

            for (int round = 0; round < 2; round++)
            {
                ProclamationsBehavior.Pending.Clear();   // (the world's own news meanwhile would be read first)
                int pend0 = ProclamationsBehavior.Pending.Count, heard0 = cr.HeardCount;
                if (round == 0) DeclareWarAction.ApplyByDefault(k, other);
                else MakePeaceAction.Apply(k, other);
                Proclamation p = ProclamationsBehavior.Pending.LastOrDefault(x => x.Kingdom == k);
                Check(ProclamationsBehavior.Pending.Count > pend0 && p != null && p.Text.Contains(other.Name.ToString()),
                      $"{(round == 0 ? "war" : "peace")}: a proclamation for {k.Name}'s towns -- \"{p?.Text}\"");
                Vec2 off = (home - near).LengthSquared > 1f ? (home - near).Normalized() : new Vec2(1f, 0f);
                _world.MainAgent.TeleportToPosition(Ground(near + off * 12f));
                for (int i = 0; i < 120 && cr.State != "reading"; i++) yield return 1f;
                Agent c = cr.CrierAgent;
                string act = c?.GetCurrentAction(0).GetName() ?? "none";
                Check(cr.State == "reading" && c != null && (c.Position.AsVec2 - cr.Stand.AsVec2).Length < 2.5f && act == "act_preacher",
                      $"the crier at his place reading ({cr.State}, {act}, {(c != null ? (c.Position.AsVec2 - cr.Stand.AsVec2).Length : -1f):F1} m off)");
                // (They walk up once he reads: the second reading of group C 2026-10-19 had none there at its first frame.)
                for (int i = 0; i < 20 && cr.ListenersThere < 1 && cr.State == "reading"; i++) yield return 0.5f;
                Check(cr.ListenersThere >= 1, $"listeners gathered: {cr.ListenersThere}");
                for (int i = 0; i < 30 && cr.HeardCount == heard0; i++) yield return 1f;
                Check(cr.HeardCount > heard0 && cr.LastHeard.Contains(other.Name.ToString()), $"the player heard it from the crier: \"{cr.LastHeard}\"");
                for (int i = 0; i < 30 && cr.State == "reading"; i++) yield return 1f;
                _world.MainAgent.TeleportToPosition(Ground(near + off * 400f));
                for (int i = 0; i < 30 && cr.State != "none"; i++) yield return 1f;
                Check(cr.State == "none" && cr.FadedInView == 0, $"the crier and his listeners gone unseen ({cr.State})");
            }
            Crier.TestNow = false;

            // Executions (shown: the user's decision, ALIVE_WORLD 11.8): a bandit pleaded for and one hanged at the gallows;
            // a captured lord whose captor's sentence is held over to the square (native's execution at the blow); a lord
            // the player sentences (native's consequences: a blood feud with his clan).
            Executions ex = Executions.Instance;
            Check(ex != null && Campaign.Current.GetCampaignBehavior<ExecutionsBehavior>() != null && GameplayHost.Patched.Any(x => x.Contains("ApplyByExecution")),
                  "executions in the world and the campaign, the held-over execution patched");
            bool option = Campaign.Current.GameMenuManager.GetGameMenu("town_keep_dungeon")?.MenuOptions.Any(o => o.IdString == "cwe_public_execution") == true;
            Check(option, "the dungeon's \"Sentence a prisoner to a public execution\"");
            if (ex != null)
            {
                Executions.TestNow = true;
                CharacterObject bandit = TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObject<CharacterObject>("looter");
                town.Party.PrisonRoster.AddToCounts(bandit, 3);
                Vec2 off = (home - near).LengthSquared > 1f ? (home - near).Normalized() : new Vec2(1f, 0f);
                Hero captor = town.OwnerClan?.Leader;
                var used = new HashSet<Hero>();
                Func<Hero> freeLord = () => Hero.AllAliveHeroes.Where(h => h.IsLord && h.Clan != null && h.Clan != Clan.PlayerClan && h.Clan != town.OwnerClan && h.Clan.Leader != h &&
                                                                           !h.IsPrisoner && h.PartyBelongedTo == null && h.CurrentSettlement == null && h.Age >= 18 && !used.Contains(h))
                    .OrderBy(h => h.Name.ToString()).FirstOrDefault();
                for (int round = 0; round < 4; round++)
                {
                    ExecutionsBehavior.Due.Clear();
                    Execution e = null;
                    Hero victim = null;
                    string what = round == 0 ? "a bandit, pleaded for" : round == 1 ? "a bandit" : round == 2 ? "a captured lord, by his captor's sentence" : "a lord, by the player's sentence";
                    if (round < 2) e = ExecutionsBehavior.Schedule(town, bandit, null, captor, "for banditry on the roads (test)", false);
                    else
                    {
                        victim = freeLord();
                        if (victim == null || captor == null || captor == Hero.MainHero) { Record($"  {what}: no free lord or captor -- skipped"); continue; }
                        used.Add(victim);
                        if (round == 2)
                        {
                            TakePrisonerAction.Apply(town.Party, victim);
                            KillCharacterAction.ApplyByExecution(victim, captor, true, true);
                            e = ExecutionsBehavior.Due.LastOrDefault(x => x.Hero == victim);
                            Check(e != null && e.Live && victim.IsAlive, $"{victim.Name}'s execution by {captor.Name} held over to {town.Name}'s square (alive {victim.IsAlive}, due {e?.Due})");
                        }
                        else
                        {
                            TakePrisonerAction.Apply(MobileParty.MainParty.Party, victim);
                            e = ExecutionsBehavior.Sentence(victim, town);
                            Check(e != null && e.Live && e.By == Hero.MainHero, $"the player sentences {victim.Name} to the square of {town.Name}");
                        }
                        if (e == null) continue;
                    }
                    int prisoners0 = town.Party.PrisonRoster.GetTroopCount(bandit), witnessed0 = ex.Witnessed;
                    _world.MainAgent.TeleportToPosition(Ground(near + off * 12f));
                    for (int i = 0; i < 40 && ex.State == "none"; i++) yield return 0.5f;
                    Check(ex.State == "gathering" || ex.State == "procession", $"{what}: the crowd gathers first ({ex.State}, {ex.CrowdSize} coming, front row {ex.FrontRow}{(ex.LordAgent != null ? ", the lord attending" : "")}{(round < 2 ? $", at the gallows {ex.AtGallows}" : "")})");
                    for (int i = 0; i < 150 && ex.State != "reading"; i++) yield return 1f;
                    Agent cond = ex.CondemnedAgent, axe = ex.ExecutionerAgent;
                    string ca = cond?.GetCurrentAction(0).GetName() ?? "none", xa = axe?.GetCurrentAction(0).GetName() ?? "none";
                    Check(ex.State == "reading" && ca.Contains("kneel"), $"{what}: brought out and kneeling ({ex.State}, {ca}); the executioner {xa}; {ex.CrowdThere} watching");
                    Check(ex.CrowdThere >= (round < 2 ? 2 : 4), $"the crowd: {ex.CrowdThere} watching{(round >= 2 ? $", front row {ex.FrontRow}, the lord {(ex.LordAgent != null ? "there" : "absent")}" : "")}");
                    if (round == 0)
                    {
                        string prompt = axe != null ? Interaction.InteractionHub.Instance?.Prompt(axe) : null;
                        Check(ex.PleaOpen && prompt != null && prompt.Contains("Plead"), $"the plea open at the executioner: \"{prompt}\"");
                        if (Hero.MainHero.Gold < 1000) Hero.MainHero.ChangeHeroGold(1000);
                        int gold0 = Hero.MainHero.Gold;
                        bool pled = ex.Plead(true);
                        yield return 2f;
                        Check(pled && e.Pardoned && cond != null && cond.IsActive() && Hero.MainHero.Gold == gold0 - (int)Executions.BloodPrice,
                              $"pleaded with a blood price: spared ({e.Pardoned}, alive {cond?.IsActive()}), gold {gold0} -> {Hero.MainHero.Gold}");
                    }
                    else
                    {
                        if (round >= 2) Check(!ex.PleaOpen, "no plea for a lord (his sentence is his captor's)");
                        bool feud0 = victim?.Clan?.HasBloodFeudWithPlayer == true;
                        for (int i = 0; i < 80 && ex.State != "aftermath"; i++) yield return 0.5f;
                        Check(ex.State == "aftermath" && cond != null && cond.State == AgentState.Killed && ex.CrowdReacting >= 1 && ex.Witnessed > witnessed0,
                              $"{what}: the blow ({axe?.GetCurrentAction(0).GetName()}), the condemned dead ({cond?.State}), {ex.CrowdReacting} reacting, witnessed {ex.Witnessed > witnessed0}");
                        // (At least him: the campaign runs on through the crowd's gathering, and a dungeon's prisoners also escape or are
                        // sold -- group C 2026-10-19: 3 -> 1.)
                        if (round == 1) Check(town.Party.PrisonRoster.GetTroopCount(bandit) <= prisoners0 - 1, $"gone from {town.Name}'s prison ({prisoners0} -> {town.Party.PrisonRoster.GetTroopCount(bandit)})");
                        if (round >= 2) Check(victim.IsDead, $"native's execution ran at the blow: {victim.Name} dead {victim.IsDead}");
                        if (round == 3) Check(!feud0 && victim.Clan.HasBloodFeudWithPlayer, $"native's consequence: a blood feud with {victim.Clan.Name} ({feud0} -> {victim.Clan.HasBloodFeudWithPlayer})");
                        if (round == 2) Check(ProclamationsBehavior.Pending.Any(p => p.Text.Contains(victim.Name.ToString())), "the news of it cried in the realm");
                    }
                    for (int i = 0; i < 60 && ex.State != "leaving"; i++) yield return 0.5f;
                    _world.MainAgent.TeleportToPosition(Ground(near + off * 400f));
                    for (int i = 0; i < 30 && ex.State != "none"; i++) yield return 1f;
                    Check(ex.State == "none", $"the square empty again, unseen ({ex.State})");
                }
                Executions.TestNow = false;
            }
            BattleSettings.Override("alive_events", "0");
            GoHome();
            yield return 3f;
        }
    }
}
