using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Party
{
    /// <summary>
    /// The walk you see (battle_settings march_gait_world; R-89, tools/design/ARMY_MOVEMENT_TERRAIN.md 4.12, the world part). The
    /// campaign moves a big host slowly (1,000 men: 0.8 m/s) and its shown men used to walk at that. Here the men walk at their
    /// kind's gait (foot 1.3 m/s, riders 1.7, less on a climb), and a host the campaign moves slower than that walks and halts
    /// like a column: its head (the group's Anchor) follows the way its campaign position has come, never ahead of it and never
    /// more than 50 m behind; a halt closes the ranks up from the head and a start opens them from the head. With march_paces a
    /// quick march is shown the same way, as a fast walk with jogging spells. The rules are MarchRules (xUnit MarchRulesTests);
    /// this file only feeds them and places the men. The campaign is untouched: off, every path here stays out of the way.
    /// <para>Not for the player's own men (they move by their orders), a chase (PartyPresence.Pursuit) or a camp.</para>
    /// </summary>
    public partial class PartyPresence
    {
        /// <summary>One march's spells: a party's, or an army's (its members keep their leader's, so its blocks halt as one).</summary>
        private sealed class March
        {
            public MarchRules.Spell Spell;
            public MarchRules.Kind Kind;
            public float KindAt = -100f, SteppedAt = -100f;
            /// <summary>This update: the head's speed, what the men walk at (the gait here, or the head's speed if faster) and the
            /// campaign's speed for it.</summary>
            public float Head, Walk, Campaign;
            public bool Walking, Quick;
            public int Halts;
            public float HaltedAt;
        }

        private const float WayStep = 2f, AimAhead = 9f, GradeOver = 12f;

        private readonly Dictionary<MobileParty, March> _marches = new Dictionary<MobileParty, March>();
        private readonly List<MobileParty> _marchesGone = new List<MobileParty>();
        /// <summary>march_gait_world, read once a tick (as _columnNow), and the real seconds since the last update.</summary>
        private static bool _gaitNow;
        private float _updatedAt = -1f, _updateDt = UpdateInterval;
        /// <summary>SlotOf for a man's aim: his place this many metres further up the column (0: his place).</summary>
        private float _aimLook;
        /// <summary>march_paces, read once a tick; what the player's men may do at the party's pace (m/s; negative: as they like).</summary>
        private static bool _pacesNow;
        private float _playerMenLimit = -1f;
        /// <summary>With march_paces a man of the player's far behind is caught up out of sight only past this: walking away from
        /// a walking column leaves it behind.</summary>
        private const float PaceCatchUpDistance = 250f;

        /// <summary>Follow, for a man of the player's party (march_paces): while his formation follows the player he keeps the party's
        /// pace. The player may walk, run or ride as he likes; the column does not speed up for it. A man who has fallen behind a
        /// player who keeps the pace (or stands) may step out briskly to close up.</summary>
        private void PaceHold(Group g, Man m, bool hold)
        {
            float limit = hold ? _playerMenLimit : -1f;
            if (limit <= 0f)
            {
                if (m.PaceHeld)
                {
                    m.PaceHeld = false;
                    m.Agent.SetMaximumSpeedLimit(-1f, false);
                }
                return;
            }
            if (g.Speed <= limit * 1.15f && (m.Agent.Position.AsVec2 - g.Anchor).LengthSquared > 12f * 12f) limit = Math.Max(limit, MarchRules.BriskWalk);
            m.PaceHeld = true;
            m.Agent.SetMaximumSpeedLimit(limit, false);
        }

        // ---- tests and logs
        public static int GaitHalts { get; private set; }
        public static float GaitWorstGap { get; private set; }

        /// <summary>Tests: a shown party's march now. lead: metres its head is behind its campaign position (0 or less).</summary>
        internal bool GaitOf(MobileParty p, out float lead, out bool walking, out float head, out float campaign, out float walk, out int halts)
        {
            lead = head = campaign = walk = 0f;
            walking = false;
            halts = 0;
            if (p == null || !_groups.TryGetValue(p, out Group g) || !g.Gait || !_marches.TryGetValue(p.AttachedTo ?? p, out March m)) return false;
            lead = m.Spell.Lead;
            walking = m.Walking;
            head = m.Head;
            campaign = m.Campaign;
            walk = m.Walk;
            halts = m.Halts;
            return true;
        }

        /// <summary>UpdateGroups, for a party on the march (its Anchor, Heading and Speed are the campaign's): the head's place and speed.</summary>
        private void ApplyGait(Group g, MobileParty p)
        {
            bool on = _gaitNow && g.Chase <= 0f && g.CampNow == null && p.AttachedTo != MobileParty.MainParty;   // (the player's army keeps to the player)
            if (!on)
            {
                if (g.Gait) EndGait(g);
                return;
            }
            Vec2 at = g.Anchor;
            float nominal = g.Speed;
            // The way the campaign position has come, a point every 2 m; a jump (a test, a load, a ferry) starts it again.
            if (g.Way == null) g.Way = new List<Vec2>();
            bool fresh = !g.Gait || g.Way.Count == 0 || !g.WayAt.IsValid || (at - g.WayAt).Length > 30f;
            float advanced = fresh ? 0f : (at - g.WayAt).Length;
            if (fresh)
            {
                g.Way.Clear();
                g.Way.Add(at);
            }
            else
            {
                Vec2 last = g.Way[g.Way.Count - 1], d = at - last;
                float length = d.Length;
                if (length >= WayStep)
                {
                    d = d * (1f / length);
                    for (; length >= WayStep; length -= WayStep)
                    {
                        last += d * WayStep;
                        g.Way.Add(last);
                    }
                    int keep = (int)(MarchRules.Leash / WayStep) + 8;
                    if (g.Way.Count > keep + 16) g.Way.RemoveRange(0, g.Way.Count - keep);
                }
            }
            g.WayAt = at;
            MobileParty owner = p.AttachedTo ?? p;
            if (!_marches.TryGetValue(owner, out March m))
            {
                // (Each party in its own place in the cycle, so hosts in view do not stop in step.)
                _marches[owner] = m = new March { Spell = MarchRules.Start(StableSeed(owner.StringId)) };
            }
            if (m.SteppedAt != _now)
            {
                m.SteppedAt = _now;
                if (_now - m.KindAt > 5f)
                {
                    m.KindAt = _now;
                    m.Kind = KindOfMarch(owner);
                }
                float gait = MarchRules.Gait(m.Kind) * MarchRules.Tobler(GradeAhead(at, g.Heading));
                float campaign = fresh ? nominal : advanced / Math.Max(0.05f, _updateDt);   // (what it really moved: a paused campaign is 0, whatever its speed says)
                bool was = m.Walking;
                MarchRules.Pace pace = MarchPaces.PaceOf(owner);
                if (pace == MarchRules.Pace.Quick)
                {
                    // A quick march: no halts, a fast walk with jogging spells (riders: walk and trot), scaled to what the campaign moves it at.
                    MarchRules.PaceSpeeds(pace, m.Kind, MarchRules.FootRun, MarchRules.HorseGallop, out float lo, out float hi, out float average, out float depth);
                    float scale = nominal > 0.01f ? nominal / average : 1f;
                    m.Head = MarchRules.Step(ref m.Spell, _updateDt, campaign, lo * scale, hi * scale, depth * scale, false);
                    m.Walk = Math.Max(m.Head, lo * scale);
                    m.Walking = true;
                    m.Quick = true;
                }
                else
                {
                    m.Head = MarchRules.Step(ref m.Spell, _updateDt, campaign, 0f, gait, MarchRules.HaltDepth, nominal >= MarchRules.SpellsBelow(gait));
                    m.Walking = m.Head > 0.05f;
                    m.Walk = m.Walking ? m.Head : Math.Max(gait, Math.Min(nominal, MarchRules.BriskWalk));
                    m.Quick = false;
                }
                m.Campaign = nominal;
                if (-m.Spell.Lead > GaitWorstGap) GaitWorstGap = -m.Spell.Lead;
                if (was && !m.Walking && nominal > 0.01f && campaign > 0.01f)
                {
                    m.Halts++;
                    GaitHalts++;
                    m.HaltedAt = _now;
                    Log.Info($"gait: {owner.Name} ({owner.MemberRoster.TotalManCount} men, {m.Kind}) halts: the campaign moves it at {nominal:F2} m/s, its men walk at {gait:F2}");
                }
                else if (!was && m.Walking && m.HaltedAt > 0f && nominal > 0.01f && !m.Quick)
                {
                    Log.Info($"gait: {owner.Name} steps off after {_now - m.HaltedAt:F0} s, {-m.Spell.Lead:F0} m behind its campaign position");
                    m.HaltedAt = 0f;
                }
            }
            // (party_column: the train's stretch closes up and opens out with the ranks ahead of it.)
            g.TrainNow = ColumnOn(g) ? MarchRules.BackNow(g.Gait ? g.TrainNow : float.NaN, g.TrainAt, m.Walking, m.Head, m.Walk, _updateDt) : float.NaN;
            g.Gait = true;
            g.CampaignSpeed = nominal;
            g.Speed = m.Head;
            g.WalkPace = m.Walk;
            g.HeadWalking = m.Walking;
            g.Anchor = WayBack(g, at, -m.Spell.Lead, ref g.Heading);
        }

        private void EndGait(Group g)
        {
            g.Gait = false;
            g.TrainNow = float.NaN;
            g.Way?.Clear();
            g.WayAt = Vec2.Invalid;
            for (int i = 0; i < g.Men.Count; i++) g.Men[i].BackNow = float.NaN;
        }

        /// <summary>Marches of parties no longer shown go (once a few seconds have passed: a party at a tier's edge keeps its phase).</summary>
        private void SweepMarches()
        {
            if (_marches.Count == 0) return;
            _marchesGone.Clear();
            foreach (KeyValuePair<MobileParty, March> kv in _marches)
                if (_now - kv.Value.SteppedAt > 10f) _marchesGone.Add(kv.Key);
            for (int i = 0; i < _marchesGone.Count; i++) _marches.Remove(_marchesGone[i]);
        }

        /// <summary>A seed from a party's id that is the same in every run (string.GetHashCode is not promised to be).</summary>
        private static int StableSeed(string id)
        {
            int h = 17;
            if (id != null) for (int i = 0; i < id.Length; i++) h = unchecked(h * 31 + id[i]);
            return h;
        }

        private static MarchRules.Kind KindOfMarch(MobileParty owner)
        {
            int men = owner.MemberRoster.TotalManCount, riders = owner.Party.NumberOfMenWithHorse;
            for (int i = 0; i < owner.AttachedParties.Count; i++)
            {
                men += owner.AttachedParties[i].MemberRoster.TotalManCount;
                riders += owner.AttachedParties[i].Party.NumberOfMenWithHorse;
            }
            bool camels = owner.IsCaravan && owner.Party.Culture != null && owner.Party.Culture.StringId == "aserai";
            return MarchRules.KindOf(men, riders, false, camels);
        }

        /// <summary>Rise over run of the ground ahead of the head (positive: a climb).</summary>
        private float GradeAhead(Vec2 at, Vec2 heading)
        {
            try
            {
                float here = Mission.Scene.GetTerrainHeight(at, true), ahead = Mission.Scene.GetTerrainHeight(at + heading * GradeOver, true);
                return (ahead - here) / GradeOver;
            }
            catch (Exception) { return 0f; }
        }

        /// <summary>The point back m behind at along the way it has come (straight on past the way's end), and the way's direction there.</summary>
        private static Vec2 WayBack(Group g, Vec2 at, float back, ref Vec2 heading)
        {
            if (back <= 0.01f) return at;
            Vec2 from = at;
            for (int k = g.Way.Count - 1; k >= 0; k--)
            {
                Vec2 d = from - g.Way[k];
                float length = d.Length;
                if (length < 1e-3f) continue;
                if (length >= back)
                {
                    heading = d * (1f / length);
                    return from - heading * back;
                }
                back -= length;
                from = g.Way[k];
                heading = d * (1f / length);
            }
            return from - heading * back;
        }

        /// <summary>A place's metres behind the head as SlotOf should use them: as the accordion has the man (and, for an aim, further up
        /// the column). past: metres beyond the head, for a front man's aim.</summary>
        private float PlaceBack(Group g, int i, float back, out float past)
        {
            past = 0f;
            if (g.Gait && i < g.Men.Count)
            {
                float now = g.Men[i].BackNow;
                if (!float.IsNaN(now)) back = Math.Max(back * MarchRules.HaltSpacing, Math.Min(back, now));
            }
            if (_aimLook > 0f)
            {
                back -= _aimLook;
                if (back < 0f)
                {
                    past = -back;
                    back = 0f;
                }
            }
            return back;
        }

        /// <summary>A man's place at march spacing, metres behind the head (the rank he is in, whichever lay-out is on).</summary>
        private float NominalBack(Group g, Man m, int i)
        {
            if (ColumnOn(g)) return m.Laid && m.Role != MarchRole.Scout ? m.Back : -1f;
            return (i / Width(g)) * (m.Rides ? RiderRank : FootRank);
        }

        /// <summary>Follow, with the gait on: one man of a marching party. He walks at the party's walk, keeping station on a place
        /// that moves (aiming well ahead of it, so he never arrives and stops), and stands in one that stands.</summary>
        private void GaitLeg(Group g, Man m, int i, ref int budget, out bool spent)
        {
            spent = false;
            Agent a = m.Agent;
            float back = NominalBack(g, m, i);
            bool ranked = back >= 0f;
            bool moves = g.HeadWalking;
            if (ranked)
            {
                float dt = Math.Min(3f, m.BackAt > 0f ? _now - m.BackAt : _updateDt);
                m.BackAt = _now;
                m.BackNow = MarchRules.BackNow(m.BackNow, back, g.HeadWalking, g.Speed, g.WalkPace, dt);
                moves = g.HeadWalking ? m.BackNow >= back - 0.01f : m.BackNow > back * MarchRules.HaltSpacing + 0.01f;
            }
            Vec2 slot = SlotOf(g, i);
            Vec2 at = a.Position.AsVec2, off = slot - at;
            float behind = off.Length;
            if (behind <= 8f) m.Departing = false;
            float limit;
            if (behind <= 8f) limit = MarchRules.ManLimit(g.WalkPace, MarchRules.Vary(a.Index), off.x * g.Heading.x + off.y * g.Heading.y, moves);
            else if (ColumnOn(g)) limit = ColumnLimit(m, behind, g.WalkPace);
            else limit = m.Departing ? Math.Max(3f, g.WalkPace) : -1f;
            a.SetMaximumSpeedLimit(limit, false);
            if (behind > CatchUpDistance && _now - m.CaughtUpAt > 10f && Hidden(a.Position) && OnNavmesh(slot, out Vec3 there) && Hidden(there))
            {
                a.TeleportToPosition(there);
                m.LastTarget = Vec2.Invalid;
                m.CaughtUpAt = _now;
                g.CatchUps++;
                CatchUps++;
            }
            // D170 (party_rider_hold): a rider at or past a place that stands halts where he is; steering back made the horses circle.
            if (a.HasMount && BattleSettings.PartyRiderHold && MarchRules.RiderHolds(moves, behind, -(off.x * g.Heading.x + off.y * g.Heading.y)))
            {
                a.SetMaximumSpeedLimit(0f, false);
                m.LastTarget = at;
                return;
            }
            if (moves && behind <= 8f)
            {
                // On his way to a point ahead of his place, and not yet near it: nothing to do.
                Vec2 lead = slot + g.Heading * AimAhead;
                if (m.LastTarget.IsValid && (m.LastTarget - lead).Length < 5f && (at - m.LastTarget).Length > 3f) return;
            }
            else if (!moves && behind <= 1.2f)
            {
                // In a place that stands: he stops where he is (no step back for a hand's breadth).
                if (m.LastTarget.IsValid && (m.LastTarget - at).Length < 1.5f) return;
                slot = at;
            }
            else if (m.LastTarget.IsValid && (m.LastTarget - slot).Length < (moves ? 6f : 0.75f) && (at - m.LastTarget).Length > 2f) return;
            if (budget-- <= 0)
            {
                spent = true;
                return;
            }
            Vec2 aim = slot;
            bool ahead = moves && behind <= 8f;
            if (ahead)
            {
                _aimLook = AimAhead;
                try { aim = SlotOf(g, i); }
                finally { _aimLook = 0f; }
            }
            if (!OnNavmesh(aim, out Vec3 target) && (!ahead || !OnNavmesh(slot, out target))) return;
            m.LastTarget = target.AsVec2;
            WorldPosition wp = new WorldPosition(Mission.Scene, target);
            a.SetScriptedPosition(ref wp, false);
        }
    }
}
