using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Compat;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Knowledge
{
    /// <summary>
    /// R-160, AI Influence's letters carried (tools/design/LIVING_LETTERS.md; switch living_letters_aii; hooks: Compat.AiiLetterHooks).
    /// <list type="bullet">
    /// <item><b>Outgoing:</b> at our bearer's arrival, never before, AI Influence is handed our letter (H1): the recipient reads it,
    /// remembers it, and his AI writes a reply. The bearer waits up to LetterRules.AiiWaitHours for it; the reply (taken at H2, on
    /// whatever thread) is carried home and shown at the hand-over as AI Influence's own letter (H3). Without one, the template
    /// answer; a reply on the road home replaces it; one after the hand-over is dropped. Never two.</item>
    /// <item><b>Incoming:</b> a letter notice AI Influence posts to the player (H3) is held on an "aii_in" errand: a rider brings it
    /// in from the sender's side and it is shown when he arrives. Released at once when no rider can reach the player
    /// (LetterRules.ReleaseWhy), when he is lost, and after LetterRules.AiiHoldHours. Shown exactly once (Released).</item>
    /// <item><b>Fallback</b> (a hook not found): our template answer, and the letter goes into the recipient's AI Influence history
    /// (the bridge's AddHistoryNote). One log line.</item>
    /// </list>
    /// </summary>
    internal static partial class Couriers
    {
        public const string AiiInKind = "aii_in";
        public static int AiiAsked, AiiCarried, AiiDropped, AiiFallbacks, AiiHeld, AiiReleased;

        /// <summary>Outgoing replies need all three hooks; the hold needs only H3.</summary>
        public static bool AiiOutOn => BattleSettings.LivingLettersAii && AiiLetterHooks.Ready;

        private static readonly ConcurrentQueue<KeyValuePair<string, string>> AiiReplies = new ConcurrentQueue<KeyValuePair<string, string>>();
        /// <summary>Hero id -> when his answer was handed over (-1: not yet). Read by H2's prefix on any thread: swapped whole.</summary>
        private static volatile Dictionary<string, double> _aiiAwaiting = new Dictionary<string, double>();
        /// <summary>Answers already handed over (hero id -> hour): a later reply is dropped. In memory only.</summary>
        private static readonly Dictionary<string, double> AiiHanded = new Dictionary<string, double>();
        private static bool _aiiDirty = true;
        private static volatile float _aiiNow;   // (campaign hours, for H2's prefix off the main thread)

        /// <summary>H2's prefix (any thread): true lets AI Influence schedule its own notice.</summary>
        internal static bool AiiReplyCame(string heroId, string text)
        {
            if (heroId == null || string.IsNullOrEmpty(text)) return true;
            Dictionary<string, double> waiting = _aiiAwaiting;
            bool ours = waiting.TryGetValue(heroId, out double handedAt);
            switch (LetterRules.AiiAnswer(ours, ours && handedAt >= 0, handedAt, _aiiNow))
            {
                case LetterRules.AiiReplyFate.Carry: AiiReplies.Enqueue(new KeyValuePair<string, string>(heroId, text)); return false;
                case LetterRules.AiiReplyFate.Drop: return false;
                default: return true;
            }
        }

        /// <summary>The awaited and recently handed answers, for H2's prefix (rebuilt when they change, and each hour).</summary>
        private static void AiiRefresh(KnowledgeBehavior k, bool force)
        {
            _aiiNow = (float)CampaignTime.Now.ToHours;
            if (!_aiiDirty && !force) return;
            _aiiDirty = false;
            var map = new Dictionary<string, double>();
            double now = CampaignTime.Now.ToHours;
            foreach (KeyValuePair<string, double> kv in AiiHanded.ToList())
            {
                if (now - kv.Value > LetterRules.AiiLateHours) AiiHanded.Remove(kv.Key);
                else map[kv.Key] = kv.Value;
            }
            if (k != null)
                foreach (Errand e in k.Errands)
                    if (e.AiiAsked && e.AiiHandedAt <= 0 && e.Target != null) map[e.Target] = -1;
            _aiiAwaiting = map;
        }

        /// <summary>Each half second (Tick): replies taken at H2 go onto the errand waiting for them.</summary>
        private static void AiiDrain(KnowledgeBehavior k)
        {
            AiiRefresh(k, false);
            while (AiiReplies.TryDequeue(out KeyValuePair<string, string> r))
            {
                Errand e = k.Errands.FirstOrDefault(x => x.AiiAsked && x.AiiHandedAt <= 0 && x.Target == r.Key);
                if (e == null) { AiiDropped++; Log.Info($"aii letters: a reply from {Hero.Find(r.Key)?.Name} came after the answer was handed over; dropped (he remembers it)"); continue; }
                bool late = e.AiiReply == null && (e.Returning || e.Back > 0);
                e.AiiReply = r.Value;
                AiiCarried++;
                Log.Info($"aii letters: #{e.Id} aii reply carried from {Hero.Find(r.Key)?.Name}{(late ? " (came on the road home: replaces the template)" : "")}");
            }
        }

        /// <summary>The letter in words, as AI Influence's NPC reads it.</summary>
        private static string AiiLetterText(Errand e, Hero to)
        {
            string body;
            switch (e.Letter)
            {
                case LetterRules.Goodwill: body = "My good wishes to you. I count you a friend."; break;
                case LetterRules.News: body = "What news is there with you, and how do things stand?"; break;
                case LetterRules.Follow: body = "I ask you to join me and ride with me a while."; break;
                case LetterRules.Meet: body = $"I ask you to meet me at {Settlement.Find(e.Place ?? "")?.Name?.ToString() ?? "a place of your choosing"}."; break;
                case LetterRules.Come: body = "I ask you to come to me."; break;
                case LetterRules.Home: body = "I think of home. How does the house fare?"; break;
                default: body = "I write to you."; break;
            }
            return $"{body} (Carried by {NameOf(e)}.)";
        }

        /// <summary>At the arrival (Deliver): AI Influence is handed our letter, once. True: the bearer waits for the reply.</summary>
        private static bool AiiAsk(Errand e, Hero to, MobileParty p)
        {
            if (!BattleSettings.LivingLettersAii || e == null || to == null || e.AiiAsked || e.Undelivered) return false;
            if (!AiiOutOn || !AiiLetterHooks.Deliver(to, AiiLetterText(e, to)))
            {
                AiiFallback(e, to);
                return false;
            }
            double now = CampaignTime.Now.ToHours;
            e.AiiAsked = true;
            e.AiiAskedAt = now;
            e.Arrived = now;
            e.WaitUntil = now + LetterRules.AiiWaitHours;
            _aiiDirty = true;
            AiiAsked++;
            p.SetMoveModeHold();
            Log.Info($"aii letters: #{e.Id} {to.Name} reads our letter through AI Influence; {NameOf(e)} waits up to {LetterRules.AiiWaitHours:F0} h for the reply");
            return true;
        }

        /// <summary>No hooks: our template answer stands, and the letter goes into his AI Influence history (when the bridge is up).</summary>
        private static void AiiFallback(Errand e, Hero to)
        {
            IAiiBridge b = AiiFacts.Bridge;
            if (b == null) return;
            string note = $"[Event: received a letter from {Hero.MainHero?.Name} by {NameOf(e)}: {AiiLetterText(e, to)}]";
            bool ok = false;
            try { ok = b.AddHistoryNote(to.StringId, note); } catch (Exception) { }
            AiiFallbacks++;
            if (AiiFallbacks == 1 || !ok) Log.Info($"aii letters: hooks {AiiLetterHooks.Found}; the template answer stands and the letter went to {to.Name}'s history ({ok})");
        }

        /// <summary>Waiting at the recipient: rides home once the reply is in or the wait is over.</summary>
        private static void AiiWaitTick(KnowledgeBehavior k, Errand e, MobileParty p, double now)
        {
            if (LetterRules.AiiWait(e.AiiAsked, e.AiiReply != null, e.AiiAskedAt, now)) return;
            if (e.AiiReply == null) Log.Info($"aii letters: #{e.Id} no reply within {LetterRules.AiiWaitHours:F0} h; {NameOf(e)} rides home with the template answer");
            Homeward(e, p);
        }

        /// <summary>The answer is handed over (the talk, the nameless rider, or told unasked): the recipient's own letter is shown, once.
        /// A reply that comes after this is dropped.</summary>
        internal static void AiiHandOver(Errand e)
        {
            if (e == null || !e.AiiAsked || e.AiiHandedAt > 0) return;
            double now = CampaignTime.Now.ToHours;
            e.AiiHandedAt = now;
            if (e.Target != null) AiiHanded[e.Target] = now;
            _aiiDirty = true;
            if (e.AiiReply != null && AiiLetterHooks.Post(Hero.Find(e.Target), e.AiiReply))
                Log.Info($"aii letters: #{e.Id} {Hero.Find(e.Target)?.Name}'s own letter handed over by {NameOf(e)}");
        }

        /// <summary>The bearer is lost: a reply he carried still reaches the player (never lost), and one not yet written passes
        /// natively when it comes.</summary>
        internal static void AiiLost(Errand e)
        {
            if (e == null || !e.AiiAsked || e.AiiHandedAt > 0) return;
            _aiiDirty = true;
            if (e.AiiReply == null) { e.AiiAsked = false; return; }   // (no longer awaited: AI Influence shows it itself)
            e.AiiHandedAt = CampaignTime.Now.ToHours;
            if (e.Target != null) AiiHanded[e.Target] = e.AiiHandedAt;
            Hero from = Hero.Find(e.Target);
            if (AiiLetterHooks.Post(from, e.AiiReply)) Say($"{from?.Name}'s letter reaches you by another hand.");
        }

        // ---------------------------------------------------------------- incoming

        /// <summary>The player's circumstances: a bearer can't reach him now. Null: he can be reached.</summary>
        private static string AiiCantReach(Hero from, double heldAt, bool lost)
        {
            MobileParty main = MobileParty.MainParty;
            bool sea = false;
            try { sea = main != null && main.IsCurrentlyAtSea; } catch (Exception) { }
            MobileParty fromParty = from?.PartyBelongedTo;
            return LetterRules.ReleaseWhy(BattleSettings.LivingLettersAii && On, sea, main?.MapEvent != null, main?.SiegeEvent != null || main?.BesiegerCamp != null,
                Hero.MainHero?.IsPrisoner ?? false, fromParty != null && (fromParty == main || (fromParty.Army != null && fromParty.Army == main?.Army)), lost,
                heldAt, CampaignTime.Now.ToHours);
        }

        /// <summary>H3's prefix: a letter AI Influence posts to the player is held for a rider, if one can reach him. True: held.</summary>
        internal static bool AiiHold(Hero from, string text)
        {
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (k == null || from == null || string.IsNullOrEmpty(text) || MobileParty.MainParty == null) return false;
            string why = AiiCantReach(from, CampaignTime.Now.ToHours, false);
            if (why != null) { Log.Info($"aii letters: {from.Name}'s letter shown at once ({why})"); return false; }
            Vec2 me = MobileParty.MainParty.Position.ToVec2(), there = LogFacts.WhereIs(from);
            Vec2 at = me;
            if (there.IsValid && (there - me).Length > 1f) at = me + (there - me).Normalized() * Math.Min(Speed, (there - me).Length);   // (about a ride-hour out)
            Errand e = Send(AiiInKind, LogFacts.Nearest(at), at, from.Name.ToString(), x => { x.AiiHero = from.StringId; x.AiiText = text; x.Target = from.StringId; });
            if (e == null) { Log.Info($"aii letters: no rider for {from.Name}'s letter; shown at once"); return false; }
            AiiHeld++;
            Log.Info($"aii letters: #{e.Id} {from.Name}'s letter held; a rider brings it in");
            return true;
        }

        /// <summary>Shown now, once: AI Influence's own notice (H3, passing our hold).</summary>
        internal static void AiiRelease(Errand e, string why)
        {
            if (e == null || e.Released) return;
            e.Released = true;
            AiiReleased++;
            Hero from = Hero.Find(e.AiiHero ?? "");
            if (why == "brought by a rider") Say($"A rider brings a letter from {from?.Name}.");
            bool ok = AiiLetterHooks.Post(from, e.AiiText);
            Log.Info($"aii letters: #{e.Id} {from?.Name}'s letter released ({why}){(ok ? "" : " -- posting failed")}");
        }

        /// <summary>Hourly for a held letter: released when no rider can reach the player, when the rider is gone, or held too long.</summary>
        private static bool AiiHourly(KnowledgeBehavior k, Errand e, double now)
        {
            MobileParty p = PartyOf(e);
            if (!e.Released)
            {
                string why = AiiCantReach(Hero.Find(e.AiiHero ?? ""), e.Created, p == null);
                if (why == null) return false;   // (still riding in: the shipped rider's steering)
                AiiRelease(e, why);
            }
            k.Errands.Remove(e);
            if (p != null) Disband(p);
            return true;
        }
    }
}
