using System;
using System.Collections.Generic;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Localization;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Companions
{
    /// <summary>
    /// R-150 deeds_spoken (tools/design/DEEDS_SPOKEN.md): what a town has heard of the player's deeds, read back.
    /// <list type="bullet">
    /// <item><see cref="Standing"/> and <see cref="Spoken"/> per settlement (the rules in <see cref="DeedStandingRules"/>), cached per
    /// settlement per campaign hour; R-148's greetings read them.</item>
    /// <item>The tavern keeper opens with the deed the town knows best (once per town per deed, kept on the fact): a cup on the house
    /// for a good name, coin first for a bad one.</item>
    /// <item>The player's prices in that town shift by up to 5 % (a postfix on the native trade price; the player's party only).</item>
    /// </list>
    /// Nothing per frame: a standing is worked out when a conversation starts or a price is asked, at most once an hour a town.
    /// </summary>
    public static class DeedsSpoken
    {
        private sealed class Entry
        {
            public double Hour = -1;
            public double Standing;
            public Knowledge.Fact Spoken;
            public bool CrimeKnown;
        }

        private static readonly Dictionary<string, Entry> Cache = new Dictionary<string, Entry>();
        private static readonly List<HeardDeed> Heard = new List<HeardDeed>(64);
        private static readonly List<Knowledge.Fact> HeardFacts = new List<Knowledge.Fact>(64);
        /// <summary>Familiarity (Society/Recognition) from which a town puts "a stranger's" deeds on the player.</summary>
        public const float KnownFaceAt = 0.3f;
        public static int Opened, CupsGiven, PricesShifted;

        /// <summary>What <paramref name="s"/> thinks of the player, -1..1 (0 when off, or nothing heard).</summary>
        public static double Standing(Settlement s) => Get(s)?.Standing ?? 0;

        /// <summary>The deed a person in <paramref name="s"/> would speak of, or null.</summary>
        public static Knowledge.Fact Spoken(Settlement s) => Get(s)?.Spoken;

        public static double Standing(string settlementId) => Standing(Settlement.Find(settlementId));
        public static Knowledge.Fact Spoken(string settlementId) => Spoken(Settlement.Find(settlementId));

        /// <summary>A crime or raid put on the player is known there.</summary>
        public static bool CrimeKnown(Settlement s) => Get(s)?.CrimeKnown ?? false;

        public static void Clear() { Cache.Clear(); Questioned.Clear(); }

        /// <summary>A deed was just made news: what each town thinks is worked out again at its next question (a fight won outside the
        /// gate is known in the tavern the same hour, not the next). Deeds are rare; the work is per town, on demand.</summary>
        internal static void Forget() => Cache.Clear();

        // ---- the gate guard (Society/Law.WatchName)

        private static readonly Dictionary<string, int> Questioned = new Dictionary<string, int>();

        /// <summary>A guard of <paramref name="s"/> has already questioned the player today.</summary>
        public static bool QuestionedToday(Settlement s) => s != null && Questioned.TryGetValue(s.StringId, out int day) && day == Today;

        public static void MarkQuestioned(Settlement s) { if (s != null) Questioned[s.StringId] = Today; }

        private static int Today => (int)CampaignTime.Now.ToDays;

        private static readonly string[] GuardLines =
        {
            "Hold there. Folk say you {WHAT}. What's your business in {TOWN}?",
            "Not so fast. You're the one who {WHAT}, aren't you? Where are you bound?",
            "Stop. Word is you {WHAT}. I'll know what you want in {TOWN} before you go a step further.",
            "You there. They say you {WHAT}. We want no trouble in {TOWN}. State your business.",
        };

        /// <summary>The questioning guard's opening: the crime or raid the town knows best, put on the player.</summary>
        public static string GuardLine(Settlement s)
        {
            string town = s?.Name?.ToString() ?? "this town";
            Knowledge.Fact f = Spoken(s);
            string what = f != null && (f.Deed == "Crime" || f.Deed == "Raid") ? What(f) : null;
            if (what == null) return $"Hold there. I've heard things about you. What's your business in {town}?";
            int v = DeedStandingRules.Variant(f.Id, DeedStandingRules.StableHash(s.StringId) ^ Today, GuardLines.Length);
            return GuardLines[v].Replace("{WHAT}", what).Replace("{TOWN}", town);
        }

        private static Entry Get(Settlement s)
        {
            if (s == null || !BattleSettings.DeedsSpoken) return null;
            Knowledge.KnowledgeBehavior k = Knowledge.KnowledgeBehavior.Instance;
            if (k == null || !Knowledge.KnowledgeBehavior.Active) return null;
            double hour = Math.Floor(CampaignTime.Now.ToHours);
            if (!Cache.TryGetValue(s.StringId, out Entry e)) Cache[s.StringId] = e = new Entry();
            if (e.Hour == hour) return e;
            e.Hour = hour;
            Work(k, s, e);
            return e;
        }

        private static void Work(Knowledge.KnowledgeBehavior k, Settlement s, Entry e)
        {
            Heard.Clear();
            HeardFacts.Clear();
            double now = CampaignTime.Now.ToHours;
            string id = s.StringId;
            IReadOnlyList<Knowledge.Fact> facts = k.Facts;
            for (int i = 0; i < facts.Count; i++)
            {
                Knowledge.Fact f = facts[i];
                if (f.Kind != Knowledge.FactKind.Deed || f.Deed == null || !f.AboutPlayer) continue;
                if (!f.Settlements.TryGetValue(id, out double heardAt)) continue;
                Heard.Add(new HeardDeed
                {
                    FactId = f.Id, Kind = f.Deed, Against = f.Against, Named = f.Named, AgeHours = now - heardAt,
                    Regional = f.Importance != Knowledge.Importance.Local, Distorted = f.Truth != Knowledge.Truth.True,
                });
                HeardFacts.Add(f);
            }
            bool recognised = Society.Recognition.Familiarity(s) >= KnownFaceAt;
            e.Standing = DeedStandingRules.Standing(Heard, Heard.Count, s.MapFaction?.StringId, recognised, out int spoken);
            e.Spoken = spoken >= 0 ? HeardFacts[spoken] : null;
            e.CrimeKnown = false;
            for (int i = 0; i < Heard.Count; i++)
                if ((Heard[i].Kind == "Crime" || Heard[i].Kind == "Raid") && DeedStandingRules.PutOnPlayer(Heard[i].Named, recognised)) { e.CrimeKnown = true; break; }
        }

        // ---- the tavern keeper

        private static readonly string[] Good =
        {
            "You're the one who {WHAT}. Word got here before you did. This one's on me.",
            "They say you {WHAT}. Sit down. The first cup is the house's.",
            "I heard you {WHAT}. If that's so, you'll not pay for your first drink here.",
            "So you're the one who {WHAT}. Folk have talked of little else. Here, drink.",
            "A carter told us you {WHAT}. Good. Have a cup, on me.",
        };

        private static readonly string[] Bad =
        {
            "I know what they say of you. That you {WHAT}. Coin on the table first, then we'll talk.",
            "Word is you {WHAT}. I want no trouble in my house.",
            "You're the one who {WHAT}, aren't you? Keep your hands where I can see them.",
            "Folk here have heard you {WHAT}. Drink if you must, and pay before you do.",
            "They say you {WHAT}. I'll serve you, but I'll be watching.",
        };

        private static Knowledge.Fact _open;
        private static bool _openGood;
        private static string _openLine;

        /// <summary>Registered with the other knowledge dialogues (OnSessionLaunched); each line checks the switch itself.</summary>
        public static void AddDialogs(CampaignGameStarter starter)
        {
            Clear();   // (a new session: no standing from another save)
            starter.AddDialogLine("cwe_deed_open", "start", "cwe_deed_reply", "{=!}{CWE_DEED_LINE}", KeeperOpens, KeeperSaid, 200);
            starter.AddPlayerLine("cwe_deed_yes", "cwe_deed_reply", "cwe_deed_ack", "{=!}Aye, that was me.", () => _openGood, Took);
            starter.AddPlayerLine("cwe_deed_no", "cwe_deed_reply", "cwe_deed_ack", "{=!}You've heard it wrong.", () => _openGood, null);
            starter.AddPlayerLine("cwe_deed_talk", "cwe_deed_reply", "cwe_deed_ack", "{=!}People say a lot of things.", () => !_openGood, null);
            starter.AddPlayerLine("cwe_deed_peace", "cwe_deed_reply", "cwe_deed_ack", "{=!}I'll pay, and I'll keep the peace.", () => !_openGood, null);
            starter.AddDialogLine("cwe_deed_acked", "cwe_deed_ack", "tavernkeeper_talk", "{=!}{CWE_DEED_ACK}", SetAck, null);
        }

        private static bool KeeperOpens()
        {
            _open = null;
            try
            {
                if (!BattleSettings.DeedsSpoken) return false;
                CharacterObject c = CharacterObject.OneToOneConversationCharacter;
                Settlement s = Settlement.CurrentSettlement;
                if (c == null || s == null || c.Occupation != Occupation.Tavernkeeper) return false;
                Knowledge.Fact f = Spoken(s);
                if (f == null || f.SaidAt != null && f.SaidAt.Contains(s.StringId)) return false;
                string what = What(f);
                if (what == null) return false;
                _openGood = DeedStandingRules.Tone(f.Deed, f.Against, s.MapFaction?.StringId) > 0;
                string[] lines = _openGood ? Good : Bad;
                string line = lines[DeedStandingRules.Variant(f.Id, DeedStandingRules.StableHash(s.StringId), lines.Length)].Replace("{WHAT}", what);
                MBTextManager.SetTextVariable("CWE_DEED_LINE", line);
                _open = f;
                _openLine = line;
                return true;
            }
            catch (Exception e)
            {
                Log.Info($"deeds spoken: the keeper's line failed: {e.GetType().Name}: {e.Message}");
                return false;
            }
        }

        /// <summary>The line was said: the town has now spoken of this deed (kept on the fact, so once per town per deed across saves).</summary>
        private static void KeeperSaid()
        {
            Knowledge.Fact f = _open;
            Settlement s = Settlement.CurrentSettlement;
            if (f == null || s == null) return;
            (f.SaidAt ?? (f.SaidAt = new List<string>())).Add(s.StringId);
            Opened++;
            Log.Info($"deeds spoken: the keeper at {s.Name} speaks of fact {f.Id} ({f.Deed}, standing {Standing(s):F2}): {_openLine}");
        }

        /// <summary>The deed without its doer ("won a fight against the looters near Sargot"): the fact's text after the actor.</summary>
        private static string What(Knowledge.Fact f)
        {
            string t = f.Text;
            if (string.IsNullOrEmpty(t)) return null;
            string actor = f.Named ? Hero.MainHero?.Name?.ToString() : "a stranger";
            if (actor != null && t.StartsWith(actor + " ", StringComparison.Ordinal)) t = t.Substring(actor.Length + 1);
            return t.TrimEnd('.');
        }

        /// <summary>"Aye, that was me." to a good word: the cup (native beer, else wine), once (the line is once per town per deed).</summary>
        private static void Took()
        {
            try
            {
                ItemObject cup = MBObjectManager.Instance.GetObject<ItemObject>("beer") ?? MBObjectManager.Instance.GetObject<ItemObject>("wine");
                if (cup == null || MobileParty.MainParty == null) return;
                MobileParty.MainParty.ItemRoster.AddToCounts(cup, 1);
                CupsGiven++;
                Log.Info($"deeds spoken: a cup of {cup.StringId} on the house (fact {_open?.Id})");
            }
            catch (Exception e) { Log.Info($"deeds spoken: the cup failed: {e.GetType().Name}: {e.Message}"); }
        }

        private static bool SetAck()
        {
            MBTextManager.SetTextVariable("CWE_DEED_ACK", _openGood ? "Then you're welcome here. What'll it be?" : "Good. What do you want?");
            return true;
        }

        // ---- prices

        internal static void ApplyPatches(Harmony h)
        {
            var target = AccessTools.Method(typeof(TaleWorlds.CampaignSystem.GameComponents.DefaultTradeItemPriceFactorModel), "GetPrice");
            if (target == null) { Log.Info("deeds spoken: DefaultTradeItemPriceFactorModel.GetPrice not found; prices untouched"); return; }
            try { h.Patch(target, postfix: new HarmonyMethod(typeof(DeedsSpoken), nameof(PricePostfix))); }
            catch (Exception e) { Log.Info("deeds spoken: patching GetPrice failed: " + e.Message); }
        }

        private static void PricePostfix(MobileParty clientParty, PartyBase merchant, bool isSelling, ref int __result)
        {
            if (clientParty == null || clientParty != MobileParty.MainParty || __result <= 1 || !BattleSettings.DeedsSpoken) return;
            Settlement s = merchant?.Settlement;
            if (s == null) return;
            double standing = Standing(s);
            if (standing == 0) return;
            int n = DeedStandingRules.ShiftedPrice(__result, standing, !isSelling);
            if (n != __result) { __result = n; PricesShifted++; }
        }
    }
}
