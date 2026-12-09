using System;
using System.Collections.Generic;
using System.Text;
using CalradiaWorldEngine.Gameplay.Context;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameComponents;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using Pace = CalradiaWorldEngine.Gameplay.Party.MarchRules.Pace;

namespace CalradiaWorldEngine.Gameplay.Party
{
    /// <summary>
    /// The paces of the march (battle_settings march_paces; R-89, tools/design/ARMY_MOVEMENT_TERRAIN.md 4.13; the user: "there
    /// should be different paces of March - walking, jogging, and really sprinting when you desperately need to catch someone,
    /// escape someone, or move urgently"). Every party walks, quick-marches or goes all-out, and pays for it. The rules are
    /// MarchRules (no game types; xUnit MarchRulesTests); this file reads the game for them and applies what they say.
    /// <list type="bullet">
    /// <item><b>Who chooses.</b> An AI party's pace follows what native has it doing (nothing here decides whom to chase or
    /// flee): engaging a party that moves away, or fleeing, is a quick march; within the pursuit radius (4.5 joining radii)
    /// all-out; a lord on his way to a besieged friendly settlement by day, or to his army's muster, a quick march; the rest
    /// walk. Looked at a slice of the parties twice a second on the main thread (<see cref="MarchPacesLogic"/>). The player
    /// sets his own party's with march_pace_key.</item>
    /// <item><b>The speed.</b> A postfix on DefaultPartySpeedCalculatingModel.CalculateFinalSpeed (the campaign's parallel
    /// party ticks): a party at quick march or all-out moves at the pace's metres a second times its burden (everything
    /// native's model counts but its size and riders). It reads only <see cref="_published"/>, a table the main thread
    /// swaps whole. So the campaign, native's AI and the men shown (PartyPresence) all see the one speed. Off screen alike.</item>
    /// <item><b>The cost.</b> Every game hour (<see cref="MarchPacesBehavior"/>): tiredness, then stragglers (wounded: they
    /// rejoin as they heal) and lame horses (a spare mount from the baggage; with none, a rider falls out). All-out lasts 1.5
    /// game hours on foot and 1 mounted, then the party is exhausted: it walks at 70 % for an hour, and a fight in that hour
    /// starts at morale -10 and disorganised. Saved per party, only for those that are not fresh.</item>
    /// </list>
    /// With this on, PartyPursuit (party_pursuit) stands down: its speeds are the all-out pace, with the limit it lacked.
    /// </summary>
    public static class MarchPaces
    {
        public static bool On => BattleSettings.MarchPaces;

        internal sealed class State
        {
            public Pace Pace;
            public MarchRules.Tired Tired = MarchRules.Tired.None;
            public MarchRules.Kind Kind;
            public float KindAt = -1000f;
            /// <summary>The player's party: metres the player moved this game hour (was it on the march).</summary>
            public float Moved;
        }

        /// <summary>What the speed postfix reads for a party, on the campaign's worker threads: never changed once published.</summary>
        private sealed class Entry
        {
            public Pace Pace;
            public MarchRules.Kind Kind;
            public float WalkFactor;
        }

        internal static readonly Dictionary<MobileParty, State> States = new Dictionary<MobileParty, State>();
        private static volatile Dictionary<MobileParty, Entry> _published = new Dictionary<MobileParty, Entry>();
        private static volatile float _unitsPerMetre = 2.8f, _footRun = MarchRules.FootRun, _horseRun = MarchRules.HorseGallop, _baseSpeed = 4.6f;
        private static bool _dirty;
        /// <summary>A save's states, by party id, until the parties can be looked up.</summary>
        private static Dictionary<string, string> _loaded;

        private static readonly TextObject QuickText = new TextObject("{=cwe_pace_quick}Quick march");
        private static readonly TextObject AllOutText = new TextObject("{=cwe_pace_allout}All-out");
        private static readonly TextObject TiredText = new TextObject("{=cwe_pace_tired}Tired from the march");

