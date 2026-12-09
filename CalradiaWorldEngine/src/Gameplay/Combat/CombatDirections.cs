using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Combat
{
    /// <summary>
    /// COMBAT.md section 9, 360-degree strikes (switch combat_directions): a swing goes at any angle the right stick (or the
    /// mouse's recent movement) points, not native's four. Angles are degrees in the attacker's own view: 0 a cut from his
    /// right, 90 an overhead, 180 a cut from his left, 270 a thrust; between them, diagonals and rising cuts.
    /// <list type="bullet">
    /// <item>The engine only knows four directions (Agent.UsageDirection 0-3), so each swing is <b>declared</b> as the
    /// nearest of them (CardinalOf: what native's state machine runs) and <b>played</b> from anchor clips every 45
    /// degrees (act_{stage}_swing_{angle:000}_{class}); native's own clips are the anchors at 0 / 90 / 180 / 270.
    /// The hit sweep follows the clip's weapon (COMBAT.md 9.1), so an anchor clip is a new arc. In-between angles need
    /// the engine (9.5): a two-anchor blend, or a roll of the swing about the spine.</item>
    /// <item>Blocks are an angle tolerance between the swing and the guard (Blocks): the engine's own block test is
    /// positional and keyed on the four directions (0x5b7b60), so this is decided there by an engine hook (9.5); the
    /// managed rule here is what it will call.</item>
    /// <item>The player's declared direction: a postfix on Agent.GetAttackDirection. The AI: a component on native's AI
    /// input hook spreads its attacks around native's chosen direction, away from the target's guard.</item>
    /// </list>
    /// </summary>
    public sealed partial class CombatMechanics
    {
        public static bool DirectionsOn => BattleSettings.CombatDirections;

        /// <summary>Anchor spacing for the clips (degrees).</summary>
        public const float AnchorStep = 45f;

        public static float Wrap(float deg)
        {
            deg %= 360f;
            return deg < 0f ? deg + 360f : deg;
        }

        /// <summary>The smallest difference between two angles, 0..180.</summary>
        public static float Diff(float a, float b)
        {
            float d = Math.Abs(Wrap(a) - Wrap(b));
            return d > 180f ? 360f - d : d;
        }

        /// <summary>The angle an aim points (x right, y up), degrees; screen-right is a cut from the right (native's
        /// "mouse movement" control: the swing comes from the side you move to).</summary>
        public static float AngleOf(Vec2 aim) => Wrap(MathF.Atan2(aim.y, aim.x) * 57.29578f);

        /// <summary>What the engine is told: the nearest of native's four.</summary>
        public static Agent.UsageDirection CardinalOf(float angle)
        {
            int k = (int)Math.Floor(Wrap(angle + 45f) / 90f) % 4;   // 0 right, 1 up, 2 left, 3 thrust
            return k == 0 ? Agent.UsageDirection.AttackRight : k == 1 ? Agent.UsageDirection.AttackUp
                : k == 2 ? Agent.UsageDirection.AttackLeft : Agent.UsageDirection.AttackDown;
        }

        public static float AngleOfCardinal(Agent.UsageDirection d) =>
            d == Agent.UsageDirection.AttackRight ? 0f : d == Agent.UsageDirection.AttackUp ? 90f : d == Agent.UsageDirection.AttackLeft ? 180f : 270f;

        /// <summary>The two anchors either side of an angle and the weight of the upper one (0 = all the lower).</summary>
        public static (float Lo, float Hi, float W) Anchors(float angle, float step = AnchorStep)
        {
            float a = Wrap(angle);
            float lo = (float)Math.Floor(a / step) * step;
            return (Wrap(lo), Wrap(lo + step), (a - lo) / step);
        }

        /// <summary>The engine's variant flag (P1, COMBAT.md 9.5): movement flag bit 17, read as the usage lookup's
        /// second-record bit once the patch is in.</summary>
        public const uint VariantFlag = 0x20000u;

        /// <summary>Which of the two 45-degree sectors under a native direction an angle is in: each native direction
        /// covers two sectors (e.g. the overhead 45-90 and 90-135), the second one (1) is the usage variant.</summary>
        public static int VariantOf(float angle) => (int)(Wrap(angle) / 45f) % 8 % 2;

        /// <summary>A guard at guardAngle (the defender's view) stops a swing at swingAngle (the attacker's view) when
        /// they are within the tolerance once the swing is mirrored into the defender's view (a cut from the attacker's
        /// left comes at the defender's right: native's own pairing, attack-left / defend-right). Normal: 50 degrees, so
        /// native's four guards still cover every swing (the 45-degree gaps overlap); hard: 30, so a guard must be aimed.</summary>
        public static bool Blocks(float swingAngle, float guardAngle, bool hard)
        {
            float tolerance = hard ? 30f : 50f;
            return Diff(Wrap(180f - swingAngle), guardAngle) <= tolerance;
        }

        /// <summary>The guard angle in the defender's view for a native defend direction.</summary>
        public static float AngleOfGuard(Agent.UsageDirection d) =>
            d == Agent.UsageDirection.DefendRight ? 0f : d == Agent.UsageDirection.DefendUp ? 90f : d == Agent.UsageDirection.DefendLeft ? 180f : 270f;

        // ---------------------------------------------------------------- state

        public int VariantFlagsSet, VariantFlagsSeen;
        public int StrikesDeclared, OffCardinal, LowStrikes, ClipSwaps, NoClip, AISpread, DirectionComponents;
        /// <summary>SetActionChannel refusing our clip; the player's aim re-anchored into native's direction (native picks
        /// the player's direction in the engine, from the mouse or stick, before our angle is read); his aim too far from
        /// native's to use; swings on horseback.</summary>
        public int SwapRefused, PlayerReanchored, PlayerAimDisagreed, MountedSwings;
        /// <summary>Strikes by eighth of the circle (0 = around 0 degrees, 2 = around the overhead, ...).</summary>
        public readonly int[] StrikeOctants = new int[8];
        /// <summary>The player's current aim (degrees) and, while he attacks, the angle latched when it started.</summary>
        public float PlayerAngle { get; private set; } = 90f;
        public float PlayerSwing { get; private set; } = -1f;
        /// <summary>Tests: forces the player's aim (no stick in an unattended run).</summary>
        public static float PlayerAngleOverride = -1f;
        /// <summary>Tests: anchor angle -> a native action name pattern standing in for the missing clip ("{stage}":
        /// ready / release / blocked, "{cls}": 1h / 2h / staff), e.g. 135 -> "act_{stage}_overswing_{cls}".</summary>
        public static readonly Dictionary<int, string> StandIns = new Dictionary<int, string>();
        /// <summary>Tests: the AI's spread (degrees either side of native's direction; default by skill, 20-45).</summary>
        public static float AISpreadOverride = -1f;
        /// <summary>Tests: every AI side swing this far off native's direction, towards the target's guard (P2's check).</summary>
        public static float AITowardGuardOverride = -1f;

        private Vec2 _aim;
        private string _aimSource = "held";
        // combat_directions_debug: what happened to the player's swing, shown when it ends.
        private string _playerNote;
        private float _playerAimedFrom = -1f;
        private float _dirLogAt;
        private string _dirLogLast = "";
        private readonly HashSet<string> _noClipLogged = new HashSet<string>();
        private readonly Dictionary<Agent, float> _swings = new Dictionary<Agent, float>();
        private readonly Dictionary<Agent, int> _swapped = new Dictionary<Agent, int>();   // the action index we last put on channel 1
        private readonly Dictionary<Agent, float> _declaredAt = new Dictionary<Agent, float>();
        private readonly Dictionary<Agent, int> _ours = new Dictionary<Agent, int>();   // the clip we put on, when we did
        private readonly HashSet<Agent> _winding = new HashSet<Agent>();   // seen in his attack's stages
        private readonly Dictionary<string, ActionIndexCache> _actions = new Dictionary<string, ActionIndexCache>();
        private static bool _directionsPatched;
        private string _lastClipName = "";
        private (Agent Agent, float Angle) _reanchor;

        /// <summary>A man's swing angle now (degrees, his view), or -1 when he is not swinging one of ours.</summary>
        public float SwingOf(Agent a) => a != null && _swings.TryGetValue(a, out float s) ? s : -1f;

        private void DirectionsStart()
        {
            if (_directionsPatched || GameplayHost.Harmony == null) return;
            _directionsPatched = true;
            try
            {
                MethodInfo m = typeof(Agent).GetMethod(nameof(Agent.GetAttackDirection), BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null);
                GameplayHost.Harmony.Patch(m, postfix: new HarmonyMethod(typeof(CombatMechanics).GetMethod(nameof(AttackDirectionPostfix), BindingFlags.Static | BindingFlags.NonPublic)));
                Patched.Add("Agent.GetAttackDirection");
                MethodInfo f = typeof(Agent).GetMethod(nameof(Agent.AttackDirectionToMovementFlag), BindingFlags.Instance | BindingFlags.Public);
                GameplayHost.Harmony.Patch(f, postfix: new HarmonyMethod(typeof(CombatMechanics).GetMethod(nameof(AttackFlagPostfix), BindingFlags.Static | BindingFlags.NonPublic)));
                Patched.Add("Agent.AttackDirectionToMovementFlag");
            }
            catch (Exception e) { Log.Info($"combat: FAILED to patch Agent.GetAttackDirection: {e.Message}"); }
        }

        private static void AttackDirectionPostfix(Agent __instance, ref Agent.UsageDirection __result)
        {
            if (OnWorker(PxAttackDir)) return;   // (managed callers only: our main-thread code; never seen elsewhere)
            CombatMechanics m = Instance;
            if (!DirectionsOn || m == null || __instance != Agent.Main) return;
            try { __result = CardinalOf(m.PlayerSwing >= 0f ? m.PlayerSwing : m.PlayerAngle); }
            catch { }
        }

        private static void AttackFlagPostfix(Agent __instance, ref Agent.MovementControlFlag __result)
        {
            if (OnWorker(PxAttackFlag)) return;
            CombatMechanics m = Instance;
            if (!DirectionsOn || m == null || __instance != Agent.Main || !NativePatcher.StrikeVariantPatched) return;
            if (VariantOf(m.PlayerSwing >= 0f ? m.PlayerSwing : m.PlayerAngle) == 1) __result |= (Agent.MovementControlFlag)VariantFlag;
        }

        // ---------------------------------------------------------------- every frame

        /// <summary>Every frame: the player's aim and latch, and the clip swaps of everyone swinging one of ours.</summary>
        private void TickDirections(float dt)
        {
            Agent me = Agent.Main;
            if (me != null && me.IsActive())
            {
                float aimAngle = PlayerAngle;
                try
                {
                    Vec2 stick = Input.GetKeyState(InputKey.ControllerRStick);
                    if (stick.LengthSquared > 0.3f * 0.3f)
                    {
                        _aim = stick;   // the stick: its angle as it is, every frame
                        aimAngle = AngleOf(stick);
                        _aimSource = "stick";
                    }
                    else
                    {
                        float sens = Math.Max(0.1f, Input.MouseSensitivity);
                        _aim = _aim * (float)Math.Exp(-dt / 0.1f) + new Vec2(Input.MouseMoveX, -Input.MouseMoveY) * (0.01f / sens);
                        if (_aim.LengthSquared > 0.05f * 0.05f) { aimAngle = AngleOf(_aim); _aimSource = "mouse"; }
                        else _aimSource = "held";   // no recent movement: the last aim stands
                    }
                }
                catch { }
                PlayerAngle = PlayerAngleOverride >= 0f ? Wrap(PlayerAngleOverride) : aimAngle;
                Agent.ActionStage stage = me.GetCurrentActionStage(1);
                bool attacking = stage == Agent.ActionStage.AttackReady || stage == Agent.ActionStage.AttackQuickReady || stage == Agent.ActionStage.AttackRelease;
                if (attacking) { if (PlayerSwing < 0f) Declare(me, PlayerAngle, me.CrouchMode); }
                else if (me.GetCurrentActionType(1) != Agent.ActionCodeType.BlockedMelee) PlayerSwing = -1f;
            }
            if (_swings.Count == 0) return;
            List<Agent> done = null;
            foreach (KeyValuePair<Agent, float> kv in _swings)
            {
                Agent a = kv.Key;
                if (NativePatcher.StrikeVariantPatched && a.IsActive() && ((uint)a.MovementFlags & VariantFlag) != 0) VariantFlagsSeen++;
                if (!a.IsActive() || !Swap(a, kv.Value)) (done ?? (done = new List<Agent>())).Add(a);
            }
            if (_reanchor.Agent != null)
            {
                if (_swings.ContainsKey(_reanchor.Agent)) _swings[_reanchor.Agent] = _reanchor.Angle;
                _reanchor = default;
            }
            if (done != null) foreach (Agent a in done)
            {
                if (a == Agent.Main) ShowPlayerNote();
                _swings.Remove(a); _swapped.Remove(a); _declaredAt.Remove(a); _winding.Remove(a); _ours.Remove(a); NativePatcher.SetSwing(a.Index, float.NaN);
            }
            if (NativePatcher.AngleBlockPatched) TickGuards();
            LogDirections();
        }

        /// <summary>Every 30 s while anything changed: the swing counters (the log had none, so the user's "only 4
        /// directions" could not be placed).</summary>
        private void LogDirections()
        {
            if (_t < _dirLogAt) return;
            _dirLogAt = _t + 30f;
            string s = $"declared {StrikesDeclared}, off-cardinal {OffCardinal}, clip swaps {ClipSwaps}, no clip {NoClip}, refused {SwapRefused}, " +
                       $"player re-anchored {PlayerReanchored}, player aim disagreed {PlayerAimDisagreed}, mounted {MountedSwings}, " +
                       $"octants [{string.Join(" ", StrikeOctants)}], variant flags set {VariantFlagsSet} seen {VariantFlagsSeen}, " +
                       $"P1 {NativePatcher.StrikeVariantPatched}, P2 {NativePatcher.AngleBlockPatched}";
            if (s == _dirLogLast) return;
            _dirLogLast = s;
            Log.Info("combat: swings -- " + s);
        }

        /// <summary>combat_directions_debug: one stage's outcome of the player's swing, kept for the line shown at its end.</summary>
        private void NotePlayer(Agent a, string stage, string what)
        {
            if (a != Agent.Main || !BattleSettings.CombatDirectionsDebug) return;
            string part = $"{stage} {what}";
            if (_playerNote == null) _playerNote = part;
            else if (!_playerNote.Contains(part)) _playerNote += "; " + part;
        }

        private void ShowPlayerNote()
        {
            if (!BattleSettings.CombatDirectionsDebug) { _playerNote = null; return; }
            float angle = SwingOf(Agent.Main) >= 0f ? SwingOf(Agent.Main) : PlayerSwing;
            string from = _playerAimedFrom >= 0f ? $" (aimed {_playerAimedFrom:F0})" : "";
            string line = $"swing {angle:F0} deg{from}, {_aimSource}: {_playerNote ?? "native (no attack stage seen)"}";
            InformationManager.DisplayMessage(new InformationMessage(line, Color.FromUint(0xFF9FD0FFu)));
            Log.Info("combat: player " + line);
            _playerNote = null;
            _playerAimedFrom = -1f;
        }

        private void Declare(Agent a, float angle, bool low)
        {
            angle = Wrap(angle);
            if (a == Agent.Main)
            {
                if (_swings.ContainsKey(a)) ShowPlayerNote();   // a new swing before the last one closed
                PlayerSwing = angle;
                _playerNote = null;
                _playerAimedFrom = -1f;
            }
            StrikesDeclared++;
            if (a.HasMount) MountedSwings++;
            StrikeOctants[(int)(Wrap(angle + 22.5f) / 45f) % 8]++;
            if (low && CardinalOf(angle) != Agent.UsageDirection.AttackUp) LowStrikes++;
            if (Diff(angle, AngleOfCardinal(CardinalOf(angle))) > 10f) OffCardinal++;
            _swings[a] = angle;
            NativePatcher.SetSwing(a.Index, angle);
            _declaredAt[a] = _t;
            _winding.Remove(a);
            _swapped.Remove(a);
        }

        /// <summary>One man's swing: the anchor clip for the stage he is in, if we have one. False once the attack is over.</summary>
        private bool Swap(Agent a, float angle)
        {
            Agent.ActionCodeType type = a.GetCurrentActionType(1);
            Agent.ActionStage stage = a.GetCurrentActionStage(1);
            string key;
            if (type == Agent.ActionCodeType.BlockedMelee) key = "blocked";
            else if (stage == Agent.ActionStage.AttackReady || stage == Agent.ActionStage.AttackQuickReady) key = "ready";
            else if (stage == Agent.ActionStage.AttackRelease) key = "release";
            else
            {
                // Not (or no longer) in his attack: the AI declares on the frame its attack flags go up, before the engine
                // has started the windup (play:directions run 2 dropped every duel swing there), so wait for it a moment.
                if (!_winding.Contains(a)) return _declaredAt.TryGetValue(a, out float at) && _t - at < 0.6f;
                return type == Agent.ActionCodeType.ParriedMelee;   // over (parried: the parry clip plays out)
            }
            _winding.Add(a);
            ActionIndexCache cur = a.GetCurrentAction(1);
            if (_swapped.TryGetValue(a, out int idx) && idx == cur.Index) return true;   // ours is already on
            Agent.UsageDirection now = a.GetCurrentActionDirection(1);
            if (a == Agent.Main && key == "ready" && !_swapped.ContainsKey(a) && now != CardinalOf(angle) &&
                now >= Agent.UsageDirection.AttackUp && now <= Agent.UsageDirection.AttackRight)
            {
                // The player: native chose his direction in the engine (from the same mouse or stick) before we read our
                // angle, and the two can fall in different quarters (a diagonal flick). His swing stays in native's
                // quarter, on the side of it his aim was on, instead of dropping to native's clip.
                float off = Wrap(angle - AngleOfCardinal(now));
                if (off > 180f) off -= 360f;
                if (Math.Abs(off) > 90f)
                {
                    PlayerAimDisagreed++;
                    NotePlayer(a, key, $"native (aim {angle:F0} disagreed with native's {now})");
                    return false;
                }
                _playerAimedFrom = angle;
                angle = Wrap(AngleOfCardinal(now) + MathF.Clamp(off, -44f, 44f));
                PlayerReanchored++;
                _reanchor = (a, angle);   // into _swings after the tick's loop over it
                PlayerSwing = angle;
                NativePatcher.SetSwing(a.Index, angle);
            }
            if (now != CardinalOf(angle) && now != Agent.UsageDirection.None)
            {
                NotePlayer(a, key, $"native (a feint or a new attack: native's {now})");
                return false;   // a feint or a new attack: native's clip stands
            }
            // The sector's clip (9.4): the new anchor in it, in the copy that blends with the sector's native anchor, by the
            // native anchor's share of the angle. On a native direction itself, native's clip.
            if (Diff(angle, AngleOfCardinal(CardinalOf(angle))) < 3f) { _swapped[a] = cur.Index; NotePlayer(a, key, "native (within 3 deg)"); return true; }
            (int anchor, char half, float partner) = SectorClip(angle);
            ActionIndexCache act = ClipFor(a, anchor, half, key);
            if (act.Index < 0)
            {
                NoClip++;
                _swapped[a] = cur.Index;
                NotePlayer(a, key, $"native ({(a.HasMount ? "mounted, " : "")}no clip {_lastClipName})");
                return true;
            }
            if (act.Index == cur.Index) { _swapped[a] = cur.Index; return true; }
            float progress = a.GetCurrentActionProgress(1);
            if (a.SetActionChannel(1, in act, ignorePriority: true, (AnimFlags)0uL, partner, 1f, 0.05f, 0.4f, key == "release" ? 0f : progress))
            {
                ClipSwaps++;
                _swapped[a] = act.Index;
                _ours[a] = act.Index;
                NotePlayer(a, key, $"our clip {anchor:000}{half} (blend {partner:F2})");
            }
            else
            {
                SwapRefused++;
                _swapped[a] = cur.Index;
                NotePlayer(a, key, $"native (SetActionChannel refused {_lastClipName})");
            }
            return true;
        }

        /// <summary>A sector's clip (COMBAT.md 9.4): the new anchor in the 45-degree sector, its copy ('a' blends with the
        /// native anchor below it, 'b' with the one above) and the native anchor's share (the blend factor).</summary>
        public static (int Anchor, char Half, float Partner) SectorClip(float angle)
        {
            float a = Wrap(angle);
            int k = (int)(a / 45f) % 8;
            if (k % 2 == 0)
            {
                int anchor = (k + 1) * 45;   // [0,45]: 45a with 0; [90,135]: 135a with 90 ...
                return (anchor, 'a', MathF.Clamp((anchor - a) / 45f, 0f, 1f));
            }
            int up = k * 45;                 // [45,90]: 45b with 90; [135,180]: 135b with 180 ...
            return (up, 'b', MathF.Clamp((a - up) / 45f, 0f, 1f));
        }

        /// <summary>act_{stage}_swing_{anchor:000}{a|b}_{class}[_horseback] (COMBAT.md 9.4; tools/anim/make_swings.py), or a
        /// test's stand-in; act_none when the man's action set has no such clip.</summary>
        private ActionIndexCache ClipFor(Agent a, int anchor, char half, string stage)
        {
            WeaponComponentData w = a.WieldedWeapon.CurrentUsageItem;
            string cls = w == null ? "fist" : w.IsPolearm ? "staff" : w.IsTwoHanded ? "2h" : "1h";
            string name = StandIns.TryGetValue(anchor, out string pattern) ? pattern.Replace("{stage}", stage).Replace("{cls}", cls)
                : ClipNames.Swing(stage, anchor, half, cls, a.HasMount);   // (ModuleData/cwe_combat_clips.txt: the import's names)
            if (!_actions.TryGetValue(name, out ActionIndexCache act))
            {
                act = ActionIndexCache.Create(name);
                _actions[name] = act;
            }
            _lastClipName = name;
            bool exists = false;
            try { exists = act.Index >= 0 && MBActionSet.CheckActionAnimationClipExists(a.ActionSet, in act); }
            catch { }
            if (exists) return act;
            if (_noClipLogged.Add(name))
            {
                string set = "?";
                try { set = a.ActionSet.GetName(); } catch { }
                Log.Info($"combat: swings -- no clip {name} (action index {act.Index}) in {set} for {a.Name}, mounted {a.HasMount}");
            }
            return ActionIndexCache.act_none;
        }

        public int SwappedHits, SwappedBlocks, OffCardinalHits, OffCardinalBlocks, RuleAgrees, RuleDisagrees;
        /// <summary>The last swapped blow: native's collision direction, the action then, the declared direction.</summary>
        public string LastSwappedBlow = "";

        /// <summary>Every melee blow (OnScoreHit): counts ours, and compares native's block result with the angle rule
        /// (what the engine hook will decide) for the blow's swing and the defender's guard.</summary>
        private void DirectionsHit(Agent attacker, Agent victim, bool blocked, AttackCollisionData data)
        {
            if (!_swings.TryGetValue(attacker, out float angle)) return;
            bool off = Diff(angle, AngleOfCardinal(CardinalOf(angle))) > 10f;
            if (off) { if (blocked) OffCardinalBlocks++; else OffCardinalHits++; }
            if (victim != null && victim.IsActive() && (blocked || victim.GetCurrentActionStage(1) == Agent.ActionStage.Defend))
            {
                Agent.UsageDirection g = victim.GetCurrentActionDirection(1);
                if (blocked && g >= Agent.UsageDirection.DefendUp && g <= Agent.UsageDirection.DefendRight && g != MirrorGuard(CardinalOf(angle)))
                    AdjacentBlocks++;   // a guard native would not have matched: only P2 blocks this
                if (g >= Agent.UsageDirection.DefendUp && g <= Agent.UsageDirection.DefendRight)
                {
                    if (Blocks(angle, AngleOfGuard(g), BattleSettings.CombatDirectionsExact) == blocked) RuleAgrees++; else RuleDisagrees++;
                }
            }
            if (!_ours.TryGetValue(attacker, out int idx) || idx != attacker.GetCurrentAction(1).Index) return;   // a swing we swapped
            if (blocked) SwappedBlocks++; else SwappedHits++;
            LastSwappedBlow = $"{angle:F0} deg: {(blocked ? "blocked" : "hit")}, collision direction {data.AttackDirection}, action {attacker.GetCurrentAction(1).GetName()} ({attacker.GetCurrentActionDirection(1)}), declared {CardinalOf(angle)}";
        }

        // ---------------------------------------------------------------- P2's guard table

        private readonly MBList<Agent> _nearSwing = new MBList<Agent>();
        private readonly Dictionary<Agent, float> _guardSetAt = new Dictionary<Agent, float>();
        public int GuardsWritten, AdjacentBlocks;

        /// <summary>Every frame with P2 in: the guard angle of every man within reach of a swing of ours (the player's
        /// aim; an AI's native guard as its angle), NaN for one not guarding; entries not refreshed for 0.3 s cleared.</summary>
        private void TickGuards()
        {
            foreach (KeyValuePair<Agent, float> kv in _swings)
            {
                Agent attacker = kv.Key;
                if (!attacker.IsActive()) continue;
                _nearSwing.Clear();
                Mission.GetNearbyAgents(attacker.Position.AsVec2, 2.5f, _nearSwing);
                foreach (Agent d in _nearSwing)
                {
                    if (d == attacker || !d.IsHuman || !d.IsActive()) continue;
                    Agent.ActionStage stage = d.GetCurrentActionStage(1);
                    bool guarding = stage == Agent.ActionStage.Defend || stage == Agent.ActionStage.DefendParry;
                    float g = !guarding ? float.NaN : d == Agent.Main ? PlayerAngle : AngleOfGuard(d.GetCurrentActionDirection(1));
                    NativePatcher.SetGuard(d.Index, g);
                    _guardSetAt[d] = _t;
                    GuardsWritten++;
                }
            }
            if (_guardSetAt.Count == 0) return;
            List<Agent> stale = null;
            foreach (KeyValuePair<Agent, float> kv in _guardSetAt) if (_t - kv.Value > 0.3f) (stale ?? (stale = new List<Agent>())).Add(kv.Key);
            if (stale != null) foreach (Agent a in stale) { NativePatcher.SetGuard(a.Index, float.NaN); _guardSetAt.Remove(a); }
        }

        /// <summary>OnAgentRemoved: his entries go (native reuses agent indices).</summary>
        private void DirectionsRemoved(Agent a)
        {
            if (a == null) return;
            NativePatcher.SetSwing(a.Index, float.NaN);
            NativePatcher.SetGuard(a.Index, float.NaN);
            _swings.Remove(a);
            _guardSetAt.Remove(a);
            // (The tick cleans these only for men still in _swings: one removed mid-swing stayed in them for good.)
            if (BattleSettings.LeakSweepAgents) { _swapped.Remove(a); _declaredAt.Remove(a); _winding.Remove(a); _ours.Remove(a); }
        }

        /// <summary>The native guard that meets an attack's declared direction (attack-left / defend-right).</summary>
        public static Agent.UsageDirection MirrorGuard(Agent.UsageDirection attack) =>
            attack == Agent.UsageDirection.AttackUp ? Agent.UsageDirection.DefendUp : attack == Agent.UsageDirection.AttackDown ? Agent.UsageDirection.DefendDown
            : attack == Agent.UsageDirection.AttackLeft ? Agent.UsageDirection.DefendRight : Agent.UsageDirection.DefendLeft;

        // ---------------------------------------------------------------- the AI

        /// <summary>Every step: the direction component on an AI fighter in a fight.</summary>
        private void StepDirections(Agent a, State s)
        {
            if (!a.IsAIControlled || s.DirectionAttached || _t > s.InCombatUntil) return;
            s.DirectionAttached = true;
            try
            {
                a.AddComponent(new DirectionComponent(a, this));
                a.SetHasOnAiInputSetCallback(true);
                DirectionComponents++;
            }
            catch (Exception e)
            {
                if (_failures++ < 5) Log.Info($"combat: a direction component failed: {e.Message}");
            }
        }

        /// <summary>One AI fighter's swing angle: when an attack starts, native's direction spread by up to the man's
        /// spread (20 degrees untrained, 45 for a master), pushed away from where the target guards; a thrust stays one.</summary>
        private sealed class DirectionComponent : AgentComponent
        {
            private readonly CombatMechanics _m;
            private readonly float _spread;
            private bool _attacking;

            public DirectionComponent(Agent agent, CombatMechanics m) : base(agent)
            {
                _m = m;
                int skill = (agent.Character as BasicCharacterObject)?.GetSkillValue(DefaultSkills.OneHanded) ?? 0;
                _spread = 20f + MathF.Clamp(skill / 300f, 0f, 1f) * 25f;
            }

            public override void OnAIInputSet(ref Agent.EventControlFlag eventFlag, ref Agent.MovementControlFlag movementFlag, ref Vec2 inputVector)
            {
                if (!DirectionsOn) return;
                Agent.MovementControlFlag attack = movementFlag & Agent.MovementControlFlag.AttackMask;
                if (attack == 0) { _attacking = false; return; }
                if (_attacking) return;
                _attacking = true;
                Agent.UsageDirection native = attack == Agent.MovementControlFlag.AttackLeft ? Agent.UsageDirection.AttackLeft
                    : attack == Agent.MovementControlFlag.AttackRight ? Agent.UsageDirection.AttackRight
                    : attack == Agent.MovementControlFlag.AttackUp ? Agent.UsageDirection.AttackUp : Agent.UsageDirection.AttackDown;
                float angle = AngleOfCardinal(native);
                if (native != Agent.UsageDirection.AttackDown)
                {
                    float spread = AISpreadOverride >= 0f ? AISpreadOverride : _spread;
                    float off = (MBRandom.RandomFloat * 2f - 1f) * spread;
                    Agent target = Agent.GetTargetAgent();
                    if (target != null && target.GetCurrentActionStage(1) == Agent.ActionStage.Defend)
                    {
                        // Away from his guard: the guard's angle in our view is the mirror of his.
                        float guard = Wrap(180f - AngleOfGuard(target.GetCurrentActionDirection(1)));
                        float toward = Wrap(guard - angle);
                        if (toward > 180f) toward -= 360f;
                        if (AITowardGuardOverride >= 0f) off = AITowardGuardOverride * Math.Sign(toward);
                        else if (Math.Sign(off) == Math.Sign(toward)) off = -off;
                    }
                    angle = Wrap(angle + off);
                    // Keep native's own direction: the declared one must be the one native chose.
                    if (CardinalOf(angle) != native) angle = Wrap(AngleOfCardinal(native) + Math.Sign(off) * 44f);
                    _m.AISpread++;
                }
                if (NativePatcher.StrikeVariantPatched && VariantOf(angle) == 1)
                {
                    movementFlag |= (Agent.MovementControlFlag)VariantFlag;
                    _m.VariantFlagsSet++;
                }
                _m.Declare(Agent, angle, false);
            }
        }
    }
}
