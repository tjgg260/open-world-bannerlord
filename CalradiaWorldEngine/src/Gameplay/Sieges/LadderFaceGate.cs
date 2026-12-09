// Sieges round 3 (cloud draft 2026-10-15, compiled 2026-10-16; not yet run). Reflection is used where a native member's name is not certain (marked VERIFY), so a wrong name logs
// instead of breaking the build. Design: tools/design/SIEGES_ROUND3.md, "1. Ladders".
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Sieges
{
    /// <summary>
    /// A siege layer's ladders and their navmesh faces (OnWallNavMeshId), kept as native keeps them: the faces are on
    /// only while the ladder stands against the wall (State == OnWall) and is not disabled.
    /// <para>Why: the layer imports the ladder faces switched on and attaches them connected (SiegeLayer.ImportNav), and
    /// nothing switched them off while the ladder lay on the ground (OnLand): attackers pathed onto a flat ladder strip
    /// and stood there (round 2: "0 m up, still"; 16-20 queued, 1-2 on the faces, nobody climbing). The faces are imported
    /// on and attached first on purpose -- they get their island ids then -- and only switched off after.</para>
    /// <para>Every frame: a ladder whose state changed has its faces set (Scene.SetAbilityOfFacesWithId: hook D makes it a
    /// walk of the layer's block only). Once a second: the faces' real flags are read back (SiegeNavFaces.FaceEnabled);
    /// if something else switched them (the ladder's own code, a native state change), that is logged as a drift and put
    /// right. The time each switch takes is logged: it answers whether a switch re-floods islands (design doc, Q2).</para>
    /// <para>Earlier raising: native holds the ladders until the siege tower or ram arrives (~200 s in round 2; see
    /// <see cref="LaddersDue"/>). After battle_settings siege_ladder_raise_after seconds (default 45) the hold is
    /// lifted.</para>
    /// <para>Queue: LadderQueueManager's settings are logged once, and battle_settings siege_ladder_queue
    /// ("field=value,...") overrides them by name.</para>
    /// </summary>
    public sealed class LadderFaceGate
    {
        private sealed class Entry
        {
            public SiegeLadder Ladder;
            public int Id;
            public int[] Faces;
            public bool? Set;
            public SiegeLadder.LadderState State;
            public bool Released;
            public float OnWallAt = -1f;
        }

        private readonly Scene _scene;
        private readonly List<Entry> _ladders = new List<Entry>();
        private float _t, _check;
        public Action<string> OnEvent { get; set; }
        public int Switches { get; private set; }
        public int Drifts { get; private set; }
        public double WorstSwitchMs { get; private set; }
        public float RaiseAfter { get; set; } = BattleSettings.SiegeLadderRaiseAfter;

        private LadderFaceGate(Scene scene) { _scene = scene; }

        /// <summary>The layer's ladders that have their faces in the scene; their faces set at once (off unless on the
        /// wall). Call once the engines are initialised (SiegeLayer.Finish) and again when the assault begins.</summary>
        public static LadderFaceGate For(Mission mission, SiegeLayer layer, Action<string> onEvent = null)
        {
            var gate = new LadderFaceGate(mission.Scene) { OnEvent = onEvent };
            foreach (SiegeLadder l in layer.Objects.OfType<SiegeLadder>())
            {
                int id = l.OnWallNavMeshId;
                if (id <= 0 || !mission.Scene.IsAnyFaceWithId(id)) continue;
                int n = mission.Scene.GetNavmeshFaceCountBetweenTwoIds(id, id);
                var recs = new PathFaceRecord[Math.Max(0, n)];
                if (n > 0) mission.Scene.GetNavmeshFaceRecordsBetweenTwoIds(id, id, recs);
                gate._ladders.Add(new Entry { Ladder = l, Id = id, Faces = recs.Select(r => r.FaceIndex).ToArray(), State = l.State });
            }
            if (gate._ladders.Count > 0) gate.QueueSettings(gate._ladders[0].Ladder);
            gate.Enforce("start");
            return gate;
        }

        public int Count => _ladders.Count;

        /// <summary>Every ladder's faces set to what its state wants, now.</summary>
        public void Enforce(string why)
        {
            foreach (Entry e in _ladders) Switch(e, Want(e.Ladder), why);
        }

        /// <summary>Per frame while the layer is loaded (assaultTime: seconds since the assault began; negative while
        /// the layer only waits for one).</summary>
        public void Tick(float dt, float assaultTime)
        {
            _t += dt;
            foreach (Entry e in _ladders)
            {
                SiegeLadder l = e.Ladder;
                if (l.State != e.State)
                {
                    Event($"ladder at {At(l)}: {e.State} -> {l.State} after {assaultTime:F0} s");
                    e.State = l.State;
                    if (l.State == SiegeLadder.LadderState.OnWall && e.OnWallAt < 0f) e.OnWallAt = assaultTime;
                }
                bool want = Want(l);
                if (e.Set != want) Switch(e, want, "state " + l.State);
                if (!e.Released && RaiseAfter > 0f && assaultTime >= RaiseAfter && !l.IsDisabled && l.State == SiegeLadder.LadderState.OnLand) Release(e, assaultTime);
            }
            if ((_check += dt) < 1f) return;
            _check = 0f;
            foreach (Entry e in _ladders)
            {
                bool want = Want(e.Ladder);
                int wrong = e.Faces.Count(i => SiegeNavFaces.FaceEnabled(_scene, i) is bool on && on != want);
                if (wrong == 0) continue;
                Drifts++;
                Event($"ladder at {At(e.Ladder)}: {wrong} of {e.Faces.Length} faces were switched {(want ? "off" : "on")} by something else (state {e.Ladder.State})");
                e.Set = null;
                Switch(e, want, "drift");
            }
        }

        private static bool Want(SiegeLadder l) => !l.IsDisabled && l.State == SiegeLadder.LadderState.OnWall;

        private void Switch(Entry e, bool on, string why)
        {
            var sw = Stopwatch.StartNew();
            Breach.BreachNav.OnSwitched(_scene, e.Id, on);   // a generated climb's pads: the world faces under them the other way
            int n = _scene.SetAbilityOfFacesWithId(e.Id, on);
            double ms = sw.Elapsed.TotalMilliseconds;
            e.Set = on;
            Switches++;
            if (ms > WorstSwitchMs) WorstSwitchMs = ms;
            Event($"ladder at {At(e.Ladder)}: faces {e.Id} {(on ? "ON" : "off")} ({n} faces, {ms:F1} ms) -- {why}");
        }

        /// <summary>Set once raise_after has passed in an assault: TeamAISiegeComponent.SetAreLaddersReady is forced true
        /// (SiegePatches). Native's hold is TacticBreachWalls: ladders are "ready" only once no lane engine holds them, and a
        /// siege tower or ram holds them until it arrives (HoldLadders => !HasArrivedAtTarget); until then the ladder
        /// formations take BehaviorWaitForLadders (weight 1) over BehaviorUseSiegeMachines (0.75). Cleared at the end.</summary>
        public static bool LaddersDue;

        /// <summary>The ladders are free to be raised: native's own "ladders ready" switch, flipped through its setter.</summary>
        private void Release(Entry e, float assaultTime)
        {
            e.Released = true;
            if (LaddersDue) return;
            LaddersDue = true;
            SiegeLadder l = e.Ladder;
            Event($"ladders released for raising after {assaultTime:F0} s (SetAreLaddersReady forced; first ladder at {At(l)}, " +
                  $"users {l.UserCountNotInStruckAction}, formations [{string.Join(",", l.UserFormations.Select(f => f.FormationIndex + ":" + f.CountOfUnits))}])");
        }

        /// <summary>The attackers' queue manager of a ladder: its numeric settings logged once (their native names, for
        /// siege_ladder_queue), then the overrides applied to every ladder.</summary>
        private void QueueSettings(SiegeLadder sample)
        {
            const BindingFlags bf = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            object q = typeof(SiegeLadder).GetField("_queueManagerForAttackers", bf)?.GetValue(sample);
            if (q == null)
            {
                Event("ladder queue: no _queueManagerForAttackers on SiegeLadder");
                return;
            }
            FieldInfo[] fields = q.GetType().GetFields(bf).Where(f => f.FieldType == typeof(int) || f.FieldType == typeof(float) || f.FieldType == typeof(bool)).ToArray();
            Event("ladder queue settings: " + string.Join(", ", fields.Select(f => $"{f.Name}={f.GetValue(q)}")));
            string spec = BattleSettings.SiegeLadderQueue;
            if (string.IsNullOrEmpty(spec)) return;
            foreach (Entry e in _ladders)
            {
                object qm = typeof(SiegeLadder).GetField("_queueManagerForAttackers", bf)?.GetValue(e.Ladder);
                if (qm == null) continue;
                foreach (string kv in spec.Split(','))
                {
                    string[] p = kv.Split('=');
                    if (p.Length != 2) continue;
                    FieldInfo f = fields.FirstOrDefault(x => x.Name == p[0].Trim());
                    if (f == null) continue;
                    try
                    {
                        object v = f.FieldType == typeof(int) ? int.Parse(p[1], CultureInfo.InvariantCulture) :
                                   f.FieldType == typeof(float) ? (object)float.Parse(p[1], CultureInfo.InvariantCulture) : bool.Parse(p[1]);
                        f.SetValue(qm, v);
                    }
                    catch (Exception ex)
                    {
                        Event($"ladder queue: {kv} not applied ({ex.Message})");
                    }
                }
            }
            Event($"ladder queue overrides applied to {_ladders.Count} ladders: {spec}");
        }

        /// <summary>Diagnostics: per ladder, its state, faces wanted / set, when it reached the wall, released or not.</summary>
        public string Report() =>
            $"ladder gate: {Switches} switches (worst {WorstSwitchMs:F1} ms), {Drifts} drifts; " +
            string.Join("; ", _ladders.Select(e => $"{At(e.Ladder)} {e.Ladder.State}{(e.Ladder.IsDisabled ? " disabled" : "")} faces {(e.Set == true ? "on" : "off")}" +
                                                    $"{(e.OnWallAt >= 0f ? $", on the wall at {e.OnWallAt:F0} s" : "")}{(e.Released ? ", released" : "")}" +
                                                    $", deactivated {Prop(e.Ladder, "IsDeactivated") ?? "?"}, forced {Prop(e.Ladder, "ForcedUse") ?? "?"}"));

        private void Event(string text)
        {
            Log.Info("siege: " + text);
            OnEvent?.Invoke(text);
        }

        private static string At(SiegeLadder l)
        {
            Vec3 p = l.GameEntity.GlobalPosition;
            return $"({p.x:F0},{p.y:F0})";
        }

        private static object Prop(object o, string name)
        {
            try
            {
                const BindingFlags bf = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                for (Type t = o.GetType(); t != null; t = t.BaseType)
                {
                    PropertyInfo p = t.GetProperty(name, bf | BindingFlags.DeclaredOnly);
                    if (p != null) return p.GetValue(o);
                }
                return null;
            }
            catch (Exception) { return null; }
        }

        private static string Call(object o, string name, params object[] args)
        {
            try
            {
                const BindingFlags bf = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                for (Type t = o.GetType(); t != null; t = t.BaseType)
                {
                    MethodInfo m = t.GetMethods(bf | BindingFlags.DeclaredOnly).FirstOrDefault(x => x.Name == name && x.GetParameters().Length == args.Length);
                    if (m == null) continue;
                    m.Invoke(o, args);
                    return "done";
                }
                return "MISSING";
            }
            catch (Exception e) { return "threw " + (e.InnerException ?? e).GetType().Name; }
        }
    }
}
