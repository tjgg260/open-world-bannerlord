using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Menus;
using HarmonyLib;
using SandBox;
using SandBox.Missions.MissionLogics;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Settlements.Locations;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Quests
{
    /// <summary>
    /// Alleys in place (VC4; AlleyCampaignBehavior). A town's alleys are areas of its centre (CommonAreaMarker N, 12 m),
    /// listed by tools/world/alley_areas.py in native_alleys_&lt;world&gt;.tsv.
    /// <list type="bullet">
    /// <item><b>The gangs stand in their alleys:</b> the cast's spots within an area are that alley's (`alley_N`), as
    /// MissionAgentHandler re-keys the npc_common / sp_guard / sp_notable points around each AreaMarker
    /// (SettlementPeople.UsableSpots calls <see cref="Retag"/>). Family Feud's village thugs stand at `alley_2` the same
    /// way.</item>
    /// <item><b>Taking an alley over</b> is native: <see cref="WorldAlleyHandler"/> (a MissionAlleyHandler) joins the
    /// world for a town or village visit. A thug walks up and talks (MissionConversationLogic), "start the fight" calls
    /// its StartCommonAreaBattle, which is a MissionFightHandler street fight (WorldFightHandler), and the win offers to
    /// take the alley over (the native inquiry and party screen).</item>
    /// <item><b>Defending your alley</b> (CampaignMission.OpenAlleyFightMission, from the manage_alley menu after the
    /// talk with the attacking gang's leader) is fought on the spot: the alley's roster round the player, the attackers
    /// 15-20 m off, as one street fight; the falls come off the rosters as AlleyFightMissionHandler takes them, and the
    /// manage_alley menu then reads the outcome as it does after the mission.</item>
    /// <item><b>The way into your alley's menu</b> (the hidden town menu's "Go to alley"): "Manage the alley" on your
    /// alley's people.</item>
    /// </list>
    /// </summary>
    public sealed class WorldAlleys : MissionLogic
    {
        public sealed class Area
        {
            public int Index;
            public Vec3 Centre;
            public float Radius;
        }

        public static WorldAlleys Instance => Mission.Current?.GetMissionBehavior<WorldAlleys>();

        private static Dictionary<string, List<Area>> _table;
        private static readonly HashSet<string> AreaTags = new HashSet<string> { "npc_common", "npc_common_limited", "sp_guard", "sp_guard_unarmed", "sp_notable" };

        public static int Retagged, Defences, HandlersAdded;
        public static string LastDefence = "";

        /// <summary>A settlement's alley areas (empty if none, or no table).</summary>
        public static List<Area> Areas(string settlementId)
        {
            if (_table == null)
            {
                // alleys_preload: the read started at the world's start (waited for here only if it is somehow still running)
                System.Threading.Tasks.Task<Dictionary<string, List<Area>>> pre = _preload;
                _preload = null;
                if (pre != null)
                {
                    try { _table = pre.Result; }
                    catch (Exception e) { Log.Info($"quests: the alley table's preload failed ({e.GetBaseException().Message}); read now"); }
                }
                if (_table == null) _table = Load(TablePath());
            }
            return settlementId != null && _table.TryGetValue(settlementId, out List<Area> l) ? l : new List<Area>();
        }

        private static System.Threading.Tasks.Task<Dictionary<string, List<Area>>> _preload;

        private static string TablePath() => System.IO.Path.Combine(WorldData.Root, $"native_alleys_{Mission.Current?.SceneName}.tsv");

        /// <summary>alleys_preload: the table is read and parsed on a worker as the world starts, not on the first visit's
        /// frame (the first village entry of a session: one 124 ms frame, run 20261114_220815, the table read inside it).</summary>
        public override void AfterStart()
        {
            base.AfterStart();
            if (!BattleSettings.AlleysPreload || !QuestScenes.Enabled || _table != null || _preload != null) return;   // (the visits read it only for quest scenes)
            string path = TablePath();   // (the scene name on the main thread)
            _preload = System.Threading.Tasks.Task.Run(() => Load(path));
        }

        private static Dictionary<string, List<Area>> Load(string path)
        {
            var t = new Dictionary<string, List<Area>>();
            if (!File.Exists(path))
            {
                Log.Info($"quests: no {System.IO.Path.GetFileName(path)} (tools/world/alley_areas.py) -- the gangs stand anywhere in town");
                return t;
            }
            var inv = CultureInfo.InvariantCulture;
            foreach (string line in File.ReadLines(path))
            {
                string[] f = line.Split('\t');
                if (f.Length < 6) continue;
                if (!t.TryGetValue(f[0], out List<Area> l)) t[f[0]] = l = new List<Area>();
                l.Add(new Area
                {
                    Index = int.Parse(f[1], inv),
                    Centre = new Vec3(float.Parse(f[2], inv), float.Parse(f[3], inv), float.Parse(f[4], inv)),
                    Radius = float.Parse(f[5], inv),
                });
            }
            Log.Info($"quests: {t.Values.Sum(l => l.Count)} alley areas in {t.Count} settlements");
            return t;
        }

        /// <summary>A spot's tags as the alley's (`alley_N` only: native takes the point out of its other lists), when it
        /// is a point an AreaMarker takes within its radius; else null.</summary>
        public static string[] Retag(List<Area> areas, Vec3 at, string[] tags)
        {
            if (areas.Count == 0 || tags.Contains("hold_tag_always") || !tags.Any(AreaTags.Contains)) return null;
            // A spot with a role of its own (sp_blacksmith, sp_merchant, ...) keeps it: retagged, Epicrotea's smith had
            // nowhere to stand and was never spawned (integration run 2026-10-19).
            if (tags.Any(t => t.StartsWith("sp_") && !AreaTags.Contains(t))) return null;
            foreach (Area a in areas)
            {
                if (a.Centre.DistanceSquared(at) > a.Radius * a.Radius) continue;
                Retagged++;
                return new[] { $"alley_{a.Index}" };
            }
            return null;
        }

        // ---------------------------------------------------------------- the visit: a MissionAlleyHandler in the world

        private WorldAlleyHandler _handler;

        private static bool _hooked;

        public static void Hook()
        {
            if (_hooked) return;
            _hooked = true;
            People.SettlementPeople.Populated += s => Instance?.OnVisitBegins(s);
            Settlements.SettlementPresence.LeftSettlement += s => Instance?.OnVisitEnds();
            InteractionHub.RegisterFirst(new AlleyHandler());
        }

        private void OnVisitBegins(Settlement s)
        {
            if (!(s.IsTown || s.IsVillage) || _handler != null || Mission.GetMissionBehavior<MissionAlleyHandler>() != null) return;
            CrashTrail.Step("alleys: new handler");
            _handler = new WorldAlleyHandler();
            CrashTrail.Step("alleys: AddMissionBehavior");
            Mission.AddMissionBehavior(_handler);
            CrashTrail.Step("alleys: OnBehaviorInitialize");
            _handler.OnBehaviorInitialize();
            CrashTrail.Step("alleys: AfterStart");
            _handler.AfterStart();
            CrashTrail.Step("alleys: handler in");
            HandlersAdded++;
            Log.Info($"quests: {s.Name}'s alleys -- MissionAlleyHandler in the world ({Areas(s.StringId).Count} areas, {s.Alleys?.Count ?? 0} alleys)");
        }

        private void OnVisitEnds()
        {
            if (_handler == null) return;
            if (_handler.Mission != null) Mission.RemoveMissionBehavior(_handler);
            _handler = null;
        }

        // ---------------------------------------------------------------- defending your alley

        private TroopRoster _mine, _theirs;
        private readonly List<Agent> _spawned = new List<Agent>();
        private readonly HashSet<Agent> _mineAgents = new HashSet<Agent>(), _theirAgents = new HashSet<Agent>();
        private bool _defending;
        private float _cleanupAt = -1f, _t;

        public bool Defending => _defending;

        internal static bool AlleyFightPrefix(string scene, int upgradeLevel, Location location, TroopRoster playerSideTroops, TroopRoster rivalSideTroops, ref IMission __result)
        {
            WorldAlleys w = Instance;
            if (w == null) return true;   // (QuestScenes' prefix: in the open world, not re-entered)
            try
            {
                if (!w.BeginDefence(playerSideTroops, rivalSideTroops)) return true;
                __result = Mission.Current;
                return false;
            }
            catch (Exception e)
            {
                Log.Info($"quests: the alley defence in place failed, let through: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                return true;
            }
        }

        private bool BeginDefence(TroopRoster mine, TroopRoster theirs)
        {
            Agent me = Agent.Main;
            WorldFightHandler fights = WorldFightHandler.Instance;
            Settlement s = Settlement.CurrentSettlement;
            if (me == null || !me.IsActive() || fights == null || fights.IsThereActiveFight() || _defending || s == null ||
                Settlements.SettlementPresence.Instance?.Inside != s || Context.OpenWorldCampaignContext.InPlayerFight)
            {
                Log.Info("quests: OpenAlleyFightMission let through (no visit to fight it in, or a fight is on)");
                return false;
            }
            if (Interiors.Interiors.IsInside) Interiors.Interiors.Exit();
            _mine = mine;
            _theirs = theirs;
            _mineAgents.Clear();
            _theirAgents.Clear();
            _spawned.Clear();
            Vec2 look = me.LookDirection.AsVec2.Normalized();
            // The alley's own people already standing there fight as themselves; the rest of its roster comes in round
            // the player.
            List<Agent> standing = People.SettlementPeople.Instance?.People.Select(p => p.Agent)
                .Where(a => a != null && a.IsActive() && a.GetComponent<CampaignAgentComponent>()?.AgentNavigator?.MemberOfAlley?.Owner == Hero.MainHero).ToList() ?? new List<Agent>();
            var mineSide = new List<Agent> { me };
            foreach (TroopRosterElement e in mine.GetTroopRoster())
            {
                if (e.Character == null || e.Character == CharacterObject.PlayerCharacter) continue;
                int n = e.Number - e.WoundedNumber;
                foreach (Agent a in standing.Where(x => x.Character == e.Character).Take(n).ToList())
                {
                    mineSide.Add(a);
                    _mineAgents.Add(a);
                    standing.Remove(a);
                    n--;
                }
                for (int i = 0; i < n; i++) mineSide.Add(SpawnAt(e.Character, Around(me.Position, 2f, 6f), look, true));
            }
            Vec3 far = Away(me, look, 17f);
            var theirSide = new List<Agent>();
            foreach (TroopRosterElement e in theirs.GetTroopRoster())
            {
                if (e.Character == null) continue;
                for (int i = 0; i < e.Number - e.WoundedNumber; i++) theirSide.Add(SpawnAt(e.Character, Around(far, 0.5f, 4f), -look, false));
            }
            mineSide.RemoveAll(a => a == null);
            theirSide.RemoveAll(a => a == null);
            if (theirSide.Count == 0)
            {
                Log.Info("quests: the attacking gang has nobody to send -- the alley holds");
                foreach (Agent a in _spawned) a.FadeOut(true, false);
                return false;
            }
            _defending = true;
            Defences++;
            LastDefence = $"{s.Name}: {mineSide.Count} defending against {theirSide.Count}";
            Log.Info($"quests: alley defence in place -- {LastDefence}");
            fights.StartCustomFight(mineSide, theirSide, false, false, OnDefenceOver);
            // The manage_alley menu that opened the fight is shown over the world: the visit's hidden menu while it lasts
            // (native's mission covers it), manage_alley again afterwards to read the result.
            QuestScenes.Instance?.Defer(() => { if (_defending) GameMenu.SwitchToMenu(NativeMenuAction.VisitMenu(s) ?? "town"); });
            return true;
        }

        private Vec3 Around(Vec3 centre, float min, float max)
        {
            WorldPosition wp = new WorldPosition(Mission.Scene, centre);
            Vec2 p = Mission.GetRandomPositionAroundPoint(wp.GetNavMeshVec3(), min, max).AsVec2;
            return new WorldPosition(Mission.Scene, new Vec3(p.x, p.y, centre.z + 1f)).GetGroundVec3();
        }

        private Vec3 Away(Agent me, Vec2 look, float d)
        {
            WorldPosition from = me.GetWorldPosition();
            Vec3 at = Mission.Scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref from, me.Position.AsVec2 + look * d);
            return at.IsValid ? at : me.Position;
        }

        private Agent SpawnAt(CharacterObject c, Vec3 at, Vec2 dir, bool mine)
        {
            try
            {
                Vec2 d = dir.LengthSquared > 1e-4f ? dir.Normalized() : new Vec2(0f, 1f);
                var data = new AgentBuildData(c).TroopOrigin(new SimpleAgentOrigin(c)).InitialPosition(in at).InitialDirection(in d)
                    .NoHorses(true).CivilianEquipment(false).Controller(AgentControllerType.AI)
                    .Team(mine ? Mission.PlayerTeam : WorldFightHandler.Instance?.QuestEnemy);
                Agent a = Mission.SpawnAgent(data);
                a.FadeIn();
                a.WieldInitialWeapons(Agent.WeaponWieldActionType.Instant);
                a.SetWatchState(Agent.WatchState.Alarmed);
                _spawned.Add(a);
                (mine ? _mineAgents : _theirAgents).Add(a);
                return a;
            }
            catch (Exception e)
            {
                Log.Info($"quests: spawning {c?.Name} for the alley fight failed: {e.GetType().Name}: {e.Message}");
                return null;
            }
        }

        public override void OnAgentRemoved(Agent affected, Agent affector, AgentState state, KillingBlow blow)
        {
            if (!_defending) return;
            // AlleyFightMissionHandler.OnAgentRemoved: whoever falls comes off the roster (the alley's roster is the real one).
            var c = affected.Character as CharacterObject;
            if (_mineAgents.Remove(affected) && c != null && _mine != null && state != AgentState.Active) _mine.RemoveTroop(c);
            else if (_theirAgents.Remove(affected) && c != null && _theirs != null && state != AgentState.Active) _theirs.RemoveTroop(c);
            if (WorkerMarshal.IsMain(affected)) Campaign.Current.GetCampaignBehavior<TaleWorlds.CampaignSystem.CampaignBehaviors.IAlleyCampaignBehavior>()?.OnPlayerDiedInMission();
        }

        private void OnDefenceOver(bool won)
        {
            Log.Info($"quests: the alley defence is over -- {(won ? "held" : "lost")}; the alley's roster now {_mine?.TotalManCount ?? 0}");
            _defending = false;
            _cleanupAt = _t + 4f;
            QuestScenes.Instance?.Defer(() =>
            {
                try { GameMenu.SwitchToMenu("manage_alley"); }   // its init reads _waitForBattleResults: won or lost
                catch (Exception e) { Log.Info($"quests: manage_alley after the fight failed: {e.GetType().Name}: {e.Message}"); }
            });
        }

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (_cleanupAt > 0f && _t > _cleanupAt)
            {
                _cleanupAt = -1f;
                foreach (Agent a in _spawned) if (a.IsActive()) a.FadeOut(true, false);
                _spawned.Clear();
                _mineAgents.Clear();
                _theirAgents.Clear();
            }
        }

        // ---------------------------------------------------------------- the way into your alley's menu

        private sealed class AlleyHandler : IInteractionHandler
        {
            public string Id => "alley";

            public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
            {
                verb = new TextObject("{=VkOtMe5a}Go to alley");
                if (!QuestScenes.Enabled || !(target is Agent a) || a == player || !a.IsActive() || Instance == null) return false;
                if (Mission.Current.Mode == MissionMode.Battle || Campaign.Current.ConversationManager.IsConversationInProgress) return false;
                Alley alley = a.GetComponent<CampaignAgentComponent>()?.AgentNavigator?.MemberOfAlley;
                return alley != null && alley.Owner == Hero.MainHero && Settlements.SettlementPresence.IsHiddenVisitMenu(Campaign.Current.CurrentMenuContext) &&
                       NativeMenuAction.Available("town", "manage_alley");
            }

            public bool Interact(Agent player, IFocusable target) => NativeMenuAction.Run("town", "manage_alley");
        }
    }

    /// <summary>
    /// Native MissionAlleyHandler for a visit in the world. Native caches the alleys' thugs on its first tick, when a town
    /// mission's people all stand; the world's cast comes in over a few seconds, so the cache is kept up here, from the
    /// visit's cast only, each second. Its guard list (the fight ends when the player runs to one) is the visit's guards
    /// only: in the world every soldier of every party nearby is a Soldier too.
    /// </summary>
    public sealed class WorldAlleyHandler : MissionAlleyHandler
    {
        private static readonly AccessTools.FieldRef<MissionAlleyHandler, Dictionary<Agent, AgentNavigator>> Thugs =
            AccessTools.FieldRefAccess<MissionAlleyHandler, Dictionary<Agent, AgentNavigator>>("_rivalThugAgentsAndAgentNavigators");
        private static readonly AccessTools.FieldRef<MissionAlleyHandler, Dictionary<Alley, bool>> Triggered =
            AccessTools.FieldRefAccess<MissionAlleyHandler, Dictionary<Alley, bool>>("_conversationTriggeredAlleys");
        private static readonly AccessTools.FieldRef<MissionAlleyHandler, bool> CachesReady =
            AccessTools.FieldRefAccess<MissionAlleyHandler, bool>("_agentCachesInitialized");
        private static readonly AccessTools.FieldRef<List<Agent>> Guards = AccessTools.StaticFieldRefAccess<List<Agent>>(AccessTools.Field(typeof(MissionAlleyHandler), "_guardAgents"));

        private float _scan;
        private bool _nearTrader;
        private static readonly HashSet<Occupation> Traders = new HashSet<Occupation>
        {
            Occupation.Merchant, Occupation.GoodsTrader, Occupation.Weaponsmith, Occupation.Armorer, Occupation.HorseTrader,
            Occupation.Blacksmith, Occupation.ShopWorker, Occupation.Tavernkeeper,
        };
        private int _guardsSeen = -1, _failures;
        public static int ThugTalks;
        public int ThugCount => Thugs(this)?.Count ?? 0;

        public override void OnMissionTick(float dt)
        {
            if ((_scan -= dt) <= 0f)
            {
                _scan = 1f;
                Rescan();
            }
            List<Agent> guards = Guards();
            // Native's Battle-mode check (the player ran off, or to a guard: the fight ends) is for its own street fight
            // only: in the world Battle mode is also a field battle's. Its guard list outlives the fight it was made for.
            if (Mission.Mode == MissionMode.Battle && WorldFightHandler.Instance?.IsThereActiveFight() != true)
            {
                guards?.Clear();
                _guardsSeen = 0;
                return;
            }
            if (guards != null && guards.Count != _guardsSeen)
            {
                People.SettlementPeople people = People.SettlementPeople.Instance;
                guards.RemoveAll(a => people?.Of(a) == null);
                _guardsSeen = guards.Count;
            }
            bool talking = Campaign.Current.ConversationManager.IsConversationFlowActive;
            // A menu shown over the world (waiting in town, the visit's own menus): in native no town mission runs under
            // a menu, so no thug walks up. Here one did and broke the player's wait (play:all pacing, 2026-10-19 15:57).
            if (!talking && OpenWorldMenuView.Instance?.MenuViewContext != null) return;
            // Nor while the town's guards are on the player or one walks up to arrest them (town fights).
            Society.LawLogic law = Society.LawLogic.Instance;
            if (!talking && law != null && (law.InTownFight || law.ArrestGuard != null)) return;
            // Nor while the player trades: at a merchant's or a smith's stall, or in a trade screen over the world.
            if (!talking && _nearTrader) return;
            try
            {
                base.OnMissionTick(dt);
            }
            catch (Exception e)
            {
                if (_failures++ < 5) Log.Info($"quests: the alley handler's tick threw {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
            }
            if (!talking && Campaign.Current.ConversationManager.IsConversationFlowActive)
            {
                ThugTalks++;
                Log.Info($"quests: a thug walked up to talk ({Campaign.Current.ConversationManager.OneToOneConversationAgent?.Character?.Name})");
            }
        }

        private void Rescan()
        {
            Agent me = Agent.Main;
            _nearTrader = me != null && People.SettlementPeople.Instance?.People.Any(p => p.Agent != null && p.Agent.IsActive() &&
                p.Character?.Character != null && Traders.Contains(p.Character.Character.Occupation) && (p.Agent.Position - me.Position).LengthSquared < 64f) == true;
            if (Triggered(this) == null) Triggered(this) = new Dictionary<Alley, bool>();
            CachesReady(this) = true;
            Dictionary<Agent, AgentNavigator> thugs = Thugs(this);
            if (thugs == null) return;
            foreach (Agent gone in thugs.Keys.Where(a => !a.IsActive()).ToList()) thugs.Remove(gone);
            People.SettlementPeople people = People.SettlementPeople.Instance;
            if (people == null) return;
            foreach (People.SettlementPeople.Person p in people.People)
            {
                Agent a = p.Agent;
                if (a == null || !a.IsActive() || thugs.ContainsKey(a)) continue;
                AgentNavigator nav = a.GetComponent<CampaignAgentComponent>()?.AgentNavigator;
                Alley alley = nav?.MemberOfAlley;
                if (alley == null || alley.Owner == Hero.MainHero) continue;
                thugs[a] = nav;
                if (!Triggered(this).ContainsKey(alley)) Triggered(this)[alley] = false;
            }
        }
    }
}
