# Phase 4 kingdom and clan: draft notes (branch `claude/cloud-kingdom`)

Written in a cloud session with no game and no compiler. **Nothing here has been compiled or run.** A tree-sitter
parse of every changed file finds no syntax errors; names, types and signatures are not checked. The laptop session
should:
1. Check every API in the table below against the v1.5.5 + War Sails decompile.
2. Compile, and fix what fails.
3. Run `livingnew town_EN1 1 play:phase4` with the switches below.

## Switches (battle_settings.txt, read at start-up)

| Key | Default | What |
|---|---|---|
| `phase4_fixes` | 0 | The audit's drafted fixes 1-7 (`KingdomLayer`, `ArmyMembership`), already on main. |
| `phase4_build` | 0 | This branch's builds (`KingdomBuild`). Needs `phase4_fixes=1` too. |
| `phase4_couriers` | 1 | With the build: offers are brought by a messenger as well as shown on the panel. |
| `notices_key` | U | Gives the notice panel the cursor (click a notice); again or Esc gives it back. |
| `army_key` | G | Opens army management over the world. |

**Check both keys against the native mission keys in game.** I couldn't confirm U and G are free; any `InputKey` name works.

## What was built, against the audit

| Audit gap | Built | File |
|---|---|---|
| Blocker 2: the notification panel isn't in the world (votes, mercenary and vassal offers, marriage offers, army calls, peace offers) | The map's own `MapNotificationVM` and `MapNotificationUI` movie on the mission screen; clicking a notice runs its native action | `NoticeView.cs` |
| (physical) offers | A messenger of the sender's culture walks up; "Hear the messenger" runs the notice | `Couriers.cs` |
| AI marriage offers (needs build) | Covered by the panel and couriers (the native notice item does the rest) | `NoticeView.cs`, `Couriers.cs` |
| Votes, policies (physical way in) | Council line with the ruler (or any lord, when the player rules) opens the kingdom screen on the open decision | `KingdomCourt.cs` |
| Governors (physical) | "I want you to govern X" to a companion in your fief; "relieving you" to the governor | `KingdomCourt.cs` |
| Town projects (small build) | The governor's "affairs of X" line opens the native `MenuTownManagementView`, using the hidden visit menu's `MenuViewContext` | `TownManagement.cs`, one line in `OpenWorldMenus.cs` |
| Clan parties, companions leading parties (physical) | "Lead a party of your own" to a companion; "bring your men and ride with me" / "disband" to a clan party's leader | `KingdomCourt.cs`, `NativeCalls.cs` |
| Create / manage / disband an army (no map bar) | Army key, then the native `ArmyManagementVM` + movie over the world; `MapScreen.OpenArmyManagement` redirected while the world runs | `ArmyManagementView.cs` |
| Calling a lord into your army (physical) | "I am raising my banner..." to a lord of the realm (creates the army if needed; native influence cost) | `KingdomCourt.cs` |
| Armies that follow you (needs build) | Attached parties' anchors become blocks behind the leader; low cohesion straggles | `ArmyColumn.cs`, one line in `PartyPresence.cs` |
| Cohesion overlay (needs build) | Words instead of a bar: joins, leaves, cohesion under 50/30/15, break-up. Use the army screen for the bar and boosts | `ArmyColumn.cs` (`ArmyStatus`) |
| Mercenary / vassal / kingdom creation / courtship / joining a lord's army | Native lines already work (audit). Tests only | `AutoTestKingdom.cs` |

Hooks into shared files, one line each:
- `GameplayHost`: patches, behaviours, views;
- `PartyPresence.UpdateGroups`: `ArmyColumn.Place`;
- `OpenWorldMenuView`: the visit menu stays shown for town management;
- `KingdomLayer`: the offer and vote pop-ups (fixes 3-4) give way when the panel is up;
- `AutoTestPlay`: hands the new features to `AutoTestKingdom`.

Out of this turn's scope, as the audit lists them for later turns: tournaments and arena, hideouts, tavern games, and
workshop areas and props.

## Native APIs to verify

### Verification results (2026-10-16, laptop, against the v1.5.5 + War Sails decompile)

The draft compiles with 0 errors on `claude/kingdom-clan`. `NativeCalls.Call` and every `// VERIFY` are gone: each
call below is now direct. `phase4_build` stays 0 by default until the smoke test passes.

