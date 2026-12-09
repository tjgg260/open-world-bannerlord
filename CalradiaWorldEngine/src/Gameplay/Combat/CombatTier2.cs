using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Interaction;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Combat
{
    /// <summary>
    /// COMBAT.md's second tier, with the animations that exist:
    /// <list type="bullet">
    /// <item><b>Disarms</b> (combat_disarms): a blow stopped on a weapon can knock it out of a weak, tired or hurt hand;
    /// a chambered attacker can lose his. The weapon falls (native drop) and can be picked up: the player with the use
    /// key (native), AI men walk to it (native AI picks up only shields, banners and missiles).</item>
    /// <item><b>Shoves and unhorsing</b> (combat_shoves): native kicks and bashes knock men back; a tired or limping man
    /// is knocked off his feet instead, and a shove winds him. Shield men kick more. Polearms and two-handers pull riders
    /// down more readily, and tired or arm-hurt riders fall sooner.</item>
    /// <item><b>Shield and spear walls</b> (combat_walls): a man in a ShieldWall (with a shield) or in a Line or wall
    /// bracing a polearm, with comrades close on both sides, standing, is braced: not knocked back or down, blocks cost him
    /// half the wind, flank shocks hit him half as hard; a braced polearm hits charging horses harder and makes them
    /// rear.</item>
    /// <item><b>Finishing and sparing</b> (combat_mercy): a badly hurt or routed AI man may yield: he drops his weapons,
    /// shows surrender (native taunt 26 / 27) and kneels (the conspirator kneel, unused natively). The player spares him
    /// with the use key (he is taken off the field knocked out: a prisoner after the battle, native's path) or finishes
    /// him with a kick. Nobody else attacks him (a neutral team); after 20 s unclaimed, he is taken.</item>
    /// <item><b>Water</b> (combat_water): wading (knee to chest deep) slows feet and swings and winds a man faster; a man
    /// who falls into deep water loses his shield (War Sails already sheathes swimmers' weapons).</item>
    /// </list>
    /// </summary>
    public sealed partial class CombatMechanics : IAgentStateDecider
    {
        public static bool DisarmsOn => BattleSettings.CombatDisarms;
        public static bool DisarmPickupOn => BattleSettings.CombatDisarmPickup;
        public static bool ShovesOn => BattleSettings.CombatShoves;
        public static bool WallsOn => BattleSettings.CombatWalls;
        public static bool MercyOn => BattleSettings.CombatMercy;
        public static bool WaterOn => BattleSettings.CombatWater;

        /// <summary>Tests: the water depth at a man (else the scene's water level against his feet).</summary>
        public static Func<Agent, float> DepthOverride;

        /// <summary>Tests: a man's arrangement without a native formation (the lab's late-added team can't take its men
        /// into formations safely).</summary>
        public static Func<Agent, ArrangementOrder.ArrangementOrderEnum?> ArrangementOverride;

        public int Disarms, PickUps, KnockedDown, Shoves, Unhorsed, Braced, Rears, PikeHits, Yields, Spared, Finished, Wading, ShieldsLost;

        private sealed class Dropped
        {
            public ItemObject Item;
            public SpawnedItemEntity Entity;
            public float At;
            public EquipmentIndex Slot;
            public bool Sent, Stooping;
            public float LoggedAt = -10f, StoopAt;
            public Vec3 Landed;   // where it came down (its entity's position can jump away afterwards: play:combat2 run 9)
        }

        private readonly Dictionary<Agent, Dropped> _disarmed = new Dictionary<Agent, Dropped>();
        private readonly Dictionary<Agent, (float At, bool Kneeling)> _yielded = new Dictionary<Agent, (float, bool)>();
        private readonly HashSet<Agent> _spare = new HashSet<Agent>(), _finish = new HashSet<Agent>();
        private Team _yieldTeam;
        private float _tier2Step;
        // Resolved at first use, not in a static initialiser: a type initialiser run at load (Harmony patching at
        // OnSubModuleLoad) would also run native ActionIndexCache's and cache every native action as -1 (HOTFIX row 51).
        private static ActionIndexCache? _actPickUp, _actSurrender, _actSurrender2H, _actKneel;
        private static ActionIndexCache ActPickUp => CombatAnims.Late(ref _actPickUp, "act_pickup_down_begin");
        private static readonly HarmonyLib.AccessTools.FieldRef<HumanAIComponent, SpawnedItemEntity> ItemToPickUp =
            HarmonyLib.AccessTools.FieldRefAccess<HumanAIComponent, SpawnedItemEntity>("_itemToPickUp");
        private bool _dropHooked;
        private int _pickupLog;

        public IEnumerable<Agent> YieldedAgents => _yielded.Keys.Where(a => a.IsActive());
        public bool IsYielded(Agent a) => a != null && _yielded.ContainsKey(a);
        public bool IsDisarmed(Agent a) => a != null && _disarmed.ContainsKey(a);

        private static ActionIndexCache ActSurrender => CombatAnims.Late(ref _actSurrender, "act_taunt_26");
        private static ActionIndexCache ActSurrender2H => CombatAnims.Late(ref _actSurrender2H, "act_taunt_27");
        private static ActionIndexCache ActKneel => CombatAnims.Late(ref _actKneel, "act_main_story_conspirator_kneel_down_1");

        private void Tier2Start()
        {
            if (!_dropHooked) { Mission.OnItemDrop += OnItemDrop; _dropHooked = true; }
            if (MercyOn) InteractionHub.RegisterFirst(new MercyHandler());
        }

        protected override void OnEndMission()
        {
            if (_dropHooked) Mission.OnItemDrop -= OnItemDrop;
            _dropHooked = false;
            Tier3End();
            base.OnEndMission();
        }

        private void Tier2Tick(float dt)
        {
            if ((_tier2Step -= dt) > 0f) return;
            _tier2Step = 0.5f;
            if (DisarmsOn && DisarmPickupOn) TickPickUps();
            if (MercyOn) TickYields();
        }

        // ---------------------------------------------------------------- disarms

        private static int SkillFor(Agent a, WeaponComponentData w)
        {
            SkillObject skill = w?.RelevantSkill;
            return skill == null ? 0 : (a.Character as BasicCharacterObject)?.GetSkillValue(skill) ?? 0;
        }

        private void TryDisarm(Agent attacker, Agent victim, in AttackCollisionData col)
        {
            if (col.IsMissile || attacker == null || !attacker.IsHuman || !victim.IsHuman || !attacker.IsActive() || !victim.IsActive()) return;
            if (col.CollisionResult == CombatCollisionResult.ChamberBlocked)
            {
                // The chamber: the attacker's own blow is caught on the counter.
                if (MBRandom.RandomFloat < 0.12f) Disarm(attacker, "chambered");
                return;
            }
            if (col.AttackBlockedWithShield) return;
            EquipmentIndex slot = victim.GetPrimaryWieldedItemIndex();
            if (slot == EquipmentIndex.None) return;
            WeaponComponentData aw = attacker.WieldedWeapon.CurrentUsageItem, dw = victim.Equipment[slot].CurrentUsageItem;
            if (dw == null || dw.IsRangedWeapon) return;
            State s = Get(victim);
            float chance = 0.03f + MathF.Clamp((SkillFor(attacker, aw) - SkillFor(victim, dw)) / 300f, 0f, 0.2f);
            if (StaminaOn) chance += s.Tier == 3 ? 0.2f : s.Tier == 2 ? 0.08f : 0f;
            if (InjuriesOn) chance += 0.25f * s.Arm;
            if (aw != null && (aw.WeaponClass == WeaponClass.TwoHandedSword || aw.WeaponClass == WeaponClass.TwoHandedAxe || aw.WeaponClass == WeaponClass.TwoHandedMace)) chance += 0.04f;
            if (col.CollisionResult == CombatCollisionResult.Parried) chance *= 0.6f;   // a clean parry turns the blow
            if (MBRandom.RandomFloat < Math.Min(0.45f, chance)) Disarm(victim, "blocked");
        }

        /// <summary>The wielded weapon falls (native drop, deferred to the tick as native does it).</summary>
        public bool Disarm(Agent a, string why)
        {
            EquipmentIndex slot = a.GetPrimaryWieldedItemIndex();
            if (slot == EquipmentIndex.None || a.Equipment[slot].IsEmpty) return false;
            if (DisarmPickupOn) _disarmed[a] = new Dropped { Item = a.Equipment[slot].Item, Slot = slot, At = _t };
            Mission.AddTickAction(Mission.MissionTickAction.DropItem, a, (int)slot, 0);
            Disarms++;
            if (a == Agent.Main) Say(new TextObject("{=!}You are disarmed! (pick it up: the use key)"), 1f);
            return true;
        }

        private void OnItemDrop(Agent a, SpawnedItemEntity e)
        {
            // Mission.SpawnWeaponAsDropFromAgent can come from a worker thread: queued for the main tick there.
            if (MainThread.IsWorker) { _deferred.Add(new Deferred { Kind = 1, Agent = a, Item = e }); return; }
            OnItemDropMain(a, e);
        }

        private void OnItemDropMain(Agent a, SpawnedItemEntity e)
        {
            if (a != null && e != null && _disarmed.TryGetValue(a, out Dropped d) && d.Entity == null && e.WeaponCopy.Item == d.Item)
            {
                d.Entity = e;
                d.Landed = e.GameEntity.GlobalPosition;
                if (d.Landed.AsVec2.Distance(a.Position.AsVec2) > 5f) d.Landed = a.Position;
                if (_pickupLog++ < 12) Log.Info($"combat: {a.Name}'s {d.Item.Name} lies {e.GameEntity.GlobalPosition.Distance(a.Position):F1} m from him");
            }
        }

        /// <summary>A disarmed AI man goes for his weapon: a scripted walk to it, then native's use of the item (the pick-up
        /// action and the equip are native's), then he draws it. (HumanAIComponent.MoveToUsableGameObject alone did not
        /// get him there: play:combat2 run 1.)</summary>
        private void TickPickUps()
        {
            foreach (KeyValuePair<Agent, Dropped> kv in _disarmed.ToList())
            {
                Agent a = kv.Key;
                Dropped d = kv.Value;
                EquipmentIndex back = EquipmentIndex.None;
                if (a.IsActive())
                    for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++)
                        if (!a.Equipment[i].IsEmpty && a.Equipment[i].Item == d.Item) back = i;
                if (back != EquipmentIndex.None)
                {
                    PickUps++;
                    _disarmed.Remove(a);
                    if (a.IsAIControlled)
                    {
                        if (a.GetPrimaryWieldedItemIndex() != back) Mission.AddTickAction(Mission.MissionTickAction.TryToWieldWeaponInSlot, a, (int)back, 0);
                    }
                    continue;
                }
                EquipmentIndex now = a.IsActive() ? a.GetPrimaryWieldedItemIndex() : EquipmentIndex.None;
                bool entityGone = d.Entity != null && (d.Entity.IsRemoved || d.Entity.GameEntity == null || !d.Entity.GameEntity.IsValid || d.Entity.IsDeactivated || d.Entity.WeaponCopy.Item != d.Item);
                if (!a.IsActive() || _t - d.At > 25f || entityGone || (now != EquipmentIndex.None && !a.Equipment[now].IsEmpty && a.IsAIControlled))
                {
                    if (_pickupLog++ < 30) Log.Info($"combat: pick-up -- {a.Name} drops it: active {a.IsActive()}, {_t - d.At:F0} s, weapon gone {entityGone}, wielding {(now != EquipmentIndex.None ? a.Equipment[now].Item?.Name?.ToString() : "nothing")}");
                    if (a.IsActive() && a.IsAIControlled && d.Sent && a.HumanAIComponent != null && ItemToPickUp(a.HumanAIComponent) == d.Entity) ItemToPickUp(a.HumanAIComponent) = null;
                    if (a.IsActive() && d.Sent) a.DisableScriptedMovement();
                    _disarmed.Remove(a);   // gone, given up, someone took it, or fighting on with another weapon
                    continue;
                }
                // Not while he is still dropping it or reeling, nor while his AI is paused: native's own AI pick-up uses an
                // item only once CanReachAndUseObject holds (using it at once, under the drop, took the game down:
                // play:combat2 run 2).
                if (!a.IsAIControlled || a.IsPaused || d.Entity == null || d.Entity.HasUser || _t - d.At < 1.5f || a.IsInBeingStruckAction)
                {
                    if (_t - d.At > 3f && _t - d.LoggedAt > 2f && _pickupLog++ < 30)
                    {
                        d.LoggedAt = _t;
                        Log.Info($"combat: pick-up -- {a.Name} waits: AI {a.IsAIControlled}, paused {a.IsPaused}, weapon seen {d.Entity != null}, in use {d.Entity?.HasUser}, struck {a.IsInBeingStruckAction}");
                    }
                    continue;
                }
                // He walks to where it came down (a scripted move: native's own AI pick-up walked him there in a fight, but in
                // the lab he stood at it and never used it -- runs 3 to 8 -- and the entity's position can jump far away once
                // it has settled -- run 9). There he stoops (native's pick-up clip) and takes it up the way native hands AI
                // men a weapon mid-battle (stone piles, ladders, banners): the ground entity removed as Mission's own
                // HandleSpawnedItems removes one, and the weapon equipped with a new entity (Agent.EquipWeaponWithNewEntity).
                // Moving the ground entity onto him crashed 2,000-man battles both ways: our OnItemPickup (Native+0x4B2A5B,
                // run 20261025_133832) and native's own use of it (Native+0x6A5305 in the agent AI tick, run
                // 20261025_140653) -- native's AI never picks up melee weapons.
                float dist = d.Landed.AsVec2.Distance(a.Position.AsVec2);
                try
                {
                    if (d.Stooping)
                    {
                        if (_t - d.StoopAt < 0.6f) continue;
                        TakeUp(a, d);
                        _disarmed.Remove(a);   // taken or given up
                        if (d.Sent) a.DisableScriptedMovement();
                        continue;
                    }
                    if (dist <= 1.6f || (d.Sent && d.Entity.GameEntity.GlobalPosition.AsVec2.Distance(a.Position.AsVec2) <= 1.6f))
                    {
                        string blocked = TakeUpBlocked(a, d);
                        if (blocked != null)
                        {
                            // Not yet: tried again next frame, until the 25 s give-up above.
                            if (_t - d.LoggedAt > 3f && _pickupLog++ < 30) { d.LoggedAt = _t; Log.Info($"combat: pick-up -- {a.Name} is at his weapon but can't take it: {blocked}"); }
                            continue;
                        }
                        d.Stooping = true;
                        d.StoopAt = _t;
                        ActionIndexCache pickUp = ActPickUp;
                        if (CombatAnims.CanPlay(a, in pickUp)) a.SetActionChannel(1, in pickUp, true);
                        continue;
                    }
                    if (d.Sent) continue;
                    var to = new WorldPosition(Mission.Scene, UIntPtr.Zero, d.Landed, false);
                    a.SetScriptedPosition(ref to, false, Agent.AIScriptedFrameFlags.NoAttack);
                    d.Sent = true;
                    if (_pickupLog++ < 30) Log.Info($"combat: pick-up -- {a.Name} goes for his weapon, {dist:F1} m (it reads {d.Entity.GameEntity.GlobalPosition.AsVec2.Distance(a.Position.AsVec2):F1} m)");
                }
                catch (Exception e)
                {
                    if (_failures++ < 5) Log.Info($"combat: a pick-up failed: {e.GetType().Name}: {e.Message}");
                    d.Sent = true;
                }
            }
        }

        /// <summary>Whether he may take his weapon up on this frame, by native's own conditions for a pick-up: the entity
        /// still in the scene, valid, not deactivated, still his weapon, nobody using it or walking to it
        /// (DefaultItemPickupModel's HasAIMovingTo; Mission.HandleSpawnedItems removes only such an entity); he active,
        /// AI, not using anything, item use not disabled, not being struck, in reach (CanReachAndUseObject at the item's
        /// user frame, as HumanAIComponent measures it).</summary>
        private static bool CanTakeUp(Agent a, Dropped d) => TakeUpBlocked(a, d) == null;

        /// <summary>The first of CanTakeUp's conditions that fails (for the log), or null.</summary>
        private static string TakeUpBlocked(Agent a, Dropped d)
        {
            SpawnedItemEntity e = d.Entity;
            if (e == null || e.IsRemoved || e.GameEntity == null || !e.GameEntity.IsValid || e.IsDeactivated) return "the weapon is gone";
            if (e.HasUser || e.HasAIMovingTo) return "someone else is taking it";
            if (e.WeaponCopy.IsEmpty || e.WeaponCopy.Item != d.Item) return "not his weapon";
            if (!a.IsActive() || a.IsFadingOut() || !a.IsAIControlled) return "he is down";
            if (a.IsUsingGameObject || a.IsItemUseDisabled) return "he is using something";
            if (a.IsInBeingStruckAction) return "he is being struck";
            float reach = MissionGameModels.Current.AgentStatCalculateModel.GetInteractionDistance(a) * 3f;
            float distSq = e.GetUserFrameForAgent(a).Origin.DistanceSquaredWithLimit(a.Position, reach * reach + 1E-05f);
            return a.CanReachAndUseObject(e, distSq) ? null : $"out of reach ({System.Math.Sqrt(distSq):F1} m from its user frame)";
        }

        /// <summary>After the stoop, the same checks again on this frame; then the ground entity goes (Remove(80), the
        /// reason Mission.HandleSpawnedItems uses) and the weapon comes back in his old slot (or a free one) with a new
        /// entity, and he draws it.</summary>
        private void TakeUp(Agent a, Dropped d)
        {
            if (!CanTakeUp(a, d))
            {
                if (_pickupLog++ < 30) Log.Info($"combat: pick-up -- {a.Name}'s pick-up was cut short ({TakeUpBlocked(a, d)}); he fights on without it");
                return;
            }
            EquipmentIndex slot = a.Equipment[d.Slot].IsEmpty ? d.Slot : EquipmentIndex.None;
            for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; slot == EquipmentIndex.None && i < EquipmentIndex.ExtraWeaponSlot; i++)
                if (a.Equipment[i].IsEmpty) slot = i;
            if (slot == EquipmentIndex.None) return;
            MissionWeapon w = d.Entity.WeaponCopy;
            d.Entity.GameEntity.Remove(80);
            a.EquipWeaponWithNewEntity(slot, ref w);
            Mission.AddTickAction(Mission.MissionTickAction.TryToWieldWeaponInSlot, a, (int)slot, 0);
            AgentLodGuard.MarkRebuilt(a);
            PickUps++;
            if (_pickupLog++ < 30) Log.Info($"combat: pick-up -- {a.Name} takes his weapon up (new entity, slot {slot})");
        }

        // ---------------------------------------------------------------- shoves, unhorsing, walls (damage-model postfixes)

        private static bool IsPolearm(WeaponComponentData w) =>
            w != null && (w.WeaponClass == WeaponClass.OneHandedPolearm || w.WeaponClass == WeaponClass.TwoHandedPolearm || w.WeaponClass == WeaponClass.LowGripPolearm);

        /// <summary>Braced: in a ShieldWall with a shield, or in a Line / ShieldWall bracing a polearm; standing; two
        /// comrades of his formation within 1.6 m. Cached half a second.</summary>
        public bool IsBraced(Agent a)
        {
            if (!WallsOn || a == null || !a.IsHuman || !a.IsActive() || a.HasMount) return false;
            State s = Get(a);
            if (_t < s.BracedUntil) return s.Braced;
            s.BracedUntil = _t + 0.5f;
            s.Braced = false;
            Formation f = a.Formation;
            ArrangementOrder.ArrangementOrderEnum? arranged = ArrangementOverride?.Invoke(a) ?? f?.ArrangementOrder.OrderEnum;
            if (arranged == null || a.MovementVelocity.Length > 1.5f) { MarkBraced(a, false); return false; }
            ArrangementOrder.ArrangementOrderEnum order = arranged.Value;
            bool shieldWall = order == ArrangementOrder.ArrangementOrderEnum.ShieldWall && a.GetOffhandWieldedItemIndex() != EquipmentIndex.None && a.HasShieldCached;
            bool spearWall = (order == ArrangementOrder.ArrangementOrderEnum.Line || order == ArrangementOrder.ArrangementOrderEnum.ShieldWall) && a.CanPerformBraceCached;
            if (!shieldWall && !spearWall) { MarkBraced(a, false); return false; }
            _near.Clear();
            Mission.GetNearbyAllyAgents(a.Position.AsVec2, 1.6f, a.Team, _near);
            int mates = 0;
            foreach (Agent x in _near) if (x != a && x.IsActive() && (f == null || x.Formation == f)) mates++;
            s.Braced = mates >= 2;
            MarkBraced(a, s.Braced);
            return s.Braced;
        }

        internal static void KnockedBackPostfix(Agent __0, Agent __1, ref bool __result)
        {
            if (OnWorker(PxKnockBack)) return;   // (native calls it from the main thread; never seen elsewhere)
            CombatMechanics m = Instance;
            if (!__result || m == null || !m.IsBraced(__1)) return;
            __result = false;
            m.Braced++;
        }

        internal static void KnockedDownPostfix(Agent __0, Agent __1, ref AttackCollisionData __2, ref bool __result)
        {
            if (OnWorker(PxKnockDown)) return;
            CombatMechanics m = Instance;
            if (m == null || __1 == null || !__1.IsHuman) return;
            if (__result && m.IsBraced(__1)) { __result = false; m.Braced++; return; }
            if (__result || !ShovesOn || !__2.IsAlternativeAttack) return;
            // A kick or bash on a tired or limping man: off his feet.
            State s = m.StateOf(__1);
            if (s == null) return;
            bool weak = (StaminaOn && s.Tier >= 2) || (InjuriesOn && s.Leg >= 0.4f);
            if (weak && MBRandom.RandomFloat < 0.5f)
            {
                __result = true;
                m.KnockedDown++;
                if (__1 == Agent.Main) m.Say(new TextObject("{=!}You are knocked off your feet."));
            }
        }

        internal static void DismountedPostfix(Agent __0, Agent __1, WeaponComponentData __3, ref bool __result)
        {
            if (OnWorker(PxDismount)) return;
            CombatMechanics m = Instance;
            if (__result || m == null || !ShovesOn || __1 == null || !__1.HasMount || __0 == null || !__0.IsHuman || __3 == null) return;
            bool hook = IsPolearm(__3) || __3.WeaponClass == WeaponClass.TwoHandedAxe || __3.WeaponClass == WeaponClass.TwoHandedSword || __3.WeaponClass == WeaponClass.TwoHandedMace;
            if (!hook) return;
            State s = m.StateOf(__1);
            float chance = 0.05f + (StaminaOn && s != null && s.Tier >= 2 ? 0.08f : 0f) + (InjuriesOn && s != null ? 0.15f * s.Arm : 0f);   // per blow (run 6: 15 % a blow unhorsed 68 riders in one fight)
            if (MBRandom.RandomFloat < chance)
            {
                __result = true;
                m.Unhorsed++;
                if (__1 == Agent.Main) m.Say(new TextObject("{=!}You are dragged from the saddle!"));
            }
        }

        private static void RearedPostfix(Agent __0, Agent __1, WeaponComponentData __3, ref bool __result)
        {
            if (OnWorker(PxRear)) return;
            CombatMechanics m = Instance;
            if (__result || m == null || !WallsOn || __1 == null || !__1.IsMount || !IsPolearm(__3) || !m.IsBraced(__0)) return;
            if (__1.MovementVelocity.Length < 3f) return;
            __result = true;
            m.Rears++;
        }

        /// <summary>CalculatePassiveAttackDamage postfix. Native reaches it from Mission.GetAttackCollisionResults, an engine
        /// callback callable from worker threads (CombatThreads): there it reads only the main thread's braced snapshot.</summary>
        private static void PassiveDamagePostfix(ref AttackInformation __0, ref float __result)
        {
            if (!WallsOn) return;
            Agent attacker = __0.AttackerAgent;
            if (attacker == null) return;
            if (OnWorker(PxPassive))
            {
                CombatMechanics w = _live;
                if (w == null || !w.BracedSnapshot(attacker)) return;
                __result *= 1.5f;
                System.Threading.Interlocked.Increment(ref w.PikeHits);
                return;
            }
            CombatMechanics m = Instance;
            if (m == null || !m.IsBraced(attacker)) return;
            __result *= 1.5f;
            m.PikeHits++;
        }

        // ---------------------------------------------------------------- finishing and sparing

        private Team YieldTeam()
        {
            if (_yieldTeam != null) return _yieldTeam;
            _yieldTeam = Mission.Teams.Add(BattleSideEnum.None, 0xFF808080u, 0xFFFFFFFFu, null, false, false, false);
            foreach (Team t in Mission.Teams.Where(t => t != _yieldTeam)) { t.SetIsEnemyOf(_yieldTeam, false); _yieldTeam.SetIsEnemyOf(t, false); }
            return _yieldTeam;
        }

        private void MaybeYield(Agent victim, Agent affector)
        {
            if (!victim.IsAIControlled || victim == Agent.Main || _yielded.ContainsKey(victim) || victim.HasMount) return;
            if (Arena.ArenaPocket.Instance?.Fighters.Contains(victim) == true) return;   // the arena knocks out anyway
            Agent attacker = affector != null && affector.IsMount ? affector.RiderAgent : affector;
            bool hurt = victim.Health < victim.HealthLimit * 0.18f;
            bool routed = victim.IsRetreating() && attacker != null && attacker.Position.DistanceSquared(victim.Position) < 9f;
            if (!hurt && !routed) return;
            float morale = Math.Max(0f, victim.GetMorale()) / 100f;
            float chance = hurt ? 0.35f * (1f - 0.5f * morale) : 0.4f;
            if (MBRandom.RandomFloat < chance) Yield(victim);
        }

        /// <summary>He gives up: weapons down, surrender, then kneeling; out of the fight (a neutral team).</summary>
        public void Yield(Agent a)
        {
            if (a == null || !a.IsActive() || _yielded.ContainsKey(a)) return;
            bool twoHanded = a.WieldedWeapon.CurrentUsageItem?.IsTwoHanded == true && a.GetOffhandWieldedItemIndex() == EquipmentIndex.None;
            foreach (EquipmentIndex slot in new[] { a.GetPrimaryWieldedItemIndex(), a.GetOffhandWieldedItemIndex() })
                if (slot != EquipmentIndex.None) Mission.AddTickAction(Mission.MissionTickAction.DropItem, a, (int)slot, 0);
            Team before = a.Team;
            // (He stays in his formation's list -- SetTeam keeps it -- but his AI is paused: its orders don't move him. Taking
            // him out goes through native's Formation setter, which threw on the world's teams.)
            a.SetTeam(YieldTeam(), true);
            a.SetAgentFlags(a.GetAgentFlags() & ~(AgentFlag.CanAttack | AgentFlag.CanDefend));
            a.SetIsAIPaused(true);
            ActionIndexCache surrender = twoHanded ? ActSurrender2H : ActSurrender;
            if (CombatAnims.CanPlay(a, in surrender)) a.SetActionChannel(0, in surrender, true);
            _yielded[a] = (_t, false);
            Yields++;
            bool enemy = false;
            try { enemy = before != null && Mission.PlayerTeam != null && before.IsEnemyOf(Mission.PlayerTeam); } catch { }   // (native's IsEnemyOf threw on a world team: run 9)
            if (enemy) Say(new TextObject($"{{=!}}{a.Name} yields! (the use key: spare him; kick: finish him)"), 3f);
        }

        private void TickYields()
        {
            foreach (KeyValuePair<Agent, (float At, bool Kneeling)> kv in _yielded.ToList())
            {
                Agent a = kv.Key;
                if (!a.IsActive()) { _yielded.Remove(a); continue; }
                if (!kv.Value.Kneeling && _t - kv.Value.At > 2.5f)
                {
                    ActionIndexCache kneel = ActKneel;
                    if (CombatAnims.CanPlay(a, in kneel)) a.SetActionChannel(0, in kneel, true, startProgress: Alive.KneelClip.StartOf(Alive.KneelClip.Name));   // (anim_kneel_from)
                    _yielded[a] = (kv.Value.At, true);
                }
                if (_t - kv.Value.At > 20f) Spare(a, null);   // unclaimed: taken
            }
            // The player's kick on a man kneeling before him: finished.
            Agent me = Agent.Main;
            if (me == null || !me.IsActive()) return;
            bool kicking = me.GetCurrentActionType(0) == Agent.ActionCodeType.Kick || me.GetCurrentActionType(1) == Agent.ActionCodeType.Kick;
            if (!kicking) return;
            Vec2 look = me.LookDirection.AsVec2.Normalized();
            Agent target = _yielded.Keys.Where(a => a.IsActive() && a.Position.DistanceSquared(me.Position) < 2.2f * 2.2f)
                .Where(a => { Vec2 to = (a.Position.AsVec2 - me.Position.AsVec2).Normalized(); return look.x * to.x + look.y * to.y > 0.4f; })
                .OrderBy(a => a.Position.DistanceSquared(me.Position)).FirstOrDefault();
            if (target != null) Finish(target, me);
        }

        /// <summary>Spared: off the field knocked out (a prisoner after the battle, as native takes the wounded).</summary>
        public void Spare(Agent a, Agent by)
        {
            if (a == null || !a.IsActive()) return;
            _yielded.Remove(a);
            _spare.Add(a);
            Spared++;
            if (by == Agent.Main) Say(new TextObject($"{{=!}}You spare {a.Name}: he is taken prisoner."), 1f);
            Knockout(a, by);
        }

        /// <summary>Finished: killed where he kneels.</summary>
        public void Finish(Agent a, Agent by)
        {
            if (a == null || !a.IsActive()) return;
            _yielded.Remove(a);
            _finish.Add(a);
            Finished++;
            if (by == Agent.Main) Say(new TextObject($"{{=!}}You finish {a.Name}."), 1f);
            Knockout(a, by);
        }

        private void Knockout(Agent a, Agent by)
        {
            var blow = new Blow(by?.Index ?? a.Index);
            blow.DamageType = DamageTypes.Blunt;
            blow.BoneIndex = a.Monster.HeadLookDirectionBoneIndex;
            blow.GlobalPosition = a.Position;
            blow.BaseMagnitude = a.Health + 10f;
            blow.WeaponRecord.FillAsMeleeBlow(null, null, -1, -1);
            blow.InflictedDamage = (int)(a.Health + 10f);
            blow.SwingDirection = a.LookDirection;
            blow.Direction = a.LookDirection;
            blow.DamageCalculated = true;
            a.SetIsAIPaused(false);
            a.Die(blow);
        }

        /// <summary>IAgentStateDecider (also asked by ArenaPocket, the world's decider, for men not in an arena fight).</summary>
        public AgentState GetAgentState(Agent affected, float deathProbability, out bool usedSurgery)
        {
            usedSurgery = false;
            if (_spare.Remove(affected)) return AgentState.Unconscious;
            if (_finish.Remove(affected)) return AgentState.Killed;
            return AgentState.None;
        }

        private sealed class MercyHandler : IInteractionHandler
        {
            public string Id => "mercy";

            public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
            {
                verb = new TextObject("{=!}Spare");
                return MercyOn && target is Agent a && Instance?.IsYielded(a) == true && a.IsActive();
            }

            public bool Interact(Agent player, IFocusable target)
            {
                if (!(target is Agent a) || Instance == null || !Instance.IsYielded(a)) return false;
                Instance.Spare(a, player);
                return true;
            }
        }

        // ---------------------------------------------------------------- water

        private float DepthAt(Agent a)
        {
            if (DepthOverride != null) return DepthOverride(a);
            float water = Mission.Scene.GetWaterLevelAtPosition(a.Position.AsVec2, true, true);
            if (water < -1000f || float.IsNaN(water)) return 0f;
            return water - a.Position.z;
        }

        private void StepWater(Agent a, State s)
        {
            float depth = a.IsOnLand() ? DepthAt(a) : 2f;
            float wade = a.IsOnLand() ? MathF.Clamp((depth - 0.25f) / 1.05f, 0f, 1f) : 0f;
            if (wade > 0f && s.Wade == 0f) Wading++;
            s.Wade = wade;
            bool inWater = a.IsInWater();
            if (inWater && !s.WasInWater)
            {
                // Into deep water: the shield goes (War Sails sheathes the rest).
                EquipmentIndex off = a.GetOffhandWieldedItemIndex();
                if (off != EquipmentIndex.None && a.Equipment[off].IsShield())
                {
                    Mission.AddTickAction(Mission.MissionTickAction.DropItem, a, (int)off, 0);
                    ShieldsLost++;
                    if (a == Agent.Main) Say(new TextObject("{=!}The water takes your shield."));
                }
            }
            s.WasInWater = inWater;
        }
    }
}
