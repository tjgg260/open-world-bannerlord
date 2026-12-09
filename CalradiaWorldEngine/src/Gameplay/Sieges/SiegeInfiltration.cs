using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Sieges.Breach;
using HarmonyLib;
using TaleWorlds.CampaignSystem.Actions;
using SandBox;
using SandBox.Missions.AgentBehaviors;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Siege;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using CampaignSettlement = TaleWorlds.CampaignSystem.Settlements.Settlement;

namespace CalradiaWorldEngine.Gameplay.Sieges
{
    /// <summary>
    /// Stealth sieges (siege_infiltration; tools/re/SIEGE_WISHLIST.md 1, SIEGE_WISHLIST_PLAN S2-S7): at night, in the
    /// player's own siege, slipping over the walls of the besieged settlement.
    /// <list type="bullet">
    /// <item><b>The way in:</b> on foot and crouched at the foot of a wall stretch (<see cref="WallProbe"/>: the wall walk
    ///   above, the ground at the foot), the use key throws a rope: the player is up on the wall walk. The same at the
    ///   rope's top takes them back down; an opened gate is a way out too.</item>
    /// <item><b>The watch:</b> the garrison's men (from its roster: one per 25, 4 to 14) stand on the wall walks and inside
    ///   the gate as sentries with native's alarm AI (AlarmedBehaviorGroup with CautiousBehavior, as the hideouts' camps
    ///   and HideoutMissionController arm theirs): sight cones, light, the player's crouch and sound. They come when the
    ///   player first climbs in and go at dawn or when the player leaves.</item>
    /// <item><b>What can be done inside</b>, each once a night, with the use key: at the gate, unbar it
    ///   (<see cref="SiegeStealthEffects.OpenGateForNextAssault"/>: the next assault starts with the outer gate open);
    ///   by a defender engine on the walls, burn it (<see cref="SiegeStealthEffects.SabotageEngine"/>, native's
    ///   SiegeEvent.BreakSiegeEngine); at the town's middle, spoil the granary (a third of the food stocks).</item>
    /// <item><b>Takedowns:</b> a sentry killed or knocked out comes off the garrison's roster (killed, or wounded).</item>
    /// <item>At the lord's hall door, <b>take the commander</b> (the governor, else a lord of the town who is there):
    ///   a Roguery chance; taken, they are the player's prisoner (TakePrisonerAction), failed, the watch is roused. At the
    ///   prison door, <b>free the prisoners</b>: the captive heroes of the player's clan and kingdom escape
    ///   (EndCaptivityAction.ApplyByEscape).</item>
    /// <item><b>Line of sight:</b> native's alarm AI weighs the view cone, distance, light and crouch, but nothing in
    ///   between (SIEGE_WISHLIST 1: "no line of sight natively"). A postfix on AlarmedBehaviorGroup.GetVisualFactor
    ///   zeroes a siege sentry's sight of the player when a ray from his eyes to the player's is blocked (walls, houses,
    ///   carts). The rays are cast here on the main thread, a few times a second per sentry; the postfix only reads them
    ///   (the alarm AI may tick on worker threads).</item>
    /// <item><b>Spotted:</b> one sentry's alarm rouses them all: they fight the player, and nothing more can be done
    ///   this night; the failed infiltration costs 5 renown. Getting out is the player's affair.</item>
    /// </list>
    /// Decisions taken where the plan left them open: being spotted costs the night's work, the fight and 5 renown; the AI
    /// does not infiltrate; the granary loses a third.
    /// </summary>
    public sealed class SiegeInfiltration : MissionLogic
    {
        private const float FootReach = 5f, ObjectiveReach = 5f, LeaveBeyond = 260f;

        private string _id;
        private bool _inside, _roused, _alarmCounted;
        private BreachSpot _rope;
        private Team _watchTeam;
        private readonly Dictionary<Agent, CharacterObject> _sentries = new Dictionary<Agent, CharacterObject>();
        private readonly HashSet<string> _doneTonight = new HashSet<string>();
        private float _scan, _hintAt = -100f, _t;
        private int _night = -1;

