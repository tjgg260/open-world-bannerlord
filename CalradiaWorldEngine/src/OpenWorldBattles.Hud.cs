using System;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine
{
    /// <summary>What the player's fight tells native's scoreboard and feed (battle_hud; Gameplay/Battle/BattleHudView), and the wait for its
    /// end panel. By the MapEvent's sides (Fighter.Side), not Team.Side, which is fixed in the world.</summary>
    public partial class OpenWorldBattles
    {
        private static Gameplay.Battle.BattleHudView Hud => BattleSettings.BattleHud ? Gameplay.Battle.BattleHudView.Instance : null;

        /// <summary>Falls our OnAgentRemoved saw off the main thread (worker_marshal off): left out of the HUD and of morale.</summary>
        public static int FallsOffMain;

        /// <summary>A new player's fight, every man still in its reserve: the sides' whole counts; the scoreboard.</summary>
        private void BeginBattleSystems(Battle b, MapEvent ev)
        {
            BattleTotals(b, ev);
            if (!BattleHudUp(b, ev)) return;
            BattleHudNumbers(b, ev, BattleSideEnum.Attacker);
            BattleHudNumbers(b, ev, BattleSideEnum.Defender);
        }

        private static void BattleTotals(Battle b, MapEvent ev)
        {
            foreach (BattleSideEnum side in new[] { BattleSideEnum.Attacker, BattleSideEnum.Defender })
                b.Total[side] = b.Reserve[side].Count + (side == ev.PlayerSide ? 1 : 0);
        }

        /// <summary>The panic handler; native's scoreboard and feed for a native field battle (battle_hud). Its numbers come after
        /// (BattleHudNumbers, a side at a time; battle_open_spread puts each in a tick of its own).</summary>
        private bool BattleHudUp(Battle b, MapEvent ev)
        {
            EnsurePanicHandler();
            if (!BattleSettings.BattleHud || b.Quest != null || !b.Native || !ev.IsFieldBattle) return false;
            Gameplay.Battle.BattleHudView hud = Hud;
            if (hud == null) return false;
            try
            {
                if (!hud.FightStarted(ev)) return false;
                b.HudOn = true;
                return true;
            }
            catch (Exception e)
            {
                Log.Info($"hud: feeding the scoreboard failed: {e.GetType().Name}: {e.Message}");
                return false;
            }
        }

        /// <summary>A side's men on the scoreboard, from its reserve (every man still in it); the defenders' call adds the player.</summary>
        private void BattleHudNumbers(Battle b, MapEvent ev, BattleSideEnum side)
        {
            if (!b.HudOn) return;
            Gameplay.Battle.BattleHudView hud = Hud;
            if (hud?.Score == null) return;
            try
            {
                foreach (var men in b.Reserve[side].GroupBy(r => (r.Party, r.Troop)))
                    hud.Score.TroopNumberChanged(side, men.Key.Party, men.Key.Troop, men.Count());
                if (side == BattleSideEnum.Defender && b.PlayerOrigin != null)
                    hud.Score.TroopNumberChanged(ev.PlayerSide, PartyBase.MainParty, CharacterObject.PlayerCharacter, 1);
            }
            catch (Exception e)
            {
                Log.Info($"hud: feeding the scoreboard failed: {e.GetType().Name}: {e.Message}");
            }
            finally
            {
                b.HudFed.Add(side);
            }
        }

        private void HudLateParty(Battle b, BattleSideEnum side, int added)
        {
            if (!b.HudOn || added <= 0 || !b.HudFed.Contains(side)) return;   // (a side not fed yet takes the late party with its reserve)
            Gameplay.Battle.BattleHudView hud = Hud;
            if (hud?.Score == null) return;
            try
            {
                var list = b.Reserve[side];
                foreach (var men in list.Skip(list.Count - added).GroupBy(r => (r.Party, r.Troop)))
                    hud.Score.TroopNumberChanged(side, men.Key.Party, men.Key.Troop, men.Count());
            }
            catch (Exception e) { Log.Info($"hud: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>A man who left the field with no removal of his own to see (the straggler and stall rules, an army's reserve).</summary>
        private void HudRouted(Battle b, BattleSideEnum side, PartyBase party, CharacterObject troop)
        {
            if (!b.HudOn) return;
            try { Hud?.Score?.TroopNumberChanged(side, party, troop, -1, 0, 0, 1); }
            catch (Exception e) { Log.Info($"hud: {e.GetType().Name}: {e.Message}"); }
        }

        private static void HudPlayerFell(Battle b)
        {
            if (!b.HudOn) return;
            try { Hud?.Score?.TroopNumberChanged(b.Event.PlayerSide, PartyBase.MainParty, CharacterObject.PlayerCharacter, -1, 0, 1); }
            catch (Exception e) { Log.Info($"hud: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>A fighter gone, from OnAgentRemoved: WorkerMarshal's replay, the main thread, so the agent is a frame gone (Formation
        /// cleared; Fighter.Home has it).</summary>
        private void FallNoted(Battle b, Fighter f, Agent affected, Agent affector, AgentState state, KillingBlow blow)
        {
            bool down = state == AgentState.Killed || state == AgentState.Unconscious;
            if (down) b.Fallen[f.Side]++;
            if (!b.HudOn && !BattleSettings.BattleMorale) return;
            if (!Gameplay.WorkerMarshal.OnMainThread)
            {
                FallsOffMain++;
                return;
            }
            if (affector != null && affector.IsMount) affector = affector.RiderAgent;
            try
            {
                if (b.HudOn) HudFall(b, f, affected, affector, state, blow, down);
                if (down && b.PlayerFight && BattleSettings.BattleMorale) MoraleOnFall(b, f, affected, affector, state, blow);
            }
            catch (Exception e)
            {
                if (_fallThrew++ < 6) Log.Info($"battles: noting a fall threw {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
            }
        }

        private int _fallThrew;

        private void HudFall(Battle b, Fighter f, Agent affected, Agent by, AgentState state, KillingBlow blow, bool down)
        {
            Gameplay.Battle.BattleHudView hud = Hud;
            if (hud?.Score == null) return;
            hud.Score.TroopNumberChanged(f.Side, f.Party, f.Troop, -1, state == AgentState.Killed ? 1 : 0, state == AgentState.Unconscious ? 1 : 0, down ? 0 : 1);
            if (!down || by == null) return;
            if (by == b.PlayerAgent) hud.Score.TroopNumberChanged(b.Event.PlayerSide, PartyBase.MainParty, CharacterObject.PlayerCharacter, 0, 0, 0, 0, 1);
            else if (_byAgent.TryGetValue(by, out var x) && x.Battle == b) hud.Score.TroopNumberChanged(x.Fighter.Side, x.Fighter.Party, x.Fighter.Troop, 0, 0, 0, 0, 1);
            hud.Kill(affected, by, state, blow);
        }

        /// <summary>EndPlayerFight's first word: an ending with results to show waits for them. True: come back from EndPanelTick.</summary>
        private bool HoldForEndPanel(Battle b, string how, BattleSideEnum? winner)
        {
            if (!b.HudOn || b.PanelDone) return false;
            b.PanelDone = true;
            if (Gameplay.Battle.BattleSummary.On) return false;   // R-146, battle_summary_in_world: no results panel; the captain reports
            if ((how != "victory" && how != "defeat" && how != "escaped") || b.Event.IsFinalized || PlayerEncounter.Current == null) return false;
            Gameplay.Battle.BattleHudView hud = Hud;
            if (hud?.Score == null) return false;
            try
            {
                // (As native's OnMissionResultReady before its scoreboard reads the result: EndPlayerFight says it again, it only sets the winner.)
                if (winner == b.Event.PlayerSide) PlayerEncounter.SetPlayerVictorious();
                hud.ShowEnd(how, winner, b.Event.PlayerSide);
            }
            catch (Exception e)
            {
                Log.Info($"hud: showing the results failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                return false;
            }
            if (!hud.EndPanelUp) return false;
            if (BattleSettings.BattleEndPatchEarly && BattleSettings.BattleEndRecacheLazy && BattleSettings.BattleEndBatch)
            {
                // battle_end_patch_early: the end is decided -- its two patches in now, not in the end's frame.
                bool ok = Gameplay.Battle.FormationRecache.EnsureEndPatches(null);
                Log.Info($"battles: the end's patches in at the results panel ({Gameplay.Battle.FormationRecache.LastInMs:F1} ms){(ok ? "" : " -- not in: the end's own frame will try")}");
            }
            b.PanelHow = how;
            b.PanelWinner = winner;
            return true;
        }

        /// <summary>The fight is over and the player reads its results.</summary>
        private void EndPanelTick(Battle b)
        {
            if (!EndGoesOn(b)) return;
            string how = b.PanelHow;
            b.PanelHow = null;
            EndPlayerFight(b, how, b.PanelWinner);
        }

        /// <summary>EndPanelTick goes on to the end: the panel closed (or no longer holding the fight).</summary>
        private static bool EndGoesOn(Battle b)
        {
            Gameplay.Battle.BattleHudView hud = Hud;
            return !(hud != null && hud.EndPanelUp && !b.Event.IsFinalized && b.Event.PlayerSide != BattleSideEnum.None);
        }

        /// <summary>battle_end_gc_before: the last line written (the test's report).</summary>
        public static string EndGcNote = "";

        /// <summary>battle_end_gc_before: a player fight whose panel has closed has its end applied by the next battle update (_timer out).
        /// Called when that update is one or two frames away: a gen0 collection now, once for the end, so the end's frame starts with an
        /// empty gen0. Nothing of the game's moves, only the collection's time.</summary>
        private void GcBeforeEnd(string where)
        {
            // Release 0.1 (shipped on before its runs): a fault here is logged and the frame goes on (the end itself is untouched).
            try
            {
                foreach (Battle b in _battles.Values)
                {
                    if (!b.PlayerFight || b.PanelHow == null || b.EndGcDone || !EndGoesOn(b)) continue;
                    b.EndGcDone = true;
                    int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
                    long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    GC.Collect(0, GCCollectionMode.Forced, true);
                    double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                    EndGcNote = $"a gen0 collection {where} {ms:F1} ms (application tick {Gameplay.GameplayHost.Ticks}; the end's update due in {Math.Max(0f, _timer) * 1000f:F0} ms, " +
                                $"this frame's dt {_frameDt * 1000f:F0} ms); collections gen0 +{GC.CollectionCount(0) - g0}, gen1 +{GC.CollectionCount(1) - g1}, gen2 +{GC.CollectionCount(2) - g2}";
                    Log.Info("battles: battle_end_gc_before: " + EndGcNote);
                    return;
                }
            }
            catch (Exception e) { Log.Info("battles: battle_end_gc_before: fault, skipped: " + e.GetType().Name + ": " + e.Message); }
        }

        /// <summary>BattleHudView.CloseEndPanel: with the update already due in the next frame or two (the panel closed late in the
        /// half-second), the collection goes in now.</summary>
        public void OnEndPanelClosed()
        {
            if (BattleSettings.BattleEndGcBefore && _timer <= 2f * _frameDt) GcBeforeEnd("at the panel's close");
        }

        /// <summary>The two sides' mean morale (the scoreboard's), by the MapEvent's sides, for the player's fight.</summary>
        public void SidesMorale(out float attackers, out float defenders)
        {
            attackers = defenders = 0f;
            Battle b = _battles.Values.FirstOrDefault(x => x.PlayerFight);
            if (b == null) return;
            attackers = MeanMorale(b, BattleSideEnum.Attacker);
            defenders = MeanMorale(b, BattleSideEnum.Defender);
        }

        private static float MeanMorale(Battle b, BattleSideEnum side)
        {
            float sum = 0f;
            int n = 0;
            foreach (Fighter f in b.Fighters)
            {
                if (f.Side != side || !f.Agent.IsActive() || !f.Agent.IsAIControlled) continue;
                sum += f.Agent.GetMorale();
                n++;
            }
            return n > 0 ? sum / n : 0f;
        }
    }
}
