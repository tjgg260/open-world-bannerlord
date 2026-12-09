using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Compat;
using CalradiaWorldEngine.Gameplay.Menus;
using CalradiaWorldEngine.Gameplay.Pacing;
using CalradiaWorldEngine.Gameplay.Party;
using CalradiaWorldEngine.Gameplay.Settlements;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// things_customspawns (compat_customspawns; shared notes CUSTOMSPAWNS_COMPAT.md section 4). Launch on MiniHy with
    /// -ExtraModules "CustomSpawns*CalradiaAtWar" and set:compat_customspawns=1: "livingnew town_V1 1 play:things_customspawns realpace".
    /// Its pair is the same word without -ExtraModules (Custom Spawns not loaded: the same wait and ride, no Custom Spawns checks).
    /// Nothing is spawned for it. The player waits in Sargot with T as a player does, so Custom Spawns' own nights come. Then they
    /// ride Sargot's village loop, counting Custom Spawns parties within 2 km and the men who appeared in view, and hail the nearest
    /// band of theirs.
    /// </summary>
    public partial class AutoTestPlay
    {
        private IEnumerable<float> ThingsCustomSpawns()
        {
            bool loaded = CustomSpawnsCompat.Loaded;
            Record($"CS loaded {(loaded ? "yes" : "no (the pair's off arm)")}, compat {(BattleSettings.CompatCustomSpawns ? "on" : "off")}, active {CustomSpawnsCompat.Active}, " +
                   $"near max {BattleSettings.CompatCustomSpawnsNearMax}");
            if (loaded) Check(BattleSettings.CompatCustomSpawns && CustomSpawnsCompat.Active, "the compat is on and every Custom Spawns member it calls was found");
            SettlementPresence presence = SettlementPresence.Instance;
            Settlement home = Settlement.Find("town_V1");
            Check(presence != null && home != null, $"settlement presence {(presence != null ? "up" : "MISSING")}, Sargot {(home != null ? "found" : "MISSING")}");
            if (presence == null || home == null) yield break;
            RealTimePacing.Override = true;
            int inView0 = PartyPresence.Instance?.InViewEvents ?? 0;
            try
            {
                // 1. A week's wait in Sargot (T), as a player waits: Custom Spawns' nights come by themselves.
                GoHome();
                yield return 3f;
                presence.GateOf(home, out Vec2 centre, out Vec2 gate);
                _world.MainAgent.TeleportToPosition(Ground(centre));
                for (int i = 0; i < 40 && presence.Inside != home; i++) yield return 0.5f;
                Check(presence.Inside == home, $"inside Sargot ({presence.LastRefusal})");
                if (presence.Inside != home) yield break;
                yield return 2f;
                if (Campaign.Current.ConversationManager.IsConversationInProgress) { Campaign.Current.ConversationManager.EndConversation(); yield return 1f; }
                string refused = CampRest.TryRest();
                yield return 1f;
                Check(refused == null && Campaign.Current.CurrentMenuContext?.GameMenu?.IsWaitActive == true, $"waiting in Sargot (T) {(refused != null ? "refused: " + refused : "")}");
                CampaignTime start = CampaignTime.Now;
                var wall = Stopwatch.StartNew();
                while (wall.Elapsed.TotalSeconds < 360 && (CampaignTime.Now - start).ToDays < 7 && Campaign.Current.CurrentMenuContext?.GameMenu?.IsWaitActive == true)
                    yield return 5f;
                Record($"waited {(CampaignTime.Now - start).ToDays:F1} days in {wall.Elapsed.TotalSeconds:F0} s; CS nights stepped {CustomSpawnsCompat.Nights}, spawned {CustomSpawnsCompat.Spawned} " +
                       $"(+{CustomSpawnsCompat.Escorts} escorts), refused near the player {CustomSpawnsCompat.Capped}, worst step {CustomSpawnsCompat.WorstStepMs} ms, error texts {CustomSpawnsCompat.Errors}");
                MenuContext menu = Campaign.Current.CurrentMenuContext;
                if (menu?.GameMenu?.IsWaitActive == true)
                {
                    int n = Campaign.Current.GameMenuManager.GetVirtualMenuOptionAmount(menu);
                    int stop = Enumerable.Range(0, n).FirstOrDefault(k => Campaign.Current.GameMenuManager.GetVirtualGameMenuOption(menu, k).IdString == "wait_leave");
                    menu.InvokeConsequence(stop);   // "Stop waiting"
                    yield return 1.5f;
                }
                foreach (float w in Settle()) yield return w;
                Vec2 outward = (gate - centre).LengthSquared > 1f ? (gate - centre).Normalized() : new Vec2(1f, 0f);
                _world.MainAgent.TeleportToPosition(Ground(gate + outward * 120f));
                for (int i = 0; i < 20 && presence.Inside != null; i++) yield return 0.5f;
                Check(presence.Inside == null, "walked out of Sargot");
                if (loaded)
                {
                    Check(CustomSpawnsCompat.Nights > 0 && CustomSpawnsCompat.Spawned > 0, $"Custom Spawns' own nights came and were stepped ({CustomSpawnsCompat.Nights} nights, {CustomSpawnsCompat.Spawned} parties)");
                    Check(CustomSpawnsCompat.WorstStepMs < 50, $"no night step over 50 ms (worst {CustomSpawnsCompat.WorstStepMs} ms)");
                }

                // 2. The ride: Sargot's village loop at a canter, their parties within 2 km counted every 60 s.
                var line = new List<Vec2> { _world.MainAgent.Position.AsVec2 };
                foreach (string id in new[] { "village_V1_2", "village_V1_1", "village_V6_2" })
                {
                    Settlement v = Settlement.Find(id);
                    if (v != null) line.Add(LivingWorld.MapToScene(v.GatePosition.ToVec2()));
                }
                line.Add(LivingWorld.MapToScene(home.GatePosition.ToVec2()));
                var counter = Stopwatch.StartNew();
                int worstNear = 0;
                foreach (float w in Glide(line, Canter, () => false, 600f))
                {
                    if (counter.Elapsed.TotalSeconds >= 60)
                    {
                        counter.Restart();
                        int near = NearTheirs(2000f, out int men);
                        worstNear = Math.Max(worstNear, near);
                        Record($"CS NEAR: {near} parties / {men} men within 2 km, {PartyPresence.Instance?.Walkers ?? 0} walkers shown of {BattleSettings.WorldWalkers}, " +
                               $"in-view appearances so far {(PartyPresence.Instance?.InViewEvents ?? 0) - inView0}");
                    }
                    yield return w;
                }
                if (loaded) Check(NearTheirs(CustomSpawnsRules.NearMetres, out _) <= BattleSettings.CompatCustomSpawnsNearMax + 4,
                                  $"their parties within 3 km held near the cap ({NearTheirs(CustomSpawnsRules.NearMetres, out _)}; cap {BattleSettings.CompatCustomSpawnsNearMax}, escorts and wanderers allowed 4 over)");
                Record($"in-view appearances on the ride: {(PartyPresence.Instance?.InViewEvents ?? 0) - inView0} (PartyPresence, inside 200 m; past 200 m is D069's)");

                // 3. A hail of the nearest band of theirs whose men are shown (their dialogue on our in-world encounter).
                if (loaded)
                {
                    foreach (float w in HailTheirs()) yield return w;
                }
            }
            finally
            {
                RealTimePacing.Override = false;
            }
        }

        private static int NearTheirs(float metres, out int men)
        {
            men = 0;
            MobileParty me = MobileParty.MainParty;
            if (me == null) return 0;
            float r = metres / Math.Max(1f, LivingWorld.Scale);
            int n = 0;
            foreach (MobileParty p in MobileParty.All)
            {
                if (p == me || !p.IsActive || (p.Position.ToVec2() - me.Position.ToVec2()).Length > r || !CustomSpawnsCompat.IsTheirs(p)) continue;
                n++;
                men += p.MemberRoster.TotalManCount;
            }
            return n;
        }

        private IEnumerable<float> HailTheirs()
        {
            var handler = new PartyHail.Handler();
            Vec2 here = _world.MainAgent.Position.AsVec2;
            Agent man = null;
            MobileParty band = null;
            foreach (MobileParty p in MobileParty.All.Where(x => x.IsActive && x.MapEvent == null && CustomSpawnsCompat.IsTheirs(x))
                         .OrderBy(x => (LivingWorld.MapToScene(x.Position.ToVec2()) - here).LengthSquared))
            {
                man = PartyPresence.Instance?.MenOf(p).FirstOrDefault(a => !(a.Character is CharacterObject c && c.IsHero));
                if (man != null) { band = p; break; }
            }
            if (man == null) { Record("hail: no band of theirs with men shown near the ride (not checked)"); yield break; }
            _world.MainAgent.TeleportToPosition(man.Position + (man.LookDirection.AsVec2.LengthSquared > 0.01f ? man.LookDirection.AsVec2.Normalized() : new Vec2(1f, 0f)).ToVec3() * 3f);
            yield return 1f;
            bool can = handler.CanInteract(_world.MainAgent, man, out TextObject verb);
            Record($"hail: {band.Name} ({band.StringId}), the prompt \"{verb}\"");
            bool met = can && handler.Interact(_world.MainAgent, man);
            for (int i = 0; i < 10 && !Campaign.Current.ConversationManager.IsConversationInProgress && Mission.Current?.MainAgent != null && OpenWorldCampaignFightNotStarted(); i++) yield return 0.5f;
            Check(!can || met, $"hailed {band.Name}: {(met ? "the native meeting" : "refused")} (conversation {Campaign.Current.ConversationManager.IsConversationInProgress})");
            if (Campaign.Current.ConversationManager.IsConversationInProgress) foreach (float w in DriveConversation("customspawns")) yield return w;
            var seen = new List<string>();
            foreach (float w in DriveEncounter(() => PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null && WorldRunning(), seen)) yield return w;
            foreach (string s in seen) Record("  " + s);
            Check(PlayerEncounter.Current == null && WorldRunning(), "left them: the encounter closed, the world running");
        }

        private static bool OpenWorldCampaignFightNotStarted() => !CalradiaWorldEngine.Gameplay.Context.OpenWorldCampaignContext.InPlayerFight;
    }
}
