using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// The campaign side of the roadside encounters (ALIVE_WORLD.md 1.3, foundation A2's saved record): the land
    /// battles of the last days (where, who won, who lost: the wounded soldier's battle), the cooldown of each kind in
    /// each 5 km region (one a campaign day), and the outcomes of the encounters met (kind, place, day, choice) for a
    /// season. Plain string rows, so the save needs no types of ours. Registers the roadside dialogue.
    /// </summary>
    public sealed class HappeningsBehavior : CampaignBehaviorBase
    {
        public sealed class Battle
        {
            public float X, Y;          // scene metres
            public double Hour;
            public string Winner, Loser, LoserCulture, Troop;
        }

        /// <summary>A lord or notable who died lately (the roadside funeral's cause).</summary>
        public sealed class Death
        {
            public string Name, Clan, Home;
            public double Hour;
            public bool Used;
        }

        public static HappeningsBehavior Instance { get; private set; }

        private List<string> _deathRows = new List<string>();
        private List<string> _hired = new List<string>();   // "troopId|count": deserters taken into the party, who may leave again
        private readonly List<Death> _deaths = new List<Death>();
        private readonly Dictionary<string, int> _hiredCount = new Dictionary<string, int>();
        public IReadOnlyList<Death> Deaths => _deaths;

        private List<string> _battles = new List<string>();
        private List<string> _cooldowns = new List<string>();
        private List<string> _outcomes = new List<string>();
        private readonly List<Battle> _battleList = new List<Battle>();
        private readonly Dictionary<string, double> _cooldown = new Dictionary<string, double>();

        public IReadOnlyList<Battle> Battles => _battleList;
        public IReadOnlyList<string> Outcomes => _outcomes;

        public HappeningsBehavior() { Instance = this; }

        public override void RegisterEvents()
        {
            Instance = this;
            CampaignEvents.MapEventEnded.AddNonSerializedListener(this, OnMapEventEnded);
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, Trim);
            CampaignEvents.HeroKilledEvent.AddNonSerializedListener(this, OnHeroKilled);
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, DailyMore);
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, RoadsideTalk.AddDialogs);
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, Wildlife.HuntTalk.AddDialogs);   // hunt_talk (audit item 13)
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, BoardTalk.AddDialogs);   // board_talk (audit item 13)
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, TavernBrawl.AddDialogs);
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, Contests.AddDialogs);
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, TavernExtras.AddDialogs);
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, GateTraffic.AddDialogs);
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, IncidentTalk.AddDialogs);   // incidents_dialogue (D153)
        }

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public override void SyncData(IDataStore dataStore)
        {
            if (dataStore.IsSaving)
            {
                _battles = _battleList.Select(b => string.Join("|", b.X.ToString("F1", Inv), b.Y.ToString("F1", Inv), b.Hour.ToString("F2", Inv), b.Winner, b.Loser, b.LoserCulture, b.Troop)).ToList();
                _cooldowns = _cooldown.Select(kv => kv.Key + "|" + kv.Value.ToString("F2", Inv)).ToList();
            }
            dataStore.SyncData("cwe_alive_battles", ref _battles);
            dataStore.SyncData("cwe_alive_cooldowns", ref _cooldowns);
            dataStore.SyncData("cwe_alive_outcomes", ref _outcomes);
            if (dataStore.IsSaving)
            {
                _deathRows = _deaths.Select(d => string.Join("|", d.Name, d.Clan, d.Home, d.Hour.ToString("F2", Inv), d.Used ? "1" : "0")).ToList();
                _hired = _hiredCount.Where(kv => kv.Value > 0).Select(kv => kv.Key + "|" + kv.Value).ToList();
            }
            dataStore.SyncData("cwe_alive_deaths", ref _deathRows);
            dataStore.SyncData("cwe_alive_hired", ref _hired);
            if (dataStore.IsLoading)
            {
                _battles = _battles ?? new List<string>();
                _cooldowns = _cooldowns ?? new List<string>();
                _outcomes = _outcomes ?? new List<string>();
                _deathRows = _deathRows ?? new List<string>();
                _hired = _hired ?? new List<string>();
                _deaths.Clear();
                foreach (string row in _deathRows)
                {
                    string[] f = row.Split('|');
                    if (f.Length < 5 || !double.TryParse(f[3], NumberStyles.Float, Inv, out double hour)) continue;
                    _deaths.Add(new Death { Name = f[0], Clan = f[1], Home = f[2], Hour = hour, Used = f[4] == "1" });
                }
                _hiredCount.Clear();
                foreach (string row in _hired)
                {
                    int bar = row.LastIndexOf('|');
                    if (bar > 0 && int.TryParse(row.Substring(bar + 1), out int n)) _hiredCount[row.Substring(0, bar)] = n;
                }
                _battleList.Clear();
                foreach (string row in _battles)
                {
                    string[] f = row.Split('|');
                    if (f.Length < 7) continue;
                    _battleList.Add(new Battle
                    {
                        X = float.Parse(f[0], Inv), Y = float.Parse(f[1], Inv), Hour = double.Parse(f[2], Inv),
                        Winner = f[3], Loser = f[4], LoserCulture = f[5], Troop = f[6],
                    });
                }
                _cooldown.Clear();
                foreach (string row in _cooldowns)
                {
                    int bar = row.LastIndexOf('|');
                    if (bar > 0 && double.TryParse(row.Substring(bar + 1), NumberStyles.Float, Inv, out double day)) _cooldown[row.Substring(0, bar)] = day;
                }
            }
        }

        // ---------------------------------------------------------------- battles

        private void OnMapEventEnded(MapEvent e)
        {
            try
            {
                if (e == null || !(e.IsFieldBattle || e.IsHideoutBattle)) return;
                if (e.WinningSide == BattleSideEnum.None) return;
                MapEventSide won = e.GetMapEventSide(e.WinningSide), lost = e.GetMapEventSide(e.DefeatedSide);
                PartyBase loser = lost?.LeaderParty;
                if (loser == null) return;
                var culture = loser.Culture ?? loser.MapFaction?.Culture;
                CharacterObject troop = loser.MemberRoster?.GetTroopRoster().Where(t => !t.Character.IsHero).Select(t => t.Character).FirstOrDefault() ?? culture?.BasicTroop;
                Vec2 at = LivingWorld.MapToScene(e.Position.ToVec2());
                AddBattle(new Battle
                {
                    X = at.x, Y = at.y, Hour = CampaignTime.Now.ToHours,
                    Winner = (won?.LeaderParty?.Name?.ToString() ?? "?").Replace('|', ' '), Loser = loser.Name?.ToString().Replace('|', ' ') ?? "?",
                    LoserCulture = culture?.StringId ?? "", Troop = troop?.StringId ?? "",
                });
            }
            catch (Exception ex)
            {
                Log.Info($"happenings: battle not recorded: {ex.GetType().Name}: {ex.Message}");
            }
        }

        public void AddBattle(Battle b)
        {
            _battleList.Add(b);
            if (_battleList.Count > 300) _battleList.RemoveRange(0, _battleList.Count - 300);
        }

        /// <summary>The freshest battle within range of a scene point, under maxHours old.</summary>
        public Battle BattleNear(Vec2 at, float range, double maxHours)
        {
            double now = CampaignTime.Now.ToHours;
            return _battleList.Where(b => now - b.Hour <= maxHours && (new Vec2(b.X, b.Y) - at).Length <= range).OrderByDescending(b => b.Hour).FirstOrDefault();
        }

        // ---------------------------------------------------------------- cooldowns and outcomes

        public static string Region(Vec2 at) => $"{(int)Math.Floor(at.x / 5000f)}_{(int)Math.Floor(at.y / 5000f)}";

        /// <summary>Whether a kind may happen in a region today (one a campaign day a region).</summary>
        public bool Ready(string kind, Vec2 at) => !_cooldown.TryGetValue(kind + "@" + Region(at), out double day) || CampaignTime.Now.ToDays - day >= 1.0;

        public void Used(string kind, Vec2 at) => _cooldown[kind + "@" + Region(at)] = CampaignTime.Now.ToDays;

        public void Record(string kind, Vec2 at, string choice)
        {
            _outcomes.Add(string.Join("|", kind, at.x.ToString("F0", Inv), at.y.ToString("F0", Inv), CampaignTime.Now.ToDays.ToString("F1", Inv), choice));
            if (_outcomes.Count > 400) _outcomes.RemoveRange(0, _outcomes.Count - 400);
            Log.Info($"happenings: {kind} at ({at.x:F0},{at.y:F0}): {choice}");
        }

        // ---------------------------------------------------------------- deaths (the roadside funeral), hired deserters, bands

        private void OnHeroKilled(Hero victim, Hero killer, KillCharacterAction.KillCharacterActionDetail detail, bool show)
        {
            try
            {
                if (victim == null || victim == Hero.MainHero || (!victim.IsLord && !victim.IsNotable)) return;
                if (detail == KillCharacterAction.KillCharacterActionDetail.Executed) return;   // (the square's execution is the town's)
                Settlement home = victim.HomeSettlement ?? victim.BornSettlement;
                if (home == null) return;
                _deaths.Add(new Death { Name = victim.Name.ToString().Replace('|', ' '), Clan = victim.Clan?.StringId ?? "", Home = home.StringId, Hour = CampaignTime.Now.ToHours });
                if (_deaths.Count > 60) _deaths.RemoveRange(0, _deaths.Count - 60);
            }
            catch (Exception e)
            {
                Log.Info($"happenings: death not recorded: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>A funeral due near a scene point: a death a day or two old (20-60 hours) whose home is within range.</summary>
        public Death FuneralNear(Vec2 at, float range)
        {
            double now = CampaignTime.Now.ToHours;
            foreach (Death d in _deaths.Where(x => !x.Used && now - x.Hour >= 20 && now - x.Hour <= 60).OrderBy(x => x.Hour))
            {
                Settlement home = Settlement.Find(d.Home);
                if (home != null && (LivingWorld.MapToScene(home.Position.ToVec2()) - at).Length <= range) return d;
            }
            return null;
        }

        public void UseDeath(Death d) { if (d != null) d.Used = true; }

        public void HiredDeserters(string troopId, int n)
        {
            if (string.IsNullOrEmpty(troopId) || n <= 0) return;
            _hiredCount.TryGetValue(troopId, out int have);
            _hiredCount[troopId] = have + n;
        }

        public int HiredCount => _hiredCount.Values.Sum();

        private void DailyMore()
        {
            try
            {
                // Hired deserters may desert again: a few percent a day each.
                foreach (string id in _hiredCount.Keys.ToList())
                {
                    CharacterObject troop = TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObject<CharacterObject>(id);
                    int n = _hiredCount[id], left = 0;
                    for (int i = 0; i < n; i++)
                    {
                        if (troop != null && MBRandom.RandomFloat < 0.06f && MobileParty.MainParty.MemberRoster.GetTroopCount(troop) > 0)
                        {
                            MobileParty.MainParty.MemberRoster.AddToCounts(troop, -1);
                            left++;
                        }
                    }
                    if (left > 0)
                    {
                        _hiredCount[id] = n - left;
                        InformationManager.DisplayMessage(new InformationMessage($"{left} of the men hired on the road have slipped away in the night.", Colors.Red));
                        Log.Info($"happenings: {left} hired deserters ({id}) left again");
                    }
                    else if (troop == null) _hiredCount.Remove(id);
                }
                if (BattleSettings.AliveRoadsideBands) SplinterBands.Daily();
            }
            catch (Exception e)
            {
                Log.Info($"happenings: daily: {e.GetType().Name}: {e.Message}");
            }
        }

        private void Trim()
        {
            double now = CampaignTime.Now.ToHours;
            _battleList.RemoveAll(b => now - b.Hour > 24 * 7);
            double today = CampaignTime.Now.ToDays;
            foreach (string k in _cooldown.Where(kv => today - kv.Value > 2).Select(kv => kv.Key).ToList()) _cooldown.Remove(k);
            // A season of outcomes (21 days).
            _outcomes.RemoveAll(o => { string[] f = o.Split('|'); return f.Length > 3 && double.TryParse(f[3], NumberStyles.Float, Inv, out double d) && today - d > 21; });
        }
    }
}
