using System;
using System.Collections.Generic;
using System.IO;
using CalradiaWorldEngine.Gameplay.Alive;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Wildlife
{
    /// <summary>The work calendar's season as LivestockRules' number (0 spring .. 3 winter), by name, not by the enum's value.</summary>
    internal static class LivestockClock
    {
        public static int SeasonOf(CampaignTime.Seasons s)
        {
            switch (s)
            {
                case CampaignTime.Seasons.Spring: return LivestockRules.Spring;
                case CampaignTime.Seasons.Summer: return LivestockRules.Summer;
                case CampaignTime.Seasons.Autumn: return LivestockRules.Autumn;
                default: return LivestockRules.Winter;
            }
        }
    }

    /// <summary>
    /// R-145 farm livestock (switch farm_livestock; tools/design/LIVESTOCK.md): each farm's beasts from native_livestock_&lt;world&gt;.tsv
    /// (tools/world/livestock.py), as WildlifeLogic herds so they share its spawning out of view, its cap, its think budget, its senses
    /// (a beast shies from the player and his men) and its theft and butchery. A farm row is stocked when the player is within
    /// <see cref="LivestockRules.Near"/> m of where its beasts are due and they are out of their coop, byre or sty (LivestockRules.At:
    /// Going, Out, Coming); they walk the drove at the hour, graze, scratch or root round their day spot, and go in at dusk, leaving when
    /// out of view (housed). Far and unseen they sleep (no orders). The clock is WorkCalendar's (the work and the flocks keep one clock).
    /// </summary>
    public partial class WildlifeLogic
    {
        public sealed class Farm
        {
            public LivestockRow Row;
            public Vec2 Night, Day;
            public Group G;
            public float LastCall = -999f, CallSpread, NextIdle;
            public string Kind => Row.Kind;
        }

        private readonly List<Farm> _farms = new List<Farm>();
        private string _farmsFor;

        /// <summary>The table's rows (tests); the farms stocked now; the beasts of theirs shown; calls made; sleeping turns.</summary>
        public IReadOnlyList<Farm> FarmRows => _farms;
        public int FarmsStocked { get; private set; }
        public int FarmBeasts { get; private set; }
        public int FarmCalls { get; private set; }
        public int FarmSleeps { get; private set; }
        public int FarmHoused { get; private set; }

        /// <summary>farm_livestock is on and the world has a table: WildlifeLogic's own village hens, geese and herds stand down (Plan).</summary>
        public bool FarmsActive => BattleSettings.FarmLivestock && _farms.Count > 0;

        private void LoadFarms()
        {
            string scene = Mission.SceneName;
            if (_farmsFor == scene) return;
            _farmsFor = scene;
            _farms.Clear();
            string path = System.IO.Path.Combine(WorldData.Root, $"native_livestock_{scene}.tsv");
            if (!File.Exists(path)) { Log.Info($"wildlife: no native_livestock_{scene}.tsv -- no farm beasts (farm_livestock)"); return; }
            int bad = 0;
            var kinds = new Dictionary<string, int>();
            foreach (string line in File.ReadLines(path))
            {
                if (line.Length == 0 || line[0] == '#') continue;
                if (!LivestockRow.TryParse(line, out LivestockRow r)) { bad++; continue; }
                _farms.Add(new Farm
                {
                    Row = r, Night = new Vec2(r.NightX, r.NightY), Day = new Vec2(r.DayX, r.DayY),
                    CallSpread = (Math.Abs(r.Farm.GetHashCode()) % 7) * 1f,
                });
                kinds.TryGetValue(r.Kind, out int n);
                kinds[r.Kind] = n + r.Count;
            }
            var parts = new List<string>();
            foreach (KeyValuePair<string, int> kv in kinds) parts.Add($"{kv.Value} {kv.Key}");
            Log.Info($"wildlife: {_farms.Count} farm rows of livestock ({string.Join(", ", parts)}){(bad > 0 ? $", {bad} rows unreadable" : "")}");
        }

        /// <summary>Where a farm's beasts are due at this clock (the drove from night place to day spot, LivestockRules.Along).</summary>
        private static Vec2 Due(Farm f, float hour, int season, out LivestockRules.State state)
        {
            state = LivestockRules.At(f.Kind, hour, season);
            float a = LivestockRules.Along(f.Kind, hour, season);
            return f.Night + (f.Day - f.Night) * a;
        }

        /// <summary>Once a second: stock the farms near the player whose beasts are out (out of view, within the caps).</summary>
        private void TickFarms(Agent me)
        {
            if (!BattleSettings.FarmLivestock)
            {
                if (FarmsStocked > 0) DropFarms();
                return;
            }
            LoadFarms();
            if (_farms.Count == 0) return;
            float hour = WorkCalendar.Hour;
            int season = LivestockClock.SeasonOf(WorkCalendar.Season);
            Vec2 p = me.Position.AsVec2;
            int stocked = 0, beasts = 0;
            for (int i = 0; i < _farms.Count; i++)
            {
                Farm f = _farms[i];
                if (f.G != null && !_groups.Contains(f.G)) f.G = null;
                if (f.G == null) continue;
                stocked++;
                beasts += f.G.Members.Count;
            }
            for (int i = 0; i < _farms.Count; i++)
            {
                Farm f = _farms[i];
                if (f.G != null) continue;
                Vec2 due = Due(f, hour, season, out LivestockRules.State st);
                if (st == LivestockRules.State.In) continue;                               // housed
                if ((due - p).LengthSquared > LivestockRules.Near * LivestockRules.Near) continue;
                if (!LivestockRules.MayStock(stocked, beasts, f.Row.Count) || Budget() < f.Row.Count) break;
                Group g = QueueFarm(f, due, st, me);
                if (g == null) continue;
                f.G = g;
                stocked++;
                beasts += f.Row.Count;
            }
            FarmsStocked = stocked;
            FarmBeasts = beasts;
            if (_t >= _farmReportAt)
            {
                // the once-a-minute line the test words read (R145_TEST_WORDS.md)
                _farmReportAt = _t + 60f;
                Log.Info($"wildlife: farm livestock: {stocked} farms stocked, {beasts} beasts, {FarmCalls} calls, {Dogs.Barks} barks, {FarmSleeps} sleeping turns, {FarmHoused} housed; " +
                         $"{LivestockRules.Season(season)} {hour:F1} h, {_farms.Count} rows");
            }
        }

        private float _farmReportAt;

        private Group QueueFarm(Farm f, Vec2 due, LivestockRules.State st, Agent me)
        {
            string id = LivestockRules.Item(f.Kind);
            ItemObject item = MBObjectManager.Instance.GetObject<ItemObject>(id);
            if (item == null) return null;
            Species kind = Wildlife.Species.Of(id);
            if (kind == null) return null;
            Reserves.Place village = Reserves.Nearest(Reserves.Villages, due, out float dv);
            TaleWorlds.CampaignSystem.Settlements.Settlement seat = dv < 1500f ? village?.Settlement : null;
            // R-163 B3 shown_herd_wealth: the pens follow the village's live hearth (thin when poor, fuller when rich, empty when looted).
            int count = seat != null ? Alive.ShownInWorld.Herd(f.Row.Count, seat) : f.Row.Count;
            if (count <= 0) return null;
            var rnd = new Random(f.Row.Farm.GetHashCode() ^ f.Kind.GetHashCode() ^ (int)CampaignTime.Now.ToDays);
            Group g = QueueGroup("farm:" + f.Row.Farm + ":" + f.Kind, due, id, kind, item, count, seat, false, me, rnd, false,
                                 LivestockRules.Roam(f.Kind, st) * 2f);
            if (g == null) return null;
            g.Farm = f;
            g.Home = due;
            Log.Info($"wildlife: {count} {f.Kind} of {f.Row.Farm}{(count != f.Row.Count ? $" (built {f.Row.Count})" : "")} -- {st} at {LivestockRules.Season(LivestockClock.SeasonOf(WorkCalendar.Season))} {WorkCalendar.Hour:F1} h");
            return g;
        }

        /// <summary>A farm group's turn (Think): false when it goes (housed and out of view, or far and out of view). Sleeping groups get no orders.</summary>
        private bool ThinkFarm(Group g, Agent me, Vec2 c, float d)
        {
            Farm f = g.Farm;
            float hour = WorkCalendar.Hour;
            int season = LivestockClock.SeasonOf(WorkCalendar.Season);
            Vec2 due = Due(f, hour, season, out LivestockRules.State st);
            bool hidden = Hidden(c, me, g.Kind);
            if (hidden && d > LivestockRules.Far) return false;
            if (st == LivestockRules.State.In)
            {
                if (hidden) { FarmHoused++; return false; }                                // in for the night, unseen
                if ((c - f.Night).Length > 4f && g.State != State.Flee) Move(g, f.Night, g.Kind.Walk);
                g.NextThink = _t + 1.5f;
                return true;
            }
            if (LivestockRules.Sleeps(d, hidden))
            {
                FarmSleeps++;
                g.Home = due;
                g.NextThink = _t + LivestockRules.SleepThink;
                return true;
            }
            // behind the hour and nobody watching: caught up out of sight to where they are due (the player came by at noon)
            if (hidden && (c - due).Length > 40f && HiddenSpot(due, me, g.Kind))
            {
                for (int i = 0; i < g.Members.Count; i++)
                {
                    Agent a = g.Members[i];
                    if (!a.IsActive()) continue;
                    float ang = i * 2.399f;
                    Vec3 at = OnNavmesh(due + new Vec2((float)Math.Cos(ang), (float)Math.Sin(ang)) * (1.5f + i * 0.7f));
                    if (at.IsValid) a.TeleportToPosition(at);
                }
            }
            g.Home = due;
            if (BattleSettings.FarmLivestockSounds && LivestockRules.Calls(f.Kind, st, d, _t - f.LastCall, f.CallSpread))
            {
                Agent a = g.Members.Count > 0 ? g.Members[_rng.Next(g.Members.Count)] : null;
                if (a != null && a.IsActive())
                {
                    try
                    {
                        int ev = SoundEvent.GetEventIdFromString(LivestockRules.Call(f.Kind, FarmCalls));
                        if (ev >= 0) { Mission.MakeSound(ev, a.Position, false, true, a.Index, -1); FarmCalls++; }
                    }
                    catch (Exception) { }
                }
                f.LastCall = _t;
            }
            if (BattleSettings.LivestockCowIdles && f.Kind == "cows" && st == LivestockRules.State.Out && g.State == State.Graze && d < 60f && _t > f.NextIdle)
                CowIdle(g, f);
            if (st == LivestockRules.State.Going || st == LivestockRules.State.Coming)
            {
                // on the drove: kept moving to where they are due, at a walk (the herd's own flight and alert still come first)
                if (g.State == State.Graze || g.State == State.Wander)
                {
                    g.State = State.Wander;
                    g.Target = due;
                    g.NextMove = _t + 3f;
                    if ((c - due).Length > 3f) Move(g, due, g.Kind.Walk);
                }
            }
            return true;
        }

        private static ActionIndexCache? _cowIdle2, _cowIdle3;
        private int _cowIdleLogs;

        /// <summary>livestock_cow_idles: one standing cow of the group plays act_cwe_cow_idle_2 or _3 (native cattle-farm clips), then
        /// none of the group for 20-40 s. The first few are read back and logged (R-144 asked: index, and whether the clip took).</summary>
        private void CowIdle(Group g, Farm f)
        {
            f.NextIdle = _t + 20f + 20f * (float)_rng.NextDouble();
            if (g.Members.Count == 0) return;
            Agent a = g.Members[_rng.Next(g.Members.Count)];
            if (!a.IsActive() || a.MovementVelocity.LengthSquared > 0.04f) return;
            ActionIndexCache act = _rng.Next(2) == 0 ? LateAct(ref _cowIdle2, "act_cwe_cow_idle_2") : LateAct(ref _cowIdle3, "act_cwe_cow_idle_3");
            if (act.Index < 0) { if (_cowIdleLogs++ < 3) Log.Info("wildlife: livestock_cow_idles: act_cwe_cow_idle_2/_3 not known to the engine (index -1)"); return; }
            try
            {
                bool ok = a.SetActionChannel(0, act, false);
                if (_cowIdleLogs++ < 5)
                    Log.Info($"wildlife: livestock_cow_idles: {f.Row.Farm}'s cow plays {act.GetName()} (index {act.Index}): set {ok}, reads back {a.GetCurrentAction(0).GetName()}");
            }
            catch (Exception e) { if (_cowIdleLogs++ < 5) Log.Info($"wildlife: livestock_cow_idles: {e.GetType().Name}: {e.Message}"); }
        }

        private bool HiddenSpot(Vec2 spot, Agent me, Species kind) => Hidden(spot, me, kind);

        private void DropFarms()
        {
            foreach (Farm f in _farms)
            {
                if (f.G != null && _groups.Contains(f.G)) RemoveGroup(f.G);
                f.G = null;
            }
            FarmsStocked = 0;
            FarmBeasts = 0;
        }
    }
}
