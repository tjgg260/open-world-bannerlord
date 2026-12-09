using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CalradiaWorldEngine.Gameplay.Context;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.MissionViews;
using InteriorsApi = CalradiaWorldEngine.Gameplay.Interiors.Interiors;

namespace CalradiaWorldEngine.Gameplay.Audio
{
    /// <summary>
    /// Music and ambience in the open world (WISHLIST_SOCIETY_WAR §11; battle_settings.txt world_music=1).
    /// The map's own CampaignMusicHandler keeps playing travel music under the world, as it did before: the campaign
    /// theme by the nearest settlement's culture, dark when morale is low, dramatic in an army, the sea themes on ships.
    /// This view adds what the world lacked, the way native missions do it:
    /// <list type="bullet">
    /// <item><b>In-place battles</b> (an OpenWorldBattles fight, a street fight, a siege, anything with the mission in
    /// battle mode and enemies near the player): a battle-music handler (MBMusicManager.OnBattleMusicHandlerInit; it
    /// outranks the campaign's) with GetBattleTheme by the fighters' majority culture and size (GetSiegeTheme in an
    /// assault), the start intensity from the fight's size, the native intensity steps as men fall, the
    /// turns-one-side theme when the balance swings, and the end theme (victory or defeat). Only for fights of at
    /// least music_battle_min men near the player (decision 11.2: skirmishes stay quiet; default 15).</item>
    /// <item><b>At sea</b> (music_naval=1): a fight that is a naval map event gets the War Sails sea-battle themes (the northern
    /// cultures the Viking pair, the rest the Mediterranean one) instead of the land themes.</item>
    /// <item><b>Stealth</b> (music_stealth=1): while the player is disguised in a settlement or lying hidden in an ambush the
    /// StealthA theme plays (the battle handler's slot, ending three seconds after the cover is gone).</item>
    /// <item><b>Indoors</b> (an interior pocket): the silenced handler, as native taverns and halls (the room's own sound
    /// and its musicians, no travel music over them).</item>
    /// <item><b>Ambient parameters</b> every 2 s: "MissionCulture" and "MissionProsperity" (the settlement you are in,
    /// else the region's: the nearest town or village), "MissionCombatMode", and the map's "Season", "Daytime" and
    /// "Rainfall" (the map screen sets them only while it is up).</item>
    /// <item><b>Settlement beds</b> (ambient_beds=1, off by default: the baked towns may keep their own emitters): the
    /// native 2D beds the town menus use -- city, keep, village (raided), tavern, arena -- by where you are.</item>
    /// <item><b>Road music density</b> (decision 11.1: native by default, rests of 30-120 s between themes;
    /// music_sparse=1 triples each rest).</item>
    /// </list>
    /// </summary>
    public sealed class WorldMusicDirector : MissionView, IMusicHandler
    {
        public static WorldMusicDirector Instance => Mission.Current?.GetMissionBehavior<WorldMusicDirector>();

        /// <summary>Tests: the smallest fight with battle music (men near the player, both sides); -1 = the setting.</summary>
        public static int MinFightersOverride = -1;
        private int MinFighters => MinFightersOverride >= 0 ? MinFightersOverride : BattleSettings.MusicBattleMin;

        public enum Mode { Travel, Battle, Indoors, Stealth }
        public Mode Current { get; private set; } = Mode.Travel;
        public int Battles { get; private set; }
        public int Silenced { get; private set; }
        public string LastTheme { get; private set; } = "";
        public string LastBed { get; private set; } = "";
        public string LastParameters { get; private set; } = "";
        public int Turns { get; private set; }

        private float _tick, _params, _noFight, _noStealth;
        private bool _ending;
        /// <summary>Enemies within 150 m who are not running away, as last counted (music_end_by_result).</summary>
        private int _theirsStanding;
        private float _endAt;
        private BasicCultureObject _culture;
        private bool _pagan, _turned;
        private int _startMine, _startTheirs;
        private SilencedHandler _silenced;
        private SoundEvent _bed;
        private string _bedId = "";

        bool IMusicHandler.IsPausable => false;

        void IMusicHandler.OnUpdated(float dt) { }

        private sealed class SilencedHandler : IMusicHandler
        {
            bool IMusicHandler.IsPausable => true;
            void IMusicHandler.OnUpdated(float dt) { }
        }

