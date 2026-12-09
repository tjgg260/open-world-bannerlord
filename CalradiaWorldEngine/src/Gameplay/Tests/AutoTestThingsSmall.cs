using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Survival;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.ViewModelCollection;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:things_tag (the relay's audit, things_to_do row 1, 11-14): finding work by the "(has a task)" tag. In the start town,
        /// a hero of its cast who offers an open issue (native's own quest state, CampaignUIHelper.GetQuestStateOfHero), the player
        /// set beside him: the tag the interaction prompt shows on him (QuestGiverTag, the same call the prompt makes) reads "(has a
        /// task)"; and a hero with none shows no tag. Nothing is forced: the issues are the campaign's own.
        /// </summary>
        private IEnumerable<float> ThingsTag()
        {
            Settlement town = StartTown();
            for (int i = 0; i < 120 && People.SettlementPeople.Instance?.CastIn != true; i++) yield return 0.5f;
            bool Offers(Hero h)
            {
                try { return CampaignUIHelper.GetQuestStateOfHero(h).Any(s => (s.Item1 & CampaignUIHelper.IssueQuestFlags.AvailableIssue) != 0); }
                catch (Exception) { return false; }
            }
            var heroes = _world.Agents.Where(a => a.IsActive() && a.IsHuman && a.Character is CharacterObject c && c.HeroObject != null && c.HeroObject != Hero.MainHero
                                                  && (a.Position - _world.MainAgent.Position).Length < 300f).ToList();
            Agent giver = heroes.Where(a => Offers(((CharacterObject)a.Character).HeroObject)).OrderBy(a => (a.Position - _world.MainAgent.Position).LengthSquared).FirstOrDefault();
            Agent other = heroes.Where(a => !Offers(((CharacterObject)a.Character).HeroObject)).OrderBy(a => (a.Position - _world.MainAgent.Position).LengthSquared).FirstOrDefault();
            Record($"  {town.Name}: {heroes.Count} heroes in the streets within 300 m, {heroes.Count(a => Offers(((CharacterObject)a.Character).HeroObject))} with an open issue for the player");
            Check(giver != null, $"a hero in {town.Name}'s streets offers work ({giver?.Name})");
            if (giver != null)
            {
                foreach (float s in StepBeside(giver, Vec2.Invalid, 1.8f)) yield return s;
                string tag = QuestGiverTag.For(giver);
                Check(tag != null && tag.Contains("has a task"), $"the prompt's tag on {giver.Name}: \"{tag}\"");
            }
            if (other != null)
            {
                foreach (float s in StepBeside(other, Vec2.Invalid, 1.8f)) yield return s;
                yield return 1.1f;   // (the tag is read once a second per man)
                string none = QuestGiverTag.For(other);
                Check(none == null || !none.Contains("has a task"), $"no task tag on {other.Name}, who has none: \"{none}\"");
            }
            Check(WorldRunning(), "world running");
        }

        /// <summary>
        /// play:things_well (the relay's audit, things_to_do row 24, 11-14): a drink at a town well, on foot, by the use key. The start
        /// town's wells and fountains as Wells knows them from the settlement's own props; the player on foot beside the nearest; the
        /// use key pressed through simulated input (the key the game binds to use, game key 13). Asserts: wells known, the drink taken
        /// (Wells.Drinks + 1), and a second press at once refused (the 45 s cooldown, no second drink).
        /// </summary>
        private IEnumerable<float> ThingsWell()
        {
            Wells wells = Wells.Instance;
            if (wells == null) { Fail("no Wells in the world"); yield break; }
            foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;
            for (int i = 0; i < 30 && !wells.Places(false).Any(); i++) yield return 1f;
            Agent me = _world.MainAgent;
            Vec3 well = wells.Places(false).OrderBy(p => (p - me.Position).LengthSquared).FirstOrDefault();
            Check(wells.Places(false).Any(), $"wells and fountains known near the player: {wells.Places(false).Count()} (troughs {wells.Places(true).Count()})");
            if (!wells.Places(false).Any()) yield break;
            Vec2 off = (me.Position.AsVec2 - well.AsVec2).LengthSquared > 0.01f ? (me.Position.AsVec2 - well.AsVec2).Normalized() : new Vec2(1f, 0f);
            me.TeleportToPosition(Ground(well.AsVec2 + off * 1.6f));
            me.LookDirection = new Vec3(-off.x, -off.y, 0f);
            yield return 2f;   // (Wells looks for the nearest place every 0.4 s)
            InputKey use = HotKeyManager.GetCategory("CombatHotKeyCategory")?.GetGameKey(13)?.KeyboardKey?.InputKey ?? InputKey.F;
            int drinks = Wells.Drinks;
            SimInput sim = SimInput.Install();
            Check(sim != null, "simulated keys installed");
            if (sim == null) yield break;
            sim.Press(use, 2);
            yield return 1f;
            bool drank = Wells.Drinks == drinks + 1;
            sim.Press(use, 2);
            yield return 1f;
            sim.ReleaseAll();
            SimInput.Uninstall();
            Record($"  the well at ({well.x:F0},{well.y:F0}); the player {(me.Position.AsVec2 - well.AsVec2).Length:F1} m off; drinks {drinks} -> {Wells.Drinks}; last: {wells.Last}");
            Check(drank, $"a drink at the well by the use key ({use})");
            Check(Wells.Drinks == drinks + 1, "a second press at once is refused (the cooldown)");
            Check(WorldRunning(), "world running");
        }
    }
}
