using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Ambush;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Looting;
using CalradiaWorldEngine.Gameplay.Pacing;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using AmbushLogic = CalradiaWorldEngine.Gameplay.Ambush.Ambushes;   // (AutoTestPlay.Ambushes() hides the class in an expression; an alias works inside interpolated strings too)

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>"play:things_ambush" (ambushes and physical_loot as shipped; battle_rout_ends_encounter and ambush_lure_ahead on;
        /// things_ambush_off holds the first off, things_ambush_lureoff the second): a road ambush met on a ride, nothing forced (no Lure, no BringBandits, no blows by
        /// the test). The stage: 25 men behind the player, a morning, the road 2.4 km short of the road site that has a bandit band
        /// nearest it by itself (the lure's rule wants one within 400 m). The ride: along the real road at a canter, through the
        /// site. The band must come to lie in wait by itself and spring, or be spotted
        /// and break cover; the fight is in place and the player's men win it unaided (the player is kept alive and takes no
        /// part). Then the menus as a player would take them, every option written down ("Try to get away" and surrender are never
        /// taken); a body searched with the use key; 400 m on, the rest brought in. Asserts: a band was near a site; it lay in wait
        /// and the ambush came; fought in place and won; the won fight leaves the player free; the field's goods and purses reach
        /// the party.</summary>
        /// <summary>How far along the road short of the site the ride starts: beyond ambush_lure_ahead's reach (2.2 km).</summary>
        // (the ride's length is worked out per band: rideIn in ThingsAmbush)

        private IEnumerable<float> ThingsAmbush()
        {
            Pin("battle_rout_ends_encounter", TurnOn("battle_rout_ends_encounter"));   // (things_ambush_off holds it off: 0.1's end of a won fight)
            Pin("ambush_lure_ahead", TurnOn("ambush_lure_ahead"));   // (and this: 0.1's lure at 900 m)
            Ambushes amb = _world.GetMissionBehavior<Ambushes>();
            LootField field = _world.GetMissionBehavior<LootField>();
            OpenWorldBattles battles = _world.GetMissionBehavior<OpenWorldBattles>();
            if (amb == null || field == null || battles == null) { Fail("a system is missing"); yield break; }
            for (int i = 0; i < 10 && !AmbushSites.Ready; i++) yield return 1f;
            Check(AmbushSites.Ready && AmbushSites.All.Count > 0, $"ambush sites: {AmbushSites.Report}");
            if (AmbushSites.All.Count == 0) yield break;

            // Where a band is near a site by itself. At the campaign's first hour none may be yet (run 20261113_040756 on cwe_naval_hyw:
            // 0 of 10 sites): the bandits' patrols are sent to their hideout's road sites hour by hour (AmbushPatches), so the player
            // camps, as he might, up to two days, looking every six hours. Time passing is the stage; no band is moved.
            IFaction mine = MobileParty.MainParty.MapFaction;
            var rows = new List<(AmbushSite Site, MobileParty Band, float Dist)>();
            int within = 0, bandCount = 0;
            double waitedFrom = CampaignTime.Now.ToDays;
            for (int look = 0; look <= 8; look++)
            {
                List<MobileParty> bands = MobileParty.All.Where(p => p.IsActive && p.IsBandit && !p.IsBanditBossParty && !p.IsCurrentlyUsedByAQuest && !p.Ai.DoNotMakeNewDecisions &&
                    !p.Ai.DoNotAttackMainPartyUntil.IsFuture && p.MapEvent == null && p.CurrentSettlement == null && !p.IsCurrentlyAtSea && p.MemberRoster.TotalHealthyCount >= 4 &&
                    p.MapFaction != null && p.MapFaction.IsAtWarWith(mine) && p.Army == null).ToList();
                bandCount = bands.Count;
                rows.Clear();
                foreach (AmbushSite s in AmbushSites.All)
                {
                    MobileParty near = bands.OrderBy(p => (LivingWorld.MapToScene(p.Position.ToVec2()) - s.At).LengthSquared).FirstOrDefault();
                    rows.Add((s, near, near == null ? float.MaxValue : (LivingWorld.MapToScene(near.Position.ToVec2()) - s.At).Length));
                }
                rows = rows.OrderBy(r => r.Dist).ToList();
                within = rows.Count(r => r.Dist < 400f);
                if (within > 0 || look == 8) break;
                foreach (float w in RestUntil(CampaignTime.Now.ToDays + 0.25, 60f)) yield return w;
            }
            Record($"  {AmbushSites.All.Count} road sites, {bandCount} bands that could lie in wait (after {(CampaignTime.Now.ToDays - waitedFrom) * 24:F0} hours in camp); the nearest band to a site: {string.Join(", ", rows.Take(6).Select(r => $"site {r.Site.Id} {r.Dist:F0} m ({r.Band?.Name}, {r.Band?.MemberRoster.TotalHealthyCount})"))}");
            Check(within > 0, $"a band is within 400 m of a road site by itself ({within} of {rows.Count} sites)");
            if (within == 0) yield break;
            // The band must be able to make cover at the clock's pace before a rider at a canter comes (Ambushes.BandPaceOf; O4 run 20261116_035035: 0.8 m/s, not the
            // 1.6 the lure reckoned with, so it was in cover 21 s before the rider passed instead of 25 s ahead of him): the ride starts as far out as that takes, within the lure's reach.
            var pickRow = rows.FirstOrDefault(r => r.Band != null && r.Dist < 400f && AmbushLogic.RiderPace * (r.Dist / AmbushLogic.BandPaceOf(r.Band) + AmbushLogic.CoverSeconds + 40f) <= 3300f);
            Check(pickRow.Site != null, pickRow.Site != null ? $"a band near a site can make cover at the clock's pace before a rider comes ({pickRow.Band.Name}, {pickRow.Dist:F0} m, {AmbushLogic.BandPaceOf(pickRow.Band):F2} m/s)"
                                                             : "a band near a site can make cover at the clock's pace before a rider comes (none within 400 m needs under 3.3 km of ride)");
            if (pickRow.Site == null) yield break;
            AmbushSite site = pickRow.Site;
            MobileParty band = pickRow.Band;
            float rideIn = Math.Min(3300f, Math.Max(1200f, AmbushLogic.RiderPace * (pickRow.Dist / AmbushLogic.BandPaceOf(band) + AmbushLogic.CoverSeconds + 40f)));

            // The stage: men, the hour, the road a kilometre short of the site.
            MobileParty.MainParty.MemberRoster.RemoveIf(e => e.Character != CharacterObject.PlayerCharacter && !e.Character.IsHero);
            FillParty(MobileParty.MainParty, 25, 0.2f);
            CampaignTicker.ForcedHour = 10f;
            var line = new List<Vec2>();
            RoadLines roads = Happenings.Instance?.Roads;
            if (roads != null && roads.Nearest(site.At, 80f, out int road, out float along, out _))
            {
                roads.PointAt(road, along, out Vec2 heading);
                int fwd = Vec2.DotProduct(heading, site.Along) >= 0f ? 1 : -1;
                for (float m = rideIn; m >= 50f; m -= 50f)
                {
                    roads.Walk(road, along, -fwd, m, out int r2, out float a2, out _);
                    line.Add(roads.PointAt(r2, a2, out _));
                }
                line.Add(site.At);
                for (float m = 50f; m <= 250f; m += 50f)
                {
                    roads.Walk(road, along, fwd, m, out int r3, out float a3, out _);
                    line.Add(roads.PointAt(r3, a3, out _));
                }
            }
            bool onRoad = line.Count > 6 && (line[0] - site.At).Length > 500f;
            if (!onRoad)
            {
                line.Clear();
                for (float m = -rideIn; m <= 250f; m += 50f) line.Add(site.At + site.Along * m);
            }
            Agent me = _world.MainAgent;
            me.SetMortalityState(Agent.MortalityState.Immortal);
            me.TeleportToPosition(Ground(line[0]));
            yield return 6f;
            Record($"  site {site.Id} ({site.Why}); {band.Name}, {band.MemberRoster.TotalHealthyCount} men, {pickRow.Dist:F0} m from it; the ride starts {(line[0] - site.At).Length:F0} m off {(onRoad ? "along the road" : "(no road line: straight at it)")}, mounted {me.HasMount}");

            // The ride in.
            int lures0 = amb.Lures, sprung0 = amb.BanditAmbushes, spotted0 = amb.SpottedBandits;
            float lureAt = -1f, coverAt = -1f;
            int hiddenMost = 0;
            Func<bool> met = () =>
            {
                Agent a = _world.MainAgent;
                if (a == null) return true;
                float d = (a.Position.AsVec2 - site.At).Length;
                if (lureAt < 0f && amb.Lures > lures0) lureAt = d;
                Ambushes.Lurk l = amb.Lurking;
                if (l != null)
                {
                    if (coverAt < 0f && l.Arrived) coverAt = d;
                    hiddenMost = Math.Max(hiddenMost, l.Hidden.Count);
                }
                return amb.BanditAmbushes > sprung0 || OpenWorldCampaignContext.InPlayerFight;
            };
            foreach (float s in Glide(line, Canter, met, 600f)) yield return s;   // (up to 3.3 km in, 250 m past: 450 s at a canter)
            for (int i = 0; i < 40 && !met(); i++) yield return 0.5f;
            Ambushes.Lurk left = amb.Lurking;
            Check(amb.Lures > lures0, $"a band came to lie in wait by itself, the player {lureAt:F0} m from the site ({(left != null ? $"{left.Party.Name}, in cover {left.Arrived}" : amb.LastSpring)})");
            Check(amb.BanditAmbushes > sprung0, $"the ambush came: {amb.LastSpring} (in cover when the player was {coverAt:F0} m off; {hiddenMost} men hidden at most; " +
                  $"{(amb.SpottedBandits > spotted0 ? "spotted first" : "not spotted")}; party disorganized {MobileParty.MainParty.IsDisorganized})");
            if (amb.BanditAmbushes == sprung0)
            {
                Record($"  no ambush: the player ended {(_world.MainAgent.Position.AsVec2 - site.At).Length:F0} m from the site; the band is {(LivingWorld.MapToScene(band.Position.ToVec2()) - site.At).Length:F0} m from it, {band.MemberRoster.TotalHealthyCount} men, in a fight {band.MapEvent != null}");
                me.SetMortalityState(Agent.MortalityState.Mortal);
                CampaignTicker.ForcedHour = -1f;
                yield break;
            }

            // The fight, in place, unaided.
            foreach (float s in ThingsShots.Take("ambush", site.Off(15f), Record)) yield return s;
            for (int i = 0; i < 20 && !OpenWorldCampaignContext.InPlayerFight; i++) yield return 0.5f;
            Check(OpenWorldCampaignContext.InPlayerFight, "the ambush is fought in place");
            int gold0 = Hero.MainHero.Gold;
            int goods0 = MobileParty.MainParty.ItemRoster.Where(e => e.EquipmentElement.Item != null && !e.EquipmentElement.Item.IsFood).Sum(e => e.Amount);
            int laid0 = field.ItemsLaidNonFood, extra0 = field.ExtraItems, paid0 = field.PurseGoldPaid, fields0 = field.FieldsLaid, own0 = field.OwnKitLaid;
            int men0 = MobileParty.MainParty.MemberRoster.TotalHealthyCount;
            DateTime wall = DateTime.Now.AddSeconds(300);
            while (DateTime.Now < wall && OpenWorldCampaignContext.InPlayerFight) yield return 1f;
            string outcome = battles.LastOutcome ?? "";
            Check(!OpenWorldCampaignContext.InPlayerFight && outcome.StartsWith("victory"), $"the player's men win it by themselves in {300 - (wall - DateTime.Now).TotalSeconds:F0} s: {outcome}");

            // The menus, as a player takes them.
            var seen = new List<string>();
            string stuck = null;
            foreach (float s in DriveAftermath(seen, x => stuck = x)) yield return s;
            foreach (string s in seen) Record("  " + s);
            bool free = PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null && !OpenWorldCampaignContext.InPlayerFight;
            Check(free && stuck == null, stuck == null
                ? $"the won fight leaves the player free: no menu, no encounter; {OpenWorldBattles.LastFightFled} of theirs ran from it; {band.Name} {(band.IsActive ? $"{band.MemberRoster.TotalHealthyCount} left, running" : "destroyed")}; men {men0} -> {MobileParty.MainParty.MemberRoster.TotalHealthyCount}"
                : $"the won fight leaves the player in a menu with no plain way on ({OpenWorldBattles.LastFightFled} of theirs ran from it): {stuck}");
            if (!free)
            {
                me = _world.MainAgent;
                me?.SetMortalityState(Agent.MortalityState.Mortal);
                CampaignTicker.ForcedHour = -1f;
                yield break;
            }

            // The field.
            for (int i = 0; i < 10 && !field.FieldOpen; i++) yield return 1f;
            Record($"  the field: {field.Bodies.Count} bodies, {field.ItemsLaidNonFood - laid0} non-food items laid, {field.PurseGoldLaid} denars in purses, {field.LooseHorses.Count()} loose horses");
            Check(field.FieldOpen && field.FieldsLaid > fields0, "the loot is laid on the field");
            if (field.FieldOpen)
            {
                me = _world.MainAgent;
                foreach (float s in MountTrace.Dismount(me, Record)) yield return s;
                me = _world.MainAgent;
                LootField.Body body = field.Bodies.Where(b => !b.Own).OrderBy(b => (b.At - me.Position).LengthSquared).FirstOrDefault();
                if (body != null)
                {
                    foreach (float s in Glide(new List<Vec2> { body.At.AsVec2 + new Vec2(1f, 0f) }, 4f, () => false, 60f)) yield return s;
                    yield return 1.5f;
                    int searched0 = field.BodiesSearched;
                    SimInput sim = SimInput.Install();
                    sim.Gamepad = false;
                    sim.KeyboardMouse = true;
                    sim.Press(Bound(Combat, 13, false), 2);
                    for (int i = 0; i < 8 && field.BodiesSearched == searched0; i++) yield return 0.5f;
                    Check(field.BodiesSearched > searched0, $"a body searched with the use key ({Game.Current.GameStateManager.ActiveState?.GetType().Name}; {(me.Position - body.At).Length:F1} m from it)");
                    if (Game.Current.GameStateManager.ActiveState is InventoryState) global::Helpers.InventoryScreenHelper.CloseScreen(false);
                    yield return 2f;
                }
                // Leaving: the men bring in the rest.
                me = _world.MainAgent;
                Vec2 off = me.Position.AsVec2 - site.Along * (LootField.LeaveMetres + 60f);
                foreach (float s in Glide(new List<Vec2> { off }, 12f, () => !field.FieldOpen, 60f)) yield return s;
                for (int i = 0; i < 15 && field.FieldOpen; i++) yield return 1f;
                int goods1 = MobileParty.MainParty.ItemRoster.Where(e => e.EquipmentElement.Item != null && !e.EquipmentElement.Item.IsFood).Sum(e => e.Amount);
                int expected = field.ItemsLaidNonFood - laid0 + field.ExtraItems - extra0 + field.OwnKitLaid - own0;   // (the player's own fallen's kit too)
                Check(!field.FieldOpen && goods1 - goods0 == expected && (expected > 0 || Hero.MainHero.Gold > gold0),
                      $"on leaving, the rest is brought in: goods {goods0} -> {goods1} (expected +{expected}), gold {gold0} -> {Hero.MainHero.Gold} (purses paid {field.PurseGoldPaid - paid0})");
            }
            _world.MainAgent?.SetMortalityState(Agent.MortalityState.Mortal);
            CampaignTicker.ForcedHour = -1f;
        }

        /// <summary>The after-battle screens and menus as a player takes them, every menu's options written down first: a
        /// "continue", then taking prisoners, then a plain "leave". Never "Try to get away" (leave_soldiers_behind), surrender,
        /// or another attack: a menu that offers nothing else is reported through <paramref name="stuck"/> and left standing.</summary>
        private IEnumerable<float> DriveAftermath(List<string> seen, Action<string> stuck)
        {
            for (int i = 0; i < 16; i++)
            {
                if (PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null && WorldRunning()) yield break;
                GameState top = Game.Current.GameStateManager.ActiveState;
                if (top is InventoryState) { seen.Add("loot screen: done"); global::Helpers.InventoryScreenHelper.CloseScreen(false); yield return 2f; continue; }
                if (top is PartyState) { seen.Add("prisoner screen: done"); global::Helpers.PartyScreenHelper.CloseScreen(false, false); yield return 2f; continue; }
                if (Campaign.Current.ConversationManager.IsConversationInProgress) { seen.Add("conversation"); foreach (float w in DriveConversation("aftermath")) yield return w; continue; }
                MenuContext menu = Campaign.Current.CurrentMenuContext;
                if (menu == null) { yield return 1f; continue; }
                int n = Campaign.Current.GameMenuManager.GetVirtualMenuOptionAmount(menu);
                var ids = new List<string>();
                var texts = new List<string>();
                var holds = new List<bool>();
                for (int k = 0; k < n; k++)
                {
                    ids.Add(Campaign.Current.GameMenuManager.GetVirtualGameMenuOption(menu, k).IdString ?? "");
                    texts.Add(Campaign.Current.GameMenuManager.GetVirtualMenuOptionText(menu, k)?.ToString() ?? "");
                    holds.Add(Campaign.Current.GameMenuManager.GetMenuOptionConditionsHold(menu, k));
                }
                string list = string.Join(" | ", Enumerable.Range(0, n).Select(k => $"{ids[k]}{(holds[k] ? "" : " (off)")}: {texts[k]}"));
                seen.Add($"menu {menu.GameMenu.StringId} (encounter {(PlayerEncounter.Current != null ? PlayerEncounter.Current.EncounterState.ToString() : "none")}): {list}");
                int pick = -1, rank = 9;
                for (int k = 0; k < n; k++)
                {
                    if (!holds[k]) continue;
                    string id = ids[k];
                    if (id.Contains("soldiers_behind") || id.Contains("surrender") || id.Contains("attack")) continue;
                    int r = id.Contains("continue") ? 0 : id.Contains("capture") ? 1 : id == "leave" || id.EndsWith("_leave") ? 2 : 9;
                    if (r < rank) { rank = r; pick = k; }
                }
                if (pick < 0)
                {
                    // (The native update may not have run yet: twice more before calling it stuck.)
                    if (i < 3) { yield return 1.5f; continue; }
                    stuck(list);
                    yield break;
                }
                seen.Add($"  -> {ids[pick]}");
                menu.InvokeConsequence(pick);
                yield return 2f;
            }
        }
    }
}