        public override void OnMissionScreenTick(float dt)
        {
            base.OnMissionScreenTick(dt);
            if (MBMusicManager.Current == null) return;
            // Each part on its own: one failing must not hold the others (the music's state machine above all).
            if ((_params -= dt) <= 0f)
            {
                _params = 2f;
                Guard("parameters", SetParameters);
                Guard("beds", Beds);
                Guard("sparse", Sparse);
            }
            if ((_tick -= dt) > 0f) return;
            _tick = 0.5f;
            Guard("music", () => Step(0.5f));
        }

        private readonly HashSet<string> _failed = new HashSet<string>();

        private void Guard(string what, Action a)
        {
            try { a(); }
            catch (Exception e)
            {
                if (_failed.Add(what + e.GetType().Name))
                    Log.Info($"music: {what} failed: {e.GetType().Name}: {e.Message} at {e.StackTrace?.Replace("\r", "").Replace("\n", " | ")}");
            }
        }

        private void Step(float dt)
        {
            (int mine, int theirs) = FightNear(out bool fighting);
            if (Current == Mode.Battle)
            {
                if (_ending)
                {
                    if (Mission.CurrentTime >= _endAt) EndBattle();
                    return;
                }
                _noFight = fighting ? 0f : _noFight + dt;
                if (_noFight >= 3f)
                {
                    bool alive = Mission.MainAgent != null && Mission.MainAgent.IsActive();
                    // music_end_by_result (D100): the fight's own result when it has just ended; else no enemy standing near (the
                    // fleeing do not count). Off: no enemy within 150 m at all -- 5 of 14 valley wins played the defeat sting.
                    BeginEnd(BattleSettings.MusicEndByResult
                        ? Logic.MusicEndRules.Victory(OpenWorldBattles.LastPlayerFightEndAt, OpenWorldBattles.LastPlayerFightWon, Mission.CurrentTime, alive, _theirsStanding)
                        : alive && theirs == 0);
                }
                else if (!_turned && _startMine > 0 && _startTheirs > 0 && mine + theirs >= 20 && mine > 0 && theirs > 0)
                {
                    // The balance swings (native: the ratio passes BattleRatioTresholdOnIntensity of the start's).
                    float start = (float)_startMine / _startTheirs, now = (float)mine / theirs, k = MusicParameters.BattleRatioTresholdOnIntensity;
                    if (now < start * k || now > start / k)
                    {
                        _turned = true;
                        Turns++;
                        MusicTheme t = MBMusicManager.Current.GetBattleTurnsOneSideTheme(_culture, now > start, _pagan);
                        MBMusicManager.Current.StartTheme(t, MusicParameters.DefaultStartIntensity);
                        LastTheme = t.ToString();
                    }
                }
                return;
            }
            if (fighting && mine + theirs >= MinFighters)
            {
                if (Current == Mode.Stealth) EndStealth();
                BeginBattle(mine, theirs);
                return;
            }
            if (Current == Mode.Stealth)
            {
                _noStealth = Stealthy() ? 0f : _noStealth + dt;
                if (_noStealth >= 3f || InteriorsApi.IsInside) EndStealth();
                return;
            }
            if (BattleSettings.MusicStealth && Current == Mode.Travel && !InteriorsApi.IsInside && Stealthy())
            {
                BeginStealth();
                return;
            }
            bool inside = InteriorsApi.IsInside && InteriorsApi.Current?.LocationId != "arena";   // (the arena has its own music)
            if (inside && Current == Mode.Travel) BeginIndoors();
            else if (!inside && Current == Mode.Indoors) EndIndoors();
        }

        /// <summary>Men of each side near the player (150 m), and whether a fight is on.</summary>
        private (int Mine, int Theirs) FightNear(out bool fighting)
        {
            fighting = false;
            Agent me = Mission.MainAgent;
            Team team = Mission.PlayerTeam;
            if (me == null || team == null) return (0, 0);
            // Each team's side towards the player's, once (Team.IsFriendOf / IsEnemyOf threw for one of the world's teams:
            // that team is left out).
            var side = new Dictionary<Team, int>();   // 1 mine, -1 theirs, 0 neither
            foreach (Team t in Mission.Teams)
            {
                int s = 0;
                try { s = t == team || t.IsFriendOf(team) ? 1 : t.IsEnemyOf(team) ? -1 : 0; }
                catch (Exception) { s = 0; }
                side[t] = s;
            }
            Vec2 at = me.Position.AsVec2;
            int mine = 0, theirs = 0, standing = 0;
            bool close = false;
            foreach (Agent a in Mission.Agents)
            {
                if (a == null || !a.IsActive() || !a.IsHuman || a.Team == null || !side.TryGetValue(a.Team, out int s) || s == 0) continue;
                float d2 = (a.Position.AsVec2 - at).LengthSquared;
                if (d2 > 150f * 150f) continue;
                if (s > 0) mine++;
                else
                {
                    theirs++;
                    if (d2 < 60f * 60f) close = true;
                    if (!a.IsRunningAway) standing++;
                }
            }
            _theirsStanding = standing;
            bool battleMode = Mission.Mode == MissionMode.Battle || Mission.Mode == MissionMode.Duel;
            // A fight: the player's own in-place fight, or the mission in battle mode with an enemy within 60 m (a street
            // fight, a duel) -- not a passing looter or a fleeing man 150 m off after the battle.
            fighting = theirs > 0 && (OpenWorldCampaignContext.InPlayerFight || battleMode && close);
            return (mine, theirs);
        }

