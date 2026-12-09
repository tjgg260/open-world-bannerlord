using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Arena;
using SandBox;
using SandBox.Missions.AgentBehaviors;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// Fist fights in the world (ALIVE_WORLD.md 4.4 and 6.6): native MissionFightHandler.StartFistFight's method, scoped.
    /// Native caches both fighters' MissionEquipment, sheathes, removes every weapon and gives them back at the end, and
    /// moves the sides to Mission.PlayerTeam / PlayerEnemyTeam with the mission in battle mode -- in the world there is no
    /// enemy team outside a battle and the mission mode belongs to the whole world. Here the sides go to two of the arena's
    /// teams (hostile only to each other), the mission mode stays, and nobody dies: every fighter is immortal and is out at
    /// a quarter of his health (knocked down: sits against the wall), so the player's world agent is never lost. A fight
    /// ends when a side is out, or after <see cref="Fight.MaxSeconds"/> (the watch breaks it up: no winner). Equipment,
    /// teams, mortality and watch state are put back.
    /// An immortal agent takes no health off at all (Agent.RegisterBlow, decompiled: <c>if (CurrentMortalityState == Immortal ...) num = 0</c>), so no blow of a fight
    /// ever brought anyone to a quarter and every fight ran out its clock (run 20261124_213543: 58 swings, "their health 400 -> 400, the player's 100 -> 100").
    /// fist_fights_damage: the blows' damage (the Blow's own InflictedDamage, which OnAgentHit still carries) is taken off the fighters' health here, never below 1, on the main thread.
    /// </summary>
    public sealed class FistFights : MissionLogic
    {
        public sealed class Fight
        {
            public readonly List<Agent> SideA = new List<Agent>(), SideB = new List<Agent>();
            public readonly List<Agent> Out = new List<Agent>();
            public readonly Dictionary<Agent, (Team Team, MissionEquipment Gear, Agent.MortalityState Mortality)> Old = new Dictionary<Agent, (Team, MissionEquipment, Agent.MortalityState)>();
            /// <summary>fist_fights_ai_fight: the AI fighters given native's FightBehavior, and whether it was ours to add (taken off again when the fight ends).</summary>
            public readonly Dictionary<Agent, bool> NativeFight = new Dictionary<Agent, bool>();
            /// <summary>fist_fights_ai_fight: what each AI fighter did (seated at the start, how close he came, his own swings and guards), logged at the end.</summary>
            public readonly Dictionary<Agent, Fighter> Watch = new Dictionary<Agent, Fighter>();
            public string Report = "";
            public float NextMeshLook;
            public float Started, MaxSeconds = 60f;
            public Action<int> OnEnd;           // 1 = side A won, 2 = side B won, 0 = broken up
            public bool Over;
            public int Winner;
            public string Name = "fight";
            public bool Armed;                  // a duel: weapons stay in hand (both sides immortal, out at a quarter health)
        }

        public sealed class Fighter
        {
            public bool SeatedAtStart, Stood, OnFloorAtStart;
            public float Dz, Closest = float.MaxValue, Stepped = -1f;
            public int Swings, Guards, Landed, Reached, MeshSeconds, Seconds;
            public Agent.ActionStage Last = Agent.ActionStage.None;
        }

        public const float OutAt = 0.25f;

        public static FistFights Instance => Mission.Current?.GetMissionBehavior<FistFights>();

        private readonly List<Fight> _fights = new List<Fight>();
        private float _t;

        // (OnAgentHit may arrive on an engine worker thread: it only reads this table and queues; the health is taken off in OnMissionTick, on the main thread.)
        private readonly ConcurrentDictionary<int, byte> _fighters = new ConcurrentDictionary<int, byte>();
        private readonly ConcurrentQueue<(int Victim, int Attacker, int Damage)> _hits = new ConcurrentQueue<(int, int, int)>();
        private int _hitsLogged, _aiHitsLogged;

        /// <summary>A man in a fight now, for the crowd's own watchdogs (the hit table's keys: no allocation).</summary>
        public bool InFight(Agent a) => a != null && !_fighters.IsEmpty && _fighters.ContainsKey(a.Index);

        /// <summary>Blows between two fighters seen, and the health taken off by fist_fights_damage, for tests and the log.</summary>
        public int HitsSeen { get; private set; }
        public float HealthTaken { get; private set; }

        public override void OnAgentHit(Agent affectedAgent, Agent affectorAgent, in MissionWeapon affectorWeapon, in Blow blow, in AttackCollisionData attackCollisionData)
        {
            if (affectedAgent == null || affectorAgent == null || _fighters.IsEmpty) return;
            if (!_fighters.ContainsKey(affectedAgent.Index) || !_fighters.ContainsKey(affectorAgent.Index) || affectedAgent.Index == affectorAgent.Index) return;
            _hits.Enqueue((affectedAgent.Index, affectorAgent.Index, blow.InflictedDamage));
        }

        private void TakeHits()
        {
            while (_hits.TryDequeue(out var h))
            {
                HitsSeen++;
                Agent victim = Mission.FindAgentWithIndex(h.Victim), attacker = Mission.FindAgentWithIndex(h.Attacker);
                if (victim == null || !victim.IsActive()) continue;
                Fight f = _fights.FirstOrDefault(x => !x.Over && (x.SideA.Contains(victim) || x.SideB.Contains(victim)));
                if (f == null || f.Out.Contains(victim)) continue;
                float before = victim.Health;
                bool byWatched = false;
                if (attacker != null && f.Watch.TryGetValue(attacker, out Fighter w))
                {
                    byWatched = true;
                    w.Reached++;                      // any blow of his that touched (a blocked one too)
                    if (h.Damage > 0) w.Landed++;
                }
                bool apply = BattleSettings.FistFightsDamage && h.Damage > 0;
                if (apply)
                {
                    victim.Health = CalradiaWorldEngine.Gameplay.Logic.FistFightRules.After(before, h.Damage);
                    HealthTaken += before - victim.Health;
                }
                // (the AI's blows have their own twelve lines: batch 4's twelve were all the player's, and 11 of the 23 blows went unlogged)
                if (byWatched ? _aiHitsLogged++ < 12 : _hitsLogged++ < 12)
                    Log.Info($"fist fights: {f.Name}: {attacker?.Name} hit {victim.Name} for {h.Damage}: health {before:F0} -> {victim.Health:F0}{(apply ? "" : h.Damage <= 0 ? " (a blow for nothing: blocked or glancing)" : " (fist_fights_damage 0: none taken, as an immortal man takes none)")}");
            }
        }

        public IReadOnlyList<Fight> Fights => _fights;
        public int Started { get; private set; }
        public int Ended { get; private set; }
        public bool Fighting(Agent a) => _fights.Any(f => !f.Over && (f.SideA.Contains(a) || f.SideB.Contains(a)));

        public Fight Start(IEnumerable<Agent> sideA, IEnumerable<Agent> sideB, Action<int> onEnd, float maxSeconds = 60f, string name = "fight", bool armed = false)
        {
            IReadOnlyList<Team> teams = ArenaPocket.Instance?.Teams;
            if (teams == null || teams.Count < 2) { Log.Info("fist fights: no arena teams"); return null; }
            var f = new Fight { Started = _t, MaxSeconds = maxSeconds, OnEnd = onEnd, Name = name, Armed = armed };
            f.SideA.AddRange(sideA.Where(a => a != null && a.IsActive() && a.IsHuman && !Fighting(a)));
            f.SideB.AddRange(sideB.Where(a => a != null && a.IsActive() && a.IsHuman && !Fighting(a)));
            if (f.SideA.Count == 0 || f.SideB.Count == 0) return null;
            foreach (Agent a in f.SideA) Prepare(f, a, teams[0], armed);
            foreach (Agent a in f.SideB) Prepare(f, a, teams[1], armed);
            foreach (Agent a in f.SideA.Concat(f.SideB)) _fighters[a.Index] = 1;
            _fights.Add(f);
            Started++;
            Log.Info($"fist fights: {name}: {string.Join(", ", f.SideA.Select(a => a.Name))} against {string.Join(", ", f.SideB.Select(a => a.Name))}");
            return f;
        }

        private static void Prepare(Fight f, Agent a, Team team, bool armed)
        {
            var gear = new MissionEquipment();
            gear.FillFrom(a.Equipment);
            f.Old[a] = (a.Team, gear, a.CurrentMortalityState);
            if (!armed)
            {
                a.TryToSheathWeaponInHand(Agent.HandIndex.OffHand, Agent.WeaponWieldActionType.Instant);
                a.TryToSheathWeaponInHand(Agent.HandIndex.MainHand, Agent.WeaponWieldActionType.Instant);
                for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++) a.RemoveEquippedWeapon(i);
            }
            a.SetMortalityState(Agent.MortalityState.Immortal);
            if (a.IsAIControlled)
            {
                a.DisableScriptedMovement();
                if (armed && a.HumanAIComponent == null) a.AddComponent(new HumanAIComponent(a));   // as native gives every AI man (and Parley's champion)
                a.SetWatchState(Agent.WatchState.Alarmed);
                if (armed) a.SetAutomaticTargetSelection(true);
                else if (BattleSettings.FistFightsAiFight) { StandUp(f, a); FightLikeNative(f, a); }
            }
            a.SetTeam(team, false);
        }

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            TakeHits();
            foreach (Fight f in _fights.Where(x => !x.Over).ToList())
            {
                try { TickFight(f); }
                catch (Exception e) { Log.Info($"fist fights: {e.GetType().Name}: {e.Message}"); End(f, 0); }
            }
            _fights.RemoveAll(x => x.Over && _t - x.Started > 120f);
        }

        private void TickFight(Fight f)
        {
            foreach (Agent a in f.SideA.Concat(f.SideB).ToList())
            {
                if (f.Out.Contains(a)) continue;
                if (!a.IsActive() || a.Health <= a.HealthLimit * OutAt)
                {
                    // fist_fights_gone_break_up: gone while still standing (faded with a room the player left, or walked off) is not beaten:
                    // the fight is broken up. Run 20261113_071417: the player crossed the tavern's door mid-brawl, the room's cast faded
                    // with it, all four counted as down, and the brawl was won (+1 renown).
                    if (!a.IsActive() && a.Health > a.HealthLimit * OutAt && BattleSettings.FistFightsGoneBreakUp)
                    {
                        Log.Info($"fist fights: {f.Name}: {a.Name} is gone, not beaten -- the fight is broken up");
                        End(f, 0);
                        return;
                    }
                    f.Out.Add(a);
                    Restore(f, a, true);
                    Log.Info($"fist fights: {f.Name}: {a.Name} is down");
                }
            }
            if (f.Watch.Count > 0) Observe(f, _t);
            bool aDown = f.SideA.All(a => f.Out.Contains(a)), bDown = f.SideB.All(a => f.Out.Contains(a));
            if (aDown || bDown) End(f, aDown && bDown ? 0 : aDown ? 2 : 1);
            else if (_t - f.Started > f.MaxSeconds) End(f, 0);
        }

        /// <summary>The fight over: everyone back as they were; the winner told.</summary>
        public void End(Fight f, int winner)
        {
            if (f == null || f.Over) return;
            f.Over = true;
            f.Winner = winner;
            foreach (Agent a in f.SideA.Concat(f.SideB)) _fighters.TryRemove(a.Index, out _);
            if (f.Watch.Count > 0)
            {
                f.Report = string.Join("; ", f.Watch.Select(kv => $"{kv.Key.Name}: {(kv.Value.SeatedAtStart ? (kv.Value.Stood ? "up from his seat" : "STILL SEATED") : "on his feet")}, floor {kv.Value.Dz:+0.0;-0.0} m, " +
                    $"{(kv.Value.OnFloorAtStart ? "on the navmesh" : kv.Value.Stepped >= 0f ? $"OFF the navmesh, stepped {kv.Value.Stepped:F1} m onto it" : "OFF the navmesh, none within 2.4 m")}, on it {kv.Value.MeshSeconds} of {kv.Value.Seconds} s, " +
                    $"closest {(kv.Value.Closest < 1e6f ? kv.Value.Closest.ToString("F1") : "-")} m, {kv.Value.Swings} swings, {kv.Value.Guards} guards, {kv.Value.Reached} reached, {kv.Value.Landed} landed"));
                Log.Info($"fist fights: {f.Name}: the AI fighters -- {f.Report}");
            }
            foreach (Agent a in f.SideA.Concat(f.SideB)) if (!f.Out.Contains(a)) Restore(f, a, false);
            Ended++;
            Log.Info($"fist fights: {f.Name} over after {_t - f.Started:F0} s: {(winner == 0 ? "broken up" : winner == 1 ? "side A won" : "side B won")}");
            try { f.OnEnd?.Invoke(winner); }
            catch (Exception e) { Log.Info($"fist fights: after {f.Name}: {e.Message}"); }
        }

        /// <summary>fist_fights_ai_fight: an unarmed AI fighter is set on the fight as native's MissionFightHandler.ForceAgentForFight sets one (its navigator's
        /// AlarmedBehaviorGroup: no calming down, FightBehavior added and scripted). Alarmed on a hostile team was not enough: vc8 run 20261126_212939's four
        /// townsmen landed no blow on the player in 60 s (every one of the 14 blows logged was his), and the word's "they hit back" failed.</summary>
        private static void FightLikeNative(Fight f, Agent a)
        {
            try
            {
                AgentNavigator nav = AlivePeople.NavigatorOf(a);
                if (nav == null) return;
                if (nav.GetBehaviorGroup<AlarmedBehaviorGroup>() == null) nav.AddBehaviorGroup<AlarmedBehaviorGroup>();
                AlarmedBehaviorGroup g = nav.GetBehaviorGroup<AlarmedBehaviorGroup>();
                if (g == null) return;
                bool had = g.HasBehavior<FightBehavior>();
                g.DisableCalmDown = true;
                if (!had) g.AddBehavior<FightBehavior>();
                g.SetScriptedBehavior<FightBehavior>();
                f.NativeFight[a] = !had;
            }
            catch (Exception e) { Log.Info($"fist fights: {a.Name} could not be set on the fight as native does: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>fist_fights_ai_fight: an AI fighter on a chair or a point gets up for the fight, indoors as in the yard. Native stands a seated
        /// man up when his alarmed group takes over (WalkingBehavior.OnDeactivate: Navigator.ClearTarget, the chair's IDetachment.RemoveAgent),
        /// but only a man its own walking seated; TavernBrawl stood up the yard's drinkers alone. Batch 3 (L3 20261127_081859, Sargot's tavern
        /// room): of the four on the patron's side three took no blow and threw none in 60 s. His navigator's target is cleared too, so its
        /// usable-machine steering does not walk him back to the seat, and the ring-clearing's speed cap is lifted.</summary>
        private static void StandUp(Fight f, Agent a)
        {
            Agent me = Agent.Main;
            var w = new Fighter { SeatedAtStart = a.IsUsingGameObject, Dz = me != null ? a.Position.z - me.Position.z : 0f };
            f.Watch[a] = w;
            try
            {
                AlivePeople.NavigatorOf(a)?.ClearTarget();
                if (a.IsUsingGameObject) a.StopUsingGameObject(false, Agent.StopUsingGameObjectFlags.None);
                a.SetMaximumSpeedLimit(-1f, false);
                w.Stood = !a.IsUsingGameObject;
                ToFloor(a, w);
            }
            catch (Exception e) { Log.Info($"fist fights: {a.Name} could not get up for the fight: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>fist_fights_ai_fight: a fighter who stands off the navmesh (up from a bench between table and wall, or the gambler's chair
        /// after arm-wrestling) steps onto the nearest navmesh on his own floor, within 2.4 m, on the side towards the player. Off it the engine's
        /// AI cannot walk: batch 4 (vc10 20261127_164407, Sargot's tavern room) -- the two up from their seats came no closer than 1.0-1.1 m,
        /// guarded 47 times and swung 8 times, and none reached the player; one stood off it 5 s and the crowd's watchdog put her at her spot
        /// 18 m off. In the yard, on the town's navmesh, the same AI landed two blows (20261125_095515). The step is made on the tick the
        /// talk closes (TavernBrawl's start waits for it), as the camera comes back from the talk.</summary>
        private static void ToFloor(Agent a, Fighter w)
        {
            TaleWorlds.Engine.Scene scene = a.Mission?.Scene;
            if (scene == null) return;
            Vec3 at = a.Position;
            w.OnFloorAtStart = OnNavmesh(scene, at);
            if (w.OnFloorAtStart) return;
            Agent me = Agent.Main;
            Vec2 toward = me != null ? me.Position.AsVec2 : at.AsVec2;
            Vec3 best = Vec3.Invalid;
            float bestScore = float.MaxValue;
            for (int ring = 1; ring <= 8 && !best.IsValid; ring++)   // (the nearest ring with any floor wins; in it, the point towards the player)
            {
                float r = 0.3f * ring;
                for (int k = 0; k < 12; k++)
                {
                    float ang = k * TaleWorlds.Library.MathF.PI / 6f;
                    var q = new Vec3(at.x + TaleWorlds.Library.MathF.Cos(ang) * r, at.y + TaleWorlds.Library.MathF.Sin(ang) * r, at.z);
                    if (!OnNavmesh(scene, q)) continue;
                    float score = (q.AsVec2 - toward).Length;
                    if (score < bestScore) { bestScore = score; best = q; }
                }
            }
            if (!best.IsValid) return;
            a.TeleportToPosition(best);
            w.Stepped = (best - at).Length;
        }

        /// <summary>On the navmesh at this point and height (the 3D query the crowd's watchdog uses: a room's floor, not the street below it).</summary>
        private static bool OnNavmesh(TaleWorlds.Engine.Scene scene, Vec3 p)
        {
            var face = PathFaceRecord.NullFaceRecord;
            scene.GetNavMeshFaceIndex(ref face, p + new Vec3(0f, 0f, 0.3f), false);
            return face.IsValid();
        }

        /// <summary>Each watched AI fighter's nearest foe, and his own swings (upper-body channel into AttackRelease) and guards (into Defend);
        /// once a second, whether he stands on the navmesh.</summary>
        private static void Observe(Fight f, float now)
        {
            bool second = now >= f.NextMeshLook;
            if (second) f.NextMeshLook = now + 1f;
            TaleWorlds.Engine.Scene scene = Mission.Current?.Scene;
            foreach (KeyValuePair<Agent, Fighter> kv in f.Watch)
            {
                Agent a = kv.Key;
                Fighter w = kv.Value;
                if (!a.IsActive() || f.Out.Contains(a)) continue;
                if (second && scene != null)
                {
                    w.Seconds++;
                    if (OnNavmesh(scene, a.Position)) w.MeshSeconds++;
                }
                List<Agent> foes = f.SideA.Contains(a) ? f.SideB : f.SideA;
                for (int i = 0; i < foes.Count; i++)
                {
                    Agent o = foes[i];
                    if (o == null || !o.IsActive()) continue;
                    float d = (o.Position - a.Position).Length;
                    if (d < w.Closest) w.Closest = d;
                }
                Agent.ActionStage s = a.GetCurrentActionStage(1);
                if (s == Agent.ActionStage.AttackRelease && w.Last != Agent.ActionStage.AttackRelease) w.Swings++;
                bool guard = s == Agent.ActionStage.Defend || s == Agent.ActionStage.DefendParry;
                if (guard && w.Last != Agent.ActionStage.Defend && w.Last != Agent.ActionStage.DefendParry) w.Guards++;
                w.Last = s;
            }
        }

        private static void UnFight(Fight f, Agent a)
        {
            if (!f.NativeFight.TryGetValue(a, out bool ours)) return;
            try
            {
                AlarmedBehaviorGroup g = a.GetComponent<CampaignAgentComponent>()?.AgentNavigator?.GetBehaviorGroup<AlarmedBehaviorGroup>();
                if (g != null)
                {
                    g.DisableScriptedBehavior();
                    if (ours) g.RemoveBehavior<FightBehavior>();
                    g.DisableCalmDown = false;
                }
                a.ResetEnemyCaches();
                a.InvalidateTargetAgent();
            }
            catch (Exception e) { Log.Info($"fist fights: {a.Name}: native fight not undone: {e.GetType().Name}: {e.Message}"); }
        }

        private static void Restore(Fight f, Agent a, bool down)
        {
            if (!f.Old.TryGetValue(a, out var old) || !a.IsActive()) return;
            UnFight(f, a);
            try
            {
                a.SetTeam(old.Team, false);
                if (!f.Armed)
                {
                    for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++)
                    {
                        MissionWeapon w = old.Gear[i];
                        if (!w.IsEmpty) a.EquipWeaponWithNewEntity(i, ref w);
                    }
                }
                else if (a.IsAIControlled) a.SetAutomaticTargetSelection(false);
                a.SetMortalityState(old.Mortality);
                if (a.IsAIControlled)
                {
                    a.SetWatchState(Agent.WatchState.Patrolling);
                    if (down) Happenings.Pose(a, "act_sit_idle_on_floor_1");
                }
                if (a.Health < a.HealthLimit * OutAt) a.Health = a.HealthLimit * OutAt;
            }
            catch (Exception e)
            {
                Log.Info($"fist fights: restoring {a.Name}: {e.Message}");
            }
        }

        /// <summary>Tests: a fighter's health set (a punch landed).</summary>
        public static void HitForTest(Agent a, float fraction) { if (a != null && a.IsActive()) a.Health = a.HealthLimit * fraction; }

        protected override void OnEndMission()
        {
            foreach (Fight f in _fights.Where(x => !x.Over).ToList()) End(f, 0);
        }
    }
}
