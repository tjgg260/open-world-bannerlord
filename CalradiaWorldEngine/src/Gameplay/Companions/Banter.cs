using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Companions
{
    /// <summary>
    /// Companions banter on the march (tools/design/WISHLIST_SOCIETY_WAR.md 5). A companion walking near the player (the
    /// escort column, PartyPresence) remarks on what happens -- dusk and dawn, rain and snow, coming into his home
    /// country, a town in sight, low food, the wounded, the last fight, a raid or an execution, a long silence -- as an
    /// unvoiced subtitle (decisions 1 and 2: subtitles, unvoiced): the native quick-information line with the speaker's
    /// portrait, "Name: '...'", his head turned to whom he speaks to. Two companions of opposed character sometimes trade
    /// lines instead (an exchange); walking up to one of them is the native talk.
    /// One speaker at a time, cooldowns per companion and for the column (banter: 1 rare, 2 normal, 0 off), lines
    /// checked against the situation when shown, and the last lines not repeated.
    /// </summary>
    public class Banter : MissionLogic
    {
        private const float Reach = 35f, Tick = 2f;

        private sealed class Pending
        {
            public BanterTrigger Trigger;
            public Hero Speaker;
            public float At;
            public string Town, Region, Who;
        }

        private sealed class Spoken
        {
            public Agent Agent;
            public Agent Listener;
            public Hero Hero;
            public string Text;
            public float At;
        }

        private readonly List<Pending> _pending = new List<Pending>();
        private readonly Queue<Spoken> _script = new Queue<Spoken>();
        private readonly Dictionary<Hero, float> _heroNext = new Dictionary<Hero, float>();
        private readonly Dictionary<string, CampaignTime> _once = new Dictionary<string, CampaignTime>();
        private readonly LinkedList<string> _recent = new LinkedList<string>();
        private readonly List<(Agent Agent, float Until)> _looking = new List<(Agent, float)>();
        private float _timer, _next, _lastLine;
        private bool? _dark;
        private MapWeatherModel.WeatherEvent? _weather;
        private string _regionCulture;
        private bool _hooked;

        public static Banter Instance => Mission.Current?.GetMissionBehavior<Banter>();
        public int Lines { get; private set; }
        public int ExchangesPlayed { get; private set; }
        public string LastLine { get; private set; }
        public Hero LastSpeaker { get; private set; }
        public BanterTrigger? LastTrigger { get; private set; }

        private static float GlobalGap => BattleSettings.Banter >= 2 ? 150f : 420f;
        private static float HeroGap => BattleSettings.Banter >= 2 ? 360f : 900f;
        private static float SilenceAfter => BattleSettings.Banter >= 2 ? 600f : 1500f;

        public override void AfterStart()
        {
            _lastLine = Mission.CurrentTime;
            _next = Mission.CurrentTime + 60f;   // the world settles first
            if (_hooked) return;
            _hooked = true;
            Deeds.Done += OnDeed;
            Deeds.Noted += OnNoted;
        }

        /// <summary>alive_roadside_banter: after a kindness or a misdeed on the road.</summary>
        private void OnNoted(Deed d)
        {
            if (!BattleSettings.AliveRoadsideBanter) return;
            if (d.Kind == DeedKind.Helped || d.Kind == DeedKind.Job) Queue(BanterTrigger.Helped, null, who: d.Who, delay: 8f);
            else if (d.Kind == DeedKind.Crime) Queue(BanterTrigger.Misdeed, null, who: d.Who, delay: 8f);
        }

        protected override void OnEndMission()
        {
            if (_hooked) { Deeds.Done -= OnDeed; Deeds.Noted -= OnNoted; }
            _hooked = false;
        }

        private void OnDeed(Deed d)
        {
            BanterTrigger t = d.Kind == DeedKind.Victory ? BanterTrigger.Victory : d.Kind == DeedKind.Defeat ? BanterTrigger.Defeat
                : d.Kind == DeedKind.Raid ? BanterTrigger.Raid : BanterTrigger.Execution;
            Queue(t, null, who: d.Who, delay: 15f);
        }

        /// <summary>The player's companions walking near him (hero agents of the escort column).</summary>
        public List<Agent> NearCompanions()
        {
            Agent me = Mission.MainAgent;
            var list = new List<Agent>();
            Party.PartyPresence presence = Party.PartyPresence.Instance;
            if (me == null || presence == null) return list;
            foreach (Agent a in presence.PlayerMen)
            {
                if (a == me || !a.IsActive() || !(a.Character is CharacterObject c) || !c.IsHero || c.HeroObject == null || c.HeroObject == Hero.MainHero) continue;
                if ((a.Position - me.Position).LengthSquared <= Reach * Reach) list.Add(a);
            }
            return list;
        }

        private bool Quiet()
        {
            Mission m = Mission;
            if (BattleSettings.Banter <= 0 || m.MainAgent == null || !m.MainAgent.IsActive() || Campaign.Current == null) return true;
            if (m.Mode == MissionMode.Battle || m.Mode == MissionMode.Conversation || m.Mode == MissionMode.Barter || m.Mode == MissionMode.Deployment) return true;
            if (Campaign.Current.ConversationManager.IsConversationInProgress || Campaign.Current.CurrentMenuContext != null) return true;
            if (MobileParty.MainParty.MapEvent != null || Settlement.CurrentSettlement != null || Interiors.Interiors.IsInside) return true;
            return false;
        }

        public override void OnMissionTick(float dt)
        {
            PlayScript();
            for (int i = _looking.Count - 1; i >= 0; i--)
            {
                if (Mission.CurrentTime < _looking[i].Until) continue;
                if (_looking[i].Agent.IsActive()) _looking[i].Agent.SetLookAgent(null);
                _looking.RemoveAt(i);
            }
            if ((_timer -= dt) > 0f) return;
            _timer = Tick;
            if (Quiet())
            {
                _lastLine = Math.Max(_lastLine, Mission.CurrentTime - SilenceAfter * 0.5f);   // a talk or a town is not a silence
                return;
            }
            Watch();
            if (_script.Count > 0 || Mission.CurrentTime < _next) return;
            // A deed waiting for its moment (a fight's remark comes 15 s after it) holds back lesser remarks: the weather
            // was remarked on first and the column fell quiet before the victory came up (integration run 2026-10-18).
            int held = _pending.Where(x => x.At > Mission.CurrentTime).Select(x => Rank(x.Trigger)).DefaultIfEmpty(int.MaxValue).Min();
            Pending p = _pending.Where(x => x.At <= Mission.CurrentTime && Rank(x.Trigger) <= held).OrderBy(x => Rank(x.Trigger)).FirstOrDefault();
            if (p == null && held < int.MaxValue) return;
            if (p == null && Mission.CurrentTime - _lastLine > SilenceAfter) p = new Pending { Trigger = BanterTrigger.Silence };
            if (p == null) return;
            _pending.Remove(p);
            if (!Exchange(p.Trigger, false, p)) Say(p.Trigger, false, p.Speaker, p);
        }

        /// <summary>Deeds and the land first, the weather and the hour after, silence last.</summary>
        private static int Rank(BanterTrigger t) =>
            t == BanterTrigger.Victory || t == BanterTrigger.Defeat || t == BanterTrigger.Raid || t == BanterTrigger.Execution ? 0
            : t == BanterTrigger.HomeRegion || t == BanterTrigger.NearTown ? 1 : t == BanterTrigger.Silence ? 3 : 2;

        /// <summary>The situations, polled: each comes up once per change (the hour, the weather, the land) or a day.</summary>
        private void Watch()
        {
            bool dark = World.WorldClock.Now().Dark;
            if (_dark.HasValue && dark != _dark.Value) Queue(dark ? BanterTrigger.Dusk : BanterTrigger.Dawn, null);
            _dark = dark;
            Vec2 at = MobileParty.MainParty.Position.ToVec2();
            try
            {
                MapWeatherModel.WeatherEvent w = Campaign.Current.Models.MapWeatherModel.GetWeatherEventInPosition(at);
                if (_weather.HasValue && w != _weather.Value)
                {
                    if (w == MapWeatherModel.WeatherEvent.LightRain || w == MapWeatherModel.WeatherEvent.HeavyRain || w == MapWeatherModel.WeatherEvent.Storm) Queue(BanterTrigger.Rain, null);
                    else if (w == MapWeatherModel.WeatherEvent.Snowy || w == MapWeatherModel.WeatherEvent.Blizzard) Queue(BanterTrigger.Snow, null);
                }
                _weather = w;
            }
            catch (Exception)
            {
                _weather = MapWeatherModel.WeatherEvent.Clear;
            }
            Settlement near = Settlement.All.Where(s => s.IsFortification).OrderBy(s => (s.Position.ToVec2() - at).LengthSquared).FirstOrDefault();
            if (near != null)
            {
                float d = (near.Position.ToVec2() - at).Length;
                string culture = d < 25f ? near.Culture?.StringId : null;
                if (culture != null && culture != _regionCulture)
                {
                    if (_regionCulture != null)
                    {
                        Agent home = NearCompanions().FirstOrDefault(a => ((CharacterObject)a.Character).HeroObject.Culture?.StringId == culture);
                        if (home != null && Once("home " + culture, 2f))
                            Queue(BanterTrigger.HomeRegion, ((CharacterObject)home.Character).HeroObject, region: near.Culture.Name.ToString());
                    }
                    _regionCulture = culture;
                }
                if (d < 5f && Once("town " + near.StringId, 1f)) Queue(BanterTrigger.NearTown, null, town: near.Name.ToString());
            }
            if (BattleSettings.BanterMore) WatchMore(at);
            if (MobileParty.MainParty.GetNumDaysForFoodToLast() < 2 && Once("food", 1f)) Queue(BanterTrigger.LowFood, null);
            TaleWorlds.CampaignSystem.Roster.TroopRoster r = MobileParty.MainParty.MemberRoster;
            if (r.TotalManCount > 10 && r.TotalWounded > r.TotalManCount * 0.4f && Once("wounded", 1f)) Queue(BanterTrigger.Wounded, null);
        }

        /// <summary>banter_more: a burnt village near, a battlefield of the last days, fog, deep mud.</summary>
        private void WatchMore(Vec2 at)
        {
            try
            {
                Settlement burnt = Settlement.All.Where(s => s.IsVillage && s.Village != null && s.Village.VillageState != Village.VillageStates.Normal && (s.Position.ToVec2() - at).Length < 6f)
                    .OrderBy(s => (s.Position.ToVec2() - at).LengthSquared).FirstOrDefault();
                if (burnt != null && Once("burnt " + burnt.StringId, 3f)) Queue(BanterTrigger.BurntVillage, null, town: burnt.Name.ToString());
                Alive.HappeningsBehavior hb = Alive.HappeningsBehavior.Instance;
                Alive.HappeningsBehavior.Battle fought = hb != null && Mission.MainAgent != null ? hb.BattleNear(Mission.MainAgent.Position.AsVec2, 400f, 24 * 4) : null;
                // (not the player's own fight, which the victory or defeat remark has just covered)
                bool ours = fought != null && Deeds.All.Any(d => (d.Kind == DeedKind.Victory || d.Kind == DeedKind.Defeat) && Math.Abs(d.When.ToHours - fought.Hour) < 2.0);
                if (fought != null && !ours && Once("field", 1.5f)) Queue(BanterTrigger.Battlefield, null);
                if (Weather.WeatherEffects.Enabled)
                {
                    if (Weather.WeatherEffects.FogAt(at) > 0.5f && Once("fog", 1f)) Queue(BanterTrigger.Fog, null);
                    if (Weather.WeatherEffects.Mud(MobileParty.MainParty) == 2 && Once("mud", 1f)) Queue(BanterTrigger.Mud, null);
                }
            }
            catch (Exception) { }
        }

        /// <summary>True the first time a key comes up within the days given.</summary>
        private bool Once(string key, float days)
        {
            if (_once.TryGetValue(key, out CampaignTime t) && t.ElapsedDaysUntilNow < days) return false;
            _once[key] = CampaignTime.Now;
            return true;
        }

        private void Queue(BanterTrigger t, Hero speaker, string town = null, string region = null, string who = null, float delay = 0f)
        {
            if (_pending.Any(p => p.Trigger == t)) return;
            _pending.Add(new Pending { Trigger = t, Speaker = speaker, At = Mission.CurrentTime + delay, Town = town, Region = region, Who = who });
            if (_pending.Count > 6) _pending.RemoveAt(0);
        }

        /// <summary>A remark queued from outside (a roadside scene's outcome), said when the column is quiet.</summary>
        public void QueueExternal(BanterTrigger t, float delay = 6f) => Queue(t, null, delay: delay);

        /// <summary>One companion says a line for the trigger. False: nobody near (or all on cooldown unless forced).</summary>
        public bool Say(BanterTrigger t, bool force, Hero speaker = null, object context = null)
        {
            var p = context as Pending ?? new Pending { Trigger = t };
            List<Agent> near = NearCompanions();
            List<Agent> free = near.Where(a => force || !_heroNext.TryGetValue(HeroOf(a), out float n) || Mission.CurrentTime >= n).ToList();
            Agent who = speaker != null ? free.FirstOrDefault(a => HeroOf(a) == speaker) : null;
            if (who == null)
            {
                List<Agent> own = free.Where(a => BanterLines.HasOwnLine(t, HeroOf(a))).ToList();
                List<Agent> pool = own.Count > 0 && MBRandom.RandomFloat < 0.75f ? own : free;
                if (pool.Count == 0) return false;
                who = pool[MBRandom.RandomInt(pool.Count)];
            }
            Hero h = HeroOf(who);
            List<BanterLine> lines = BanterLines.For(t, h).ToList();
            List<BanterLine> fresh = lines.Where(l => !_recent.Contains(l.Text)).ToList();
            if (fresh.Count > 0) lines = fresh;
            if (lines.Count == 0) return false;
            BanterLine line = lines.FirstOrDefault(l => l.Trait != null && MBRandom.RandomFloat < 0.6f) ?? lines[MBRandom.RandomInt(lines.Count)];
            Remember(line.Text);
            _script.Enqueue(new Spoken { Agent = who, Listener = Mission.MainAgent, Hero = h, Text = Fill(line.Text, p), At = Mission.CurrentTime });
            Started(t, new[] { h });
            return true;
        }

        /// <summary>Two companions of opposed character trade an exchange for the trigger (if one fits and the dice say
        /// so, or forced). False: no pair, or no exchange for it.</summary>
        public bool Exchange(BanterTrigger t, bool force, object context = null)
        {
            var p = context as Pending ?? new Pending { Trigger = t };
            if (!force && MBRandom.RandomFloat > 0.35f) return false;
            List<Agent> near = NearCompanions().Where(a => force || !_heroNext.TryGetValue(HeroOf(a), out float n) || Mission.CurrentTime >= n).ToList();
            if (near.Count < 2) return false;
            foreach (BanterExchange x in BanterLines.Exchanges.Where(e => e.When == t).OrderBy(_ => MBRandom.RandomFloat))
            {
                var trait = Traits.Of(x.Trait);
                Agent a = near.FirstOrDefault(g => HeroOf(g).GetTraitLevel(trait) > 0);
                Agent b = a == null ? null : near.FirstOrDefault(g => g != a && HeroOf(g).GetTraitLevel(trait) <= 0);
                if (a == null && force)
                {
                    a = near[0];
                    b = near[1];
                }
                if (a == null || b == null) continue;
                for (int i = 0; i < x.Lines.Length; i++)
                {
                    Agent s = i % 2 == 0 ? a : b, l = i % 2 == 0 ? b : a;
                    _script.Enqueue(new Spoken { Agent = s, Listener = l, Hero = HeroOf(s), Text = Fill(x.Lines[i], p), At = Mission.CurrentTime + i * 4.5f });
                }
                ExchangesPlayed++;
                Started(t, new[] { HeroOf(a), HeroOf(b) });
                Log.Info($"banter: exchange ({t}, {x.Trait}) between {HeroOf(a).Name} and {HeroOf(b).Name}");
                return true;
            }
            return false;
        }

        private void Started(BanterTrigger t, IEnumerable<Hero> speakers)
        {
            foreach (Hero h in speakers) _heroNext[h] = Mission.CurrentTime + HeroGap;
            _next = Mission.CurrentTime + GlobalGap * (0.8f + 0.4f * MBRandom.RandomFloat);
            LastTrigger = t;
        }

        private void PlayScript()
        {
            while (_script.Count > 0 && _script.Peek().At <= Mission.CurrentTime)
            {
                Spoken s = _script.Dequeue();
                if (s.Agent == null || !s.Agent.IsActive()) { _script.Clear(); return; }   // he fell or left: the talk stops
                string text = $"{s.Hero.FirstName}: \"{s.Text}\"";
                MBInformationManager.AddQuickInformation(new TextObject("{=!}" + text), 1500, s.Hero.CharacterObject);
                if (s.Listener != null && s.Listener.IsActive())
                {
                    s.Agent.SetLookAgent(s.Listener);
                    _looking.Add((s.Agent, Mission.CurrentTime + 5f));
                }
                Lines++;
                LastLine = text;
                LastSpeaker = s.Hero;
                _lastLine = Mission.CurrentTime;
                Log.Info($"banter: {text}");
            }
        }

        private void Remember(string text)
        {
            _recent.AddLast(text);
            if (_recent.Count > 20) _recent.RemoveFirst();
        }

        private static Hero HeroOf(Agent a) => ((CharacterObject)a.Character).HeroObject;

        private static string Fill(string text, Pending p)
        {
            string region = p.Region ?? Settlement.All.Where(s => s.IsFortification)
                .OrderBy(s => (s.Position.ToVec2() - MobileParty.MainParty.Position.ToVec2()).LengthSquared).FirstOrDefault()?.Culture?.Name?.ToString() ?? "these";
            return text.Replace("{PLAYER}", Hero.MainHero.FirstName?.ToString() ?? "captain")
                       .Replace("{TOWN}", p.Town ?? "the town")
                       .Replace("{REGION}", region)
                       .Replace("{WHO}", p.Who ?? "them");
        }

        /// <summary>Tests: cooldowns and the queue cleared.</summary>
        public void ResetForTest()
        {
            _heroNext.Clear();
            _pending.Clear();
            _script.Clear();
            _next = 0f;
        }

        public int Queued => _script.Count;
    }
}