        private void BeginBattle(int mine, int theirs)
        {
            if (Current == Mode.Indoors) EndIndoors();
            _culture = MajorityCulture() ?? Hero.MainHero?.Culture;
            int size = mine + theirs;
            bool siege = MobileParty.MainParty?.MapEvent?.IsSiegeAssault == true;
            MBMusicManager.Current.DeactivateCurrentMode();
            MBMusicManager.Current.ActivateBattleMode();
            MBMusicManager.Current.OnBattleMusicHandlerInit(this);
            bool naval = BattleSettings.MusicNaval && MobileParty.MainParty?.MapEvent?.IsNavalMapEvent == true;
            MusicTheme theme = naval ? NavalTheme(_culture) : siege ? MBMusicManager.Current.GetSiegeTheme(_culture) : MBMusicManager.Current.GetBattleTheme(_culture, size, out _pagan);
            if (naval) _pagan = false;
            float intensity = MusicParameters.DefaultStartIntensity + size / 1000f * MusicParameters.BattleSizeEffectOnStartIntensity +
                              (MBRandom.RandomFloat - 0.5f) * MusicParameters.RandomEffectMultiplierOnStartIntensity * 2f;
            MBMusicManager.Current.StartTheme(theme, intensity);
            Current = Mode.Battle;
            Battles++;
            _startMine = mine;
            _startTheirs = theirs;
            _turned = _ending = false;
            _noFight = 0f;
            LastTheme = theme.ToString();
            Log.Info($"music: battle -- {theme} ({_culture?.Name}, {size} men near, intensity {intensity:F2}{(siege ? ", siege" : "")}{(naval ? ", at sea" : "")})");
        }

        private void BeginEnd(bool victory)
        {
            MusicTheme end = MBMusicManager.Current.GetBattleEndTheme(_culture, victory);
            MBMusicManager.Current.StartTheme(end, MusicParameters.DefaultStartIntensity, true);
            LastTheme = end.ToString();
            _ending = true;
            _endAt = Mission.CurrentTime + 10f;
            Log.Info($"music: the fight is over ({(victory ? "victory" : "not won")}) -- {end}");
        }

        private void EndBattle()
        {
            MBMusicManager.Current.DeactivateBattleMode();
            MBMusicManager.Current.OnBattleMusicHandlerFinalize();
            Current = Mode.Travel;
            _ending = false;
            Log.Info("music: back to the road's music");
        }

        /// <summary>The sea-battle theme by culture: the Viking pair for the northern peoples, the Mediterranean one for the rest.</summary>
        private static MusicTheme NavalTheme(BasicCultureObject culture)
        {
            string id = culture?.StringId ?? "";
            if (id == "sturgia" || id == "nord" || id == "battania") return MBRandom.RandomFloat < 0.5f ? MusicTheme.VikingSeaBattle1 : MusicTheme.VikingSeaBattle2;
            return MusicTheme.MediterraneanSeaBattle1;
        }

        /// <summary>Under a disguise at a gate or in a town (the world's own disguised flag), or hidden in an ambush.</summary>
        private static bool Stealthy()
        {
            if (Campaign.Current != null && Campaign.Current.IsMainHeroDisguised) return true;
            return Ambush.Ambushes.Instance?.PlayerHidden == true;
        }

