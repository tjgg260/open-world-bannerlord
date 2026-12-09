using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Looting;
using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:looting (battle_settings physical_loot on for the run): a fight with bandits (some mounted), won in place;
        /// the native loot laid on the fallen and the riderless horses instead of the loot screen; a body searched (the
        /// native loot screen on its share); a loose horse led to the herd; the men stripping bodies; leaving the field
        /// brings in the rest -- the party gains exactly the native loot (not counting food, which is eaten as time
        /// passes) plus any horse caught that the loot had none for.
        /// </summary>
        private IEnumerable<float> Looting()
        {
            BattleSettings.Override("physical_loot", "1");
            LootField field = _world.GetMissionBehavior<LootField>();
            Check(field != null && GameplayHost.Patched.Any(p => p.Contains("DoLootInventory")), $"the loot field is in the world, PlayerEncounter.DoLootInventory patched");
            if (field == null) yield break;
            GoHome();
            yield return 2f;
            MobileParty.MainParty.MemberRoster.RemoveIf(e => e.Character != CharacterObject.PlayerCharacter && !e.Character.IsHero);
            // (A fight the player wins: at 30 against 23 the player's side was cut down to the player alone, standalone run
            // 20261017_223640.)
            FillParty(MobileParty.MainParty, 40, 0.3f);
            yield return 10f;
            // party_witnesses off for this word: a passer-by joining takes a share of the loot by native's rule, which is not this
            // word's question. A lord who joins natively can still take the whole share (vc16 run 20261202_155648: Morcon and
            // Derthert joined, 420 men to the player's 40, and the player's loot step was empty): then once more, 1.5 km from them.
            string witnesses0 = BattleSettings.PartyWitnesses ? "1" : "0";
            BattleSettings.Override("party_witnesses", "0");
            int nonFood0 = 0, laidNf0 = 0, extra0 = 0, laid0 = 0, kept0 = 0, steps0 = 0, empty0 = 0;
            List<string> seen = new List<string>();
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (attempt == 1)
                {
                    AwayFromAllies();
                    yield return 10f;
                    FillParty(MobileParty.MainParty, 40, 0.3f);
                    yield return 5f;
                }
                MobileParty bandits = BringBandits(8);
                if (bandits == null) { Fail("no bandits"); BattleSettings.Override("party_witnesses", witnesses0); yield break; }
                CharacterObject rider = CharacterObject.All.FirstOrDefault(c => !c.IsHero && c.IsMounted && c.Tier <= 3 && c.Occupation == Occupation.Soldier);
                if (rider != null) bandits.MemberRoster.AddToCounts(rider, 3);
                // Soldiers in real gear, so the native loot has something in it (looters alone often leave none).
                CharacterObject soldier = CharacterObject.All.FirstOrDefault(c => !c.IsHero && !c.IsMounted && c.Tier == 3 && c.Occupation == Occupation.Soldier);
                if (soldier != null) bandits.MemberRoster.AddToCounts(soldier, 2);
                Record($"  {bandits.Name}: {bandits.MemberRoster.TotalHealthyCount} men ({bandits.MemberRoster.GetTroopRoster().Where(e => e.Character.IsMounted).Sum(e => e.Number)} mounted)");
                nonFood0 = NonFood();
                laidNf0 = field.ItemsLaidNonFood; extra0 = field.ExtraItems;   // (the field counts for the whole world: an earlier word's fight is in them)
                laid0 = field.ItemsLaid; kept0 = field.NativeScreensKept; steps0 = LootPatches.LootSteps; empty0 = LootPatches.EmptyLootSteps;
                int allies = 0;
                foreach (float w in FightBandits(bandits, false)) yield return w;
                // (A stall can run out FightBandits' wait before the fight starts -- integration run 20261017_150942: a 133 s
                // frame at the meeting. Wait for the fight to start and to end here too.)
                for (int i = 0; i < 60 && !OpenWorldCampaignContext.InPlayerFight && field.FieldsLaid == 0 && LootPatches.LootSteps == steps0 && bandits.IsActive && bandits.MapEvent == null; i++) yield return 0.5f;
                for (int i = 0; i < 400 && OpenWorldCampaignContext.InPlayerFight; i++)
                {
                    var ev = MobileParty.MainParty.MapEvent;
                    if (ev != null) allies = Math.Max(allies, ev.PartiesOnSide(ev.PlayerSide).Count - 1);
                    if (i == 240)
                    {
                        // Two minutes on and still not over (a standalone run stalled for 7 minutes, then the game went down
                        // when the step was cleared): the last enemies are struck down, through the native aftermath.
                        // (As OpenWorldBattles counts them: its fighters, waiting men included -- picking by team missed
                        // the ones it was waiting on, run 20261017_194715.)
                        OpenWorldBattles battles = _world.GetMissionBehavior<OpenWorldBattles>();
                        var left = battles?.PlayerFightEnemies() ?? new List<Agent>();
                        foreach (string r in battles?.Report() ?? Enumerable.Empty<string>()) Record("  " + r);
                        Record($"  the fight drags on: {left.Count} enemies left, struck down by a cheat blow");
                        foreach (Agent a in left)
                        {
                            try { if (a.IsActive()) _world.KillAgentCheat(a); }
                            catch (Exception e) { Record($"  (a cheat blow failed: {e.GetType().Name})"); }
                        }
                    }
                    if (i == 300)
                    {
                        foreach (string r in _world.GetMissionBehavior<OpenWorldBattles>()?.Report() ?? Enumerable.Empty<string>()) Record("  still: " + r);
                    }
                    yield return 0.5f;
                }
                seen = new List<string>();
                foreach (float w in DriveEncounter(() => PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null && WorldRunning(), seen)) yield return w;
                foreach (string s in seen) Record("  " + s);
                for (int i = 0; i < 20 && LootPatches.LootSteps == steps0; i++) yield return 0.5f;
                Check(LootPatches.LootSteps > steps0, $"the encounter reached its loot step ({LootPatches.LootSteps - steps0}; with no items {LootPatches.EmptyLootSteps - empty0})");
                if (LootPatches.EmptyLootSteps > empty0 && allies > 0 && attempt == 0)
                {
                    Record($"  the player's loot share was empty: {allies} other parties fought on the player's side and took it (native's share by contribution); once more away from them");
                    continue;
                }
                break;
            }
            BattleSettings.Override("party_witnesses", witnesses0);
            Check(field.ItemsLaid > laid0 && !seen.Contains("loot screen"),
                  $"the native loot laid on the field, no loot screen: {field.ItemsLaid - laid0} items ({field.HorseItemsLaid} horse pieces on loose horses) over {field.Bodies.Count} bodies; " +
                  $"native screens kept {field.NativeScreensKept - kept0}; {field.LooseHorses.Count()} loose horses held");
            if (!field.FieldOpen) yield break;

            // A body searched, on foot (the player up again if knocked down in the fight).
            for (int i = 0; i < 60 && (_world.MainAgent == null || !_world.MainAgent.IsActive()); i++) yield return 0.5f;
            Agent me = _world.MainAgent;
            if (me == null || !me.IsActive()) { Fail("the player is not up after the fight"); yield break; }
            foreach (float w in MountTrace.Dismount(me, Record)) yield return w;   // (the real dismount: never a faded horse)
            LootField.Body body = field.Bodies.OrderBy(b => (b.At - me.Position).LengthSquared).FirstOrDefault();
            if (body != null)
            {
                me.TeleportToPosition(body.At + new Vec3(1f, 0f, 0.2f));
                yield return 1f;
                int before = body.Count, loot0 = Audio.ActionSounds.Of("loot");
                bool opened = field.Search(body);
                SoundCheck("searching a body rustles", Audio.ActionSounds.Of("loot") - loot0);
                yield return 2f;
                bool screen = Game.Current.GameStateManager.ActiveState is InventoryState;
                Check(opened && screen, $"a body searched: {before} items, the native loot screen on its share ({Game.Current.GameStateManager.ActiveState?.GetType().Name})");
                if (screen) InventoryScreenHelper.CloseScreen(false);
                yield return 2f;
                Check(body.Count == before || body.Count < before, $"what was not taken stays on the body ({body.Count} left)");
            }

            // A loose horse led to the herd (from the saddle: the prompt; on foot native mounting would take it).
            LootField.Horse loose = field.LooseHorses.OrderBy(h => (h.Agent.Position - me.Position).LengthSquared).FirstOrDefault();
            if (loose != null)
            {
                int caught0 = field.HorsesCaught, horses0 = MobileParty.MainParty.ItemRoster.Where(e => e.EquipmentElement.Item?.HasHorseComponent == true).Sum(e => e.Amount);
                bool carried = loose.Carried != null;
                me.TeleportToPosition(loose.Agent.Position + new Vec3(2f, 0f, 0.2f));
                yield return 1f;
                string prompt = InteractionHub.Instance?.Prompt(loose.Agent);
                Record($"  the prompt at a loose horse {(me.HasMount ? "from the saddle" : "on foot")}: {prompt ?? "none (on foot: native mounting)"}");
                field.Catch(loose, null, "led");
                yield return 1f;
                int horses1 = MobileParty.MainParty.ItemRoster.Where(e => e.EquipmentElement.Item?.HasHorseComponent == true).Sum(e => e.Amount);
                // (The men round up the other loose horses meanwhile: a second catch can land in the same second --
                // integration run 2026-10-18, a scout's catch 0.8 s after the led one. Each catch adds its horse.)
                int catches = field.HorsesCaught - caught0;
                Check(loose.Caught && catches >= 1 && horses1 >= horses0 + 1 && (carried || horses1 - horses0 == catches),
                      $"a loose horse led to the herd ({(carried ? "the loot's horse" : "its own: the loot had none left")}): party horses {horses0} -> {horses1}, {catches} caught in the second (the led one {loose.Caught})");
            }
            else Record("  no riderless horse on this field");

            // The men at work.
            int stripped0 = field.ItemsStripped, caughtBefore = field.HorsesCaught;
            yield return 40f;
            Check(field.ItemsStripped > stripped0 || field.Bodies.Count == 0, $"the men strip bodies: {field.ItemsStripped - stripped0} items in 40 s, {field.HorsesCaught - caughtBefore} horses rounded up; {field.ItemsOnField} items still on the field");

            // Leaving the field: the rest is brought in; the totals are native.
            me = _world.MainAgent;
            if (me == null || !me.IsActive()) { Fail("the world is gone before the player could leave the field (O2 20261115_230228: the NullReferenceException here)"); yield break; }
            me.TeleportToPosition(Ground(me.Position.AsVec2 + new Vec2(LootField.LeaveMetres + 150f, 0f)));
            for (int i = 0; i < 10 && field.FieldOpen; i++) yield return 1f;
            int gained = NonFood() - nonFood0;
            int expected = (field.ItemsLaidNonFood - laidNf0) + (field.ExtraItems - extra0);
            Check(!field.FieldOpen && field.ItemsOnField == 0, $"leaving the field: the rest brought in ({field.ItemsBroughtIn} items)");
            Check(gained == expected, $"the party gained {gained} non-food items: the native loot's {field.ItemsLaidNonFood - laidNf0} plus {field.ExtraItems - extra0} from horses the loot had none for (expected {expected})");
            GoHome();
        }

        /// <summary>The player 1.5 km from the friendly lords near (or east, with none near), on the ground: a fight there is his
        /// party's alone.</summary>
        private void AwayFromAllies()
        {
            Agent me = _world.MainAgent;
            if (me == null) return;
            Vec2 at = me.Position.AsVec2, push = Vec2.Zero;
            foreach (MobileParty p in MobileParty.All)
            {
                if (p == MobileParty.MainParty || !p.IsActive || !p.IsLordParty || p.MapFaction == null || p.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction)) continue;
                Vec2 d = at - LivingWorld.MapToScene(p.Position.ToVec2());
                float m = d.Length;
                if (m < 3000f && m > 1f) push += d.Normalized() * (3000f - m);
            }
            Vec2 dir = push.LengthSquared > 1f ? push.Normalized() : new Vec2(1f, 0f);
            me.TeleportToPosition(Ground(at + dir * 1500f));
            Record($"  moved 1.5 km {(push.LengthSquared > 1f ? "away from the friendly lords near" : "east (no friendly lord near)")}");
        }

        private static int NonFood() => MobileParty.MainParty.ItemRoster.Where(e => e.EquipmentElement.Item != null && !e.EquipmentElement.Item.IsFood).Sum(e => e.Amount);
    }
}
