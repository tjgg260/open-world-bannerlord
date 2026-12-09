using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.WorldMap;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Compat
{
    /// <summary>
    /// R-147 x R-158 wave 2: hailed on the road (compat_aii_hailed; tools/design/R147_AII_WAVE2.md). When the player passes a
    /// live roadside scene (Happenings: the broken wagon, the wounded man, refugees, pilgrims, the lost child) at a walk, its
    /// person walks up and speaks first through AI Influence (Scene.ApproachPlayer), with the scene's real state as their reason.
    /// Agreeing to help runs our own consequence (mod:cwe_help_here). One hail per 4 minutes at most, never the same kind twice
    /// in a row (Compat/AiiHailRules). Without AI Influence, or with the switch off, nothing changes: walking up and Talk still
    /// opens our scripted lines. Gated on AII-2 (the stall per AI line) before it is turned on.
    /// </summary>
    public static class AiiHail
    {
        public static bool On => BattleSettings.CompatAiiHailed;

        public static int Hailed, Refused, Helped, HelpRefused;
        public static string LastSituation = "";

        private static readonly HashSet<Happenings.Live> _done = new HashSet<Happenings.Live>();
        private static float _lastAt = float.NegativeInfinity, _next;
        private static string _lastKind;
        private static Happenings.Live _live;
        private static Agent _who;
        // read by AI Influence's IsAvailable off the main thread: one string and one flag, written on the main thread
        private static volatile string _offerTo;
        private static volatile bool _canHelp;

        /// <summary>The bridge started (AiiFacts.TryStart): our action, offered only to the person hailing now.</summary>
        public static void Start(IAiiBridge b)
        {
            if (b == null || !On) return;
            try
            {
                b.RegisterAction(AiiHailRules.HelpAction, "(no parameters)",
                    "You asked the traveller for help with your trouble and they agreed: the help is given at once (the wheel mended with their hands, the wound tended, food, alms, or they take you home).",
                    speaker => speaker != null && speaker == _offerTo && _canHelp,
                    (speaker, get) => Help(speaker));
                Log.Info("aii hail: on (cwe_help_here registered)");
            }
            catch (Exception e) { Log.Info("aii hail: not registered: " + e.Message); }
        }

        /// <summary>A new mission: last mission's scenes are gone.</summary>
        public static void Reset()
        {
            _done.Clear();
            _live = null; _who = null; _offerTo = null; _canHelp = false;
            _lastAt = float.NegativeInfinity; _lastKind = null; _next = 0f;
        }

        /// <summary>Per mission tick (AiiHailLogic), main thread: twice a second.</summary>
        public static void Tick(Mission m)
        {
            if (!On || AiiFacts.Bridge == null || m == null) return;
            float now = m.CurrentTime;
            if (now < _next) return;
            _next = now + 0.5f;
            if (_live != null)
            {
                // the hailed scene: still asking? (the help given, or the scene gone: the offer goes)
                if (_live.Done || _who == null || !_who.IsActive()) { _offerTo = null; _canHelp = false; _live = null; _who = null; }
                else _canHelp = RoadsideTalk.CanHelpAii(_live);
                return;
            }
            Happenings h = Happenings.Instance;
            Happenings.Live l = h?.Current;
            Agent me = m.MainAgent;
            if (l == null || me == null || l.Done || _done.Contains(l)) return;
            string kind = l.Kind.ToString();
            if (!AiiHailRules.Hails(kind)) return;
            Agent who = l.Kind == Happenings.Kind.LostChild && l.Child != null && l.Child.IsActive() ? l.Child
                        : l.People.Where(a => a != null && a.IsActive()).OrderBy(a => (a.Position - me.Position).LengthSquared).FirstOrDefault();
            if (who == null) return;
            float metres = (who.Position.AsVec2 - me.Position.AsVec2).Length;
            float speed = (me.MountAgent ?? me).Velocity.AsVec2.Length;
            bool busy = AiiFacts.RequestOut || (Campaign.Current?.ConversationManager?.IsConversationInProgress ?? true)
                        || Context.OpenWorldCampaignContext.InPlayerFight || m.Mode == MissionMode.Battle || m.Mode == MissionMode.Conversation;
            if (!AiiHailRules.MayHail(kind, metres, speed, now - _lastAt, _lastKind, busy)) return;

            _done.Add(l);
            string situation = AiiHailRules.Situation(SceneOf(l, who));
            string id = AiiRules.ResidentPrefix + who.Index;
            AiiFacts.Missed();   // (his notes rebuilt before AI Influence's first request)
            bool ok = AiiFacts.Bridge.Approach(id, situation);
            LastSituation = situation;
            if (!ok) { Refused++; Log.Info($"aii hail: {kind}: AI Influence refused the approach of {who.Name} ({id}); our scripted talk stays"); return; }
            Hailed++;
            _lastAt = now; _lastKind = kind;
            _live = l; _who = who; _offerTo = id; _canHelp = RoadsideTalk.CanHelpAii(l);
            Log.Info($"aii hail: {kind}: {who.Name} ({id}) waves the player down, {metres:F0} m off: \"{situation}\"");
        }

        private static AiiHailRules.SceneIn SceneOf(Happenings.Live l, Agent who)
        {
            Vec2 at = who.Position.AsVec2;
            Place near = WorldPlaces.RegionOf(at);
            string nearName = near?.Settlement?.Name?.ToString();
            float d = near != null ? (at - near.Centre).Length : 0f;
            string compass = near != null ? AiiRules.CompassOf(at.x - near.Centre.x, at.y - near.Centre.y) : null;
            return new AiiHailRules.SceneIn
            {
                Kind = l.Kind.ToString(),
                Where = AiiHailRules.Where(nearName, d, compass),
                Village = l.Village?.Settlement?.Name?.ToString(),
                Goal = l.Goal?.Name?.ToString(),
                Home = l.Home?.Name?.ToString(),
                Near = l.Near?.Name?.ToString(),
                Winner = l.Battle?.Winner,
                Loser = l.Battle?.Loser,
            };
        }

        /// <summary>mod:cwe_help_here (main thread, when the line is delivered): our own consequence, once.</summary>
        private static void Help(string speaker)
        {
            try
            {
                if (speaker == null || speaker != _offerTo || _live == null) { HelpRefused++; return; }
                bool given = RoadsideTalk.HelpFromAii(_live, _who);
                _offerTo = null; _canHelp = false;
                if (!given) { HelpRefused++; Log.Info($"aii hail: {_live.Kind}: the help could not be given now"); return; }
                Helped++;
                Log.Info($"aii hail: {_live.Kind}: the player helps ({_live.Choice})");
            }
            catch (Exception e) { HelpRefused++; Log.Info($"aii hail: help failed: {e.GetType().Name}: {e.Message}"); }
        }
    }

    /// <summary>compat_aii_hailed's tick (added with the bridge, beside AiiFactsLogic).</summary>
    public sealed class AiiHailLogic : MissionLogic
    {
        public override void AfterStart() => AiiHail.Reset();
        public override void OnMissionTick(float dt) => AiiHail.Tick(Mission);
    }
}