        private void BeginStealth()
        {
            MBMusicManager.Current.DeactivateCurrentMode();
            MBMusicManager.Current.ActivateBattleMode();
            MBMusicManager.Current.OnBattleMusicHandlerInit(this);
            MBMusicManager.Current.StartTheme(MusicTheme.StealthA, MusicParameters.DefaultStartIntensity);
            Current = Mode.Stealth;
            _noStealth = 0f;
            LastTheme = MusicTheme.StealthA.ToString();
            Log.Info("music: stealth -- StealthA");
        }

        private void EndStealth()
        {
            MBMusicManager.Current.DeactivateBattleMode();
            MBMusicManager.Current.OnBattleMusicHandlerFinalize();
            Current = Mode.Travel;
            Log.Info("music: the cover is gone, back to the road's music");
        }

        private void BeginIndoors()
        {
            MBMusicManager.Current.DeactivateCurrentMode();
            _silenced = new SilencedHandler();
            MBMusicManager.Current.OnSilencedMusicHandlerInit(_silenced);
            Current = Mode.Indoors;
            Silenced++;
        }

        private void EndIndoors()
        {
            if (_silenced != null) MBMusicManager.Current.OnSilencedMusicHandlerFinalize();
            _silenced = null;
            Current = Mode.Travel;
        }

        /// <summary>The fighters' main culture (native: the majority of active agents' main cultures).</summary>
        private BasicCultureObject MajorityCulture()
        {
            Agent me = Mission.MainAgent;
            if (me == null) return null;
            Vec2 at = me.Position.AsVec2;
            return Mission.Agents.Where(a => a.IsActive() && a.IsHuman && a.Character?.Culture != null && a.Character.Culture.IsMainCulture &&
                                             (a.Position.AsVec2 - at).LengthSquared < 150f * 150f)
                .GroupBy(a => a.Character.Culture).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
        }

        public override void OnAgentRemoved(Agent affected, Agent affector, AgentState state, KillingBlow blow)
        {
            if (Current != Mode.Battle || _ending || affected == null || !WorkerMarshal.IsHuman(affected) || Mission.PlayerTeam == null) return;
            bool mine = affected.IsMine || WorkerMarshal.TeamOf(affected) == Mission.PlayerTeam;
            float k = mine ? MusicParameters.FriendlyTroopDeadEffectOnIntensity : MusicParameters.EnemyTroopDeadEffectOnIntensity;
            if (WorkerMarshal.IsMain(affected)) k *= MusicParameters.PlayerTroopDeadEffectMultiplierOnIntensity;
            try { MBMusicManager.Current?.ChangeCurrentThemeIntensity(k); }
            catch (Exception) { }
        }

        // ---- ambience ---------------------------------------------------------------------------------------------

        private static Settlement Region(out bool inSettlement)
        {
            Settlement s = Settlements.SettlementPresence.Instance?.Inside ?? Settlement.CurrentSettlement;
            inSettlement = s != null;
            if (s != null || Campaign.Current == null || MobileParty.MainParty == null) return s;
            Vec2 p = MobileParty.MainParty.Position.ToVec2();
            float best = float.MaxValue;
            foreach (Settlement x in Campaign.Current.Settlements)
            {
                if (!x.IsTown && !x.IsVillage) continue;
                float d = (x.Position.ToVec2() - p).LengthSquared * (x.IsVillage ? 1.05f : 1f);   // as CampaignMusicHandler
                if (d < best) { best = d; s = x; }
            }
            return s;
        }

        private static readonly string[] Cultures = { "", "aserai", "battania", "empire", "khuzait", "sturgia", "vlandia", "nord" };

