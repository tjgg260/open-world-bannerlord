using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Party
{
    /// <summary>
    /// Prisoners walk behind their captors (user, 2026-10-15: "prisoners should walk behind the group in chains";
    /// battle_settings.txt prisoner_column, on by default; untested in game).
    /// <list type="bullet">
    /// <item>A party's prison roster, captured lords first, walks single file behind its column's last rank, each
    /// prisoner a chain's length behind the one ahead. Full tier: up to prisoner_walkers (40); thin tier: 3. They count
    /// against the world's walker cap after the party's own men.</item>
    /// <item>No weapons, no helmet, no horse: what they were taken in. No team: nobody fights them, they fight nobody.</item>
    /// <item>The chain: two sagging links from each prisoner's collar to the collar of the one ahead, drawn within
    /// <see cref="ChainDraw"/> of the camera (a procedural mesh: the game has no chain item to hand them).</item>
    /// <item>Permanence: like the men, a prisoner appears and goes only unseen. A party no longer shown leaves its file
    /// walking on, still chained, behind its head; prisoners no longer in the roster (ransomed, recruited, freed) go
    /// once unseen. A prisoner killed or knocked down comes off the prison roster as killed or wounded.</item>
    /// </list>
    /// Not yet: the player as a prisoner walking in the file (CaptivityPresence leads them behind the captor's head);
    /// a bound-hands pose (no action name for it is known here).
    /// </summary>
    public partial class PartyPresence
    {
        /// <summary>Metres between one prisoner's collar and the next's.</summary>
        private const float Link = 1.8f;
        /// <summary>Chains are drawn for prisoners within this distance of the camera.</summary>
        private const float ChainDraw = 35f;   // 70 m until the 2026-10-16 frame-time regression

        public int PrisonersShown => _groups.Values.Sum(g => g.Prisoners.Count(m => m.Agent.IsActive()));

        /// <summary>A chained prisoner walking behind a column (no town guard, though he may be a captured soldier).</summary>
        public bool IsPrisonerWalker(Agent a) => a != null && _groups.Values.Any(g => g.Prisoners.Any(m => m.Agent == a));
        public int PrisonersSpawned { get; private set; }
        public int PrisonerLosses { get; private set; }
        public int ChainsShown { get; private set; }

        private Material _chainMaterial;
        private bool _chainsOff;

        // ------------------------------------------------------------------ who walks

        /// <summary>The prisoners a party should show, in file order: captured heroes first, then troops by numbers.</summary>
        private static List<CharacterObject> WantedPrisoners(Group g)
        {
            var list = new List<CharacterObject>();
            TroopRoster roster = g.Party.PrisonRoster;
            if (!BattleSettings.PrisonerColumn || roster == null || roster.TotalManCount == 0) return list;
            foreach (TroopRosterElement e in roster.GetTroopRoster().Where(e => e.Character.IsHero && e.Character != CharacterObject.PlayerCharacter))
            {
                list.Add(e.Character);
            }
            foreach (TroopRosterElement e in roster.GetTroopRoster().Where(e => !e.Character.IsHero).OrderByDescending(e => e.Number))
            {
                for (int i = 0; i < e.Number; i++) list.Add(e.Character);
            }
            int cap = BattleSettings.PrisonerWalkers;
            if (g.Tier == Tier.Thin) cap = Math.Min(cap, 3);
            if (list.Count > cap) list.RemoveRange(cap, list.Count - cap);
            return list;
        }

        private void ReconcilePrisoners(Group g)
        {
            for (int i = g.Prisoners.Count - 1; i >= 0; i--)
            {
                if (g.Prisoners[i].Agent.IsActive()) continue;
                RemoveChain(g.Prisoners[i]);
                g.Prisoners.RemoveAt(i);
            }
            List<CharacterObject> want = WantedPrisoners(g);
            if (want.Count > g.AllowedPrisoners) want.RemoveRange(g.AllowedPrisoners, want.Count - g.AllowedPrisoners);
            // Shown but not wanted (ransomed, recruited, freed, the tier thinned): they go, out of sight.
            var left = new List<CharacterObject>(want);
            foreach (Man m in g.Prisoners.ToList())
            {
                if (left.Remove(m.Troop)) continue;
                if (!Hidden(m.Agent.Position)) continue;
                RemoveChain(m);
                g.Prisoners.Remove(m);   // (before the fade: its removal must not find him here again)
                SafeFade.Out(m.Agent, false, true, true);   // (unseen: with fade_unseen_together, rider and horse at once)
                Fades++;
            }
            g.PendingPrisoners.Clear();
            g.PendingPrisoners.AddRange(left);
        }

        // ------------------------------------------------------------------ spawning

        /// <summary>SpawnWithinBudget, once the party's men are in: its prisoners at the end of the file, where unseen.
        /// False when the frame's budget is spent.</summary>
        private bool SpawnPrisoners(Group g, long until)
        {
            while (g.PendingPrisoners.Count > 0)
            {
                if (Stopwatch.GetTimestamp() > until) return false;
                Man last = g.Prisoners.LastOrDefault(m => m.Agent.IsActive());
                Vec2 back = last != null ? last.Agent.Position.AsVec2 - g.Heading * Link : Tail(g);
                if (!OnNavmesh(back, out Vec3 at) || !Hidden(at))
                {
                    Deferred++;
                    return true;   // the end of the file is in view: this party's prisoners wait; the next party may spawn
                }
                CharacterObject c = g.PendingPrisoners[0];
                g.PendingPrisoners.RemoveAt(0);
                Agent a = SpawnPrisoner(g, c, at);
                if (a == null) continue;
                g.Prisoners.Add(new Man { Agent = a, Troop = c });
                Spawns++;
                PrisonersSpawned++;
                if (g.PendingPrisoners.Count == 0) Log.Info($"parties: {g.Party.Name} leads {g.Prisoners.Count} prisoners in chains behind its column");
            }
            return true;
        }

        private Agent SpawnPrisoner(Group g, CharacterObject c, Vec3 at)
        {
            try
            {
                // What they were taken in: no weapons, no helmet, no horse.
                Equipment worn = (c.FirstBattleEquipment ?? c.Equipment).Clone();
                for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++)
                {
                    worn[i] = EquipmentElement.Invalid;
                }
                worn[EquipmentIndex.Head] = EquipmentElement.Invalid;
                worn[EquipmentIndex.Horse] = EquipmentElement.Invalid;
                worn[EquipmentIndex.HorseHarness] = EquipmentElement.Invalid;
                Vec2 dir = g.Heading;
                var data = new AgentBuildData(c).TroopOrigin(new SimpleAgentOrigin(c, -1, null, default)).Equipment(worn)
                    .InitialPosition(in at).InitialDirection(in dir).Controller(AgentControllerType.AI).NoHorses(true);
                Agent a = Mission.SpawnAgent(data);   // no team: nobody fights them, they fight nobody
                a.SetWatchState(Agent.WatchState.Patrolling);
                a.SetMaximumSpeedLimit(1.4f, false);
                return a;
            }
            catch (Exception e)
            {
                Log.Info($"parties: spawning prisoner {c.StringId} of {g.Party.Name} failed: {e.GetType().Name}: {e.Message}");
                return null;
            }
        }

        // ------------------------------------------------------------------ the file

        /// <summary>Behind the column's last rank (its rearmost man along the march), or behind its head with no men.</summary>
        private static Vec2 Tail(Group g)
        {
            float back = 0f;
            foreach (Man m in g.Men)
            {
                if (!m.Agent.IsActive()) continue;
                Vec2 v = m.Agent.Position.AsVec2 - g.Anchor;
                float t = v.x * g.Heading.x + v.y * g.Heading.y;
                if (t < back) back = t;
            }
            return g.Anchor + g.Heading * (back - 4f);
        }

        /// <summary>Every update: each prisoner a link behind the one ahead, the first behind the column's tail.</summary>
        private void FollowPrisoners()
        {
            foreach (Group g in _groups.Values)
            {
                if (g.Prisoners.Count == 0) continue;
                Vec2 ahead = Tail(g);
                float pace = Math.Max(1.2f, g.Speed * 1.15f + 0.3f);
                bool first = true;
                foreach (Man m in g.Prisoners)
                {
                    if (!m.Agent.IsActive()) continue;
                    WalkBehind(m, ahead, pace, first ? 0.5f : Link);
                    ahead = m.Agent.Position.AsVec2;
                    first = false;
                }
            }
        }

        /// <summary>Keeps a prisoner <paramref name="gap"/> metres behind a point (the one ahead of him): at the party's
        /// pace, hurried when he falls behind, caught up unseen when far behind.</summary>
        private void WalkBehind(Man m, Vec2 ahead, float pace, float gap = Link)
        {
            Agent a = m.Agent;
            Vec2 at = a.Position.AsVec2;
            Vec2 to = ahead - at;
            float d = to.Length;
            float behind = d - gap;
            a.SetMaximumSpeedLimit(behind > 6f ? -1f : pace, false);
            if (behind < 0.3f) return;   // close enough: he stands
            Vec2 target = ahead - to * (gap / Math.Max(d, 0.01f));
            if (behind > CatchUpDistance && _now - m.CaughtUpAt > 10f && Hidden(a.Position) && OnNavmesh(target, out Vec3 there) && Hidden(there))
            {
                a.TeleportToPosition(there);
                m.CaughtUpAt = _now;
                m.LastTarget = Vec2.Invalid;
                CatchUps++;
                return;
            }
            if (m.LastTarget.IsValid && (m.LastTarget - target).Length < 0.8f) return;
            if (!OnNavmesh(target, out Vec3 t)) return;
            m.LastTarget = target;
            WorldPosition wp = new WorldPosition(Mission.Scene, t);
            a.SetScriptedPosition(ref wp, false);
        }

        /// <summary>Dismiss / TakeMen: the party's prisoners are no longer led here. Unseen ones go now; the rest walk on
        /// in file, still chained, behind the first of them still in the world (who heads <paramref name="towards"/>; null:
        /// stands), and go once unseen. Returns how many were in view.</summary>
        private int DismissPrisoners(Group g, Vec2? towards)
        {
            int seen = 0;
            Agent lastStaying = null;
            List<Man> file = g.Prisoners.ToList();
            g.Prisoners.Clear();
            g.PendingPrisoners.Clear();
            foreach (Man m in file)
            {
                if (!m.Agent.IsActive()) { RemoveChain(m); continue; }
                if (Hidden(m.Agent.Position))
                {
                    RemoveChain(m);
                    SafeFade.Out(m.Agent, false, true, true);   // (unseen: with fade_unseen_together, rider and horse at once)
                    Fades++;
                    continue;
                }
                seen++;
                m.LastTarget = Vec2.Invalid;
                _leaving.Add(new Leaver { Party = g.Party, Man = m, Towards = towards, Since = _now, Prisoner = true, ChainedTo = lastStaying });
                lastStaying = m.Agent;
            }
            return seen;
        }

        /// <summary>A prisoner killed or knocked down: off the prison roster as killed or wounded (a hero: down to 1 hp).</summary>
        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            base.OnAgentRemoved(affectedAgent, affectorAgent, agentState, blow);
            foreach (Group g in _groups.Values)
            {
                Man m = g.Prisoners.Find(x => x.Agent == affectedAgent);
                if (m == null) continue;
                RemoveChain(m);
                g.Prisoners.Remove(m);
                BookPrisonerLoss(g.Party, m.Troop, agentState);
                return;
            }
            Leaver l = _leaving.Find(x => x.Prisoner && x.Man.Agent == affectedAgent);
            if (l == null) return;
            RemoveChain(l.Man);
            _leaving.Remove(l);
            BookPrisonerLoss(l.Party, l.Man.Troop, agentState);
        }

        private void BookPrisonerLoss(MobileParty p, CharacterObject troop, AgentState state)
        {
            if (state != AgentState.Killed && state != AgentState.Unconscious) return;   // faded: still a prisoner, unhurt
            try
            {
                if (!p.IsActive || troop == null) return;
                TroopRosterElement e = p.PrisonRoster.GetTroopRoster().FirstOrDefault(x => x.Character == troop);
                if (e.Character == null || e.Number <= 0) return;   // ransomed or freed meanwhile
                PrisonerLosses++;
                if (troop.IsHero)
                {
                    troop.HeroObject.HitPoints = Math.Min(troop.HeroObject.HitPoints, 1);
                }
                else if (state == AgentState.Killed)
                {
                    p.PrisonRoster.AddToCounts(troop, -1);
                }
                else if (e.Number - e.WoundedNumber > 0)
                {
                    p.PrisonRoster.AddToCounts(troop, 0, false, 1);
                }
                Log.Info($"parties: a prisoner of {p.Name} ({troop.Name}) {(state == AgentState.Killed ? "killed" : "knocked down")}");
            }
            catch (Exception ex)
            {
                Log.Info($"parties: booking {troop?.Name}'s fall as {p.Name}'s prisoner failed: {ex.Message}");
            }
        }

        // ------------------------------------------------------------------ the chains

        /// <summary>Every frame: each prisoner's chain from his collar to the collar of the one ahead.</summary>
        private void UpdateChains()
        {
            ChainsShown = 0;
            if (_chainsOff) return;
            foreach (Group g in _groups.Values)
            {
                Agent ahead = null;
                foreach (Man m in g.Prisoners)
                {
                    if (!m.Agent.IsActive()) continue;
                    PlaceChain(m, ahead);
                    ahead = m.Agent;
                }
            }
            foreach (Leaver l in _leaving)
            {
                if (l.Prisoner) PlaceChain(l.Man, l.ChainedTo);
            }
        }

        private static Vec3 Collar(Agent a)
        {
            Vec2 f = a.LookDirection.AsVec2;
            f = f.LengthSquared > 0.01f ? f.Normalized() : Vec2.Zero;
            return a.GetEyeGlobalPosition() + new Vec3(f.x * 0.06f, f.y * 0.06f, -0.2f);
        }

        private void PlaceChain(Man m, Agent ahead)
        {
            Agent a = m.Agent;
            bool near = _camKnown && a.IsActive() && (a.Position - _camPos).LengthSquared < ChainDraw * ChainDraw;
            if (!near || ahead == null || !ahead.IsActive())
            {
                ShowChain(m, false);
                return;
            }
            Vec3 p = Collar(a), q = Collar(ahead);
            float len = (q - p).Length;
            if (len > 4f)
            {
                ShowChain(m, false);   // pulled apart (a catch-up, a gap closing): no chain drawn across it
                return;
            }
            try
            {
                if (m.ChainA == null)
                {
                    m.ChainA = NewLink();
                    m.ChainB = NewLink();
                }
            }
            catch (Exception e)
            {
                _chainsOff = true;
                Log.Info($"parties: prisoners' chains off -- making a chain link failed: {e.GetType().Name}: {e.Message}");
                return;
            }
            Vec3 mid = (p + q) * 0.5f - new Vec3(0f, 0f, 0.08f + 0.1f * len);   // it sags between them
            Segment(m.ChainA, p, mid);
            Segment(m.ChainB, mid, q);
            ShowChain(m, true);
            ChainsShown++;
        }

        private static void ShowChain(Man m, bool show)
        {
            if (m.ChainShown == show || m.ChainA == null) return;
            m.ChainShown = show;
            m.ChainA.SetVisibilityExcludeParents(show);
            m.ChainB.SetVisibilityExcludeParents(show);
        }

        private static void RemoveChain(Man m)
        {
            GameEntity a = m.ChainA, b = m.ChainB;
            m.ChainA = m.ChainB = null;
            m.ChainShown = false;
            if (a == null || Mission.Current == null || Mission.Current.IsMissionEnding) return;   // (the scene takes them with it)
            try
            {
                a.Remove(0);
                b?.Remove(0);
            }
            catch (Exception e)
            {
                Log.Info($"parties: removing a prisoner's chain failed: {e.Message}");
            }
        }

        /// <summary>A link from p to q: the unit box stretched along its forward axis.</summary>
        private static void Segment(GameEntity e, Vec3 p, Vec3 q)
        {
            Vec3 d = q - p;
            float len = d.Length;
            if (len < 0.02f) return;
            Vec3 f = d * (1f / len);
            Vec3 s = Vec3.CrossProduct(f, new Vec3(0f, 0f, 1f));
            s = s.LengthSquared < 1e-4f ? new Vec3(1f, 0f, 0f) : s.NormalizedCopy();
            Vec3 u = Vec3.CrossProduct(s, f);
            e.SetGlobalFrame(new MatrixFrame(new Mat3(s, f * len, u), p));
        }

        /// <summary>A dark iron box 3.6 cm thick and 1 m long (local y 0..1), hidden until placed.</summary>
        private GameEntity NewLink()
        {
            if (_chainMaterial == null) _chainMaterial = Material.GetDefaultMaterial().CreateCopy();
            Mesh mesh = Mesh.CreateMesh(true);
            UIntPtr lk = mesh.LockEditDataWrite();
            const float h = 0.018f;
            var c = new[] { new Vec3(-h, 0f, -h), new Vec3(h, 0f, -h), new Vec3(h, 0f, h), new Vec3(-h, 0f, h) };
            for (int k = 0; k < 4; k++)
            {
                Vec3 c0 = c[k], c1 = c[(k + 1) % 4];
                Vec3 n = ((c0 + c1) * 0.5f).NormalizedCopy();
                int a0 = mesh.AddFaceCorner(c0, n, new Vec2(0f, 0f), uint.MaxValue, lk);
                int a1 = mesh.AddFaceCorner(c1, n, new Vec2(1f, 0f), uint.MaxValue, lk);
                int b1 = mesh.AddFaceCorner(new Vec3(c1.x, 1f, c1.z), n, new Vec2(1f, 1f), uint.MaxValue, lk);
                int b0 = mesh.AddFaceCorner(new Vec3(c0.x, 1f, c0.z), n, new Vec2(0f, 1f), uint.MaxValue, lk);
                mesh.AddFace(a0, a1, b1, lk);
                mesh.AddFace(a0, b1, b0, lk);
            }
            mesh.SetMaterial(_chainMaterial);
            mesh.Color = 0xFF2B2B2Bu;   // dark iron
            mesh.CullingMode = MBMeshCullingMode.None;
            mesh.ComputeTangents();
            mesh.RecomputeBoundingBox();
            mesh.UnlockEditDataWrite(lk);
            GameEntity e = GameEntity.CreateEmpty(Mission.Scene, false);
            e.AddMesh(mesh);
            e.SetVisibilityExcludeParents(false);
            return e;
        }
    }
}
