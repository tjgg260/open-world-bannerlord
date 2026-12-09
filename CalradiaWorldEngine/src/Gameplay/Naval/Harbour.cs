using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Settlements;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// The port (vanilla completeness: War Sails' port menu -- manage the fleet, browse the shipyard, repair ships,
    /// trade, wait, set sail -- hangs off the town menu's "Go to the port", and the world keeps the town menu unseen, so
    /// no ship could be bought or repaired). Each port town within <see cref="ShowMetres"/> has a harbourmaster standing on
    /// the land nearest its native port position (Settlement.PortPosition); at him the player gets "The port of {TOWN}":
    /// the town's native visit (if the player is not already in it), native's own "port" option, and so native's
    /// "port_menu" over the world with its own conditions, screens (PortState: the shipyard, the fleet) and gold. The menu's
    /// "Go to the town center" returns to the unseen visit; walking off ends it.
    /// </summary>
    public class Harbour : MissionLogic
    {
        public const float ShowMetres = 350f, DropMetres = 450f;
        public static Harbour Instance => Mission.Current?.GetMissionBehavior<Harbour>();

        /// <summary>War Sails loaded and its world (the port menu is War Sails' own; no ship logic is needed, so this does
        /// not wait on naval play -- NavalWorld.Enabled, naval_world.txt -- being on).</summary>
        public static bool Available => BattleSettings.NavalHarbour && TerrainExporter.NavalLoaded && LivingWorld.Scene.StartsWith("cwe_naval");

        private sealed class Master
        {
            public Settlement Town;
            public Agent Agent;
            public Vec3 Stand;
        }

        private readonly Dictionary<Settlement, Master> _masters = new Dictionary<Settlement, Master>();
        private readonly HashSet<Settlement> _noLand = new HashSet<Settlement>();   // (logged once each)
        private List<Settlement> _ports;
        private Settlement _opening;
        private float _openingSince, _timer, _t;

        public static int Opened { get; private set; }
        public static string LastOpen { get; private set; } = "";

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public static void Register() => InteractionHub.Register(new Handler());

        /// <summary>The harbourmaster standing at a town's port, if shown (tests).</summary>
        public Agent MasterOf(Settlement town) => _masters.TryGetValue(town, out Master m) && m.Agent != null && m.Agent.IsActive() ? m.Agent : null;
        internal Settlement TownOf(Agent a) => _masters.Values.FirstOrDefault(m => m.Agent == a)?.Town;

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (_opening != null) OpenWhenReady();
            if ((_timer -= dt) > 0f) return;
            _timer = 1f;
            try { Update(); }
            catch (Exception e) { Log.Info($"harbour: {e.GetType().Name}: {e.Message}"); _timer = 10f; }
        }

        protected override void OnEndMission()
        {
            foreach (Master m in _masters.Values) if (m.Agent != null && m.Agent.IsActive()) m.Agent.FadeOut(true, true);
            _masters.Clear();
            base.OnEndMission();
        }

        private void Update()
        {
            Agent me = Mission.MainAgent;
            if (me == null || Campaign.Current == null || !Available) return;
            if (_ports == null) _ports = Settlement.All.Where(s => s.IsTown && s.HasPort).ToList();
            Vec2 here = me.Position.AsVec2;
            foreach (Settlement s in _ports)
            {
                Vec2 port = PortQuays.Quay(s);   // the shipyard's quay in the world (moved onto the coast), else the campaign port
                float d = (port - here).Length;
                _masters.TryGetValue(s, out Master m);
                if (m != null && d > DropMetres)
                {
                    if (m.Agent != null && m.Agent.IsActive() && Party.PartyPresence.Instance?.Hidden(m.Agent.Position) != false) m.Agent.FadeOut(true, true);
                    if (m.Agent == null || !m.Agent.IsActive()) _masters.Remove(s);
                    continue;
                }
                if (d > ShowMetres) continue;
                if (m == null)
                {
                    Vec3 stand = Land(port, LivingWorld.MapToScene(s.GatePosition.ToVec2()));
                    if (!stand.IsValid)
                    {
                        if (_noLand.Add(s)) Log.Info($"harbour: {s.Name}'s port at ({port.x:F0},{port.y:F0}) -- no navmesh land within 200 m toward the gate (asked again when its pieces stream in)");
                        continue;
                    }
                    _masters[s] = m = new Master { Town = s, Stand = stand };
                    Log.Info($"harbour: {s.Name}'s port at ({port.x:F0},{port.y:F0}), the harbourmaster's stand {(stand.AsVec2 - port).Length:F0} m inland");
                }
                if ((m.Agent == null || !m.Agent.IsActive()) && Party.PartyPresence.Instance?.Hidden(m.Stand) != false)
                {
                    CharacterObject c = s.Culture?.Townsman;
                    if (c == null) continue;
                    Equipment clothes = (c.RandomCivilianEquipment ?? c.FirstBattleEquipment).Clone();
                    for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++) clothes[i] = EquipmentElement.Invalid;
                    Vec2 face = (PortQuays.Quay(s) - m.Stand.AsVec2);
                    face = face.LengthSquared > 1f ? -face.Normalized() : new Vec2(0f, 1f);   // (his back to the water)
                    Vec3 at = m.Stand;
                    m.Agent = Mission.SpawnAgent(new AgentBuildData(c).Team(global::CalradiaWorldEngine.Gameplay.Battle.CiviliansTeam.Or(Mission.PlayerTeam)).TroopOrigin(new SideOrigin(c)).Equipment(clothes)
                        .InitialPosition(in at).InitialDirection(in face).Controller(AgentControllerType.AI).NoHorses(true).CivilianEquipment(true));
                    m.Agent?.SetMaximumSpeedLimit(0.01f, false);
                }
            }
        }

        /// <summary>The navmesh land nearest the port position, on the way toward the town's gate (the port position itself
        /// is the water where ships moor). The ground there is the town's own pieces -- quays and piers above the water --
        /// not the terrain, so the navmesh height decides (run 20261021_051953: terrain-only found no land at Diathma).</summary>
        private Vec3 Land(Vec2 port, Vec2 gate)
        {
            Scene scene = Mission.Scene;
            float sea = WorldWater.LevelAt(scene, port);   // a river port's water plane, else the sea
            Vec2 dir = (gate - port).LengthSquared > 1f ? (gate - port).Normalized() : new Vec2(1f, 0f);
            for (float r = 0f; r <= 200f; r += 4f)
            {
                for (int k = 0; k < 8; k++)
                {
                    float ang = (k % 2 == 0 ? 1f : -1f) * (k / 2) * 0.35f;
                    Vec2 d = new Vec2(dir.x * MathF.Cos(ang) - dir.y * MathF.Sin(ang), dir.x * MathF.Sin(ang) + dir.y * MathF.Cos(ang));
                    Vec2 p = port + d * r;
                    float h = scene.GetTerrainHeight(p, true);
                    var wp = new WorldPosition(scene, new Vec3(p.x, p.y, Math.Max(h, sea) + 2f));
                    float z = wp.GetNavMeshZ();
                    if (float.IsNaN(z) || z < sea + 0.3f) continue;
                    return new Vec3(p.x, p.y, z);
                }
            }
            return Vec3.Invalid;
        }

        /// <summary>The port of this town (tests call it too): the visit first if need be, then native's "port".</summary>
        internal bool Open(Settlement town)
        {
            if (town == null || PlayerEncounter.Current != null && Settlement.CurrentSettlement != town) return false;
            if (Settlement.CurrentSettlement != town)
            {
                SettlementPresence sp = SettlementPresence.Instance;
                if (sp == null || !sp.Enter(town)) return false;
            }
            _opening = town;
            _openingSince = _t;
            return true;
        }

        /// <summary>Once the (unseen) town menu is up: native's "Go to the port".</summary>
        private void OpenWhenReady()
        {
            var menu = Campaign.Current?.CurrentMenuContext;
            if (menu?.GameMenu?.StringId == "town")
            {
                Settlement town = _opening;
                _opening = null;
                bool ok = Menus.NativeMenuOption.Run(menu, "port", out string why);
                Opened += ok ? 1 : 0;
                LastOpen = $"{town.Name}: {(ok ? "the port menu" : "refused -- " + why)}";
                Log.Info($"harbour: the port of {LastOpen}");
                return;
            }
            if (_t - _openingSince > 6f)
            {
                Log.Info($"harbour: the port of {_opening.Name} not opened -- no town menu ({menu?.GameMenu?.StringId ?? "none"})");
                _opening = null;
            }
        }

        public class Handler : IInteractionHandler
        {
            public string Id => "harbour";

            public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
            {
                verb = new TextObject("{=!}The port of {TOWN}");
                Harbour h = Instance;
                Settlement town = target is Agent a ? h?.TownOf(a) : null;
                if (town == null) return false;
                verb.SetTextVariable("TOWN", town.Name);
                Mission m = Mission.Current;
                if (m == null || m.Mode == MissionMode.Conversation || m.Mode == MissionMode.Battle) return false;
                if (Campaign.Current.ConversationManager?.IsConversationInProgress == true || Context.OpenWorldCampaignContext.InPlayerFight) return false;
                var menu = Campaign.Current.CurrentMenuContext;
                return menu == null || SettlementPresence.IsHiddenVisitMenu(menu);
            }

            public bool Interact(Agent player, IFocusable target) => target is Agent a && Instance != null && Instance.Open(Instance.TownOf(a));
        }
    }
}
