using System.Collections.Generic;
using System.Linq;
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
        /// play:permanence (code review 2026-10): the player's prisoners walk chained behind the column; a party no longer
        /// shown leaves its men in view walking on (none vanish), and they go only once unseen.
        /// </summary>
        private IEnumerable<float> Permanence()
        {
            Party.PartyPresence pp = Party.PartyPresence.Instance;
            if (pp == null || !Party.PartyPresence.Enabled) { Fail("party presence MISSING"); yield break; }
            GoHome();
            yield return 2f;

            // 1. Prisoners in chains behind the player's column.
            CharacterObject looter = CharacterObject.All.FirstOrDefault(c => c.StringId == "looter") ?? Hero.MainHero.Culture.BasicTroop;
            MobileParty.MainParty.MemberRoster.RemoveIf(e => e.Character != CharacterObject.PlayerCharacter && !e.Character.IsHero);
            MobileParty.MainParty.MemberRoster.AddToCounts(Hero.MainHero.Culture.BasicTroop, 10);
            MobileParty.MainParty.PrisonRoster.AddToCounts(looter, 6);
            for (int i = 0; i < 60 && pp.PrisonersShown < 6; i++) yield return 0.5f;
            yield return 3f;
            Check(pp.PrisonersShown >= 6, $"the player's 6 prisoners walk behind the column ({pp.PrisonersShown} shown, {pp.PrisonersSpawned} spawned so far)");
            Check(pp.ChainsShown > 0, $"their chains are drawn ({pp.ChainsShown} links in view)");
            MobileParty.MainParty.PrisonRoster.RemoveIf(e => e.Character == looter);

            // 2. A party shown in view, then gone out of range: its men walk on, and leave only unseen.
            Agent me = _world.MainAgent;
            Vec2 fwd = me.LookDirection.AsVec2.LengthSquared > 0.01f ? me.LookDirection.AsVec2.Normalized() : new Vec2(0f, 1f);
            MobileParty bandits = BringBandits(10);
            if (bandits == null) { Fail("no bandits"); yield break; }
            Vec2 spot = me.Position.AsVec2 + fwd * 60f;
            bandits.Position = new CampaignVec2(LivingWorld.SceneToMap(spot), true);
            bandits.IgnoreByOtherPartiesTill(CampaignTime.DaysFromNow(2f));
            for (int i = 0; i < 60 && pp.ShownOf(bandits) < 3; i++) yield return 0.5f;
            var men = pp.MenOf(bandits).ToList();
            Record($"  {bandits.Name}: {men.Count} men shown 60 m ahead");
            // Walkers only ever come into the world unseen: put them where the camera sees them (as if they had walked
            // into view), then the party is gone far away (out of range): Dismiss.
            Vec3 seen = Vec3.Invalid;
            for (int k = 0; k < 16 && !seen.IsValid; k++)
            {
                float ang = k * MathF.PI / 8f;
                Vec3 p = Ground(me.Position.AsVec2 + new Vec2(MathF.Cos(ang), MathF.Sin(ang)) * 25f);
                if (!pp.Hidden(p)) seen = p;
            }
            if (seen.IsValid)
            {
                int n = 0;
                foreach (Agent a in men) a.TeleportToPosition(Ground(seen.AsVec2 + new Vec2((n++ % 3) * 1.5f, (n / 3) * 1.5f)));
            }
            Record($"  {(seen.IsValid ? "moved into the camera's view" : "no spot in view found")}");
            yield return 1f;
            Check(men.Count(a => a.IsActive() && !pp.Hidden(a.Position)) > 0, $"{men.Count(a => a.IsActive() && !pp.Hidden(a.Position))} of them in view");
            int inView0 = pp.InViewEvents, left0 = pp.LeftUnseen;
            bandits.Position = new CampaignVec2(LivingWorld.SceneToMap(spot + fwd * 2000f), true);
            for (int i = 0; i < 10 && pp.ShownOf(bandits) > 0; i++) yield return 0.5f;
            int stillThere = men.Count(a => a.IsActive());
            Check(men.Count == 0 || (stillThere > 0 && pp.LeavingNow > 0),
                  $"the party gone out of range: {stillThere} of its {men.Count} men still in the world, walking on ({pp.LeavingNow} leaving)");
            // Out of their sight: they go.
            me.TeleportToPosition(Ground(me.Position.AsVec2 - fwd * 600f));
            for (int i = 0; i < 20 && men.Any(a => a.IsActive()); i++) yield return 0.5f;
            Check(men.All(a => !a.IsActive()) && pp.LeftUnseen > left0, $"once unseen they left: {men.Count(a => a.IsActive())} still in the world, {pp.LeftUnseen - left0} left unseen");
            Check(pp.InViewEvents == inView0, $"nobody vanished in view ({pp.InViewEvents - inView0} in-view events)");
            bandits.Ai.SetDoNotMakeNewDecisions(false);
            MobileParty.MainParty.MemberRoster.RemoveIf(e => e.Character != CharacterObject.PlayerCharacter && !e.Character.IsHero);
            yield return 2f;
            Check(WorldRunning(), "world running");
        }
    }
}
