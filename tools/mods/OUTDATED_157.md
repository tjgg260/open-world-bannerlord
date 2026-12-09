# Mods in the batch lists that name game members 1.5.7 does not have

From ModScan's scan (Cecil, read-only: no mod DLL is loaded) by `cwe_master_tools\missref_by_mod.py`, 2026-12-07. A module is listed
when every one of its own DLLs names at least one TaleWorlds / SandBox / StoryMode / NavalDLC member that the installed game lacks: it
throws MissingMethod / MissingField when that code runs. Not all of them stop a start-up; each is a candidate for a 1.5.7 port.

Already taken out of the lists after stopping a batch run: InterestingClans (clan data, not a missing member), AutoBattleFormation
(Mission.get_Agents, run 20261207_133044), RMS (Formation.GetUnderAttackTypeOfUnits, run 20261207_164357), and with RMS the two other
mods that name the same method, gfrontsMoreBattleShouts and WarCryWarHornOrderHorns.

```
21 listed modules have no DLL clean of missing game members (of 234 listed modules with a scanned DLL)
AgricultureEstate  [AgricultureEstate.dll: 1 missing]  TaleWorlds.CampaignSystem.Party.MobileParty::SetMoveRaidSettlement(TaleWorlds.Campaig  <- AgricultureEstate.AgricultureEstateBehavior.StartSlaveR
ArrangeMarriageForFamily  [ArrangeMarriageForFamily.dll: 1 missing]  TaleWorlds.CampaignSystem.CharacterDevelopment.HeroDeveloper::InitializeHeroDeveloper  <- ArrangeMarriageForFamily.ArrangeMarriageForFamilyBehavi
Bodyguards  [Bodyguards.dll: 1 missing]  TaleWorlds.MountAndBlade.Agent TaleWorlds.MountAndBlade.Mission::SpawnAgent(TaleWorld  <- Bodyguards.BattleBodyguardsMissionBehavior.A | Bodyguar
Carrier  [Carrier.dll: 14 missing]  TaleWorlds.Engine.Scene::RayCastForClosestEntityOrTerrain(TaleWorlds.Library.Vec3,Tal  <- Carrier.Behavior.CarrierMissionController.IsAgentStandi
ClanManager  [ClanManager.dll: 1 missing]  TaleWorlds.CampaignSystem.CharacterDevelopment.HeroDeveloper::InitializeHeroDeveloper  <- ClanManager.Actions.CreateHeroAction.ApplyInternal
DestroyKingdom  [DestroyKingdom.dll: 3 missing]  TaleWorlds.CampaignSystem.GameComponents.DefaultExecutionRelationModel::GetRelationCh  <- DestroyKingdom.Model.AnnexedKingdomRebelsExecutionRelat
DynastyAndIntrigue  [HouseUnion.dll: 2 missing]  TaleWorlds.CampaignSystem.Kingdom::InitializeKingdom(TaleWorlds.Localization.TextObje  <- HouseUnion.Behaviors.InternalConflictCampaignBehavior.S
FamilyControl  [FamilyControl.dll: 1 missing]  TaleWorlds.CampaignSystem.CharacterDevelopment.HeroDeveloper::InitializeHeroDeveloper  <- FamilyControl.FamilyEvents.Adopt
FightingTogetherRelationship  [FightingTogetherRelationship.dll: 4 missing]  TaleWorlds.CampaignSystem.MapEvents.MapEventSide::Casualties  <- FightingTogetherRelationship.FTRCore.CalculateRelation 
HideoutPlus  [HideoutPlus.dll: 18 missing]  TaleWorlds.CampaignSystem.Settlements.Hideout::get_IsSpotted()  <- HideoutPlus.CampaingBehaviors.PartyBehavior.CheckHideou
KingdomDestruction  [KingdomDestruction.dll: 1 missing]  TaleWorlds.CampaignSystem.Actions.ChangeKingdomAction::ApplyByJoinToKingdom(TaleWorld  <- KingdomDestruction.KingdomDestructionBehavior.Conversat
LivingWanderers  [LivingWanderers.dll: 4 missing]  TaleWorlds.CampaignSystem.ComponentInterfaces.PartyHealingModel::GetHeroesEffectedHea  <- LivingWanderers.Modules.LWPartyHealingModel.GetHeroesEf
LordOfDuels  [LordOfDuels.dll: 1 missing]  TaleWorlds.Core.ViewModelCollection.Information.TooltipProperty::.ctor(System.String,  <- LordOfDuels.DuelMenuVM.BuildOddsTooltip
MolochsDuels  [MolochsDuels.dll: 27 missing]  TaleWorlds.Core.MissionInitializerRecord::DamageToPlayerMultiplier  <- MolochsDuels.DuelMissions.CreateDuelMissionInitializerR
MoreArenaEvents  [MoreArenaEvents.dll: 1 missing]  TaleWorlds.MountAndBlade.Agent TaleWorlds.MountAndBlade.Mission::SpawnAgent(TaleWorld  <- MoreArenaEvents.PracticeFightPatches.SpawnPartyHeroAsAl
NoMoreClones  [NoMoreClones.dll: 4 missing]  TaleWorlds.Core.BasicCultureObject TaleWorlds.Core.MBEquipmentRoster::EquipmentCultur  <- NoMoreClones.EquipmentLoadoutHealthChecker/<>c__Display
Promoted  [Promoted.dll: 1 missing]  TaleWorlds.CampaignSystem.CharacterDevelopment.HeroDeveloper::InitializeHeroDeveloper  <- Promoted.PromotedSubModule.DoPromotion
ScatterAroundExpanded  [ScatterAroundExpanded.dll: 1 missing]  TaleWorlds.MountAndBlade.Agent::get_LastRangedAttackTime()  <- ScatterAroundExpanded.Scripts.StrategicAreaThrowable.Ge
Shields_TheyBlockThings  [Shields_TheyBlockThings.dll: 1 missing]  TaleWorlds.MountAndBlade.MissionBehavior::OnRegisterBlow(TaleWorlds.MountAndBlade.Age  <- Shields_TheyBlockThings.Patches.ShieldHitPatch.Register
SmallTalk  [SmallTalk.dll: 6 missing]  SandBox.Missions.MissionLogics.MissionFightHandler::EndFight()  <- SmallTalk.BrawlHandler.EndFight
WarSailsBannerSails  [WarSailsBannerSails.dll: 1 missing]  TaleWorlds.Core.Banner Helpers.ShipHelper::GetShipBanner(TaleWorlds.Core.IShipOrigin,  <- WarSailsBannerSails.BannerSailPatches/<>c__DisplayClass
```

