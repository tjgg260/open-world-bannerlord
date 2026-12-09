using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.People;
using CalradiaWorldEngine.Gameplay.Settlements;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// The crowd of a city's new districts (battle_settings district_crowd; CITIES_1200.md 3.2 and 4.6). The native cast fills the old core by
    /// native's own count; a city with districts (native_districts_&lt;world&gt;.tsv) is meant to show 150-250 people near the player at a busy
    /// hour (<see cref="Districts.Budget"/>), so the rest are these: strollers who step out of homes the player cannot see, inside a bubble of
    /// <see cref="BubbleMetres"/> round the player, and walk between the district spots (the spots of native_spots_&lt;world&gt;.tsv whose district
    /// is set, else any spot on the district's ground), lingering at each. Districts are livelier in their hours (a forum in the morning, a
    /// harbour all day: <see cref="District.LivelyAt"/>) and by their density. Beyond <see cref="DropMetres"/> they go home and fade out of
    /// sight; the budget less the native cast's people in the bubble is what is wanted. Without districts for the visited town, nothing here runs.
    /// </summary>
    public class DistrictCrowd : MissionLogic
    {
        public static DistrictCrowd Instance => Mission.Current?.GetMissionBehavior<DistrictCrowd>();
        public static bool Enabled => BattleSettings.DistrictCrowd;
        public const float BubbleMetres = 150f, DropMetres = 200f;
        /// <summary>Tests: the budget as if it were a busy hour.</summary>
        public static bool TestBusy;

        private sealed class Walker
        {
            public Agent Agent;
            public Vec3 To = Vec3.Invalid;
            public float Since, Linger;
            public bool Leaving, Child;
        }

        private readonly List<Walker> _walkers = new List<Walker>();
        private List<Spot> _spots;
        private Settlement _town;
        private float _timer, _t;

        public int Extras => _walkers.Count(w => w.Agent != null && w.Agent.IsActive());
        public int Wanted { get; private set; }
        public int NativeInBubble { get; private set; }
        public int Spawned { get; private set; }

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if ((_timer -= dt) > 0f) return;
            _timer = 1.2f;
            try { Update(); }
            catch (Exception e) { Log.Info($"alive: district crowd {e.GetType().Name}: {e.Message}"); _timer = 10f; }
        }

        protected override void OnEndMission()
        {
            foreach (Walker w in _walkers) { try { if (w.Agent.IsActive()) w.Agent.FadeOut(true, true); } catch (Exception) { } }
            _walkers.Clear();
            base.OnEndMission();
        }

        private void Update()
        {
            Agent me = Mission.MainAgent;
            Settlement s = TownLife.Inside;
            bool on = Enabled && me != null && s != null && s.IsTown && Districts.Has(s.StringId) && !Context.OpenWorldCampaignContext.InPlayerFight && !s.IsUnderSiege;
            if (!on || s != _town) { Clear(); _town = on ? s : null; _spots = null; }
            if (!on) return;
            if (_spots == null)
            {
                List<Spot> all = TownLife.SpotsOf(Mission, s);
                if (all == null) return;
                // The district's own spots: the ones tagged with a district, else those on a district's ground.
                _spots = all.Where(x => x.District.Length > 0 || Districts.At(s.StringId, x.At.AsVec2) != null).ToList();
                Log.Info($"alive: {s.Name}: {_spots.Count} district spots of {all.Count}, budget {Districts.Budget(s)}");
            }
            if (_spots.Count == 0) return;
            Vec2 here = me.Position.AsVec2;
            float hour = WorkCalendar.Hour;
            // The hour's share of the busy-hour budget (routines and festivals: Townsfolk.CrowdScale), the districts' own hours.
            float scale = TestBusy ? 1f : Math.Min(1.1f, Math.Max(0f, CrowdScaleOf(s)));
            var near = Districts.Of(s.StringId).Where(d => (d.Centre - here).Length < d.Radius + BubbleMetres).ToList();
            float open = near.Count == 0 ? 0f : near.Sum(d => d.LivelyAt(hour) ? d.Density : d.Density * 0.15f) / Math.Max(1f, near.Sum(d => d.Density));
            NativeInBubble = People.SettlementPeople.Instance?.People.Count(p => p.Agent != null && p.Agent.IsActive() && (p.Agent.Position.AsVec2 - here).Length < BubbleMetres &&
                                                                              !Interiors.Interiors.IsInside) ?? 0;
            Wanted = Math.Max(0, (int)Math.Round(Districts.Budget(s) * scale * (0.25f + 0.75f * open)) - NativeInBubble);
            // The triumph's spectators fill the avenue by themselves.
            if (Triumph.Instance?.Active == true) Wanted = Math.Min(Wanted, 40);

            _walkers.RemoveAll(w => w.Agent == null || !w.Agent.IsActive());
            var inBubble = _walkers.Where(w => !w.Leaving).ToList();
            foreach (Walker w in _walkers.ToList())
            {
                float d = (w.Agent.Position.AsVec2 - here).Length;
                if (w.Leaving || d > DropMetres) { if (!w.Leaving) { w.Leaving = true; Home(w); } if (AlivePeople.Hidden(w.Agent.Position)) { w.Agent.FadeOut(false, true); _walkers.Remove(w); } continue; }
                Move(w);
            }
            if (inBubble.Count < Wanted)
            {
                Spawn(s, here);
            }
            else if (inBubble.Count > Wanted + 4)
            {
                Walker go = inBubble.OrderByDescending(w => (w.Agent.Position.AsVec2 - here).LengthSquared).First();
                go.Leaving = true;
                Home(go);
            }
        }

        private static float CrowdScaleOf(Settlement s)
        {
            try { return Townsfolk.CrowdScale?.Invoke(s.StringId, "town") ?? 1f; }
            catch (Exception) { return 1f; }
        }

        private void Clear()
        {
            foreach (Walker w in _walkers) { try { if (w.Agent.IsActive()) w.Agent.FadeOut(true, true); } catch (Exception) { } }
            _walkers.Clear();
        }

        /// <summary>A new stroller out of a home nobody sees, 40-150 m from the player, in a district lively at the hour (by its weight).</summary>
        private void Spawn(Settlement s, Vec2 here)
        {
            if (_walkers.Count >= 260) return;
            float hour = WorkCalendar.Hour;
            var candidates = _spots.Where(x => { float d = (x.At.AsVec2 - here).Length; return d > 40f && d < BubbleMetres && AlivePeople.Hidden(x.At); }).ToList();
            if (candidates.Count == 0) return;
            // Weighted by the district's density, and by its hours.
            Spot from = null;
            float total = 0f;
            foreach (Spot c in candidates)
            {
                District d = Districts.At(s.StringId, c.At.AsVec2);
                float w = d == null ? 0.5f : d.Density * (d.LivelyAt(hour) ? 1f : 0.15f);
                total += w;
                if (TownLife.Rng.NextDouble() * total < w) from = c;
            }
            if (from == null) return;
            AlivePeople.Kind kind = TownLife.Rng.Next(10) == 0 && hour >= 8f && hour < 18f ? AlivePeople.Kind.Child : TownLife.Rng.Next(12) == 0 ? AlivePeople.Kind.Carrier : AlivePeople.Kind.Adult;
            Agent a = AlivePeople.Spawn(Mission, s, kind, AlivePeople.Ground(Mission, from.At), from.Facing);
            if (a == null) return;
            Spawned++;
            var w2 = new Walker { Agent = a, Since = _t, Child = kind == AlivePeople.Kind.Child };
            _walkers.Add(w2);
            Pick(w2, from.At);
        }

        private void Pick(Walker w, Vec3 from)
        {
            Spot next = _spots.Where(x => { float d = (x.At - from).Length; return d > 8f && d < 70f; }).OrderBy(_ => TownLife.Rng.Next()).FirstOrDefault();
            if (next == null) next = _spots[TownLife.Rng.Next(_spots.Count)];
            w.To = next.At;
            w.Since = _t;
            w.Linger = 0f;
            TownLife.GoTo(Mission, w.Agent, next.At, w.Child ? -1f : 1.2f + (float)TownLife.Rng.NextDouble() * 0.3f);
        }

        private void Move(Walker w)
        {
            if (!w.To.IsValid) { Pick(w, w.Agent.Position); return; }
            bool there = (w.Agent.Position.AsVec2 - w.To.AsVec2).Length < 2.2f;
            if (there && w.Linger <= 0f) { w.Linger = _t + 6f + (float)TownLife.Rng.NextDouble() * 16f; w.Agent.DisableScriptedMovement(); return; }
            if (w.Linger > 0f && _t >= w.Linger) { Pick(w, w.Agent.Position); return; }
            if (!there && w.Linger <= 0f && _t - w.Since > 40f) Pick(w, w.Agent.Position);   // (stopped short: another place)
        }

        private void Home(Walker w)
        {
            Vec3 to = TownLife.HiddenSpot(_spots, w.Agent.Position);
            if (to.IsValid) TownLife.GoTo(Mission, w.Agent, to, 1.4f);
            else w.Agent.FadeOut(true, true);
        }
    }
}
