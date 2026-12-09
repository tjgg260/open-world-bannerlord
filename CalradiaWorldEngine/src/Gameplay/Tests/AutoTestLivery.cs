using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Party;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:livery (R-102, troop_livery; a player's report 11-15: a lord's men "in some odd white/cream dull color with no icons or color
        /// on their shields"). The player's own men, then a Vlandian lord's party (Derthert's when he is out, else the nearest Vlandian
        /// lord's, else the nearest realm's lord) brought beside the player, walking in the world, then fought: every man with a shield
        /// has a banner on it (MissionWeapon.Banner, which native's spawn gives from AgentBuildData.Banner), and nobody wears the engine's
        /// unset colour (Agent.ClothingColor1 == uint.MaxValue, white). Two pictures in the module folder: livery_world.png (the lord's men
        /// in the world) and livery_fight.png (in the fight). Turns troop_livery on for itself and back; ends with the player at home and
        /// any war it declared made peace again. Not in "all".
        /// </summary>
        private IEnumerable<float> LiveryTest()
        {
            string livery = SwitchOverride("troop_livery", "1");
            string parley = SwitchOverride("society_parley", "0");
            // Men already in the world were spawned with the switch as the load had it (a combined run loads every new switch at 0, as
            // O2 20261115_230228 did: the player's old men, refilled away but still walking, fought in the unset white). Only men spawned
            // after this line are judged.
            _liveryBefore = new HashSet<Agent>(_world.Agents);
            PartyPresence.TestIgnoreView = true;
            try
            {
                foreach (float w in Guarded("the livery", 240f, LiverySteps())) yield return w;
            }
            finally
            {
                PartyPresence.TestIgnoreView = false;
                BattleSettings.Override("troop_livery", livery);
                BattleSettings.Override("society_parley", parley);
                FieldPlayerBack();
                GoHome();
            }
        }

        private HashSet<Agent> _liveryBefore = new HashSet<Agent>();

        /// <summary>The men spawned since the word turned troop_livery on; how many older ones were left out goes in the record.</summary>
        private List<Agent> SinceLivery(IEnumerable<Agent> men, string who)
        {
            var all = men.ToList();
            var fresh = all.Where(a => !_liveryBefore.Contains(a)).ToList();
            if (fresh.Count < all.Count) Record($"  ({all.Count - fresh.Count} of {who} were spawned before the word turned troop_livery on: left out)");
            return fresh;
        }

        private IEnumerable<float> LiverySteps()
        {
            // The player's men already walking were spawned before the switch went on (O5 20261116_060815: all 39 of them, so "0 men"
            // at both checks): sent off unseen first, so the party is shown again with men of this word's own.
            int sent = PartyPresence.Instance?.TestDismissPlayerMen() ?? 0;
            if (sent > 0) Record($"  ({sent} of the player's men in the world sent off unseen: the party shows again with men spawned under troop_livery=1)");
            yield return 1f;
            foreach (float w in FieldParty(30)) yield return w;
            List<Agent> mine = SinceLivery(PartyPresence.Instance?.PlayerMen ?? Enumerable.Empty<Agent>(), "the player's men");
            Check(mine.Count > 0 && LiveryOf(mine, out string mineWhy), $"the player's men: {LiveryText(mine)}");
            Record($"  {Livery.Report()}");

            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            Hero king = Kingdom.All.FirstOrDefault(k => k.StringId == "vlandia")?.Leader;
            bool Usable(MobileParty p) => p != null && p.IsActive && p.LeaderHero != null && p.MapEvent == null && p.CurrentSettlement == null && p.Army == null &&
                                          !p.IsCurrentlyAtSea && p.MapFaction is Kingdom && p.MapFaction != MobileParty.MainParty.MapFaction &&
                                          p.LeaderHero != Hero.MainHero && p.MemberRoster.TotalHealthyCount > 15;
            MobileParty lord = king?.PartyBelongedTo != null && king.PartyBelongedTo.LeaderHero == king && Usable(king.PartyBelongedTo) ? king.PartyBelongedTo : null;
            lord = lord ?? MobileParty.AllLordParties.Where(p => Usable(p) && p.MapFaction.StringId == "vlandia").OrderBy(p => (p.Position.ToVec2() - here).LengthSquared).FirstOrDefault();
            lord = lord ?? MobileParty.AllLordParties.Where(Usable).OrderBy(p => (p.Position.ToVec2() - here).LengthSquared).FirstOrDefault();
            if (lord == null) { Fail("  FAIL no lord's party"); yield break; }
            Record($"  the lord: {lord.Name} ({lord.LeaderHero?.Name}, {lord.MapFaction?.Name}; clan colours {lord.LeaderHero?.Clan?.Color:X8} / {lord.LeaderHero?.Clan?.Color2:X8}, " +
                   $"banner {(lord.Party.Banner != null ? "yes" : "NONE")})");
            IFaction faction = lord.MapFaction;
            bool declared = false;
            if (!faction.IsAtWarWith(MobileParty.MainParty.MapFaction))
            {
                DeclareWarAction.ApplyByDefault(MobileParty.MainParty.MapFaction, faction);
                declared = true;
            }
            lord.Position = new CampaignVec2(here + new Vec2(2f, 0f), true);
            lord.Ai.SetDoNotMakeNewDecisions(true);
            lord.SetMoveModeHold();
            try
            {
                foreach (float w in WaitWalking(lord, 10, 30)) yield return w;
                List<Agent> theirs = SinceLivery(PartyPresence.Instance?.MenOf(lord) ?? Enumerable.Empty<Agent>(), $"{lord.Name}'s men");
                Check(theirs.Count > 0 && LiveryOf(theirs, out string worldWhy), $"{lord.Name}'s men in the world: {LiveryText(theirs)}");
                // The realm's colours, not the clan's (O2 20261115_230228: Arthamund's clan colours are a cream, the report's look).
                int realm = theirs.Count(a => { try { return a.ClothingColor1 == faction.Color; } catch (Exception) { return false; } });
                Check(theirs.Count > 0 && realm == theirs.Count, $"{lord.Name}'s men in the realm's colours ({faction.Name}: {faction.Color:X8} / {faction.Color2:X8}): {realm} of {theirs.Count}");
                foreach (float w in LiveryShot(theirs, "livery_world")) yield return w;

                FieldStand();
                MeetHostile(lord);
                foreach (float w in WaitFight(60f)) yield return w;
                if (!OpenWorldCampaignContext.InPlayerFight) { Fail("  FAIL no fight"); yield break; }
                yield return 8f;
                List<Agent> fighting = SinceLivery(_world.Agents.Where(a => a.IsActive() && a.IsHuman && OfParty(a, lord.Party)), $"{lord.Name}'s men in the fight");
                Check(fighting.Count > 0 && LiveryOf(fighting, out string fightWhy), $"{lord.Name}'s men in the fight: {LiveryText(fighting)}");
                List<Agent> ours = SinceLivery(MyPartyMen(), "the player's men in the fight");
                Check(ours.Count > 0 && LiveryOf(ours, out string oursWhy), $"the player's men in the fight: {LiveryText(ours)}");
                foreach (float w in LiveryShot(fighting, "livery_fight")) yield return w;
                Record($"  {Livery.Report()}");
                foreach (float w in FieldFinish()) yield return w;
            }
            finally
            {
                if (declared && faction.IsAtWarWith(MobileParty.MainParty.MapFaction)) MakePeaceAction.Apply(MobileParty.MainParty.MapFaction, faction);
            }
        }

        private static bool OfParty(Agent a, PartyBase party)
        {
            try { return a.Origin?.BattleCombatant == (IBattleCombatant)party; }
            catch (Exception) { return false; }
        }

        /// <summary>Every shield carries a banner and nobody wears the unset (white) colour.</summary>
        private static bool LiveryOf(List<Agent> men, out string why)
        {
            Count(men, out int shields, out int bannered, out int white, out int coloured);
            why = $"{bannered}/{shields} shields with a banner, {white} in the unset white";
            return bannered == shields && white == 0 && coloured > 0;
        }

        private static string LiveryText(List<Agent> men)
        {
            Count(men, out int shields, out int bannered, out int white, out int coloured);
            uint c1 = 0, c2 = 0;
            Agent first = men.FirstOrDefault(a => a.IsActive());
            try { if (first != null) { c1 = first.ClothingColor1; c2 = first.ClothingColor2; } } catch (Exception) { }
            return $"{men.Count} men, {bannered} of {shields} shields with a banner, {coloured} in set colours, {white} in the unset white (first man {c1:X8} / {c2:X8})";
        }

        private static void Count(List<Agent> men, out int shields, out int bannered, out int white, out int coloured)
        {
            shields = bannered = white = coloured = 0;
            foreach (Agent a in men)
            {
                if (a == null || !a.IsActive()) continue;
                try
                {
                    if (a.ClothingColor1 == uint.MaxValue) white++; else coloured++;
                    for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++)
                    {
                        MissionWeapon w = a.Equipment[i];
                        if (w.IsEmpty || w.Item == null || w.Item.Type != ItemObject.ItemTypeEnum.Shield) continue;
                        shields++;
                        if (w.Banner != null) bannered++;
                    }
                }
                catch (Exception) { }
            }
        }

        /// <summary>The player turned to face the men's centre, then a picture into the module folder.</summary>
        private IEnumerable<float> LiveryShot(List<Agent> men, string name)
        {
            Agent me = _world.MainAgent;
            Vec2 centre = CentreOf(men);
            if (me != null && centre.IsValid)
            {
                Vec2 d = centre - me.Position.AsVec2;
                if (d.LengthSquared > 0.01f) me.LookDirection = new Vec3(d.Normalized(), -0.05f).NormalizedCopy();
            }
            yield return 1.5f;
            try
            {
                string file = System.IO.Path.Combine(ModulePaths.Own, name + ".png");
                TaleWorlds.Engine.Utilities.TakeScreenshotAsPng(file);
                Record($"  picture: {file} ({men.Count} men, centre {(centre.IsValid ? $"{(centre - (me?.Position.AsVec2 ?? centre)).Length:F0} m away" : "unknown")})");
            }
            catch (Exception e) { Record($"  picture {name} failed: {e.GetType().Name}: {e.Message}"); }
            yield return 1f;
        }
    }
}
