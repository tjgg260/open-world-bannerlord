using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Pacing;
using SandBox.Objects.AnimationPoints;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// Fishing at banks and docks (ALIVE_WORLD.md 7.2), behind battle_settings alive_fishing. Native has no fishing
    /// gameplay; its fishing point (sp_npc_villager_fishing: an AnimationPoint with act_npc_villager_fishing and the
    /// fishing_rod in the right hand) is placed at the water's edge when the player stands by water (a river, a lake, the
    /// sea, a dock), and "[F] Fish" there has the player use it: the rod in hand, the fishing loop. Every 8-60 s, by the
    /// spot's quality, a bite (a splash and a line); the use key within 1.5 s lands a fish (the native "fish" item, a
    /// food). Quality: dawn and dusk x2, spring and autumn x1.2, winter x0.3, rain x1.3, and a spot fished often gives
    /// less (a pressure per 64 m cell, a day to recover). Moving off the point ends it.
    /// In camp within 300 m of water, "Send men fishing" (<see cref="FishingBehavior"/>): every 4 camp hours the men
    /// bring back fish by their number and the quality.
    /// </summary>
    public sealed class Fishing : MissionLogic
    {
        public const float BiteWindow = 1.5f;

        public static Fishing Instance => Mission.Current?.GetMissionBehavior<Fishing>();

        private float _t, _nextLook, _nextBite = float.MaxValue, _biteUntil, _startedAt;
        private GameEntity _spot;
        private AnimationPoint _point;
        private readonly Dictionary<string, (double Day, int Count)> _pressure = new Dictionary<string, (double, int)>();
        private readonly Random _rnd = new Random();

        public bool Active { get; private set; }
        public bool Biting => _t < _biteUntil;
        public int Bites { get; private set; }
        public int Caught { get; private set; }
        public int Missed { get; private set; }
        public float LastQuality { get; private set; }
        public AnimationPoint Point => _point;
        public Vec3 SpotAt => _spot != null ? _spot.GlobalPosition : Vec3.Invalid;

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            try
            {
                Agent me = Mission.MainAgent;
                if (!BattleSettings.AliveFishing || me == null || !me.IsActive() || Campaign.Current == null) { Drop(); return; }
                if (Active) Fish(me);
                else if (_t > _nextLook) { _nextLook = _t + 1f; Look(me); }
            }
            catch (Exception e)
            {
                Log.Info($"fishing: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                _nextLook = _t + 10f;
            }
        }

        // ---------------------------------------------------------------- the spot

        // ---------------------------------------------------------------- the sign for a rider (alive_fishing_saddle)

        /// <summary>How far ahead a rider's eye goes for good water, and how near he is told of it.</summary>
        public const float PitchNear = 70f, PitchFar = 140f, HintMetres = 45f, PitchKeep = 220f;
        public int Pitches { get; private set; }
        public int Hints { get; private set; }
        public string LastPitch { get; private set; } = "";
        private GameEntity _pitch;
        private Vec2 _pitchAt = Vec2.Invalid;
        private bool _pitchHinted;
        private float _nextPitch;
        // A 256 m cell's pitch, where it stood (bank, way to the water): it comes back at the same place when the rider does.
        private readonly Dictionary<string, KeyValuePair<Vec2, Vec2>> _pitched = new Dictionary<string, KeyValuePair<Vec2, Vec2>>();

        // Tests: how far the rider's look got (run 20261108_154613: no pitch on a canter at the sea, nothing in the log to say why).
        private int _looks, _lookSkips, _scans, _wet, _noBank, _close, _taken;
        private string _lastSkip = "";
        public string SaddleReport() =>
            $"looks {_looks} ({_lookSkips} skipped{(_lookSkips > 0 ? ", last: " + _lastSkip : "")}), scans {_scans}, rays meeting water {_wet}, " +
            $"no bank by it {_noBank}, bank too close {_close}, cell had one {_taken}";

        /// <summary>A fisher's pitch by the water ahead of a rider: native's drying rack and net on the bank, so water worth
        /// stopping for shows from the road; near it he is told he can fish. Before, nothing at all showed from the saddle (the
        /// point is only placed on foot, within 10 m of the water). One at a time, one a 256 m cell for the mission.</summary>
        private void Saddle(Agent me)
        {
            Vec2 p = me.Position.AsVec2;
            if (_pitch != null)
            {
                float d = (_pitchAt - p).Length;
                if (!_pitchHinted && d < HintMetres && MeetingDirector.May("fishing"))
                {
                    MeetingDirector.Told("fishing");
                    _pitchHinted = true;
                    Hints++;
                    InformationManager.DisplayMessage(new InformationMessage("Good water here, and someone has been fishing it. Get down at the bank to fish."));
                    Log.Info($"fishing: a rider told of the pitch at ({_pitchAt.x:F0},{_pitchAt.y:F0})");
                }
                if (d > PitchKeep) DropPitch();
                return;
            }
            if (_t < _nextPitch) return;
            _nextPitch = _t + 4f;
            _scans++;
            Vec2 fwd = me.LookDirection.AsVec2.Normalized();
            Scene scene = Mission.Scene;
            for (int a = -2; a <= 2; a++)
            {
                float turn = a * 0.45f;
                Vec2 dir = new Vec2(fwd.x * (float)Math.Cos(turn) - fwd.y * (float)Math.Sin(turn), fwd.x * (float)Math.Sin(turn) + fwd.y * (float)Math.Cos(turn));
                // Along the ray from PitchNear to PitchFar, 10 m steps: the first water, its bank found from the step before.
                // Before, one point 110 m out with a 24 m reach every 4 s missed water a canter (8 m/s, 32 m a look) rode
                // past: things_gather's ride at the water saw no pitch in runs 20261105_014656, 20261105_151807, 20261108_094910.
                Vec2 prev = p + dir * (PitchNear - 10f);
                for (float r = PitchNear; r <= PitchFar; r += 10f)
                {
                    Vec2 q = p + dir * r;
                    if (!IsWater(scene, q)) { prev = q; continue; }
                    _wet++;
                    if (!WaterEdge(prev, 24f, out Vec2 bank, out Vec2 toWater)) _noBank++;
                    else if ((bank - p).Length < 70f) _close++;   // (nothing appears close by)
                    else
                    {
                        string cell = $"{(int)Math.Floor(bank.x / 256f)}_{(int)Math.Floor(bank.y / 256f)}";
                        if (!_pitched.TryGetValue(cell, out KeyValuePair<Vec2, Vec2> stood))
                        {
                            _pitched[cell] = new KeyValuePair<Vec2, Vec2>(bank, toWater);
                            PlacePitch(bank, toWater);
                            return;
                        }
                        // The cell had one: it stands again where it stood. Before, a pitch dropped behind a rider (PitchKeep) never
                        // came back for the mission, so a bank ridden twice was bare the second time (run 20261108_154613: the
                        // herb ride laid the pitch at (14660,20943), the ride to the water 2 min later found its cell taken).
                        float back = (stood.Key - p).Length;
                        if (back >= 70f && back < PitchKeep - 30f) { PlacePitch(stood.Key, stood.Value); return; }
                        _taken++;
                    }
                    break;
                }
            }
        }

        private void PlacePitch(Vec2 bank, Vec2 toWater)
        {
            Scene scene = Mission.Scene;
            Vec2 back = bank - toWater * 2.5f;
            Vec2 side = toWater.LeftVec();
            MatrixFrame f = MatrixFrame.Identity;
            f.rotation.RotateAboutUp((float)Math.Atan2(toWater.y, toWater.x) - (float)Math.PI / 2f);
            f.origin = new Vec3(back.x, back.y, scene.GetTerrainHeight(back, true));
            string prefab = new[] { "fish_smoker_a", "fish_smoker_b", "fishnet_a" }.FirstOrDefault(GameEntity.PrefabExists);
            if (prefab == null) return;
            _pitch = GameEntity.Instantiate(scene, prefab, f);
            if (_pitch == null) return;
            Vec2 by = back + side * 2.5f;
            MatrixFrame nf = f;
            nf.origin = new Vec3(by.x, by.y, scene.GetTerrainHeight(by, true));
            if (GameEntity.PrefabExists("fishnet_a")) _pitchNet = GameEntity.Instantiate(scene, "fishnet_a", nf);
            _pitchAt = bank;
            _pitchHinted = false;
            Pitches++;
            LastPitch = $"({bank.x:F0},{bank.y:F0})";
            Log.Info($"fishing: a pitch at the bank {LastPitch} ahead of a rider");
        }

        private GameEntity _pitchNet;

        private void DropPitch()
        {
            try { _pitch?.Remove(0); _pitchNet?.Remove(0); } catch (Exception e) { Log.Info($"fishing: {e.Message}"); }
            _pitch = null;
            _pitchNet = null;
            _pitchAt = Vec2.Invalid;
        }

        private void Look(Agent me)
        {
            if (BattleSettings.AliveFishingSaddle && (me.MountAgent != null || _pitch != null) && !Interiors.Interiors.IsInside
                && Mission.Mode != MissionMode.Battle && Mission.Mode != MissionMode.Conversation && MobileParty.MainParty?.IsCurrentlyAtSea != true)
            {
                _looks++;
                Saddle(me);
            }
            else
            {
                if (BattleSettings.AliveFishingSaddle && me.MountAgent != null)
                {
                    _lookSkips++;
                    _lastSkip = Interiors.Interiors.IsInside ? "inside" : MobileParty.MainParty?.IsCurrentlyAtSea == true ? "the party at sea" : $"mission mode {Mission.Mode}";
                }
                if (_pitch != null && !BattleSettings.AliveFishingSaddle) DropPitch();
            }
            if (_spot != null && (_spot.GlobalPosition.AsVec2 - me.Position.AsVec2).Length > 30f) Drop();
            if (_spot != null || me.MountAgent != null || Interiors.Interiors.IsInside) return;
            if (Mission.Mode == MissionMode.Battle || Mission.Mode == MissionMode.Conversation) return;
            if (!WaterEdge(me.Position.AsVec2, 10f, out Vec2 bank, out Vec2 toWater)) return;
            Place(bank, toWater);
        }

        /// <summary>A point on land at the water's edge within range of p, and the way to the water.</summary>
        public bool WaterEdge(Vec2 p, float range, out Vec2 bank, out Vec2 toWater)
        {
            bank = Vec2.Invalid;
            toWater = Vec2.Zero;
            Scene scene = Mission.Scene;
            float best = float.MaxValue;
            for (int a = 0; a < 16; a++)
            {
                Vec2 dir = new Vec2((float)Math.Cos(a * Math.PI / 8), (float)Math.Sin(a * Math.PI / 8));
                Vec2 prev = p;
                for (float r = 2f; r <= range; r += 2f)
                {
                    Vec2 q = p + dir * r;
                    if (IsWater(scene, q))
                    {
                        if (r < best && !IsWater(scene, prev)) { best = r; bank = prev; toWater = dir; }
                        break;
                    }
                    prev = q;
                }
            }
            return bank.IsValid;
        }

        private static bool IsWater(Scene scene, Vec2 q)
        {
            float ground = scene.GetTerrainHeight(q, true);
            float water = scene.GetWaterLevelAtPosition(q, true, true);
            return water > -1000f && water > ground + 0.3f;
        }

        /// <summary>Whether there is water within range (camp fishing: sampled every 25 m).</summary>
        public bool WaterWithin(Vec2 p, float range)
        {
            Scene scene = Mission.Scene;
            for (int a = 0; a < 16; a++)
            {
                Vec2 dir = new Vec2((float)Math.Cos(a * Math.PI / 8), (float)Math.Sin(a * Math.PI / 8));
                for (float r = 10f; r <= range; r += 25f) if (IsWater(scene, p + dir * r)) return true;
            }
            return false;
        }

        private void Place(Vec2 bank, Vec2 toWater)
        {
            MatrixFrame f = MatrixFrame.Identity;
            f.rotation.RotateAboutUp((float)Math.Atan2(toWater.y, toWater.x) - (float)Math.PI / 2f);
            f.origin = new Vec3(bank.x, bank.y, Mission.Scene.GetTerrainHeight(bank, true));
            GameEntity e = GameEntity.Instantiate(Mission.Scene, "sp_npc_villager_fishing", f);
            if (e == null)
            {
                e = GameEntity.Instantiate(Mission.Scene, "sp_npc_villager_fishing", true);
                e?.SetGlobalFrame(in f);
            }
            if (e == null) { Log.Info("fishing: the native fishing point could not be instantiated"); return; }
            AnimationPoint p = MBExtensions.CollectScriptComponentsIncludingChildrenRecursive<AnimationPoint>(e).FirstOrDefault();
            if (p == null) { e.Remove(0); Log.Info("fishing: the native fishing point has no AnimationPoint"); return; }
            _spot = e;
            _point = p;
            Log.Info($"fishing: a fishing point at the water's edge ({bank.x:F0},{bank.y:F0})");
        }

        private void Drop()
        {
            if (!BattleSettings.AliveFishing) DropPitch();
            if (Active) Stop("left");
            if (_spot != null)
            {
                try { _spot.Remove(0); } catch (Exception e) { Log.Info($"fishing: {e.Message}"); }
                _spot = null;
                _point = null;
            }
        }

        /// <summary>Tests: a fishing point at the water's edge nearest the player (within range).</summary>
        public bool PlaceForTest(float range)
        {
            Agent me = Mission.MainAgent;
            if (me == null) return false;
            Drop();
            if (!WaterEdge(me.Position.AsVec2, range, out Vec2 bank, out Vec2 toWater))
            {
                Log.Info($"fishing: no water's edge within {range:F0} m of ({me.Position.x:F0},{me.Position.y:F0}) (ground {Mission.Scene.GetTerrainHeight(me.Position.AsVec2, true):F1}, water {Mission.Scene.GetWaterLevelAtPosition(me.Position.AsVec2, true, true):F1})");
                return false;
            }
            Place(bank, toWater);
            return _point != null;
        }

        // ---------------------------------------------------------------- fishing

        public bool Start(Agent me)
        {
            if (_point == null || me == null || _point.HasUser) return false;
            me.TeleportToPosition(_spot.GlobalPosition);
            me.UseGameObject(_point);
            Active = true;
            _startedAt = _t;
            LastQuality = Quality(_spot.GlobalPosition.AsVec2);
            _nextBite = _t + Interval();
            Log.Info($"fishing: started (quality {LastQuality:F2}, using the point: {_point.UserAgent == me})");
            return true;
        }

        private float _struckAt = float.MinValue;

        private float Interval() => MathF.Clamp(20f / Math.Max(0.1f, LastQuality) * (0.5f + (float)_rnd.NextDouble()), 8f, 60f);

        private void Fish(Agent me)
        {
            // The strike first: F is native's use key too, and the same press stands the player up from the point. Before, the "got
            // up" check below ended the fishing on every bite he struck at (run 20261105_151807: 1 bite, struck, 0 caught, "got up").
            // alive_fishing_strike_key: the use action by its binding (game key 13, keyboard or pad), as Gathering reads it; 0.1 read
            // the keyboard's F only, so a pad player's use button stood him up instead of striking.
            bool strike = BattleSettings.AliveFishingStrikeKey ? Mission.InputManager != null && Mission.InputManager.IsGameKeyPressed(13) : Input.IsKeyPressed(InputKey.F);
            if (_point != null && Biting && strike) { Strike(); _struckAt = _t; return; }
            if (_point != null && me.CurrentlyUsedGameObject != _point && _t < _struckAt + 1.5f && !_point.HasUser)
            {
                me.UseGameObject(_point);   // (the strike's press stood him up: back on the bank, still fishing)
                _startedAt = _t;
                return;
            }
            if (_point == null || (me.CurrentlyUsedGameObject != _point && _t > _startedAt + 2f)) { Stop("got up"); return; }
            if ((me.Position.AsVec2 - _spot.GlobalPosition.AsVec2).Length > 3f) { Stop("walked off"); return; }
            if (_biteUntil > 0f && _t >= _biteUntil)
            {
                Missed++;
                _biteUntil = 0f;
                InformationManager.DisplayMessage(new InformationMessage("It got away."));
            }
            if (_t >= _nextBite)
            {
                Bites++;
                _biteUntil = _t + BiteWindow;
                _nextBite = _t + BiteWindow + Interval();
                InformationManager.DisplayMessage(new InformationMessage("A bite! [F]", Colors.Yellow));
                Splash();
            }
        }

        /// <summary>The use key in time: a fish (tests call it on the bite).</summary>
        public bool Strike()
        {
            if (!Active || !Biting) return false;
            _biteUntil = 0f;
            ItemObject fish = MBObjectManager.Instance.GetObject<ItemObject>("fish");
            if (fish == null) return false;
            MobileParty.MainParty.ItemRoster.AddToCounts(fish, 1);
            Caught++;
            Fished(_spot.GlobalPosition.AsVec2);
            Hero.MainHero.AddSkillXp(DefaultSkills.Athletics, 2f);
            InformationManager.DisplayMessage(new InformationMessage($"You land a fish ({MobileParty.MainParty.ItemRoster.GetItemNumber(fish)} in your goods).", Colors.Green));
            return true;
        }

        /// <summary>Tests: the next bite now.</summary>
        public void BiteNow() => _nextBite = _t;

        private void Splash()
        {
            try
            {
                Vec3 at = _spot.GlobalPosition + _spot.GetGlobalFrame().rotation.f * 4f;
                at.z = Mission.Scene.GetWaterLevelAtPosition(at.AsVec2, true, true);
                MatrixFrame f = MatrixFrame.Identity;
                f.origin = at;
                GameEntity e = GameEntity.Instantiate(Mission.Scene, "flow_fish_a", f);
                if (e != null) _splashes.Add((e, _t + 3f));
            }
            catch (Exception) { }
            foreach (var s in _splashes.Where(s => _t > s.Until).ToList()) { s.Entity.Remove(0); _splashes.Remove(s); }
        }

        private readonly List<(GameEntity Entity, float Until)> _splashes = new List<(GameEntity, float)>();

        public void Stop(string why)
        {
            if (!Active) return;
            Active = false;
            _nextBite = float.MaxValue;
            _biteUntil = 0f;
            Agent me = Mission.MainAgent;
            if (me != null && me.IsActive() && me.IsUsingGameObject && me.CurrentlyUsedGameObject == _point) me.StopUsingGameObject(true);
            foreach (var s in _splashes) s.Entity?.Remove(0);
            _splashes.Clear();
            Log.Info($"fishing: stopped ({why}): {Caught} caught, {Missed} got away of {Bites} bites");
        }

        // ---------------------------------------------------------------- quality

        public float Quality(Vec2 at)
        {
            float q = 1f;
            float hour = CampaignTime.Now.CurrentHourInDay;
            if ((hour >= 4.5f && hour < 7.5f) || (hour >= 17.5f && hour < 20.5f)) q *= 2f;
            else if (hour >= 22f || hour < 3f) q *= 0.5f;
            CampaignTime.Seasons season = CampaignTime.Now.GetSeasonOfYear;
            if (season == CampaignTime.Seasons.Spring || season == CampaignTime.Seasons.Autumn) q *= 1.2f;
            else if (season == CampaignTime.Seasons.Winter) q *= 0.3f;
            if (Raining(at)) q *= 1.3f;
            if (_pressure.TryGetValue(Cell(at), out var p) && CampaignTime.Now.ToDays - p.Day < 1.0) q /= 1f + 0.3f * p.Count;
            return q;
        }

        private static bool Raining(Vec2 scene)
        {
            try
            {
                MapWeatherModel.WeatherEvent e = Campaign.Current.Models.MapWeatherModel.GetWeatherEventInPosition(LivingWorld.SceneToMap(scene));
                return e == MapWeatherModel.WeatherEvent.LightRain || e == MapWeatherModel.WeatherEvent.HeavyRain;
            }
            catch (Exception) { return false; }
        }

        private static string Cell(Vec2 at) => $"{(int)Math.Floor(at.x / 64f)}_{(int)Math.Floor(at.y / 64f)}";

        private void Fished(Vec2 at)
        {
            string k = Cell(at);
            double today = CampaignTime.Now.ToDays;
            _pressure[k] = _pressure.TryGetValue(k, out var p) && today - p.Day < 1.0 ? (p.Day, p.Count + 1) : (today, 1);
        }

        protected override void OnEndMission() => Drop();
    }

    /// <summary>"[F] Fish" at a fishing point by the water (the interaction framework).</summary>
    public class FishHandler : IInteractionHandler
    {
        public string Id => "fish";

        public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
        {
            verb = new TextObject("{=cwe_alive_fish}Fish");
            Fishing f = Fishing.Instance;
            if (!BattleSettings.AliveFishing || f == null || f.Active || f.Point == null) return false;
            return target is UsableMissionObject u && u == f.Point && player.MountAgent == null;
        }

        public bool Interact(Agent player, IFocusable target) => Fishing.Instance?.Start(player) == true;
    }

    /// <summary>"Send men fishing" in camp (ALIVE_WORLD.md 7.2): within 300 m of water, every 4 camp hours the men
    /// bring back fish, one for every 15 healthy men, by the water's quality (at least one). Off when camp breaks.</summary>
    public sealed class FishingBehavior : CampaignBehaviorBase
    {
        public const string OptionId = "cwe_camp_fishing";

        public static bool Fishers { get; private set; }
        public static int CampFish { get; private set; }
        private static float _hours;

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, AddMenus);
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, Hourly);
        }

        public override void SyncData(IDataStore dataStore) { }

        private void AddMenus(CampaignGameStarter st)
        {
            st.AddGameMenuOption(CampRest.CampMenu, OptionId, "{=!}{CWE_FISHERS}", Condition, Consequence, false, 1);
        }

        private static bool Condition(MenuCallbackArgs args)
        {
            args.optionLeaveType = GameMenuOption.LeaveType.Wait;
            MBTextManager.SetTextVariable("CWE_FISHERS", Fishers ? "Call the fishers back" : "Send men fishing");
            if (!BattleSettings.AliveFishing) return false;
            Agent me = Mission.Current?.MainAgent;
            return Fishers || (me != null && Fishing.Instance != null && Fishing.Instance.WaterWithin(me.Position.AsVec2, 300f));
        }

        private static void Consequence(MenuCallbackArgs args)
        {
            Fishers = !Fishers;
            _hours = 0f;
            InformationManager.DisplayMessage(new InformationMessage(Fishers ? "Some of the men take lines down to the water." : "The fishers come back to camp."));
            Log.Info($"fishing: camp fishers {(Fishers ? "out" : "back")}");
            Campaign.Current.CurrentMenuContext?.Refresh();
        }

        private static void Hourly()
        {
            if (!Fishers) return;
            if (Campaign.Current?.CurrentMenuContext?.GameMenu?.StringId != CampRest.CampMenu) { Fishers = false; return; }
            _hours += 1f;
            if (_hours < 4f) return;
            _hours = 0f;
            Agent me = Mission.Current?.MainAgent;
            float q = me != null && Fishing.Instance != null ? Fishing.Instance.Quality(me.Position.AsVec2) : 1f;
            int n = Math.Max(1, (int)Math.Round(MobileParty.MainParty.MemberRoster.TotalHealthyCount / 15f * q));
            ItemObject fish = MBObjectManager.Instance.GetObject<ItemObject>("fish");
            if (fish == null) return;
            MobileParty.MainParty.ItemRoster.AddToCounts(fish, n);
            CampFish += n;
            InformationManager.DisplayMessage(new InformationMessage($"The fishers bring back {n} fish.", Colors.Green));
            Log.Info($"fishing: camp fishers brought {n} fish (quality {q:F2})");
        }

        /// <summary>Tests: the menu option taken.</summary>
        public static void ToggleForTest() => Consequence(null);

        /// <summary>Tests: the fishers' four hours passed now.</summary>
        public static void HoursForTest(float hours)
        {
            for (int i = 0; i < (int)hours; i++) Hourly();
        }
    }
}
