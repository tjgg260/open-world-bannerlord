using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CalradiaWorldEngine.Gameplay.Interaction;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.KingdomClan
{
    /// <summary>
    /// Offers brought in person (physical first; not yet smoke-tested, behind <see cref="KingdomBuild"/> and
    /// battle_settings phase4_couriers). A notice whose native data is an offer -- mercenary or vassal service, a
    /// marriage, peace, an army's call -- sends a messenger of the sender's culture: he appears out of sight about
    /// <see cref="SpawnMetres"/> away (PartyPresence.Hidden), walks up to the player and waits. "Hear the messenger"
    /// (<see cref="CourierHandler"/>) runs the notice exactly as clicking it on the panel would (its pop-up, the
    /// kingdom screen...). If the notice goes away first (answered on the panel, expired) he turns back; he leaves
    /// out of sight after he has spoken. Indoors, in a settlement visit's streets or while anything else is going on,
    /// he waits until the player is back out and the world is quiet. One messenger at a time; the rest queue.
    /// <para>realm_tidings (parity phase 5): the offers reach the player where they stand, in time. A kingdom's vote gets a messenger too (native
    /// lets a vote the player never sees resolve without them after two days, 94 real minutes). He comes into a settlement's streets; indoors he is
    /// at the door after <see cref="IndoorsSeconds"/>; he keeps up with a rider out of sight; if he hasn't reached the player in
    /// <see cref="CatchSeconds"/> he calls out, and either way "Later" sends him again after <see cref="LaterSeconds"/>, twice at most, with the notice
    /// on the panel all along. A vassal offer, whose native click only clears the notice, says who to seek and where they were last heard of.</para>
    /// </summary>
    public sealed class Couriers
    {
        public const float SpawnMetres = 70f, ArriveMetres = 3.5f, GiveUpSeconds = 180f;

        /// <summary>realm_tidings' waits (tests shorten them).</summary>
        public static float IndoorsSeconds = 60f, CatchSeconds = 120f, LaterSeconds = 600f;
        private const int LaterTimes = 2;
        private const float CatchUpMetres = 90f, CatchUpEvery = 8f;

        private sealed class Again
        {
            public object Item;
            public float At;
        }

        private readonly List<Again> _later = new List<Again>();
        private readonly Dictionary<object, int> _putOff = new Dictionary<object, int>();
        private float _indoorsFor, _caughtUpAt;

        /// <summary>Tests: the calls made without a messenger at hand (at a door, calling after a rider).</summary>
        public int Calls { get; private set; }
        public int CatchUps { get; private set; }
        public string LastCall { get; private set; } = "";

        /// <summary>Native notice data types brought in person: the offers among MapNotificationVM's item types (v1.5.5,
        /// PopulateTypeDictionary), matched by exact type name.</summary>
        private static readonly HashSet<string> Offers = new HashSet<string>
        {
            "MercenaryOfferMapNotification", "VassalOfferMapNotification", "MarriageOfferMapNotification", "PeaceOfferMapNotification",
            "ArmyCreationMapNotification", "AllianceOfferMapNotification", "AcceptCallToWarOfferMapNotification",
            "ProposeCallToWarOfferMapNotification", "RansomOfferMapNotification",
        };

        public sealed class Courier
        {
            public object Item;
            public Agent Agent;
            public float Age;
            public bool Spoken, Leaving, Called;
            public string Sender;
        }

        private readonly Queue<object> _waiting = new Queue<object>();
        private bool _subscribed;
        private float _retryAt;

        public Courier Active { get; private set; }
        public int Sent { get; private set; }
        public int Heard { get; private set; }
        public int Recalled { get; private set; }

        public static Couriers Instance => KingdomWorld.Instance?.Couriers;

        /// <summary>Tests: bring this notice item in person now (whatever its type).</summary>
        internal void Send(object item) => _waiting.Enqueue(item);

        public void Tick(Mission m, float dt)
        {
            if (!_subscribed)
            {
                _subscribed = true;
                NoticeView.Arrived += OnArrived;
            }
            if (_later.Count > 0)
            {
                foreach (Again a in _later.Where(x => m.CurrentTime >= x.At).ToList())
                {
                    _later.Remove(a);
                    if (StillPosted(a.Item)) _waiting.Enqueue(a.Item);
                }
            }
            if (Active != null)
            {
                Walk(m, dt);
                return;
            }
            bool indoors = Interiors.Interiors.IsInside;
            if (!indoors) _indoorsFor = 0f;
            if (_waiting.Count == 0 || m.CurrentTime < _retryAt || !KingdomBuild.Quiet()) return;
            if (BattleSettings.RealmTidings)
            {
                if (indoors)
                {
                    if ((_indoorsFor += dt) < IndoorsSeconds) return;
                    _indoorsFor = 0f;
                    object atDoor = _waiting.Dequeue();
                    if (StillPosted(atDoor))
                    {
                        CultureObject c = SenderCulture(atDoor, out string from);
                        Call(atDoor, $"A messenger from {from} is at the door, asking for you:");
                    }
                    return;
                }
            }
            else if (indoors || MobileParty.MainParty.CurrentSettlement != null) return;
            object item = _waiting.Dequeue();
            if (!StillPosted(item)) return;
            Dispatch(m, item);
        }

        public void Clear()
        {
            if (_subscribed) NoticeView.Arrived -= OnArrived;
            _subscribed = false;
            _waiting.Clear();
            _later.Clear();
            _putOff.Clear();
            if (Active?.Agent != null && Active.Agent.IsActive()) Active.Agent.FadeOut(true, true);
            Active = null;
        }

        private void OnArrived(object item)
        {
            if (!BattleSettings.Phase4Couriers) return;
            if (Knowledge.Couriers.BroughtByRider(NoticeView.DataOf(item))) return;   // a rider brought it already (messengers=1)
            string kind = NoticeView.DataOf(item)?.GetType().Name ?? item.GetType().Name;
            string asm = NoticeView.DataOf(item)?.GetType().Assembly.GetName().Name;
            if (Offers.Contains(kind) || (BattleSettings.RealmTidings && kind == "KingdomDecisionMapNotification")) _waiting.Enqueue(item);
            else if (Compat.ModNoticeRules.Brings(kind, asm, _waiting.Count, BattleSettings.CourierModNotices)) { _waiting.Enqueue(item); Log.Info($"kingdom: a mod's notice {kind} ({asm}) goes by messenger"); }   // (mod compat workstream 2)
        }

        private static bool StillPosted(object item) => NoticeView.Current != null && NoticeView.Current.Items.Contains(item);

        private void Dispatch(Mission m, object item)
        {
            Agent me = m.MainAgent;
            CultureObject culture = SenderCulture(item, out string sender);
            CharacterObject who = culture?.BasicTroop ?? Hero.MainHero.Culture.BasicTroop;   // a placeholder: no native messenger troop
            if (!SpawnPoint(m, me, out Vec3 at))
            {
                _waiting.Enqueue(item);   // nowhere at all to come from (indoors, a tiny island): later
                _retryAt = m.CurrentTime + 2f;
                return;
            }
            Vec2 dir = (me.Position.AsVec2 - at.AsVec2).Normalized();
            var data = new AgentBuildData(who).TroopOrigin(new SimpleAgentOrigin(who)).InitialPosition(in at).InitialDirection(in dir)
                .NoHorses(true).CivilianEquipment(true).Controller(AgentControllerType.AI);
            Agent a = m.SpawnAgent(data);
            a.SetMortalityState(Agent.MortalityState.Invulnerable);
            Active = new Courier { Item = item, Agent = a, Sender = sender };
            Sent++;
            Log.Info($"kingdom: a messenger from {sender} comes with \"{NoticeView.Title(item)}\" ({(a.Position - me.Position).Length:F0} m out)");
            if (BattleSettings.RealmTidings) InformationManager.DisplayMessage(new InformationMessage($"A messenger from {sender} is looking for you."));
        }

        private void Walk(Mission m, float dt)
        {
            Courier c = Active;
            Agent me = m.MainAgent;
            c.Age += dt;
            if (c.Agent == null || !c.Agent.IsActive())
            {
                Active = null;
                return;
            }
            bool posted = StillPosted(c.Item);
            if (BattleSettings.RealmTidings && !c.Leaving && !c.Spoken && posted && me != null)
            {
                float apart = (c.Agent.Position.AsVec2 - me.Position.AsVec2).Length;
                // He can't outrun a rider; out of sight he keeps up, so he is there when the rider stops.
                Party.PartyPresence shown = Party.PartyPresence.Instance;
                if (apart > CatchUpMetres && m.CurrentTime - _caughtUpAt > CatchUpEvery && (shown == null || shown.Hidden(c.Agent.Position)) && SpawnPoint(m, me, out Vec3 nearer) &&
                    (shown == null || shown.Hidden(nearer)))
                {
                    _caughtUpAt = m.CurrentTime;
                    c.Agent.TeleportToPosition(nearer);
                    CatchUps++;
                }
                // Not reached in time, or the player can't stop: he calls out, once.
                if (c.Age > CatchSeconds && !c.Called && KingdomBuild.Quiet())
                {
                    c.Called = true;
                    c.Spoken = true;
                    Call(c.Item, $"A messenger from {c.Sender} calls after you:");
                }
            }
            if (!c.Leaving && (c.Spoken || !posted || c.Age > GiveUpSeconds || me == null))
            {
                c.Leaving = true;
                if (!c.Spoken) Recalled++;
                if (posted && !c.Spoken) Log.Info("kingdom: the messenger gave up waiting -- the notice stays on the panel");
                if (posted && !c.Spoken && BattleSettings.RealmTidings) PutOff(c.Item);
                if (me != null) Go(c.Agent, c.Agent.Position.AsVec2 + (c.Agent.Position.AsVec2 - me.Position.AsVec2).Normalized() * SpawnMetres * 2f);
            }
            if (c.Leaving)
            {
                Party.PartyPresence pp = Party.PartyPresence.Instance;
                if (pp == null || pp.Hidden(c.Agent.Position) || c.Age > GiveUpSeconds + 60f)
                {
                    c.Agent.FadeOut(true, true);
                    Active = null;
                }
                return;
            }
            float d = (c.Agent.Position.AsVec2 - me.Position.AsVec2).Length;
            if (d > ArriveMetres)
            {
                c.Agent.SetMaximumSpeedLimit(d > 20f ? -1f : 1.4f, false);
                Go(c.Agent, me.Position.AsVec2 + (c.Agent.Position.AsVec2 - me.Position.AsVec2).Normalized() * (ArriveMetres - 1f));
            }
            else
            {
                c.Agent.DisableScriptedMovement();
                Vec3 look = me.Position - c.Agent.Position;
                look.z = 0f;
                if (look.LengthSquared > 0.01f) c.Agent.LookDirection = look.NormalizedCopy();
            }
        }

        /// <summary>CourierHandler: the player heard him out.</summary>
        internal bool Hear(Agent a)
        {
            Courier c = Active;
            if (c == null || c.Agent != a || c.Spoken) return false;
            c.Spoken = true;
            Heard++;
            InformationManager.DisplayMessage(new InformationMessage($"A messenger from {c.Sender}: \"{NoticeView.Title(c.Item)}\""));
            return Open(c.Item);
        }

        internal bool IsCourier(Agent a) => Active != null && Active.Agent == a && !Active.Spoken && !Active.Leaving;

        /// <summary>The notice as a click runs it; a vassal offer, whose click only clears it (OnVassalOrMercenaryServiceOfferedToPlayer acts on mercenary offers),
        /// also says who to seek.</summary>
        private static bool Open(object item)
        {
            var vassal = BattleSettings.RealmTidings ? NoticeView.DataOf(item) as TaleWorlds.CampaignSystem.MapNotificationTypes.VassalOfferMapNotification : null;
            bool opened = NoticeView.Current != null && NoticeView.Current.Execute(item);
            if (opened && vassal != null) SeekTheRuler(vassal.OfferedKingdom);
            return opened;
        }

        private static void SeekTheRuler(Kingdom k)
        {
            Hero ruler = k?.Leader;
            if (ruler == null) return;
            string where = "";
            try
            {
                Vec2 at = Knowledge.LogFacts.WhereIs(ruler);
                Settlement near = at.IsValid ? Knowledge.LogFacts.Nearest(at) : null;
                if (near != null) where = $" {ruler.Name} was last heard of near {near.Name}.";
            }
            catch (Exception e)
            {
                Log.Info($"kingdom: where {ruler.Name} is not known: {e.GetType().Name}: {e.Message}");
            }
            InformationManager.ShowInquiry(new InquiryData(k.Name.ToString(), $"{ruler.Name} offers you vassalage in {k.Name}. Seek them out to swear the oath.{where}",
                true, false, GameTexts.FindText("str_ok").ToString(), "", null, null));
        }

        /// <summary>No messenger at hand (the player is indoors, or riding away): the offer is told to them, to hear now or later.</summary>
        private void Call(object item, string how)
        {
            Calls++;
            LastCall = how;
            string title = NoticeView.Title(item);
            Log.Info($"kingdom: {how} \"{title}\"");
            InformationManager.ShowInquiry(new InquiryData("A messenger", $"{how}\n\n\"{title}\"", true, true, "Hear him", "Later",
                () =>
                {
                    Heard++;
                    Open(item);
                },
                () => PutOff(item)));
        }

        /// <summary>Later: he comes again, up to <see cref="LaterTimes"/> times; the notice stays on the panel.</summary>
        private void PutOff(object item)
        {
            _putOff.TryGetValue(item, out int n);
            if (n >= LaterTimes)
            {
                Log.Info($"kingdom: \"{NoticeView.Title(item)}\" put off {n} times -- it stays on the panel");
                return;
            }
            _putOff[item] = n + 1;
            _later.Add(new Again { Item = item, At = (Mission.Current?.CurrentTime ?? 0f) + LaterSeconds });
            Log.Info($"kingdom: \"{NoticeView.Title(item)}\" put off -- he comes again in {LaterSeconds:F0} s");
        }

        /// <summary>Tests: "Later" waiting.</summary>
        internal int LaterCount => _later.Count;

        // ---------------------------------------------------------------- helpers

        /// <summary>The culture of whoever sent the notice: the first kingdom, clan or hero among the native data's
        /// properties (MercenaryOfferMapNotification.OfferedKingdom, a marriage offer's suitor...), else the nearest town's.</summary>
        private static CultureObject SenderCulture(object item, out string sender)
        {
            object data = NoticeView.DataOf(item);
            if (data != null)
            {
                foreach (PropertyInfo p in data.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    object v;
                    try { v = p.GetValue(data); } catch (Exception) { continue; }
                    switch (v)
                    {
                        case Kingdom k: sender = k.Name.ToString(); return k.Culture;
                        case Clan cl: sender = cl.Name.ToString(); return cl.Culture;
                        case Hero h when h != Hero.MainHero: sender = h.Name.ToString(); return h.Culture;
                    }
                }
            }
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            Settlement near = Settlement.All.Where(s => s.IsTown).OrderBy(s => (s.Position.ToVec2() - here).LengthSquared).FirstOrDefault();
            sender = near?.Name.ToString() ?? "afar";
            return near?.Culture;
        }

        /// <summary>A navmesh point about SpawnMetres from the player, out of the camera's sight.</summary>
        private static bool SpawnPoint(Mission m, Agent me, out Vec3 at)
        {
            // Behind the player first, then all round, then nearer (by a town's walls every straight line from the gate
            // meets stone within 40 m: the integration run's messenger waited 50 s for the player to walk away). Out of
            // sight is wanted; failing that, the farthest point found (he walks up from wherever he is).
            Party.PartyPresence pp = Party.PartyPresence.Instance;
            Vec2 back = me.LookDirection.AsVec2.LengthSquared > 0.01f ? -me.LookDirection.AsVec2.Normalized() : new Vec2(0f, -1f);
            Vec3 best = Vec3.Invalid;
            float bestD = 20f;
            foreach (float dist in new[] { SpawnMetres, SpawnMetres * 0.7f, SpawnMetres * 0.45f })
            {
                for (int k = 0; k < 16; k++)
                {
                    float ang = (k % 2 == 0 ? 1 : -1) * (k / 2) * 0.39f;
                    Vec2 dir = new Vec2(back.x * (float)Math.Cos(ang) - back.y * (float)Math.Sin(ang), back.x * (float)Math.Sin(ang) + back.y * (float)Math.Cos(ang));
                    var from = new WorldPosition(m.Scene, me.Position);
                    Vec3 p = m.Scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref from, me.Position.AsVec2 + dir * dist);
                    float got = (p.AsVec2 - me.Position.AsVec2).Length;
                    if (got < dist * 0.6f) continue;   // walls, water: too close
                    if (pp == null || pp.Hidden(p))
                    {
                        at = p;
                        return true;
                    }
                    if (got > bestD) { bestD = got; best = p; }
                }
            }
            at = best;
            return best.IsValid;
        }

        /// <summary>A walk to the point by the engine's path search (round walls and buildings). The last point of a straight
        /// line on the navmesh stopped at a town wall 13 m short of the player in a standalone run.</summary>
        private static void Go(Agent a, Vec2 point)
        {
            Scene scene = Mission.Current.Scene;
            float z = scene.GetTerrainHeight(point, true);
            Agent me = Mission.Current.MainAgent;
            if (me != null && (me.Position.AsVec2 - point).Length < 10f) z = me.Position.z;   // (by the player: their own height, a ramp or a bridge)
            var wp = new WorldPosition(scene, new Vec3(point.x, point.y, z));
            a.SetScriptedPosition(ref wp, false);
        }
    }

    /// <summary>"Hear the messenger": a courier who has reached the player (<see cref="Couriers"/>).</summary>
    public class CourierHandler : IInteractionHandler
    {
        public string Id => "courier";

        public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
        {
            verb = new TextObject("{=!}Hear the messenger");
            return KingdomBuild.On && target is Agent a && Couriers.Instance?.IsCourier(a) == true && KingdomBuild.Quiet();
        }

        public bool Interact(Agent player, IFocusable target) => target is Agent a && Couriers.Instance != null && Couriers.Instance.Hear(a);
    }
}
