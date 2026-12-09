using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Compat;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.KingdomClan;
using CalradiaWorldEngine.Gameplay.Party;
using CalradiaWorldEngine.Gameplay.Patches;
using CalradiaWorldEngine.Gameplay.Save;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using V = CalradiaWorldEngine.Gameplay.Tests.ModWordRules.Verdict;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// play:things_sas (R-163 run words; compat_serveassoldier, compat_sas_world; tools/design/COMPAT_SERVEASSOLDIER.md, MOD_SUBMODS_STATUS.md row 1).
    /// Launch on MiniHy with Serve as Soldier 1.5.7.6 and its one dependency (Bannerlord.Harmony, which the runner always loads):
    /// <code>run_autotest.ps1 -Naval -Module CalradiaWorldEngineMiniHy -ExtraModules "Bannerlord.Harmony*ServeAsSoldier" -GameArgs "livingnew town_V1 1 play:things_sas realpace"</code>
    /// Its off arm, the same load with the world part held at 0 (SaS still loaded, its service plain):
    /// <code>run_autotest.ps1 -Naval -Module CalradiaWorldEngineMiniHy -ExtraModules "Bannerlord.Harmony*ServeAsSoldier" -GameArgs "livingnew town_V1 1 set:compat_sas_world=0 play:things_sas_off realpace"</code>
    /// The off arm must fail at the bridge and the quartermaster; enlisting, the column and the save are SaS's own and may pass in both.
    /// <para>Nothing is forced. The player rides to the nearest lord of a realm at peace with him whose party the world shows, presses Talk on
    /// him as a player would (the interaction hub), and takes Serve as Soldier's own lines ("There is something I'd like to discuss.", "I want
    /// to serve in your warband as a soldier.", "Agreed. I am ready to serve."). Then he walks with the column a minute, goes up to the
    /// quartermaster and presses Talk (sas_quartermaster opens SaS's own weaponsmith talk; he says "Never mind"), and saves, ends the game
    /// and loads as a player would. Throughout, every frame-step looks for a game menu or a pop-up over the world.</para>
    /// <para>Checks: the bridge is up (SaSBridge.Ready with compat_sas_world on); enlisted (SaS's own IsPlayerEnlisted, its host the lord's
    /// party); the column (ModWordRules.Column: the host's men shown and moving with it; a halted host is a skip); the quartermaster is the
    /// one who offers it, by talk, with no menu over the world; no menu or pop-up over the world in the whole word (ModWordRules.Quiet);
    /// the enlistment survives a save and load.</para>
    /// </summary>
    public partial class AutoTestPlay
    {
        /// <summary>What a word saw over the world: game menus shown by the world's menu view, and pop-ups (inquiries; the test's
        /// PopupCloser counts those it shut).</summary>
        private sealed class OverWorld
        {
            public int MenuLooks, InquiryLooks;
            public readonly SortedSet<string> MenuIds = new SortedSet<string>(StringComparer.Ordinal);
            private readonly int _closed0 = PopupCloser.Closed;

            public void Look()
            {
                CalradiaWorldEngine.Gameplay.Menus.OpenWorldMenuView view = CalradiaWorldEngine.Gameplay.Menus.OpenWorldMenuView.Instance;
                if (view?.MenuViewContext != null)
                {
                    MenuLooks++;
                    MenuIds.Add(view.MenuViewContext.MenuContext?.GameMenu?.StringId ?? Campaign.Current?.CurrentMenuContext?.GameMenu?.StringId ?? "?");
                }
                if (InformationManager.IsAnyInquiryActive()) InquiryLooks++;
            }

            public int Popups => Math.Max(PopupCloser.Closed - _closed0, InquiryLooks > 0 ? 1 : 0);

            public string What => $"menus [{string.Join(", ", MenuIds)}], pop-ups closed {PopupCloser.Closed - _closed0} (last \"{PopupCloser.LastClosed}\"), inquiry looks {InquiryLooks}";
        }

        /// <summary>The steps, with a look over the world before and after each wait.</summary>
        private static IEnumerable<float> Watched(IEnumerable<float> body, OverWorld seen)
        {
            foreach (float w in body)
            {
                seen.Look();
                yield return w;
                seen.Look();
            }
        }

        /// <summary>A verdict as the word's line: a pass or fail as a Check, a skip recorded with its reason (never a pass).</summary>
        private void Judge(ModWordRules.Result r, string what)
        {
            if (r.Verdict == V.Skip) Record($"  skip {what}: {r.Why}");
            else Check(r.Verdict == V.Pass, $"{what}: {r.Why}");
        }

        private IEnumerable<float> ThingsSas()
        {
            var seen = new OverWorld();
            foreach (float w in Watched(ThingsSasSteps(seen), seen)) yield return w;
            Record($"over the world in the word: {seen.What}");
            Judge(ModWordRules.Quiet(seen.MenuLooks, seen.Popups, seen.What), "nothing over the world while serving");
        }

        private IEnumerable<float> ThingsSasSteps(OverWorld seen)
        {
            if (HeldOff.Contains("compat_sas_world")) Pin("compat_sas_world", TurnOn("compat_sas_world"));   // (the off arm; launched with set:compat_sas_world=0 too, as SaS's pay hook is made at campaign start)
            bool loaded = ServeAsSoldierCompat.StandsDown;
            Record($"SaS loaded {(loaded ? "yes" : "NO")}, compat_serveassoldier {BattleSettings.CompatServeAsSoldier}, compat_sas_world {BattleSettings.CompatSasWorld}, " +
                   $"API {(SaSBridge.Ready ? "v1 read" : "not read")}, wage hold {(SaSBridge.WageReady ? "possible" : "not possible")}, " +
                   $"quartermaster {BattleSettings.SasQuartermaster}, dawn call {BattleSettings.SasDawnCall}, paymaster {BattleSettings.SasPaymaster}");
            Check(loaded && BattleSettings.CompatSasWorld && SaSBridge.Ready, "the Serve as Soldier bridge is up (SaS loaded, compat_sas_world on, its API v1 read)");
            if (!loaded) { Record("  (Serve as Soldier is not loaded: launch with -ExtraModules \"Bannerlord.Harmony*ServeAsSoldier\")"); yield break; }
            Agent me = _world.MainAgent;
            MobileParty mp = MobileParty.MainParty;
            if (me == null || mp == null) { Fail("  FAIL no player in the world"); yield break; }
            if (SasServing) Record("  (already enlisted at the start: a stale state; the word goes on with it)");

            // 0. A free man: SaS takes no one who holds a realm's oath (sas_lord_enlist's condition). Stage, not the step.
            if (Clan.PlayerClan.Kingdom != null)
            {
                NativeCalls.LeaveKingdom(Clan.PlayerClan);
                Record("  the player left their realm first: SaS enlists a free man");
                yield return 1f;
            }

            // 1. The lord: the nearest of a realm at peace with the player, leading a party in the open, and the ride to him.
            Hero lord = null;
            MobileParty host = SaSBridge.IsEnlisted ? SaSBridge.Snapshot().Host : null;
            if (host == null)
            {
                Vec2 here = me.Position.AsVec2;
                List<MobileParty> lords = MobileParty.All.Where(p => p != mp && p.IsActive && p.IsLordParty && p.LeaderHero != null && p.LeaderHero.IsLord
                        && p.LeaderHero.PartyBelongedTo == p && p.CurrentSettlement == null && p.MapEvent == null && p.BesiegedSettlement == null
                        && p.LeaderHero.Clan?.Kingdom != null && !p.LeaderHero.Clan.IsMinorFaction && !p.MapFaction.IsAtWarWith(mp.MapFaction)
                        && p.LeaderHero.GetRelationWithPlayer() >= 0 && p.MapFaction.MainHeroCrimeRating < 1f)
                    .OrderBy(p => (LivingWorld.MapToScene(p.Position.ToVec2()) - here).LengthSquared).Take(6).ToList();
                Record($"  lords to enlist with, nearest first: {string.Join(", ", lords.Select(p => $"{p.LeaderHero.Name} ({(LivingWorld.MapToScene(p.Position.ToVec2()) - here).Length:F0} m)"))}");
                Agent lordAgent = null;
                foreach (MobileParty p in lords)
                {
                    foreach (float w in RideTo(p, () => (lordAgent = LordShown(p)) != null && (lordAgent.Position.AsVec2 - _world.MainAgent.Position.AsVec2).Length < 25f, 360f)) yield return w;
                    if (lordAgent != null) { host = p; lord = p.LeaderHero; break; }
                    Record($"  rode toward {p.LeaderHero.Name}: not met in the world within the ride");
                }
                if (host == null) { Fail("  FAIL no lord's party was met in the world to enlist with"); yield break; }
                Record($"  met {lord.Name} of {lord.Clan.Kingdom.Name}, leading {host.Name} ({host.MemberRoster.TotalManCount} men, {PartyPresence.Instance?.MenOf(host).Count() ?? 0} shown)");

                // 2. Talk, as the Talk key does, and SaS's own lines.
                me = _world.MainAgent;
                me.TeleportToPosition(Ground(lordAgent.Position.AsVec2 + (me.Position.AsVec2 - lordAgent.Position.AsVec2).Normalized() * 2.5f));
                yield return 1f;
                InteractionHub hub = InteractionHub.Instance;
                TextObject verb = null;
                IInteractionHandler h = hub != null ? hub.HandlerFor(lordAgent, out verb) : null;
                Record($"  the prompt on {lord.Name}: \"{verb}\" ({h?.Id ?? "no handler"})");
                bool asked = hub != null && hub.TryInteract(lordAgent);
                for (int i = 0; i < 10 && !Campaign.Current.ConversationManager.IsConversationInProgress; i++) yield return 0.5f;
                Check(asked && Campaign.Current.ConversationManager.IsConversationInProgress, $"Talk on {lord.Name} opened a conversation (menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"})");
                if (!Campaign.Current.ConversationManager.IsConversationInProgress) yield break;
                foreach (float w in ProofConverse("sas-enlist", null, new[] { "id:sas_lord_enlist_agree", "id:sas_lord_enlist_standard_pay", "id:sas_lord_enlist", "something I'd like to discuss", "lord_talk_speak_diplomacy" })) yield return w;
                for (int i = 0; i < 20 && !SasServing; i++) yield return 0.5f;
                if (PlayerEncounter.Current != null)
                {
                    var menus = new List<string>();
                    foreach (float w in DriveEncounter(() => PlayerEncounter.Current == null, menus)) yield return w;
                    foreach (string s in menus) Record("  " + s);
                }
            }
            else
            {
                lord = SaSBridge.Snapshot().Lord;
            }
            SaSBridge.Snap snap = SaSBridge.Snapshot();
            Check(SasServing && (!snap.Ok || (snap.Host == host && snap.Lord == lord)),
                  $"enlisted with SaS by talk: {(SasServing ? "yes" : "NO")} (its API {(snap.Ok ? "read" : "NOT read: host and lord unchecked")}), its host {snap.Host?.Name.ToString() ?? "none"}, lord {snap.Lord?.Name.ToString() ?? "none"}, rank {snap.RankName} ({snap.Rank}), duty {snap.DutyId}, wage {snap.DailyWage}, term left {snap.TermDaysLeft} days");
            Record($"  the main party: attached to {mp.AttachedTo?.Name.ToString() ?? "nothing"}, army {mp.Army?.Name.ToString() ?? "none"}, active {mp.IsActive}, visible {mp.IsVisible}; our Enlist stands down {BattleSettings.ServeAsSoldierDown}");
            if (!SasServing || host == null) yield break;
            string lordId = lord?.StringId;

            // 3. A minute with the column: the host's men shown and moving with it (nothing is told to march: a halted host is not judged).
            PartyPresence pp = PartyPresence.Instance;
            Vec2 host0 = LivingWorld.MapToScene(host.Position.ToVec2());
            var men0 = new Dictionary<Agent, Vec2>();
            foreach (Agent a in pp?.MenOf(host) ?? Enumerable.Empty<Agent>()) men0[a] = a.Position.AsVec2;
            for (int i = 0; i < 30; i++)
            {
                Agent m = _world.MainAgent;
                Vec2 hp = LivingWorld.MapToScene(host.Position.ToVec2());
                if (m != null && (hp - m.Position.AsVec2).Length > 20f) m.TeleportToPosition(Ground(hp - (hp - m.Position.AsVec2).Normalized() * 10f));   // (he keeps up, as a soldier walks with his column)
                yield return 2f;
            }
            float hostMoved = (LivingWorld.MapToScene(host.Position.ToVec2()) - host0).Length;
            List<Agent> shown = pp?.MenOf(host).ToList() ?? new List<Agent>();
            int moved = shown.Count(a => men0.TryGetValue(a, out Vec2 p0) && (a.Position.AsVec2 - p0).Length > 3f);
            Record($"  column: the host moved {hostMoved:F0} m in 60 s, {shown.Count} men shown ({men0.Count} at the start), {moved} of them moved; halted {ServeAsSoldierCompat.ArmyHalted(mp)}; " +
                   $"main party {(LivingWorld.MapToScene(mp.Position.ToVec2()) - LivingWorld.MapToScene(host.Position.ToVec2())).Length:F0} m from the host");
            Judge(ModWordRules.Column(hostMoved, shown.Count, moved), "the party marches as a column in the world");

            // 4. The quartermaster: walk up to him and press Talk. SaS's weaponsmith talk, offered by him alone, with no menu over the world.
            Agent q = SaSPeople.Quartermaster(), sgt = SaSPeople.Sergeant();
            Check(q != null, $"a quartermaster among the host's shown men ({q?.Name ?? "none"}; sergeant {sgt?.Name ?? "none"})");
            if (q != null && InteractionHub.Instance != null)
            {
                Agent m = _world.MainAgent;
                m.TeleportToPosition(Ground(q.Position.AsVec2 + (m.Position.AsVec2 - q.Position.AsVec2).Normalized() * 2f));
                yield return 1f;
                IInteractionHandler hq = InteractionHub.Instance.HandlerFor(q, out TextObject qVerb);
                IInteractionHandler hs = sgt != null ? InteractionHub.Instance.HandlerFor(sgt, out TextObject _) : null;
                Check(hq?.Id == "sas_quartermaster", $"the quartermaster offers it: \"{qVerb}\" ({hq?.Id ?? "no handler"})");
                Check(sgt == null || hs?.Id != "sas_quartermaster", $"the right person only: the sergeant {sgt?.Name ?? "(none)"} offers {hs?.Id ?? "nothing"}, not the stores");
                int looks0 = seen.MenuLooks;
                bool opened = hq?.Id == "sas_quartermaster" && InteractionHub.Instance.TryInteract(q);
                for (int i = 0; i < 8 && !Campaign.Current.ConversationManager.IsConversationInProgress; i++) yield return 0.5f;
                bool talking = Campaign.Current.ConversationManager.IsConversationInProgress;
                var ids = new List<string>();
                if (talking)
                    foreach (float w in ProofConverse("sas-quartermaster", o => ids.AddRange(o.Select(x => x.Id)), new[] { "id:sas_weaponsmith_never_mind", "never mind" })) yield return w;
                Check(opened && talking && ids.Any(x => x != null && x.StartsWith("sas_weaponsmith_")),
                      $"SaS's own weaponsmith talk opened with him ({(talking ? "a conversation" : "NO conversation")}; lines {string.Join(", ", ids.Distinct().Take(6))})");
                Check(seen.MenuLooks == looks0, $"no menu over the world for the quartermaster ({seen.MenuLooks - looks0} looks)");
                Check(!(Game.Current.GameStateManager.ActiveState is TaleWorlds.CampaignSystem.GameState.InventoryState), "no screen left over the world after \"Never mind\"");
            }

            // 5. Save, end the game, load: as a player does.
            string name = "cwe_test_sas_" + Guid.NewGuid().ToString("N").Substring(0, 8);
            string blocker = SaveService.Blocker();
            bool saving = SaveService.SaveAs(name);
            Check(saving, $"saved as {name} while serving (blocker before: {blocker ?? "none"})");
            if (!saving) yield break;
            for (int i = 0; i < 60 && SaveService.IsSaving; i++) yield return 0.5f;
            GameplayPatches.AllowEndOpenWorld = true;
            MBGameManager.EndGame();
            for (int i = 0; i < 120 && !(Game.Current == null && GameStateManager.Current?.ActiveState is InitialState); i++) yield return 0.5f;
            GameplayPatches.AllowEndOpenWorld = false;
            var loadedGame = MBSaveLoad.LoadSaveGameData(name);
            Check(loadedGame != null && loadedGame.Successful, $"loaded {name}");
            if (loadedGame == null || !loadedGame.Successful) yield break;
            MBGameManager.StartNewGame(new SandBox.SandBoxGameManager(loadedGame));
            Mission old = _world;
            for (int i = 0; i < 400 && !(OpenWorldCampaignContext.Current != null && OpenWorldCampaignContext.Current.Mission != old && OpenWorldCampaignContext.Current.Mission.MainAgent != null && OpenWorldCampaignContext.Current.Mission.CurrentTime > 10f); i++) yield return 0.5f;
            if (OpenWorldCampaignContext.Current != null) _world = OpenWorldCampaignContext.Current.Mission;
            for (int i = 0; i < 20; i++) yield return 0.5f;
            SaSBridge.Snap after = SaSBridge.Snapshot();
            Check(_world != old && _world?.MainAgent != null, "the world opened again after the load");
            Check(SasServing && (!after.Ok || after.Lord?.StringId == lordId),
                  $"the enlistment came back: {(SasServing ? "enlisted" : "NOT enlisted")} with {after.Lord?.Name.ToString() ?? "nobody"} (was {lordId}), rank {after.RankName}, {after.DaysServed} days served");
            Check(MBSaveLoad.DeleteSaveGame(name), $"test save {name} deleted");
        }

        /// <summary>SaS has the player enlisted: its public API, or its own internal state (read at campaign start) when the API is not read.</summary>
        private static bool SasServing => SaSBridge.IsEnlisted || ServeAsSoldierCompat.Serving;

        /// <summary>The lord's own man in the world, if his party's men are shown.</summary>
        private static Agent LordShown(MobileParty p) =>
            PartyPresence.Instance?.MenOf(p).FirstOrDefault(a => a.IsActive() && a.Character is CharacterObject c && c.IsHero && c.HeroObject == p.LeaderHero);

        /// <summary>Rides toward a party at a canter, legs of 30 s to where it is now, until <paramref name="until"/> or the time is up.</summary>
        private IEnumerable<float> RideTo(MobileParty p, Func<bool> until, float maxSeconds)
        {
            float spent = 0f;
            while (spent < maxSeconds && !until() && p.IsActive && _world.MainAgent != null)
            {
                var line = new List<Vec2> { _world.MainAgent.Position.AsVec2, LivingWorld.MapToScene(p.Position.ToVec2()) };
                foreach (float w in Glide(line, Canter, until, 30f)) yield return w;
                spent += 30f;
                yield return 0.5f;
            }
        }
    }
}