        /// <summary>Main-thread line-of-sight verdicts, sentry -> sees the player (copy-on-write: the alarm AI's postfix reads
        /// them, maybe from a worker thread).</summary>
        private static volatile Dictionary<Agent, bool> _sight = new Dictionary<Agent, bool>();
        internal static readonly bool WorldStateSight = WorldStatics.Register("SiegeInfiltration._sight", () => _sight = new Dictionary<Agent, bool>(), () => _sight.Count);
        private static bool _patched;
        private float _sightAt;

        public static int Climbs { get; private set; }
        public static int Alarms { get; private set; }
        public static int Takedowns { get; private set; }

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (!BattleSettings.SiegeInfiltration || Campaign.Current == null) return;
            Agent me = Mission.MainAgent;
            try
            {
                CampaignSettlement s = MobileParty.MainParty?.BesiegedSettlement;
                bool night = CampaignTime.Now.IsNightTime;
                if (_id != null && (s == null || s.StringId != _id || !night || SiegeModule.FightRunning || me == null || !me.IsActive() || Far(me, s)))
                {
                    End(s == null || s.StringId != _id ? "the siege is over" : !night ? "dawn" : SiegeModule.FightRunning ? "the assault" : "the player left");
                    return;
                }
                if (s == null || !night || SiegeModule.FightRunning || me == null || !me.IsActive() || me.HasMount) return;
                int nightNo = (int)CampaignTime.Now.ToDays;
                if (nightNo != _night && CampaignTime.Now.CurrentHourInDay > 12f)
                {
                    _night = nightNo;
                    _doneTonight.Clear();
                    _roused = false;
                    _alarmCounted = false;
                }
                if (_id != null) WatchTick(me);
                bool use = Mission.InputManager != null && Mission.InputManager.IsGameKeyPressed(13) && Interaction.InteractionHub.Instance?.Focused == null;
                if (!use && (_scan -= dt) > 0f) return;
                _scan = 0.5f;
                SiegeLayer layer = CampaignAssault.Instance?.LayerOf(s.StringId);
                if (layer == null || !layer.Loaded) return;
                if (_inside) Inside(me, s, layer, use);
                else Outside(me, s, layer, use);
            }
            catch (Exception e)
            {
                Log.Info($"siege infiltration: {e.GetType().Name}: {e.Message}");
                End("an error");
            }
        }

        // ---- The way in and out ----------------------------------------------------------------------------------------

        private void Outside(Agent me, CampaignSettlement s, SiegeLayer layer, bool use)
        {
            if (!me.CrouchMode) return;
            BreachSpot spot = WallProbe.Probe(Mission, layer, me.Position.AsVec2);
            if (spot == null || !spot.Walk.IsValid || !spot.Foot.IsValid || spot.Foot.AsVec2.Distance(me.Position.AsVec2) > FootReach) return;
            if (!use)
            {
                Hint("A wall in the dark: press the use key to throw a rope and climb it.");
                return;
            }
            _rope = spot;
            _inside = true;
            Climbs++;
            me.TeleportToPosition(spot.Walk);
            Log.Info($"siege infiltration: over the wall of {s.Name} at ({spot.Walk.x:F0},{spot.Walk.y:F0},{spot.Walk.z:F1}) -- a {spot.Height:F1} m wall, {spot.Side} side");
            Say($"You climb the wall of {s.Name} by rope. Stay low and out of the light.");
            if (_id == null) Begin(s, layer);
        }