- **Build fixes:** `Clan.CommanderLimit` doesn't exist; it's `Clan.WarPartyLimit`. Missing usings added
  (`TroopRosterElement`, `MissionMode`, `MenuContext`).
- **Notice panel:** the list above was wrong in several places.
  - `MapNotificationVM` lives in `TaleWorlds.CampaignSystem.ViewModelCollection.Map`, not in SandBox.
  - Its constructor is `(INavigationHandler, Action<CampaignVec2>)`.
  - `MapScreen.NavigationHandler` and `MapScreen.MapNotificationView` are public.
  - Hosted as `GauntletMapNotificationView` does it:
    - layer `"MapNotification"` (local order 100), movie `"MapNotificationUI"`;
    - hot-key categories `MapNotificationHotKeyCategory` (`RemoveNotification` via `SetRemoveInputKey`) and
      `GenericPanelGameKeyCategory`;
    - `OnFrameTick(dt)` every frame.
  - Item types registered on the map's own panel (`RegisterMapNotificationType`, used by StoryMode) are copied from
    its private `_itemConstructors`.
  - `ExecuteAction()`, `.Data`, `.TitleText` and `.DescriptionText` exist. So does `UIContext.ContextAlpha`.
- **Couriers:** offers are now matched by the exact data type names from `PopulateTypeDictionary`:
  - Mercenary, Vassal, Marriage, Peace and AllianceOffer;
  - ArmyCreation;
  - AcceptCallToWarOffer and ProposeCallToWarOffer;
  - RansomOffer.

  `ArmyInvitation` and `Proposal` don't exist.
- **`NativeCalls`:**
  - `KingdomState` constructors: `()`, `(KingdomDecision)`, `(Army)`, `(Settlement)`, `(IFaction)`,
    `(PolicyObject)`.
  - Armies, as `ArmyManagementVM.ExecuteDone` does it:
    - `Kingdom.CreateArmy(Hero, Settlement, ArmyTypes, list = null)` with the home settlement and `Defender` for
      the player (`Patrolling` for an AI lord);
    - a called party only gets `party.Army = army`. The setter sends it to the leader; there's no `SetPartyAiAction`
      call and no `IsJoiningArmy`.
  - Clan parties, as `ClanPartiesVM` does it:
    - `CanFieldAnotherParty` also requires `!MainParty.IsCurrentlyAtSea`;
    - `MobilePartyHelper.CreateNewClanMobileParty(Hero, Clan)` has no out parameter. The leader's gold is then
      topped up to `ClanFinanceModel.PartyGoldLowerThreshold` and the party set to hold.
  - `DisbandPartyAction.StartDisband` and `DestroyPartyAction.Apply(null, party)` are direct calls.
  - `ChangeKingdomAction.ApplyByLeave*(clan, true)` and `ChangeOwnerOfSettlementAction.ApplyByDefault` are direct
    calls.
  - `MenuViewContext.CloseTownManagement()` is a direct call.
- **Army management:** `MapScreen.OpenArmyManagement` doesn't exist. The map bar's
  `SandBox.GauntletUI.Map.GauntletMapBarGlobalLayer.OpenArmyManagement` is private, and that's what is patched now.
  - The hosting copies it:
    - layer `"MapBar_ArmyManagement"` (300), movie `"ArmyManagement"`, sprites `"ui_armymanagement"`;
    - categories `Generic`, `GenericPanelGameKeyCategory`, `GenericCampaignPanelsGameKeyCategory` and
      `ArmyManagementHotkeyCategory`;
    - Cancel, Done, Reset and Remove keys, with `RemoveParty` running `FocusedItem.ExecuteAction()`.
  - The sprite API is `UIResourceManager.GetSpriteCategory` with `SpriteCategory.Load(ResourceContext,
    ResourceDepot)`. There is no `UIResourceDepot`.
  - Unlike the map, campaign time isn't stopped while the screen is open.
- **Tests:** these are direct calls now: `CreateMercenaryOffer(Kingdom)` (public in v1.5.5),
  `CampaignUIHelper.GetMapScreenActionIsEnabledWithReason(out TextObject)` and `Romance.GetRomanticLevel`.
- **Patch targets in `KingdomLayer`** all exist:
  - `DefaultArmyManagementCalculationModel.CanPlayerCreateArmy(out TextObject)`;
  - `MapNavigationHelper.SwitchToANewScreen(Action)`;
  - `CreateVassalOffer`;
  - the private `CreateMercenaryOfferDecisionPopUp`;
  - the private `DefaultLogsCampaignBehavior.OnKingdomDecisionAdded`;
  - the private `CompanionGrievanceBehavior.OnHourlyTick`.
