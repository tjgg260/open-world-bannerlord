using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using SandBox.Missions.MissionLogics;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Settlements.Locations;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Settlements
{
    /// <summary>
    /// Being in a settlement is being physically inside it. Walking into a town, castle or village starts the native
    /// visit the map starts when the party reaches it -- EncounterManager.StartSettlementEncounter: PlayerEncounter
    /// with the settlement, the party in it (MobileParty.CurrentSettlement), its LocationEncounter, and the menu the
    /// game opens for it ("town", "castle", "village" when the player may enter). Native code then has its context:
    /// Settlement.CurrentSettlement, LocationComplex.Current, CampaignMission.Current.Location (the centre). The visit's
    /// own menu stays unseen and does not stop time (physical first: the town is all around you). Walking out takes
    /// that menu's own leave option.
    /// <para>A settlement that does not let the player in (enemy, crime, rebellion) ends its visit at once (its gates are
    /// a physical matter: Phase 2). Under siege or being raided: not entered here.</para>
    /// </summary>
    public class SettlementPresence : MissionLogic
    {
        /// <summary>The visit menus kept unseen while the player is in the settlement.</summary>
        private static readonly HashSet<string> VisitMenus = new HashSet<string> { "town", "castle", "village" };

        public static SettlementPresence Instance => Mission.Current?.GetMissionBehavior<SettlementPresence>();

        /// <summary>The player has walked into / out of a settlement (the native visit has started / ended).</summary>
        public static event Action<Settlement> EnteredSettlement, LeftSettlement;
        /// <summary>Raised as the player walks out, before the visit ends (Gameplay/Quests: a quest's verdict on leaving).</summary>
        public static event Action<Settlement> LeavingSettlement;

        /// <summary>A settlement would not let the player in (Gameplay/Society: a disguise may get them through).</summary>
        public static event Action<Settlement> RefusedSettlement;

        /// <summary>The settlement the player is in (null outside).</summary>
        public Settlement Inside { get; private set; }
        public int Entered { get; private set; }
        public int Left { get; private set; }
        public int Refused { get; private set; }
        public string LastRefusal { get; private set; }

        private sealed class Area
        {
            public Settlement Settlement;
            public Vec2 Centre, Gate;
            public float In;
            /// <summary>Its interiors' doors (Interiors): a town's keep or dungeon can stand far from the centre.</summary>
            public List<Vec2> Doors;
        }

        private readonly List<Area> _areas = new List<Area>();
        private Settlement _refused;
        private float _timer;

        /// <summary>Whether this menu is the unseen visit menu of the settlement the player is in.</summary>
        /// <summary>A settlement's centre and gate in the world (native_settlements tsv); false if it is not one of ours.</summary>
        public bool GateOf(Settlement s, out Vec2 centre, out Vec2 gate)
        {
            Area a = _areas.Find(x => x.Settlement == s);
            centre = a?.Centre ?? Vec2.Invalid;
            gate = a?.Gate ?? Vec2.Invalid;
            return a != null;
        }

        public static bool IsHiddenVisitMenu(MenuContext menu)
        {
            if (KingdomClan.ArmyMembership.HidesMenu(menu)) return true;   // walking with an army (Phase 4)
            if (Party.PartyHail.HidesMenu(menu)) return true;   // a peaceful hail's meeting, held in the world (hail_no_menu)
            if (Hideouts.HideoutPresence.IsHiddenMenu(menu)) return true;   // in a bandit camp's ring (Gameplay/Hideouts)
            if (Raids.RaidPresence.HidesMenu(menu)) return true;   // a raid's looting, walked (VC2)
            if (Sieges.SiegeByWord.HidesMenu(menu)) return true;   // R-146: the siege's decisions by word (siege_by_dialogue)
            if (CalradiaWorldEngine.Gameplay.Battle.BattleSummary.HidesMenu(menu)) return true;   // R-146: a fight's result applied unseen (battle_summary_in_world)
            if (Naval.NavalWorld.Enabled && FerryHides(menu)) return true;   // the ferry leaving port, seen from its deck
            SettlementPresence p = Instance;
            return p?.Inside != null && menu?.GameMenu != null && VisitMenus.Contains(menu.GameMenu.StringId);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool FerryHides(MenuContext menu) => Naval.Ferry.HidesMenu(menu);

        public override void AfterStart()
        {
            // native_settlements_<scene>.tsv: id, kind, centre x/y, gate x/y, radius, outer reach (build_native_scene.py).
            string path = Path.Combine(WorldData.Root, $"native_settlements_{Mission.SceneName}.tsv");
            if (!File.Exists(path) || Campaign.Current == null)
            {
                return;
            }
            var inv = CultureInfo.InvariantCulture;
            foreach (string line in File.ReadAllLines(path))
            {
                string[] f = line.Split('\t');
                if (f.Length < 7) continue;
                Settlement s = Settlement.Find(f[0]);
                if (s == null || !(s.IsTown || s.IsCastle || s.IsVillage)) continue;
                var centre = new Vec2(float.Parse(f[2], inv), float.Parse(f[3], inv));
                var gate = new Vec2(float.Parse(f[4], inv), float.Parse(f[5], inv));
                float radius = float.Parse(f[6], inv);
                // Walled: well inside the gate; a village: the middle half of its scene.
                float inside = s.IsVillage ? radius * 0.5f : Math.Max((gate - centre).Length * 0.85f, radius * 0.35f);
                _areas.Add(new Area { Settlement = s, Centre = centre, Gate = gate, In = inside });
            }
            Log.Info($"settlements: {_areas.Count} settlement areas to enter on foot");
            // A save made in a settlement loads with the visit already on (the party in it, its menu): take it over, so
            // its menu stays unseen, time runs and walking out ends it.
            Settlement already = MobileParty.MainParty?.CurrentSettlement;
            if (already != null && _areas.Any(a => a.Settlement == already))
            {
                Inside = already;
                SetLocation(already);
                Log.Info($"settlements: the visit to {already.Name} goes on (loaded in it; menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"})");
            }
        }

        public override void OnMissionTick(float dt)
        {
            if ((_timer -= dt) > 0f || Campaign.Current == null || OpenWorldCampaignContext.Current == null)
            {
                return;
            }
            _timer = 0.5f;
            Agent me = Mission.MainAgent;
            if (me == null || !me.IsActive())
            {
                return;
            }
            Vec2 here = me.Position.AsVec2;
            if (Inside != null)
            {
                Area a = _areas.Find(x => x.Settlement == Inside);
                // (A member's visit ends with its encounter when the army marches on: native's LeaveSettlementAction finishes it and leaves the attached party be.)
                if (MobileParty.MainParty.CurrentSettlement != Inside || (KingdomClan.ArmyVisits.Enabled && KingdomClan.ArmyVisits.Member && PlayerEncounter.Current == null))
                {
                    // The visit ended natively (a quest, captivity, a menu choice).
                    Log.Info($"settlements: no longer in {Inside.Name} (ended by the campaign)");
                    SetLocation(null);
                    Inside = null;
                    KingdomClan.ArmyVisits.AfterTheArmyLeft();
                }
                else if (a != null && !Within(a, here, 1.25f) && Quiet(allowVisitMenu: true))
                {
                    Leave();
                }
                return;
            }
            if (KingdomClan.DeathHandover.Dying) return;   // (native ended the dying hero's visit: not walked in again under the heir's list; DeathHandover)
            // At sea the player is on a deck, or waits for one: sailing past a town's walls or a village, or standing on the
            // quay in the seconds after "Set sail", is no walk in. (A native entry would also put the party ashore on the map.)
            if (Naval.NavalWorld.Enabled && MobileParty.MainParty.IsCurrentlyAtSea) return;
            Area at = null;
            foreach (Area a in _areas)
            {
                if (Within(a, here, 1f)) { at = a; break; }
            }
            if (at == null || at.Settlement != _refused) _refused = null;
            if (at == null || at.Settlement == _refused) return;
            if (KingdomClan.ArmyVisits.Enabled && KingdomClan.ArmyVisits.Member)
            {
                // A member of an army: the settlement it has halted in, by the army's own menu (Gameplay/KingdomClan/ArmyVisits).
                if (OpenWorldCampaignContext.InPlayerFight || at.Settlement.IsUnderSiege || !KingdomClan.ArmyVisits.MayEnterAsMember(at.Settlement)) return;
                if (KingdomClan.ArmyVisits.EnterAsMember(at.Settlement)) Visited(at.Settlement, Campaign.Current.CurrentMenuContext?.GameMenu?.StringId);
                else _refused = at.Settlement;
                return;
            }
            if (!Quiet(allowVisitMenu: false)) return;
            Settlement s = at.Settlement;
            if (s.IsUnderSiege || (s.IsVillage && (s.IsUnderRaid || s.IsRaided)) || (MobileParty.MainParty.Army != null && !KingdomClan.ArmyVisits.Enabled) || PlayerCaptivity.IsCaptive)
            {
                return;
            }
            Enter(s);
        }

        /// <summary>The middle of a settlement's visit area (scene metres; native_settlements_&lt;scene&gt;.tsv's centre), or null when it has none.
        /// A settlement's map position is not always in it: Usanc's lay ~70 m from its centre, outside the village's 65 m circle (vc9 L1 20261127_074415).</summary>
        public static Vec2? CentreOf(Settlement s)
        {
            Area a = Instance?._areas.Find(x => x.Settlement == s);
            return a == null ? (Vec2?)null : a.Centre;
        }

        /// <summary>Whether a point is within a settlement's visit area (the native cast only stands there).</summary>
        public static bool Contains(Settlement s, Vec2 p)
        {
            SettlementPresence sp = Instance;
            Area a = sp?._areas.Find(x => x.Settlement == s);
            return a == null || Within(a, p, 1f);
        }

        /// <summary>Within the settlement: its centre's circle, or near one of its interiors' doors (40 m; the keep and
        /// the dungeon of a town often stand far beyond the centre's circle). scale widens both (leaving: 1.25).</summary>
        private static bool Within(Area a, Vec2 here, float scale)
        {
            if ((here - a.Centre).LengthSquared < a.In * a.In * scale * scale) return true;
            if (People.Districts.Contains(a.Settlement.StringId, here, scale)) return true;   // a city's districts (district_crowd)
            if (a.Doors == null && Interiors.Interiors.Loader != null) a.Doors = Interiors.Interiors.DoorsOf(a.Settlement.StringId).ToList();
            if (a.Doors == null) return false;
            float r = 40f * scale;
            foreach (Vec2 d in a.Doors) if ((here - d).LengthSquared < r * r) return true;
            return false;
        }

        /// <summary>No conversation, battle, encounter or (other) menu going on.</summary>
        private static bool Quiet(bool allowVisitMenu)
        {
            Campaign c = Campaign.Current;
            if (c.ConversationManager.IsConversationInProgress || OpenWorldCampaignContext.InPlayerFight || MobileParty.MainParty.MapEvent != null) return false;
            if (Quests.WorldFightHandler.Instance?.IsThereActiveFight() == true) return false;   // a street fight: native won't let you leave either
            if (allowVisitMenu) return c.CurrentMenuContext == null || IsHiddenVisitMenu(c.CurrentMenuContext);
            return c.CurrentMenuContext == null && PlayerEncounter.Current == null && MobileParty.MainParty.CurrentSettlement == null;
        }

        /// <summary>The native visit (tests call it directly).</summary>
        public bool Enter(Settlement s)
        {
            try
            {
                EncounterManager.StartSettlementEncounter(MobileParty.MainParty, s);
            }
            catch (Exception e)
            {
                Log.Info($"settlements: entering {s.Name} failed: {e}");
            }
            string menu = Campaign.Current.CurrentMenuContext?.GameMenu?.StringId;
            if (menu == "castle_outside" && MobileParty.MainParty.CurrentSettlement == s && GateRequest(s))
                menu = Campaign.Current.CurrentMenuContext?.GameMenu?.StringId;
            // VC4: a quest's own menu opened on arrival (Merchant's Army of Poachers in the village at night): the visit
            // goes on with that menu shown over the world.
            bool questMenu = Quests.QuestScenes.Enabled && MobileParty.MainParty.CurrentSettlement == s && menu != null && !VisitMenus.Contains(menu) &&
                             menu != "encounter" && !menu.StartsWith("menu_siege") && !menu.Contains("siege") &&
                             !menu.EndsWith("_outside");   // (town_outside / castle_outside: native's "not let in" -- integration run 2026-10-18, an enemy town walked into)
            if (MobileParty.MainParty.CurrentSettlement == s && menu != null && (VisitMenus.Contains(menu) || questMenu))
            {
                Visited(s, menu);
                return true;
            }
            // Not let in: the visit ends at once.
            Refused++;
            LastRefusal = $"{s.Name}: menu {menu ?? "none"}";
            _refused = s;
            if (LastGate.StartsWith(s.Name.ToString())) LastRefusal += $"; gate: {LastGate}";
            Log.Info($"settlements: {s.Name} does not let the player in ({LastRefusal}) -- visit ended");
            EndVisit();
            RefusedSettlement?.Invoke(s);
            return false;
        }

        /// <summary>The visit is on: its menu unseen, the settlement's context set, the walk-in's news told.</summary>
        private void Visited(Settlement s, string menu)
        {
            Inside = s;
            Entered++;
            SetLocation(s);
            EnteredSettlement?.Invoke(s);
            // The map autosaves on entering a settlement; here that would stall the walk in, so the save is only
            // due, made at the next pause (SaveService).
            Save.SaveService.Request($"entered {s.Name}");
            Log.Info($"settlements: entered {s.Name} on foot -- Settlement.CurrentSettlement {Settlement.CurrentSettlement?.Name}, " +
                     $"location {CampaignMission.Current?.Location?.StringId ?? "none"}, menu {menu} (unseen)");
        }

        private static Settlement _bribed;
        public static int GateRequests, GateBribes;
        public static string LastGate = "";

        /// <summary>A castle's gate in the world. Native opens a castle on castle_outside, where the player hails the guard
        /// (castle_guard: "Request entry to the castle"); walking up to the gate is that request
        /// (EncounterGameMenuBehavior.game_menu_request_entry_to_castle_on_consequence): granted when the keep lets the
        /// player in (the realm's own, clan tier 3 and up), else the guards' bribe is asked (castle_enter_bribe) -- the
        /// player pays it or not; paid, the gate opens. A castle the player may not enter at all (enemy, crime, the owner's
        /// ill will) still refuses. True when the visit's menu is now "castle".</summary>
        private bool GateRequest(Settlement s)
        {
            var access = Campaign.Current.Models.SettlementAccessModel;
            access.CanMainHeroEnterSettlement(s, out SettlementAccessModel.AccessDetails at);
            if (at.AccessLevel != SettlementAccessModel.AccessLevel.FullAccess || at.AccessMethod != SettlementAccessModel.AccessMethod.ByRequest) return false;
            access.CanMainHeroEnterLordsHall(s, out SettlementAccessModel.AccessDetails keep);
            GateRequests++;
            bool granted = keep.AccessLevel == SettlementAccessModel.AccessLevel.FullAccess || _bribed == s;
            if (!granted && keep.AccessLevel == SettlementAccessModel.AccessLevel.LimitedAccess && keep.LimitedAccessSolution == SettlementAccessModel.LimitedAccessSolution.Bribe)
            {
                int bribe = Campaign.Current.Models.BribeCalculationModel.GetBribeToEnterLordsHall(s);
                if (bribe <= 0) granted = true;
                else if (BattleSettings.CastleBribeAuto && Hero.MainHero.Gold >= bribe)
                {
                    TaleWorlds.CampaignSystem.Actions.BribeGuardsAction.Apply(s, bribe);
                    GateBribes++;
                    granted = true;
                }
                else
                {
                    LastGate = $"{s.Name}: the guards want {bribe} denars";
                    Settlement castle = s;
                    InformationManager.ShowInquiry(new InquiryData(s.Name.ToString(),
                        $"The guards say that they can't just let anyone in. Pay a {bribe} denar bribe to enter the castle?",
                        Hero.MainHero.Gold >= bribe, true, "Pay the bribe", "Leave",
                        () =>
                        {
                            if (Hero.MainHero.Gold < bribe) return;
                            TaleWorlds.CampaignSystem.Actions.BribeGuardsAction.Apply(castle, bribe);
                            GateBribes++;
                            _bribed = castle;
                            RetryEnter(castle);
                        }, null));
                    return false;
                }
            }
            if (!granted) { LastGate = $"{s.Name}: the keep refuses ({keep.AccessLimitationReason})"; return false; }
            try
            {
                var menus = Campaign.Current.GetCampaignBehavior<TaleWorlds.CampaignSystem.CampaignBehaviors.EncounterGameMenuBehavior>();
                HarmonyLib.AccessTools.Field(typeof(TaleWorlds.CampaignSystem.CampaignBehaviors.EncounterGameMenuBehavior), "_playerIsAlreadyInCastle")?.SetValue(menus, true);
                GameMenu.SwitchToMenu("castle");
            }
            catch (Exception e)
            {
                Log.Info($"settlements: {s.Name}'s gate: {e.GetType().Name}: {e.Message}");
                return false;
            }
            LastGate = $"{s.Name}: let in{(_bribed == s ? " (bribed)" : "")}";
            Log.Info($"settlements: {LastGate}");
            return true;
        }

        /// <summary>The native visit again for a settlement that refused the player (now in disguise: Gameplay/Society).</summary>
        public bool RetryEnter(Settlement s)
        {
            if (_refused == s) _refused = null;
            if (Inside != null || !Quiet(allowVisitMenu: false)) return false;
            return Enter(s);
        }

        /// <summary>Leaves the settlement with its own menu's leave option (tests call it directly).</summary>
        public void Leave()
        {
            Settlement s = Inside;
            if (s != null)
            {
                try { LeavingSettlement?.Invoke(s); }
                catch (Exception e) { Log.Info($"settlements: leaving {s.Name}: {e.GetType().Name}: {e.Message}"); }
            }
            Inside = null;
            SetLocation(null);
            EndVisit();
            Left++;
            if (s != null) LeftSettlement?.Invoke(s);
            Log.Info($"settlements: left {s?.Name?.ToString() ?? "?"} on foot -- in settlement {MobileParty.MainParty.CurrentSettlement?.Name?.ToString() ?? "none"}, " +
                     $"encounter {(PlayerEncounter.Current != null ? "open" : "closed")}, menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}");
        }

        private static void EndVisit()
        {
            try
            {
                MenuContext menu = Campaign.Current.CurrentMenuContext;
                if (KingdomClan.ArmyVisits.ReturnToArmy(menu)) return;   // (a member of an army walks back to it; Leave is not offered to one)
                int leave = menu?.GameMenu?.GetLeaveMenuOptionIndex(Game.Current, menu) ?? -1;
                // A castle's or village's first leave option is "Set sail" when the fleet is docked there: walking out is the plain Leave.
                if (leave >= 0 && Campaign.Current.GameMenuManager.GetVirtualGameMenuOption(menu, leave)?.IdString == "leave_set_sail")
                {
                    int plain = Menus.NativeMenuOption.IndexOf(menu, "leave");
                    if (plain >= 0) leave = plain;
                }
                if (leave >= 0) Campaign.Current.GameMenuManager.RunConsequencesOfMenuOption(menu, leave);
                if (PlayerEncounter.Current != null)
                {
                    if (MobileParty.MainParty.CurrentSettlement != null) PlayerEncounter.LeaveSettlement();
                    PlayerEncounter.Finish(true);
                }
                if (Campaign.Current.CurrentMenuContext != null) GameMenu.ExitToLast();
            }
            catch (Exception e)
            {
                Log.Info($"settlements: leaving failed: {e}");
            }
        }

        /// <summary>CampaignMission.Current.Location: the settlement's centre while the player is in it.</summary>
        private static void SetLocation(Settlement s)
        {
            if (!(CampaignMission.Current is CampaignMissionComponent c)) return;
            Location centre = null;
            if (s != null && LocationComplex.Current != null)
            {
                centre = LocationComplex.Current.GetLocationWithId(s.IsVillage ? "village_center" : "center");
            }
            c.Location = centre;
        }
    }
}
