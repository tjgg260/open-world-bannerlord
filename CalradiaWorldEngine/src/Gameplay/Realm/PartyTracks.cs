using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Realm
{
    /// <summary>
    /// The Tracking skill made physical (party_tracks; parity phase 5, campaign P31, settlements R90). Native leaves a Track where a party has been and, each quarter hour, detects those
    /// the party's scout can find (MapTracksCampaignBehavior: Scouting against size, age, distance, night) and draws them on the map, which the world doesn't show. Here what
    /// native detected lies on the ground:
    /// <list type="bullet">
    /// <item>a strip of hoof or foot prints where the track is, along its way, wider for a bigger party, fading with age (a deferred mesh decal with a texture painted here, the route
    /// GroundPlates proved: terrain only, no atlas);</item>
    /// <item>coming near: "Tracks on the ground, going north-east." once;</item>
    /// <item>standing still over them: native's reading of it (MapTrackModel.GetTrackDescription: what the scout's skill can tell: how many, how old, how fast, mounted, ...).</item>
    /// </list>
    /// Nothing is detected here: no Scouting, no marks. The tracks of a settlement's interior pocket aren't drawn.
    /// </summary>
    public class PartyTracks : MissionLogic
    {
        public const float ShowMetres = 160f, HideMetres = 220f, NoticeMetres = 14f, ReadMetres = 7f, ReadStillSeconds = 1.5f;
        public const int MaxMarks = 24, MakePerTick = 2;

        public static PartyTracks Instance => Mission.Current?.GetMissionBehavior<PartyTracks>();
        public static bool Enabled => BattleSettings.PartyTracks;

        private sealed class Mark
        {
            public Track Track;
            public GameEntity Entity;
            public Vec2 At;
            public float Half, Stood, Alpha = -1f;
            public bool Noticed, Read;
            // party_tracks_fade (D074): the age alpha last worked out, seconds since made, seconds since its track went (-1: still there)
            public float Age = 1f, Shown, Gone = -1f;
        }

        private readonly List<Mark> _marks = new List<Mark>();
        private Material _hooves, _feet;
        private bool _failed;
        private float _timer;

        public int MarksShown => _marks.Count;
        public int Made { get; private set; }
        public int Notices { get; private set; }
        public int Reads { get; private set; }
        public string LastRead { get; private set; } = "";

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        /// <summary>Tests: the mark of a track, its place in the world.</summary>
        internal bool MarkOf(Track t, out Vec2 at, out GameEntity entity)
        {
            Mark m = _marks.FirstOrDefault(x => x.Track == t);
            at = m?.At ?? Vec2.Invalid;
            entity = m?.Entity;
            return m != null;
        }

        public override void OnMissionTick(float dt)
        {
            bool fade = BattleSettings.PartyTracksFade;
            if (fade && _marks.Count > 0) FadeTick(dt);   // every frame: a fade in 0.5 s steps would itself be seen
            if ((_timer -= dt) > 0f) return;
            _timer = 0.5f;
            if (!Enabled || _failed || Campaign.Current == null)
            {
                if (_marks.Count > 0) Clear();
                return;
            }
            Agent me = Mission.MainAgent;
            if (me == null || !me.IsActive() || Interiors.Interiors.IsInside) return;
            var tracks = Campaign.Current.GetCampaignBehavior<IMapTracksCampaignBehavior>()?.DetectedTracks;
            if (tracks == null) return;
            Vec2 here = me.Position.AsVec2;
            for (int i = _marks.Count - 1; i >= 0; i--)
            {
                Mark m = _marks[i];
                float d = (m.At - here).Length;
                bool lost = !m.Track.IsDetected || m.Track.IsExpired || !tracks.Contains(m.Track);
                if (fade && d <= HideMetres)
                {
                    // party_tracks_fade: a lost track's mark fades out (FadeTick removes it); found again, it fades back from where it is
                    if (lost)
                    {
                        if (m.Gone < 0f) m.Gone = 0f;
                        continue;
                    }
                    if (m.Gone >= 0f)
                    {
                        m.Shown = TrackFadeRules.Seconds * Math.Max(0f, 1f - m.Gone / TrackFadeRules.Seconds);
                        m.Gone = -1f;
                    }
                }
                else if (lost || d > HideMetres)
                {
                    // (with the fade, past HideMetres the distance fade has long been 0: nothing seen goes)
                    TrackGone(m);
                    Remove(m);
                    continue;
                }
                Tend(m, me, d);
            }
            int made = 0;
            foreach (Track t in tracks)
            {
                if (made >= MakePerTick || _marks.Count >= MaxMarks) break;
                if (t == null || t.IsPointer || t.IsExpired || _marks.Any(x => x.Track == t)) continue;
                Vec2 at = LivingWorld.MapToScene(t.Position.ToVec2());
                if ((at - here).Length > ShowMetres) continue;
                if (Make(t, at)) made++;
            }
        }

        protected override void OnEndMission()
        {
            Clear();
            base.OnEndMission();
        }

        /// <summary>party_tracks_fade: each mark's alpha from its age, its distance from the player, and its fade in or out.</summary>
        private void FadeTick(float dt)
        {
            Agent me = Mission.MainAgent;
            Vec2 here = me != null && me.IsActive() ? me.Position.AsVec2 : Vec2.Invalid;
            for (int i = _marks.Count - 1; i >= 0; i--)
            {
                Mark m = _marks[i];
                m.Shown += dt;
                if (m.Gone >= 0f) m.Gone += dt;
                if (TrackFadeRules.FadedOut(m.Gone))
                {
                    TrackGone(m);
                    Remove(m);
                    continue;
                }
                float d = here.IsValid ? (m.At - here).Length : 0f;
                float a = TrackFadeRules.Alpha(m.Age, d, m.Shown, m.Gone, ShowMetres);
                if (Math.Abs(a - m.Alpha) > 0.01f || (a == 0f && m.Alpha != 0f))
                {
                    m.Alpha = a;
                    m.Entity?.SetAlpha(a);
                }
            }
        }

        /// <summary>The pop-in gate hears of a mark that goes (not the ones Clear takes at the mission's end).</summary>
        private static void TrackGone(Mark m)
        {
            if (!PopIn.PopLog.On || m.Entity == null) return;
            PopIn.PopLog.Event("track", false, m.Entity.GlobalPosition, 0.1f, 5f, BattleSettings.PartyTracksFade ? 2f : 0f);
        }

        private void Clear()
        {
            foreach (Mark m in _marks.ToList()) Remove(m);
        }

        private void Remove(Mark m)
        {
            try { m.Entity?.Remove(0); } catch (Exception) { }
            _marks.Remove(m);
        }

        private bool Make(Track t, Vec2 at)
        {
            try
            {
                Material material = t.NumberOfMenWithHorse * 2 >= t.NumberOfAllMembers ? Hooves() : Feet();
                MetaMesh mesh = material == null ? null : MetaMesh.GetCopy(BattleSettings.GroundPlatesMesh, false, true);
                if (mesh == null)
                {
                    _failed = true;
                    Log.Info($"tracks: no decal mesh {BattleSettings.GroundPlatesMesh} or material -- marks off");
                    return false;
                }
                Scene scene = Mission.Scene;
                GameEntity e = GameEntity.CreateEmpty(scene, false, false, false);
                e.Name = "cwe_party_track";
                e.AddMultiMesh(mesh, true);
                for (int i = 0; i < mesh.MeshCount; i++)
                {
                    Mesh mm = mesh.GetMeshAtIndex(i);
                    if (mm == null) continue;
                    mm.SetMaterial(material);
                    mm.SetVectorArgument(1f, 1f, 0f, 0f);
                    mm.SetVectorArgument2(0f, 0f, 0f, 0f);
                }
                // The box (GroundPlates): half extents on the frame's columns; forward along the way the party went.
                Vec2 way = Vec2.FromRotation(t.Direction);
                float half = 2f + Math.Min(4f, t.Size / 30f);
                const float length = 9f, depth = 4f;
                var f = MatrixFrame.Identity;
                f.rotation.s = new Vec3(way.y, -way.x, 0f) * half;
                f.rotation.f = new Vec3(way.x, way.y, 0f) * length;
                f.rotation.u = new Vec3(0f, 0f, depth);
                f.origin = new Vec3(at.x, at.y, scene.GetTerrainHeight(at, true));
                e.SetGlobalFrame(in f);
                e.EntityFlags |= EntityFlags.NoOcclusionCulling;
                bool fade = BattleSettings.PartyTracksFade;
                if (fade) e.SetAlpha(0f);   // party_tracks_fade: in from nothing (FadeTick), never at once
                _marks.Add(new Mark { Track = t, Entity = e, At = at, Half = half, Alpha = fade ? 0f : -1f });
                Made++;
                if (PopIn.PopLog.On) PopIn.PopLog.Event("track", true, f.origin, 0.1f, 5f, fade ? 2f : 0f);   // (the pop-in gate: a rut decal; party_tracks_fade fades it in over 2 s)
                Log.Info($"tracks: a track of {t.Size} men ({t.NumberOfMenWithHorse} mounted), {t.CreationTime.ElapsedHoursUntilNow:F0} h old, lies at ({at.x:F0},{at.y:F0})");
                return true;
            }
            catch (Exception ex)
            {
                _failed = true;
                Log.Info($"tracks: making a mark failed: {ex.GetType().Name}: {ex.Message}; marks off");
                return false;
            }
        }

        private void Tend(Mark m, Agent me, float d)
        {
            float life = Math.Max(1f, m.Track.Life);
            float alpha = MathF.Clamp(1f - m.Track.CreationTime.ElapsedHoursUntilNow / life, 0.25f, 1f);
            if (BattleSettings.PartyTracksFade) m.Age = alpha;   // FadeTick sets the alpha, this its age part
            else if (Math.Abs(alpha - m.Alpha) > 0.05f)
            {
                m.Alpha = alpha;
                m.Entity?.SetAlpha(alpha);
            }
            if (!m.Noticed && d < NoticeMetres)
            {
                m.Noticed = true;
                Notices++;
                InformationManager.DisplayMessage(new InformationMessage($"Tracks on the ground, going {Compass(Vec2.FromRotation(m.Track.Direction))}."));
            }
            if (m.Read) return;
            bool still = me.AverageVelocity.AsVec2.Length < 0.6f && (me.MountAgent == null || me.MountAgent.AverageVelocity.AsVec2.Length < 0.6f);
            m.Stood = d < ReadMetres + m.Half && still ? m.Stood + 0.5f : 0f;
            if (m.Stood < ReadStillSeconds) return;
            m.Read = true;
            Reads++;
            var lines = new List<string>();
            MapTrackModelReading(m.Track, lines);
            LastRead = lines.Count > 0 ? string.Join("; ", lines) : "only that someone passed";
            InformationManager.DisplayMessage(new InformationMessage($"You read the tracks: {LastRead}."));
            Log.Info($"tracks: read -- {LastRead}");
        }

        private static void MapTrackModelReading(Track t, List<string> lines)
        {
            var model = Campaign.Current.Models.MapTrackModel;
            string title = model.TrackTitle(t)?.ToString();
            if (!string.IsNullOrEmpty(title)) lines.Add(title);
            foreach ((TaleWorlds.Localization.TextObject label, string value) in model.GetTrackDescription(t)) lines.Add($"{label} {value}");
        }

        internal static string Compass(Vec2 d)
        {
            string[] names = { "north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west" };
            double deg = Math.Atan2(d.x, d.y) * 180.0 / Math.PI;
            if (deg < 0) deg += 360.0;
            return names[(int)Math.Round(deg / 45.0) % 8];
        }

        // ---------------------------------------------------------------- the prints, painted here (no asset, no atlas: GroundPlates' route)

        private Material Hooves() => _hooves ?? (_hooves = Prints(true));
        private Material Feet() => _feet ?? (_feet = Prints(false));

        private static Material Prints(bool hooves)
        {
            const int w = 128, h = 256;
            var px = new byte[w * h * 4];
            var rnd = new Random(hooves ? 4117 : 7713);
            int n = hooves ? 46 : 70;
            for (int i = 0; i < n; i++)
            {
                float cx = 10f + (float)rnd.NextDouble() * (w - 20), cy = 8f + (float)rnd.NextDouble() * (h - 16);
                float lean = ((float)rnd.NextDouble() - 0.5f) * 0.5f;
                if (hooves) Hoof(px, w, h, cx, cy, lean);
                else Foot(px, w, h, cx, cy, lean);
            }
            Texture t = Texture.CreateFromByteArray(px, w, h);
            t?.SetTextureAsAlwaysValid();
            Material baseMat = Material.GetFromResource(BattleSettings.GroundPlatesMaterial);
            if (t == null || baseMat == null) return null;
            Material m = baseMat.CreateCopy();
            m.SetTexture(Material.MBTextureType.DiffuseMap, t);
            m.SetTexture(Material.MBTextureType.BumpMap, Solid(128, 128, 255, 128));
            m.SetTexture(Material.MBTextureType.SpecularMap, Solid(24, 24, 24, 255));
            m.AddMaterialShaderFlag("render_on_terrain", false);
            m.RemoveMaterialShaderFlag("render_on_objects");
            m.RemoveMaterialShaderFlag("render_on_grass");
            return m;
        }

        private static Texture Solid(byte r, byte g, byte b, byte a)
        {
            var px = new byte[4 * 4 * 4];
            for (int i = 0; i < px.Length; i += 4) { px[i] = r; px[i + 1] = g; px[i + 2] = b; px[i + 3] = a; }
            Texture t = Texture.CreateFromByteArray(px, 4, 4);
            t?.SetTextureAsAlwaysValid();
            return t;
        }

        /// <summary>A horseshoe, the open end behind.</summary>
        private static void Hoof(byte[] px, int w, int h, float cx, float cy, float lean)
        {
            const float rx = 6f, ry = 7f;
            for (int y = (int)(cy - ry - 2); y <= cy + ry + 2; y++)
            {
                for (int x = (int)(cx - rx - 2); x <= cx + rx + 2; x++)
                {
                    float dx = x - cx, dy = y - cy;
                    float u = dx * (float)Math.Cos(lean) - dy * (float)Math.Sin(lean), v = dx * (float)Math.Sin(lean) + dy * (float)Math.Cos(lean);
                    float o = u * u / (rx * rx) + v * v / (ry * ry);
                    float i = (u * u) / ((rx - 3f) * (rx - 3f)) + (v - 1.5f) * (v - 1.5f) / ((ry - 3f) * (ry - 3f));
                    if (o > 1f || (i < 1f && v > -2f)) continue;
                    Dab(px, w, h, x, y, 0.85f * (1f - o * o * 0.5f));
                }
            }
        }

        /// <summary>A shod foot: a sole and a heel.</summary>
        private static void Foot(byte[] px, int w, int h, float cx, float cy, float lean)
        {
            for (int part = 0; part < 2; part++)
            {
                float rx = part == 0 ? 3.2f : 2.6f, ry = part == 0 ? 5.5f : 3.2f, oy = part == 0 ? -3.5f : 5f;
                for (int y = (int)(cy + oy - ry - 2); y <= cy + oy + ry + 2; y++)
                {
                    for (int x = (int)(cx - rx - 3); x <= cx + rx + 3; x++)
                    {
                        float dx = x - cx, dy = y - cy - oy;
                        float u = dx * (float)Math.Cos(lean) - dy * (float)Math.Sin(lean), v = dx * (float)Math.Sin(lean) + dy * (float)Math.Cos(lean);
                        float o = u * u / (rx * rx) + v * v / (ry * ry);
                        if (o <= 1f) Dab(px, w, h, x, y, 0.8f * (1f - o * o * 0.5f));
                    }
                }
            }
        }

        private static void Dab(byte[] px, int w, int h, int x, int y, float alpha)
        {
            if (x < 0 || y < 0 || x >= w || y >= h) return;
            int at = (y * w + x) * 4;
            byte a = (byte)(Math.Max(px[at + 3] / 255f, alpha) * 255f);
            px[at] = 38; px[at + 1] = 28; px[at + 2] = 20; px[at + 3] = a;   // dark, turned earth
        }
    }
}