- **Still for the smoke test:**
  - the open questions below;
  - whether native court lines duplicate ours;
  - the courier placeholder troop.

The original list follows for reference.

Most unverified calls sit in `KingdomClan/NativeCalls.cs` and are marked `// VERIFY`. Calls whose overloads may have
changed go through `NativeCalls.Call`. It picks the first overload whose leading parameters fit, fills the rest with
zero values, and logs `trailing parameters filled with zero values ... (VERIFY)` once. Replace each one with a direct
call once checked. **A zero-filled War Sails navigation enum is the likely trap.**

### Notice panel (`NoticeView.cs`)
- `SandBox.ViewModelCollection.Map.MapNotificationVM`:
  - its namespace;
  - its constructor parameters (1.2: `INavigationHandler`, `Action<Vec2>`);
  - `NotificationItems` (`MBBindingList<MapNotificationItemBaseVM>`);
  - `OnFrameTick(float)`, if it exists;
  - that its constructor subscribes to `MBInformationManager.OnAddMapNotice` itself.
- `GauntletMapNotificationView`:
  - its layer and movie names (`"MapNotificationUI"`);
  - any sprite category it loads;
  - the input it registers;
  - anything else it calls on the VM (action texts, `ReceiveNewNotification`).
- Where `MapScreen` keeps its navigation handler: a field whose type implements `INavigationHandler`. Failing that, does
  `SandBox.View.Map.Navigation.MapNavigationHandler` have a parameterless constructor?
- `MapNotificationItemBaseVM.ExecuteAction()`, `.Data`, `.TitleText` / `.DescriptionText`.
- `GauntletLayer.UIContext.ContextAlpha`: used to hide the panel.
- `InputUsageMask.Invalid`: used for a display-only layer.
- **The type names of the offer notices**: `Couriers.Offers` matches substrings `MercenaryOffer`, `VassalOffer`,
  `MarriageOffer`, `PeaceOffer`, `ArmyCreation`, `ArmyInvitation`, `Proposal`. The panel logs each item's type as it
  arrives; adjust the list from the log.
- Notices posted before the panel existed (before a load) aren't copied over. Decide whether to read them from the
  map's own VM.

### Couriers (`Couriers.cs`)
- The messenger is `culture.BasicTroop` on foot. That's a placeholder: there's no native messenger troop.
- The movement uses `Agent.SetScriptedPosition` and `SetMaximumSpeedLimit`, the same calls as `Scouts`.

### Court lines (`KingdomCourt.cs`)
- `DialogFlow.ClickableCondition(OnClickableConditionDelegate)`. The rest of the chain is the one People/Recruitment uses.
- `PlayerEncounter.LeaveEncounter` (a settable static). It ends a field meeting after a line.
- `Hero.GovernorOf`, `Hero.IsPlayerCompanion`, `Settlement.OwnerClan`, `Clan.IsUnderMercenaryService`, `Clan.Influence`.
- `KingdomDecision.GetSupportTitle()`, `.NeedsPlayerResolution`, `.IsPlayerParticipant`, `.ShouldBeCancelled()`.
  Draft 5 uses these as well.