        // ---- tests and logs
        public static int Changes { get; private set; }
        public static int Exhaustions { get; private set; }
        public static int Stragglers { get; private set; }
        public static int LameHorses { get; private set; }
        private static int _speedFactors;
        public static int SpeedFactors => _speedFactors;
        public static string LastChange { get; private set; } = "";
        /// <summary>Pace changes are logged for parties within this many map units of the player (2 km).</summary>
        private const float LogWithin = 40f;

        /// <summary>A party's pace now (an army's attached party: its leader's). Walk with the switch off.</summary>
        internal static Pace PaceOf(MobileParty p)
        {
            if (p == null || States.Count == 0) return Pace.Walk;
            return States.TryGetValue(p.AttachedTo ?? p, out State s) ? s.Pace : Pace.Walk;
        }

        internal static MarchRules.Tired TiredOf(MobileParty p) =>
            p != null && States.TryGetValue(p.AttachedTo ?? p, out State s) ? s.Tired : MarchRules.Tired.None;

        /// <summary>R-156 4c: a relay post changes the party's blown horses for rested ones (its men stay as tired as they are).
        /// True when there were blown horses to change.</summary>
        internal static bool RestHorses(MobileParty p)
        {
            if (p == null || !States.TryGetValue(p.AttachedTo ?? p, out State s) || s.Tired.Blown <= 0f) return false;
            float walkBefore = MarchRules.WalkFactor(s.Tired);
            s.Tired.Blown = 0f;
            if (MarchRules.WalkFactor(s.Tired) != walkBefore) _dirty = true;
            return true;
        }

        /// <summary>PartyPresence: the speed a party's men run at when it is all-out (they spread out as in a chase); 0 otherwise.</summary>
        public static float ShownRun(MobileParty p, float speed) => States.Count > 0 && speed > 3.5f && PaceOf(p) == Pace.AllOut ? speed : 0f;

        /// <summary>PartyBurden: the share of his own speed the party leaves the player, at its pace (walkFactor: as it is at a walk).</summary>
        public static float PlayerBurden(MobileParty party, float walkFactor)
        {
            if (!States.TryGetValue(party, out State s)) return walkFactor;
            float f = MarchRules.BurdenAtPace(walkFactor, s.Pace, s.Kind);
            return s.Pace == Pace.Walk ? f * MarchRules.WalkFactor(s.Tired) : f;
        }

        /// <summary>PartyPresence: the most the player's men may do at the party's pace, in m/s (negative: as they like). At a walk the
        /// gait; at quick march the jog or trot of its spells; all-out no limit.</summary>
        public static float PlayerMenLimit()
        {
            MobileParty main = MobileParty.MainParty;
            if (main == null) return -1f;
            States.TryGetValue(main, out State s);
            Pace pace = s != null ? s.Pace : Pace.Walk;
            if (pace == Pace.AllOut) return -1f;
            if (s == null || _kindAt != main.MemberRoster.TotalManCount)
            {
                _kindAt = main.MemberRoster.TotalManCount;
                _playerKind = KindOf(main);
            }
            MarchRules.PaceSpeeds(pace, _playerKind, _footRun, _horseRun, out _, out float hi, out _, out _);
            return pace == Pace.Walk && s != null ? hi * MarchRules.WalkFactor(s.Tired) : hi;
        }

        private static int _kindAt = -1;
        private static MarchRules.Kind _playerKind;