        private void Inside(Agent me, CampaignSettlement s, SiegeLayer layer, bool use)
        {
            Vec2 at = me.Position.AsVec2;
            // Back down the rope.
            if (_rope != null && _rope.Walk.AsVec2.Distance(at) < 3f && Math.Abs(_rope.Walk.z - me.Position.z) < 2.5f)
            {
                if (!use) { Hint("Your rope: press the use key to climb back down."); return; }
                me.TeleportToPosition(_rope.Foot);
                _inside = false;
                Log.Info($"siege infiltration: back down the rope at {s.Name}");
                Say("You slip back down the rope.");
                return;
            }
            if (_roused) return;
            var sp = Settlements.SettlementPresence.Instance;
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            Vec2 centre = loader?.Centre(s.StringId) ?? Vec2.Invalid;
            // The gate: from inside, by the outer gate.
            if (!_doneTonight.Contains("gate") && sp != null && sp.GateOf(s, out Vec2 c0, out Vec2 gate) && gate.Distance(at) < ObjectiveReach + 3f)
            {
                if (!use) { Hint("The gate's bar: press the use key to unbar it for the assault."); return; }
                _doneTonight.Add("gate");
                bool done = SiegeStealthEffects.OpenGateForNextAssault(s);
                Say(done ? "You lift the bar and wedge the gate: it will stand open when your men storm the walls." : "The gate will not budge.");
                return;
            }
            // A defender engine on the walls.
            if (!_doneTonight.Contains("engine"))
            {
                SiegeWeapon engine = layer.Objects.OfType<SiegeWeapon>().Where(w => w is RangedSiegeWeapon && !w.IsDestroyed)
                    .OrderBy(w => w.GameEntity.GlobalPosition.AsVec2.Distance(at)).FirstOrDefault();
                if (engine != null && engine.GameEntity.GlobalPosition.Distance(me.Position) < ObjectiveReach)
                {
                    if (!use) { Hint("A siege engine: press the use key to set it alight."); return; }
                    _doneTonight.Add("engine");
                    SiegeEngineType type = DefenderEngineType(s.SiegeEvent);
                    bool done = type != null && SiegeStealthEffects.SabotageEngine(s, BattleSideEnum.Defender, type);
                    Say(done ? "The engine catches and burns: the defenders have one less." : "You cannot get a fire going here.");
                    return;
                }
            }
            // The commander, at the lord's hall door.
            var hall = Interiors.Interiors.DoorFrame(s.StringId, "lordshall");
            if (!_doneTonight.Contains("commander") && hall.HasValue && hall.Value.Door.Distance(me.Position) < ObjectiveReach)
            {
                Hero target = Commander(s);
                if (target != null)
                {
                    if (!use) { Hint($"The lord's hall: {target.Name} sleeps inside. Press the use key to seize them."); return; }
                    _doneTonight.Add("commander");
                    int roguery = Hero.MainHero.GetSkillValue(DefaultSkills.Roguery);
                    float chance = MathF.Clamp(0.3f + roguery / 400f, 0.3f, 0.85f);
                    bool taken = MBRandom.RandomFloat < chance;
                    Log.Info($"siege infiltration: {target.Name} in {s.Name}'s hall -- roguery {roguery}, chance {chance:P0}: {(taken ? "taken" : "failed")}");
                    if (taken)
                    {
                        TakePrisonerAction.Apply(PartyBase.MainParty, target);
                        Say($"You drag {target.Name} out of bed, bound and gagged: your prisoner now.");
                    }
                    else Rouse($"{target.Name} cried out");
                    return;
                }
            }
            // The prisoners, at the prison door.
            var prison = Interiors.Interiors.DoorFrame(s.StringId, "prison");
            if (!_doneTonight.Contains("prisoners") && prison.HasValue && prison.Value.Door.Distance(me.Position) < ObjectiveReach)
            {
                List<Hero> ours = Captives(s);
                if (ours.Count > 0)
                {
                    if (!use) { Hint($"The prison: {ours.Count} of your people are held here. Press the use key to free them."); return; }
                    _doneTonight.Add("prisoners");
                    foreach (Hero h in ours)
                    {
                        try { EndCaptivityAction.ApplyByEscape(h, Hero.MainHero); } catch (Exception e) { Log.Info($"siege infiltration: freeing {h.Name} failed: {e.Message}"); }
                    }
                    Log.Info($"siege infiltration: {ours.Count} captives freed from {s.Name}'s prison ({string.Join(", ", ours.Select(h => h.Name.ToString()))})");
                    Say($"You break the locks: {string.Join(", ", ours.Select(h => h.Name.ToString()))} slip out into the night.");
                    return;
                }
            }
            // The granary: the town's middle.
            if (!_doneTonight.Contains("granary") && centre.IsValid && centre.Distance(at) < 25f && s.Town != null)
            {
                if (!use) { Hint("The stores: press the use key to spoil the grain."); return; }
                _doneTonight.Add("granary");
                float before = s.Town.FoodStocks;
                s.Town.FoodStocks = before * 2f / 3f;
                Log.Info($"siege infiltration: {s.Name}'s granary spoiled ({before:F0} -> {s.Town.FoodStocks:F0})");
                Say($"You foul the grain stores of {s.Name}.");
            }
        }