- Native lines with the same intent may already exist (calling a lord into the player's army by talk, for example). If
  so, drop ours.

### NativeCalls.cs
- `KingdomState` constructors taking `KingdomDecision`, `Army`, `PolicyObject`, and so on, through
  `GameStateManager.CreateState<KingdomState>(arg)`.
- `MenuContext.OpenTownManagement()`, and `MenuViewContext.CloseTownManagement()` (test only).
- `ArmyManagementCalculationModel.CalculatePartyInfluenceCost(MobileParty leader, MobileParty party)` and its return
  type.
- `Kingdom.CreateArmy(Hero, Settlement|IMapPoint, Army.ArmyTypes)`. Copy what `ArmyManagementVM.ExecuteDone` does
  when it creates the army.
- How `ExecuteDone` adds a party:
  - `party.Army = army`;
  - `SetPartyAiAction.GetActionForEscortingParty(...)`, whose War Sails parameters are unknown;
  - `IsJoiningArmy`?
  - `Army.AddPartyToMergedParties`?
- `Helpers.MobilePartyHelper.CreateNewClanMobileParty(Hero, Clan, out ...)`, as the clan screen's new party uses it.
- `Clan.CommanderLimit` and `Clan.WarPartyComponents`.
- `DestroyPartyAction.Apply(PartyBase, MobileParty)` on an emptied clan party. Compare with the clan screen's disband.
- `DisbandPartyAction.StartDisband(MobileParty)`.
- `ChangeGovernorAction.Apply(Town, Hero)` and `ChangeGovernorAction.RemoveGovernorOf(Hero)`.
- `TroopRoster.AddToCounts(character, count, insertAtFront, woundedCount, xpChange)`.
- Test only:
  - `DisbandArmyAction.ApplyByUnknownReason(Army)`;
  - `ChangeKingdomAction.ApplyByLeaveKingdomAsMercenary` / `ApplyByLeaveKingdom`;
  - `ChangeOwnerOfSettlementAction.ApplyByDefault(Hero, Settlement)`;
  - `KingdomPolicyDecision(Clan, PolicyObject, bool)`;
  - `Kingdom.AddDecision(KingdomDecision, bool)` and `Kingdom.RemoveDecision`.

### Army management (`ArmyManagementView.cs`)
- `TaleWorlds.CampaignSystem.ViewModelCollection.ArmyManagement.ArmyManagementVM(Action onClose)`.
- Its `SetCancelInputKey`, `SetDoneInputKey` and `SetResetInputKey`. They're called only if present.
- Its `ExecuteCancel`, `ExecuteDone` and `ExecuteReset`.
- The movie name `"ArmyManagement"` and the sprite category `"ui_armymanagement"`. Copy
  `GauntletMapArmyManagementView`.
- The sprite-category API, reached by reflection:
  - `UIResourceManager.SpriteData.SpriteCategories[name]`;
  - `.IsLoaded`;
  - `.Load(ResourceContext, UIResourceDepot)`;
  - `.Unload()`.
- `MapScreen.OpenArmyManagement()`: does it exist, and who calls it? If the kingdom screen's Armies tab hosts its own
  army management (`GauntletKingdomScreen`), that route already works once fix 1 lets it through.

### Army column (`ArmyColumn.cs`)
- `MobileParty.AttachedParties`, `.AttachedTo`, `.Bearing` (as `PartyPresence` uses it), `Army.Cohesion`,
  `Army.Parties`.
- Check in game that a member's block shows behind the player rather than at its map offset. Check too that
  `PartyPresence`'s catch-up doesn't teleport blocks back and forth. Their raw campaign position still sets the tier
  (`d`), not the anchor.

### Tests (`AutoTestKingdom.cs`)
- `VassalAndMercenaryOfferCampaignBehavior.CreateMercenaryOffer(Kingdom)`: private, called by reflection. Draft 3
  patches it already.
- `CampaignUIHelper.GetMapScreenActionIsEnabledWithReason`: called by reflection to log fix 1's effect.
- `Clan.AddRenown(float, bool)`, `ChangeRelationAction.ApplyPlayerRelation(Hero, int, bool, bool)`,
  `MarriageModel.IsCoupleSuitableForMarriage(Hero, Hero)`, `Romance.GetRomanticLevel(Hero, Hero)` (reflection),
  `Kingdom.ActivePolicies`, `PolicyObject.All`.
- Native options are chosen by keyword in their id or text, and every option list is written to
  `autotest_result.txt`. A miss on mercenary, vassal, followarmy or courtship most likely means the native line has
  another name. **Read the recorded options before changing the code.**

## Open questions for the laptop session
1. **Two notice VMs.** The map screen's `MapNotificationVM` (under the world) still receives every notice too.
   Clicking ours doesn't remove the map's copy. Is anything harmed when the player returns to the map? (They normally
   don't.)
2. **Town management with the visit menu.** It shows the town menu under the overlay while it's open. If that looks
   wrong, open `MenuTownManagementView` on a private `MenuViewContext` instead.
3. **Draft 5 forcing the kingdom screen open.** When the player rules, draft 5 still forces the screen open for
   decisions they must resolve. With the council line in place, consider a courier or a notice instead of forcing the
   screen.
4. **Following a lord's army.** `ArmyColumn` places the other members behind the lord. The player's own column isn't
   given a slot: the campaign moves the main party, and the player walks freely within the 250 m leash.
