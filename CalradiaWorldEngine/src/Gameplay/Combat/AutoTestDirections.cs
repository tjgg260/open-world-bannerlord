using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using M = CalradiaWorldEngine.Gameplay.Combat.CombatMechanics;

namespace CalradiaWorldEngine.Gameplay.Combat
{
    /// <summary>
    /// "play:directions" (AutoTestPlay; needs combat_directions=1): 360-degree strikes.
    /// <list type="number">
    /// <item>the angle maths: the stick's angle, the declared native direction, the anchors and their weight, the block
    /// tolerance (mirrored into the defender's view; normal and hard);</item>
    /// <item>the player's declared direction follows his aim (Agent.GetAttackDirection) at any angle;</item>
    /// <item>a lab duel (sword men): the AI spreads its swings off native's four, declared as the direction native chose;
    /// with no anchor clips imported nothing is swapped (NoClip); native's blocks compared with the angle rule;</item>
    /// <item>native's overswing standing in for the 45 / 135 anchors: the engine runs a swing swapped mid-attack to
    /// contact (a hit or a block), and the log says which direction native used for it;</item>
    /// <item>a real fight with bandits: no errors.</item>
    /// </list>
    /// </summary>
    public sealed class AutoTestDirections
    {
        private readonly Mission _world;
        private readonly Action<bool, string> _check;
        private readonly Action<string> _record;
        private readonly Func<int, MobileParty> _bringBandits;
        private readonly Func<MobileParty, IEnumerable<float>> _fight;
        private readonly Action _goHome;
        private readonly List<Agent> _lab = new List<Agent>();

        public AutoTestDirections(Mission world, Action<bool, string> check, Action<string> record, Func<int, MobileParty> bringBandits,
                                  Func<MobileParty, IEnumerable<float>> fight, Action goHome)
        {
            _world = world;
            _check = check;
            _record = record;
            _bringBandits = bringBandits;
            _fight = fight;
            _goHome = goHome;
        }

        private Vec3 Ground(Vec2 xy, float z)
        {
            var wp = new WorldPosition(_world.Scene, new Vec3(xy.x, xy.y, z + 1f));
            return new Vec3(xy.x, xy.y, wp.GetGroundZ());
        }

        private Team NewTeam(BattleSideEnum side, uint color)
        {
            Team t = _world.Teams.Add(side, color, 0xFFFFFFFFu, null, false, false, false);
            foreach (Team o in _world.Teams.Where(o => o != t)) { o.SetIsEnemyOf(t, false); t.SetIsEnemyOf(o, false); }
            return t;
        }

        /// <summary>A soldier with a one-handed sword (the stand-in clips are the one-handed overswing).</summary>
        private static CharacterObject Swordsman()
        {
            bool HasSword(CharacterObject c)
            {
                Equipment e = c.FirstBattleEquipment;
                if (e == null) return false;
                for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++)
                {
                    ItemObject it = e[i].Item;
                    if (it?.PrimaryWeapon != null && it.PrimaryWeapon.WeaponClass == WeaponClass.OneHandedSword) return true;
                }
                return false;
            }
            return CharacterObject.All.FirstOrDefault(c => !c.IsHero && c.Tier >= 3 && c.IsInfantry && !c.IsMounted && HasSword(c))
                ?? Hero.MainHero.Culture.BasicTroop;
        }

        private Agent Spawn(CharacterObject c, Team team, Vec3 at, Vec2 dir)
        {
            var data = new AgentBuildData(c).Team(team).InitialPosition(in at).InitialDirection(in dir).NoHorses(true)
                .TroopOrigin(new SimpleAgentOrigin(c)).Controller(AgentControllerType.AI);
            Agent a = _world.SpawnAgent(data);
            if (a.HumanAIComponent == null) a.AddComponent(new HumanAIComponent(a));
            a.WieldInitialWeapons(Agent.WeaponWieldActionType.Instant);
            a.SetMortalityState(Agent.MortalityState.Immortal);
            _lab.Add(a);
            return a;
        }

