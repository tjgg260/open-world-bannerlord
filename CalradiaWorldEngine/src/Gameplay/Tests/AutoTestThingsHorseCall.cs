using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Party;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>"play:horse_call" (R-153, tools/design/HORSE_CALL.md; horse_call must be on at load: a battle_settings.txt run file, since the
        /// key's Options entry is made at start): does the whistle bring the horse, unforced? The rider gets down, walks 80 m away, and the
        /// whistle key is pressed through the game's input (SimInput: the key event a player makes, not a call into HorseCall). Leg 1: the horse
        /// answers and comes to within 3 m on its own feet. Leg 2: the horse is taken away (faded) and the key pressed again: a horse comes from
        /// out of sight (HorseCall.Spawned) and arrives. Recorded: the time to arrive, the paces logged, the counters. Then back in the saddle.</summary>
        private IEnumerable<float> HorseCallWord()
        {
            Check(BattleSettings.HorseCall, "horse_call is on (a run file)");
            if (!BattleSettings.HorseCall) yield break;
            Agent me = _world.MainAgent;
            Agent horse = me?.MountAgent;
            Check(horse != null, "the rider starts on a horse");
            if (horse == null) yield break;
            foreach (float s in MountTrace.Dismount(me, Record)) yield return s;
            Check(!me.HasMount, "got down");
            Vec2 face = me.LookDirection.AsVec2.LengthSquared > 0.01f ? me.LookDirection.AsVec2.Normalized() : new Vec2(0f, 1f);
            foreach (float w in Glide(new List<Vec2> { me.Position.AsVec2 + face * 80f }, 4f, () => false, 40f)) yield return w;
            Record($"  walked off: the horse is {horse.Position.AsVec2.Distance(me.Position.AsVec2):F0} m away");
            InputKey key = Enum.TryParse(BattleSettings.HorseCallKey, true, out InputKey k) ? k : InputKey.Q;
            SimInput sim = SimInput.Install();
            try
            {
                foreach (float w in CallAndWait(sim, key, "leg 1 (the horse where it was left)")) yield return w;
                Check(HorseCall.Arrivals >= 1, "leg 1: the horse came to the rider's side on its own feet");
                Agent near = NearestLooseHorse(me, 6f);
                if (near != null)
                {
                    near.FadeOut(true, true);
                    yield return 1f;
                }
                Record($"  leg 2: the horse taken away ({(near != null ? "faded" : "none found near")})");
                foreach (float w in CallAndWait(sim, key, "leg 2 (the horse gone)")) yield return w;
                Check(HorseCall.Spawned + HorseCall.Brought >= 1, "leg 2: a horse came from out of sight");
                Check(HorseCall.Arrivals >= 2, "leg 2: and arrived beside the rider");
            }
            finally { SimInput.Uninstall(); }
            Record($"  counters: whistles {HorseCall.Whistles}, answers {HorseCall.Answers}, arrivals {HorseCall.Arrivals}, brought {HorseCall.Brought}, spawned {HorseCall.Spawned}, gave up {HorseCall.GaveUp}");
            Agent back = NearestLooseHorse(me, 8f);
            if (back != null) foreach (float w in Remount(back)) yield return w;
        }

        private IEnumerable<float> CallAndWait(SimInput sim, InputKey key, string leg)
        {
            int arrived0 = HorseCall.Arrivals;
            float t0 = _world.CurrentTime;
            sim.Press(key, 2);
            yield return 0.5f;
            while (HorseCall.Arrivals == arrived0 && _world.CurrentTime - t0 < 70f) yield return 0.5f;
            Record($"  {leg}: {(HorseCall.Arrivals > arrived0 ? $"arrived after {_world.CurrentTime - t0:F1} s" : "did not arrive in 70 s")}");
            yield return 4f;   // (past the whistle's cooldown)
        }

        private Agent NearestLooseHorse(Agent me, float within)
        {
            Agent best = null;
            float bestD = within;
            foreach (Agent a in _world.Agents)
            {
                if (!a.IsActive() || !a.IsMount || a.RiderAgent != null) continue;
                float d = a.Position.AsVec2.Distance(me.Position.AsVec2);
                if (d < bestD) { bestD = d; best = a; }
            }
            return best;
        }
    }
}
