using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Menus;
using CalradiaWorldEngine.Gameplay.Settlements;
using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Realm
{
    /// <summary>
    /// VC6's two physical bridges to native menus the open world could not reach (VANILLA_COMPLETENESS VC6; battle_settings
    /// vc6_realm, off by default until play:realm passes):
    /// <list type="bullet">
    /// <item><b>The gates of a fortification that will not let you in</b> (at war, or closed to you): within
    /// <see cref="GateMetres"/> of its gate the use key "approaches the gates" -- EncounterManager.StartSettlementEncounter,
    /// as the map does when the party reaches it -- and the native outside menu shows over the world ("town_outside" /
    /// "castle_outside", v1.5.5): besiege the town or castle ("town_besiege", whose consequence starts the siege the
    /// sieges work already holds in place), scout the keep, sneak in disguised, or leave. Free play could not start a
    /// siege before this (SettlementPresence ends a refused visit at once).</item>
    /// <item><b>The keep door of a fortification you visit</b> (the lord's hall door, Interiors): the use key offers the
    /// keep's own options the unseen visit menu holds ("town_keep" / "castle", v1.5.5): manage the garrison
    /// (PartyScreenHelper.OpenScreenAsManageTroops on the garrison party, adding one if none), donate troops
    /// (OpenScreenAsDonateGarrisonWithCurrentSettlement), donate prisoners (OpenScreenAsDonatePrisoners) and the clan
    /// stash (InventoryScreenHelper.OpenScreenAsStash), each with native's own conditions.</item>
    /// </list>
    /// Town management and the governor are Phase 4's governor line (KingdomClan.KingdomCourt / TownManagement); a fief with no
    /// governor to talk to has "Manage town" / "Manage castle" on this list too (keep_manage_town).
    /// </summary>
    public class RealmBridges : MissionLogic
    {
        public static bool Enabled => BattleSettings.Vc6Realm;
        public static RealmBridges Instance => Mission.Current?.GetMissionBehavior<RealmBridges>();

        public const float GateMetres = 60f, KeepMetres = 8f;

        private Settlement _prompted;
        private string _promptKind;
        private float _timer;

        public int Approaches { get; private set; }
        public int KeepVisits { get; private set; }
        public string LastKeepOptions { get; private set; } = "";

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            if (!Enabled || Campaign.Current == null || OpenWorldCampaignContext.Current == null) return;
            Agent me = Mission.MainAgent;
            if (me == null || !Quiet(true)) { _prompted = null; return; }
            if (_prompted != null && InteractionHub.Instance?.Focused == null && Mission.InputManager != null && Mission.InputManager.IsGameKeyPressed(13))
            {
                if (_promptKind == "gate") Approach(_prompted);
                else ShowKeep(_prompted);
                return;
            }
            if ((_timer -= dt) > 0f) return;
            _timer = 0.5f;
            (Settlement s, string kind) = Near(me.Position.AsVec2);
            if (s == _prompted && kind == _promptKind) return;
            _prompted = s;
            _promptKind = kind;
            if (s == null) return;
            string key = GameTexts.FindText("str_ui_agent_interaction_use").ToString();
            Say(kind == "gate" ? $"[{key}] Approach the gates of {s.Name}" : $"[{key}] The keep of {s.Name}: garrison, prisoners, stash, errands");
        }

        private static bool Quiet(bool allowVisit)
        {
            Campaign c = Campaign.Current;
            if (c.ConversationManager.IsConversationInProgress || OpenWorldCampaignContext.InPlayerFight || MobileParty.MainParty.MapEvent != null) return false;
            if (c.CurrentMenuContext != null && !(allowVisit && SettlementPresence.IsHiddenVisitMenu(c.CurrentMenuContext))) return false;
            return Game.Current.GameStateManager.ActiveState is MissionState;
        }

        /// <summary>The fortification gate or keep door the player stands at, if any.</summary>
        private static (Settlement, string) Near(Vec2 here)
        {
            SettlementPresence presence = SettlementPresence.Instance;
            if (presence == null) return (null, null);
            Settlement inside = presence.Inside;
            if (inside != null)
            {
                if (!inside.IsFortification) return (null, null);
                var door = Interiors.Interiors.DoorFrame(inside.StringId, "lordshall");
                if (door.HasValue && (door.Value.Door.AsVec2 - here).Length < KeepMetres) return (inside, "keep");
                return (null, null);
            }
            if (PlayerEncounter.Current != null || MobileParty.MainParty.CurrentSettlement != null) return (null, null);
            foreach (Settlement s in Settlement.All)
            {
                if (!s.IsFortification || !presence.GateOf(s, out _, out Vec2 gate) || (gate - here).Length > GateMetres) continue;
                if (s.MapFaction != null && s.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction)) return (s, "gate");
            }
            return (null, null);
        }

        /// <summary>The native outside menu of this fortification, over the world (tests call it).</summary>
        public bool Approach(Settlement s)
        {
            try
            {
                EncounterManager.StartSettlementEncounter(MobileParty.MainParty, s);
            }
            catch (Exception e)
            {
                Log.Info($"realm: approaching {s.Name} failed: {e}");
                return false;
            }
            Approaches++;
            _prompted = null;
            Log.Info($"realm: the player approaches the gates of {s.Name} -- menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}");
            return Campaign.Current.CurrentMenuContext != null;
        }

        // ---------------------------------------------------------------- the keep

        public sealed class KeepOption
        {
            public string Id, Text;
            public Action Run;
        }

        /// <summary>The keep's options open to the player in this settlement now (native conditions).</summary>
        public static List<KeepOption> KeepOptions(Settlement s)
        {
            var list = new List<KeepOption>();
            if (s == null || !s.IsFortification || Settlement.CurrentSettlement != s) return list;
            bool mine = s.OwnerClan == Clan.PlayerClan && s.MapFaction == Hero.MainHero.MapFaction;
            bool ally = s.OwnerClan != Clan.PlayerClan && s.MapFaction == Hero.MainHero.MapFaction;
            if (mine)
            {
                list.Add(new KeepOption
                {
                    Id = "manage_garrison", Text = new TextObject("{=QazTA60M}Manage garrison").ToString(),
                    Run = () =>
                    {
                        if (s.Town.GarrisonParty == null) s.AddGarrisonParty();
                        PartyScreenHelper.OpenScreenAsManageTroops(s.Town.GarrisonParty);
                    },
                });
            }
            if (ally && (s.Town.GarrisonParty == null || s.Town.GarrisonParty.Party.PartySizeLimit > s.Town.GarrisonParty.Party.NumberOfAllMembers))
            {
                list.Add(new KeepOption { Id = "leave_troops_to_garrison", Text = new TextObject("{=7J9KNFTz}Donate troops to garrison").ToString(), Run = PartyScreenHelper.OpenScreenAsDonateGarrisonWithCurrentSettlement });
            }
            if (mine)
            {
                // Native's town_keep_dungeon "Manage prisoners": the dungeon's roster (ransom, free, take into the party).
                list.Add(new KeepOption { Id = "manage_prisoners", Text = new TextObject("{=VXkL5Ysd}Manage prisoners").ToString(), Run = PartyScreenHelper.OpenScreenAsManagePrisoners });
            }
            // Native's town / castle menu button (its own condition: the clan's leader for a town, the clan for a castle): the projects, the
            // daily defaults, the governor, the taxes -- the overlay KingdomClan.TownManagement shows over the world. Only the governor's
            // talk line opened it before, so a fief with no governor could not have a project set.
            if (BattleSettings.KeepManageTown && KingdomClan.KingdomBuild.On && NativeMenuAction.VisitMenu(s) is string visit && NativeMenuAction.Available(visit, "manage_production"))
            {
                list.Add(new KeepOption { Id = "manage_town", Text = new TextObject(s.IsCastle ? "{=Ll1EJHXF}Manage castle" : "{=dgf6q4qB}Manage town").ToString(), Run = () => KingdomClan.TownManagement.Open(s) });
            }
            if ((mine || ally) && MobileParty.MainParty.PrisonRoster.TotalManCount > 0)
            {
                list.Add(new KeepOption { Id = "donate_prisoners", Text = new TextObject("{=!}Hand prisoners to the dungeon").ToString(), Run = PartyScreenHelper.OpenScreenAsDonatePrisoners });
            }
            if (s.OwnerClan == Clan.PlayerClan && !s.Town.IsOwnerUnassigned)
            {
                list.Add(new KeepOption { Id = "open_stash", Text = new TextObject("{=xl4K9ecB}Open stash").ToString(), Run = () => InventoryScreenHelper.OpenScreenAsStash(s.Stash) });
            }
            // A quest's step that is a button on a menu the world keeps unseen: the steward who takes the revenue, the garrison commander.
            foreach ((string id, string text, Action run) in Quests.QuestMenuBridges.KeepSteps(s)) list.Add(new KeepOption { Id = id, Text = text, Run = run });
            return list;
        }

        private void ShowKeep(Settlement s)
        {
            List<KeepOption> options = KeepOptions(s);
            KeepVisits++;
            LastKeepOptions = string.Join(", ", options.Select(o => o.Id));
            _prompted = null;
            if (options.Count == 0)
            {
                Say($"The keep's guards have nothing for you here.");
                return;
            }
            var elements = options.Select(o => new InquiryElement(o, o.Text, null)).ToList();
            MBInformationManager.ShowMultiSelectionInquiry(new MultiSelectionInquiryData(s.Name.ToString(), new TextObject("{=!}The keep").ToString(), elements, true, 1, 1,
                GameTexts.FindText("str_done").ToString(), new TextObject("{=3CpNUnVl}Cancel").ToString(),
                picked =>
                {
                    if (picked.FirstOrDefault()?.Identifier is KeepOption o)
                    {
                        Log.Info($"realm: the keep of {s.Name} -- {o.Id}");
                        o.Run();
                    }
                },
                null), false);
        }

        private static void Say(string text) => InformationManager.DisplayMessage(new InformationMessage(text));
    }
}
