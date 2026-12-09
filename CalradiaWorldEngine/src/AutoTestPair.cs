using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using TaleWorlds.Engine;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.Screens;
using Path = System.IO.Path;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// The pair harness (VISION: "every visual change is judged side by side with native's own scene at the same spot,
    /// camera and hour"; PLAN_LOOKS_FIDELITY_KCD2 section 6, Pairs). One request is
    /// <c>&lt;settlement id&gt;:&lt;spot&gt;:&lt;hour&gt;</c>; several are separated by ';'. A spot is a named camera in the
    /// settlement's NATIVE scene coordinates (pairs.tsv in the module folder: settlement_id, spot, scene_x, scene_y,
    /// scene_z, yaw_deg (compass, clockwise from +Y), pitch_deg (up positive), fov (vertical degrees)); the settlement's
    /// scene-to-world frame comes from pair_frames.tsv (tools/pairs/settlement_frames.py: world_xy = (tx, ty) +
    /// R(theta) . scene_xy, world_z = scene_z + dz, the builder's to_world convention).
    /// <list type="bullet">
    /// <item><b>Native half</b> -- autotest.txt <c>pair &lt;requests&gt;</c>: AutoTest opens a custom battle on the settlement's
    /// native scene (its civilian level_3 variant, the builder's VARIANT; "pairlevels:&lt;levels&gt;" overrides, "pairlevels:-"
    /// = the custom battle's default) at the first request's hour: native's own custom-battle atmosphere for that hour
    /// (BannerlordMissions.CreateAtmosphereInfoForMission: TOD_06_00 / TOD_12_00 / TOD_04_00 / TOD_03_00 / TOD_01_00
    /// _SemiCloudy at 6 / 12 / 15 / 18 / 22; any other hour gets the nearest of those by SetAtmosphereWithName here),
    /// then Scene.TimeOfDay = the exact hour. One launch per hour.</item>
    /// <item><b>World half</b> -- <c>livingnew &lt;id&gt; 1 pair:&lt;requests&gt;</c>: the open world over a new campaign; the hour is
    /// forced through the world clock (CampaignTicker.ForcedHour, as the snaps mode does; the atmosphere director
    /// follows it), parties are hidden, the player is put on the ground under the eye so streaming centres there, and
    /// the shot waits for NativeSettlementLoader.StreamComplete and an empty flora queue.</item>
    /// </list>
    /// Both halves put a free camera (MissionScreen.CustomCamera) at the eye with the yaw, pitch and fov, wait at least
    /// "pairdwell:N" seconds (20) for streaming and flora, and write screens/pair_&lt;id&gt;_&lt;spot&gt;_&lt;hour&gt;_&lt;native|world&gt;.png
    /// (plus a .txt with the eye and the mapped world eye). tools/pairs/run_pairs.ps1 runs both launches and composes
    /// the pairs.
    /// </summary>
    /// <summary>
    /// The pair harness's battle half lit as a campaign battle on that terrain is, not as a custom battle: native's
    /// custom battle uses fixed TOD presets (BannerlordMissions.CreateAtmosphereInfoForMission: TOD_06_00 at 6 ... and
    /// the nearest one for any other hour, so "09:00" was the 06:00 dawn preset, the warm low golden sun of the first
    /// Sargot countryside pairs). A campaign battle outside a settlement gets DefaultMapWeatherModel
    /// .GetSelectedAtmosphereId's semicloudy_field_battle (the weather files in rain or snow), interpolated at the
    /// campaign hour -- what our world shows there. Postfix: the interpolated file and the exact hour. "pairpreset" =
    /// the custom battle's presets as before.
    /// </summary>
    internal static class CampaignAtmospherePatch
    {
        public const string Name = "semicloudy_field_battle";
        public static bool Applied;

        public static void Apply(HarmonyLib.Harmony h)
        {
            if (h == null) return;
            try
            {
                var m = HarmonyLib.AccessTools.Method(typeof(BannerlordMissions), nameof(BannerlordMissions.CreateAtmosphereInfoForMission));
                if (m != null) h.Patch(m, postfix: new HarmonyLib.HarmonyMethod(typeof(CampaignAtmospherePatch), nameof(Postfix)));
                var o = HarmonyLib.AccessTools.Method(typeof(MissionState), nameof(MissionState.OpenNew));
                if (o != null) h.Patch(o, prefix: new HarmonyLib.HarmonyMethod(typeof(CampaignAtmospherePatch), nameof(OpenNewPrefix)));
            }
            catch (Exception e) { Log.Info($"pair: campaign atmosphere patch failed: {e.Message}"); }
        }

        public static bool CampaignMode;

        /// <summary>
        /// The custom battle in campaign mode (MissionInitializerRecord.PlayingInCampaignMode, read only by the engine):
        /// out of campaign mode the engine shows AtmosphereOnCampaign's named preset or, with none (AtmosphereInfo.IsValid
        /// = a non-empty AtmosphereName), the scene's own editor atmosphere -- the v3/v4 battle halves, every scene at
        /// its atmosphere.xml sun. In campaign mode it takes the interpolated file and the campaign's sun as for a town
        /// visit (the v4 town half: sun moved with the hour). "pairpreset" leaves the custom battle alone.
        /// </summary>
        private static void OpenNewPrefix(ref TaleWorlds.Core.MissionInitializerRecord rec)
        {
            if (!AutoTestPair.IsBattleHalf || AutoTest.Arguments.Contains("pairpreset") || rec.AtmosphereOnCampaign.InterpolatedAtmosphereName != Name) return;
            rec.PlayingInCampaignMode = true;
            CampaignMode = true;
            Log.Info($"pair: the battle half's mission opens in campaign mode ({rec.SceneName}): the engine applies {Name} and the campaign's sun");
        }

        private static void Postfix(ref AtmosphereInfo __result)
        {
            if (!AutoTestPair.IsBattleHalf || AutoTest.Arguments.Contains("pairpreset")) return;
            __result.AtmosphereName = "";
            __result.InterpolatedAtmosphereName = Name;
            // The campaign's sun, ambient, sky, fog and exposure for the hour (NativeCampaignSky): with the file name alone
            // the sun stayed at zero and each scene showed one fixed sun at every hour (v3 pairs, 2026-10-26).
            NativeCampaignSky.Fill(ref __result, AutoTestPair.NativeHour(), NativeCampaignSky.PairYear);
            Applied = true;
            Log.Info($"pair: the battle half gets the campaign's {Name} at {AutoTestPair.NativeHour():F2}: {NativeCampaignSky.Describe(__result)}");
        }

        /// <summary>The town half: the town centre's atmosphere at the launch's hour. The campaign clock stands at the new
        /// campaign's start, whatever the hour argument (that forces only our world's clock), so every native town shot
        /// had the start hour's sun.</summary>
        public static void ApplyTown(HarmonyLib.Harmony h)
        {
            if (h == null) return;
            try
            {
                var m = HarmonyLib.AccessTools.Method(typeof(TaleWorlds.CampaignSystem.GameComponents.DefaultMapWeatherModel), "GetAtmosphereModel");
                if (m != null) h.Patch(m, postfix: new HarmonyLib.HarmonyMethod(typeof(CampaignAtmospherePatch), nameof(TownPostfix)));
            }
            catch (Exception e) { Log.Info($"pair: town atmosphere patch failed: {e.Message}"); }
        }

        public static bool TownApplied;

        private static void TownPostfix(ref AtmosphereInfo __result)
        {
            if (!AutoTestPair.IsTownHalf) return;
            float year = (float)(TaleWorlds.CampaignSystem.CampaignTime.Now.ToSeasons % 4.0);
            NativeCampaignSky.Fill(ref __result, AutoTestPair.NativeHour(), year);
            TownApplied = true;
            Log.Info($"pair: the town half's atmosphere at {AutoTestPair.NativeHour():F2} (campaign clock {TaleWorlds.CampaignSystem.CampaignTime.Now.ToHours % 24.0:F2}), {__result.InterpolatedAtmosphereName}: {NativeCampaignSky.Describe(__result)}");
        }
    }

    /// <summary>
    /// DefaultMapWeatherModel.GetAtmosphereModel's sky for an hour and a point of the year, without a campaign clock
    /// (decompiled 2026-10-26, TaleWorlds.CampaignSystem): the sun sweeps altitude 0 -> 180 from sunrise (2:00) to sunset
    /// (22:00) at angle 50 x the season's snow factor; the environment multiplier from the sun sets the sun's colour,
    /// brightness, size and rays, the ambient, Mie and Rayleigh terms, the sky brightness, the fog and the exposure range.
    /// The interpolated file (InterpolatedAtmosphereName) supplies the rest at TimeInfo.TimeOfDay. Rain and snow are left
    /// as the caller had them.
    /// </summary>
    internal static class NativeCampaignSky
    {
        private const float Rise = 2f, Set = 22f, Day = 24f;

        /// <summary>The battle half's point of the year: "pairyear:Y" (0..4), else 1.02 (a new campaign's start, as the world half).</summary>
        public static float PairYear
        {
            get
            {
                string a = AutoTest.Arguments.FirstOrDefault(x => x.StartsWith("pairyear:"));
                return a != null && float.TryParse(a.Substring(9), NumberStyles.Float, CultureInfo.InvariantCulture, out float y) ? y : 1.02f;
            }
        }

        public static void Fill(ref AtmosphereInfo a, float hour, float yearProgress)
        {
            hour = ((hour % Day) + Day) % Day;
            float hn = hour / Day, rise = Rise / Day, set = Set / Day;
            float snow = SnowFactor(((yearProgress % 4f) + 4f) % 4f);
            bool moon;
            float alt, ang = 50f * snow;
            if (hn >= rise && hn < set) { moon = false; alt = MBMath.Lerp(0f, 180f, (hn - rise) / (set - rise)); }
            else
            {
                moon = true;
                float h = hn >= set ? hn - 1f : hn;
                float n = MBMath.ClampFloat((h - (set - 1f)) / (rise - (set - 1f)), 0f, 1f);
                alt = MBMath.Lerp(180f, 0f, n);
            }
            float env = Env(alt, ang);
            float mod = moon ? 0.001f : (env - 0.001f) / 0.999f * 0.999f + 0.001f;
            mod = Math.Max((float)Math.Pow(mod, 1.5), 0.001f);
            a.SunInfo.Altitude = alt;
            a.SunInfo.Angle = ang;
            a.SunInfo.Color = SunColor(env, moon);
            a.SunInfo.Brightness = Brightness(env, moon, false);
            a.SunInfo.Size = 0.1f + (1f - env) / 8f;
            a.SunInfo.RayStrength = Math.Min(Math.Max((float)Math.Sin(Math.Pow((env - 0.001f) / 0.999f, 0.4) * Math.PI / 2.0) - 0.15f, 0.01f), 0.5f);
            a.SunInfo.MaxBrightness = Brightness(1f, moon, true);
            a.AmbientInfo.EnvironmentMultiplier = Math.Max(mod * 0.5f, 0.001f);
            a.AmbientInfo.AmbientColor = Vec3.Vec3Min(new Vec3(0.15f, 0.3f, 0.5f) + new Vec3(mod / 3f, mod / 2f, mod / 1.5f), new Vec3(1f, 1f, 1f));
            a.AmbientInfo.MieScatterStrength = (1f + (1f - env)) * 10f;
            float x = (env - 0.001f) / 0.999f;
            a.AmbientInfo.RayleighConstant = Math.Min(Math.Max(1f - (float)Math.Sin(Math.Pow(x, 0.45) * Math.PI / 2.0) + (0.14f + x * 2f), 0.65f), 0.99f);
            a.SkyInfo.Brightness = moon ? 0.055f : Math.Min(Math.Max((float)Math.Sin(Math.Pow(x, 1.3) * (Math.PI / 2.0)) * 80f - 1f, 0.055f), 25f);
            a.FogInfo.Density = Math.Min((moon ? 0.5f : 0.4f) * (1f - env), 10f);
            a.FogInfo.Color = moon ? Vec3.Vec3Max(new Vec3(1f - env * 10f, 0.75f + env * 1.5f, 0.65f + env * 2f), new Vec3(0.55f, 0.59f, 0.6f))
                                   : new Vec3(1f - (1f - env) / 7f, 0.75f - env / 4f, 0.55f - env / 5f);
            a.FogInfo.Falloff = 1.48f;
            a.TimeInfo.TimeOfDay = hour;
            float since = ((hour - Rise) % Day + Day) % Day;
            a.TimeInfo.NightTimeFactor = Math.Min(Math.Max(since - (Set - Rise), 0f) / 0.1f, 1f);
            a.PostProInfo.MinExposure = MBMath.Lerp(-3f, -2f, ExposureCoefficient(hour));
            a.PostProInfo.MaxExposure = MBMath.Lerp(2f, 0f, mod);
            a.PostProInfo.BrightpassThreshold = MBMath.Lerp(0.7f, 0.9f, mod);
            a.PostProInfo.MiddleGray = 0.1f;
        }

        public static string Describe(AtmosphereInfo a) =>
            $"sun altitude {a.SunInfo.Altitude:F1} angle {a.SunInfo.Angle:F1} brightness {a.SunInfo.Brightness:F1}, sky {a.SkyInfo.Brightness:F1}, fog {a.FogInfo.Density:F2}, " +
            $"exposure {a.PostProInfo.MinExposure:F1}..{a.PostProInfo.MaxExposure:F1}, time {a.TimeInfo.TimeOfDay:F2}";

        private static float SnowFactor(float y)
        {
            if (y > 1.5f && y <= 3.5f) return MBMath.Map(y, 1.5f, 3.5f, 0f, 1f);
            if (y <= 1.5f) return MBMath.Map(y, 0f, 1.5f, 0.75f, 0f);
            return MBMath.Map(y, 3.5f, 4f, 1f, 0.75f);
        }

        private static float Env(float altitude, float angle)
        {
            float n = altitude / 180f * 2f;
            n = n > 1f ? 2f - n : n;
            n = (float)Math.Sqrt(Math.Max(0f, n));
            float c = MBMath.ClampFloat(n * (1f - angle / 90f), 0f, 1f);
            return MBMath.ClampFloat(Math.Min((float)Math.Sin(c * c) * 2f, 1f), 0f, 1f) * 0.999f + 0.001f;
        }

        private static Vec3 SunColor(float env, bool moon)
        {
            if (!moon)
            {
                float p = (float)Math.Pow(env, 0.3);
                return new Vec3(1f, 1f - (1f - p) / 2f, 0.9f - (1f - p) / 2.5f);
            }
            return Vec3.Vec3Max(new Vec3(0.85f - (float)Math.Pow(env, 0.4), 0.8f - (float)Math.Pow(env, 0.5), 0.8f - (float)Math.Pow(env, 0.8)), new Vec3(0.05f, 0.05f, 0.1f));
        }

        private static float Brightness(float env, bool moon, bool forceDay)
        {
            if (moon && !forceDay) return 0.2f;
            float b = (float)Math.Sin(Math.Pow((env - 0.001f) / 0.999f, 1.2) * (Math.PI / 2.0)) * 85f;
            return Math.Min(Math.Max(b, 0.2f), 35f);
        }

        private static float ExposureCoefficient(float hour)
        {
            float r = 0f;
            if (hour > Rise && hour < Rise + 2f) r = 1f - (hour - Rise) / 2f;
            if (hour < Set && hour > Set - 2f) r = (hour - (Set - 2f)) / 2f;
            if (hour > Set || hour < Rise) r = 1f;
            return r;
        }
    }

    public class AutoTestPair : MissionBehavior
    {
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public struct Request
        {
            public string Id, Spot, HourText;
            public float Hour;
            /// <summary>A variant of the shot (world half): "id:spot:hour:tag:word:word", the tag in the shot's name and the
            /// words "sun=B,E" (as pairsun:B,E, this shot only) or "set=key=value" (a battle_settings value from this shot
            /// until the next) -- several looks at one spot from one load.</summary>
            public string Tag;
            public string[] Words;
            public string Stem => $"{Id}_{Spot}_{HourText}" + (Tag != null ? "_" + Tag : "");
            public override string ToString() => $"{Id}:{Spot}:{HourText}" + (Tag != null ? ":" + Tag : "");
        }

        public struct Spot
        {
            public string Id, Name;
            public Vec3 Scene;
            public float Yaw, Pitch, Fov;
            /// <summary>scene_z written "g+1.7": the eye that many metres above the ground under it, read in game in each
            /// half (scenes without a harvest, battle terrains); NaN = scene_z is the eye's height.</summary>
            public float AboveGround;
            /// <summary>(12-02) the ninth column "look:X,Y[,Z]" in the spot's own coordinates: the subject the shot is for. When set,
            /// the world half aims the camera at it from clear ground 20-80 m out (Gameplay/Tests/ShotAimRules); x, y and yaw are
            /// only where the search starts. NaN = none.</summary>
            public float LookX, LookY, LookZ, LookMin, LookMax;
            public bool HasLook => !float.IsNaN(LookX);

            public Vec3 OnGround(Scene scene, Vec3 eye)
            {
                if (!float.IsNaN(AboveGround) && scene != null) eye.z = scene.GetTerrainHeight(eye.AsVec2, true) + AboveGround;
                return eye;
            }
        }

        /// <summary>The settlement of a pair id: "town_B4@gate" is a second frame and spot set at town_B4 (another native
        /// scene, or the settlement's own when its plain id already holds an identity frame); the part before '@' is where
        /// the run starts and what streaming is waited for.</summary>
        public static string SettlementOf(string id) => id.Split('@')[0];

        public struct Frame
        {
            public string Id, SceneName;
            public float ThetaDeg, Tx, Ty, Dz;
            /// <summary>The builder's to_world: world_xy = (tx, ty) + R(theta) . scene_xy, world_z = scene_z + dz.</summary>
            public Vec3 ToWorld(Vec3 s)
            {
                double t = ThetaDeg * Math.PI / 180.0, c = Math.Cos(t), sn = Math.Sin(t);
                return new Vec3((float)(Tx + c * s.x - sn * s.y), (float)(Ty + sn * s.x + c * s.y), s.z + Dz);
            }
            /// <summary>A compass yaw in the scene (clockwise from +Y) in the world: the scene is turned counter-clockwise by theta.</summary>
            public float YawToWorld(float yawDeg) => yawDeg - ThetaDeg;
        }

        /// <summary>The native half as a custom battle on a native scene (the mode word "pair"; run_pairs -BattleNative, one
        /// launch per scene and hour). Never launched before 2026-10-25 (the "never rendered" first run had no native half
        /// at all); since then it finishes deployment itself and uses no levels on battle terrains. Not yet run.</summary>
        public static bool IsBattleHalf => AutoTest.Mode == "pair";
        /// <summary>The native half in native's own town: "livingnew &lt;id&gt; 1 nativetown pair:&lt;requests&gt;" -- the settlement
        /// entered natively and its town centre opened, townsfolk and all (NativeCeiling.EnterTownCentre).</summary>
        public static bool IsTownHalf => AutoTest.Mode == "livingnew" && AutoTest.Arguments.Contains("nativetown") && AutoTest.Arguments.Any(a => a.StartsWith("pair:"));
        public static bool IsNativeHalf => IsBattleHalf || IsTownHalf;
        /// <summary>The world half: a livingnew run with a "pair:" argument.</summary>
        public static bool IsWorldHalf => (AutoTest.Mode == "livingnew" || AutoTest.Mode == "living") && !AutoTest.Arguments.Contains("nativetown") && AutoTest.Arguments.Any(a => a.StartsWith("pair:"));
        /// <summary>True from the harness' creation until its last shot (NativeCeiling waits for it).</summary>
        public static bool Running { get; private set; }

        /// <summary>(Set here: OnBehaviorInitialize is not called for a behaviour added at mission set-up.)</summary>
        public AutoTestPair()
        {
            Running = true;
            // The world half holds the campaign from its first tick, not from the first spot's forced hour: the harness
            // waits for the world and the sky to settle first, and a looter band met the player in that minute (v9-on,
            // build 51: "You are taken captive by Looters" in market_9's shot).
            if (IsWorldHalf) Gameplay.Context.OpenWorldCampaignContext.TestHold = true;
        }

        public static List<Request> Requests()
        {
            string list = IsBattleHalf
                ? (AutoTest.Arguments.Length > 0 ? AutoTest.Arguments[0] : "")
                : AutoTest.Arguments.FirstOrDefault(a => a.StartsWith("pair:")) ?? "";
            if (list.StartsWith("pair:")) list = list.Substring(5);
            var requests = new List<Request>();
            foreach (string item in list.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] f = item.Split(':');
                if (f.Length < 3) continue;
                if (!float.TryParse(f[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float hour)) continue;
                requests.Add(new Request { Id = f[0], Spot = f[1], HourText = f[2], Hour = hour, Tag = f.Length > 3 ? f[3] : null, Words = f.Skip(4).ToArray() });
            }
            return requests;
        }

        private static string DataFile(string name)
        {
            string own = Path.Combine(ModulePaths.Own, name);
            return File.Exists(own) ? own : Path.Combine(WorldData.Root, name);
        }

        public static Dictionary<string, Frame> Frames()
        {
            var frames = new Dictionary<string, Frame>();
            string path = DataFile("pair_frames.tsv");
            if (!File.Exists(path)) return frames;
            foreach (string line in File.ReadAllLines(path))
            {
                if (line.StartsWith("#") || line.Trim().Length == 0) continue;
                string[] f = line.Split('\t');
                if (f.Length < 6) continue;
                var inv = CultureInfo.InvariantCulture;
                frames[f[0]] = new Frame
                {
                    Id = f[0], SceneName = f[1], ThetaDeg = float.Parse(f[2], inv), Tx = float.Parse(f[3], inv), Ty = float.Parse(f[4], inv), Dz = float.Parse(f[5], inv),
                };
            }
            return frames;
        }

        public static List<Spot> Spots()
        {
            var spots = new List<Spot>();
            string path = DataFile("pairs.tsv");
            if (!File.Exists(path)) return spots;
            foreach (string line in File.ReadAllLines(path))
            {
                if (line.StartsWith("#") || line.Trim().Length == 0) continue;
                string[] f = line.Split('\t');
                if (f.Length < 8) continue;
                var inv = CultureInfo.InvariantCulture;
                try
                {
                    bool g = f[4].StartsWith("g", StringComparison.OrdinalIgnoreCase);
                    Gameplay.Tests.ShotAimRules.TryParseLook(f.Length > 8 ? f[8] : null, out float lx, out float ly, out float lz, out float lmin, out float lmax);
                    spots.Add(new Spot
                    {
                        Id = f[0], Name = f[1],
                        Scene = new Vec3(float.Parse(f[2], inv), float.Parse(f[3], inv), g ? 0f : float.Parse(f[4], inv)),
                        Yaw = float.Parse(f[5], inv), Pitch = float.Parse(f[6], inv), Fov = float.Parse(f[7], inv),
                        AboveGround = g ? float.Parse(f[4].Substring(1), NumberStyles.Float, inv) : float.NaN,
                        LookX = lx, LookY = ly, LookZ = lz, LookMin = lmin, LookMax = lmax,
                    });
                }
                catch (FormatException)
                {
                }
            }
            return spots;
        }

        /// <summary>The native half's scene: the first request's settlement's, from pair_frames.tsv.</summary>
        public static string NativeScene()
        {
            var requests = Requests();
            if (requests.Count == 0) return null;
            return Frames().TryGetValue(requests[0].Id, out Frame f) ? f.SceneName : null;
        }

        /// <summary>The native half's hour: the first request's (the custom battle takes one hour per launch).</summary>
        public static float NativeHour()
        {
            var requests = Requests();
            return requests.Count > 0 ? requests[0].Hour : 12f;
        }

        /// <summary>The native half's scene levels: the builder's peacetime variant unless "pairlevels:" says otherwise.</summary>
        public static string NativeLevels()
        {
            string arg = AutoTest.Arguments.FirstOrDefault(a => a.StartsWith("pairlevels:"));
            // A battle terrain has no upgrade levels: the custom battle's default ("civilian level_3" would hide nothing
            // there at best). Settlement scenes: the builder's peacetime variant.
            if (arg == null) return (NativeScene() ?? "").StartsWith("battle_terrain") ? "" : "civilian level_3";
            string v = arg.Substring(11).Replace('_', ' ').Replace("level ", "level_");
            return v == "-" ? "" : v;
        }

        /// <summary>Native's custom-battle hour anchors (BannerlordMissions.CreateAtmosphereInfoForMission) and their atmospheres.</summary>
        private static readonly (int Hour, string Name)[] NativeAnchors =
        {
            (6, "TOD_06_00_SemiCloudy"), (12, "TOD_12_00_SemiCloudy"), (15, "TOD_04_00_SemiCloudy"), (18, "TOD_03_00_SemiCloudy"), (22, "TOD_01_00_SemiCloudy"),
        };

        public static (int Hour, string Name) NearestAnchor(float hour)
        {
            (int, string) best = NativeAnchors[0];
            float bestD = 99f;
            foreach (var a in NativeAnchors)
            {
                float d = Math.Min(Math.Abs(a.Hour - hour), 24f - Math.Abs(a.Hour - hour));
                if (d < bestD) { bestD = d; best = a; }
            }
            return best;
        }

        private readonly List<Request> _requests = Requests();
        private readonly Dictionary<string, Frame> _frames = Frames();
        private readonly List<Spot> _spots = Spots();
        private readonly float _dwell = AutoTest.Arguments.Where(a => a.StartsWith("pairdwell:"))
            .Select(a => float.TryParse(a.Substring(10), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : 20f).DefaultIfEmpty(20f).First();
        private const float MaxWait = 120f, StartDelay = 6f, AfterShot = 2.5f;
        // "pairtiles[:N]" (world half, light_tiles on): a shot also waits until no probe tile within the baker's reach of the eye is
        // left to bake and the window has swapped the last one in, at most N s (300) -- a light shot taken while its tiles bake reads
        // the open-sky probe there (11-11 tile-fill pair: the off arm's walls 0.87x native where the fully baked run read 0.59x).
        // The shot's .txt gets the tile census either way.
        private readonly float _tilesWait = AutoTest.Arguments.Where(a => a == "pairtiles" || a.StartsWith("pairtiles:", StringComparison.Ordinal))
            .Select(a => a.Length > 10 && float.TryParse(a.Substring(10), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : 300f).DefaultIfEmpty(0f).First();
        private bool TilesWatched => _tilesWait > 0f && !IsNativeHalf && BattleSettings.LightTiles && Gameplay.World.PrtWindow.Active
                                     && !Gameplay.World.PrtWindow.Failed && !Gameplay.World.ProbeTiles.Failed;
        private float _deployedAt = -1f;
        private bool _deployFinishRequested;

        private float _t, _local = -1f;
        private int _k = -1;
        private bool _placed, _shot, _done, _hourSet, _atmosphereSet;
        private Camera _cam;
        private const float PlayerBehind = 7f;   // m behind the eye the player stands (a rider is ~2.5 m long, the fov up to 65 deg)
        private MissionScreen _screen;
        private Vec3 _eye;
        private float _eyeYaw, _eyePitch, _eyeFov;

        // "seasonshots": after a variant's season=N, a shot every 3 s for 75 s (how long the ground is wrong during a first switch).
        private int _seasonShotsLeft, _seasonShotNo;
        private float _seasonShotWait;
        private void SeasonShots(float dt)
        {
            if (_seasonShotsLeft <= 0 || (_seasonShotWait -= dt) > 0f) return;
            _seasonShotWait = 3f;
            _seasonShotsLeft--;
            string name = $"ride_season_{++_seasonShotNo:D3}";
            Utilities.TakeScreenshotAsPng(System.IO.Path.Combine(WorldData.Root, "screens", name + ".png"));
            Record($"  {name} at {DateTime.Now:HH:mm:ss.fff}");
        }

        // "blinkshots[:N[:S]]": after each spot's shot, N more (default 20) every S seconds (default 0.5) with the camera still,
        // <stem>_bNN.png: what blinks between frames at that spot (build 65's trees past ~50 m, the user's play 2026-11-03).
        // The spot waits for the burst. Each shot stalls its frame (~1.1 s for a 2560x1600 png) and that frame's dt counts toward
        // S, so the real spacing is about max(S, 1.1-1.5 s): 0.5 s asks for "every frame after a shot's stall".
        private int _blinkLeft, _blinkNo;
        private float _swapShotUntil;
        private float _blinkWait, _blinkEvery;
        private string _blinkStem;
        private void BlinkShots(float dt)
        {
            if (_blinkLeft <= 0 || (_blinkWait -= dt) > 0f) return;
            _blinkWait = _blinkEvery;
            _blinkLeft--;
            SetCamera();
            string name = $"{_blinkStem}_b{++_blinkNo:D2}";
            Utilities.TakeScreenshotAsPng(Path.Combine(WorldData.Root, "screens", name + ".png"));
            Record($"  {name} at {DateTime.Now:HH:mm:ss.fff}, camera ({_eye.x:F1},{_eye.y:F1},{_eye.z:F1})");
        }

        public override void OnMissionTick(float dt)
        {
            SeasonShots(dt);
            BlinkShots(dt);
            if (_done) return;
            _t += dt;
            try
            {
                if (_k < 0)
                {
                    // The battle half: a custom battle opens in its deployment phase (its own camera and screen). Every
                    // other custom-battle test finishes it (AutoTestMission, AutoTestNative); this one never did, and the
                    // mission would sit in deployment under the shots. Finish it, then settle StartDelay s after.
                    if (IsBattleHalf && _deployedAt < 0f)
                    {
                        if (!Mission.IsDeploymentFinished)
                        {
                            if (_t > 3f && !_deployFinishRequested)
                            {
                                _deployFinishRequested = true;
                                Mission.GetMissionBehavior<DeploymentHandler>()?.FinishDeployment();
                                Record("  native battle: deployment finished by the harness");
                            }
                            if (_t < 60f) return;
                            Record("  native battle: still in deployment after 60 s; going on");
                        }
                        _deployedAt = _t;
                    }
                    if (IsBattleHalf && _t < _deployedAt + StartDelay) return;
                    // After the frame measurement when the run has one (worldtown / nativetown): no shot inside it.
                    if (_t < StartDelay || Gameplay.Tests.NativeCeiling.Running) return;
                    Record($"pair: {(IsNativeHalf ? "native" : "world")} half, scene {Mission.SceneName}, {_requests.Count} request(s): {string.Join("; ", _requests)}; " +
                           $"{_spots.Count} spot(s), {_frames.Count} frame(s), dwell {_dwell:F0} s");
                    // A pair word with 0 stops answers nothing: fail it at once instead of running on (referee run 3's first
                    // try, 20261128_191005, loaded a world with a missing stops file and took no shot).
                    if (_requests.Count == 0)
                    {
                        Record("pair: FAIL 0 requests (empty pair: word, or pairs.tsv / its stops file missing): nothing to shoot");
                        Finish();
                        return;
                    }
                    if (IsBattleHalf) NativeSetUp();
                    else if (IsTownHalf)
                    {
                        Record($"  native town: the town centre's atmosphere at {NativeHour():F2}{(CampaignAtmospherePatch.TownApplied ? "" : " NOT applied (the campaign's start hour)")}, {Mission.Agents.Count(a => a.IsHuman)} people");
                        if (_requests.Any(r => Math.Abs(r.Hour - NativeHour()) > 0.01f))
                            Record("  WARNING: the town half takes one hour per launch (the atmosphere is set when the town centre opens); run_pairs launches one per hour");
                    }
                    // "boundsaudit": the occlusion flicker's comparison -- native's own scene's entity boxes (hierarchy, staleness,
                    // flags), the same audit dn:flickocc makes of our pieces (Gameplay/World/BoundsAudit).
                    if (IsNativeHalf && AutoTest.Arguments.Contains("boundsaudit"))
                    {
                        try
                        {
                            var roots = Gameplay.World.BoundsAudit.SceneRoots(Mission.Scene);
                            Record($"  bounds audit, native scene {Mission.SceneName} ({roots.Count} roots): as loaded -- {Gameplay.World.BoundsAudit.Audit(roots, false)}");
                            Record($"  bounds audit, native scene: recomputed -- {Gameplay.World.BoundsAudit.Audit(roots, true)}");
                        }
                        catch (Exception e) { Record($"  bounds audit failed: {e.GetType().Name}: {e.Message}"); }
                    }
                    Next();
                    return;
                }
                if (_k >= _requests.Count) { if (Glide(dt)) return; Finish(); return; }
                _local += dt;
                if (!_placed) { Place(); return; }
                // Held every frame: the free camera at the eye, the player and mount out of the picture, the hour.
                SetCamera();
                HidePlayer(true);
                // (A custom battle in the campaign's sky keeps the one evaluated in BattleSky: the TimeOfDay setter would
                // re-upload the scene's own atmosphere.)
                if (IsNativeHalf && !(IsBattleHalf && _battleSky)) Mission.Scene.TimeOfDay = _requests[_k].Hour;
                if (IsNativeHalf) HoldPrt();
                if (!_shot && _pairFrames && _local >= _dwell - 15f) PairFrame();
                if (!_shot)
                {
                    bool ready = Ready(out string why);
                    if (_local >= _dwell && (ready || _local >= (TilesWatched ? Math.Max(MaxWait, _tilesWait) : MaxWait)))
                    {
                        // The UI goes a frame before the capture (a layer renders once more after it is suspended).
                        if (!_uiHidden)
                        {
                            if (_aimSpot.HasValue)
                            {
                                // the rocks, buildings and bodies round a far spot stream in after the placing: aim again on them
                                Spot s = _aimSpot.Value; _aimSpot = null;
                                if (!AimAtSubject(_requests[_k], _aimFrame, s)) { _shot = true; _shotAt = _local; return; }
                                SetCamera();
                                return;   // a frame on the new camera before the UI goes
                            }
                            if (IsBattleHalf && _battleSky) BattleSky(_requests[_k].Hour);   // once more, a frame before the shot
                            if (!ready) Record($"  not ready after {_local:F0} s ({why}); shooting anyway");
                            HideUi(true);
                            _hudWait = 3;
                            return;
                        }
                        // (12-02, vc16 tour 20261202_150928: the HUD stayed in every shot one frame after the fade) the renderer runs a
                        // frame or two behind the tick: three frames with the UI gone before the capture
                        if (_hudWait-- > 0) return;
                        if (!_hudListed) { _hudListed = true; Record("  " + Gameplay.Tests.ShotHud.Describe()); }
                        if (_pairFrames) PairFrameLine();
                        if (_waterLine && !IsNativeHalf && Gameplay.World.WaterField.Active) WaterLine();
                        Shoot();
                    }
                    return;
                }
                if (_local >= _shotAt + 0.3f) HideUi(false);
                // (a blink burst keeps the camera here until its last shot: Next() used to move on after AfterShot, mid-burst)
                if (_local >= _shotAt + AfterShot && _blinkLeft <= 0 && !(Gameplay.World.PrtWindow.Capturing && _local < _swapShotUntil)) Next();
            }
            catch (Exception e)
            {
                Record($"pair: {_requests.ElementAtOrDefault(_k)} failed: {e.GetType().Name}: {e.Message}");
                Next();
            }
        }

        // "pairframes": frame times over the last 15 s of each dwell, with the video memory, in the log.
        private readonly bool _pairFrames = AutoTest.Arguments.Contains("pairframes");
        private readonly List<double> _pairMs = new List<double>();
        private readonly System.Diagnostics.Stopwatch _pairClock = new System.Diagnostics.Stopwatch();
        private void PairFrame()
        {
            if (_pairClock.IsRunning) _pairMs.Add(_pairClock.Elapsed.TotalMilliseconds);
            _pairClock.Restart();
        }

        private void PairFrameLine()
        {
            _pairClock.Reset();
            if (_pairMs.Count > 0)
            {
                _pairMs.Sort();
                Record($"  pairframes {_requests[_k]}: {_pairMs.Count} frames, mean {_pairMs.Average():F1} ms, p50 {_pairMs[_pairMs.Count / 2]:F1}, p90 {_pairMs[_pairMs.Count * 9 / 10]:F1}, worst {_pairMs[_pairMs.Count - 1]:F1}; {Gameplay.World.SeasonGpuLog.Now()}");
            }
            _pairMs.Clear();
        }

        // "pairwater": the field's water under the camera and at the view's middle, at each shot.
        private readonly bool _waterLine = AutoTest.Arguments.Contains("pairwater");

        /// <summary>The water the field holds under the camera and where the view's middle meets the ground, at each shot (a
        /// water pair's proof that its spot has the water it is about; water-rivers-2, 2026-11-22).</summary>
        private void WaterLine()
        {
            string At(float x, float y)
            {
                float level = Gameplay.World.WaterField.LevelAt(x, y, out int cls);
                return $"({x:F1},{y:F1}) class {cls} level {level:F2}, ground {Mission.Scene.GetTerrainHeight(new Vec2(x, y), true):F2}";
            }
            double yaw = _eyeYaw * Math.PI / 180.0, pitch = _eyePitch * Math.PI / 180.0;
            var dir = new Vec3((float)(Math.Sin(yaw) * Math.Cos(pitch)), (float)(Math.Cos(yaw) * Math.Cos(pitch)), (float)Math.Sin(pitch));
            string middle = "no ground within 800 m";
            for (float t = 2f; t < 800f; t += 1f)
            {
                Vec3 p = _eye + dir * t;
                float water = Gameplay.World.WaterField.LevelAt(p.x, p.y, out int c);
                float ground = Mission.Scene.GetTerrainHeight(p.AsVec2, true);
                if (p.z > ground && !(!float.IsNaN(water) && p.z <= water) && !(c == Gameplay.World.WaterField.Sea && p.z <= Mission.Scene.GetWaterLevel())) continue;
                middle = $"{At(p.x, p.y)}, {t:F0} m off";
                break;
            }
            Record($"  water {_requests[_k]}: sea {Mission.Scene.GetWaterLevel():F2}; under the camera {At(_eye.x, _eye.y)}; mid-view {middle}");
        }

        // "pairglide:x0,y0,x1,y1,up,speed" (world coordinates), after the last shot: PairGlide's ride, `up` m over the ground or the water.
        private readonly PairGlide _glide = PairGlide.Parse(AutoTest.Arguments);
        private bool _glideOn;
        private readonly System.Diagnostics.Stopwatch _glideClock = new System.Diagnostics.Stopwatch();

        private bool Glide(float dt)
        {
            if (_glide == null || IsNativeHalf) return false;
            if (!_glideOn) { _glideOn = true; ApplyVariantSettings(default(Request)); }
            double ms = _glideClock.IsRunning ? _glideClock.Elapsed.TotalMilliseconds : double.NaN;
            _glideClock.Restart();
            PairGlide.Step s = _glide.Tick(dt, ms);
            if (s.WindowClosed && s.Ms.Length > 0)
                Record($"  pairglide pass {s.Pass} ({(_glide.Key == null ? "as set" : _glide.Key + "=" + s.Value)}) {s.From:F0}-{s.To:F0} m: {s.Ms.Length} frames, mean {s.Ms.Average():F2} ms, " +
                       $"p50 {s.Ms[s.Ms.Length / 2]:F2}, p95 {s.Ms[s.Ms.Length * 95 / 100]:F2}, p99 {s.Ms[s.Ms.Length * 99 / 100]:F2}, worst {s.Ms[s.Ms.Length - 1]:F1}");
            if (s.Over) return false;
            if (s.PassStarted)
            {
                HideUi(true);
                string value = _glide.Values[_glide.Pass];
                if (value != null) BattleSettings.Override(_glide.Key, value);
                Record($"  pairglide pass {_glide.Pass}: {(value == null ? "as set" : _glide.Key + " = " + value)}, {PairGlide.Settle:F0} s settle");
            }
            float water = float.NaN;
            if (Gameplay.World.WaterField.Active) water = Gameplay.World.WaterField.LevelAt(s.X, s.Y, out int cls);
            float z = Math.Max(Mission.Scene.GetTerrainHeight(new Vec2(s.X, s.Y), true), Mission.Scene.GetWaterLevel());
            if (!float.IsNaN(water)) z = Math.Max(z, water);
            _eye = new Vec3(s.X, s.Y, z + _glide.Up);
            _eyeYaw = (float)(Math.Atan2(_glide.X1 - _glide.X0, _glide.Y1 - _glide.Y0) * 180.0 / Math.PI);
            _eyePitch = -12f;
            _eyeFov = 60f;
            SetCamera();
            HidePlayer(true);
            Agent me = Mission.MainAgent;
            if (me != null && me.IsActive()) me.TeleportToPosition(new Vec3(s.X, s.Y, z + Math.Max(0.5f, _glide.Up - 2f)));
            return true;
        }

        private float _shotAt;
        private float _envmapAt = -1f;
        private string _envmapNote = "";
        /// <summary>Seconds after the probe refresh before the shot: the render (about 0.3 s) and the engine's blend of the new
        /// envmap into the old (handle_blended_envmap).</summary>
        private const float EnvmapSettle = 6f;

        /// <summary>
        /// "pairprt:X" (native halves): the scene's baked GI scaled by X, every frame. The scene properties prt_multiplier
        /// (scene+0x77C) and prt_point_light_multiplier (+0x780) are floats the xscene reader 0x1BEB60 stores beside
        /// fog_start_distance (+0x770). pairprt:0 = native without its probe grid's light: the B4.4 check of how much of
        /// native's darker look is baked GI (tools/re/PRT_BAKED_GI.md), without touching the user's engine config.
        /// </summary>
        private void HoldPrt()
        {
            if (_prtWanted == null)
            {
                string a = AutoTest.Arguments.FirstOrDefault(x => x.StartsWith("pairprt:", StringComparison.Ordinal));
                _prtWanted = a != null && float.TryParse(a.Substring(8), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : float.NaN;
            }
            if (float.IsNaN(_prtWanted.Value) || Mission.Scene == null) return;
            IntPtr s = Gameplay.World.AtmosphereBlock.Ptr(Mission.Scene);
            if (s == IntPtr.Zero) return;
            if (float.IsNaN(_prtBefore))
            {
                _prtBefore = Gameplay.World.AtmosphereBlock.ReadFloat(s + PrtMultiplier);
                _prtPointBefore = Gameplay.World.AtmosphereBlock.ReadFloat(s + PrtPointMultiplier);
                Record($"  pairprt: the scene's prt_multiplier {_prtBefore:F3}, prt_point_light_multiplier {_prtPointBefore:F3} -> {_prtWanted.Value:F3} (held every frame)");
            }
            Gameplay.World.AtmosphereBlock.WriteFloat(s + PrtMultiplier, _prtWanted.Value);
            Gameplay.World.AtmosphereBlock.WriteFloat(s + PrtPointMultiplier, _prtWanted.Value);
        }

        private const int PrtMultiplier = 0x77C, PrtPointMultiplier = 0x780;
        private float? _prtWanted;
        private float _prtBefore = float.NaN, _prtPointBefore = float.NaN;

        private void Next()
        {
            _k++;
            _local = 0f;
            _placed = _shot = false;
            _envmapAt = -1f;
            // (past the last shot the tick runs the ride first; a ride that threw comes here again and ends)
            if (PairGlide.Ends(_k, _requests.Count, _glide != null && !IsNativeHalf)) Finish();
        }

        /// <summary>The native half's hour: the record already carries native's own atmosphere for an anchor hour; any other
        /// hour gets the nearest anchor's atmosphere once, then the exact time of day.</summary>
        private void NativeSetUp()
        {
            float hour = NativeHour();
            var anchor = NearestAnchor(hour);
            bool exact = Math.Abs(anchor.Hour - hour) < 0.01f;
            if (CampaignAtmospherePatch.Applied)
            {
                // The campaign's own atmosphere for a field battle here, put on the running mission (BattleSky): the custom
                // battle itself ignores its AtmosphereInfo and shows the scene's editor atmosphere.
                Mission.Scene.TimeOfDay = hour;
                // The engine applies the campaign sky itself in campaign mode (OpenNewPrefix); "pairbattlesky" also writes it
                // by hand on the running mission (BattleSky), the fallback if campaign mode does not take.
                _battleSky = AutoTest.Arguments.Contains("pairbattlesky") && BattleSky(hour);
                Record($"  native hour {hour:F2}: {(_battleSky ? $"the campaign's field-battle sky put on the mission by hand ({CampaignAtmospherePatch.Name} at {hour:F2} with the campaign's sun and day ambient)" : CampaignAtmospherePatch.CampaignMode ? $"campaign mode: the engine's {CampaignAtmospherePatch.Name} at {hour:F2} and the campaign's sun" : "NOT in campaign mode: the scene's own editor atmosphere")}; " +
                       $"block sun altitude {Gameplay.World.AtmosphereBlock.ReadFloat(Gameplay.World.AtmosphereBlock.Ptr(Mission.Scene) + Gameplay.World.AtmosphereBlock.SunAltitude):F2}, " +
                       $"angle {Gameplay.World.AtmosphereBlock.ReadFloat(Gameplay.World.AtmosphereBlock.Ptr(Mission.Scene) + Gameplay.World.AtmosphereBlock.SunAngle):F2}; \"pairpreset\" = the custom battle's TOD presets");
            }
            else if (!exact)
            {
                Mission.Scene.SetAtmosphereWithName(anchor.Name);
                _atmosphereSet = true;
            }
            if (!CampaignAtmospherePatch.Applied) Mission.Scene.TimeOfDay = hour;
            if (!CampaignAtmospherePatch.Applied) Record($"  native hour {hour:F2}: atmosphere {anchor.Name} ({(exact ? "the custom battle's own for this hour" : $"nearest anchor {anchor.Hour}:00, set here")}), " +
                   $"Scene.TimeOfDay {Mission.Scene.TimeOfDay:F2}, scene levels \"{NativeLevels()}\"");
            if (_requests.Any(r => Math.Abs(r.Hour - hour) > 0.01f))
                Record("  WARNING: the native half takes one hour per launch; requests at other hours are shot at the first request's hour");
            // A 1v1 custom battle: it must not end (the lone enemy dies or wanders) and nobody may fight in the frame.
            Mission.GetMissionBehavior<BattleEndLogic>()?.ChangeCanCheckForEndCondition(false);
            Mission.Boundaries.Clear();
            Agent me = Mission.MainAgent;
            foreach (Agent other in Mission.Agents.ToList())
            {
                if (me != null && (other == me || other == me.MountAgent)) continue;
                if (other.IsActive()) other.FadeOut(true, true);
            }
        }

        private bool _battleSky;

        /// <summary>
        /// The battle half: semicloudy_field_battle evaluated at the hour on the running mission (CultureAtmospheres
        /// .LoadAndEvaluate), then the campaign's sun (altitude and angle; the file's own rotation), as a campaign battle's
        /// AtmosphereInfo gives it (NativeCampaignSky), and its day environment multiplier, with the sky, sun and skybox
        /// redone at the next render copy. Called at set-up and again before each shot.
        /// </summary>
        private bool BattleSky(float hour)
        {
            try
            {
                Scene scene = Mission.Scene;
                if (!Gameplay.World.CultureAtmospheres.LoadAndEvaluate(scene, CampaignAtmospherePatch.Name, hour)) return false;
                var info = new AtmosphereInfo();
                NativeCampaignSky.Fill(ref info, hour, NativeCampaignSky.PairYear);
                IntPtr p = Gameplay.World.AtmosphereBlock.Ptr(scene);
                Gameplay.World.AtmosphereBlock.WriteFloat(p + Gameplay.World.AtmosphereBlock.SunAltitude, info.SunInfo.Altitude);
                Gameplay.World.AtmosphereBlock.WriteFloat(p + Gameplay.World.AtmosphereBlock.SunAngle, info.SunInfo.Angle);
                scene.SetEnvironmentMultiplier(true, info.AmbientInfo.EnvironmentMultiplier);
                Gameplay.World.AtmosphereBlock.Dirty(scene, Gameplay.World.AtmosphereBlock.BitSky | Gameplay.World.AtmosphereBlock.BitSunDirection |
                                                            Gameplay.World.AtmosphereBlock.BitSunLight | Gameplay.World.AtmosphereBlock.BitSkybox);
                Gameplay.World.AtmosphereBlock.ForceCopy(scene, 0);
                return true;
            }
            catch (Exception e) { Record($"  battle sky failed: {e.GetType().Name}: {e.Message}"); return false; }
        }

        private readonly List<(string Key, string Was)> _variantSets = new List<(string, string)>();
        private bool _moonSet;

        /// <summary>A variant's "set=key=value" words, from this shot until the next (the last one's put back first).</summary>
        private void ApplyVariantSettings(Request r)
        {
            foreach (var (key, was) in _variantSets) BattleSettings.Override(key, was);
            _variantSets.Clear();
            if (_moonSet) { Gameplay.World.WorldClock.ForcedMoonPhaseShift = 0f; _moonSet = false; }
            foreach (string w in r.Words ?? Array.Empty<string>())
            {
                // "moon=P": the moon's phase P (0 new .. 0.5 full) for this shot (own sky v10's night pairs), as DayNightTest sets it.
                if (w.StartsWith("moon=", StringComparison.Ordinal) &&
                    float.TryParse(w.Substring(5), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float ph))
                {
                    double natural = (TaleWorlds.CampaignSystem.CampaignTime.Now.ToHours / 24.0) % Gameplay.World.WorldClock.PhaseDays / Gameplay.World.WorldClock.PhaseDays;
                    Gameplay.World.WorldClock.ForcedMoonPhaseShift = ph - (float)natural;
                    _moonSet = true;
                    Record($"  {r}: moon phase {ph:F2} for this shot");
                    continue;
                }
                int eq = w.StartsWith("set=", StringComparison.Ordinal) ? w.IndexOf('=', 4) : -1;
                if (eq < 0) continue;
                string key = w.Substring(4, eq - 4);
                _variantSets.Add((key, BattleSettings.Raw(key)));
                BattleSettings.Override(key, w.Substring(eq + 1));
                Record($"  {r}: battle_settings {key} = {w.Substring(eq + 1)} for this shot");
            }
        }

        private void Place()
        {
            Request r = _requests[_k];
            ApplyVariantSettings(r);
            if (!_frames.TryGetValue(r.Id, out Frame frame))
            {
                Record($"  {r}: no frame for {r.Id} in pair_frames.tsv -- skipped");
                _placed = _shot = true; _shotAt = _local;
                return;
            }
            Spot spot = _spots.FirstOrDefault(s => s.Id == r.Id && s.Name == r.Spot);
            if (spot.Name == null)
            {
                Record($"  {r}: no spot {r.Spot} for {r.Id} in pairs.tsv -- skipped");
                _placed = _shot = true; _shotAt = _local;
                return;
            }
            if (IsBattleHalf && !string.Equals(frame.SceneName, Mission.SceneName, StringComparison.OrdinalIgnoreCase))
            {
                // The custom battle loaded the first request's scene; a request on another scene is its own launch.
                Record($"  {r}: its scene is {frame.SceneName}, this launch is {Mission.SceneName} -- skipped");
                _placed = _shot = true; _shotAt = _local;
                return;
            }
            Vec3 worldEye = spot.OnGround(Mission.Scene, frame.ToWorld(spot.Scene));
            if (IsNativeHalf)
            {
                _eye = spot.OnGround(Mission.Scene, spot.Scene);
                _eyeYaw = spot.Yaw;
            }
            else
            {
                _eye = worldEye;
                _eyeYaw = frame.YawToWorld(spot.Yaw);
                if (!_hourSet || Math.Abs(CampaignTicker.ForcedHour - r.Hour) > 0.001f)
                {
                    CampaignTicker.ForcedHour = r.Hour;
                    _hourSet = true;
                    Gameplay.Party.PartyPresence.HiddenForTests = true;
                    // Hidden is not harmless: a band beside a spot still met the player (a looter's "tax for passage" in
                    // Sargot's walls_out and village shots, captivity popups in country v4). The campaign holds still for
                    // the whole world half, so no party moves to meet anyone; the sky follows ForcedHour, not its clock.
                    Gameplay.Context.OpenWorldCampaignContext.TestHold = true;
                    Record($"  world hour forced to {r.Hour:F2} (director eases over {BattleSettings.SkyEaseSeconds:F0} s), parties hidden, campaign held");
                }
                // "nativeatmo": the world lit as the battle half is (CampaignAtmospherePatch: semicloudy_field_battle at the hour),
                // so a ground pair's halves differ by the ground; native's sun comes from its .sun as below (natives first).
                if (AutoTest.Arguments.Contains("nativeatmo") && !Gameplay.World.AtmosphereDirector.NativeAtmo)
                {
                    bool have = Gameplay.World.CultureAtmospheres.Ready && Gameplay.World.CultureAtmospheres.LoadedNames.Contains(Gameplay.World.CultureAtmospheres.FieldName);
                    Gameplay.World.CultureAtmospheres.TestOverride = have ? Gameplay.World.CultureAtmospheres.FieldName : null;
                    Gameplay.World.AtmosphereDirector.NativeAtmo = have;
                    Record(have ? $"  nativeatmo: the world on {Gameplay.World.CultureAtmospheres.FieldName} at the clock hour; photo preset values, fog, sea fog, cloud shadows and sun shafts off"
                                : "  nativeatmo: the field-battle file isn't loaded (culture atmospheres off or not ready): the world keeps its own light");
                }
                // Native's own sun for this shot, turned by the frame (the native half runs first and leaves it): the same
                // light on the same walls. Native's sun comes from its atmosphere's time of day and our clock's from the
                // latitude and the season, so the same hour is not the same sun. "pairsun:-" = the clock's sun.
                // "pairsun:B,E" = a world sun at compass bearing B and elevation E (degrees), a diagnostic: which directions
                // reach Sargot's market (build 53: no direct sun in town from native's, 34 deg from world north).
                Gameplay.World.WorldClock.ForcedSun = null;
                // A variant's "year=Y": the clock's point of the year from this shot on (a season switch: the grass comes back?).
                string ownYear = r.Words?.FirstOrDefault(x => x.StartsWith("year=", StringComparison.Ordinal));
                if (ownYear != null && float.TryParse(ownYear.Substring(5), NumberStyles.Float, CultureInfo.InvariantCulture, out float year))
                {
                    Gameplay.World.WorldClock.ForcedYearProgress = year;
                    Record($"  {r}: year forced to {year:F2}");
                }
                // A variant's "season=N": the engine's own season from this shot on, through the director's switch (native numbers).
                string ownSeason = r.Words?.FirstOrDefault(x => x.StartsWith("season=", StringComparison.Ordinal));
                if (ownSeason != null && int.TryParse(ownSeason.Substring(7), out int season))
                {
                    Gameplay.World.SeasonDirector.TestWanted = season;
                    _seasonShotsLeft = AutoTest.Arguments.Contains("seasonshots") ? 25 : 0;
                    Record($"  {r}: native season wanted {season}");
                }
                string ownSun = r.Words?.FirstOrDefault(x => x.StartsWith("sun=", StringComparison.Ordinal));
                string fixedSun = ownSun != null ? "pairsun:" + ownSun.Substring(4)
                    : AutoTest.Arguments.FirstOrDefault(x => x.StartsWith("pairsun:", StringComparison.Ordinal) && x != "pairsun:-");
                string[] be = fixedSun?.Substring(8).Split(',');
                if (be != null && be.Length == 2 && float.TryParse(be[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float bearing)
                    && float.TryParse(be[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float elevation))
                {
                    double b = bearing * Math.PI / 180.0, e = elevation * Math.PI / 180.0;
                    var w = new Vec3((float)(Math.Cos(e) * Math.Sin(b)), (float)(Math.Cos(e) * Math.Cos(b)), (float)Math.Sin(e));
                    Gameplay.World.WorldClock.ForcedSun = w;
                    Record($"  world sun forced to {fixedSun}: {Describe(w)}");
                }
                else if (!AutoTest.Arguments.Contains("pairsun:-"))
                {
                    Vec3? ns = NativeSun(r);
                    if (ns.HasValue)
                    {
                        Vec3 s = ns.Value;
                        double t = frame.ThetaDeg * Math.PI / 180.0, c = Math.Cos(t), sn = Math.Sin(t);
                        var w = new Vec3((float)(c * s.x - sn * s.y), (float)(sn * s.x + c * s.y), s.z);
                        Gameplay.World.WorldClock.ForcedSun = w;
                        Record($"  world sun forced to native's: scene {Describe(s)} -> world {Describe(w)} (clock's for {r.Hour:F2}: " +
                               $"{Describe(Gameplay.World.WorldClock.At(r.Hour, Gameplay.World.WorldClock.ForcedYearProgress >= 0f ? Gameplay.World.WorldClock.ForcedYearProgress : (float)(TaleWorlds.CampaignSystem.CampaignTime.Now.ToSeasons % 4.0), 0f, Gameplay.World.WorldClock.Latitude).Sun)})");
                    }
                    else Record($"  no native sun for {r} (no native shot yet): the world clock's sun for {r.Hour:F2}");
                }
            }
            _eyePitch = spot.Pitch;
            _eyeFov = spot.Fov;
            _aimSpot = null;
            if (!IsNativeHalf && spot.HasLook)
            {
                if (!AimAtSubject(r, frame, spot)) { _placed = _shot = true; _shotAt = _local; return; }
                _aimSpot = spot; _aimFrame = frame;   // aimed again before the shot, once the place has streamed in
            }
            // The player stands on the ground BEHIND the eye, facing the same way: the world streams and grows its grass
            // round the player, and the rider stays out of the frame (under the eye, the camera sat inside the rider and
            // the horse: 8 of 9 world shots of the first run, 2026-10-24).
            // A native half's scene has a mission boundary (a town's ring, a battle's area), and ten seconds outside it end the
            // mission: town_V1@hl7:sargot_walls (an eye outside Sargot's walls) ended the town 10 s after the player was put
            // behind it (EndMission 02:34:41, 11-10), and the run sat on the town menu to its timeout. A native scene is
            // loaded whole, so there the player stays where it is when the ground behind the eye is outside the boundary; the
            // camera is free either way.
            Agent me = Mission.MainAgent;
            string playerNote = me == null ? "none" : "moved";
            if (me != null && me.IsActive())
            {
                float yaw = _eyeYaw * (float)Math.PI / 180f;
                Vec2 fwd = new Vec2((float)Math.Sin(yaw), (float)Math.Cos(yaw));
                Vec2 at = _eye.AsVec2 - fwd * PlayerBehind;
                if (IsNativeHalf && !Mission.IsPositionInsideBoundaries(at))
                    playerNote = $"kept at ({me.Position.x:F0},{me.Position.y:F0}): the ground behind the eye is outside the scene's boundary";
                else
                {
                    float ground = Mission.Scene.GetTerrainHeight(at, true);
                    me.TeleportToPosition(new Vec3(at.x, at.y, ground + 0.2f));
                }
                me.LookDirection = new Vec3(fwd.x, fwd.y, 0f);
            }
            SetCamera();
            Record("  " + EyeDiagnostic(r.ToString(), _eye));
            Record($"  {r}: scene eye ({spot.Scene.x:F1},{spot.Scene.y:F1},{spot.Scene.z:F1}) yaw {spot.Yaw:F0} pitch {spot.Pitch:F0} fov {spot.Fov:F0} -> " +
                   $"world eye ({worldEye.x:F1},{worldEye.y:F1},{worldEye.z:F1}) yaw {frame.YawToWorld(spot.Yaw):F1}; camera at ({_eye.x:F1},{_eye.y:F1},{_eye.z:F1}), " +
                   $"ground {Mission.Scene.GetTerrainHeight(_eye.AsVec2, true):F1}, player {playerNote}");
            _placed = true;
        }

        /// <summary>Other tests (dn:cult): the world camera of a pair spot -- the eye from pairs.tsv mapped by frames.tsv, the
        /// player put on the ground under it, MissionScreen.CustomCamera set (call again before each shot: a state change
        /// may put the screen's own camera back). Null when the spot or frame is missing. Release with
        /// <see cref="ReleasePairCamera"/>.</summary>
        public static Camera PlacePairCamera(Mission mission, string id, string spotName, Camera cam, out string note)
        {
            note = "";
            Dictionary<string, Frame> frames = Frames();
            if (!frames.TryGetValue(id, out Frame frame)) { note = $"no frame for {id} in frames.tsv"; return null; }
            Spot spot = Spots().FirstOrDefault(s => s.Id == id && s.Name == spotName);
            if (spot.Name == null) { note = $"no spot {spotName} for {id} in pairs.tsv"; return null; }
            Vec3 eye = spot.OnGround(mission.Scene, frame.ToWorld(spot.Scene));
            float yaw = frame.YawToWorld(spot.Yaw);
            Agent me = mission.MainAgent;
            if (me != null && me.IsActive())
            {
                float ground = mission.Scene.GetTerrainHeight(eye.AsVec2, true);
                Vec3 at = new Vec3(eye.x, eye.y, Math.Min(ground, eye.z - 1.6f) + 0.2f);
                if ((me.Position - at).Length > 0.5f) me.TeleportToPosition(at);
                float y = yaw * (float)Math.PI / 180f;
                me.LookDirection = new Vec3((float)Math.Sin(y), (float)Math.Cos(y), 0f);
            }
            MissionScreen screen = TaleWorlds.ScreenSystem.ScreenManager.TopScreen as MissionScreen
                                   ?? mission.MissionBehaviors.OfType<TaleWorlds.MountAndBlade.View.MissionViews.MissionView>().FirstOrDefault()?.MissionScreen;
            if (screen == null) { note = "no MissionScreen"; return null; }
            if (cam == null) cam = Camera.CreateCamera();
            cam.Frame = Camera.ConstructCameraFromPositionElevationBearing(eye, spot.Pitch * (float)Math.PI / 180f, -yaw * (float)Math.PI / 180f);
            cam.SetFovVertical(spot.Fov * (float)Math.PI / 180f, Screen.AspectRatio, 0.1f, 12500f);
            screen.CustomCamera = cam;
            note = $"{id}:{spotName} scene eye ({spot.Scene.x:F1},{spot.Scene.y:F1},{spot.Scene.z:F1}) yaw {spot.Yaw:F0} pitch {spot.Pitch:F0} fov {spot.Fov:F0} -> world ({eye.x:F1},{eye.y:F1},{eye.z:F1}) yaw {yaw:F1}";
            return cam;
        }

        public static void ReleasePairCamera(Mission mission, Camera cam)
        {
            if (cam == null) return;
            MissionScreen screen = TaleWorlds.ScreenSystem.ScreenManager.TopScreen as MissionScreen
                                   ?? mission.MissionBehaviors.OfType<TaleWorlds.MountAndBlade.View.MissionViews.MissionView>().FirstOrDefault()?.MissionScreen;
            if (screen != null && screen.CustomCamera == cam) screen.CustomCamera = null;
        }

        /// <summary>(12-02, VC15_SHOT_REVIEW.md) a spot with a subject: the first camera place round it (ShotAimRules.Candidates) on dry
        /// ground, clear of geometry within 3 m, that sees the subject; sets _eye, _eyeYaw and _eyePitch and logs "AIM". False (logged,
        /// the spot is skipped) when none passes: a refused shot, never a shot from under the sea or inside a rock.</summary>
        private bool AimAtSubject(Request r, Frame frame, Spot spot)
        {
            Scene sc = Mission.Scene;
            Vec3 subj = frame.ToWorld(new Vec3(spot.LookX, spot.LookY, 0f));
            float subjGround = sc.GetTerrainHeight(subj.AsVec2, true);
            subj.z = float.IsNaN(spot.LookZ) ? subjGround + 3f : spot.LookZ + frame.Dz;
            float startBearing = Gameplay.Tests.ShotAimRules.Bearing(subj.x, subj.y, _eye.x, _eye.y);
            int water = 0, inside = 0, blocked = 0;
            foreach (Gameplay.Tests.ShotAimRules.Candidate c in Gameplay.Tests.ShotAimRules.Candidates(subj.x, subj.y, startBearing, spot.LookMin, spot.LookMax))
            {
                var at = new Vec2(c.X, c.Y);
                float ground = sc.GetTerrainHeight(at, true);
                var eye = new Vec3(c.X, c.Y, ground + Gameplay.Tests.ShotAimRules.EyeHeight);
                float lvl = sc.GetWaterLevelAtPosition(at, true, false);
                if (Gameplay.World.WaterField.Active)
                {
                    float f = Gameplay.World.WaterField.LevelAt(c.X, c.Y, out int cls);
                    if (!float.IsNaN(f) && f > Gameplay.World.WaterField.DryLevel && (float.IsNaN(lvl) || f > lvl)) lvl = f;
                }
                // Geometry by rays, not boxes (vc15's EYE lines: a far shell's or a town's box holds good eyes too, and the castle
                // rock that held ring_castle_B1_near was "inside a box" 134 m off): a body over the eye (a ray down from 60 m above
                // stops short of it: inside rock, under a roof or a canopy), or one within 3 m round it (8 level rays).
                int near = 0;
                const float cr = Gameplay.Tests.ShotAimRules.ClearRadius;
                if (sc.RayCastForClosestEntityOrTerrain(new Vec3(eye.x, eye.y, eye.z + 60f), eye, out float down, 0.05f, BodyFlags.None) && down < 59.5f) near++;
                for (int k = 0; k < 8 && near == 0; k++)
                {
                    double a = k * Math.PI / 4.0;
                    var to = new Vec3(eye.x + (float)Math.Sin(a) * cr, eye.y + (float)Math.Cos(a) * cr, eye.z);
                    if (sc.RayCastForClosestEntityOrTerrain(eye, to, out float side, 0.05f, BodyFlags.None) && side < cr) near++;
                }
                float dist = (subj - eye).Length;
                float hit = float.NaN;
                if (sc.RayCastForClosestEntityOrTerrain(eye, subj, out float d, 0.05f, BodyFlags.None)) hit = d;
                string why = Gameplay.Tests.ShotAimRules.Refusal(ground, lvl, near, hit, dist);
                if (why == "water") { water++; continue; }
                if (why != null && why.StartsWith("inside")) { inside++; continue; }
                if (why != null) { blocked++; continue; }
                _eye = eye;
                _eyeYaw = Gameplay.Tests.ShotAimRules.Bearing(eye.x, eye.y, subj.x, subj.y);
                _eyePitch = Gameplay.Tests.ShotAimRules.Pitch(eye.z, subj.z, (subj.AsVec2 - eye.AsVec2).Length);
                Record($"  AIM {r}: subject ({subj.x:F1},{subj.y:F1},{subj.z:F1}); camera {c.Radius:F0} m out at bearing {c.Bearing:F0}, " +
                       $"({eye.x:F1},{eye.y:F1},{eye.z:F1}) yaw {_eyeYaw:F1} pitch {_eyePitch:F1}; refused before it: water {water}, geometry {inside}, view blocked {blocked}");
                return true;
            }
            Record($"  AIM {r}: REFUSED, no clear camera {spot.LookMin:F0}-{spot.LookMax:F0} m round the subject ({subj.x:F1},{subj.y:F1}): water {water}, geometry {inside}, view blocked {blocked}; the shot is skipped");
            return false;
        }

        /// <summary>The mapping diagnostic (coordinator, 2026-10-24): the mapped eye, the terrain height there, and the
        /// nearest entities within 3 m of the eye -- an eye inside a building means frames.tsv's rotation sign or dz is wrong.</summary>
        private string EyeDiagnostic(string request, Vec3 eye)
        {
            try
            {
                float ground = Mission.Scene.GetTerrainHeight(eye.AsVec2, true);
                var all = new List<GameEntity>();
                Mission.Scene.GetEntities(ref all);
                var near = new List<(float D, string Name)>();
                foreach (GameEntity e in all)
                {
                    if (e == null) continue;
                    Vec3 lo = e.GlobalBoxMin, hi = e.GlobalBoxMax;
                    if (eye.x < lo.x - 3f || eye.x > hi.x + 3f || eye.y < lo.y - 3f || eye.y > hi.y + 3f || eye.z < lo.z - 3f || eye.z > hi.z + 3f) continue;
                    float d = (e.GlobalPosition - eye).Length;
                    if (d <= 3f || (eye.x >= lo.x && eye.x <= hi.x && eye.y >= lo.y && eye.y <= hi.y && eye.z >= lo.z && eye.z <= hi.z))
                        near.Add((d, $"{e.Name}{(e.Parent != null ? " < " + e.Parent.Name : "")} {d:F1} m{(eye.x >= lo.x && eye.x <= hi.x && eye.y >= lo.y && eye.y <= hi.y && eye.z >= lo.z && eye.z <= hi.z ? " (eye inside its box)" : "")}"));
                }
                near.Sort((a, b) => a.D.CompareTo(b.D));
                return $"EYE {request}: world ({eye.x:F2},{eye.y:F2},{eye.z:F2}), terrain {ground:F2} (eye {eye.z - ground:F2} m above it); " +
                       $"{near.Count} entities within 3 m or enclosing it of {all.Count:N0}: {string.Join("; ", near.Take(8).Select(n => n.Name))}";
            }
            catch (Exception e) { return $"EYE {request}: diagnostic failed: {e.GetType().Name}: {e.Message}"; }
        }

        private void SetCamera()
        {
            if (_screen == null) _screen = TaleWorlds.ScreenSystem.ScreenManager.TopScreen as MissionScreen
                                           ?? Mission.MissionBehaviors.OfType<TaleWorlds.MountAndBlade.View.MissionViews.MissionView>().FirstOrDefault()?.MissionScreen;
            if (_screen == null) { Record("  no MissionScreen: the shot is from the default camera"); return; }
            if (_cam == null) _cam = Camera.CreateCamera();
            // The engine's own helper: bearing is counter-clockwise from +Y (a compass yaw negated), elevation up positive.
            _cam.Frame = Camera.ConstructCameraFromPositionElevationBearing(_eye, _eyePitch * (float)Math.PI / 180f, -_eyeYaw * (float)Math.PI / 180f);
            _cam.SetFovVertical(_eyeFov * (float)Math.PI / 180f, Screen.AspectRatio, 0.1f, 12500f);
            _screen.CustomCamera = _cam;
        }

        /// <summary>The direction toward the sun in the scene now: the engine's render sun (+0x425C, the direction light
        /// travels, so negated; tools/re/DAYNIGHT_SEASONS.md 2).</summary>
        private static Vec3 SceneSun(Scene scene)
        {
            IntPtr p = Gameplay.World.AtmosphereBlock.Ptr(scene) + Gameplay.World.AtmosphereBlock.SunDirection;
            return -new Vec3(Gameplay.World.AtmosphereBlock.ReadFloat(p), Gameplay.World.AtmosphereBlock.ReadFloat(p + 4), Gameplay.World.AtmosphereBlock.ReadFloat(p + 8));
        }

        private static string Describe(Vec3 s)
        {
            float el = (float)(Math.Asin(Math.Max(-1f, Math.Min(1f, s.z))) * 180.0 / Math.PI);
            float br = (float)((Math.Atan2(s.x, s.y) * 180.0 / Math.PI + 360.0) % 360.0);
            return $"elev {el:F1} bearing {br:F0}";
        }

        private static string SunFile(Request r) => Path.Combine(WorldData.Root, "screens", $"pair_{r.Id}_{r.Spot}_{r.HourText}_native.sun");

        /// <summary>Native's sun (toward it, scene coordinates) for this request, from the native half's shot; null without one.</summary>
        private static Vec3? NativeSun(Request r)
        {
            try
            {
                string f = SunFile(r);
                if (!File.Exists(f)) return null;
                string[] v = File.ReadAllText(f).Trim().Split(' ');
                var inv = CultureInfo.InvariantCulture;
                var s = new Vec3(float.Parse(v[0], inv), float.Parse(v[1], inv), float.Parse(v[2], inv));
                return s.LengthSquared > 0.5f ? s : (Vec3?)null;
            }
            catch { return null; }
        }

        private bool Ready(out string why)
        {
            why = "";
            if (IsNativeHalf) return true;
            Request r = _requests[_k];
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            if (loader != null)
            {
                // A camera that names no settlement (hero@w, lg@w) never streams under its own id: its shot waited the whole limit,
                // 240 s each, and the steps below (sky easing, tiles, the environment probe at the eye) never ran (L1, 11-22). It
                // waits for the settlements round the eye instead.
                string sid = SettlementOf(r.Id);
                Vec2 at = _eye.AsVec2;
                bool named = loader.Knows(sid) && loader.LiveSettlements.Any(l => l.Id == sid && (l.Centre - at).Length < 1500f);
                if (named) { if (!loader.StreamComplete(sid)) { why = $"{r.Id} still streaming"; return false; } }
                else
                {
                    string near = loader.LiveSettlements.Where(l => !l.Assembled && (l.Centre - at).Length < 800f).Select(l => l.Id).FirstOrDefault();
                    if (near != null) { why = $"{near} near the eye still streaming"; return false; }
                }
            }
            FloraStream flora = Mission.GetMissionBehavior<FloraStream>();
            if (flora != null && flora.On && flora.Pending > 0) { why = $"flora {flora.Pending} records pending"; return false; }
            // baked_gi=1: the settlement's probe grid loaded and its probes' visibility rendered (a few seconds after the start).
            if (Gameplay.World.BakedGi.Busy(Mission.Scene, out string gi)) { why = gi; return false; }
            // The director's light hour still easing toward its target (v5: the colour tracks read at 8.75 for a 9:00 shot).
            var dir = Gameplay.World.AtmosphereDirector.Current;
            if (dir != null && dir.TargetLightHour >= 0f)
            {
                float lag = Math.Abs(dir.LightHour - dir.TargetLightHour);
                if (Math.Min(lag, 24f - lag) > 0.03f) { why = $"sky easing ({dir.LightHour:F2} to {dir.TargetLightHour:F2})"; return false; }
            }
            // A skybox swap dims the sky for skybox_fade_s (hill_view 09:00 was shot at the dip's bottom: a near-black sky).
            if (Gameplay.World.AtmosphereDirector.Current?.SkyFading == true) { why = "skybox fade under way"; return false; }
            // "pairtiles": the eye's tiles baked and shown (before the environment probe's refresh, so that renders the final light).
            if (TilesWatched)
            {
                int left = Gameplay.World.ProbeTiles.Unbaked(_eye.x, _eye.y, out bool busy, out string census);
                if (left > 0 || busy || !Gameplay.World.PrtWindow.Idle) { why = $"probe tiles: {census}{(busy ? ", busy" : "")}{(Gameplay.World.PrtWindow.Idle ? "" : ", window swapping")}"; return false; }
            }
            // The environment probe re-rendered at the eye under this sky ("pairenvmap:-" skips). The world has one global
            // probe whose cubemap gives the reflections and the spherical-harmonic ambient that fills shadows. It was
            // rendered at load under the load-time sky, in the world's south-west corner unless it followed the player, and
            // the forced hour never refreshed it. Native renders its own at load under its preset, inside the town. v6: our
            // shadowed pixels 2.6x native's with every block field matching (luma_split), and native's baked GI is not it
            // (pairprt:0 made native darker still).
            if (!AutoTest.Arguments.Contains("pairenvmap:-") && dir != null)
            {
                if (_envmapAt < 0f)
                {
                    bool moved = Gameplay.World.EnvmapPatch.MoveProbe(Mission.Scene, _eye);
                    dir.ForceEnvmapRefresh();
                    _envmapAt = _local;
                    _envmapNote = moved ? "environment probe moved to the eye and refreshed" : "environment probe refreshed (the probe entity was not found to move)";
                    Record($"  {_envmapNote} at {_local:F0} s (refreshes so far {dir.EnvmapRefreshes})");
                    why = "environment probe refresh"; return false;
                }
                if (_local - _envmapAt < EnvmapSettle) { why = "environment probe blending in"; return false; }
            }
            return true;
        }

        private void Shoot()
        {
            Request r = _requests[_k];
            SetCamera();   // (the mission screen may have replaced the camera on a state change)
            string half = IsNativeHalf ? "native" : "world";
            string stem = $"pair_{r.Stem}_{half}";
            string dir = Path.Combine(WorldData.Root, "screens");
            Directory.CreateDirectory(dir);
            Utilities.TakeScreenshotAsPng(Path.Combine(dir, stem + ".png"));
            // "referee" (R-132 WP7): what the game loaded here, for the inspector's offline compare (Gameplay/Tests/Referee.cs)
            if (Gameplay.Tests.Referee.On && !IsNativeHalf) Record(Gameplay.Tests.Referee.Write(Mission, dir, stem, _eye, _eyeYaw, _eyePitch, _eyeFov));
            // "swapshots": the light window rebuilt from the same data and swapped, shots on the swap's frame and the next
            // (<stem>_swap0 / _swap1): light_window_release_after's look pair. The spot waits for both (at most 20 s).
            if (AutoTest.Arguments.Contains("swapshots") && !IsNativeHalf) { Gameplay.World.PrtWindow.ForceSwap(stem); _swapShotUntil = _local + 20f; }
            string blink = AutoTest.Arguments.FirstOrDefault(x => x == "blinkshots" || x.StartsWith("blinkshots:", StringComparison.Ordinal));
            if (blink != null)
            {
                string[] bp = blink.Split(':');
                _blinkLeft = bp.Length > 1 && int.TryParse(bp[1], out int bn) ? bn : 20;
                _blinkEvery = bp.Length > 2 && float.TryParse(bp[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float be_) ? be_ : 0.5f;
                _blinkWait = _blinkEvery;
                _blinkNo = 0;
                _blinkStem = stem;
            }
            if (AutoTest.Arguments.Contains("floracensus")) Record($"  flora census {stem}: {FloraStream.Census(Mission.Scene, _eye, _eyeYaw, (float)(Math.Atan(Math.Tan(_eyeFov * Math.PI / 360.0) * Screen.AspectRatio) * 180.0 / Math.PI))}");   // native and ours, the same camera
            Vec3 sun = SceneSun(Mission.Scene);
            if (IsNativeHalf)
                File.WriteAllText(Path.Combine(dir, stem + ".sun"), string.Format(CultureInfo.InvariantCulture, "{0:R} {1:R} {2:R}", sun.x, sun.y, sun.z) + Environment.NewLine);
            // The world's time of day is the director's light-curve hour (WorldClock.LightLevelHour: 09:00 reads about 7.9),
            // not the clock hour: the curves are the campaign map's, keyed by sun height.
            string notes = $"{stem} at {DateTime.Now:yyyy-MM-dd HH:mm:ss}: scene {Mission.SceneName}, camera ({_eye.x:F2},{_eye.y:F2},{_eye.z:F2}) yaw {_eyeYaw:F1} pitch {_eyePitch:F1} fov {_eyeFov:F0}, " +
                           $"time of day {Mission.Scene.TimeOfDay:F2}" + (IsBattleHalf ? (CampaignAtmospherePatch.Applied ? ", the campaign's field-battle atmosphere" : _atmosphereSet ? ", atmosphere set here" : ", the custom battle's atmosphere") : IsTownHalf ? $", the town's own atmosphere{(CampaignAtmospherePatch.TownApplied ? " at the launch hour" : " at the campaign's start hour")}, wall level {TaleWorlds.CampaignSystem.Settlements.Settlement.Find(SettlementOf(r.Id))?.Town?.GetWallLevel()}" :
                           $", forced hour {CampaignTicker.ForcedHour:F2} (curve hour {Gameplay.World.AtmosphereDirector.Current?.TargetLightHour:F2}){(Gameplay.World.WorldClock.ForcedSun.HasValue ? ", native's sun" : ", the clock's sun")}") +
                           $", sun {Describe(sun)}{(IsNativeHalf || _envmapNote.Length == 0 ? "" : ", " + _envmapNote)}, after {_local:F0} s";
            notes += ", probes " + Gameplay.World.LightTest.SkyColoursText(Mission.Scene);
            if (!IsNativeHalf) notes += ", terrain " + TerrainLod.LevelCensus(Mission.Scene, _eye.x, _eye.y);
            if (!IsNativeHalf && _tilesWait > 0f && BattleSettings.LightTiles)
            {
                if (Gameplay.World.ProbeTiles.Failed || Gameplay.World.PrtWindow.Failed) notes += ", tiles FAILED";
                else
                {
                    int left = Gameplay.World.ProbeTiles.Unbaked(_eye.x, _eye.y, out bool busy, out string census);
                    notes += $", tiles {census}{(busy ? ", busy" : "")}{(Gameplay.World.PrtWindow.Idle ? "" : ", window swapping")}";
                }
            }
            // A request's "dump" word (world half): the light window's cells round the view and the colours they point to,
            // <stem>.prt.txt (PrtWindow.Dump): 28 m round a point 12 m ahead of the eye, 14 m below to 30 m above it.
            if (!IsNativeHalf && r.Words != null && r.Words.Contains("dump"))
            {
                try
                {
                    float yaw = _eyeYaw * (float)Math.PI / 180f;
                    string line = Gameplay.World.PrtWindow.Dump(Mission.Scene, Path.Combine(dir, stem + ".prt.txt"),
                        _eye.x + 12f * (float)Math.Sin(yaw), _eye.y + 12f * (float)Math.Cos(yaw), _eye.z, 28f, 14f, 30f);
                    notes += ", " + line;
                }
                catch (Exception e) { notes += $", prt dump failed: {e.GetType().Name}: {e.Message}"; }
            }
            File.WriteAllText(Path.Combine(dir, stem + ".txt"), notes + Environment.NewLine);
            // The live atmosphere block (scene+0x33F0..0x3740, every 4 bytes as a float and as hex) and the environment
            // multiplier: what each half really applies, diffed offline (tools/pairs/diff_atmo.py).
            try
            {
                IntPtr b = Gameplay.World.AtmosphereBlock.Ptr(Mission.Scene);
                var sb = new System.Text.StringBuilder();
                sb.AppendLine($"# {stem}: scene {Mission.SceneName}, time of day {Mission.Scene.TimeOfDay:F3}; offsets from scene+0x33F0 (the atmosphere block)");
                for (int off = 0; off < Gameplay.World.AtmosphereBlock.BlockEnd - Gameplay.World.AtmosphereBlock.Block; off += 4)
                {
                    int raw = System.Runtime.InteropServices.Marshal.ReadInt32(b + Gameplay.World.AtmosphereBlock.Block + off);
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "0x{0:x3}	{1:R}	0x{2:x8}", off, BitConverter.ToSingle(BitConverter.GetBytes(raw), 0), raw));
                }
                File.WriteAllText(Path.Combine(dir, stem + ".atmo"), sb.ToString());
            }
            catch (Exception e) { Record($"  atmosphere dump failed: {e.GetType().Name}: {e.Message}"); }
            Record("  shot " + notes);
            _shot = true;
            _shotAt = _local;
        }

        private void Finish()
        {
            if (_done) return;
            _done = true;
            Running = false;
            if (Gameplay.World.AtmosphereDirector.NativeAtmo)
            {
                Gameplay.World.AtmosphereDirector.NativeAtmo = false;
                Gameplay.World.CultureAtmospheres.TestOverride = null;
            }
            HideUi(false);
            HidePlayer(false);
            if (_screen != null && _screen.CustomCamera == _cam) _screen.CustomCamera = null;
            Record("AUTOTEST DONE");
            Utilities.QuitGame();
        }

        /// <summary>The player and the mount invisible and still while the free camera stands where they are (the world
        /// half's first shots were taken from inside the player's head: the player stood under the eye, run 20261024_151552).</summary>
        private void HidePlayer(bool hide)
        {
            if (_playerHidden == hide) return;
            Agent me = Mission.MainAgent;
            if (me == null || !me.IsActive()) return;
            me.AgentVisuals?.SetVisible(!hide);
            me.MountAgent?.AgentVisuals?.SetVisible(!hide);
            if (hide && me.Controller == AgentControllerType.Player) { _controllerBefore = me.Controller; me.Controller = AgentControllerType.None; }
            else if (!hide && me.Controller == AgentControllerType.None) me.Controller = _controllerBefore;
            _playerHidden = hide;
        }

        /// <summary>Every UI layer suspended for the capture (the HUD, the message log), then back.</summary>
        private void HideUi(bool hide)
        {
            if (_uiHidden == hide) return;
            _uiHidden = hide;
            try
            {
                if (hide)
                {
                    _hiddenLayers.Clear();
                    foreach (TaleWorlds.ScreenSystem.ScreenLayer l in TaleWorlds.ScreenSystem.ScreenManager.SortedLayers.ToList())
                    {
                        if (_screen != null && l == _screen.SceneLayer) continue;
                        if (!l.IsActive) continue;
                        TaleWorlds.ScreenSystem.ScreenManager.SetSuspendLayer(l, true);
                        _hiddenLayers.Add(l);
                    }
                    // (12-02) suspending left the compass, clock and health bar in vc15's tour: fade every Gauntlet layer too
                    int faded = Gameplay.Tests.ShotHud.Hide();
                    if (!_hudLogged) { _hudLogged = true; Record($"  HUD hidden for the shots: {faded} Gauntlet layer(s) faded to 0, {_hiddenLayers.Count} suspended"); }
                }
                else
                {
                    Gameplay.Tests.ShotHud.Restore();
                    foreach (TaleWorlds.ScreenSystem.ScreenLayer l in _hiddenLayers) TaleWorlds.ScreenSystem.ScreenManager.SetSuspendLayer(l, false);
                    _hiddenLayers.Clear();
                }
            }
            catch (Exception e) { Record($"  UI {(hide ? "hide" : "restore")} failed: {e.GetType().Name}: {e.Message}"); }
        }

        private bool _uiHidden, _playerHidden, _hudLogged, _hudListed;
        private int _hudWait;
        private Spot? _aimSpot;
        private Frame _aimFrame;
        private AgentControllerType _controllerBefore = AgentControllerType.Player;
        private readonly List<TaleWorlds.ScreenSystem.ScreenLayer> _hiddenLayers = new List<TaleWorlds.ScreenSystem.ScreenLayer>();

        private static void Record(string line) => Gameplay.Tests.TestResults.Add(line);
    }
}
