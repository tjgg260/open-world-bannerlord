using System;
using CalradiaWorldEngine.Gameplay.Festivals;
using CalradiaWorldEngine.Gameplay.People;
using CalradiaWorldEngine.Gameplay.Settlements;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Routines
{
    /// <summary>
    /// Daily routines, part 1 (tools/design/WISHLIST_WORLD.md 1; part 2 -- walking, working, patrols -- needs the world
    /// rebuild's usable points, F3). Ticks <see cref="RoutineClock"/> once a second and drives:
    /// - the crowd: townsfolk in every live settlement follow the hour and the day (Festivals.CrowdScale: busy
    ///   mornings, a few out at night, market and feast days, tournaments), arriving from and leaving through doors;
    /// - the visited settlement's native cast at dawn and dusk (SettlementPeople.Refresh: merchants and shop workers by
    ///   day, the night's few after dark -- the native spawners' own day rules);
    /// - guard shifts at 06, 14 and 22 (half the guards walk off, fresh men take their posts);
    /// - what is on in a town as the player arrives, and holy-day bells at dawn and noon.
    /// Gates are <see cref="CurfewGates"/>, torches <see cref="Torches"/>. Switch: routines=0.
    /// </summary>
    public class RoutineDirector : MissionLogic
    {
        private float _timer;
        private bool _hooked;
        private string _announced;
        private int _bellHour = -1;

        public static RoutineDirector Instance => Mission.Current?.GetMissionBehavior<RoutineDirector>();
        public int CastRefreshes { get; private set; }
        public int GuardShifts { get; private set; }
        public string LastOccasion { get; private set; }
        public int BellAttempts { get; private set; }

        public override void AfterStart()
        {
            RoutineClock.Reset();
            Hook();
        }

        private void Hook()
        {
            if (_hooked) return;
            _hooked = true;
            RoutineClock.PhaseChanged += OnPhase;
            RoutineClock.ShiftChange += OnShift;
            SettlementPresence.EnteredSettlement += OnEntered;
            Townsfolk.CrowdScale = (id, kind) => Festivals.Festivals.CrowdScale(id, kind, RoutineClock.Phase);
            Townsfolk.OccasionScale = id => Festivals.Festivals.OccasionScale(id, RoutineClock.Phase);
        }

        protected override void OnEndMission()
        {
            if (!_hooked) return;
            _hooked = false;
            RoutineClock.PhaseChanged -= OnPhase;
            RoutineClock.ShiftChange -= OnShift;
            SettlementPresence.EnteredSettlement -= OnEntered;
            Townsfolk.CrowdScale = null;
            RoutineClock.Reset();
        }

        public override void OnMissionTick(float dt)
        {
            if (!BattleSettings.Routines) return;
            if ((_timer -= dt) > 0f) return;
            _timer = 1f;
            RoutineClock.Update();
            Bells();
        }

        private void OnPhase(DayPhase from, DayPhase to)
        {
            Log.Info($"routines: {from} -> {to} at {RoutineClock.Hour:F2}");
            // Dusk and dawn: dark began or ended (dawn may already be morning on a winter day).
            if (to == DayPhase.Night || from == DayPhase.Night)
            {
                if (SettlementPeople.Instance?.Refresh(to == DayPhase.Night ? "dusk" : "dawn") == true) CastRefreshes++;
            }
            if (from == DayPhase.Night) _announced = null;   // a new day: what is on is said again
        }

        private void OnShift(int hour)
        {
            int n = SettlementPeople.Instance?.ChangeGuards(0.5f) ?? 0;
            if (n > 0)
            {
                GuardShifts++;
                Log.Info($"routines: the {hour:00}:00 guard shift -- {n} guards relieved");
            }
        }

        private void OnEntered(Settlement s)
        {
            if (s == null || s.StringId == _announced) return;
            string what = Festivals.Festivals.Occasion(s);
            if (what == null) return;
            _announced = s.StringId;
            LastOccasion = what;
            InformationManager.DisplayMessage(new InformationMessage(what, new Color(0.9f, 0.85f, 0.6f)));
        }

        /// <summary>On a holy day the visited settlement's bells ring at dawn and at noon.</summary>
        private void Bells()
        {
            int hour = (int)RoutineClock.Hour;
            // (Out of a bell hour the next one may ring again: noon twice with no dawn between -- the clock turned back,
            // or a test forcing it -- rang only the first time.)
            if (hour != 7 && hour != 12) { _bellHour = -1; return; }
            if (hour == _bellHour) return;
            _bellHour = hour;
            Settlement s = SettlementPresence.Instance?.Inside;
            if (s == null || Festivals.Festivals.HolyDay(s) == null) return;
            BellAttempts++;
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            Vec2 c = loader?.Centre(s.StringId) ?? Vec2.Invalid;
            if (!c.IsValid) return;
            Festivals.Festivals.RingBells(new Vec3(c.x, c.y, Mission.Scene.GetTerrainHeight(c, true) + 20f));
        }
    }
}
