using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Ambush;
using CalradiaWorldEngine.Gameplay.Context;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:ambushes (R6c road ambushes and the wishlist ambush system; battle_settings ambushes on for the run). Not
        /// play:ambush, which is the scouts caught by bandits (Party/Scouts).
        /// <list type="number">
        /// <item>sites: built from the road graph and the terrain, bandit patrols pointed at them (the AiHourlyTick
        /// postfix), the detection model's light, posture and line-of-sight factors;</item>
        /// <item>bandits lie in wait at the site nearest the player (parked, AI held), crouched in cover; the player walks
        /// up the road; the ambush springs (or is spotted first), the fight is in place, the surprise shock lands on the
        /// player's men near the contact; the watchdog releases a waiting party;</item>
        /// <item>the player's ambush: the column takes cover facing the road (crouched, a concealment grade), bandits
        /// walk the road into the kill zone, the ambush springs, the target is disorganized and shocked, the fight is in
        /// place.</item>
        /// </list>
        /// </summary>
        private IEnumerable<float> Ambushes()
        {
            Pin("ambushes", TurnOn("ambushes"));   // (ambushes_off holds it off)
            Ambushes amb = _world.GetMissionBehavior<Ambushes>();
            Check(amb != null, "the ambush behaviour is in the world");
            Check(GameplayHost.Patched.Any(p => p.Contains("AiLandBanditPatrollingBehavior")), "bandit patrol postfix applied");
            if (amb == null) yield break;
            for (int i = 0; i < 10 && !AmbushSites.Ready; i++) yield return 1f;
            Check(AmbushSites.Ready && AmbushSites.All.Count > 0, $"ambush sites: {AmbushSites.Report}");
            foreach (AmbushSite s in AmbushSites.All.OrderByDescending(s => s.Score).Take(5)) Record($"  site {s.Id} at ({s.At.x:F0},{s.At.y:F0}): {s.Why}, score {s.Score:F1}");
            if (AmbushSites.All.Count == 0) yield break;

            // Patrols: roaming bandits patrol a site of their hideout.
            var roaming = MobileParty.All.Where(p => p.IsActive && p.IsBandit && !p.IsBanditBossParty && p.CurrentSettlement == null).ToList();
            int pointed = roaming.Count(p => AmbushPatches.SiteFor(p) != null);
            Check(pointed > 0, $"{pointed} of {roaming.Count} roaming bandit parties patrol a road site of their hideout (postfix scored {AmbushPatches.Scored} times so far)");

            // The detection model.
            float day = Detection.Chance(80f, 1f, true, false, false, 10, 0f, true), night = Detection.Chance(80f, 0.15f, true, false, false, 10, 0f, true);
            float crouch = Detection.Chance(80f, 1f, true, true, false, 10, 0f, true), hidden = Detection.Chance(80f, 1f, false, false, false, 10, 0f, true);
            Check(day > night && day > crouch && day > hidden && night < 0.05f,
                  $"spotting at 80 m: standing by day {day:F3}/s, at night {night:F3}, crouched {crouch:F3}, behind cover {hidden:F3}; light now {Detection.Light():F2}");

            // ------------------------------------------------------------ bandits ambush the player
            Agent me = _world.MainAgent;
            Vec2 home = me.Position.AsVec2;
            AmbushSite site = AmbushSites.All.OrderBy(s => (s.At - home).LengthSquared).First();
            Record($"  site {site.Id}, {(site.At - home).Length:F0} m from the start: {site.Why}");
            MobileParty.MainParty.MemberRoster.RemoveIf(e => e.Character != CharacterObject.PlayerCharacter && !e.Character.IsHero);
            FillParty(MobileParty.MainParty, 25, 0.2f);
            Vec2 approach = site.At - site.Along * 220f;
            me.TeleportToPosition(Ground(approach));
            yield return 15f;
            Check(amb.Dressed > 0, $"the site is dressed ({amb.Dressed} props: broken cart, crates, a cold bonfire)");
            MobileParty bandits = BringBandits(14);
            if (bandits == null) { Fail("no bandits to lie in wait"); yield break; }
            bandits.Position = new CampaignVec2(LivingWorld.SceneToMap(site.Off(15f)), true);
            amb.Lure(bandits, site);
            for (int i = 0; i < 60 && (amb.Lurking == null || amb.Lurking.Hidden.Count < 3); i++) yield return 0.5f;
            var hiddenBandits = amb.Lurking?.Hidden.ToList() ?? new List<Agent>();
            Check(hiddenBandits.Count >= 3 && bandits.Ai.DoNotMakeNewDecisions,
                  $"{bandits.Name} wait in cover: {hiddenBandits.Count} men hidden, {hiddenBandits.Count(a => a.CrouchMode)} crouched, AI held {bandits.Ai.DoNotMakeNewDecisions}");
            int sprung0 = amb.BanditAmbushes;
            me = _world.MainAgent;
            me.Controller = AgentControllerType.AI;
            me.SetMortalityState(Agent.MortalityState.Invulnerable);
            // The player walks up the road (in 10 m steps at a walk, the campaign and the column following: at 17 m/s
            // the column fell 115-190 m behind and nobody was near the contact to be surprised -- integration run
            // 2026-10-18).
            for (int step = 1; step <= 28 && amb.BanditAmbushes == sprung0 && !OpenWorldCampaignContext.InPlayerFight; step++)
            {
                me.TeleportToPosition(Ground(approach + site.Along * (10f * step)));
                yield return 2.5f;
            }
            Check(amb.BanditAmbushes > sprung0, $"the ambush sprang: {amb.LastSpring} (spotted first: {amb.SpottedBandits > 0}; player disorganized {MobileParty.MainParty.IsDisorganized})");
            for (int i = 0; i < 20 && !OpenWorldCampaignContext.InPlayerFight; i++) yield return 0.5f;
            Check(OpenWorldCampaignContext.InPlayerFight, "the ambush is fought in place");
            yield return 3f;
            if (amb.SpottedBandits == 0) Check(amb.LastShock.Shocked > 0, $"the surprise: {amb.LastShock.Shocked} of your men shocked (morale {amb.LastShock.MoraleBefore:F0} -> {amb.LastShock.MoraleAfter:F0}), {amb.LastShock.Woken} come to their senses so far");
            else Record("  (spotted before it sprang: no surprise)");
            for (int i = 0; i < 360 && OpenWorldCampaignContext.InPlayerFight; i++) yield return 0.5f;
            Record($"  fight over: {_world.GetMissionBehavior<OpenWorldBattles>()?.LastOutcome}; shocked men woke {amb.LastShock.Woken}");
            var seen = new List<string>();
            foreach (float w in DriveEncounter(() => PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null && WorldRunning(), seen)) yield return w;
            foreach (string s in seen) Record("  " + s);
            Check(!bandits.IsActive || bandits.MemberRoster.TotalHealthyCount == 0, $"{bandits.Name} beaten ({(bandits.IsActive ? $"{bandits.MemberRoster.TotalHealthyCount} standing" : "destroyed")})");
            if (_world.MainAgent != null)
            {
                _world.MainAgent.Controller = AgentControllerType.Player;
                _world.MainAgent.SetMortalityState(Agent.MortalityState.Mortal);
            }

            // The watchdog: a waiting party is let go.
            foreach (float w in Settle()) yield return w;
            // (Away from the site first: the player standing at it springs the waiting band at once -- integration run
            // 2026-10-18 -- and there is nothing left to let go.)
            _world.MainAgent.TeleportToPosition(Ground(site.At - site.Along * 400f));
            yield return 2f;
            BringColumn();
            MobileParty waiting = BringBandits(8);
            if (waiting != null)
            {
                amb.Lure(waiting, site);
                yield return 2f;
                amb.Release("test");
                Check(!waiting.Ai.DoNotMakeNewDecisions && amb.Lurking == null && Hiding.Count == 0, $"a waiting party released: AI held {waiting.Ai.DoNotMakeNewDecisions}, hidden men {Hiding.Count}");
            }

            // ------------------------------------------------------------ the player's ambush
            foreach (float w in Settle()) yield return w;
            // Only the quarry on this road: no band lured on its own meanwhile, none left from the steps before (one near
            // walked into the kill zone 0.2 s after the men took cover; another lay in wait among them).
            CalradiaWorldEngine.Gameplay.Ambush.Ambushes.TestNoLures = true;
            foreach (MobileParty near in MobileParty.All.Where(p => p.IsActive && p.IsBandit && !p.IsBanditBossParty && p.MapEvent == null && p.CurrentSettlement == null &&
                                                                    (LivingWorld.MapToScene(p.Position.ToVec2()) - site.At).Length < 1000f).ToList())
            {
                Record($"  ({near.Name}, {near.MemberRoster.TotalHealthyCount} men, taken off the road for the step)");
                TaleWorlds.CampaignSystem.Actions.DestroyPartyAction.Apply(null, near);
            }
            MobileParty.MainParty.MemberRoster.RemoveIf(e => e.Character != CharacterObject.PlayerCharacter && !e.Character.IsHero);
            FillParty(MobileParty.MainParty, 25, 0f);
            me = _world.MainAgent;
            Vec2 post = site.Off(30f, 40f);
            me.TeleportToPosition(Ground(post));
            Vec2 look = (site.At + site.Along * 40f - post).Normalized();
            me.LookDirection = new Vec3(look.x, look.y, 0f);
            yield return 12f;
            bool took = amb.TakeCover();
            yield return 4f;
            Check(took && amb.PlayerHidden && amb.HiddenMine > 0, $"your men take cover: {amb.HiddenMine} hidden; concealment from the road {amb.LastConcealment} ({amb.LastConcealmentChance:F3}/s)");
            MobileParty target = BringBandits(12);
            if (target == null) { Fail("no bandits to ambush"); yield break; }
            Vec2 from = site.At - site.Along * 300f, to = site.At + site.Along * 400f;
            target.Position = new CampaignVec2(LivingWorld.SceneToMap(from), true);
            target.SetMoveGoToPoint(new CampaignVec2(LivingWorld.SceneToMap(to), true), MobileParty.NavigationType.Default);
            target.Ai.SetDoNotMakeNewDecisions(true);
            int mine0 = amb.PlayerAmbushes, shocked0 = amb.LastShock.Shocked, shout0 = Audio.ActionSounds.Of("shout");
            for (int i = 0; i < 120 && amb.PlayerAmbushes == mine0 && amb.PlayerHidden; i++) yield return 0.5f;
            if (amb.PlayerAmbushes == mine0 && amb.PlayerHidden)
            {
                Agent near = Party.PartyPresence.Instance?.MenOf(target).OrderBy(a => (a.Position - _world.MainAgent.Position).LengthSquared).FirstOrDefault();
                Record($"  {target.Name} did not walk into the kill zone in 60 s ({(near != null ? $"{(near.Position - _world.MainAgent.Position).Length:F0} m away" : "none shown")}): sprung on signal");
                amb.SpringPlayer(target, near?.Position.AsVec2 ?? _world.MainAgent.Position.AsVec2, true, "test signal");
            }
            Check(amb.PlayerAmbushes > mine0, $"the player's ambush sprang: {amb.LastSpring}; {target.Name} disorganized {target.IsDisorganized} (spotted us first {amb.SpottedByTarget})");
            SoundCheck("the ambush springs with a shout", Audio.ActionSounds.Of("shout") - shout0);
            me = _world.MainAgent;
            me.Controller = AgentControllerType.AI;
            me.SetMortalityState(Agent.MortalityState.Invulnerable);
            for (int i = 0; i < 20 && !OpenWorldCampaignContext.InPlayerFight; i++) yield return 0.5f;
            Check(OpenWorldCampaignContext.InPlayerFight, "the ambush is fought in place");
            yield return 3f;
            if (amb.SpottedByTarget == 0) Check(amb.LastShock.Shocked > shocked0, $"{target.Name} surprised: {amb.LastShock.Shocked - shocked0} men shocked, {amb.LastShock.Panicked} panicked in all");
            for (int i = 0; i < 360 && OpenWorldCampaignContext.InPlayerFight; i++) yield return 0.5f;
            Record($"  fight over: {_world.GetMissionBehavior<OpenWorldBattles>()?.LastOutcome}");
            seen.Clear();
            foreach (float w in DriveEncounter(() => PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null && WorldRunning(), seen)) yield return w;
            foreach (string s in seen) Record("  " + s);
            if (target.IsActive) target.Ai.SetDoNotMakeNewDecisions(false);
            if (_world.MainAgent != null)
            {
                _world.MainAgent.Controller = AgentControllerType.Player;
                _world.MainAgent.SetMortalityState(Agent.MortalityState.Mortal);
            }
            Check(Hiding.Count == 0 && WorldRunning(), $"no one left hidden ({Hiding.Count}), back in the world");
            CalradiaWorldEngine.Gameplay.Ambush.Ambushes.TestNoLures = false;
            Record($"  ambushes: lures {amb.Lures}, releases {amb.Releases}, bandit ambushes {amb.BanditAmbushes}, the player's {amb.PlayerAmbushes}, spotted {amb.SpottedBandits} / by targets {amb.SpottedByTarget}");
            GoHome();
        }
    }
}
