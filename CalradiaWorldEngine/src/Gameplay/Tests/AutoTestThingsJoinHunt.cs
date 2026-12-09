using System;
using System.Collections.Generic;
using System.Linq;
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
        /// <summary>"play:things_joinhunt" (alive_hunters and ask_hunt as shipped, alive_hunters_stalk on; things_joinhunt_off holds
        /// the stalk off and must fail at the beast): joining a hunt, nothing forced. The stage: a morning on foot in forest outside
        /// any lord's chase, 600 m to 2.5 km from a village. Village hunters must come by themselves (the 90 s rolls; no SpawnHunt);
        /// the player walks up to their leader and asks through the hub's prompt; then keeps behind the leader, away from the game,
        /// while the hunt works. Asserts: a hunt came by itself; the prompt was offered and the hunt joined; the hunt took a beast
        /// by itself; the player's share of meat is in the goods.</summary>
        private IEnumerable<float> ThingsJoinHunt()
        {
            Pin("alive_hunters_stalk", TurnOn("alive_hunters_stalk"));
            WildlifeLogic w = WildlifeLogic.Instance;
            InteractionHub hub = InteractionHub.Instance;
            if (w == null || hub == null) { Fail("a system is missing"); yield break; }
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
            Record($"  the wood at ({wood.Value.x:F0},{wood.Value.y:F0}), {toVillage:F0} m from {village?.Settlement?.Name}");

            // The hunt, by itself.
            int hunts0 = w.HuntsSpawned, kills0 = w.HuntKills, joined0 = w.HuntsJoined, told0 = w.HuntsTold;
            float waited = 0f;
            for (; waited < 600f && w.Hunt == null; waited += 1f) yield return 1f;
            WildlifeLogic.HuntParty h = w.Hunt;
            Check(h != null && w.HuntsSpawned > hunts0, $"hunters came by themselves after {waited / 60f:F1} min: {w.LastHunt}");
            if (h == null) { CampaignTicker.ForcedHour = -1f; yield break; }
            Record($"  game about: {string.Join(", ", w.Groups.GroupBy(x => x.Species).Select(x => $"{x.Count()} {x.Key}"))}");

            // Up to the leader, on foot; the prompt.
            float walked = 0f;
            while (walked < 180f && w.Hunt == h && h.Leader != null && h.Leader.IsActive())
            {
                Agent me = _world.MainAgent;
                Vec2 to = h.Leader.Position.AsVec2 - me.Position.AsVec2;
                if (to.Length < 3f) break;
                Vec2 stand = h.Leader.Position.AsVec2 - to.Normalized() * 2f;
                float t0 = _world.CurrentTime;
                foreach (float s in Glide(new List<Vec2> { stand }, 3f, () => false, 2f)) yield return s;
                walked += Math.Max(0.25f, _world.CurrentTime - t0);
            }
            if (w.Hunt != h || h.Leader == null || !h.Leader.IsActive()) { Fail($"the hunt was gone before the player reached it ({walked:F0} s walking; {w.LastHunt})"); CampaignTicker.ForcedHour = -1f; yield break; }
            Check(w.HuntsTold > told0, $"the player was told of the hunt as it came near ({WildlifeLogic.HuntTellMetres:F0} m): told {w.HuntsTold - told0}");
            foreach (float s in ThingsShots.Take("hunters", h.Leader.Position.AsVec2, Record)) yield return s;
            float reach = (h.Leader.Position - _world.MainAgent.Position).Length;
            string prompt = hub.Prompt(h.Leader);
            bool asked;
            if (BattleSettings.HuntTalk)
            {
                // hunt_talk (audit item 13): the prompt is a talk with the hunter; his answer first, then "I'll ride with you."
                var heard = new List<string>();
                int kills = h.Kills, opened = HuntTalk.Opened;
                asked = prompt != null && prompt.Contains("join");
                if (asked) foreach (float s in RealTalk(h.Leader, o => o.Id == "cwe_hunt_join", heard)) yield return s;
                foreach (string line in heard.Take(3)) Record($"  [hunter] {line}");
                Check(HuntTalk.Opened > opened && heard.Count > 0 && heard[0].Contains("cwe_hunt_join"), $"hunt_talk: the hunter answers in a talk, no popup ({kills} beasts down when asked)");
                if (kills >= 1) Check(HuntTalk.LateShares > 0, "hunt_talk: joined late, the share of the beast down was given");
            }
            else
            {
            asked = prompt != null && prompt.Contains("join") && hub.TryInteract(h.Leader);
            yield return 1.5f;
            InformationManager.HideInquiry();
            }
            Check(asked && h.Joined && w.HuntsJoined > joined0, $"asked through the prompt \"{prompt}\" {reach:F1} m from the leader of {h.Name} after {walked:F0} s walking: joined {h.Joined}");
            if (!h.Joined) { CampaignTicker.ForcedHour = -1f; yield break; }

            // With the hunt: behind its leader, away from the game, until a beast is taken and shared.
            int meat0 = MobileParty.MainParty.ItemRoster.GetItemNumber(DefaultItems.Meat);
            var states = new List<string>();
            WildlifeLogic.HuntState last = h.State;
            float along = 0f;
            while (along < 420f && w.Hunt == h && MobileParty.MainParty.ItemRoster.GetItemNumber(DefaultItems.Meat) == meat0)
            {
                if (h.State != last && states.Count < 12) { states.Add($"{h.State} at {along:F0} s"); last = h.State; }
                Agent me = _world.MainAgent;
                Agent leader = h.Leader;
                if (me == null || leader == null || !leader.IsActive()) break;
                Vec2 lp = leader.Position.AsVec2;
                Vec2 away = h.Target != null && h.Target.IsActive() ? lp - h.Target.Position.AsVec2 : me.Position.AsVec2 - lp;
                away = away.LengthSquared > 1f ? away.Normalized() : new Vec2(1f, 0f);
                Vec2 place = lp + away * 8f;
                if ((me.Position.AsVec2 - place).Length > 6f)
                {
                    float t0 = _world.CurrentTime;
                    foreach (float s in Glide(new List<Vec2> { place }, 3f, () => false, 2f)) yield return s;
                    along += Math.Max(0.25f, _world.CurrentTime - t0);
                }
                else
                {
                    yield return 1f;
                    along += 1f;
                }
            }
            int meat1 = MobileParty.MainParty.ItemRoster.GetItemNumber(DefaultItems.Meat);
            Record($"  with the hunt {along:F0} s: {string.Join(", ", states)}; game picked {h.Drives} times, ran before the shot {h.Flushed}; the hunt {(w.Hunt == h ? h.State.ToString() : "gone")}");
            Check(w.HuntKills > kills0, $"the hunt took a beast by itself with the player along: {w.LastHunt} (beasts {w.HuntKills - kills0})");
            Check(meat1 >= meat0 + 2, $"the player's share: meat {meat0} -> {meat1}");
            CampaignTicker.ForcedHour = -1f;
        }
    }
}
