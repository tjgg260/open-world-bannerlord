using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Conversation;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Society;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        // ---------------------------------------------------------------- play:heraldry (WISHLIST_SOCIETY_WAR 10)

        /// <summary>A stranger lord described by colours, then by arms once learned, then by name once met; the focus
        /// text through the native provider; a lord's walkers in their clan's colours; colour names.</summary>
        private IEnumerable<float> HeraldryTest()
        {
            BattleSettings.SocietyForced = true;
            HeraldryLogic logic = HeraldryLogic.Instance;
            Check(logic != null && SocietyBehavior.Instance != null, $"heraldry logic {(logic != null ? "up" : "MISSING")}, society behaviour {(SocietyBehavior.Instance != null ? "up" : "MISSING")}");
            Check(HeraldryLogic.ColourName(0xFFC81E1Eu) == "red" && HeraldryLogic.ColourName(0xFFF0F0EBu) == "white" && HeraldryLogic.ColourName(0xFF2850BEu) == "blue",
                  $"colour names: {HeraldryLogic.ColourName(0xFFC81E1Eu)}, {HeraldryLogic.ColourName(0xFFF0F0EBu)}, {HeraldryLogic.ColourName(0xFF2850BEu)}");
            Agent me = _world.MainAgent;
            Hero stranger = Hero.AllAliveHeroes.Where(h => h.IsLord && !h.HasMet && h.Clan != null && h.Clan != Clan.PlayerClan && !h.Clan.IsBanditFaction && h.CharacterObject != null)
                .OrderByDescending(h => h.Clan.Renown).FirstOrDefault();
            if (stranger == null || me == null) { Fail("no lord the player has not met"); BattleSettings.SocietyForced = false; yield break; }
            SocietyBehavior.Instance.D.KnownClans.Remove(stranger.Clan.StringId);
            Agent a = SpawnInFront(stranger.CharacterObject, me, 2.5f);
            yield return 1f;
            string described = HeraldryLogic.NameFor(a).ToString();
            Check(!HeraldryLogic.Known(a) && !described.Contains(stranger.Name.ToString()) && (described.StartsWith("a lord") || described.StartsWith("a lady")),
                  $"{stranger.Name} of {stranger.Clan.Name}, never met: \"{described}\"");
            Mission.Current.FocusableObjectInformationProvider.GetInteractionTexts(me, a, true, out FocusableObjectInformation info);
            Check(info.IsActive && info.PrimaryInteractionText?.ToString() == described, $"the focus text (native provider): \"{info.PrimaryInteractionText}\"");
            logic.Learn(stranger.Clan, null);
            string learned = HeraldryLogic.NameFor(a).ToString();
            Check(learned.Contains(stranger.Clan.Name.ToString()), $"arms learned: \"{learned}\"");
            stranger.SetHasMet();
            Check(HeraldryLogic.Known(a) && HeraldryLogic.NameFor(a).ToString() == a.Name, $"met: \"{HeraldryLogic.NameFor(a)}\"");
            a.FadeOut(true, true);

            // A troop of a lord's party: "a <troop>, <clan>'s man" once the arms are known.
            CharacterObject troop = stranger.Culture?.BasicTroop;
            Agent soldier = troop != null ? SpawnInFront(troop, me, 3f) : null;
            yield return 0.5f;
            if (soldier != null)
            {
                Record($"  a {troop.Name} with no party: \"{HeraldryLogic.NameFor(soldier)}\"");
                soldier.FadeOut(true, true);
            }

            // A lord's party brought near: its men in the clan's colours.
            MobileParty lordParty = MobileParty.AllLordParties.Where(p => p.IsActive && p.LeaderHero != null && p.MapEvent == null && p.CurrentSettlement == null && p.Army == null && !p.IsCurrentlyAtSea
                                                                         && p.LeaderHero.Clan != null && p.LeaderHero.Clan.Color != p.MapFaction.Color && p.MapFaction != null && !p.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction)
                                                                         // (not on show yet: men shown before the switch was forced on keep their old clothes)
                                                                         && (Party.PartyPresence.Instance == null || !Party.PartyPresence.Instance.MenOf(p).Any()))
                .OrderBy(p => (p.Position.ToVec2() - MobileParty.MainParty.Position.ToVec2()).LengthSquared).FirstOrDefault();
            if (lordParty != null && Party.PartyPresence.Instance != null)
            {
                Vec2 here = MobileParty.MainParty.Position.ToVec2();
                lordParty.Position = new CampaignVec2(here + new Vec2(1.2f, 0f), true);   // 60 m off
                lordParty.Ai.SetDoNotMakeNewDecisions(true);
                lordParty.SetMoveModeHold();
                for (int i = 0; i < 20 && !Party.PartyPresence.Instance.MenOf(lordParty).Any(); i++) yield return 1f;
                var men = Party.PartyPresence.Instance.MenOf(lordParty).Take(10).ToList();
                Clan clan = lordParty.LeaderHero.Clan;
                int inClan = men.Count(m => m.ClothingColor1 == clan.Color);
                Check(men.Count > 0 && inClan == men.Count, $"{lordParty.Name}: {inClan} of {men.Count} men in {clan.Name}'s colours ({HeraldryLogic.ColourName(clan.Color)}/{HeraldryLogic.ColourName(clan.Color2)}, realm {HeraldryLogic.ColourName(lordParty.MapFaction.Color)})");
                lordParty.Ai.SetDoNotMakeNewDecisions(false);
            }
            else Record("  (no lord party of a clan with its own colours to bring near)");
            BattleSettings.SocietyForced = false;
            Check(WorldRunning(), "world running");
        }

        // ---------------------------------------------------------------- play:recognition (section 3)

        /// <summary>The recognition cues by distance; disguise by gear; a hostile town's gate, disguised (forced through,
        /// then forced seen through).</summary>
        private IEnumerable<float> RecognitionTest()
        {
            BattleSettings.SocietyForced = true;
            Agent me = _world.MainAgent;
            CharacterObject guardTroop = MobileParty.MainParty.CurrentSettlement?.Culture?.Guard ?? Hero.MainHero.Culture?.Guard;
            Hero met = Hero.AllAliveHeroes.FirstOrDefault(h => h.IsLord && h.CharacterObject != null && h.Clan != Clan.PlayerClan);
            if (me == null || met == null) { Fail("no player or no lord"); BattleSettings.SocietyForced = false; yield break; }
            met.SetHasMet();
            Agent near = SpawnInFront(met.CharacterObject, me, 1.5f);   // (inside the night range too: 3 m)
            Agent far = SpawnInFront(met.CharacterObject, me, 40f);
            yield return 1f;
            Recognition.Cues c1 = Recognition.Evaluate(near, me), c2 = Recognition.Evaluate(far, me);
            Record($"  a lord who has met you, 1.5 m: {c1}; 40 m: {c2}");
            Check(c1.Face > 0f && c2.Face == 0f && c1.Total > c2.Total, "the face counts close, not at 40 m");
            bool war = Recognition.WearsWarGear(me), disguised = Recognition.IsDisguised(me);
            Check(war ? !disguised : true, $"wearing war gear {war}, disguised {disguised}");
            near.FadeOut(true, true);
            far.FadeOut(true, true);

            // A town of a realm at war with the player: walk to its gate, refused; forced through in disguise.
            Kingdom foe = Kingdom.All.Where(k => !k.IsEliminated && k != MobileParty.MainParty.MapFaction && k.Settlements.Any(s => s.IsTown))
                .OrderBy(k => k.Settlements.Where(s => s.IsTown).Min(s => (s.Position.ToVec2() - MobileParty.MainParty.Position.ToVec2()).LengthSquared)).FirstOrDefault();
            bool declared = false;
            if (foe != null && !foe.IsAtWarWith(MobileParty.MainParty.MapFaction))
            {
                DeclareWarAction.ApplyByDefault(MobileParty.MainParty.MapFaction, foe);
                declared = true;
            }
            Settlement town = foe?.Settlements.Where(s => s.IsTown && !s.IsUnderSiege).OrderBy(s => (s.Position.ToVec2() - MobileParty.MainParty.Position.ToVec2()).LengthSquared).FirstOrDefault();
            NativeSettlementLoader loader = _world.GetMissionBehavior<NativeSettlementLoader>();
            Settlements.SettlementPresence presence = Settlements.SettlementPresence.Instance;
            LawLogic law = LawLogic.Instance;
            Vec2 centre = town != null && loader != null ? loader.Centre(town.StringId) : Vec2.Invalid;
            if (town == null || !centre.IsValid || presence == null || law == null)
            {
                Fail($"no hostile town to try ({town?.Name}, centre {centre.IsValid}, presence {presence != null}, law {law != null})");
            }
            else
            {
                // The gate's own roll (OnRefused, when the player wears no war gear) forced through: a failed roll here
                // would start an arrest that spoils the checks after it.
                int refused = presence.Refused;
                bool byGear = Recognition.IsDisguised(me);
                BattleSettings.SocietyForceDisguise = true;
                me.TeleportToPosition(Ground(centre));
                for (int i = 0; i < 20 && presence.Refused == refused && presence.Inside == null; i++) yield return 0.5f;
                Check(presence.Refused > refused && presence.Inside == null, $"{town.Name} ({foe.Name}, at war) refuses you at the gate: {presence.LastRefusal}");
                for (int i = 0; i < 4 && law.DisguisedIn == null; i++) yield return 0.5f;
                if (law.DisguisedIn == null) Record($"  (no gate roll: disguised by gear {byGear}) -- tried by hand: {law.TryDisguisedEntry(town, me)}");
                Check(law.DisguisedIn == town && Campaign.Current.IsMainHeroDisguised, $"in disguise: {law.LastGate}; walking in {law.DisguisedIn?.Name}, disguised {Campaign.Current.IsMainHeroDisguised}");
                yield return 3f;
                Check(law.HostileGuards == 0 && law.ArrestGuard == null, $"the guards let a disguised enemy be ({law.HostileGuards} hostile, arrest {(law.ArrestGuard != null ? "under way" : "none")})");
                me.TeleportToPosition(Ground(centre + new Vec2(600f, 0f)));
                for (int i = 0; i < 6 && law.DisguisedIn != null; i++) yield return 1f;
                Check(law.DisguisedIn == null && !Campaign.Current.IsMainHeroDisguised, $"600 m out: disguise over (disguised {Campaign.Current.IsMainHeroDisguised})");
                yield return 1f;
                // Seen through: back at the gate with the roll forced to fail.
                float crime0 = foe.MainHeroCrimeRating;
                BattleSettings.SocietyForceDisguise = false;
                refused = presence.Refused;
                me.TeleportToPosition(Ground(centre));
                for (int i = 0; i < 20 && presence.Refused == refused; i++) yield return 0.5f;
                yield return 1f;
                if (foe.MainHeroCrimeRating < crime0 + 9f) { law.TryDisguisedEntry(town, me); yield return 1f; }
                Check(foe.MainHeroCrimeRating >= crime0 + 9f, $"seen through: {law.LastGate}; crime {crime0:F0} -> {foe.MainHeroCrimeRating:F0}; a guard comes {law.ArrestGuard?.Name ?? "(none near)"}");
                BattleSettings.SocietyForceDisguise = null;
                ChangeCrimeRatingAction.Apply(foe, -foe.MainHeroCrimeRating, false);
                me.TeleportToPosition(Ground(centre + new Vec2(400f, 0f)));
                yield return 2f;
            }
            if (declared) MakePeaceAction.Apply(MobileParty.MainParty.MapFaction, foe);
            BattleSettings.SocietyForced = false;
            Check(WorldRunning(), "world running");
        }

        // ---------------------------------------------------------------- play:crime (section 4)

        /// <summary>A witnessed crime in a friendly town, an unwitnessed one, the arrest talk (pay the fine), contraband at
        /// the gate, an outlaw's bounty hunters riding out and disbanding.</summary>
        private IEnumerable<float> CrimeTest()
        {
            BattleSettings.SocietyForced = true;
            LawLogic law = LawLogic.Instance;
            Settlements.SettlementPresence presence = Settlements.SettlementPresence.Instance;
            NativeSettlementLoader loader = _world.GetMissionBehavior<NativeSettlementLoader>();
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            Settlement town = Settlement.All.Where(s => s.IsTown && !s.IsUnderSiege && s.MapFaction is Kingdom && !s.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction))
                .OrderBy(s => (s.Position.ToVec2() - here).LengthSquared).First();
            IFaction realm = town.MapFaction;
            Vec2 centre = loader != null ? loader.Centre(town.StringId) : Vec2.Invalid;
            Agent me = _world.MainAgent;
            if (law == null || presence == null || !centre.IsValid || me == null) { Fail($"law {law != null}, presence {presence != null}, centre {centre.IsValid}"); BattleSettings.SocietyForced = false; yield break; }
            ChangeCrimeRatingAction.Apply(realm, -realm.MainHeroCrimeRating, false);
            me.TeleportToPosition(Ground(centre));
            for (int i = 0; i < 20 && presence.Inside == null; i++) yield return 0.5f;
            Check(presence.Inside == town, $"in {town.Name} ({realm.Name})");
            me = _world.MainAgent;
            if (Campaign.Current.ConversationManager.IsConversationInProgress) { Record($"  (a talk on: {Campaign.Current.ConversationManager.OneToOneConversationCharacter?.Name} -- ended)"); EndConversationForcibly(); }

            // Unseen: a townsman alone with the player, everyone else far (the test moves the player clear first).
            CharacterObject townsman = town.Culture.Townsman;
            Agent victim = SpawnInFront(townsman, me, 1.5f);
            yield return 0.5f;
            Agent seen = law.Witness(victim.Position, victim);
            int unwitnessed = law.Unwitnessed, crimes = law.Crimes;
            bool counted = law.Crime(victim, false);
            Record($"  a blow on {victim.Name}: witness {seen?.Name ?? "none"} -- {(counted ? "a crime" : "unseen")}: {law.LastCrime}");
            // Seen: a second townsman watching.
            Agent witness = SpawnInFront(townsman, me, 4f, 1.5f);
            yield return 0.5f;
            float before = realm.MainHeroCrimeRating;
            bool crime = law.Crime(victim, true);
            // (+15; half for a man who fought back -- a townsman with a knife does since town fights: combined run 2026-10-20, +8.)
            Check(crime && realm.MainHeroCrimeRating >= before + 7f, $"a townsman knocked down before a witness: {law.LastCrime}");
            victim.FadeOut(true, true);
            witness.FadeOut(true, true);
            // (A man knocked down before a witness brings the guards down on the player since town fights (play:townfight):
            // stood down here for the arrest step.)
            if (law.InTownFight) { Record($"  the guards came for the player ({law.HostileGuards}) -- stood down for the next step"); law.StandDown("test"); }

            // Wanted (Moderate): a guard who knows the player comes to arrest them; the fine is paid.
            ChangeCrimeRatingAction.Apply(realm, 40f - realm.MainHeroCrimeRating, false);
            Agent guard = SpawnInFront(town.Culture.Guard, me, 6f);
            Record($"  {guard?.Name}: occupation {(guard?.Character as CharacterObject)?.Occupation}, counted a guard {LawLogic.IsGuard(guard)}");
            if (guard != null && law.ArrestGuard == null) law.StartArrest(guard, town, LawLogic.Reason.Crime);
            ConversationManager cm = Campaign.Current.ConversationManager;
            for (int i = 0; i < 30 && !cm.IsConversationInProgress; i++) yield return 1f;
            Check(cm.IsConversationInProgress && cm.OneToOneConversationAgent == guard, $"the guard reaches the player and speaks (fine {law.Fine})");
            if (cm.IsConversationInProgress)
            {
                cm.ContinueConversation();
                yield return 0.7f;
                List<ConversationSentenceOption> options = cm.CurOptions ?? new List<ConversationSentenceOption>();
                Record($"  [arrest] options: {string.Join(" | ", options.Select(o => $"{o.Id}: {o.Text}"))}");
                int pay = options.FindIndex(o => o.Id == "cwe_arrest_pay");
                Check(pay >= 0 && options.Any(o => o.Id == "cwe_arrest_surrender") && options.Any(o => o.Id == "cwe_arrest_resist"), "the arrest's choices: pay, yield, resist");
                if (pay >= 0)
                {
                    GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, law.Fine + 100, true);
                    cm.DoOption(pay);
                    yield return 0.7f;
                }
                foreach (float w in DriveConversation("arrest")) yield return w;
                yield return 1.5f;
                Check(law.LastOutcome == LawLogic.Outcome.Pay && realm.MainHeroCrimeRating < 30f, $"fine paid: outcome {law.LastOutcome}, crime now {realm.MainHeroCrimeRating:F0}");
            }
            if (Campaign.Current.ConversationManager.IsConversationInProgress) { Record($"  (a talk on: {Campaign.Current.ConversationManager.OneToOneConversationCharacter?.Name} -- ended)"); EndConversationForcibly(); }   // (faded mid-talk, the conversation camera threw and the game died: combined run 2026-10-20)
            guard?.FadeOut(true, true);

            // Contraband: war gear in bulk into a town of a realm at war.
            Settlement warTown = Settlement.All.FirstOrDefault(s => s.IsTown && s.MapFaction is Kingdom k && k != MobileParty.MainParty.MapFaction && Kingdom.All.Any(o => o != k && k.IsAtWarWith(o)));
            ItemObject sword = TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObjectTypeList<ItemObject>().FirstOrDefault(i => i.ItemType == ItemObject.ItemTypeEnum.OneHandedWeapon && !i.NotMerchandise);
            if (warTown != null && sword != null)
            {
                MobileParty.MainParty.ItemRoster.AddToCounts(sword, 15);
                BattleSettings.SocietyForceSearch = true;
                float c0 = warTown.MapFaction.MainHeroCrimeRating;
                bool found = law.SearchAtGate(warTown);
                int left = MobileParty.MainParty.ItemRoster.GetItemNumber(sword);
                Check(found && left < 15 && warTown.MapFaction.MainHeroCrimeRating > c0, $"contraband: {law.LastGate}; {left} of 15 swords left (the excess over ten is taken)");
                BattleSettings.SocietyForceSearch = false;
                ChangeCrimeRatingAction.Apply(warTown.MapFaction, -warTown.MapFaction.MainHeroCrimeRating, false);
            }
            else Record("  (no town of a realm at war to search at)");

            // Outlaw: Severe crime -- bounty hunters ride out; the crime cleared -- they disband.
            SocietyBehavior sb = SocietyBehavior.Instance;
            if (realm is Kingdom kingdom && sb != null)
            {
                ChangeCrimeRatingAction.Apply(kingdom, 80f - kingdom.MainHeroCrimeRating, false);
                sb.D.Bounties.Remove(kingdom.StringId);
                int spawned = Bounties.Spawned;
                Bounties.DailyTick(sb);
                sb.D.Bounties.TryGetValue(kingdom.StringId, out SocietyBehavior.Bounty b);
                MobileParty hunters = Bounties.Find(b?.HunterParty);
                Check(b != null && b.Gold > 0 && Bounties.Spawned == spawned + 1 && hunters != null,
                      $"outlawed in {kingdom.Name}: bounty {b?.Gold}; {Bounties.LastEvent}; hunters {hunters?.Name} ({hunters?.MemberRoster.TotalManCount} men, {hunters?.MapFaction?.Name})");
                Bounties.HourlyTick(sb);
                Record($"  the hunters head for {hunters?.TargetPosition.ToVec2()} ({hunters?.ShortTermBehavior}), the player at {MobileParty.MainParty.Position.ToVec2()}");
                ChangeCrimeRatingAction.Apply(kingdom, -kingdom.MainHeroCrimeRating, false);
                Bounties.DailyTick(sb);
                Check(!sb.D.Bounties.ContainsKey(kingdom.StringId) && Bounties.Find(b?.HunterParty) == null, $"crime cleared: {Bounties.LastEvent}");
            }
            if (Campaign.Current.ConversationManager.IsConversationInProgress) { Record($"  (a talk on: {Campaign.Current.ConversationManager.OneToOneConversationCharacter?.Name} -- ended)"); EndConversationForcibly(); }
            presence.Leave();
            ChangeCrimeRatingAction.Apply(realm, -realm.MainHeroCrimeRating, false);
            BattleSettings.SocietyForced = false;
            yield return 1f;
            Check(WorldRunning(), "world running");
        }

        // ---------------------------------------------------------------- play:townfight (user, 2026-10-19)

        /// <summary>Attacking someone in a town starts a fight: a townsman struck runs and a guard who saw it comes to arrest;
        /// a guard struck brings the guards down on the player (crime up); 200 m off they stand down (escaped). Again, and the
        /// player puts their weapons away beside a guard: the arrest talk, yield, native judgement.</summary>
        private IEnumerable<float> TownFightTest()
        {
            BattleSettings.Override("town_fights", "1");
            LawLogic law = LawLogic.Instance;
            Settlements.SettlementPresence presence = Settlements.SettlementPresence.Instance;
            NativeSettlementLoader loader = _world.GetMissionBehavior<NativeSettlementLoader>();
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            Settlement town = Settlement.All.Where(s => s.IsTown && !s.IsUnderSiege && s.MapFaction is Kingdom && !s.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction))
                .OrderBy(s => (s.Position.ToVec2() - here).LengthSquared).First();
            IFaction realm = town.MapFaction;
            Vec2 centre = loader != null ? loader.Centre(town.StringId) : Vec2.Invalid;
            Agent me = _world.MainAgent;
            if (law == null || presence == null || !centre.IsValid || me == null) { Fail($"law {law != null}, presence {presence != null}, centre {centre.IsValid}"); yield break; }
            ChangeCrimeRatingAction.Apply(realm, -realm.MainHeroCrimeRating, false);
            me.TeleportToPosition(Ground(centre));
            for (int i = 0; i < 20 && presence.Inside == null; i++) yield return 0.5f;
            Check(presence.Inside == town, $"in {town.Name} ({realm.Name})");
            me = _world.MainAgent;
            if (Campaign.Current.ConversationManager.IsConversationInProgress) { Record($"  (a talk on: {Campaign.Current.ConversationManager.OneToOneConversationCharacter?.Name} -- ended)"); EndConversationForcibly(); }
            me.SetMortalityState(Agent.MortalityState.Invulnerable);   // (the guards' blows land, the test goes on)
            me.WieldInitialWeapons();   // (weapons in hand: put away, they are the yield -- step 4)
            Agent Armed(CharacterObject c, float distance, float side)
            {
                Vec2 fwd = me.LookDirection.AsVec2.LengthSquared > 0.01f ? me.LookDirection.AsVec2.Normalized() : new Vec2(0f, 1f);
                Vec2 p = me.Position.AsVec2 + fwd * distance + fwd.RightVec() * side;
                Vec3 at = new Vec3(p.x, p.y, Math.Max(me.Position.z, _world.Scene.GetTerrainHeight(p, true)));
                Vec2 dir = -fwd;
                return _world.SpawnAgent(new AgentBuildData(c).TroopOrigin(new TaleWorlds.CampaignSystem.AgentOrigins.SimpleAgentOrigin(c)).InitialPosition(in at).InitialDirection(in dir)
                    .NoHorses(true).CivilianEquipment(false).Controller(AgentControllerType.AI));
            }

            // 1. A townsman struck before a guard: he runs, the crime is counted, the guard comes to arrest.
            Agent townsman = SpawnInFront(town.Culture.Townsman, me, 1.5f);
            // (Some townsmen carry a knife by their equipment roll -- Seonon's do -- and fight back, as designed: the guards
            // then turn on the player and there is no arrest. This step is the unarmed man, who runs.)
            int knives = 0;
            for (EquipmentIndex w = EquipmentIndex.WeaponItemBeginSlot; w < EquipmentIndex.ExtraWeaponSlot; w++)
            {
                if (townsman.Equipment[w].IsEmpty) continue;
                townsman.RemoveEquippedWeapon(w);
                knives++;
            }
            if (knives > 0) Record($"  (the townsman carried {knives} weapon(s); put away so that he runs)");
            // (3 m ahead, 2 m aside: after another word the player may stand facing a wall or a corner, and a guard 6 m along the look direction did not see the strike: "a guard comes to arrest the player ()", 15-11 O1/world-statics runs)
            Agent guard = Armed(town.Culture.Guard, 3f, 2f);
            yield return 0.5f;
            float c0 = realm.MainHeroCrimeRating;
            int fled = law.Fled;
            bool crime = law.Crime(townsman, false);
            yield return 1f;
            Check(crime && realm.MainHeroCrimeRating > c0, $"a townsman struck before a guard: {law.LastCrime}");
            // (He gets clear in his own time: read at 1 s he stood 1.9 m off in run 20261113_004405 and over 2 m in _004930.)
            for (int i = 0; i < 6 && townsman.IsActive() && (townsman.Position - me.Position).Length <= 2f; i++) yield return 0.5f;
            Check(law.Fled > fled && townsman.IsActive() && (townsman.Position - me.Position).Length > 2f, $"he runs ({law.Fled - fled} fled; {(townsman.Position - me.Position).Length:F1} m off)");
            Check(law.ArrestGuard != null && !law.InTownFight, $"a guard comes to arrest the player ({law.ArrestGuard?.Name}); no fight yet");

            // 2. Then the guard is struck: the guards come at the player.
            Agent struck = law.ArrestGuard ?? guard;
            Agent second = Armed(town.Culture.Guard, 10f, -3f);
            yield return 0.5f;
            float c1 = realm.MainHeroCrimeRating;
            int started = law.FightsStarted;
            law.Crime(struck, false);
            yield return 1f;
            Check(law.InTownFight && law.FightsStarted == started + 1 && struck.IsEnemyOf(me) && law.HostileGuards >= 2,
                  $"a guard struck: the guards attack ({law.HostileGuards} on the player, {struck.Name} an enemy {struck.IsEnemyOf(me)})");
            Check(realm.MainHeroCrimeRating >= c1 + 4f, $"crime with {realm.Name}: {c1:F0} -> {realm.MainHeroCrimeRating:F0}");
            float d0 = (second.Position - me.Position).Length;
            for (int i = 0; i < 8 && (second.Position - me.Position).Length > 2.5f; i++) yield return 0.5f;
            Check((second.Position - me.Position).Length < d0 - 2f || (second.Position - me.Position).Length < 2.5f,
                  $"a guard closes in ({d0:F1} -> {(second.Position - me.Position).Length:F1} m)");

            // 3. Escaped: out of their reach, they stand down -- and remember (the crime stays).
            int escapes = law.Escapes;
            Vec2 gateward = (me.Position.AsVec2 - centre).LengthSquared > 1f ? (me.Position.AsVec2 - centre).Normalized() : new Vec2(1f, 0f);
            me.TeleportToPosition(Ground(centre + gateward * 260f));
            for (int i = 0; i < 10 && law.InTownFight; i++) yield return 0.5f;
            Check(!law.InTownFight && law.Escapes == escapes + 1 && !second.IsEnemyOf(me), $"escaped: {law.LastFightEnd}; the guard back on his side ({!second.IsEnemyOf(me)})");
            Check(realm.MainHeroCrimeRating >= c1 + 4f, $"the crime stays ({realm.MainHeroCrimeRating:F0})");

            // 4. Again, and the player yields: weapons away beside a guard -- the arrest talk; yield; native judgement.
            me.TeleportToPosition(Ground(second.Position.AsVec2 + (centre - second.Position.AsVec2).Normalized() * 2f));
            for (int i = 0; i < 20 && presence.Inside != town; i++) yield return 0.5f;
            yield return 1f;
            law.Crime(second, false);
            yield return 1f;
            Check(law.InTownFight, $"the fight again ({law.HostileGuards} on the player)");
            me.TryToSheathWeaponInHand(Agent.HandIndex.MainHand, Agent.WeaponWieldActionType.Instant);
            me.TryToSheathWeaponInHand(Agent.HandIndex.OffHand, Agent.WeaponWieldActionType.Instant);
            int yields = law.Yields;
            ConversationManager cm = Campaign.Current.ConversationManager;
            for (int i = 0; i < 30 && !cm.IsConversationInProgress; i++) yield return 0.5f;
            Check(law.Yields == yields + 1 && !law.InTownFight && cm.IsConversationInProgress && cm.OneToOneConversationAgent == law.ArrestGuard,
                  $"weapons away beside a guard: the guards hold and he speaks (yields {law.Yields - yields}, talking {cm.IsConversationInProgress})");
            if (cm.IsConversationInProgress)
            {
                cm.ContinueConversation();
                yield return 0.7f;
                List<ConversationSentenceOption> options = cm.CurOptions ?? new List<ConversationSentenceOption>();
                Record($"  [arrest] options: {string.Join(" | ", options.Select(o => $"{o.Id}: {o.Text}"))}");
                int yieldAt = options.FindIndex(o => o.Id == "cwe_arrest_surrender");
                if (yieldAt >= 0) { cm.DoOption(yieldAt); yield return 0.7f; }
                foreach (float w in DriveConversation("arrest")) yield return w;
                yield return 1.5f;
                string menu = Campaign.Current.CurrentMenuContext?.GameMenu?.StringId;
                // (Below Moderate crime native has no judgement to hold -- every option of town_inside_criminal needs it, and the menu
                // had no way out: a petty fine to the magistrate settles it and clears the crime. Moderate or worse: the native menu.)
                bool petty = menu != "town_inside_criminal" && realm.MainHeroCrimeRating < 1f;
                Check(law.LastOutcome == LawLogic.Outcome.Surrender && (menu == "town_inside_criminal" || Hero.MainHero.IsPrisoner || petty),
                      $"yielded: outcome {law.LastOutcome}; native judgement menu {menu ?? "none"}, prisoner {Hero.MainHero.IsPrisoner}, petty fine {petty}");
                if (menu == "town_inside_criminal")
                {
                    // The native judgement: pay (or the punishment).
                    GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, 5000, true);
                    var mc = Campaign.Current.CurrentMenuContext;
                    int n = Campaign.Current.GameMenuManager.GetVirtualMenuOptionAmount(mc);
                    var ids = Enumerable.Range(0, n).Select(k => Campaign.Current.GameMenuManager.GetVirtualGameMenuOption(mc, k).IdString).ToList();
                    Record($"  [judgement] options: {string.Join(", ", ids)}");
                    int pick = new[] { "criminal_inside_menu_pay_by_money", "criminal_inside_menu_pay_by_punishment", "criminal_inside_menu_ignore_charges" }.Select(id => ids.IndexOf(id)).FirstOrDefault(k => k >= 0);
                    mc.InvokeConsequence(pick);
                    yield return 2f;
                    Record($"  judged: menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}, crime {realm.MainHeroCrimeRating:F0}");
                }
            }
            if (Campaign.Current.ConversationManager.IsConversationInProgress) { Record($"  (a talk on: {Campaign.Current.ConversationManager.OneToOneConversationCharacter?.Name} -- ended)"); EndConversationForcibly(); }   // (never fade a talk's partner)
            foreach (Agent a in new[] { townsman, guard, second }) if (a != null && a.IsActive()) a.FadeOut(true, true);
            if (_world.MainAgent != null) _world.MainAgent.SetMortalityState(Agent.MortalityState.Mortal);
            if (Hero.MainHero.IsPrisoner) EndCaptivityAction.ApplyByReleasedByChoice(Hero.MainHero);
            ChangeCrimeRatingAction.Apply(realm, -realm.MainHeroCrimeRating, false);
            yield return 1f;
            Check(WorldRunning(), "world running");
        }

        // ---------------------------------------------------------------- play:parley (section 6)

        /// <summary>A lord's host at war meets the player: the stand-off holds the fight; the ride-out talk offers the
        /// parley's terms; a binding single combat won sends the enemy away; a second lord yields (forced).</summary>
        private IEnumerable<float> ParleyTest()
        {
            BattleSettings.SocietyForced = true;
            Parley parley = Parley.Instance;
            Check(parley != null, $"parley logic {(parley != null ? "up" : "MISSING")}");
            if (parley == null) { BattleSettings.SocietyForced = false; yield break; }
            OpenWorldConversations.ForceSkipHostileMeetings = true;   // straight from the encounter to the battle's start (the native meeting talk is its own test)
            var declared = new List<IFaction>();
            foreach (bool surrender in new[] { false, true })
            {
                Vec2 here = MobileParty.MainParty.Position.ToVec2();
                MobileParty lord = MobileParty.AllLordParties
                    .Where(p => p.IsActive && p.LeaderHero != null && p.MapEvent == null && p.CurrentSettlement == null && p.Army == null && !p.IsCurrentlyAtSea && p.MapFaction is Kingdom
                                && p.MapFaction != MobileParty.MainParty.MapFaction && p.LeaderHero != Hero.MainHero && p.MemberRoster.TotalHealthyCount > 5)
                    .OrderBy(p => (p.Position.ToVec2() - here).LengthSquared).FirstOrDefault();
                if (lord == null) { Fail("no lord party to meet"); break; }
                if (!lord.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction))
                {
                    DeclareWarAction.ApplyByDefault(MobileParty.MainParty.MapFaction, lord.MapFaction);
                    declared.Add(lord.MapFaction);
                }
                lord.Position = new CampaignVec2(here + new Vec2(2f, 0f), true);   // 100 m off
                lord.Ai.SetDoNotMakeNewDecisions(true);
                lord.SetMoveModeHold();
                yield return 3f;
                int standOffs = parley.StandOffs;
                EncounterManager.StartPartyEncounter(lord.Party, PartyBase.MainParty);
                for (int i = 0; i < 20 && parley.StandOffs == standOffs; i++) yield return 0.5f;
                Check(parley.StandOffs == standOffs + 1 && parley.Now == Parley.Phase.Standing && !OpenWorldCampaignContext.InPlayerFight,
                      $"{lord.Name} meets the player: {parley.LastEvent}; phase {parley.Now}, fighting {OpenWorldCampaignContext.InPlayerFight}");
                yield return 4f;
                Check(!OpenWorldCampaignContext.InPlayerFight && parley.Now == Parley.Phase.Standing, $"4 s on, both hosts still hold (phase {parley.Now})");
                Agent leader = parley.LeaderAgent;
                Agent me = _world.MainAgent;
                if (leader == null || me == null) { Fail("no leader agent to talk to"); break; }
                me.TeleportToPosition(Ground(leader.Position.AsVec2 + (me.Position.AsVec2 - leader.Position.AsVec2).Normalized() * 2.5f));
                yield return 1f;
                if (surrender) BattleSettings.SocietyForceSurrender = true; else BattleSettings.SocietyForceDuel = true;
                bool talking = OpenWorldConversations.Instance.StartTalk(leader);
                ConversationManager cm = Campaign.Current.ConversationManager;
                yield return 1f;
                if (cm.IsConversationInProgress) { cm.ContinueConversation(); yield return 0.7f; }
                List<ConversationSentenceOption> options = cm.CurOptions ?? new List<ConversationSentenceOption>();
                Record($"  [parley] options: {string.Join(" | ", options.Select(o => $"{o.Id}: {o.Text}"))}");
                Check(talking && options.Any(o => o.Id == "cwe_parley_yield") && options.Any(o => o.Id == "cwe_parley_duel") && options.Any(o => o.Id == "cwe_parley_end"),
                      "the parley's terms offered: yield, single combat, nothing more");
                int pick = options.FindIndex(o => o.Id == (surrender ? "cwe_parley_yield" : "cwe_parley_duel"));
                if (pick >= 0) { cm.DoOption(pick); yield return 0.7f; }
                for (int s = 0; s < 6 && cm.IsConversationInProgress; s++) { if ((cm.CurOptions?.Count ?? 0) == 0) cm.ContinueConversation(); else cm.DoOption(cm.CurOptions.Count - 1); yield return 0.7f; }
                yield return 1.5f;
                if (!surrender)
                {
                    Check(parley.Now == Parley.Phase.Riding || parley.Now == Parley.Phase.Duel, $"single combat agreed: phase {parley.Now}");
                    parley.StartDuel(_world.MainAgent);
                    yield return 1f;
                    Check(parley.Now == Parley.Phase.Duel && leader.Team != null && leader.Team.IsEnemyOf(_world.MainAgent.Team), $"the bout: {parley.LastEvent}, the champion on {leader.Team?.Side}");
                    yield return 3f;
                    parley.EndDuel(_world.MainAgent);
                    yield return 2f;
                    Check(parley.Outcome == Parley.Result.EnemyWithdraws && PlayerEncounter.Current == null && !OpenWorldCampaignContext.InPlayerFight,
                          $"the bout won: {parley.LastEvent}; encounter {(PlayerEncounter.Current != null ? "OPEN" : "closed")}");
                }
                else
                {
                    var seen = new List<string>();
                    foreach (float w in DriveEncounter(() => PlayerEncounter.Current == null, seen)) yield return w;
                    Record($"  after the yield: {string.Join("; ", seen)}");
                    Check(parley.Outcome == Parley.Result.Surrender && (!lord.IsActive || lord.MemberRoster.TotalHealthyCount == 0) && PlayerEncounter.Current == null,
                          $"{parley.LastEvent}; {lord.Name} {(lord.IsActive ? $"still has {lord.MemberRoster.TotalHealthyCount} men" : "is gone")}; leader {(lord.LeaderHero?.IsPrisoner == true ? "a prisoner" : "free")}");
                }
                BattleSettings.SocietyForceDuel = BattleSettings.SocietyForceSurrender = false;
                if (lord.IsActive) lord.Ai.SetDoNotMakeNewDecisions(false);
                yield return 3f;
            }
            foreach (IFaction f in declared) if (f.IsAtWarWith(MobileParty.MainParty.MapFaction)) MakePeaceAction.Apply(MobileParty.MainParty.MapFaction, f);
            OpenWorldConversations.ForceSkipHostileMeetings = false;
            BattleSettings.SocietyForced = false;
            Check(WorldRunning(), "world running");
        }
    }
}
