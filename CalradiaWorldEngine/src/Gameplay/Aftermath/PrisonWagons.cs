using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Aftermath
{
    /// <summary>
    /// R-143 party_prison_wagon (tools/design/AFTERMATH.md): a lord's party holding <see cref="AftermathRules.WagonMinPrisoners"/>
    /// prisoners or more, or any lord, brings Persistent Bannerlord's cage wagon (pb_prisoner_wagon) behind its chained file and
    /// pack train, drawn by a mule (native mule_unmountable, an agent with no team, as PartyPacks' beasts). The wagon is a prop
    /// with its physics off (no static body moved every frame: the PhysX churn of battle-physx-static-churn), towed as a
    /// trailer: its rear axle dragged towards the hitch (<see cref="AftermathRules.DragRear"/>), pitched to the ground under
    /// its axles, its wheels turning with the distance rolled. At most <see cref="AftermathRules.MaxWagons"/>, the nearest
    /// columns first; mule and wagon come and go only where the camera cannot see (PartyPresence.Hidden), or after three
    /// minutes unwanted.
    /// </summary>
    public class PrisonWagons : MissionLogic
    {
        private sealed class Wagon
        {
            public MobileParty Party;
            public Agent Mule;
            public GameEntity Entity;
            public Vec2 Rear;
            public float Turn, Unwanted = -1f;
            public readonly List<(GameEntity Axle, MatrixFrame Base)> Axles = new List<(GameEntity, MatrixFrame)>();
        }

        private readonly List<Wagon> _wagons = new List<Wagon>();
        private float _t, _next;

        public static PrisonWagons Instance => Mission.Current?.GetMissionBehavior<PrisonWagons>();
        public int Shown => _wagons.Count;
        public static int Spawned { get; private set; }

        public static bool Enabled => BattleSettings.PartyPrisonWagon && BattleSettings.PbAssets;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        protected override void OnEndMission() => Clear();

        public override void OnMissionTick(float dt)
        {
            if (_wagons.Count == 0 && !Enabled) return;
            _t += dt;
            for (int i = 0; i < _wagons.Count; i++)
            {
                try { Tow(_wagons[i]); }
                catch (Exception e) { Log.Info($"prison wagons: tow: {e.GetType().Name}: {e.Message}"); }
            }
            if (_t < _next) return;
            _next = _t + 0.5f;
            try { Update(); }
            catch (Exception e)
            {
                Log.Info($"prison wagons: {e.GetType().Name}: {e.Message}");
                _next = _t + 5f;
            }
        }

        // ---------------------------------------------------------------- who has one

        private void Update()
        {
            Party.PartyPresence presence = Party.PartyPresence.Instance;
            Agent me = Mission.MainAgent;
            if (me == null || !me.IsActive()) return;
            bool on = Enabled && presence != null && Party.PartyPresence.Enabled && Campaign.Current != null && !Interiors.Interiors.IsInside
                      && GameEntity.PrefabExists("pb_prisoner_wagon");
            var wanted = new Dictionary<MobileParty, (Vec2 Heading, float Speed)>();
            if (on)
            {
                foreach (var col in presence.FullColumns())   // (nearest first)
                {
                    if (wanted.Count >= AftermathRules.MaxWagons) break;
                    if (Wants(col.Party)) wanted[col.Party] = (col.Heading, col.Speed);
                }
            }
            for (int i = _wagons.Count - 1; i >= 0; i--)
            {
                Wagon w = _wagons[i];
                bool alive = w.Mule != null && w.Mule.IsActive();
                if (alive && wanted.ContainsKey(w.Party)) { w.Unwanted = -1f; continue; }
                if (w.Unwanted < 0f) w.Unwanted = _t;
                bool unseen = presence == null || (presence.Hidden(w.Entity.GlobalPosition) && (!alive || presence.Hidden(w.Mule.Position)));
                if (unseen || _t - w.Unwanted > 180f) { Remove(w); _wagons.RemoveAt(i); }
                else if (alive) Stand(w.Mule);
            }
            int spawnBudget = 1;
            foreach (var kv in wanted)
            {
                Wagon w = _wagons.Find(x => x.Party == kv.Key);
                Vec2 heading = kv.Value.Heading.IsNonZero() ? kv.Value.Heading.Normalized() : new Vec2(0f, 1f);
                if (!TailOf(presence, kv.Key, heading, out Vec2 tail)) continue;
                Vec2 slot = tail - heading * (3.5f + AftermathRules.Harness);
                if (w == null)
                {
                    if (spawnBudget <= 0) continue;
                    w = Spawn(kv.Key, slot, heading, presence);
                    if (w == null) continue;
                    spawnBudget--;
                    _wagons.Add(w);
                }
                Follow(w, slot, kv.Value.Speed, presence);
            }
        }

        private static bool Wants(MobileParty p)
        {
            if (p == null || !p.IsActive) return false;
            TroopRoster held = p.PrisonRoster;
            int lords = 0;
            if (held != null)
                for (int i = 0; i < held.Count; i++)
                {
                    CharacterObject c = held.GetCharacterAtIndex(i);
                    if (c != null && c.IsHero && c != CharacterObject.PlayerCharacter) lords++;
                }
            return AftermathRules.WantsWagon(p.IsLordParty && p.LeaderHero != null, p.CurrentSettlement != null, p.IsCurrentlyAtSea, held?.TotalManCount ?? 0, lords);
        }

        /// <summary>The column's last walker: its men, its chained file, its pack beasts.</summary>
        private static bool TailOf(Party.PartyPresence presence, MobileParty p, Vec2 heading, out Vec2 tail)
        {
            float best = float.MaxValue;
            Vec2 last = default;
            bool any = false;
            void Consider(Agent a)
            {
                float d = Vec2.DotProduct(a.Position.AsVec2, heading);
                if (d < best) { best = d; last = a.Position.AsVec2; any = true; }
            }
            foreach (Agent a in presence.MenOf(p)) Consider(a);
            foreach (Agent a in presence.PrisonersOf(p)) Consider(a);
            Party.PartyPacks packs = Party.PartyPacks.Instance;
            if (packs != null) foreach (Agent a in packs.AnimalsOf(p)) Consider(a);
            tail = last;
            return any;
        }

        // ---------------------------------------------------------------- mule and wagon

        private Wagon Spawn(MobileParty party, Vec2 at, Vec2 heading, Party.PartyPresence presence)
        {
            if (Mission.AllAgents.Count + 2 > Sieges.SiegeAftermath.AgentCap - 80) return null;   // (OpenWorldBattles' reserve, as PartyPacks)
            if (!Ambush.Hiding.OnNavmesh(Mission.Scene, at, out Vec3 pos) || !presence.Hidden(pos)) return null;
            Vec2 rear = at - heading * (AftermathRules.Harness + AftermathRules.HitchToRear);
            if (!presence.Hidden(new Vec3(rear.x, rear.y, pos.z))) return null;
            ItemObject beast = MBObjectManager.Instance.GetObject<ItemObject>("mule_unmountable");
            if (beast == null) return null;
            Agent mule = null;
            try
            {
                mule = Mission.SpawnMonster(new ItemRosterElement(beast, 1), default(ItemRosterElement), in pos, in heading);
                if (mule == null) return null;
                mule.SetAgentFlags(mule.GetAgentFlags() & ~AgentFlag.CanWander);
                GameEntity e = GameEntity.Instantiate(Mission.Scene, "pb_prisoner_wagon", MatrixFrame.Identity, true);
                if (e == null) { mule.FadeOut(true, true); return null; }
                e.SetPhysicsState(false, true);
                var w = new Wagon { Party = party, Mule = mule, Entity = e, Rear = rear };
                foreach (GameEntity c in e.GetChildren())
                    if (c.HasTag("pb_axle")) w.Axles.Add((c, c.GetFrame()));
                Tow(w);
                Spawned++;
                Log.Info($"prison wagons: {party.Name} -- a wagon for {party.PrisonRoster.TotalManCount} prisoners ({_wagons.Count + 1} in the world)");
                return w;
            }
            catch (Exception ex)
            {
                Log.Info($"prison wagons: {party.Name}'s wagon could not be made: {ex.GetType().Name}: {ex.Message}");
                try { mule?.FadeOut(true, true); } catch (Exception) { }
                return null;
            }
        }

        /// <summary>Every frame: the wagon towed behind its mule.</summary>
        private void Tow(Wagon w)
        {
            if (w.Mule == null || !w.Mule.IsActive() || w.Entity == null) return;
            Vec2 fwd = w.Mule.LookDirection.AsVec2;
            fwd = fwd.IsNonZero() ? fwd.Normalized() : new Vec2(0f, 1f);
            Vec2 hitch = w.Mule.Position.AsVec2 - fwd * AftermathRules.Harness;
            if ((hitch - w.Rear).Length > AftermathRules.HitchToRear + AftermathRules.Snap) w.Rear = hitch - fwd * AftermathRules.HitchToRear;   // (a teleport: set right)
            Vec2 before = w.Rear;
            (float rx, float ry) = AftermathRules.DragRear(hitch.x, hitch.y, w.Rear.x, w.Rear.y, AftermathRules.HitchToRear);
            w.Rear = new Vec2(rx, ry);
            Vec2 dir = hitch - w.Rear;
            dir = dir.IsNonZero() ? dir.Normalized() : fwd;
            float rolled = Vec2.DotProduct(w.Rear - before, dir);
            Scene scene = Mission.Scene;
            Vec2 front = w.Rear + dir * (AftermathRules.RearAxleBehind + AftermathRules.FrontAxleAhead);
            float zr = scene.GetTerrainHeight(w.Rear, true), zf = scene.GetTerrainHeight(front, true);
            MatrixFrame f = MatrixFrame.Identity;
            f.rotation.RotateAboutUp(MathF.Atan2(-dir.x, dir.y));
            f.rotation.RotateAboutSide(AftermathRules.Pitch(zf, zr));
            Vec2 o = w.Rear + dir * AftermathRules.RearAxleBehind;
            f.origin = new Vec3(o.x, o.y, zr + (zf - zr) * AftermathRules.RearAxleBehind / (AftermathRules.RearAxleBehind + AftermathRules.FrontAxleAhead));
            w.Entity.SetFrame(ref f);
            if (Math.Abs(rolled) < 1e-3f) return;
            w.Turn = AftermathRules.WheelTurn(w.Turn, rolled);
            foreach ((GameEntity axle, MatrixFrame b) in w.Axles)
            {
                MatrixFrame a = b;
                a.rotation.RotateAboutSide(w.Turn);
                axle.SetFrame(ref a);
            }
        }

        private void Follow(Wagon w, Vec2 slot, float partySpeed, Party.PartyPresence presence)
        {
            Agent a = w.Mule;
            if (a == null || !a.IsActive()) return;
            float behind = (a.Position.AsVec2 - slot).Length;
            if (behind > Party.PartyPacks.CatchUp && presence.Hidden(a.Position) && presence.Hidden(w.Entity.GlobalPosition)
                && Ambush.Hiding.OnNavmesh(Mission.Scene, slot, out Vec3 there) && presence.Hidden(there))
            {
                a.TeleportToPosition(there);   // far behind and unseen: brought up (Tow sets the wagon right behind it)
                return;
            }
            float pace = Math.Min(Party.PartyPacks.MaxPace, Math.Max(1.4f, partySpeed * 1.1f));
            a.SetMaximumSpeedLimit(behind > 10f ? Math.Min(Party.PartyPacks.MaxPace, pace * 1.3f) : pace, false);
            if (!Ambush.Hiding.OnNavmesh(Mission.Scene, slot, out Vec3 target)) return;
            var wp = new WorldPosition(Mission.Scene, target);
            a.SetScriptedPosition(ref wp, false, behind > 10f ? Agent.AIScriptedFrameFlags.NeverSlowDown : Agent.AIScriptedFrameFlags.None);
        }

        private static void Stand(Agent a)
        {
            var wp = new WorldPosition(Mission.Current.Scene, a.Position);
            a.SetScriptedPosition(ref wp, false);
        }

        private static void Remove(Wagon w)
        {
            try { if (w.Mule != null && w.Mule.IsActive()) w.Mule.FadeOut(true, true); } catch (Exception) { }
            try { w.Entity?.Remove(0); } catch (Exception) { }
        }

        private void Clear()
        {
            foreach (Wagon w in _wagons) Remove(w);
            _wagons.Clear();
        }
    }
}