## Out of the lists for another reason

- **RandomEvents** (folder `Modules\1410`): its DLL reads a `RunawaySon` section that its own `RandomEvents_EventConfiguration.ini`
  (56 sections, same date as the DLL) does not have, so `Convert.ToInt32("")` throws in `PopulateEventQueue` a few seconds into the
  campaign (batch 2, run 20261207_170849, after `PASS harmony`). The install is inconsistent on its own: reinstall or update it.
- **ArtemsLivelyAnimations** stays in, with **ArtemCore** now loaded before it (its DLL needs ArtemCore.dll; its SubModule.xml does
  not say so; run 20261207_165644).

## 12-08: all 21 are out of batches 3-5

HideoutPlus stopped batch 3 at start-up (run 20261208_211155: Harmony "Undefined target method" for `GetPlayerMaximumTroopCountForHideoutMissionPatch`), DestroyKingdom before it (a load-error dialog). Rather than find the rest one run at a time, every module listed above is out of batches 3-5 and is a 1.5.7 port candidate. No kept module names one of them as a dependency.

Also out, 12-08 (found by module id, not folder name: cwe_master_tools\missref_by_id.py; the first scan matched folders and missed them): RebellionsAndDemographics (folder Machination; stopped batch 3, run 20261208_211914, MissingMethod MobileParty.HasPerk), KingdomPoliticsExpanded, Leveling_rebalance, PerformanceOptimizer, VassalBarons. ArtemCore names 2 missing members but starts (batches 1-2) and stays in.

- **Titles**: ships its own GUI/Prefabs/PartyNameplateItem.xml from before 1.5.7; it lacks the game's new blood-feud and ship-banner widgets, so PartyNameplateWidget.OnUpdate throws a null reference on the first map frame of a new game (batch 3, run 20261208_213734). Out of batches 3-5; the port is to merge the game's new widgets into its prefab.
- **RandomBodies**: needs the module PrystBase (v1.3.0), which is not installed. Out of batches 4-5 until the user installs PrystBase (batch 4 died 4 s after start with no log, run 20261208_220215; cause not proven to be this).

## 12-08 results on the shipped world (play:harmony,saveload)

- Batch 3 (167 modules): PASS, run 20261208_214902 (quit crash Native+0x25F8A6 after the test).
- Batch 4 (254 modules) dies 3-4 s after start with no log when started whole (runs 20261208_220215, 20261208_220358): the `_MODULES_` argument is ~4,700 characters. Split in two under ~4,000 characters both halves PASS (213 modules, run 20261208_221628; batch 3 base + the other 41, run 20261208_222838). So no batch 4 module is at fault; the limit is the start-up command length (between ~3,900 and ~4,700 characters; exact value and the launcher's behaviour not checked).
- Batch 5's own modules (AIInfluence 8.0.0, AIInfluenceDPL, AIInfluenceBattleShout, BellumCivileAIIBridge, AIPersonalities, AIValuesLife, zzzUniversalPatch) on the batch 3 base (174 modules): PASS, run 20261208_224046.
- In the three split runs the game did not quit by itself. Open: one load with every module (needs a way past the command length); cross-group clashes are unproven.
