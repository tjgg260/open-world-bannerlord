using System;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Pacing;
using CalradiaWorldEngine.Gameplay.Weather;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Survival
{
    /// <summary>
    /// Fatigue for men and horses, with rest, water, fodder and foraging (WISHLIST_WORLD section 7; battle_settings
    /// fatigue, off by default until play:survival passes). Decision D7, the doc's recommendation: <b>the player's party
    /// only</b> (native AI knows nothing of it; AI fatigue waits for AI night halts), <b>no horses lost</b> to exhaustion
    /// or hunger yet (they lose condition instead), <b>fodder is native grain</b>.
    /// <list type="bullet">
    /// <item><b>March fatigue 0-100</b>: rises an hour at a time while the party moves (full after ~14 h of march), faster
    /// in the dark (x1.5), in mud (x1.3) and without water (x1.5); falls while resting -- the camp, a town wait or a
    /// settlement: 12.5 an hour (8 h from full) -- and slowly standing in the field (4 an hour). Costs campaign speed
    /// (up to -25%) and morale (up to -10).</item>
    /// <item><b>Water</b>: men and horses drink in any settlement or when camping within 1 km of one; after 12 h
    /// without, fatigue rises faster.</item>
    /// <item><b>Fodder</b>: horses graze in spring and summer (outside the desert); otherwise 1 grain a day per 6
    /// mounts (mounted troops and the herd) from the party's goods. Each day short is a day of condition lost (-5% speed
    /// each, up to -15%), won back a day at a time when fed.</item>
    /// <item><b>Foraging</b>: "Send men foraging" in the camp; every 4 camp hours a share of the men bring back food by
    /// terrain and season (more with the Foragers perk), at a little fatigue.</item>
    /// </list>
    /// Saved with the campaign (SyncData).
    /// </summary>
    public class SurvivalBehavior : CampaignBehaviorBase
    {
        public static bool Enabled => BattleSettings.Fatigue;
        public static SurvivalBehavior Instance => Campaign.Current?.GetCampaignBehavior<SurvivalBehavior>();

        // the rules (fatigue, fodder, forage, penalties): SurvivalRules.cs (offline tests)
        public const float MarchHoursToFull = SurvivalRules.MarchHoursToFull, RestPerHour = SurvivalRules.RestPerHour, IdlePerHour = SurvivalRules.IdlePerHour,
            ThirstHours = 12f, WaterMetres = 1000f;
        public const int HorsesPerGrain = SurvivalRules.HorsesPerGrain;

        private float _fatigue;
        private CampaignTime _lastWater = CampaignTime.Zero;
        private int _fodderDays, _hayDays;
        private bool _foraging;
        private float _forageHours;
        private Vec2 _lastPos = Vec2.Invalid;

        public float Fatigue => _fatigue;
        public bool Thirsty => (CampaignTime.Now - _lastWater).ToHours > ThirstHours;
        public int FodderDays => _fodderDays;
        public bool Foraging => _foraging;
        public int FoodForaged { get; private set; }
        public int GrainEaten { get; private set; }
        public string LastHour { get; private set; } = "";

        public override void RegisterEvents()
        {
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, HourlyTick);
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, DailyTick);
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, AddMenus);
        }

        public override void SyncData(IDataStore dataStore)
        {
            dataStore.SyncData("cwe_fatigue", ref _fatigue);
            dataStore.SyncData("cwe_last_water", ref _lastWater);
            dataStore.SyncData("cwe_fodder_days", ref _fodderDays);
            dataStore.SyncData("cwe_foraging", ref _foraging);
            dataStore.SyncData("cwe_hay_days", ref _hayDays);
        }

        // ---------------------------------------------------------------- the hours

        private void HourlyTick()
        {
            if (!Enabled || MobileParty.MainParty == null) return;
            if (_lastWater == CampaignTime.Zero) _lastWater = CampaignTime.Now;   // (a new game, an old save: not thirsty from the first hour)
            Vec2 pos = MobileParty.MainParty.Position.ToVec2();
            // The march is the distance covered against a native march hour (shuffling about a battlefield is not a day's march),
            // and steering a ship is not marching.
            float hourMarch = Math.Max(0.5f, MobileParty.MainParty.Speed / Pacing.RealTimePacing.HoursPerDt);
            float frac = _lastPos.IsValid ? Math.Min(1.5f, (pos - _lastPos).Length / hourMarch) : 0f;
            _lastPos = pos;
            bool moved = frac > 0.05f && !MobileParty.MainParty.IsCurrentlyAtSea;
            Hour(moved, Resting(), moved ? frac : 1f);
        }

        /// <summary>One campaign hour of march or rest (tests call it with their own conditions).</summary>
        public void Hour(bool moving, string resting, float hours)
        {
            MobileParty p = MobileParty.MainParty;
            Settlement near = NearestSettlement(p, out float metres);
            if (p.CurrentSettlement != null || (resting == "camp" && metres < WaterMetres)) _lastWater = CampaignTime.Now;
            float before = _fatigue;
            string why;
            float rate = 0f;
            if (moving)
            {
                rate = SurvivalRules.MarchRate(Darkness.IsDark, WeatherEffects.Mud(p) > 0, Thirsty);
                why = $"marching ({rate:F1}/h{(Darkness.IsDark ? ", dark" : "")}{(Thirsty ? ", thirsty" : "")})";
            }
            else why = resting != null ? $"resting ({resting})" : "standing";
            _fatigue = SurvivalRules.Step(_fatigue, moving, resting != null, rate, hours);
            if (resting == "camp" && _foraging)
            {
                _forageHours += hours;
                while (_forageHours >= 4f)
                {
                    _forageHours -= 4f;
                    Forage();
                }
            }
            _fatigue = MathF.Clamp(_fatigue, 0f, 100f);
            LastHour = $"{why}: fatigue {before:F0} -> {_fatigue:F0}; water {(Thirsty ? "none for " + (CampaignTime.Now - _lastWater).ToHours.ToString("F0") + " h" : "ok")} ({near?.Name?.ToString() ?? "nowhere"} {metres:F0} m); fodder short {_fodderDays} days";
            if (SurvivalRules.WarnOnRise(before, _fatigue))
                InformationManager.DisplayMessage(new InformationMessage($"Your men are {Word(_fatigue)} (fatigue {_fatigue:F0}). Make camp ({CampRest.RestKey}) to rest them.", new Color(0.95f, 0.8f, 0.5f)));
        }

        /// <summary>The kind of rest the party is having, or null (moving or standing in the field).</summary>
        public static string Resting()
        {
            MenuContext menu = Campaign.Current?.CurrentMenuContext;
            string id = menu?.GameMenu?.StringId;
            if (id == CampRest.CampMenu) return "camp";
            if (id != null && id.Contains("wait")) return "wait";
            if (MobileParty.MainParty.CurrentSettlement != null) return "in " + MobileParty.MainParty.CurrentSettlement.Name;
            return null;
        }

        private void DailyTick()
        {
            if (!Enabled || MobileParty.MainParty == null) return;
            Fodder(CampaignTime.Now.GetSeasonOfYear, Campaign.Current.MapSceneWrapper.GetFaceTerrainType(MobileParty.MainParty.CurrentNavigationFace));
        }

        /// <summary>A day's fodder (tests pass the season and ground).</summary>
        public void Fodder(CampaignTime.Seasons season, TerrainType ground)
        {
            MobileParty p = MobileParty.MainParty;
            bool grazing = (season == CampaignTime.Seasons.Spring || season == CampaignTime.Seasons.Summer) && ground != TerrainType.Desert;
            int mounts = Mounts(p);
            if (grazing || mounts == 0)
            {
                if (_fodderDays > 0) _fodderDays--;
                return;
            }
            if (_hayDays > 0)
            {
                // Hay cut at the camp (alive_foraging) feeds the horses for the day.
                _hayDays--;
                if (_fodderDays > 0) _fodderDays--;
                Log.Info($"survival: fodder -- {mounts} mounts fed on cut hay ({_hayDays} days of hay left)");
                return;
            }
            int need = SurvivalRules.GrainNeeded(mounts);
            ItemObject grain = DefaultItems.Grain;
            // baggage_fodder: the grain rides in the train; with the train cut off the horses have none to eat.
            bool trainAway = BattleSettings.BaggageFodder && BattleSettings.BaggageTrain && Baggage.BaggageTrain.CutOff;
            int have = trainAway ? 0 : p.ItemRoster.GetItemNumber(grain);
            int eat = Math.Min(have, need);
            if (eat > 0) p.ItemRoster.AddToCounts(grain, -eat);
            GrainEaten += eat;
            _fodderDays = SurvivalRules.FodderDaysAfter(_fodderDays, fed: eat >= need);
            if (eat < need)
            {
                InformationManager.DisplayMessage(new InformationMessage(trainAway ? $"Your train is out of reach, and with it the fodder: your horses lose condition ({_fodderDays} days short)."
                    : $"No fodder for {mounts - eat * HorsesPerGrain} of your horses: they lose condition ({_fodderDays} days short).", new Color(0.95f, 0.6f, 0.4f)));
            }
            Log.Info($"survival: fodder -- {mounts} mounts, {need} grain needed, {eat} eaten ({season}, {ground}); {_fodderDays} days short");
        }

        public static int Mounts(MobileParty p)
        {
            int riders = p.MemberRoster.GetTroopRoster().Where(e => e.Character.IsMounted).Sum(e => e.Number);
            int herd = p.ItemRoster.Where(e => e.EquipmentElement.Item?.HasHorseComponent == true && !e.EquipmentElement.Item.HorseComponent.IsLiveStock).Sum(e => e.Amount);
            return riders + herd;
        }

        private void Forage()
        {
            MobileParty p = MobileParty.MainParty;
            int men = p.MemberRoster.TotalHealthyCount;
            TerrainType ground = Campaign.Current.MapSceneWrapper.GetFaceTerrainType(p.CurrentNavigationFace);
            CampaignTime.Seasons season = CampaignTime.Now.GetSeasonOfYear;
            // (v1.5.6: HasPerk lost its out Hero; its default checks the perk's primary role -- for Foragers the party's effective
            // scout, as native's own Foragers bonus does: DefaultMobilePartyFoodConsumptionModel, isPrimaryBonus: true)
            int food = SurvivalRules.ForageFood(men, season == CampaignTime.Seasons.Winter, season == CampaignTime.Seasons.Autumn,
                ground == TerrainType.Forest, ground == TerrainType.Desert, ground == TerrainType.Snow, p.HasPerk(DefaultPerks.Scouting.Foragers));
            if (food <= 0) return;
            ItemObject item = ground == TerrainType.Forest ? DefaultItems.Meat : DefaultItems.Grain;
            p.ItemRoster.AddToCounts(item, food);
            FoodForaged += food;
            _fatigue = Math.Min(100f, _fatigue + 3f);
            Log.Info($"survival: the foragers came back with {food} {item.Name} ({ground}, {CampaignTime.Now.GetSeasonOfYear})");
            InformationManager.DisplayMessage(new InformationMessage($"Your foragers come back with {food} {item.Name}."));
        }

        /// <summary>Tests: start the day fresh.</summary>
        public void Reset(float fatigue = 0f, float waterHoursAgo = 0f)
        {
            _fatigue = fatigue;
            _lastWater = CampaignTime.Now - CampaignTime.Hours(waterHoursAgo);
            _fodderDays = 0;
        }

        public void SetForaging(bool on) => _foraging = on;

        private CampaignTime _lastDrinkLog = CampaignTime.Zero;

        /// <summary>The party drank (a river, a lake, the shore: water_sources): thirst starts again from now.</summary>
        public void Drink(string where)
        {
            if (!Enabled) return;
            bool was = Thirsty;
            _lastWater = CampaignTime.Now;
            if (was || (CampaignTime.Now - _lastDrinkLog).ToHours > 6)
            {
                _lastDrinkLog = CampaignTime.Now;
                Log.Info($"survival: the men drank at {where}");
                if (was) InformationManager.DisplayMessage(new InformationMessage("Your men drink their fill at the water."));
            }
        }

        /// <summary>A hot meal at an inn (alive_inn_meal): the day's rest bonus, <paramref name="relief"/> points of march fatigue off at once (a camp's rest takes 12.5 an hour), and the men drink their fill.</summary>
        public void Eat(float relief, string where)
        {
            if (!Enabled) return;
            _fatigue = MathF.Clamp(_fatigue - relief, 0f, 100f);
            Drink(where);
        }

        // ---------------------------------------------------------------- effects

        /// <summary>The campaign speed factor fatigue and hunger take off the main party (0..0.4).</summary>
        public float SpeedPenalty => Enabled ? SurvivalRules.SpeedPenalty(_fatigue, _fodderDays) : 0f;

        /// <summary>Morale lost to fatigue (0..10).</summary>
        public float MoralePenalty => Enabled ? SurvivalRules.MoralePenalty(_fatigue) : 0f;

        public static string Word(float f) => SurvivalRules.Word(f);

        private static Settlement NearestSettlement(MobileParty p, out float metres)
        {
            Vec2 here = p.Position.ToVec2();
            Settlement best = null;
            float bd = float.MaxValue;
            foreach (Settlement s in Settlement.All)
            {
                if (!(s.IsTown || s.IsCastle || s.IsVillage)) continue;
                float d = (s.Position.ToVec2() - here).LengthSquared;
                if (d < bd) { bd = d; best = s; }
            }
            metres = best == null ? float.MaxValue : (LivingWorld.MapToScene(best.Position.ToVec2()) - LivingWorld.MapToScene(here)).Length;
            return best;
        }

        private void AddMenus(CampaignGameStarter starter)
        {
            starter.AddGameMenuOption(CampRest.CampMenu, "cwe_camp_forage", "{=!}Send men foraging",
                args => { args.optionLeaveType = GameMenuOption.LeaveType.Trade; return Enabled && !_foraging; },
                args => { _foraging = true; _forageHours = 0f; Log.Info("survival: foragers sent out"); args.MenuContext.Refresh(); });
            starter.AddGameMenuOption(CampRest.CampMenu, "cwe_camp_hay", "{=!}Cut hay for the horses",
                args =>
                {
                    args.optionLeaveType = GameMenuOption.LeaveType.Trade;
                    if (!(Enabled && BattleSettings.AliveForaging) || Mounts(MobileParty.MainParty) == 0 || _hayDays >= 2) return false;
                    CampaignTime.Seasons s = CampaignTime.Now.GetSeasonOfYear;
                    return s == CampaignTime.Seasons.Autumn || s == CampaignTime.Seasons.Winter;   // in spring and summer the horses graze
                },
                args =>
                {
                    _hayDays++;
                    _fatigue = Math.Min(100f, _fatigue + 4f);
                    Log.Info($"survival: the men cut hay ({_hayDays} days)");
                    InformationManager.DisplayMessage(new InformationMessage($"Your men cut hay for the horses ({_hayDays} day{(_hayDays == 1 ? "" : "s")} of fodder)."));
                    args.MenuContext.Refresh();
                });
            starter.AddGameMenuOption(CampRest.CampMenu, "cwe_camp_forage_stop", "{=!}Call the foragers back",
                args => { args.optionLeaveType = GameMenuOption.LeaveType.Leave; return Enabled && _foraging; },
                args => { _foraging = false; args.MenuContext.Refresh(); });
        }
    }

    /// <summary>
    /// The player's horse gets winded (WISHLIST_WORLD 7, "HorseWind"; with battle_settings fatigue): galloping (over
    /// <see cref="GallopSpeed"/> m/s) builds exertion, a walk or a halt lets it recover. Blown at 1: the horse is held to a
    /// canter (<see cref="BlownSpeed"/> m/s) until it has its wind back (0.3). You can outride an army in a sprint, not
    /// all day.
    /// </summary>
    public class HorseWind : MissionLogic
    {
        public const float GallopSpeed = 8f, BlownSpeed = 5.5f, SecondsToBlow = 75f;

        public static HorseWind Instance => Mission.Current?.GetMissionBehavior<HorseWind>();

        public float Exertion { get; private set; }
        public bool Blown { get; private set; }
        public int TimesBlown { get; private set; }
        private Agent _horse;
        private Vec3 _last;
        private bool _have;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            if (!SurvivalBehavior.Enabled || dt <= 0f || OpenWorldCampaignContext.Current == null) return;
            Agent horse = Mission.MainAgent?.MountAgent;
            if (horse != _horse)
            {
                if (_horse != null && Blown) World.MountLimit.Clear(_horse, "blown");   // (with the road's off-road cap: World/MountLimit)
                _horse = horse;
                _have = false;
                if (Blown && horse != null) World.MountLimit.Set(horse, "blown", BlownSpeed, false);
            }
            float speed = 0f;
            if (horse != null)
            {
                if (_have) speed = (horse.Position.AsVec2 - _last.AsVec2).Length / dt;
                _last = horse.Position;
                _have = true;
            }
            Exert(dt, speed);
        }

        /// <summary>The horse drank at a trough (water_wells): half its exertion is gone, and a blown horse gets its wind back sooner.</summary>
        public void Watered() => Exertion = MathF.Clamp(Exertion - 0.5f, 0f, 1.2f);

        /// <summary>A step of riding at this speed (tests call it).</summary>
        public void Exert(float dt, float speed)
        {
            if (speed > GallopSpeed && speed < 40f) Exertion += dt * (0.6f + (speed - GallopSpeed) / 8f) / SecondsToBlow;
            else Exertion -= dt * (speed < 3f ? 1f / 60f : 1f / 150f);
            Exertion = MathF.Clamp(Exertion, 0f, 1.2f);
            if (!Blown && Exertion >= 1f)
            {
                Blown = true;
                TimesBlown++;
                World.MountLimit.Set(_horse, "blown", BlownSpeed, false);
                InformationManager.DisplayMessage(new InformationMessage("Your horse is blown -- ease off and let it get its wind back.", new Color(0.95f, 0.6f, 0.4f)));
                Log.Info("survival: the player's horse is blown");
            }
            else if (Blown && Exertion <= 0.3f)
            {
                Blown = false;
                World.MountLimit.Clear(_horse, "blown");
                InformationManager.DisplayMessage(new InformationMessage("Your horse has its wind back."));
                Log.Info("survival: the horse has its wind back");
            }
        }
    }
}