        public static void Apply(Harmony h)
        {
            try
            {
                h.Patch(AccessTools.Method(typeof(DefaultPartySpeedCalculatingModel), nameof(DefaultPartySpeedCalculatingModel.CalculateFinalSpeed)),
                    postfix: new HarmonyMethod(typeof(MarchPaces), nameof(SpeedPostfix)) { priority = Priority.Low });   // (after the road's and the weather's: they are part of the burden)
                GameplayHost.Patched.Add("DefaultPartySpeedCalculatingModel.CalculateFinalSpeed (postfix, march_paces)");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add("DefaultPartySpeedCalculatingModel.CalculateFinalSpeed (march_paces)");
                Log.Info($"paces: FAILED to patch the party speed model: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>On the campaign's worker threads: no allocation, no lock, nothing written but the result.</summary>
        private static void SpeedPostfix(MobileParty mobileParty, ref ExplainedNumber __result)
        {
            Dictionary<MobileParty, Entry> table = _published;
            if (table.Count == 0 || mobileParty == null) return;
            try
            {
                if (!table.TryGetValue(mobileParty, out Entry e) || mobileParty.IsCurrentlyAtSea) return;
                float result = __result.ResultNumber, start = __result.BaseNumber;
                if (result <= 0f || start <= 0f) return;
                float factor;
                if (e.Pace == Pace.Walk) factor = e.WalkFactor;
                else
                {
                    int men = mobileParty.MemberRoster.TotalManCount, riders = mobileParty.Party.NumberOfMenWithHorse;
                    for (int i = 0; i < mobileParty.AttachedParties.Count; i++)   // (no enumerator: worker threads)
                    {
                        MobileParty q = mobileParty.AttachedParties[i];
                        men += q.MemberRoster.TotalManCount;
                        riders += q.Party.NumberOfMenWithHorse;
                    }
                    float burden = MarchRules.Burden(result, men, men > 0 ? (float)riders / men : 0f, _baseSpeed);
                    factor = MarchRules.SpeedFactor(result, MarchRules.PaceSpeed(e.Pace, e.Kind, _footRun, _horseRun) * burden, _unitsPerMetre);
                }
                if (Math.Abs(factor - 1f) < 0.005f) return;
                // (ExplainedNumber: base x (1 + the sum of factors). This adds what multiplies the result by factor.)
                __result.AddFactor((factor - 1f) * (result / start), e.Pace == Pace.Walk ? TiredText : e.Pace == Pace.Quick ? QuickText : AllOutText);
                System.Threading.Interlocked.Increment(ref _speedFactors);
            }
            catch (Exception) { }
        }

        // ------------------------------------------------------------------ state (main thread)

        internal static State StateOf(MobileParty p, bool make)
        {
            if (States.TryGetValue(p, out State s) || !make) return s;
            States[p] = s = new State { Kind = KindOf(p) };
            return s;
        }

        internal static MarchRules.Kind KindOf(MobileParty owner)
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

        internal static MarchRules.Who WhoOf(MobileParty p) =>
            p.IsLordParty ? MarchRules.Who.Lord : p.IsBandit ? MarchRules.Who.Bandit : p.IsCaravan ? MarchRules.Who.Caravan : p.IsVillager ? MarchRules.Who.Villager : MarchRules.Who.Other;

        /// <summary>Sets a party's pace. Returns whether it changed.</summary>
        internal static bool Set(MobileParty p, Pace pace, string why)
        {
            State s = StateOf(p, pace != Pace.Walk);
            if (s == null || s.Pace == pace) return false;
            if (s.Pace == Pace.AllOut) MarchRules.StopRun(ref s.Tired);
            Pace was = s.Pace;
            s.Pace = pace;
            s.Kind = KindOf(p);
            _dirty = true;
            Changes++;
            // (Logged for the parties near the player, and the player's own: 649 lines in 9 minutes for the whole map in run 20261114_234110.)
            MobileParty main = MobileParty.MainParty;
            if (p == main || main == null || (p.Position.ToVec2() - main.Position.ToVec2()).LengthSquared < LogWithin * LogWithin)
            {
                LastChange = $"{p.Name} ({p.MemberRoster.TotalManCount} men, {s.Kind}): {Name(was)} -> {Name(pace)} ({why}); tiredness {s.Tired.Level}, quick march today {s.Tired.QuickToday:F0} h";
                Log.Info("paces: " + LastChange);
            }
            return true;
        }

        internal static string Name(Pace pace) => pace == Pace.Quick ? "quick march" : pace == Pace.AllOut ? "all-out" : "walk";

        /// <summary>The table for the speed postfix, rebuilt whole when something changed; the conversions it needs.</summary>
        internal static void Publish()
        {
            _unitsPerMetre = Pacing.RealTimePacing.ReferenceSpeed / BattleSettings.PacingWalkSpeed;
            _footRun = BattleSettings.PartyPursuitFootSpeed;
            _horseRun = BattleSettings.PartyPursuitHorseSpeed;
            _baseSpeed = Campaign.Current?.Models?.PartySpeedCalculatingModel?.BaseSpeed ?? 4.6f;
            if (!_dirty) return;
            _dirty = false;
            var table = new Dictionary<MobileParty, Entry>();
            foreach (KeyValuePair<MobileParty, State> kv in States)
            {
                float walk = MarchRules.WalkFactor(kv.Value.Tired);
                if (kv.Value.Pace == Pace.Walk && walk >= 1f) continue;
                table[kv.Key] = new Entry { Pace = kv.Value.Pace, Kind = kv.Value.Kind, WalkFactor = walk };
            }
            _published = table;
        }

        internal static void MarkDirty() => _dirty = true;

        internal static void CountExhaustion() => Exhaustions++;

        /// <summary>The switch went off, or a new campaign: everyone walks, nothing is owed.</summary>
        internal static void Reset()
        {
            if (States.Count == 0 && _published.Count == 0) return;
            States.Clear();
            _published = new Dictionary<MobileParty, Entry>();
            _dirty = false;
        }

        // ------------------------------------------------------------------ the hour (MarchPacesBehavior)

        private static readonly Random Rng = new Random();

        internal static void Hour(MobileParty p)
        {
            if (!States.TryGetValue(p, out State s)) return;
            bool player = p == MobileParty.MainParty;
            bool moving = player ? s.Moved > 60f : p.IsMoving && p.CurrentSettlement == null && p.MapEvent == null;
            s.Moved = 0f;
            float walkBefore = MarchRules.WalkFactor(s.Tired);
            MarchRules.Costs costs = MarchRules.Hour(ref s.Tired, s.Pace, moving, CampaignTime.Now.GetHourOfDay == 6);
            if (costs.Stragglers > 0f || costs.Lame > 0f) Pay(p, costs.Stragglers, costs.Lame, "the quick march");
            if (s.Pace == Pace.Quick && !MarchRules.MayQuick(s.Tired, p.Morale, !player))
            {
                Set(p, Pace.Walk, s.Tired.QuickToday >= MarchRules.QuickHoursADay ? "six hours of quick march today" : "too tired to keep it up");
                if (player) Tell("Your men can keep up the quick march no longer today. The party walks.");
            }
            if (MarchRules.WalkFactor(s.Tired) != walkBefore) _dirty = true;
            if (s.Pace == Pace.Walk && s.Tired.Fresh)
            {
                States.Remove(p);
                _dirty = true;
            }
        }

        /// <summary>Stragglers and lame horses, of the party and of the parties marching attached to it.</summary>
        internal static void Pay(MobileParty owner, float stragglers, float lame, string why)
        {
            int fell = 0, horses = 0;
            PayOne(owner, stragglers, lame, ref fell, ref horses);
            for (int i = 0; i < owner.AttachedParties.Count; i++) PayOne(owner.AttachedParties[i], stragglers, lame, ref fell, ref horses);
            if (fell == 0 && horses == 0) return;
            Stragglers += fell;
            LameHorses += horses;
            Log.Info($"paces: {owner.Name}: {fell} men fall out and {horses} horses go lame on {why}");
            if (owner == MobileParty.MainParty || owner.AttachedParties.Contains(MobileParty.MainParty))
                Tell((fell > 0 ? $"{fell} of your men fall out on {why}" + (horses > 0 ? $", and {horses} horses go lame." : ".") : $"{horses} of your horses go lame on {why}."), true);
        }

        private static void PayOne(MobileParty p, float stragglers, float lame, ref int fell, ref int horses)
        {
            try
            {
                TroopRoster roster = p.MemberRoster;
                int foot = 0, riders = 0;
                for (int i = 0; i < roster.Count; i++)
                {
                    CharacterObject c = roster.GetCharacterAtIndex(i);
                    if (c == null || c.IsHero) continue;
                    int healthy = roster.GetElementNumber(i) - roster.GetElementWoundedNumber(i);
                    if (c.IsMounted) riders += healthy;
                    else foot += healthy;
                }
                int spare = p.ItemRoster != null ? p.ItemRoster.NumberOfMounts : 0;
                int out_ = MarchRules.Take(stragglers, foot, Rng.NextDouble());
                int lamed = MarchRules.Take(lame, riders + spare, Rng.NextDouble());
                fell += Wound(roster, false, out_);
                // A lame horse: a spare mount from the baggage goes first; with none left its rider falls out with it.
                int fromSpare = Math.Min(lamed, spare);
                for (int i = p.ItemRoster.Count - 1; i >= 0 && fromSpare > 0; i--)
                {
                    ItemRosterElement e = p.ItemRoster[i];
                    ItemObject item = e.EquipmentElement.Item;
                    if (item == null || !item.HasHorseComponent || !item.HorseComponent.IsMount) continue;
                    int take = Math.Min(fromSpare, e.Amount);
                    p.ItemRoster.AddToCounts(e.EquipmentElement, -take);
                    fromSpare -= take;
                    lamed -= take;
                    horses += take;
                }
                int dismounted = Wound(roster, true, Math.Min(lamed, riders));
                horses += dismounted;
            }
            catch (Exception e) { Log.Info($"paces: the march's cost for {p?.Name} failed: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>Wounds up to n healthy men (not heroes) on foot or mounted, spread over the troops by their numbers.</summary>
        private static int Wound(TroopRoster roster, bool mounted, int n)
        {
            int done = 0;
            for (int pass = 0; pass < 4 && done < n; pass++)
            {
                for (int i = 0; i < roster.Count && done < n; i++)
                {
                    CharacterObject c = roster.GetCharacterAtIndex(i);
                    if (c == null || c.IsHero || c.IsMounted != mounted) continue;
                    if (roster.GetElementNumber(i) - roster.GetElementWoundedNumber(i) <= 0) continue;
                    roster.WoundTroop(c, 1);
                    done++;
                }
            }
            return done;
        }

        /// <summary>A fight starts: a party exhausted from an all-out run begins it at morale -10 and disorganised.</summary>
        internal static void FightStarts(MapEvent e)
        {
            if (States.Count == 0 || e == null) return;
            foreach (PartyBase party in e.InvolvedParties)
            {
                MobileParty p = party?.MobileParty;
                if (p == null || !States.TryGetValue(p.AttachedTo ?? p, out State s) || !MarchRules.IsExhausted(s.Tired)) continue;
                p.RecentEventsMorale -= 10f;
                p.SetDisorganized(true);
                Log.Info($"paces: {p.Name} goes into the fight exhausted: morale -10, disorganised");
            }
        }

        internal static void Tell(string text, bool bad = false) =>
            InformationManager.DisplayMessage(bad ? new InformationMessage(text, new Color(1f, 0.55f, 0.3f)) : new InformationMessage(text));

        // ------------------------------------------------------------------ the save

        internal static string SaveText()
        {
            var sb = new StringBuilder();
            foreach (KeyValuePair<MobileParty, State> kv in States)
            {
                if (kv.Key == null || !kv.Key.IsActive || kv.Key.StringId == null) continue;
                if (kv.Value.Pace == Pace.Walk && kv.Value.Tired.Fresh) continue;
                if (sb.Length > 0) sb.Append(';');
                sb.Append(kv.Key.StringId).Append('=').Append(MarchRules.Pack(kv.Value.Pace, kv.Value.Tired));
            }
            return sb.ToString();
        }

        internal static void LoadText(string text)
        {
            Reset();
            _loaded = null;
            if (string.IsNullOrEmpty(text)) return;
            _loaded = new Dictionary<string, string>();
            foreach (string part in text.Split(';'))
            {
                int eq = part.IndexOf('=');
                if (eq > 0) _loaded[part.Substring(0, eq)] = part.Substring(eq + 1);
            }
        }

        /// <summary>The first scan after a load: the saved states find their parties.</summary>
        internal static void Resolve()
        {
            if (_loaded == null) return;
            Dictionary<string, string> loaded = _loaded;
            _loaded = null;
            int n = 0;
            foreach (MobileParty p in MobileParty.All)
            {
                if (p?.StringId == null || !loaded.TryGetValue(p.StringId, out string text)) continue;
                if (!MarchRules.Unpack(text, out Pace pace, out MarchRules.Tired tired)) continue;
                State s = StateOf(p, true);
                s.Pace = pace;
                s.Tired = tired;
                n++;
            }
            _dirty = true;
            Log.Info($"paces: {n} of {loaded.Count} saved parties' paces and tiredness restored");
        }
    }

    /// <summary>The campaign side of march_paces: the hourly cost, a fight's start, the save.</summary>
    public class MarchPacesBehavior : CampaignBehaviorBase
    {
        public override void RegisterEvents()
        {
            CampaignEvents.HourlyTickPartyEvent.AddNonSerializedListener(this, Hourly);
            CampaignEvents.MapEventStarted.AddNonSerializedListener(this, FightStarted);
        }

        private static void Hourly(MobileParty p)
        {
            if (!MarchPaces.On || p == null || MarchPaces.States.Count == 0) return;
            try { MarchPaces.Hour(p); }
            catch (Exception e) { Log.Info($"paces: the hour of {p.Name} failed: {e.GetType().Name}: {e.Message}"); }
        }

        private static void FightStarted(MapEvent e, PartyBase attacker, PartyBase defender)
        {
            if (!MarchPaces.On) return;
            try { MarchPaces.FightStarts(e); }
            catch (Exception x) { Log.Info($"paces: a fight's start failed: {x.GetType().Name}: {x.Message}"); }
        }

        public override void SyncData(IDataStore dataStore)
        {
            // In chunks: one string over 32,767 bytes saves but cannot be loaded (TollLedger).
            const int chunk = 8000;
            string text = dataStore.IsSaving && MarchPaces.On ? MarchPaces.SaveText() : "";
            int chunks = dataStore.IsSaving ? (text.Length + chunk - 1) / chunk : 0;
            dataStore.SyncData("cwe_march_paces_chunks", ref chunks);
            var sb = new StringBuilder();
            for (int i = 0; i < chunks; i++)
            {
                string part = dataStore.IsSaving ? text.Substring(i * chunk, Math.Min(chunk, text.Length - i * chunk)) : null;
                dataStore.SyncData("cwe_march_paces_" + i, ref part);
                if (dataStore.IsLoading) sb.Append(part);
            }
            if (dataStore.IsLoading) MarchPaces.LoadText(sb.ToString());
        }
    }

    /// <summary>The world side of march_paces: which AI party is at what pace (a slice of the parties twice a second), the
    /// all-out clock, and the player's key.</summary>
    public class MarchPacesLogic : MissionLogic
    {
        private const float ScanInterval = 0.5f, TownSpacing = 60f;   // (map units: 3 km)
        private const int Slice = 80;

        private float _timer;
        private int _cursor, _scans;
        private double _hoursAt = -1.0;
        private Vec2 _playerAt = Vec2.Invalid;
        private readonly List<MobileParty> _active = new List<MobileParty>();

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            if (!MarchPaces.On)
            {
                MarchPaces.Reset();
                return;
            }
            long perfStart = Perf.Start();
            try
            {
                if (Campaign.Current == null || OpenWorldCampaignContext.Current == null || MobileParty.MainParty == null) return;
                if (WorldMap.CweMapKeys.Pressed(WorldMap.CweMapKeys.MarchPace)) PlayerKey();
                if ((_timer -= dt) > 0f) return;
                _timer = ScanInterval;
                Scan();
            }
            catch (Exception e)
            {
                Log.Info($"paces: tick failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                _timer = 10f;
            }
            finally { Perf.Add(GetType().Name, perfStart); }
        }

        private void Scan()
        {
            Campaign c = Campaign.Current;
            MarchPaces.Resolve();
            double hours = CampaignTime.Now.ToHours;
            float passed = _hoursAt < 0.0 ? 0f : (float)Math.Max(0.0, Math.Min(1.0, hours - _hoursAt));
            _hoursAt = hours;
            float reach = c.Models.EncounterModel.GetEncounterJoiningRadius * PartyPursuit.RangeFactor;
            bool day = !c.IsNight;
            MobileParty main = MobileParty.MainParty;
            Agent me = Mission.MainAgent;
            // The player's party: how far it moved (its hour), and its all-out clock while the player really runs or rides hard.
            float playerSpeed = 0f;
            if (me != null && me.IsActive())
            {
                Vec2 at = me.Position.AsVec2;
                if (_playerAt.IsValid)
                {
                    float d = (at - _playerAt).Length;
                    if (d < 40f * ScanInterval * 2f)
                    {
                        playerSpeed = d / ScanInterval;
                        MarchPaces.State mine = MarchPaces.StateOf(main, false);
                        if (mine != null) mine.Moved += d;
                    }
                }
                _playerAt = at;
            }
            else _playerAt = Vec2.Invalid;

            // Those at a pace now: looked at every scan, so a chase that ends ends its run at once.
            _active.Clear();
            foreach (KeyValuePair<MobileParty, MarchPaces.State> kv in MarchPaces.States)
                if (kv.Value.Pace != Pace.Walk) _active.Add(kv.Key);
            for (int i = 0; i < _active.Count; i++)
            {
                MobileParty p = _active[i];
                MarchPaces.State s = MarchPaces.StateOf(p, false);
                if (s == null) continue;
                if (p == main)
                {
                    if (s.Pace == Pace.AllOut && playerSpeed > 2.5f && passed > 0f) RunFor(p, s, passed);
                    continue;
                }
                if (!p.IsActive)
                {
                    MarchPaces.States.Remove(p);
                    MarchPaces.MarkDirty();
                    continue;
                }
                if (s.Pace == Pace.AllOut && p.IsMoving && passed > 0f && RunFor(p, s, passed)) continue;
                Choose(p, main, me, reach, day);
            }
            // Now and then: parties the campaign has removed owe nothing more.
            if (++_scans % 240 == 0 && MarchPaces.States.Count > 0)
            {
                _active.Clear();
                foreach (KeyValuePair<MobileParty, MarchPaces.State> kv in MarchPaces.States)
                    if (!kv.Key.IsActive) _active.Add(kv.Key);
                for (int i = 0; i < _active.Count; i++) MarchPaces.States.Remove(_active[i]);
                if (_active.Count > 0) MarchPaces.MarkDirty();
            }
            // A slice of all the parties: who should step out.
            var all = MobileParty.All;
            int count = all.Count;
            for (int n = 0; n < Slice && count > 0; n++)
            {
                _cursor = (_cursor + 1) % count;
                MobileParty p = all[_cursor];
                if (p == null || p == main || MarchPaces.PaceOf(p) != Pace.Walk) continue;
                Choose(p, main, me, reach, day);
            }
            MarchPaces.Publish();
        }

        /// <summary>A stretch of all-out. Returns true when it ended in exhaustion.</summary>
        private static bool RunFor(MobileParty p, MarchPaces.State s, float gameHours)
        {
            bool spent = MarchRules.Run(ref s.Tired, gameHours, s.Kind, out bool lame);
            if (lame) MarchPaces.Pay(p, 0f, MarchRules.LameRepeatShare, "a second hard run");
            if (!spent) return false;
            MarchPaces.CountExhaustion();
            MarchPaces.Set(p, Pace.Walk, "exhausted");
            MarchPaces.MarkDirty();
            if (p == MobileParty.MainParty) MarchPaces.Tell("Your party is exhausted: men and horses are blown. It can only walk, slowly, for an hour.", true);
            return true;
        }

        /// <summary>What native has an AI party doing, and the pace the rules give it.</summary>
        private static void Choose(MobileParty p, MobileParty main, Agent me, float reach, bool day)
        {
            Pace now = MarchPaces.PaceOf(p);
            if (!p.IsActive || p.AttachedTo != null || p.IsCurrentlyAtSea || p.CurrentSettlement != null || p.MapEvent != null || !p.IsMoving || p.MemberRoster.TotalHealthyCount <= 0)
            {
                if (now != Pace.Walk) MarchPaces.Set(p, Pace.Walk, !p.IsMoving ? "it stopped" : "no longer on the march");
                return;
            }
            var s = new MarchRules.Situation { Day = day };
            string why = "its march";
            // (Its move of the moment, or its standing order: a party sent after another is after it between native's looks too.)
            bool engaging = p.ShortTermBehavior == AiBehavior.EngageParty || p.DefaultBehavior == AiBehavior.EngageParty;
            MobileParty other = p.ShortTermTargetParty ?? (p.DefaultBehavior == AiBehavior.EngageParty ? p.TargetParty : null);
            Vec2 at = p.Position.ToVec2();
            if (engaging && other != null && other.IsActive && other.MapEvent == null)
            {
                Vec2 to = other.Position.ToVec2() - at;
                float d = to.Length;
                s.InReach = d < reach;
                bool away;
                if (other == main) away = me != null && me.IsActive() && me.Velocity.AsVec2.Length > 0.7f && me.Velocity.AsVec2.DotProduct(to) > 0f;
                else away = other.IsMoving && other.Bearing.DotProduct(to) > 0f;
                // (Once it has stepped out it keeps the pace while it is still after the same party: "moving away" is only what
                // starts it. Run 20261114_234110: the pace flapped walk / quick march every few seconds as the quarry turned.)
                s.Chasing = s.InReach || ((away || now != Pace.Walk) && d < TownSpacing * 2f);
                why = s.InReach ? $"after {other.Name}, within reach" : $"after {other.Name}, who moves away";
            }
            else if (p.IsFleeing())
            {
                s.Fleeing = true;
                s.InReach = other != null && other.IsActive && (other.Position.ToVec2() - at).Length < reach;
                why = other != null ? $"fleeing {other.Name}" : "fleeing";
            }
            else if (p.IsLordParty)
            {
                if (p.DefaultBehavior == AiBehavior.DefendSettlement && p.TargetSettlement != null && p.TargetSettlement.IsUnderSiege)
                {
                    s.Relieving = true;
                    why = $"to the relief of {p.TargetSettlement.Name}";
                }
                else if (p.Army != null && p.Army.LeaderParty != null && p.Army.LeaderParty != p && (p.Army.LeaderParty.Position.ToVec2() - at).Length > TownSpacing * 2f)
                {
                    s.LateForMuster = true;
                    why = "late for its army's muster";
                }
            }
            MarchPaces.State state = MarchPaces.StateOf(p, false);
            MarchRules.Tired tired = state != null ? state.Tired : MarchRules.Tired.None;
            MarchRules.Kind kind = state != null && now != Pace.Walk ? state.Kind : MarchPaces.KindOf(p);
            Pace want = MarchRules.Choose(s, tired, p.Morale, kind, MarchPaces.WhoOf(p));
            if (want != now) MarchPaces.Set(p, want, want == Pace.Walk && (s.Chasing || s.Fleeing) ? why + ", too tired for more" : why);
        }

        /// <summary>The player's key: walk, quick march, all-out, walk.</summary>
        private void PlayerKey()
        {
            MobileParty main = MobileParty.MainParty;
            if (main.MapEvent != null || PlayerEncounter.Current != null || PlayerCaptivity.IsCaptive || main.IsCurrentlyAtSea || main.AttachedTo != null) return;
            MarchPaces.State s = MarchPaces.StateOf(main, true);
            s.Kind = MarchPaces.KindOf(main);
            Pace next = MarchRules.NextPlayerPace(s.Pace, s.Tired, s.Kind);
            string limit = "";
            if (next == s.Pace || (s.Pace == Pace.Walk && next == Pace.AllOut))
                limit = MarchRules.IsExhausted(s.Tired) ? " Your party is exhausted." : s.Tired.QuickToday >= MarchRules.QuickHoursADay ? " No more quick march today." : "";
            if (next != s.Pace) MarchPaces.Set(main, next, "your order");
            string tired = s.Tired.Level >= MarchRules.CostsFromLevel ? " Your men are tired: some will fall out." : s.Tired.Level > 0 ? " Your men are tiring." : "";
            string what = next == Pace.Quick ? $"Quick march ({MarchRules.PaceSpeed(Pace.Quick, s.Kind):F1} m/s): up to six hours a day; tiredness builds from the third."
                : next == Pace.AllOut ? $"All-out: a {(s.Kind == MarchRules.Kind.Mounted ? "gallop" : "run")} for a few minutes, then exhaustion."
                : $"The party walks ({MarchRules.Gait(s.Kind) * MarchRules.WalkFactor(s.Tired):F1} m/s).";
            MarchPaces.Tell(what + tired + limit);
            MarchPaces.Publish();
        }
    }
}