        /// <summary>Tests: an AI man who only guards, in one direction.</summary>
        private sealed class HoldGuard : AgentComponent
        {
            private readonly Agent.MovementControlFlag _guard;

            public HoldGuard(Agent agent, Agent.MovementControlFlag guard) : base(agent) { _guard = guard; }

            public override void OnAIInputSet(ref Agent.EventControlFlag eventFlag, ref Agent.MovementControlFlag movementFlag, ref Vec2 inputVector)
            {
                movementFlag = (movementFlag & ~(Agent.MovementControlFlag.AttackMask | Agent.MovementControlFlag.DefendMask)) | _guard;
            }
        }

        private static Vec2 Dir(float deg) => new Vec2(MathF.Cos(deg / 57.29578f), MathF.Sin(deg / 57.29578f));

        public IEnumerable<float> Run()
        {
            _check(M.DirectionsOn, "360-degree strikes on (combat_directions)");
            M m = M.Instance;
            if (m == null) { _check(false, "the combat logic is in the world"); yield break; }

            // 1. The angle maths.
            var angles = new[] { 0f, 17f, 44f, 46f, 90f, 133f, 180f, 222f, 270f, 301f, 359f };
            float worst = angles.Max(d => M.Diff(M.AngleOf(Dir(d)), d));
            _check(worst < 0.01f, $"angles: the stick's angle is kept as it is, not snapped (worst error {worst:F3} deg over {angles.Length} angles)");
            var cardinals = new (float, Agent.UsageDirection)[] { (0, Agent.UsageDirection.AttackRight), (44, Agent.UsageDirection.AttackRight), (46, Agent.UsageDirection.AttackUp),
                (134, Agent.UsageDirection.AttackUp), (136, Agent.UsageDirection.AttackLeft), (225.5f, Agent.UsageDirection.AttackDown), (314, Agent.UsageDirection.AttackDown), (316, Agent.UsageDirection.AttackRight) };
            var bad = cardinals.Where(c => M.CardinalOf(c.Item1) != c.Item2).ToList();
            _check(bad.Count == 0, $"angles: each is declared to the engine as the nearest of native's four ({(bad.Count == 0 ? "all right" : string.Join(", ", bad.Select(c => $"{c.Item1} not {c.Item2}")))})");
            (float lo, float hi, float w) = M.Anchors(100f);
            (float lo2, float hi2, float w2) = M.Anchors(350f);
            _check(lo == 90f && hi == 135f && Math.Abs(w - 10f / 45f) < 0.001f && lo2 == 315f && hi2 == 0f && Math.Abs(w2 - 35f / 45f) < 0.001f,
                   $"anchors: 100 deg lies between the 90 and 135 clips (weight {w:F2} on 135); 350 between 315 and 0 (weight {w2:F2} on 0)");
            _check(M.VariantOf(50f) == 1 && M.VariantOf(100f) == 0 && M.VariantOf(170f) == 1 && M.VariantOf(200f) == 0 && M.VariantOf(330f) == 1 && M.VariantOf(10f) == 0,
                   "variants: each native direction's two 45-degree sectors are its usage and its variant");
            var s1 = M.SectorClip(10f);
            var s2 = M.SectorClip(80f);
            var s3 = M.SectorClip(200f);
            var s4 = M.SectorClip(350f);
            _check(s1.Anchor == 45 && s1.Half == 'a' && Math.Abs(s1.Partner - 35f / 45f) < 0.001f && s2.Anchor == 45 && s2.Half == 'b' && Math.Abs(s2.Partner - 35f / 45f) < 0.001f
                   && s3.Anchor == 225 && s3.Half == 'a' && s4.Anchor == 315 && s4.Half == 'b' && Math.Abs(s4.Partner - 35f / 45f) < 0.001f,
                   $"sector clips: 10 deg plays 45a blended {s1.Partner:F2} with 0; 80 plays 45b blended {s2.Partner:F2} with 90; 200 plays 225a; 350 plays 315b blended {s4.Partner:F2} with 0");
            _check(M.Blocks(180f, 0f, false) && M.Blocks(90f, 90f, true) && M.Blocks(270f, 270f, true),
                   "blocks: a cut from the attacker's left meets the defender's right guard; overhead / up, thrust / down (native's pairing)");
            _check(M.Blocks(135f, 90f, false) && M.Blocks(135f, 0f, false) && !M.Blocks(135f, 90f, true) && !M.Blocks(135f, 0f, true) && M.Blocks(135f, 45f, true),
                   "blocks: a 135 deg diagonal is stopped by either neighbouring guard on normal, only by a guard aimed within 30 deg on hard");
            _check(!M.Blocks(180f, 180f, false) && !M.Blocks(90f, 270f, false), "blocks: the wrong side or the wrong height does not block");

            _goHome();
            yield return 2f;
            Agent me = _world.MainAgent;

            // 2. The player's declared direction follows his aim.
            var seen = new List<string>();
            bool allRight = true;
            foreach (float a in new[] { 100f, 160f, 200f, 300f, 20f })
            {
                M.PlayerAngleOverride = a;
                yield return 0.15f;
                Agent.UsageDirection d = me.GetAttackDirection();
                seen.Add($"{a:F0}->{d}");
                if (d != M.CardinalOf(a) || Math.Abs(m.PlayerAngle - a) > 0.01f) allRight = false;
            }
            M.PlayerAngleOverride = -1f;
            _check(allRight, $"player: his aim is any angle and is declared as the nearest of native's four ({string.Join(", ", seen)})");

            // 3. A duel with the AI's swings spread off native's four; no anchor clips yet.
            Vec2 look = me.LookDirection.AsVec2.Normalized(), side = new Vec2(-look.y, look.x);
            CharacterObject sword = Swordsman();
            Team red = NewTeam(BattleSideEnum.Attacker, 0xFF902020u), blue = NewTeam(BattleSideEnum.Defender, 0xFF203090u);
            red.SetIsEnemyOf(blue, true);
            blue.SetIsEnemyOf(red, true);
            Agent x = Spawn(sword, red, Ground(me.Position.AsVec2 + look * 8f, me.Position.z), side);
            Agent y = Spawn(sword, blue, Ground(me.Position.AsVec2 + look * 8f + side * 2.5f, me.Position.z), -side);
            foreach (Agent a in new[] { x, y }) { a.SetWatchState(Agent.WatchState.Alarmed); a.SetAutomaticTargetSelection(true); }
            M.AISpreadOverride = 44f;
            int comps0 = m.DirectionComponents, spread0 = m.AISpread, off0 = m.OffCardinal, noclip0 = m.NoClip;
            for (int i = 0; i < 40 && (m.OffCardinal - off0 < 6 || m.NoClip == noclip0); i++) yield return 0.5f;
            _check(m.DirectionComponents > comps0 && m.OffCardinal - off0 > 0,
                   $"AI: the duellists ({sword.Name}) got the direction component ({m.DirectionComponents - comps0}) and swung off native's four ({m.OffCardinal - off0} of {m.AISpread - spread0}; by eighth of the circle {string.Join(" ", m.StrikeOctants)})");
            _check(m.NoClip > noclip0, $"AI: with no anchor clips imported nothing is swapped ({m.NoClip - noclip0} stages left to native's clip)");

            // 4. Native's overswing standing in for the 45 and 135 anchors: does the engine run a swing swapped mid-attack?
            foreach (int anchor in new[] { 45, 135, 225, 315 }) M.StandIns[anchor] = "act_{stage}_overswing_{cls}";
            int swaps0 = m.ClipSwaps, swapped0 = m.SwappedHits + m.SwappedBlocks;
            for (int i = 0; i < 80 && m.SwappedHits + m.SwappedBlocks == swapped0; i++) yield return 0.5f;
            M.StandIns.Clear();
            M.AISpreadOverride = -1f;
            _check(m.ClipSwaps > swaps0, $"stand-ins: swings near the 45 / 135 / 225 / 315 anchors were swapped to the stand-in clip ({m.ClipSwaps - swaps0} swaps)");
            _check(m.SwappedHits + m.SwappedBlocks > swapped0,
                   $"stand-ins: a swapped swing reached contact ({m.SwappedHits} hits, {m.SwappedBlocks} blocked) -- last: {m.LastSwappedBlow}");
            if (BattleSettings.CombatDirectionsNative)
            {
                _check(NativePatcher.StrikeVariantPatched, $"engine: P1, the strike variant bit, is in ({NativePatcher.StrikeVariantStatus})");
                _check(m.VariantFlagsSet > 0 && m.VariantFlagsSeen > 0,
                       $"engine: the AI's variant flag reaches the man's own movement flags (set {m.VariantFlagsSet}, seen on the agent {m.VariantFlagsSeen} frames) and his attacks still run ({m.StrikesDeclared} swings)");
            }
            if (BattleSettings.CombatDirectionsBlock)
            {
                // P2: one duellist holds his guard up; the other swings near 45 degrees, declared right or up. A block of
                // one declared right (native wants the left guard) by the up guard is the angle rule's, not native's.
                _check(NativePatcher.AngleBlockPatched, $"engine: P2, the angle block, is in ({NativePatcher.AngleBlockStatus})");
                foreach (Agent a in _lab) if (a.IsActive()) a.FadeOut(true, false);
                _lab.Clear();
                yield return 1f;
                Team red2 = NewTeam(BattleSideEnum.Attacker, 0xFF902020u), blue2 = NewTeam(BattleSideEnum.Defender, 0xFF203090u);
                red2.SetIsEnemyOf(blue2, true);
                blue2.SetIsEnemyOf(red2, true);
                Agent hitter = Spawn(sword, red2, Ground(me.Position.AsVec2 + look * 8f, me.Position.z), side);
                Agent guard = Spawn(sword, blue2, Ground(me.Position.AsVec2 + look * 8f + side * 1.6f, me.Position.z), -side);
                foreach (Agent a in new[] { hitter, guard }) { a.SetWatchState(Agent.WatchState.Alarmed); a.SetAutomaticTargetSelection(true); }
                guard.AddComponent(new HoldGuard(guard, Agent.MovementControlFlag.DefendUp));
                guard.SetHasOnAiInputSetCallback(true);
                M.AITowardGuardOverride = 44f;
                int adj0 = m.AdjacentBlocks, guards0 = m.GuardsWritten;
                for (int i = 0; i < 120 && m.AdjacentBlocks == adj0; i++) yield return 0.5f;
                M.AITowardGuardOverride = -1f;
                _check(m.AdjacentBlocks > adj0, $"engine: P2 lets a neighbouring guard stop a diagonal ({m.AdjacentBlocks - adj0} blocks by a guard native would not have matched; guards written {m.GuardsWritten - guards0})");
            }
            _record($"  blocks: native's result and the angle rule agree {m.RuleAgrees}, differ {m.RuleDisagrees} (they differ where the rule lets a neighbouring guard stop a diagonal: the engine hook's job)");
            foreach (Agent a in _lab) if (a.IsActive()) a.FadeOut(true, false);
            _lab.Clear();
            yield return 1f;

            // 5. A real fight.
            int f0 = m.Failures, decl0 = m.StrikesDeclared, offF = m.OffCardinal;
            MobileParty bandits = _bringBandits(25);
            if (bandits == null) { _check(false, "fight: bandits"); yield break; }
            foreach (float w3 in _fight(bandits)) yield return w3;
            _check(m.Failures == f0, $"fight: no errors in the combat logic ({m.Failures - f0})");
            _record($"  fight: swings declared {m.StrikesDeclared - decl0}, off native's four {m.OffCardinal - offF}, components {m.DirectionComponents}, swaps {m.ClipSwaps}, no clip {m.NoClip}");
        }
    }
}
