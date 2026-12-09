using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Pacing;
using CalradiaWorldEngine.Gameplay.Wildlife;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// "play:places_load" (HOTFIX_0_1_1 row 23, alive_places_load_fix; launch with set:alive_places_load_fix=1 on the mode line:
        /// the table is read at first use, before any word runs, so a word cannot turn it on): the world's own table of places was
        /// read (0.1 read the wrong file during campaign creation and kept the empty list: no shrine in any new campaign), then the
        /// nearest shrine not yet found is met as a player meets it: ridden to from 300 m out at a canter, found by itself on
        /// riding over, the prayer point used through the hub's prompt, the men's morale up. Nothing is forced (no Discover, no
        /// Pray by the test). Without the fix the first check fails ("0 in the table").
        /// </summary>
        private IEnumerable<float> PlacesLoad()
        {
            Places places = Places.Instance;
            PlacesBehavior pb = PlacesBehavior.Instance;
            InteractionHub hub = InteractionHub.Instance;
            if (places == null || pb == null || hub == null) { Fail("a system is missing"); yield break; }
            Record($"  alive_places_load_fix {BattleSettings.AlivePlacesLoadFix}");
            CampaignTicker.ForcedHour = 10f;
            Vec2 here = _world.MainAgent.Position.AsVec2;
            Agent horse = _world.MainAgent.MountAgent;
            IReadOnlyList<Places.Place> all = Places.All;
            Record($"  places: {all.Count} in the world's table ({string.Join(", ", all.GroupBy(x => x.Class).Select(g => $"{g.Count()} {g.Key}"))})");
            Check(all.Count > 0, $"the world's table of places was read ({all.Count})");
            Places.Place place = all.Where(x => x.Class == "shrine" && !pb.IsFound(x.Id)).OrderBy(x => (x.At - here).LengthSquared).FirstOrDefault();
            if (place == null) { Fail("no shrine in the table that is not yet found"); CampaignTicker.ForcedHour = -1f; yield break; }
            // From 300 m out, on a line that ends at the shrine.
            Vec2 back = here - place.At;
            back = back.LengthSquared > 1f ? back.Normalized() : new Vec2(1f, 0f);
            _world.MainAgent.TeleportToPosition(Ground(place.At + back * 300f));
            yield return 4f;
            Record($"  the {place.Name} ({place.Template}, radius {place.Radius:F0} m), {(place.At - here).Length:F0} m from the start; mounted {_world.MainAgent.HasMount}");
            int found0 = places.Found;
            foreach (float s in Glide(new List<Vec2> { place.At + back * (place.Radius + 3f) }, Canter, () => pb.IsFound(place.Id), 90f)) yield return s;
            for (int i = 0; i < 8 && !pb.IsFound(place.Id); i++) yield return 0.5f;
            Check(pb.IsFound(place.Id) && places.Found > found0, $"found on riding over: \"{places.LastLore}\"");
            if (!pb.IsFound(place.Id)) { CampaignTicker.ForcedHour = -1f; yield break; }
            // Down, and its point through the prompt.
            foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;
            for (int i = 0; i < 10 && (places.Point == null || places.PointPlace != place); i++) yield return 0.5f;
            if (places.Point == null || places.PointPlace != place)
            {
                Fail($"no point to use at the shrine ({places.PointPlace?.Id ?? "none"})");
                foreach (float s in Remount(horse)) yield return s;
                CampaignTicker.ForcedHour = -1f;
                yield break;
            }
            Vec3 at = places.Point.GameEntity.GlobalPosition;
            foreach (float s in Glide(new List<Vec2> { at.AsVec2 + new Vec2(1f, 0f) }, 3f, () => false, 30f)) yield return s;
            yield return 1f;
            float morale0 = MobileParty.MainParty.RecentEventsMorale;
            string prompt = hub.Prompt(places.Point);
            bool used = prompt != null && hub.TryInteract(places.Point);
            for (int i = 0; i < 16 && !(MobileParty.MainParty.RecentEventsMorale > morale0); i++) yield return 0.5f;
            Check(used && MobileParty.MainParty.RecentEventsMorale > morale0, $"a prayer at the shrine through its prompt \"{prompt}\": morale {morale0:F1} -> {MobileParty.MainParty.RecentEventsMorale:F1}");
            foreach (float s in Remount(horse)) yield return s;
            CampaignTicker.ForcedHour = -1f;
        }

        /// <summary>
        /// "play:hunters_range" / "hunters_range_off" (HOTFIX_0_1_1 row 24, alive_hunters_range on / held off): village hunters
        /// come by themselves to a wood (the 90 s rolls; no SpawnHunt), the player on foot keeps near their leader, and the
        /// times the hunt picked game (HuntParty.Drives) are counted over up to five minutes. 0.1 picked game at 300 m and dropped it
        /// beyond 160, so a herd between froze the party at two picks a second (220 drive lines in 4 minutes in the user's
        /// playtest). Fixed: a handful at most. This word cannot make a herd stand 160-300 m off (nothing is forced), so a pass
        /// with few picks is the rule holding; the off arm only shows the freeze when such a herd is about.
        /// </summary>
        private IEnumerable<float> HuntersRange()
        {
            Pin("alive_hunters_range", TurnOn("alive_hunters_range"));   // (hunters_range_off holds it off)
            WildlifeLogic w = WildlifeLogic.Instance;
            if (w == null) { Fail("a system is missing"); yield break; }
            Vec2? wood = FindSpot(_world.MainAgent.Position.AsVec2, 9000f, p =>
            {
                if (WildlifeLogic.TerrainAt(p) != TerrainType.Forest || Reserves.At(p) != null || !FortFar(p, 900f)) return false;
                Reserves.Nearest(Reserves.Villages, p, out float dv);
                return dv > 600f && dv < 2500f;
            });
            if (wood == null) { Fail("no forest outside a chase, 600 m to 2.5 km from a village, within 9 km"); yield break; }
            CampaignTicker.ForcedHour = 9f;
            _world.MainAgent.TeleportToPosition(Ground(wood.Value));
            yield return 2f;
            foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;
            Reserves.Place village = Reserves.Nearest(Reserves.Villages, wood.Value, out float toVillage);
            Record($"  alive_hunters_range {BattleSettings.AliveHuntersRange}; the wood at ({wood.Value.x:F0},{wood.Value.y:F0}), {toVillage:F0} m from {village?.Settlement?.Name}");

            // The hunt, by itself.
            int hunts0 = w.HuntsSpawned;
            float waited = 0f;
            for (; waited < 600f && w.Hunt == null; waited += 1f) yield return 1f;
            WildlifeLogic.HuntParty h = w.Hunt;
            Check(h != null && w.HuntsSpawned > hunts0, $"hunters came by themselves after {waited / 60f:F1} min: {w.LastHunt}");
            if (h == null) { CampaignTicker.ForcedHour = -1f; yield break; }
            Record($"  game about: {string.Join(", ", w.Groups.GroupBy(x => x.Species).Select(x => $"{x.Count()} {x.Key}"))}");

            // Near the leader, a few metres off to one side, until the hunt goes home or five minutes are up.
            var states = new List<string>();
            WildlifeLogic.HuntState last = h.State;
            float along = 0f;
            while (along < 300f && w.Hunt == h && h.Leader != null && h.Leader.IsActive() && h.State != WildlifeLogic.HuntState.Leave)
            {
                if (h.State != last && states.Count < 12) { states.Add($"{h.State} at {along:F0} s"); last = h.State; }
                Agent me = _world.MainAgent;
                Vec2 lp = h.Leader.Position.AsVec2;
                Vec2 to = lp - me.Position.AsVec2;
                if (to.Length > 14f)
                {
                    float t0 = _world.CurrentTime;
                    foreach (float s in Glide(new List<Vec2> { lp - to.Normalized() * 8f }, 3f, () => false, 3f)) yield return s;
                    along += Math.Max(0.25f, _world.CurrentTime - t0);
                }
                else
                {
                    yield return 1f;
                    along += 1f;
                }
            }
            Record($"  with the hunt {along:F0} s: {string.Join(", ", states)}; game picked {h.Drives} times, beasts taken {h.Kills}; the hunt {(w.Hunt == h ? h.State.ToString() : "gone")}");
            Check(h.Drives <= 12, $"the hunt did not freeze on game it kept picking and dropping: picked {h.Drives} times in {along:F0} s (0.1: 220 in 4 minutes)");
            CampaignTicker.ForcedHour = -1f;
        }
    }
}
