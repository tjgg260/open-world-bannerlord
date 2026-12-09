using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Interaction;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:things_innseam (R-88, 11-14; launched with set:alive_tavern_inn_extras=1): a roadside inn's yard as the tavern's features see it,
        /// without the wilderness lane's patrons. The player on foot goes to the nearest inn TavernLife knows; once it is set out:
        /// at its table he is "at a tavern" (PlayerAtTavern), the town is the inn's (TavernTown), and its two tagged chairs are the contest
        /// seats (HasContestSeats); well away from it (inn radius + 60 m, still inside the 140 m set-up distance) he is not at a tavern. A
        /// townsman set out beside the table is no patron until handed in (TavernBrawl.IsPatron false), and a patron after
        /// TavernLife.AdoptInnPatrons (true, and the use key's Talk is offered on him). Nothing is forced: the inn is set out by the game's
        /// own tick, the patron's talk is the use key's prompt.
        /// </summary>
        private IEnumerable<float> ThingsInnSeam()
        {
            TavernLife tl = TavernLife.Instance;
            InteractionHub hub = InteractionHub.Instance;
            if (tl == null || hub == null) { Fail("a system is missing"); yield break; }
            Check(BattleSettings.AliveTavernInnExtras, "alive_tavern_inn_extras is on (the word needs set:alive_tavern_inn_extras=1)");
            foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;
            Agent me = _world.MainAgent;
            var inn = TavernLife.InnSites().OrderBy(i => (i.At - me.Position.AsVec2).LengthSquared).FirstOrDefault();
            Check(inn.Id != null, $"an inn is known ({TavernLife.InnSites().Count})");
            if (inn.Id == null) yield break;
            Record($"  the nearest inn: {inn.Id} (owner {inn.Owner}, {inn.Culture}) at ({inn.At.x:F0},{inn.At.y:F0}), radius {inn.Radius:F0}, {(inn.At - me.Position.AsVec2).Length:F0} m away");
            me.TeleportToPosition(Ground(inn.At + new Vec2(60f, 0f)));
            for (int i = 0; i < 60 && !tl.InnCentre.IsValid; i++) yield return 1f;
            Check(tl.InnCentre.IsValid, $"the inn was set out by the game's own tick ({tl.InnCentre.x:F0},{tl.InnCentre.y:F0})");
            if (!tl.InnCentre.IsValid) yield break;
            Check(tl.InnOpen, "the inn is open to the tavern's features (alive_tavern_inn_extras)");
            Check(tl.InnYardRadius > 0f, $"its yard reaches {tl.InnYardRadius:F0} m + 30");
            Vec3 seat = tl.ContestSeatAt("gambler_player");
            Check(seat.IsValid, "its tagged chair is the contest seat for the player");
            Check(tl.HasContestSeats, "the inn has both contest seats and no game running");
            if (!seat.IsValid) yield break;

            // At the table: at a tavern, the inn's town.
            Vec2 off = (me.Position.AsVec2 - seat.AsVec2).LengthSquared > 0.01f ? (me.Position.AsVec2 - seat.AsVec2).Normalized() : new Vec2(1f, 0f);
            _world.MainAgent.TeleportToPosition(Ground(seat.AsVec2 + off * 2.2f));
            yield return 1.5f;
            Check(TavernLife.PlayerAtTavern, "at the inn's table: the player is at a tavern");
            Check(TavernLife.TavernTown != null, $"the tavern's town is the inn's: {TavernLife.TavernTown?.Name}");

            // A townsman beside the table: no patron until handed in.
            CharacterObject troop = StartTown().Culture.Townsman ?? StartTown().Culture.Villager;
            Agent man = troop != null ? SpawnInFront(troop, _world.MainAgent, 2.0f) : null;
            Check(man != null, "a townsman beside the table");
            if (man != null)
            {
                yield return 1f;
                Check(!TavernBrawl.IsPatron(man), "a passer-by is no patron before he is handed in");
                tl.AdoptInnPatrons(new[] { man });
                yield return 0.5f;
                Check(TavernBrawl.IsPatron(man), "a patron once handed in (AdoptInnPatrons)");
                string prompt = null;
                for (int i = 0; i < 10 && (prompt = hub.Prompt(man)) == null; i++) yield return 0.5f;
                Check(prompt != null && prompt.Contains("Talk"), $"the use key offers Talk on him: \"{prompt}\"");
                try { man.FadeOut(false, true); } catch (System.Exception) { }
            }

            // Well away: not at a tavern.
            float away = tl.InnYardRadius + 60f;
            if (away < 130f)
            {
                _world.MainAgent.TeleportToPosition(Ground(seat.AsVec2 + off * away));
                yield return 1.5f;
                Check(!TavernLife.PlayerAtTavern, $"{away:F0} m from the table: not at a tavern");
            }
            else Record($"  (the inn's yard reaches too far to test a point outside it within the set-up distance: {away:F0} m)");
            Check(WorldRunning(), "world running");
        }
    }
}