        /// <summary>Whom the hall holds tonight: the governor, else a lord of the town's side who is in it.</summary>
        private static Hero Commander(CampaignSettlement s)
        {
            Hero g = s.Town?.Governor;
            if (g != null && g.IsAlive && !g.IsPrisoner && g.CurrentSettlement == s) return g;
            return s.Parties.Select(p => p.LeaderHero).FirstOrDefault(h => h != null && h != Hero.MainHero && h.IsAlive && !h.IsPrisoner && h.MapFaction == s.MapFaction);
        }

        /// <summary>The captive heroes of the player's clan or kingdom held in this settlement's prison.</summary>
        private static List<Hero> Captives(CampaignSettlement s)
        {
            IFaction mine = Hero.MainHero.MapFaction;
            return s.Party?.PrisonRoster?.GetTroopRoster().Where(e => e.Character.IsHero && e.Character.HeroObject != null)
                       .Select(e => e.Character.HeroObject)
                       .Where(h => h.Clan == Clan.PlayerClan || (mine != null && h.MapFaction == mine)).ToList() ?? new List<Hero>();
        }

        /// <summary>One of the defenders' deployed ranged engines (what BreakSiegeEngine takes for the type).</summary>
        private static SiegeEngineType DefenderEngineType(SiegeEvent siege)
        {
            ISiegeEventSide d = siege?.GetSiegeEventSide(BattleSideEnum.Defender);
            return d?.SiegeEngines?.DeployedSiegeEngines.FirstOrDefault(e => e != null && e.IsActive && e.SiegeEngine != null && e.SiegeEngine.IsRanged)?.SiegeEngine;
        }

        // ---- The watch -------------------------------------------------------------------------------------------------

        private void Begin(CampaignSettlement s, SiegeLayer layer)
        {
            _id = s.StringId;
            PatchSight();
            TroopRoster garrison = s.Town?.GarrisonParty?.MemberRoster;
            int healthy = garrison?.TotalHealthyCount ?? 0;
            int n = Math.Max(4, Math.Min(14, healthy / 25));
            var troops = new List<CharacterObject>();
            if (garrison != null)
            {
                foreach (TroopRosterElement e in garrison.GetTroopRoster().Where(e => !e.Character.IsHero && e.Number - e.WoundedNumber > 0).OrderByDescending(e => e.Number))
                    for (int k = 0; k < Math.Min(e.Number - e.WoundedNumber, n) && troops.Count < n; k++) troops.Add(e.Character);
            }
            if (troops.Count == 0)
            {
                Log.Info($"siege infiltration: {s.Name} has no garrison to keep watch");
                return;
            }
            var posts = Posts(s, layer, troops.Count);
            Team team = WatchTeam();
            int placed = 0;
            for (int i = 0; i < troops.Count && i < posts.Count; i++)
            {
                Agent a = Sentry(troops[i], team, posts[i].At, posts[i].Facing);
                if (a == null) continue;
                _sentries[a] = troops[i];
                placed++;
            }
            Log.Info($"siege infiltration: {s.Name}'s watch -- {placed} sentries of {healthy} men (walls and gate)");
        }

