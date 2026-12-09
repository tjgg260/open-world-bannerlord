using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Wildlife
{
    /// <summary>
    /// Wolves (WISHLIST_WORLD 4, battle_settings wildlife_wolves): at night (21-5), in the wild (1.5 km from a town or
    /// castle, 600 m from a village) on forest, hills, snow, steppe or plain, now and then a pack of 3-6 (one more in
    /// winter) comes for the player, twice as likely to a pitched camp (Gameplay/Camp). It closes to ~70 m, then circles
    /// the camp or the player at 40-60 m.
    /// <list type="bullet">
    /// <item><b>Fire keeps them off:</b> the camp's fires (the camp the player pitched, 25 m round its middle) hold the
    /// ring at 45 m and no wolf comes in; a lit torch in the player's hand holds them at 22 m. Held off twice, the pack
    /// gives up and goes.</item>
    /// <item><b>Without fire</b> and with fewer than six of the player's men near, the pack goes in: each wolf runs at
    /// the player and bites (WildlifeLogic.Bite, <see cref="Species.Bite"/>; never below the player floor: at the floor
    /// the pack drags down the player's packs and makes off with some meat).</item>
    /// <item><b>Hurt, they break:</b> a wolf that is hit runs back to the ring; three hits or two dead wolves and the pack
    /// runs; dawn sends it off. A dead wolf is a carcass to skin (its hide).</item>
    /// </list>
    /// Howls: none (no native wolf sound; the asset list has them for the import).
    /// </summary>
    public partial class WildlifeLogic
    {
        public const float PackSpawnMin = Logic.PackRules.SpawnMin, PackSpawnMax = Logic.PackRules.SpawnMax, CampFireRadius = 25f, CampKeepOff = 45f, TorchKeepOff = 22f;

        // A wolf that has not moved while its pack comes in (run 20261124_194505: two of four never left their spawn): where it stands and when it last moved,
        // logged once each (WolvesStill), so the next run says why (its spot on the navmesh, its height over the ground).
        private readonly Dictionary<Agent, (Vec2 At, float Since, bool Said)> _wolfStill = new Dictionary<Agent, (Vec2, float, bool)>();
        /// <summary>Wolves that stood still 10 s or more while their pack came in (tests and the log).</summary>
        public int WolvesStill { get; private set; }
        /// <summary>Orders to a beast dropped because their point was off the navmesh (WildlifeLogic.Script; diagnostic).</summary>
        public int ScriptOffMesh { get; private set; }
        /// <summary>Orders whose point was off the navmesh and went on to a point nearer the beast instead (wildlife_packs_come; PackRules.Fallback).</summary>
        public int ScriptMended { get; private set; }

        /// <summary>Tests: the pack's circling and attack phases shortened by this factor.</summary>
        public static float PackTimeScale = 1f;

        private Group _pack;
        private float _nextPackCheck, _packCooldownUntil;
        private bool _campWas;
        private Vec2 _campAt;
        private readonly List<Vec2> _testFires = new List<Vec2>();

        public Group Pack => _pack;
        public int Packs { get; private set; }
        public int PackAttacks { get; private set; }
        public int PacksHeldOff { get; private set; }
        public string LastPack { get; private set; } = "";
        /// <summary>The nearest any wolf of the pack came to the fire's middle while a fire held them (tests).</summary>
        public float ClosestToFire { get; private set; } = float.MaxValue;
        /// <summary>Spawn spots refused as no walk reaches the pack's focus from them (wildlife_pack_reach).</summary>
        public int PackSpotsUnreached { get; private set; }

        /// <summary>Whether a walk over the navmesh reaches one point from another within three times the straight line (a planned
        /// path, capped: run 20261108_140846's pack of five never came in from 139 m, a spawn with no way to the player suspected).
        /// A point off the navmesh at the far end is not held against the spot.</summary>
        private bool WalksTo(Vec2 from, Vec2 to)
        {
            Vec3 a = OnNavmesh(from), b = OnNavmesh(to);
            if (!a.IsValid) return false;
            if (!b.IsValid) return true;
            float metres;
            bool way;
            using (AStarCapPatch.Scope(16384))
            {
                var wa = new WorldPosition(Mission.Scene, a);
                var wb = new WorldPosition(Mission.Scene, b);
                way = Mission.Scene.GetPathDistanceBetweenPositions(ref wa, ref wb, 0.3f, out metres);
            }
            return way && metres > 0f && metres < 1e20f && metres < (to - from).Length * 3f + 30f;
        }

        // Why no pack came (tests and the log; no behaviour of the pack's): the 20 s checks and what stopped each, and the spawn
        // tries that failed and why. Run 20261113_015007 (cwe_naval_hyw): five minutes of wild night with the switch on, no pack,
        // and nothing in the log to say why.
        private int _packChecks, _packNotNight, _packNearPlace, _packGround, _packRollsLost, _packRollsWon, _packFailed;
        private int _packSpotsInView, _packSpotsOffMesh, _packQueueRefused;
        public string PackReport =>
            $"checks {_packChecks}: not night {_packNotNight}, near a fort or village {_packNearPlace}, ground {_packGround}, roll lost {_packRollsLost}, " +
            $"won {_packRollsWon} (no spot {_packFailed}); spot tries: in view {_packSpotsInView}, off the navmesh {_packSpotsOffMesh}, " +
            $"no walk to the player {PackSpotsUnreached}, refused by the cap {_packQueueRefused}; packs {Packs}; hour {Hour:F1}";

        private void TickWolves(Agent me)
        {
            bool pitched = Camp.PlayerCamp.Instance?.Pitched == true;
            if (pitched && !_campWas) _campAt = me.Position.AsVec2;
            _campWas = pitched;
            if (!BattleSettings.WildlifeWolves || _pack != null || _t < _packCooldownUntil || _t < _nextPackCheck) return;
            _nextPackCheck = _t + 20f;
            _packChecks++;
            Vec2 p = me.Position.AsVec2;
            // (R-125, wildlife_wolves_dusk: from 19 h where the trees close in; native's night otherwise)
            if (!Logic.WolfHours.MayRoll(Hour, BattleSettings.WildlifeWolvesDusk, ValleyWoods.Around(p)) || MobileParty.MainParty.CurrentSettlement != null || MobileParty.MainParty.IsCurrentlyAtSea) { _packNotNight++; return; }
            Reserves.Nearest(Reserves.Forts, p, out float dFort);
            Reserves.Nearest(Reserves.Villages, p, out float dVillage);
            if (dFort < 1500f || dVillage < 600f) { _packNearPlace++; return; }
            TerrainType t = TerrainAt(p);
            if (t == TerrainType.Desert || t == TerrainType.Dune || t == TerrainType.Water || t == TerrainType.Beach || t == TerrainType.Lake || t == TerrainType.River) { _packGround++; return; }
            double chance = 0.2 * (pitched ? 2 : 1) * (IsWinter ? 1.5 : 1);
            if (_rng.NextDouble() > chance) { _packRollsLost++; return; }
            _packRollsWon++;
            if (SpawnPack(me, Focus(me), false) == null)
            {
                _packFailed++;
                Log.Info("wildlife: a pack's roll came up and no spot would take it -- " + PackReport);
            }
        }

        /// <summary>A pack of wolves out of view 130-180 m from a point, coming for it.</summary>
        public Group SpawnPack(Agent me, Vec2 focus, bool test)
        {
            ItemObject item = AnimalAssets.ItemFor("wolf");
            if (item == null) return null;
            Species kind = Wildlife.Species.Of("wolf");
            int n = kind.MinGroup + _rng.Next(kind.MaxGroup - kind.MinGroup + 1) + (IsWinter ? 1 : 0);
            n = Math.Min(n, Math.Max(3, Cap - _of.Count - _toSpawn.Count));
            Vec2 back = -me.LookDirection.AsVec2;
            back = back.IsNonZero() ? back.Normalized() : new Vec2(0f, -1f);
            for (int tries = 0; tries < 12; tries++)
            {
                float a = (float)((_rng.NextDouble() - 0.5) * Math.PI * (tries < 6 ? 0.8 : 2.0));
                Vec2 dir = back.TransformToParentUnitF(new Vec2(MathF.Sin(a), MathF.Cos(a)));
                Vec2 spot = focus + dir * (PackSpawnMin + (float)_rng.NextDouble() * (PackSpawnMax - PackSpawnMin));
                if (!test && !Hidden(spot, me, kind)) { _packSpotsInView++; continue; }
                if (!OnNavmesh(spot).IsValid) { _packSpotsOffMesh++; continue; }
                if (BattleSettings.WildlifePackReach && !WalksTo(spot, focus)) { PackSpotsUnreached++; continue; }
                Group g = QueueGroup((test ? "test_pack_" : "pack_") + Packs, spot, "wolf", kind, item, n, null, false, me, _rng, true);
                if (g == null) { _packQueueRefused++; continue; }
                g.Focus = focus;
                g.State = State.Approach;
                _pack = g;
                Packs++;
                LastPack = $"a pack of {n} wolves{(AnimalAssets.IsStandIn("wolf") ? " (stand-ins)" : "")} at ({spot.x:F0},{spot.y:F0}), {(spot - focus).Length:F0} m from {(_campWas ? "the camp" : "the player")}";
                Log.Info("wildlife: " + LastPack);
                return g;
            }
            return null;
        }

        /// <summary>What the pack circles: the player's camp while they are by it, else the player.</summary>
        private Vec2 Focus(Agent me)
        {
            Vec2 p = me.Position.AsVec2;
            return _campWas && (p - _campAt).Length < 80f ? _campAt : p;
        }

        /// <summary>The fire that holds the pack off the focus, if any: its middle and how far it keeps them.</summary>
        private bool FireAt(Vec2 focus, Agent me, out Vec2 fire, out float keepOff)
        {
            fire = focus;
            keepOff = 0f;
            if (_campWas && (focus - _campAt).Length < CampFireRadius) { fire = _campAt; keepOff = CampKeepOff; }
            foreach (Vec2 f in _testFires)
            {
                if ((f - focus).Length < CampFireRadius && CampKeepOff > keepOff) { fire = f; keepOff = CampKeepOff; }
            }
            if (keepOff == 0f && Night.Torches.Instance?.PlayerLit == true && (me.Position.AsVec2 - focus).Length < 10f) { fire = me.Position.AsVec2; keepOff = TorchKeepOff; }
            return keepOff > 0f;
        }

        private void ThinkPack(Group g, Agent me, Vec2 c)
        {
            g.NextThink = _t + 0.4f;
            Vec2 focus = Focus(me);
            g.Focus = focus;
            bool fire = FireAt(focus, me, out Vec2 fireAt, out float keepOff);
            if (fire)
            {
                foreach (Agent a in g.Members) ClosestToFire = Math.Min(ClosestToFire, (a.Position.AsVec2 - fireAt).Length);
            }
            if (g.State != State.Retreat && !Logic.WolfHours.Stays(Hour, BattleSettings.WildlifeWolvesDusk) && !g.Cell.StartsWith("test")) { Retreat(g); LastPack = "dawn: the pack goes"; }
            float dFocus = (c - focus).Length;
            switch (g.State)
            {
                case State.Approach:
                    int near = 0, alive = 0;
                    foreach (Agent a in g.Members)
                    {
                        if (!a.IsActive()) continue;
                        alive++;
                        if ((a.Position.AsVec2 - focus).Length < Logic.PackRules.CloseIn) near++;
                        NoteStill(g, a, focus);
                    }
                    if (Logic.PackRules.Closed(dFocus, near, alive, BattleSettings.WildlifePacksCome))
                    {
                        g.State = State.Circle;
                        g.StateUntil = _t + (25f + 15f * (float)_rng.NextDouble()) * PackTimeScale;
                        g.Orbit = (c - focus).RotationInRadians;
                        break;
                    }
                    Vec2 to = c - focus;
                    to = to.LengthSquared > 1f ? to.Normalized() : new Vec2(1f, 0f);
                    Move(g, focus + to * 70f, 4.5f);
                    break;
                case State.Circle:
                    {
                        g.Orbit += 0.12f;
                        float ring = Math.Max(keepOff, 40f) + 8f + 6f * MathF.Sin(_t * 0.3f);
                        int i = 0;
                        foreach (Agent a in g.Members)
                        {
                            if (_attackers.ContainsKey(a)) continue;
                            float ang = g.Orbit + i++ * 0.45f;
                            Vec2 spot = (fire ? fireAt : focus) + new Vec2(-MathF.Sin(ang), MathF.Cos(ang)) * ring;
                            Script(a, spot, 3.5f);
                        }
                        if (_t < g.StateUntil) break;
                        int men = MenNear(focus, 40f);
                        if (fire || men >= 6 || Busy())   // (resting in a menu: they circle and lose heart)
                        {
                            g.Scares++;
                            if (g.Scares >= 2)
                            {
                                PacksHeldOff++;
                                LastPack = fire ? $"the fire keeps the wolves off: they go (closest {ClosestToFire:F0} m from it)" : $"{men} men about: the wolves go";
                                Log.Info("wildlife: " + LastPack);
                                Retreat(g);
                                break;
                            }
                            g.StateUntil = _t + (20f + 10f * (float)_rng.NextDouble()) * PackTimeScale;
                            break;
                        }
                        g.State = State.Attack;
                        g.StateUntil = _t + 25f * Math.Max(PackTimeScale, 0.6f);
                        PackAttacks++;
                        LastPack = "no fire: the wolves go in";
                        Log.Info("wildlife: " + LastPack);
                        foreach (Agent a in g.Members) _attackers[a] = new Attack { Target = me, G = g, Until = g.StateUntil, Damage = g.Kind.Bite, NextBite = _t + 0.8f + 0.4f * i++ };
                        break;
                    }
                case State.Attack:
                    if (fire || _t > g.StateUntil)
                    {
                        // A fire lit (or a torch raised) in the fight, or they had enough: back to the ring.
                        foreach (Agent a in g.Members) _attackers.Remove(a);
                        g.State = State.Circle;
                        g.StateUntil = _t + 15f * PackTimeScale;
                        if (fire) g.Scares++;
                    }
                    break;
                case State.Retreat:
                    {
                        Vec2 away = c - focus;
                        away = away.LengthSquared > 1f ? away.Normalized() : new Vec2(1f, 0f);
                        Move(g, c + away * 60f, g.Kind.Run, flight: true);
                        break;
                    }
            }
        }

        /// <summary>A wolf of a pack coming in: when it last moved a metre; at 10 s still (and still 90 m or more off) one log line.</summary>
        private void NoteStill(Group g, Agent a, Vec2 focus)
        {
            Vec2 at = a.Position.AsVec2;
            if (!_wolfStill.TryGetValue(a, out var s) || (at - s.At).LengthSquared > 1f) { _wolfStill[a] = (at, _t, s.Said); return; }
            if (s.Said || _t - s.Since < 10f || (at - focus).Length < 90f) return;
            _wolfStill[a] = (s.At, s.Since, true);
            WolvesStill++;
            float ground = Mission.Scene.GetTerrainHeight(at, true);
            Log.Info($"wildlife: a wolf of {g.Cell} has not moved for {_t - s.Since:F0} s at ({at.x:F1},{at.y:F1},{a.Position.z:F2}), {a.Position.z - ground:F2} m over the ground, " +
                     $"{(at - focus).Length:F0} m from the pack's focus; navmesh face {a.GetCurrentNavigationFaceId()}, speed {a.MovementVelocity.Length:F1} m/s, limit {a.GetMaximumSpeedLimit():F1}; " +
                     $"orders to a point off the navmesh so far {ScriptOffMesh} dropped, {ScriptMended} sent to a point nearer the beast");
        }

        private int MenNear(Vec2 at, float r)
        {
            int n = 0;
            Party.PartyPresence pp = Party.PartyPresence.Instance;
            if (pp == null) return 0;
            foreach (Agent a in pp.PlayerMen)
            {
                if ((a.Position.AsVec2 - at).Length < r) n++;
            }
            return n;
        }

        /// <summary>The pack runs off (and leaves the world once out of sight beyond the despawn range).</summary>
        private void Retreat(Group g)
        {
            if (g.State == State.Retreat) return;
            g.State = State.Retreat;
            foreach (Agent a in g.Members) _attackers.Remove(a);
            if (!BattleSettings.WildlifePacksCome || Logic.PackRules.Pauses(g.Cell)) _packCooldownUntil = _t + 600f;   // (a pack a test set does not pause the night's own: wildlife_packs_come)
            Log.Info($"wildlife: the pack runs ({g.Members.Count} left, {g.Deaths} dead, {g.Hits} hit)");
        }

        private void EndPack()
        {
            bool pauses = _pack == null || !BattleSettings.WildlifePacksCome || Logic.PackRules.Pauses(_pack.Cell);
            _pack = null;
            _wolfStill.Clear();
            if (pauses) _packCooldownUntil = Math.Max(_packCooldownUntil, _t + 300f);
        }

        /// <summary>Tests: a fire at a point (as a pitched camp's fires are).</summary>
        public void AddFireForTest(Vec2 at) => _testFires.Add(at);

        public void ClearFiresForTest()
        {
            _testFires.Clear();
            ClosestToFire = float.MaxValue;
        }
    }
}
