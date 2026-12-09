using System;
using System.Threading;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Party
{
    /// <summary>
    /// The main party counts as moving while the player's agent does (switch main_party_moving). The campaign reads
    /// <c>MobileParty.IsMoving</c> of the main party as <c>!Campaign.IsMainPartyWaiting</c>, and a party that was given no
    /// move order is waiting (<c>ComputeIsWaiting</c>: default behaviour Hold). The world moves the party by writing its
    /// position from the agent every frame and never gives it a move order, so it was "waiting" all the time, and everything
    /// that asks whether it travels got the wrong answer: the hourly travel XP (Riding, Athletics, Scouting, terrain:
    /// MobilePartyTrainingBehavior.WorkSkills), the movement perks (Forced March, Walk It Off, Unburdened...), healing and
    /// troop training (the rest rates always applied), the stealth bonus of a party that stands (Vantage Point, always on),
    /// and how other parties weigh a threat (MobilePartyAi, DefaultMobilePartyAIModel).
    /// <list type="bullet">
    /// <item>A getter postfix answers true for the main party while <see cref="Moving"/>: the agent runs above standing
    /// pace and the party is free to follow it (not in a settlement, an army, a battle, captivity or a ferry).</item>
    /// <item><b>It must not start vanilla map movement.</b> The party tick builds its cache of who moves from the same getter
    /// (<c>InitializeCachedPartyVariables</c>, in Campaign.RealTick's parallel loops), and a moving party is walked to its
    /// <c>NextTargetPosition</c> by <c>TryToMoveThePartyWithCurrentTickMoveData</c> -- against the position the agent writes,
    /// with a path query every frame. So inside RealTick (prefix and finalizer on <c>Campaign.RealTick</c>) the getter answers
    /// as native does; the hourly events, which run in Campaign.Tick, and the AI's decisions see the truth.</item>
    /// <item>One log line each when the party first moves and first stops, with the native answer beside it
    /// (<c>IsMainPartyWaiting</c>, the behaviour): it settles whether the audit's premise holds in play.</item>
    /// </list>
    /// </summary>
    public class MainPartyMoving : MissionLogic
    {
        /// <summary>Metres a second above which the agent moves (standing and turning on the spot stay below).</summary>
        private const float StandingSpeed = 0.5f;

        /// <summary>The party is moving now (the main thread writes it; the getter's callers, workers too, read it).</summary>
        private static volatile bool _moving;
        /// <summary>Campaign.RealTick is running: its parallel party tick must see native's answer.</summary>
        private static volatile bool _inRealTick;
        private static int _reads;

        public static bool Moving => _moving;

        /// <summary>Tests only: the main party counts as moving while a test asks native's decision about a moving player
        /// (pursuit's walking/galloping question: standing, native skips its speed comparison -- run 20261106_164327).</summary>
        internal static volatile bool TestMoving;

        public static void Apply(Harmony h)
        {
            Patch(h, "MobileParty.IsMoving (getter)", AccessTools.PropertyGetter(typeof(MobileParty), nameof(MobileParty.IsMoving)), postfix: nameof(IsMovingPostfix));
            Patch(h, "Campaign.RealTick", AccessTools.Method(typeof(Campaign), "RealTick"), prefix: nameof(RealTickEnter), finalizer: nameof(RealTickLeave));
        }

        private static void Patch(Harmony h, string name, System.Reflection.MethodBase target, string prefix = null, string postfix = null, string finalizer = null)
        {
            try
            {
                if (target == null) throw new MissingMethodException(name);
                h.Patch(target, prefix: prefix == null ? null : new HarmonyMethod(typeof(MainPartyMoving), prefix),
                                postfix: postfix == null ? null : new HarmonyMethod(typeof(MainPartyMoving), postfix),
                                finalizer: finalizer == null ? null : new HarmonyMethod(typeof(MainPartyMoving), finalizer));
                GameplayHost.Patched.Add($"{name} (main party moving)");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add($"{name}: {e.Message}");
                Log.Info($"main party moving: patch of {name} failed: {e.Message}");
            }
        }

        // The getter is called for every party, from the parallel tick's workers as well: a flag test and a compare, nothing else.
        private static void IsMovingPostfix(MobileParty __instance, ref bool __result)
        {
            if (__result || !(_moving || TestMoving) || _inRealTick || __instance != MobileParty.MainParty) return;
            __result = true;
            Interlocked.Increment(ref _reads);
        }

        private static void RealTickEnter() => _inRealTick = true;

        private static void RealTickLeave() => _inRealTick = false;

        // ---- the world half: is the agent moving

        /// <summary>MobileParty.UpdateStationaryTimer: with the party moving, it clears StationaryStartTime (the next stationary tick sets it to now).</summary>
        private Action<MobileParty> _restartStationary = Resolve();

        private static Action<MobileParty> Resolve()
        {
            try { return AccessTools.MethodDelegate<Action<MobileParty>>(AccessTools.Method(typeof(MobileParty), "UpdateStationaryTimer")); }
            catch (Exception) { return null; }
        }

        private static readonly System.Reflection.PropertyInfo IsMovingProperty = typeof(MobileParty).GetProperty(nameof(MobileParty.IsMoving));

        /// <summary>IsMoving as the patched method answers (a call through reflection cannot be inlined past the patch).</summary>
        private static object AsPatched(MobileParty party)
        {
            object v = party == null ? "?" : IsMovingProperty?.GetValue(party) ?? "?";
            if (v is bool b && b) Interlocked.Decrement(ref _reads);   // (this log's own read is not a reader's)
            return v;
        }

        private Vec2 _prev = Vec2.Invalid;
        private float _speed, _movingUntil;
        private bool _loggedMoving, _loggedStill, _on;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void AfterStart()
        {
            base.AfterStart();
            _on = BattleSettings.MainPartyMoving;
            _moving = false;
            _inRealTick = false;
        }

        protected override void OnEndMission() => Close();

        public override void OnRemoveBehavior()
        {
            Close();
            base.OnRemoveBehavior();
        }

        private bool _closed;

        /// <summary>World close: how often the callers of the patched getter were told the party moves (0 after a long ride would mean
        /// they have the getter inlined and the patch never reaches them).</summary>
        private void Close()
        {
            _moving = false;
            if (_closed || !_on) return;
            _closed = true;
            Log.Info($"main party moving: world close -- the patched getter answered true {_reads} times to its callers");
        }

        public override void OnMissionTick(float dt)
        {
            if (!_on || dt <= 0f) return;
            MobileParty main = MobileParty.MainParty;
            Agent me = Mission.MainAgent;
            bool free = me != null && me.IsActive() && main != null && main.CurrentSettlement == null && main.AttachedTo == null && main.MapEvent == null &&
                        !PlayerCaptivity.IsCaptive && !main.IsInFerryState && !Naval.NavalFlags.Crossing;
            if (me == null || !me.IsActive())
            {
                _prev = Vec2.Invalid;
            }
            else
            {
                Vec2 at = me.Position.AsVec2;
                float step = _prev.IsValid ? (at - _prev).Length : 0f;
                _prev = at;
                // (A teleport -- a door, a respawn, a load -- is not a run: no step of a frame is more than a few metres.)
                float v = step > 30f ? 0f : step / dt;
                _speed += (v - _speed) * Math.Min(1f, dt * 6f);
            }
            bool run = free && _speed > StandingSpeed;
            if (run) _movingUntil = Mission.CurrentTime + 0.75f;   // (a pause of a moment is still the march: the hourly ticks sample it)
            bool now = free && Mission.CurrentTime < _movingUntil;
            // The stationary timer (the stealth of a party that has stood an hour) as the moving tick would keep it: restarted
            // while the party moves, so it counts from the stop -- not from the first tick of the game.
            if (now) { try { _restartStationary?.Invoke(main); } catch (Exception) { _restartStationary = null; } }
            if (now == _moving) return;
            _moving = now;
            if (now && !_loggedMoving)
            {
                _loggedMoving = true;
                Log.Info($"main party moving: the agent moves at {_speed:F1} m/s -> MainParty.IsMoving {AsPatched(main)} (native answer: IsMainPartyWaiting {Campaign.Current.IsMainPartyWaiting}, " +
                         $"behaviour {main.DefaultBehavior}); the hourly travel XP and the movement perks read it");
            }
            else if (!now && _loggedMoving && !_loggedStill)
            {
                _loggedStill = true;
                Log.Info($"main party moving: the agent stopped -> MainParty.IsMoving {AsPatched(main)}");
            }
        }
    }
}