        /// <summary>Posts on the wall walks (every few stretches, facing out) and inside the gate.</summary>
        private List<(Vec3 At, Vec2 Facing)> Posts(CampaignSettlement s, SiegeLayer layer, int n)
        {
            var posts = new List<(Vec3, Vec2)>();
            var sp = Settlements.SettlementPresence.Instance;
            if (sp != null && sp.GateOf(s, out Vec2 centre, out Vec2 gate) && (gate - centre).LengthSquared > 1f)
            {
                Vec2 inward = (centre - gate).Normalized();
                for (int k = 0; k < 2; k++)
                {
                    Vec2 p = gate + inward * (8f + 3f * k) + new Vec2(-inward.y, inward.x) * (k == 0 ? 2f : -2f);
                    var from = new WorldPosition(Mission.Scene, new Vec3(gate.x, gate.y, Mission.Scene.GetGroundHeightAtPosition(new Vec3(gate.x, gate.y, 500f))));
                    Vec3 end = Mission.Scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref from, p);
                    if (end.IsValid) posts.Add((end, -inward));
                }
            }
            var stretches = WallProbe.StretchesOf(layer);
            int step = Math.Max(1, stretches.Count / Math.Max(1, n - posts.Count));
            for (int i = 0; i < stretches.Count && posts.Count < n; i += step)
            {
                WallProbe.Stretch w = stretches[i];
                BreachSpot spot = WallProbe.ProbeStretch(Mission, layer, w, w.Centre.AsVec2);
                if (spot != null && spot.Walk.IsValid) posts.Add((spot.Walk, w.Outward));
            }
            return posts;
        }

        private Agent Sentry(CharacterObject troop, Team team, Vec3 at, Vec2 facing)
        {
            try
            {
                var data = new AgentBuildData(troop).Team(team).TroopOrigin(new SimpleAgentOrigin(troop)).InitialPosition(in at)
                    .InitialDirection(in facing).Controller(AgentControllerType.AI).NoHorses(true);
                Agent a = Mission.SpawnAgent(data);
                if (a == null) return null;
                if (a.HumanAIComponent == null) a.AddComponent(new HumanAIComponent(a));
                a.SetWatchState(Agent.WatchState.Patrolling);
                a.SetAgentFlags(a.GetAgentFlags() | AgentFlag.CanGetAlarmed);
                AgentNavigator nav = Alive.AlivePeople.NavigatorOf(a);
                nav?.AddBehaviorGroup<AlarmedBehaviorGroup>().AddBehavior<CautiousBehavior>();
                return a;
            }
            catch (Exception e)
            {
                Log.Info($"siege infiltration: a sentry ({troop?.StringId}) not posted: {e.GetType().Name}: {e.Message}");
                return null;
            }
        }

        /// <summary>The watch's team: hostile to the player's alone (native's alarm AI reacts to enemies only).</summary>
        private Team WatchTeam()
        {
            if (_watchTeam != null || Mission.PlayerTeam == null) return _watchTeam ?? Mission.DefenderTeam;
            _watchTeam = Mission.Teams.Add(BattleSideEnum.Defender, 0xFF3A4A6Au, 0xFF9AA0B0u, null, false, false, false);
            foreach (Team t in Mission.Teams)
            {
                if (t == _watchTeam) continue;
                t.SetIsEnemyOf(_watchTeam, false);
                _watchTeam.SetIsEnemyOf(t, false);
            }
            _watchTeam.SetIsEnemyOf(Mission.PlayerTeam, true);
            Mission.PlayerTeam.SetIsEnemyOf(_watchTeam, true);
            return _watchTeam;
        }

        private void WatchTick(Agent me)
        {
            if (_t - _sightAt >= 0.25f)
            {
                _sightAt = _t;
                var sight = new Dictionary<Agent, bool>();
                Vec3 eye = me.GetEyeGlobalPosition();
                foreach (Agent a in _sentries.Keys)
                {
                    if (!a.IsActive()) continue;
                    sight[a] = (a.Position - me.Position).LengthSquared > 3600f ? false : Ambush.Detection.LineOfSight(Mission.Scene, a.GetEyeGlobalPosition(), eye);
                }
                _sight = sight;
            }
            if (_roused) return;
            Agent seen = _sentries.Keys.FirstOrDefault(a => a.IsActive() && a.IsAlarmed());
            if (seen == null) return;
            Alarms++;
            Rouse($"spotted by {seen.Name}, {(seen.Position - me.Position).Length:F0} m away");
        }

        /// <summary>The watch roused (spotted, or a failed abduction): all sentries on the player; the night's work is over
        /// and the failure costs renown.</summary>
        private void Rouse(string why)
        {
            if (!_alarmCounted)
            {
                _alarmCounted = true;
                try { Clan.PlayerClan?.AddRenown(-5f); } catch (Exception) { }
            }
            _roused = true;
            foreach (Agent a in _sentries.Keys.Where(a => a.IsActive()))
            {
                a.SetWatchState(Agent.WatchState.Alarmed);
                a.SetAutomaticTargetSelection(true);
            }
            Log.Info($"siege infiltration: the watch at {_id} is roused ({why}); -5 renown");
            Say("You have been seen! The watch is roused.");
        }

        public override void OnAgentRemoved(Agent affected, Agent affector, AgentState state, KillingBlow blow)
        {
            if (affected == null || !_sentries.TryGetValue(affected, out CharacterObject troop)) return;
            _sentries.Remove(affected);
            if (state != AgentState.Killed && state != AgentState.Unconscious) return;
            try
            {
                TroopRoster garrison = CampaignSettlement.Find(_id)?.Town?.GarrisonParty?.MemberRoster;
                if (garrison == null || garrison.GetTroopRoster().All(e => e.Character != troop)) return;
                if (state == AgentState.Killed) garrison.AddToCounts(troop, -1);
                else garrison.WoundTroop(troop, 1);
                Takedowns++;
                Log.Info($"siege infiltration: a sentry ({troop.Name}) {(state == AgentState.Killed ? "killed" : "knocked out")} at {_id}");
            }
            catch (Exception e)
            {
                Log.Info($"siege infiltration: a takedown not recorded: {e.Message}");
            }
        }

        private void End(string why)
        {
            int n = 0;
            foreach (Agent a in _sentries.Keys.ToList())
            {
                if (!a.IsActive()) continue;
                try { a.FadeOut(true, true); n++; } catch (Exception) { }
            }
            _sentries.Clear();
            _sight = new Dictionary<Agent, bool>();
            if (_id != null) Log.Info($"siege infiltration: the night at {_id} ends ({why}); {n} sentries withdrawn, done: {(_doneTonight.Count > 0 ? string.Join(", ", _doneTonight) : "nothing")}");
            _id = null;
            _inside = false;
            _rope = null;
        }

        private static void PatchSight()
        {
            if (_patched || SiegeScope.Harmony == null) return;
            _patched = true;
            try
            {
                var target = AccessTools.Method(typeof(AlarmedBehaviorGroup), nameof(AlarmedBehaviorGroup.GetVisualFactor));
                SiegeScope.Harmony.Patch(target, postfix: new HarmonyMethod(typeof(SiegeInfiltration), nameof(SightPostfix)));
                Log.Info("siege infiltration: line of sight for the watch (AlarmedBehaviorGroup.GetVisualFactor postfix)");
            }
            catch (Exception e) { Log.Info($"siege infiltration: no line-of-sight patch: {e.Message}"); }
        }

        /// <summary>A siege sentry who cannot see the player past a wall does not see them (only the player, only our
        /// sentries; the verdicts come from the main thread).</summary>
        private static void SightPostfix(AlarmedBehaviorGroup __instance, Agent currentAgent, ref float __result, ref bool hasVisualOnEnemy)
        {
            if (__result <= 0f || currentAgent == null || currentAgent != Agent.Main) return;
            Dictionary<Agent, bool> sight = _sight;
            Agent owner = __instance?.OwnerAgent;
            if (owner == null || !sight.TryGetValue(owner, out bool sees) || sees) return;
            __result = 0f;
            hasVisualOnEnemy = false;
        }

        private bool Far(Agent me, CampaignSettlement s)
        {
            Vec2 c = Mission.GetMissionBehavior<NativeSettlementLoader>()?.Centre(s.StringId) ?? Vec2.Invalid;
            return c.IsValid && c.Distance(me.Position.AsVec2) > LeaveBeyond + (Mission.GetMissionBehavior<NativeSettlementLoader>()?.RadiusOf(s.StringId) ?? 0f);
        }

        private void Hint(string text)
        {
            if (_t - _hintAt < 15f) return;
            _hintAt = _t;
            InformationManager.DisplayMessage(new InformationMessage(text));
        }

        private static void Say(string text) => InformationManager.DisplayMessage(new InformationMessage(text));

        protected override void OnEndMission() => End("the world closes");
    }
}