        private void SetParameters()
        {
            Settlement s = Region(out bool inSettlement);
            float culture = 0f;
            if (s != null)
            {
                if (s.IsHideout) culture = 10f;   // MissionSoundParametersView: Bandit
                else
                {
                    int i = Array.IndexOf(Cultures, s.Culture?.StringId ?? "");
                    culture = i > 0 ? i : 0f;
                }
            }
            float prosperity = 0f;
            if (inSettlement && s?.SettlementComponent != null)
                prosperity = s.SettlementComponent.GetProsperityLevel() == SettlementComponent.ProsperityLevel.High ? 2f :
                             s.SettlementComponent.GetProsperityLevel() == SettlementComponent.ProsperityLevel.Mid ? 1f : 0f;
            bool combat = Mission.Mode == MissionMode.Battle || Mission.Mode == MissionMode.Duel || Mission.Mode == MissionMode.Tournament;
            SoundManager.SetGlobalParameter("MissionCulture", culture);
            SoundManager.SetGlobalParameter("MissionProsperity", prosperity);
            SoundManager.SetGlobalParameter("MissionCombatMode", combat ? 1f : 0f);
            float season = 0f, hour = 12f, rain = 0f;
            if (Campaign.Current != null)
            {
                season = (float)CampaignTime.Now.GetSeasonOfYear;
                hour = (float)CampaignTime.Now.CurrentHourInDay;
                try
                {
                    var w = Campaign.Current.Models.MapWeatherModel.GetWeatherEventInPosition(MobileParty.MainParty.Position.ToVec2());
                    rain = w == TaleWorlds.CampaignSystem.ComponentInterfaces.MapWeatherModel.WeatherEvent.HeavyRain || w == TaleWorlds.CampaignSystem.ComponentInterfaces.MapWeatherModel.WeatherEvent.Storm ? 1f
                         : w == TaleWorlds.CampaignSystem.ComponentInterfaces.MapWeatherModel.WeatherEvent.LightRain ? 0.5f : 0f;
                }
                catch (Exception) { }
                SoundManager.SetGlobalParameter("Season", season);
                SoundManager.SetGlobalParameter("Daytime", hour);
                SoundManager.SetGlobalParameter("Rainfall", rain);
            }
            LastParameters = $"culture {culture} ({s?.Culture?.StringId ?? "none"}{(inSettlement ? ", in " + s.Name : ", region of " + s?.Name)}), prosperity {prosperity}, combat {(combat ? 1 : 0)}, season {season}, daytime {hour:F1}, rain {rain}";
        }

        /// <summary>The native 2D settlement beds by where the player is (ambient_beds=1).</summary>
        private void Beds()
        {
            string want = "";
            if (BattleSettings.AmbientBeds && Current != Mode.Battle && Campaign.Current?.CurrentMenuContext == null)
            {
                var inside = InteriorsApi.Current;
                if (inside != null)
                    want = inside.LocationId == "tavern" ? "tavern" : inside.LocationId == "lordshall" ? "keep" : inside.LocationId == "arena" ? "arena" : "";
                else
                {
                    Settlement s = Settlements.SettlementPresence.Instance?.Inside;
                    if (s != null)
                        want = s.IsTown ? "city" : s.IsCastle ? "keep" : s.IsVillage ? (s.Village?.VillageState == Village.VillageStates.Looted ? "village_raided" : "village") : "";
                }
            }
            if (want == _bedId) return;
            try
            {
                _bed?.Stop();
                _bed?.Release();
                _bed = null;
                if (want.Length > 0)
                {
                    _bed = SoundEvent.CreateEventFromString("event:/map/ambient/node/settlements/2d/" + want, Mission.Scene);
                    _bed?.Play();
                }
            }
            catch (Exception e) { Log.Info($"music: bed {want}: {e.Message}"); _bed = null; }
            _bedId = want;
            LastBed = want;
            Log.Info($"music: ambient bed {(want.Length > 0 ? want : "off")}");
        }

        // ---- sparse road music (music_sparse=1) ------------------------------------------------------------------

        private static FieldInfo _fCampaignHandler, _fRest;
        private float _lastRest;

        private void Sparse()
        {
            if (!BattleSettings.MusicSparse) return;
            _fCampaignHandler ??= typeof(MBMusicManager).GetField("_campaignMusicHandler", BindingFlags.Instance | BindingFlags.NonPublic);
            object h = _fCampaignHandler?.GetValue(MBMusicManager.Current);
            if (h == null) return;
            _fRest ??= h.GetType().GetField("_restTimer", BindingFlags.Instance | BindingFlags.NonPublic);
            if (_fRest == null) return;
            float rest = (float)_fRest.GetValue(h);
            // A new rest begins: its timer jumps from >= 0 to -(30..120) s. Make it three times as long.
            if (rest < 0f && _lastRest >= 0f) { rest *= 3f; _fRest.SetValue(h, rest); Log.Info($"music: a long rest on the road ({-rest:F0} s)"); }
            _lastRest = rest;
        }

        public override void OnMissionScreenFinalize()
        {
            try
            {
                if (Current == Mode.Battle) { MBMusicManager.Current?.DeactivateBattleMode(); MBMusicManager.Current?.OnBattleMusicHandlerFinalize(); }
                if (Current == Mode.Indoors) MBMusicManager.Current?.OnSilencedMusicHandlerFinalize();
                _bed?.Stop();
                _bed?.Release();
            }
            catch (Exception) { }
            base.OnMissionScreenFinalize();
        }
    }
}
