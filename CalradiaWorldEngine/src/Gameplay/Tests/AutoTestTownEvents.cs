using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:townevents (alive_events on for the run; TownEvents.TestNow holds them at once): a lord of the nearest
        /// town's owning clan dies of old age -- native's HeroKilledEvent makes a funeral at its seat; a wedding is added for
        /// two heroes of the clan. For each, the player stands 12 m off the square: the people gather (the priest, the
        /// couple and a crowd; a grave, kin kneeling and mourners), the player attends and the family's regard rises,
        /// and when the player goes far off everyone is gone unseen.
        /// </summary>
        private IEnumerable<float> TownEventsTest()
        {
            bool eventsWasOn = BattleSettings.AliveEvents;
            BattleSettings.Override("alive_events", "1");
            TownEvents te = TownEvents.Instance;
            Check(te != null && Campaign.Current.GetCampaignBehavior<TownEventsBehavior>() != null, "town events in the world, their behaviour in the campaign");
            if (te == null) yield break;
            TownEvents.TestNow = true;
            for (int i = 0; i < 40 && AliveSpots.Table(_world) == null; i++) yield return 0.5f;
            var table = AliveSpots.Table(_world);
            GoHome();
            yield return 2f;
            Vec2 home = _world.MainAgent.Position.AsVec2;
            string townId = table?.Keys.Where(id => Settlement.Find(id)?.IsTown == true && Settlement.Find(id).OwnerClan?.Leader != null)
                .OrderBy(id => (AliveSpots.Of(id, table[id]).Centre - home).Length).FirstOrDefault();
            if (townId == null) { Fail("no town with an owning clan near home"); yield break; }
            Settlement town = Settlement.Find(townId);
            Clan clan = town.OwnerClan;
            Vec2 centre = AliveSpots.Of(townId, table[townId]).Centre;
            Vec2 off = (home - centre).LengthSquared > 1f ? (home - centre).Normalized() : new Vec2(1f, 0f);
            Record($"  {town.Name}, seat of {clan.Name}");

            // 1. A funeral: native's own death event.
            Hero victim = clan.Heroes.Where(h => h.IsAlive && h != clan.Leader && h != Hero.MainHero && h.Age >= 18 && !h.IsPrisoner).OrderBy(h => h.Name.ToString()).FirstOrDefault();
            Hero heirOf = victim == null ? null : (victim.Children.FirstOrDefault(c => c.IsAlive) ?? victim.Spouse ?? clan.Leader);
            TownEventsBehavior.Pending.Clear();
            if (victim != null)
            {
                KillCharacterAction.ApplyByOldAge(victim, false);
                TownEvent planned = TownEventsBehavior.Pending.FirstOrDefault(x => !x.Wedding && x.A == victim);
                Check(planned != null, $"a funeral planned for {victim.Name} by the death event (seat {planned?.Seat?.Name})");
                if (planned != null && planned.Seat != town) { planned.Seat = town; }   // (held where the player is, for the test)
            }
            else
            {
                Record("  no spare lord in the clan: the funeral added by hand");
                TownEventsBehavior.Add(new TownEvent { Wedding = false, Seat = town, A = clan.Leader, B = null, At = CampaignTime.Now, Text = $"{clan.Leader.Name} is buried at {town.Name}." });
            }
            foreach (float w in One(te, town, centre, off, "funeral", heirOf ?? clan.Leader)) yield return w;

            // 2. A wedding.
            Hero groom = clan.Leader, bride = Hero.AllAliveHeroes.Where(h => h.IsFemale != groom.IsFemale && h.IsLord && h != Hero.MainHero && h.Clan != clan).OrderBy(h => h.Name.ToString()).FirstOrDefault();
            if (bride == null) { Record("  no bride to be found: the wedding skipped"); }
            else
            {
                TownEventsBehavior.Add(new TownEvent { Wedding = true, Seat = town, A = groom, B = bride, At = CampaignTime.Now, Text = $"The wedding of {groom.Name} and {bride.Name} is held at {town.Name}." });
                foreach (float w in One(te, town, centre, off, "wedding", groom)) yield return w;
            }
            TownEvents.TestNow = false;
            BattleSettings.Override("alive_events", eventsWasOn ? "1" : "0");
        }

        private IEnumerable<float> One(TownEvents te, Settlement town, Vec2 centre, Vec2 off, string kind, Hero regardFrom)
        {
            int held0 = te.Held, att0 = te.Attended;
            int rel0 = regardFrom == null ? 0 : Hero.MainHero.GetRelation(regardFrom);
            _world.MainAgent.TeleportToPosition(Ground(centre + off * 12f));
            for (int i = 0; i < 150 && te.State != "held"; i++) yield return 1f;
            Check(te.Held > held0 && te.Kind == kind, $"the {kind} is held ({te.State}, {te.Kind})");
            Check(te.CastThere >= 3, $"the {kind}: {te.CastThere} of {te.CastTotal} people in their places");
            // (The player stands where the scene can see them: within 20 m of its square.)
            _world.MainAgent.TeleportToPosition(Ground(te.Stand.AsVec2 + off * 8f));
            for (int i = 0; i < 25 && te.Attended == att0 && te.State == "held"; i++) yield return 1f;
            Check(te.Attended > att0, $"the player attended the {kind}");
            int rel1 = regardFrom == null ? 0 : Hero.MainHero.GetRelation(regardFrom);
            Check(regardFrom == null || rel1 > rel0, $"the family's regard for the player rose ({rel0} -> {rel1})");
            _world.MainAgent.TeleportToPosition(Ground(centre + off * 450f));
            for (int i = 0; i < 60 && te.State != "none"; i++) yield return 1f;
            Check(te.State == "none", $"the {kind}'s people gone ({te.State})");
        }
    }
}
