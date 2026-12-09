using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Interaction;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// Festival contests (ALIVE_WORLD.md section 6, first cut), behind battle_settings alive_contests: while a town holds
    /// a tournament (native's calendar, Town.HasTournament), a contest herald stands on the field outside its gate and
    /// enters the player in:
    /// <list type="bullet">
    /// <item><b>Archery:</b> five native archery targets (DestructableComponent, as native's unused
    /// TournamentArcheryMissionController uses) at 30, 50 and 70 m from the mark; the player shoots ten blunt arrows from
    /// the contest bow (his own weapons held aside), each hit scored through the target's OnHitTakenWithImpact by how
    /// near the centre it struck (10/7/4/1) and how far the target stands; five local archers' scores are rolled from
    /// their Bow skill. Prize 100-300 by prosperity, renown +2, Bow XP.</item>
    /// <item><b>Horse race:</b> a loop of six checkpoints round the town (400 m out, on the navmesh, flags at each); five
    /// local riders run it under scripted movement at a pace by their Riding skill; checkpoints are passed in order
    /// within 15 m; one lap. Prize 150-400, renown +2, Riding XP.</item>
    /// <item><b>Wrestling:</b> fist bouts (<see cref="FistFights"/>; native has no grapple), a knockout bracket of eight;
    /// the player's bouts are fought, the others' rolled from Athletics. Prize 80-200, renown +1, Athletics XP.</item>
    /// </list>
    /// The native archery and horse-race controllers are not ported whole: they look their entities up scene-wide and
    /// own the mission's teams; this keeps their parts (targets, checkpoints, kits) scoped to the field.
    /// </summary>
    public sealed partial class Contests : MissionLogic
    {
        public static Contests Instance => Mission.Current?.GetMissionBehavior<Contests>();

        private float _t, _next, _dt;
        private readonly Dictionary<Agent, (float Exertion, bool Blown, Vec2 Last)> _wind = new Dictionary<Agent, (float, bool, Vec2)>();
        private readonly List<GameEntity> _field = new List<GameEntity>();
        private readonly List<Agent> _spawned = new List<Agent>();

        public Settlement Town { get; private set; }
        public Agent Herald { get; private set; }
        public Vec2 FieldAt { get; private set; }
        public string Running { get; private set; }   // archery, race, wrestling, or null
        public string LastResult { get; private set; } = "";

        // alive_contests_field_hours: those walking off the field (faded once out of sight), and when the crowd's cheer ends
        private readonly List<(Agent A, float Since)> _leaving = new List<(Agent, float)>();
        private float _cheerUntil;

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            _dt = dt;
            try
            {
                if (BattleSettings.AliveContestsFieldHours) TickField();
                if (Running == "archery") ArcheryTick();
                else if (Running == "race") RaceTick();
                else if (Running == "joust") JoustTick();
                else if (Running == "wrestling") WrestlingTick();
                if (_t < _next) return;
                _next = _t + 3f;
                Agent me = Mission.MainAgent;
                if (!BattleSettings.AliveContests || me == null || Campaign.Current == null) { if (Running == null) Clear(); return; }
                Settlement town = Settlement.All.Where(HeldAt).OrderBy(s => (Gate(s) - me.Position.AsVec2).LengthSquared)
                    .FirstOrDefault(s => (Gate(s) - me.Position.AsVec2).Length < 1500f);
                if (BattleSettings.AliveContestsFieldHours && Running == null && !FieldDay(town, me)) return;   // (not yet: out of hours, or in sight)
                if (town != Town && Running == null) { Clear(); if (town != null) Pitch(town); }
            }
            catch (Exception e)
            {
                Log.Info($"contests: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                _next = _t + 20f;
            }
        }

        private static Vec2 Gate(Settlement s) => JobsBehavior.GateIn(s);   // (alive_real_gate: the world's own gate)

        /// <summary>Whether contests are held at a town today: while it holds a tournament (native's calendar) or, with
        /// alive_contests_feast, on its culture's feast day (Festivals.HolyDay: one day a season).</summary>
        public static bool HeldAt(Settlement s) =>
            s != null && s.IsTown && s.Town != null && (s.Town.HasTournament || BattleSettings.AliveContestsFeast && Gameplay.Festivals.Festivals.HolyDay(s) != null ||
                                                        BattleSettings.AliveContestsMarket && Gameplay.Festivals.Festivals.IsMarketDay(s));   // (alive_contests_market: its weekly market day)

        /// <summary>What the contests at a town are held for: "the tournament", or the feast's name.</summary>
        public static string Occasion(Settlement s) =>
            s?.Town != null && s.Town.HasTournament ? "the tournament"
            : Gameplay.Festivals.Festivals.HolyDay(s) ?? (BattleSettings.AliveContestsMarket && Gameplay.Festivals.Festivals.IsMarketDay(s) ? "its market day" : "the tournament");

        /// <summary>alive_contests_field_hours (the NPC audit's item 43): the field stands 07-20 h only, and is pitched and struck only
        /// where the player can't see it happen (250 m off, or out of sight). False: keep things as they are for now.</summary>
        private bool FieldDay(Settlement town, Agent me)
        {
            float h = CampaignTicker.ForcedHour >= 0f ? CampaignTicker.ForcedHour : CampaignTime.Now.CurrentHourInDay;
            if (!(h >= 7f && h < 20f)) town = null;
            if (town == Town) return town != null;   // (nothing to change; the caller's own test stops it)
            bool Unseen(Vec2 p) => (p - me.Position.AsVec2).Length > 250f || AlivePeople.Hidden(new Vec3(p.x, p.y, Mission.Scene.GetTerrainHeight(p, true) + 1f));
            if (Town != null && !Unseen(FieldAt)) return false;
            if (town != null && !Unseen(FieldOf(town))) return false;
            if (town == null) { Clear(); return false; }
            return true;
        }

        /// <summary>The field: 90 m out from the gate, away from the town's centre.</summary>
        private static Vec2 FieldOf(Settlement town)
        {
            Vec2 gate = Gate(town), centre = LivingWorld.MapToScene(town.Position.ToVec2());
            Vec2 outward = (gate - centre).Normalized();
            if (!outward.IsNonZero()) outward = new Vec2(1f, 0f);
            return gate + outward * 90f;
        }

        /// <summary>alive_contests_field_hours: the crowd's cheer ends after a while; those sent off fade once out of sight (at most 40 s).</summary>
        private void TickField()
        {
            if (_cheerUntil > 0f && _t > _cheerUntil)
            {
                _cheerUntil = 0f;
                foreach (Agent a in _crowd.Where(x => x != null && x.IsActive())) { try { a.SetActionChannel(0, ActionIndexCache.act_none, true); } catch (Exception) { } }
            }
            for (int i = _leaving.Count - 1; i >= 0; i--)
            {
                Agent a = _leaving[i].A;
                if (a == null || !a.IsActive()) { _leaving.RemoveAt(i); continue; }
                if (AlivePeople.Hidden(a.Position) || _t - _leaving[i].Since > 40f) { try { a.FadeOut(false, true); } catch (Exception) { } _leaving.RemoveAt(i); }
            }
        }

        /// <summary>alive_contests_field_hours: off the field, walked 60 m away from the player, faded once out of sight.</summary>
        private void SendOff(Agent a)
        {
            Agent me = Mission.MainAgent;
            if (a == null || !a.IsActive()) return;
            Vec2 d = me != null ? a.Position.AsVec2 - me.Position.AsVec2 : Vec2.Zero;
            Vec2 away = d.IsNonZero() ? d.Normalized() : new Vec2(1f, 0f);
            Vec3 to = OnNavmesh(a.Position.AsVec2 + away * 60f);
            if (to.IsValid) { var wp = new WorldPosition(Mission.Scene, to); a.SetScriptedPosition(ref wp, false); }
            _spawned.Remove(a);
            _leaving.Add((a, _t));
        }

        /// <summary>The herald on the field outside the gate.</summary>
        public void Pitch(Settlement town)
        {
            Town = town;
            Vec2 gate = Gate(town), centre = LivingWorld.MapToScene(town.Position.ToVec2());
            Vec2 outward = (gate - centre).Normalized();
            if (!outward.IsNonZero()) outward = new Vec2(1f, 0f);
            FieldAt = gate + outward * 90f;
            CharacterObject c = town.Culture.TournamentMaster ?? town.Culture.Townsman;
            Herald = Spawn(c, FieldAt, false);
            Prop("flag_pole_big_cloth", FieldAt + outward.LeftVec() * 4f, 0f);
            Crowd();
            if (BattleSettings.AliveContestsAnnounce && town.MapFaction is Kingdom realm)
                ProclamationsBehavior.Add(realm, town.Town.HasTournament ? $"A tournament is held at {town.Name}: {Schedule} The herald waits on the field outside the gate."
                    : $"{town.Name} keeps {Occasion(town)} with contests: {Schedule} The herald waits on the field outside the gate.");
            Log.Info($"contests: {town.Name} holds contests for {Occasion(town)}: the herald on the field at ({FieldAt.x:F0},{FieldAt.y:F0})");
        }

        /// <summary>A deed told to the region (alive_contests_deeds): the winner of a contest, the player or a local.</summary>
        private void Deed(string text, Knowledge.Importance importance)
        {
            if (!BattleSettings.AliveContestsDeeds) return;
            Knowledge.KnowledgeBehavior k = Knowledge.KnowledgeBehavior.Instance;
            if (k == null || !Knowledge.KnowledgeBehavior.Active || Town == null) return;
            Vec2 map = Town.GatePosition.ToVec2();
            var f = new Knowledge.Fact
            {
                Kind = Knowledge.FactKind.Deed, Importance = importance, Truth = Knowledge.Truth.True, Text = text + ".",
                X = map.x, Y = map.y, Settlement = Town.StringId,
            };
            k.Add(f);
            Log.Info($"contests: fact {f.Id}: {f.Text}");
        }

        private readonly List<Agent> _crowd = new List<Agent>();

        /// <summary>The field's crowd (alive_contests_bets): villagers round the herald who cheer at a start and a finish.</summary>
        private void Crowd()
        {
            if (!BattleSettings.AliveContestsBets || Town == null) return;
            var rnd = new Random(Town.StringId.GetHashCode());
            for (int i = 0; i < 8; i++)
            {
                double ang = i * Math.PI / 4.0 + rnd.NextDouble() * 0.3;
                Agent a = Spawn(i % 2 == 0 ? Town.Culture.Villager : Town.Culture.Townsman ?? Town.Culture.Villager, FieldAt + new Vec2((float)Math.Cos(ang), (float)Math.Sin(ang)) * (6f + (float)rnd.NextDouble() * 3f), false);
                if (a != null) _crowd.Add(a);
            }
        }

        public void Cheer()
        {
            if (!BattleSettings.AliveContestsBets) return;
            int k = 0;
            foreach (Agent a in _crowd.Where(x => x != null && x.IsActive())) Happenings.PoseAny(a, "act_cheering_low_0" + (1 + k++ % 9), "act_applaud_" + (1 + k % 7));
            if (BattleSettings.AliveContestsFieldHours) _cheerUntil = _t + 6f;
        }

        /// <summary>Whether a contest is open now: at fixed hours when announced (archery 11-15 h, the race 14-18 h,
        /// wrestling 17-21 h), else always.</summary>
        public static bool Open(string contest)
        {
            if (!BattleSettings.AliveContestsAnnounce) return true;
            // (The campaign's hour, as shipped; a test that holds the world at an hour (CampaignTicker.ForcedHour) is answered by it.)
            float h = CampaignTicker.ForcedHour >= 0f ? CampaignTicker.ForcedHour : CampaignTime.Now.CurrentHourInDay;
            switch (contest)
            {
                case "archery": return h >= 11f && h < 15f;
                case "race": return h >= 14f && h < 18f;
                case "joust": return h >= 15f && h < 19f;
                default: return h >= 17f && h < 21f;
            }
        }

        public const string Schedule = "Archery at noon, the horse race at three, the joust at four, the wrestling at six.";

        private void Clear()
        {
            if (Running == "joust") FinishJoust(true);
            _crowd.Clear();
            foreach (var l in _leaving) { try { if (l.A != null && l.A.IsActive()) l.A.FadeOut(true, true); } catch (Exception) { } }
            _leaving.Clear();
            _cheerUntil = 0f;
            foreach (Agent a in _spawned) { try { if (a.IsActive()) a.FadeOut(true, true); } catch (Exception) { } }
            _spawned.Clear();
            foreach (GameEntity e in _field) { try { e?.Remove(0); } catch (Exception) { } }
            _field.Clear();
            _targets.Clear();
            Herald = null;
            Town = null;
            Running = null;
        }

        protected override void OnEndMission() => Clear();

        private Agent Spawn(CharacterObject c, Vec2 p, bool mounted)
        {
            if (c == null) return null;
            Vec3 at = OnNavmesh(p);
            if (!at.IsValid) return null;
            try
            {
                Vec2 dir = (FieldAt - p).IsNonZero() ? (FieldAt - p).Normalized() : new Vec2(1f, 0f);
                var data = new AgentBuildData(c).TroopOrigin(new SimpleAgentOrigin(c)).InitialPosition(in at).InitialDirection(in dir)
                    .CivilianEquipment(!mounted).NoHorses(!mounted).Controller(AgentControllerType.AI);
                Agent a = Mission.SpawnAgent(data);
                _spawned.Add(a);
                return a;
            }
            catch (Exception e)
            {
                Log.Info($"contests: {c.Name} could not be spawned: {e.Message}");
                return null;
            }
        }

        private GameEntity Prop(string prefab, Vec2 p, float yaw)
        {
            try
            {
                MatrixFrame f = MatrixFrame.Identity;
                f.rotation.RotateAboutUp(yaw);
                f.origin = new Vec3(p.x, p.y, Mission.Scene.GetTerrainHeight(p, true));
                GameEntity e = GameEntity.Instantiate(Mission.Scene, prefab, f);
                if (e != null) _field.Add(e);
                return e;
            }
            catch (Exception e)
            {
                Log.Info($"contests: prop {prefab}: {e.Message}");
                return null;
            }
        }

        private Vec3 OnNavmesh(Vec2 p)
        {
            Scene scene = Mission.Scene;
            foreach (float r in new[] { 0f, 2f, 5f, 10f })
            {
                for (int k = 0; k < (r == 0f ? 1 : 8); k++)
                {
                    Vec2 q = p + new Vec2((float)Math.Cos(k * Math.PI / 4), (float)Math.Sin(k * Math.PI / 4)) * r;
                    float h = scene.GetTerrainHeight(q, true);
                    var face = PathFaceRecord.NullFaceRecord;
                    foreach (float lift in new[] { 0.3f, 1f, 2f })
                    {
                        scene.GetNavMeshFaceIndex(ref face, new Vec3(q.x, q.y, h + lift), true);
                        if (face.IsValid()) return new Vec3(q.x, q.y, h + lift);
                    }
                }
            }
            return Vec3.Invalid;
        }

        private int Purse(int lo, int hi) => (int)(lo + (hi - lo) * MathF.Clamp((Town?.Town?.Prosperity ?? 3000f) / 8000f, 0f, 1f));

        private List<CharacterObject> Locals(int n, Func<CharacterObject, bool> where)
        {
            CultureObject c = Town.Culture;
            var pool = CharacterObject.All.Where(ch => ch.Culture == c && !ch.IsHero && ch.Occupation == Occupation.Soldier && where(ch)).OrderBy(ch => ch.Tier).ToList();
            var rnd = new Random(Town.StringId.GetHashCode() ^ (int)CampaignTime.Now.ToDays);
            return Enumerable.Range(0, n).Select(_ => pool.Count > 0 ? pool[rnd.Next(pool.Count)] : c.BasicTroop).ToList();
        }

        private int _stake;
        private float _odds = 2f;

        /// <summary>The odds on the player in a contest: the locals' skill over his own, from 1.5 (he is the better) to 4.</summary>
        public float OddsFor(string contest)
        {
            if (Town == null) return 2f;
            SkillObject skill = contest == "archery" ? DefaultSkills.Bow : contest == "wrestling" ? DefaultSkills.Athletics : DefaultSkills.Riding;
            var rivals = Locals(5, ch => contest == "race" || contest == "joust" ? ch.IsMounted : true);
            float theirs = rivals.Count > 0 ? (float)rivals.Average(c => c.GetSkillValue(skill)) : 60f;
            float mine = Math.Max(20, Hero.MainHero.GetSkillValue(skill));
            return MathF.Clamp(1f + theirs / mine, 1.5f, 4f);
        }

        /// <summary>The race's prize horse: one of the town's culture, tier 2-4, from the horse merchant.</summary>
        private void Horse()
        {
            CultureObject c = Town?.Culture;
            ItemObject horse = MBObjectManager.Instance.GetObjectTypeList<ItemObject>()
                .Where(i => i.ItemType == ItemObject.ItemTypeEnum.Horse && !i.NotMerchandise && i.Culture == c && (int)i.Tier >= 2 && (int)i.Tier <= 4)
                .OrderBy(i => i.StringId.GetHashCode() & 0xFFFF).FirstOrDefault();
            if (horse == null) return;
            MobileParty.MainParty.ItemRoster.AddToCounts(horse, 1);
            InformationManager.DisplayMessage(new InformationMessage($"The town's horse merchant leads out {horse.Name}: the winner's horse.", Colors.Green));
        }

        private void Win(string contest, int purse, float renown, SkillObject skill)
        {
            if (_stake > 0) { GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, (int)Math.Round(_stake * (BattleSettings.AliveContestsOdds ? _odds : 2f)), false); _stake = 0; }
            if (contest == "horse race" && BattleSettings.AliveContestsOdds) Horse();
            Deed($"{RoadsideExtras.Who()} won the {contest} at {Town?.Name}", Knowledge.Importance.Regional);
            Cheer();
            GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, purse, false);
            GainRenownAction.Apply(Hero.MainHero, renown, false);
            Hero.MainHero.AddSkillXp(skill, 200f);
            LastResult = $"you won the {contest} at {Town?.Name}: {purse} denars, renown +{renown:F0}";
            InformationManager.DisplayMessage(new InformationMessage(LastResult, Colors.Green));
            Log.Info("contests: " + LastResult);
        }

        private void Lose(string contest, string winner)
        {
            _stake = 0;
            Deed($"{winner} won the {contest} at {Town?.Name}", Knowledge.Importance.Local);
            Cheer();
            LastResult = $"{winner} won the {contest} at {Town?.Name}";
            InformationManager.DisplayMessage(new InformationMessage(LastResult));
            Log.Info("contests: " + LastResult);
        }

        // ================================================================ archery

        private sealed class Target { public GameEntity Entity; public DestructableComponent D; public float Range; public float LastHitAt = -99f; }
        private readonly List<Target> _targets = new List<Target>();
        private MissionEquipment _heldGear;
        private float _archeryUntil, _outOfArrowsAt;
        public int ArcheryScore { get; private set; }
        public int ArcheryHits { get; private set; }
        public List<(string Name, int Score)> ArcheryBoard { get; } = new List<(string, int)>();
        private Vec2 _mark;

        public bool StartArchery()
        {
            Agent me = Mission.MainAgent;
            if (Town == null || Running != null || me == null) return false;
            Vec2 centre = LivingWorld.MapToScene(Town.Position.ToVec2());
            Vec2 outward = (FieldAt - centre).Normalized();
            Vec2 side = outward.LeftVec();
            _mark = FieldAt + side * 10f;
            float[] ranges = { 30f, 30f, 50f, 50f, 70f };
            for (int i = 0; i < ranges.Length; i++)
            {
                Vec2 p = _mark + outward * ranges[i] + side * ((i % 2) * 6f - 3f);
                // alive_contests_pots: native's tournament targets (pots on stands, each with its DestructableComponent). The board
                // (archery_target) has only a physics shape: no hit was ever scored on it (run 20261112_234423: "0 targets with a
                // DestructableComponent of 5", the player's score 0 whatever he hit).
                GameEntity e = Prop(BattleSettings.AliveContestsPots ? "pot_archery_target_breakable" : "archery_target", p, (float)Math.Atan2(-outward.y, -outward.x) - (float)Math.PI / 2f);
                DestructableComponent d = e != null ? MBExtensions.CollectScriptComponentsIncludingChildrenRecursive<DestructableComponent>(e).FirstOrDefault() : null;
                if (d != null && BattleSettings.AliveContestsPotStationary)
                {
                    // as native's DestructableComponent does with each destruction state it makes at run time: Stationary, its frame marked changed
                    // vc8 run 20261126_212939: Stationary and in place (its body 0.00 m from the pot), the pot still read body flags 0x11 (Disabled | Moveable) and no
                    // arrow met it by the engine: its physics is switched on and the Disabled flag taken off, as RestoreEntity switches a state on
                    try
                    {
                        WeakGameEntity g = d.GameEntity;
                        int before = (int)g.BodyFlag;
                        bool wasOn = g.GetPhysicsState();
                        g.SetMobility(GameEntity.Mobility.Stationary);
                        g.RemoveBodyFlags(BodyFlags.Disabled, true);
                        g.SetPhysicsState(true, true);
                        g.SetFrameChanged();
                        if (i == 0) Log.Info($"contests: pot set up for the engine's arrows: flags {before:X} -> {(int)g.BodyFlag:X}, physics {(wasOn ? "on" : "off")} -> {(g.GetPhysicsState() ? "on" : "off")}, mobility {g.GetMobility()}");
                    }
                    catch (Exception ex) { Log.Info($"contests: a pot could not be set up for the engine's arrows: {ex.GetType().Name}: {ex.Message}"); }
                }
                var t = new Target { Entity = e, D = d, Range = ranges[i] };
                if (d != null) d.OnHitTakenWithImpact += (target, attacker, impact, dir, dmg) => OnHit(t, attacker, impact);
                _targets.Add(t);
            }
            // The contest kit: his own weapons held aside.
            _heldGear = new MissionEquipment();
            _heldGear.FillFrom(me.Equipment);
            for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++) me.RemoveEquippedWeapon(i);
            ItemObject bow = MBObjectManager.Instance.GetObject<ItemObject>("nordic_shortbow") ?? MBObjectManager.Instance.GetObject<ItemObject>("hunting_bow");
            ItemObject arrows = MBObjectManager.Instance.GetObject<ItemObject>("blunt_arrows") ?? MBObjectManager.Instance.GetObject<ItemObject>("default_arrows");
            if (bow != null) { var w = new MissionWeapon(bow, null, null); me.EquipWeaponWithNewEntity(EquipmentIndex.Weapon0, ref w); }
            if (arrows != null) { var w = new MissionWeapon(arrows, null, null, 10); me.EquipWeaponWithNewEntity(EquipmentIndex.Weapon1, ref w); }
            me.TeleportToPosition(OnNavmesh(_mark));
            ArcheryScore = ArcheryHits = 0;
            ArcheryBoard.Clear();
            _archeryUntil = _t + 120f;
            Running = "archery";
            Log.Info($"contests: archery at {Town.Name}: {_targets.Count(t => t.D != null)} targets with a DestructableComponent of {_targets.Count}, bow {bow?.StringId}, arrows {arrows?.StringId}");
            InformationManager.DisplayMessage(new InformationMessage("Ten arrows. The butts are at thirty, fifty and seventy paces.", Colors.Yellow));
            return true;
        }

        private void OnHit(Target t, Agent attacker, Vec3 impact)
        {
            if (Running != "archery" || attacker == null || !attacker.IsMainAgent) return;
            t.LastHitAt = _t;
            if (!_byPath)
            {
                NativeHits++;   // the engine's own missile met the pot (alive_contests_pot_stationary)
                Log.Info($"contests: the pot at {t.Range:F0} m met by the arrow itself (the engine's own collision)");
            }
            bool pot = t.D != null && BattleSettings.AliveContestsPots;
            // (a pot: its own centre, not its stand's foot; the component's entity is a WeakGameEntity, read for its position only)
            float off = pot ? (impact - PotCentre(t)).Length : t.Entity == null ? 1f : (impact - t.Entity.GlobalPosition).AsVec2.Length;
            int ring = off < 0.15f ? 10 : off < 0.3f ? 7 : off < 0.45f ? 4 : 1;
            ScoreHit(t.Range, ring);
            try { t.D?.Reset(); } catch (Exception) { }
        }

        /// <summary>A hit scored: the ring by the distance from the centre, worth more at range (tests call it too).</summary>
        public void ScoreHit(float range, int ring)
        {
            ArcheryHits++;
            ArcheryScore += ring * (range >= 70f ? 3 : range >= 50f ? 2 : 1);
            Log.Info($"contests: a hit at {range:F0} m, ring {ring}: score {ArcheryScore}");
        }

        public void ScoreHitForTest(int target, int ring) => ScoreHit(_targets.Count > target ? _targets[target].Range : 30f, ring);

        /// <summary>Where the butts stand (read only: what a player sees to aim at).</summary>
        public IReadOnlyList<Vec3> TargetCentres => _targets.Where(t => t.Entity != null).Select(t => t.D != null ? PotCentre(t) : t.Entity.GlobalPosition).ToList();

        /// <summary>Where a pot is aimed at and scored from: with alive_contests_pot_centre the middle of its physics box (its origin is its foot, where it stands on its post:
        /// ten arrows aimed at the foot flew through it and touched no pot, runs 20261125_020713 / 021319), else the origin as before.</summary>
        private static Vec3 PotCentre(Target t)
        {
            Vec3 o = t.D.GameEntity.GlobalPosition;
            if (!BattleSettings.AliveContestsPotCentre) return o;
            float dx = 0f, dy = 0f, dz = float.NaN;
            try
            {
                Vec3 c = t.D.GameEntity.ComputeGlobalPhysicsBoundingBoxCenter();
                dx = c.x - o.x; dy = c.y - o.y; dz = c.z - o.z;
            }
            catch (Exception) { }
            return o + new Vec3(0f, 0f, CalradiaWorldEngine.Gameplay.Logic.PotAimRules.Rise(dx, dy, dz));
        }

        /// <summary>The pot's body as the engine holds it (shape, body flags), for the log: a run that scores no hit says whether there was anything to hit.</summary>
        private static string BodyOf(WeakGameEntity g)
        {
            try
            {
                bool has = g.HasBody();
                string shape = has ? g.GetBodyShape()?.GetName() : null;
                // (vc7 run 20261125_095515: rays through the pot met nothing. Where the engine holds its body, its mobility and its physics box say why.)
                Vec3 pos = g.GlobalPosition, body = g.GetBodyWorldTransform().origin;
                (Vec3 lo, Vec3 hi) = g.ComputeGlobalPhysicsBoundingBoxMinMax();
                return $"{(has ? shape ?? "a shape" : "no body")}, flags {(int)g.BodyFlag:X} (desc {(int)g.PhysicsDescBodyFlag:X}), mobility {g.GetMobility()}, " +
                       $"the body's own frame at ({body.x:F2},{body.y:F2},{body.z:F2}) {(body - pos).Length:F2} m from the pot, physics box ({lo.x:F2},{lo.y:F2},{lo.z:F2})-({hi.x:F2},{hi.y:F2},{hi.z:F2})";
            }
            catch (Exception e) { return "unread: " + e.Message; }
        }

        /// <summary>A ray from the archer's eye to a point and half a metre past it: what it meets first and how far, against how far the point is (a pot with a body stops it
        /// at the point; a ray that goes through says nothing is there to hit).</summary>
        private static string RayTo(Vec3 from, Vec3 to)
        {
            try
            {
                float len = (to - from).Length;
                Vec3 beyond = to + (to - from).NormalizedCopy() * 0.5f;
                if (!Mission.Current.Scene.RayCastForClosestEntityOrTerrain(from, beyond, out float d, out WeakGameEntity e, 0.01f, BodyFlags.None)) return $"free to {len + 0.5f:F1} m";
                return $"{(e.IsValid ? e.Name : "the ground")} at {d:F1} of {len:F1} m";
            }
            catch (Exception ex) { return "unread: " + ex.Message; }
        }

        /// <summary>Per pot, what a ray from the eye meets going to its foot and to its middle (for the log before the arrows go).</summary>
        public string AimReport(Vec3 eye) => string.Join("; ", _targets.Where(t => t.D != null).Select(t =>
            $"{t.Range:F0} m: ray to its foot {RayTo(eye, t.D.GameEntity.GlobalPosition)}, to its middle {RayTo(eye, PotCentre(t))}"));

        /// <summary>Each butt as the log should read it: range, where its component (the pot) and its root (the stand) stand, its hit points, and whether it is
        /// disabled or breaks on any hit (a run that scores no hit says what it was shooting at).</summary>
        public string TargetReport() => string.Join("; ", _targets.Select(t =>
        {
            if (t.D == null) return $"{t.Range:F0} m: no destructible component" + (t.Entity != null ? $" (root at {t.Entity.GlobalPosition.x:F1}, {t.Entity.GlobalPosition.y:F1}, {t.Entity.GlobalPosition.z:F1})" : "");
            Vec3 p = t.D.GameEntity.GlobalPosition, r = t.Entity != null ? t.Entity.GlobalPosition : p;
            return $"{t.Range:F0} m: pot at ({p.x:F1}, {p.y:F1}, {p.z:F1}), stand at ({r.x:F1}, {r.y:F1}, {r.z:F1}), hp {t.D.HitPoint:F2}/{t.D.MaxHitPoint:F2}" +
                   (t.D.IsDisabled ? ", DISABLED" : "") + (t.D.DestroyOnAnyHit ? ", breaks on any hit" : "") +
                   (BattleSettings.AliveContestsPotCentre ? $", body {BodyOf(t.D.GameEntity)}, aimed {PotCentre(t).z - p.z:+0.00;-0.00} m over its foot" : "");
        }));

        /// <summary>Pots broken and scored by the poll (alive_contests_pots), for tests and reports.</summary>
        public int PotsBroken { get; private set; }

        /// <summary>alive_contests_pots: a pot struck is scored and set up again, whether or not its impact event came (a breakable
        /// pot is destroyed by any hit). An impact already scored has reset it, so it is not counted twice.</summary>
        private void PollPots()
        {
            if (!BattleSettings.AliveContestsPots) return;
            foreach (Target t in _targets)
            {
                if (t.D == null || t.D.MaxHitPoint <= 0f || t.D.HitPoint >= t.D.MaxHitPoint - 1e-4f) continue;
                PotsBroken++;
                ScoreHit(t.Range, 10);
                Log.Info($"contests: a pot at {t.Range:F0} m broken (scored by the poll)");
                try { t.D.Reset(); } catch (Exception e) { Log.Info($"contests: a pot could not be set up again: {e.Message}"); }
            }
        }

        // ---------------------------------------------------------------- alive_contests_path_hits

        private readonly Dictionary<int, Vec3> _arrowWas = new Dictionary<int, Vec3>();
        private readonly HashSet<int> _arrowScored = new HashSet<int>();
        private readonly List<int> _arrowGone = new List<int>();
        /// <summary>Arrows that broke a pot by their own path (alive_contests_path_hits), for tests and reports.</summary>
        public int PathHits { get; private set; }
        /// <summary>Pots met by the arrow itself: the engine's own missile collision raised the pot's impact event (alive_contests_pot_stationary).</summary>
        public int NativeHits { get; private set; }
        private bool _byPath;   // (an impact raised by PathHitsTick, not by the engine)

        /// <summary>Each of the player's arrows, one tick's step at a time, against each standing pot's physics box: one that passes through breaks the pot by
        /// native's own TriggerOnHit (its impact event scores it, OnHit), or is scored here if that event does not come. An arrow scores once.</summary>
        private void PathHitsTick()
        {
            if (!BattleSettings.AliveContestsPathHits || !BattleSettings.AliveContestsPots) return;
            Agent me = Mission.MainAgent;
            if (me == null) return;
            _arrowGone.Clear();
            foreach (int id in _arrowWas.Keys) _arrowGone.Add(id);
            var missiles = Mission.MissilesList;
            for (int i = 0; i < missiles.Count; i++)
            {
                Mission.Missile m = missiles[i];
                if (m == null || m.ShooterAgent != me || m.Entity == null) continue;
                int id = m.Index;
                Vec3 now = m.Entity.GlobalPosition;
                _arrowGone.Remove(id);
                if (_arrowWas.TryGetValue(id, out Vec3 was) && !_arrowScored.Contains(id))
                {
                    foreach (Target t in _targets)
                    {
                        if (t.D == null || t.D.IsDestroyed) continue;
                        Box(t, out Vec3 lo, out Vec3 hi);
                        if (!Logic.PotAimRules.SegmentHitsBox(was.x, was.y, was.z, now.x, now.y, now.z, lo.x, lo.y, lo.z, hi.x, hi.y, hi.z, out float f)) continue;
                        _arrowScored.Add(id);
                        // (the engine's own missile met it this moment (alive_contests_pot_stationary): scored already, not twice)
                        if (_t - t.LastHitAt < 0.5f) break;
                        Vec3 impact = was + (now - was) * f;
                        Vec3 dir = (now - was).NormalizedCopy();
                        PathHits++;
                        Log.Info($"contests: arrow {id} went through the pot at {t.Range:F0} m (its path, alive_contests_path_hits): {(impact - PotCentre(t)).Length:F2} m from its middle");
                        int before = ArcheryHits;
                        _byPath = true;
                        try { MissionWeapon w = m.Weapon; t.D.TriggerOnHit(me, 10, impact, dir, in w, id, null); }
                        catch (Exception e) { Log.Info($"contests: the pot would not take the hit: {e.GetType().Name}: {e.Message}"); }
                        finally { _byPath = false; }
                        if (ArcheryHits == before) { _byPath = true; OnHit(t, me, impact); _byPath = false; }   // (the component's own impact event did not come: scored here)
                        break;
                    }
                }
                _arrowWas[id] = now;
            }
            foreach (int id in _arrowGone) { _arrowWas.Remove(id); _arrowScored.Remove(id); }
        }

        /// <summary>A pot's box: the engine's physics box when it looks like one pot, else half a metre round its middle.</summary>
        private static void Box(Target t, out Vec3 lo, out Vec3 hi)
        {
            try
            {
                (Vec3 a, Vec3 b) = t.D.GameEntity.ComputeGlobalPhysicsBoundingBoxMinMax();
                if (Logic.PotAimRules.BoxPlausible(a.x, a.y, a.z, b.x, b.y, b.z)) { lo = a; hi = b; return; }
            }
            catch (Exception) { }
            Vec3 c = PotCentre(t);
            float h = Logic.PotAimRules.FallbackHalf;
            lo = c - new Vec3(h, h, h);
            hi = c + new Vec3(h, h, h);
        }

        private void ArcheryTick()
        {
            PathHitsTick();
            PollPots();
            Agent me = Mission.MainAgent;
            bool outOfArrows = me != null && (me.Equipment[EquipmentIndex.Weapon1].IsEmpty || me.Equipment[EquipmentIndex.Weapon1].Amount == 0);
            if (!outOfArrows) _outOfArrowsAt = 0f;
            else if (_outOfArrowsAt == 0f) _outOfArrowsAt = _t;   // the last arrow is still in the air: score it before the board is read
            if (_t > _archeryUntil || outOfArrows && _t > _outOfArrowsAt + 4f) FinishArchery();
        }

        public void FinishArchery()
        {
            if (Running != "archery") return;
            Running = null;
            Agent me = Mission.MainAgent;
            if (me != null && _heldGear != null)
            {
                for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++) me.RemoveEquippedWeapon(i);
                for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++)
                {
                    MissionWeapon w = _heldGear[i];
                    if (!w.IsEmpty) me.EquipWeaponWithNewEntity(i, ref w);
                }
            }
            _heldGear = null;
            var rnd = new Random((int)(_t * 100));
            foreach (CharacterObject c in Locals(5, ch => ch.GetSkillValue(DefaultSkills.Bow) > 30))
            {
                float p = 0.3f + c.GetSkillValue(DefaultSkills.Bow) / 300f;
                int score = 0;
                for (int shot = 0; shot < 10; shot++) if (rnd.NextDouble() < p) score += (rnd.Next(4) == 0 ? 7 : 4) * (1 + shot % 3);
                ArcheryBoard.Add((c.Name.ToString(), score));
            }
            ArcheryBoard.Add(("You", ArcheryScore));
            var best = ArcheryBoard.OrderByDescending(x => x.Score).First();
            Log.Info($"contests: archery board: {string.Join(", ", ArcheryBoard.Select(x => $"{x.Name} {x.Score}"))}");
            if (best.Name == "You") Win("archery", Purse(100, 300), 2f, DefaultSkills.Bow);
            else Lose("archery", best.Name);
            foreach (Target t in _targets) { try { t.Entity?.Remove(0); _field.Remove(t.Entity); } catch (Exception) { } }
            _targets.Clear();
        }

        public bool PlayerWeaponsRestored(MissionEquipment before)
        {
            Agent me = Mission.MainAgent;
            if (me == null || before == null) return false;
            for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++)
                if ((before[i].Item?.StringId ?? "") != (me.Equipment[i].Item?.StringId ?? "")) return false;
            return true;
        }

        // ================================================================ horse race

        private readonly List<Vec3> _checkpoints = new List<Vec3>();
        private readonly Dictionary<Agent, int> _next_ = new Dictionary<Agent, int>();
        private readonly List<Agent> _riders = new List<Agent>();
        private readonly List<string> _finish = new List<string>();
        private int _playerNext;
        private float _raceUntil;
        public IReadOnlyList<Vec3> Checkpoints => _checkpoints;
        public IReadOnlyList<string> FinishOrder => _finish;
        public int PlayerCheckpoint => _playerNext;

        public bool StartRace()
        {
            Agent me = Mission.MainAgent;
            if (Town == null || Running != null || me == null) return false;
            if (BattleSettings.AliveContestsRaceFlags && me.MountAgent == null)
            {
                // (as the joust: on foot there is no race; the stake goes back -- the talk's own rule when a start is refused)
                InformationManager.DisplayMessage(new InformationMessage("You'll need a horse for the race.", Colors.Red));
                return false;
            }
            Vec2 centre = LivingWorld.MapToScene(Town.Position.ToVec2());
            Vec2 start = FieldAt;
            float a0 = (float)Math.Atan2(start.y - centre.y, start.x - centre.x);
            _checkpoints.Clear();
            for (int i = 1; i <= 6; i++)
            {
                float a = a0 + i * (float)Math.PI * 2f / 6f;
                Vec2 p = centre + new Vec2((float)Math.Cos(a), (float)Math.Sin(a)) * Math.Max(400f, (start - centre).Length);
                if (i == 6) p = start;
                Vec3 at = OnNavmesh(p);
                if (!at.IsValid) continue;
                _checkpoints.Add(at);
                Prop("flag_pole_big_cloth", at.AsVec2, 0f);
            }
            if (_checkpoints.Count < 3) { Log.Info("contests: no course"); return false; }
            _riders.Clear();
            _next_.Clear();
            _finish.Clear();
            int k = 0;
            foreach (CharacterObject c in Locals(5, ch => ch.IsMounted))
            {
                // (alive_contests_field_hours: 25 m off beyond the herald, away from the player, not on the herald's own spot)
                Vec2 off = BattleSettings.AliveContestsFieldHours ? RiderLine(start, me) * 25f + RiderLine(start, me).LeftVec() * (3f * k - 6f) : new Vec2(0f, 3f) * k;
                k++;
                Agent r = Spawn(c, start + off, true);
                if (r == null) continue;
                _riders.Add(r);
                _next_[r] = 0;
            }
            _playerNext = 0;
            _raceUntil = _t + 600f;
            Running = "race";
            Log.Info($"contests: horse race at {Town.Name}: {_checkpoints.Count} checkpoints, {_riders.Count} riders ({_riders.Count(r => r.HasMount)} mounted)");
            InformationManager.DisplayMessage(new InformationMessage("Once round the flags, and back to the herald. Go!", Colors.Yellow));
            return true;
        }

        /// <summary>alive_contests_race_flags (the relay's audit, things_to_do row 52): the rider is told each flag he passes, and where
        /// the next one lies; before, a passed flag was written to the log only, so nothing on screen said the race was going right.</summary>
        private void RaceFlagSaid(Agent me)
        {
            int n = _checkpoints.Count, at = _playerNext;
            int ahead = _finish.Count(x => x != "You") + _riders.Count(r => r.IsActive() && _next_.TryGetValue(r, out int rn) && rn > at && rn < n);
            string place = at == n ? (ahead == 0 ? "first" : $"{ahead + 1}{(ahead + 1 == 2 ? "nd" : ahead + 1 == 3 ? "rd" : "th")}") : (ahead == 0 ? "in the lead" : $"{ahead} ahead of you");
            string text;
            if (at >= n) text = $"Back at the herald: you finish {place}.";
            else
            {
                Vec2 d = _checkpoints[at].AsVec2 - me.Position.AsVec2;
                string next = at == n - 1 ? "the herald's flag, the finish" : $"flag {at + 1}";
                text = $"Flag {at} of {n - 1} passed ({place}). Next: {next}, {Realm.PartyTracks.Compass(d)}, {d.Length:F0} m.";
            }
            InformationManager.DisplayMessage(new InformationMessage(text, Colors.Yellow));
        }

        private void RaceTick()
        {
            Agent me = Mission.MainAgent;
            if (me != null && _playerNext < _checkpoints.Count && (me.Position.AsVec2 - _checkpoints[_playerNext].AsVec2).Length < 15f)
            {
                _playerNext++;
                Log.Info($"contests: you passed checkpoint {_playerNext} of {_checkpoints.Count}");
                if (_playerNext == _checkpoints.Count) _finish.Add("You");
                if (BattleSettings.AliveContestsRaceFlags) RaceFlagSaid(me);
            }
            foreach (Agent r in _riders.Where(x => x.IsActive()).ToList())
            {
                int n = _next_[r];
                if (n >= _checkpoints.Count) continue;
                if ((r.Position.AsVec2 - _checkpoints[n].AsVec2).Length < 15f)
                {
                    _next_[r] = ++n;
                    if (n == _checkpoints.Count) { _finish.Add(r.Name.ToString()); r.DisableScriptedMovement(); continue; }
                }
                var wp = new WorldPosition(Mission.Scene, _checkpoints[n]);
                r.SetScriptedPosition(ref wp, false, Agent.AIScriptedFrameFlags.NeverSlowDown);
                float pace = 8f + (r.Character?.GetSkillValue(DefaultSkills.Riding) ?? 50) / 40f;
                if (BattleSettings.AliveContestsWind && Survival.HorseWind.Instance != null) pace = WindCap(r, pace);   // (the player's HorseWind rule, as a cap)
                (r.MountAgent ?? r).SetMaximumSpeedLimit(pace, false);
            }
            bool everyone = _finish.Count >= _riders.Count(x => x.IsActive()) + 1;
            if (everyone || _t > _raceUntil || _finish.Contains("You") && _finish.Count >= 3) FinishRace();
        }

        /// <summary>The AI rider's horse wind: over a gallop it builds exertion (blown at 1: held to a canter until 0.3), as
        /// <see cref="Survival.HorseWind"/> does for the player's horse.</summary>
        private float WindCap(Agent rider, float pace)
        {
            Vec2 now = rider.Position.AsVec2;
            _wind.TryGetValue(rider, out var w);
            float speed = _dt > 0f && w.Last.IsValid ? (now - w.Last).Length / _dt : 0f;
            float e = w.Exertion;
            if (speed > Survival.HorseWind.GallopSpeed && speed < 40f) e += _dt * (0.6f + (speed - Survival.HorseWind.GallopSpeed) / 8f) / Survival.HorseWind.SecondsToBlow;
            else e -= _dt * (speed < 3f ? 1f / 60f : 1f / 150f);
            e = MathF.Clamp(e, 0f, 1.2f);
            bool blown = w.Blown;
            if (!blown && e >= 1f) { blown = true; Log.Info($"contests: {rider.Name}'s horse is blown"); }
            else if (blown && e <= 0.3f) blown = false;
            _wind[rider] = (e, blown, now);
            return blown ? Math.Min(pace, Survival.HorseWind.BlownSpeed) : pace;
        }

        /// <summary>Tests: the player passes the next checkpoint (as riding through it).</summary>
        public void PassForTest()
        {
            if (_playerNext >= _checkpoints.Count) return;
            Mission.MainAgent.TeleportToPosition(_checkpoints[_playerNext]);
        }

        public void FinishRace()
        {
            if (Running != "race") return;
            Running = null;
            Log.Info($"contests: race order: {string.Join(", ", _finish)}");
            if (_finish.FirstOrDefault() == "You") Win("horse race", Purse(150, 400), 2f, DefaultSkills.Riding);
            else Lose("horse race", _finish.FirstOrDefault() ?? "nobody");
            foreach (Agent r in _riders)
            {
                if (BattleSettings.AliveContestsFieldHours) { SendOff(r); continue; }
                try { if (r.IsActive()) r.FadeOut(false, true); } catch (Exception) { }
            }
            _riders.Clear();
            _wind.Clear();
        }

        /// <summary>From the field's start away from the player (the riders' line, alive_contests_field_hours).</summary>
        private static Vec2 RiderLine(Vec2 start, Agent me)
        {
            Vec2 d = me != null ? start - me.Position.AsVec2 : Vec2.Zero;
            return d.IsNonZero() ? d.Normalized() : new Vec2(1f, 0f);
        }

        /// <summary>A wrestler's place (alive_contests_field_hours): outside the crowd's 6-9 m ring, out of sight where there is such a
        /// place within 40 m of the field, else at 12 m.</summary>
        private Vec2 WrestlerAt(Vec2 ring)
        {
            foreach (float r in new[] { 20f, 28f, 36f })
            {
                Vec2 p = FieldAt + ring * r;
                if (AlivePeople.Hidden(new Vec3(p.x, p.y, Mission.Scene.GetTerrainHeight(p, true) + 1f))) return p;
            }
            return FieldAt + ring * 12f;
        }

        // ================================================================ wrestling

        private readonly List<(string Name, Agent Agent, int Athletics)> _bracket = new List<(string, Agent, int)>();
        private FistFights.Fight _bout;
        private int _round;
        public int Round => _round;
        public FistFights.Fight Bout => _bout;
        public List<string> BracketLog { get; } = new List<string>();

        public bool StartWrestling()
        {
            Agent me = Mission.MainAgent;
            if (Town == null || Running != null || me == null || FistFights.Instance == null) return false;
            _bracket.Clear();
            BracketLog.Clear();
            _bracket.Add(("You", me, Hero.MainHero.GetSkillValue(DefaultSkills.Athletics)));
            int k = 0;
            foreach (CharacterObject c in Locals(7, ch => true))
            {
                Vec2 ring = new Vec2((float)Math.Cos(k * 0.9f), (float)Math.Sin(k * 0.9f));
                Agent a = Spawn(c, BattleSettings.AliveContestsFieldHours ? WrestlerAt(ring) : FieldAt + ring * 8f, false);
                k++;
                if (a != null) _bracket.Add((c.Name.ToString() + " " + k, a, c.GetSkillValue(DefaultSkills.Athletics)));
            }
            _round = 0;
            Running = "wrestling";
            Log.Info($"contests: wrestling at {Town.Name}: a bracket of {_bracket.Count}");
            NextRound();
            return true;
        }

        private void NextRound()
        {
            _round++;
            if (_bracket.Count <= 1 || !_bracket.Any(b => b.Name == "You"))
            {
                // The player is out (or alone): the rest is rolled.
                var rnd = new Random((int)(_t * 10));
                while (_bracket.Count > 1)
                {
                    var a = _bracket[0]; var b = _bracket[1];
                    var w = rnd.Next(a.Athletics + b.Athletics + 2) <= a.Athletics ? a : b;
                    BracketLog.Add($"round {_round}: {a.Name} v {b.Name}: {w.Name}");
                    _bracket.Remove(w.Name == a.Name ? b : a);
                    _bracket.Remove(w); _bracket.Add(w);
                }
                FinishWrestling(_bracket.FirstOrDefault().Name ?? "nobody");
                return;
            }
            // AI pairs rolled; the player's bout fought.
            var rnd2 = new Random(_round * 31 + (int)_t);
            var you = _bracket.First(b => b.Name == "You");
            var rest = _bracket.Where(b => b.Name != "You").ToList();
            var foe = rest[0];
            var survivors = new List<(string, Agent, int)> { you };
            for (int i = 1; i + 1 < rest.Count; i += 2)
            {
                var w = rnd2.Next(rest[i].Athletics + rest[i + 1].Athletics + 2) <= rest[i].Athletics ? rest[i] : rest[i + 1];
                BracketLog.Add($"round {_round}: {rest[i].Name} v {rest[i + 1].Name}: {w.Name}");
                survivors.Add(w);
            }
            if (rest.Count % 2 == 0 && rest.Count > 1) survivors.Add(rest[rest.Count - 1]);   // a bye
            _bracket.Clear();
            _bracket.AddRange(survivors);
            _bracket.Add(foe);
            _bout = FistFights.Instance.Start(new[] { you.Agent }, new[] { foe.Agent }, winner =>
            {
                BracketLog.Add($"round {_round}: You v {foe.Name}: {(winner == 1 ? "You" : foe.Name)}");
                if (winner == 1) _bracket.Remove(foe); else _bracket.Remove(you);
                _bout = null;
            }, 90f, $"wrestling round {_round}");
            if (_bout == null) FinishWrestling("nobody");
        }

        private void WrestlingTick()
        {
            if (_bout == null && Running == "wrestling")
            {
                if (_bracket.Count <= 1 || !_bracket.Any(b => b.Name == "You")) NextRound();
                else NextRound();
            }
        }

        private void FinishWrestling(string winner)
        {
            if (Running != "wrestling") return;
            Running = null;
            Log.Info($"contests: wrestling: {string.Join("; ", BracketLog)}");
            if (winner == "You") Win("wrestling", Purse(80, 200), 1f, DefaultSkills.Athletics);
            else Lose("wrestling", winner);
            if (BattleSettings.AliveContestsFieldHours)
            {
                // (the bracket's men walk off; the herald and the crowd stay)
                foreach (var b in _bracket) if (b.Agent != null && b.Agent != Mission.MainAgent && !_crowd.Contains(b.Agent)) SendOff(b.Agent);
            }
            else foreach (Agent a in _spawned.Where(x => x != Herald).ToList()) { try { if (a.IsActive()) a.FadeOut(false, true); } catch (Exception) { } _spawned.Remove(a); }
            _bracket.Clear();
        }

        // ================================================================ the herald

        public static void AddDialogs(CampaignGameStarter st)
        {
            st.AddDialogLine("cwe_contest_start", "start", "cwe_contest", "{=!}{CWE_CONTEST_GREET}", IsHerald, null, 200);
            st.AddPlayerLine("cwe_contest_archery", "cwe_contest", "close_window", "{=cwe_contest_archery}Put me down for the archery.", () => Open("archery") && !BattleSettings.AliveContestsBets, () => _after = () => Instance?.StartArchery());
            st.AddPlayerLine("cwe_contest_race", "cwe_contest", "close_window", "{=cwe_contest_race}I'll ride in the race.", () => Open("race") && !BattleSettings.AliveContestsBets, () => _after = () => Instance?.StartRace());
            st.AddPlayerLine("cwe_contest_wrestling", "cwe_contest", "close_window", "{=cwe_contest_wrestle}I'll try the wrestling.", () => Open("wrestling") && !BattleSettings.AliveContestsBets, () => _after = () => Instance?.StartWrestling());
            st.AddPlayerLine("cwe_contest_joust", "cwe_contest", "close_window", "{=cwe_contest_joust}Enter me in the lists. I'll joust.", () => BattleSettings.AliveContestsJoust && Open("joust") && !BattleSettings.AliveContestsBets, () => _after = () => Instance?.StartJoust());
            st.AddPlayerLine("cwe_contest_joust_b", "cwe_contest", "cwe_contest_stake", "{=cwe_contest_joust}Enter me in the lists. I'll joust.", () => BattleSettings.AliveContestsJoust && Open("joust") && BattleSettings.AliveContestsBets, () => _chosen = "joust");
            // With wagers: the contest is chosen, then the stake.
            st.AddPlayerLine("cwe_contest_archery_b", "cwe_contest", "cwe_contest_stake", "{=cwe_contest_archery}Put me down for the archery.", () => Open("archery") && BattleSettings.AliveContestsBets, () => _chosen = "archery");
            st.AddPlayerLine("cwe_contest_race_b", "cwe_contest", "cwe_contest_stake", "{=cwe_contest_race}I'll ride in the race.", () => Open("race") && BattleSettings.AliveContestsBets, () => _chosen = "race");
            st.AddPlayerLine("cwe_contest_wrestling_b", "cwe_contest", "cwe_contest_stake", "{=cwe_contest_wrestle}I'll try the wrestling.", () => Open("wrestling") && BattleSettings.AliveContestsBets, () => _chosen = "wrestling");
            st.AddDialogLine("cwe_contest_stake_q", "cwe_contest_stake", "cwe_contest_stake_pick", "{=!}A wager on yourself, then? The crowd likes a man who backs himself. {CWE_ODDS_TEXT}", () =>
            {
                float odds = BattleSettings.AliveContestsOdds ? (Instance?.OddsFor(_chosen) ?? 2f) : 2f;
                MBTextManager.SetTextVariable("CWE_ODDS_TEXT", odds >= 3.5f ? $"The locals fancy themselves; I'll give you {odds:F1} to one." : odds >= 2f ? $"I'll pay {odds:F1} for one if you win." : $"You're the favourite: only {odds:F1} for one.");
                return true;
            }, null);
            st.AddPlayerLine("cwe_contest_stake_0", "cwe_contest_stake_pick", "close_window", "{=cwe_contest_stake_0}No wager.", null, () => Choose(0));
            st.AddPlayerLine("cwe_contest_stake_20", "cwe_contest_stake_pick", "close_window", "{=cwe_contest_stake_20}Twenty denars.", null, () => Choose(20), 100, (out TextObject why) => CanStake(20, out why));
            st.AddPlayerLine("cwe_contest_stake_50", "cwe_contest_stake_pick", "close_window", "{=cwe_contest_stake_50}Fifty denars.", null, () => Choose(50), 100, (out TextObject why) => CanStake(50, out why));
            st.AddPlayerLine("cwe_contest_stake_100", "cwe_contest_stake_pick", "close_window", "{=cwe_contest_stake_100}A hundred denars.", null, () => Choose(100), 100, (out TextObject why) => CanStake(100, out why));
            st.AddPlayerLine("cwe_contest_bye", "cwe_contest", "close_window", "{=cwe_contest_bye}Not today.", null, null, 1);
        }

        private static Action _after;
        private static string _chosen = "";

        private static bool CanStake(int amount, out TextObject why)
        {
            why = null;
            if (Hero.MainHero.Gold >= amount) return true;
            why = new TextObject("{=cwe_alive_nocoin}You haven't the coin.");
            return false;
        }

        /// <summary>The stake taken (kept by the herald until the result), then the chosen contest once the talk has closed.</summary>
        private static void Choose(int stake)
        {
            Contests c = Instance;
            if (c == null) return;
            if (stake > 0) GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, stake, false);
            c._stake = stake;
            c._odds = BattleSettings.AliveContestsOdds ? c.OddsFor(_chosen) : 2f;
            string which = _chosen;
            _after = () =>
            {
                bool started = which == "archery" ? c.StartArchery() : which == "race" ? c.StartRace() : which == "joust" ? c.StartJoust() : c.StartWrestling();
                if (!started && c._stake > 0) { GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, c._stake, false); c._stake = 0; }
                else c.Cheer();
            };
        }

        private static bool IsHerald()
        {
            Contests c = Instance;
            if (c == null || !BattleSettings.AliveContests || c.Herald == null) return false;
            if ((Agent)Campaign.Current.ConversationManager.OneToOneConversationAgent != c.Herald) return false;
            bool feast = c.Town?.Town != null && !c.Town.Town.HasTournament;   // (alive_contests_feast: held for the feast day)
            MBTextManager.SetTextVariable("CWE_CONTEST_GREET", (feast ? $"Contests for {(Occasion(c.Town) == "its market day" ? "market day" : "the feast day")} at {c.Town?.Name}! Archery, the horse race and the wrestling, open to all comers. Prizes in silver!"
                                                                      : $"Contests for the tournament at {c.Town?.Name}! Archery, the horse race and the wrestling, open to all comers. Prizes in silver!") +
                                                              (BattleSettings.AliveContestsAnnounce ? " " + Schedule : ""));
            return true;
        }

        /// <summary>Every mission tick (from <see cref="Happenings"/>): a contest starts once the talk has closed.</summary>
        internal static void Tick()
        {
            if (_after == null || Campaign.Current?.ConversationManager?.IsConversationInProgress == true) return;
            Action a = _after;
            _after = null;
            try { a(); } catch (Exception e) { Log.Info($"contests: {e.GetType().Name}: {e.Message}"); }
        }
    }

    /// <summary>"Talk" to the contest herald (the interaction framework).</summary>
    public class ContestHeraldHandler : IInteractionHandler
    {
        public string Id => "contests";

        public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
        {
            verb = GameTexts.FindText("str_ui_talk");
            Contests c = Contests.Instance;
            return BattleSettings.AliveContests && c?.Herald != null && target is Agent a && a == c.Herald && c.Running == null &&
                   Campaign.Current?.ConversationManager?.IsConversationInProgress != true;
        }

        public bool Interact(Agent player, IFocusable target) =>
            target is Agent a && Conversation.OpenWorldConversations.Instance != null && Conversation.OpenWorldConversations.Instance.StartTalk(a);
    }
}
