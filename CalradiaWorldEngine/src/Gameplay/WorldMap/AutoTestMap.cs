using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.WorldMap
{
    /// <summary>
    /// "play:map" (AutoTestPlay): the world map, unattended. The baked sheet and atlas load (size, memory, load time);
    /// the transform puts three towns inside the sheet and inverts within 25 m (both styles' bakes); M's map opens over
    /// the running world, zooms, pans and closes, with screenshots at 1x and 4x (mips: shimmer or not) in screens/;
    /// familiarity: a visit ticks the place, a fix closes a pencilled leg, the data round-trips through its save string;
    /// "where are we": 60 answers at known spots give a median error near 1.18 sigma and words naming a reference, the
    /// scout key path answers, circles stay at three; the fog veil's dynamic texture is rebuilt and swapped 20 times
    /// (CreateFromByteArray, release a few frames later) without errors.
    /// </summary>
    public sealed class AutoTestMap
    {
        private readonly Mission _world;
        private readonly Action<bool, string> _check;
        private readonly Action<string> _record;

        public AutoTestMap(Mission world, Action<bool, string> check, Action<string> record)
        {
            _world = world;
            _check = check;
            _record = record;
        }

        private void Shot(string name)
        {
            try
            {
                string dir = Path.Combine(ModulePaths.Own, "screens");
                Directory.CreateDirectory(dir);
                Utilities.TakeScreenshotAsPng(Path.Combine(dir, name + ".png"));
                _record($"  screenshot screens/{name}.png");
            }
            catch (Exception e)
            {
                _record($"  screenshot {name} failed: {e.Message}");
            }
        }

        public IEnumerable<float> Run()
        {
            WorldMapView view = WorldMapView.Current;
            _check(view != null, "the world map view is on the mission screen");
            if (view == null) yield break;
            WorldMapSheet s = WorldMapState.Sheet;
            _check(s != null, $"a baked sheet: {s?.Style} {s?.Stamp} ({s?.Landmarks.Count} landmarks, {s?.Links.Count} road links, {s?.Drawn.Count} places drawn, warp {s?.HasWarp})");
            if (s == null) yield break;
            // 1. Textures (spike 1: LoadTextureFromPath on a DDS with mips).
            Texture t = WorldMapTextures.EngineOf(s.TextureFile), a = WorldMapTextures.EngineOf(s.AtlasFile);
            _check(t != null && t.Width == 4096 && t.Height == 4096, $"sheet texture {s.TextureFile}: {t?.Width} x {t?.Height}, {(t?.MemorySize ?? 0) / 1048576.0:F1} MB, loaded {t?.IsLoaded()}");
            _check(a != null && a.Width > 0, $"atlas {s.AtlasFile}: {a?.Width} x {a?.Height}, loaded {a?.IsLoaded()}");
            _record($"  last texture load {WorldMapTextures.LastLoadMs:F0} ms{(WorldMapTextures.LastError != null ? ", error " + WorldMapTextures.LastError : "")}");

            // 2. The transform, both bakes.
            string folder = WorldMapSheet.FolderFor(WorldData.Root);
            foreach (string style in new[] { "traveller", "precise" })
            {
                WorldMapSheet sh = style == s.Style ? s : WorldMapSheet.Load(folder, style);
                if (sh == null) { _record($"  no {style} bake"); continue; }
                foreach (string id in new[] { "town_EN1", "town_V1", "town_K3" })
                {
                    if (!WorldPlaces.ById.TryGetValue(id, out Place p)) { _check(false, $"{id} placed in the world"); continue; }
                    Vec2 uv = sh.WorldToUV(p.Centre);
                    Vec2 back = sh.UVToWorld(uv);
                    float err = (back - p.Centre).Length;
                    bool drawn = sh.Style == "precise" || sh.Drawn.Contains(id);
                    _check(uv.x > 0.02f && uv.x < 0.98f && uv.y > 0.02f && uv.y < 0.98f && err < 25f && drawn,
                           $"{style}: {id} at world ({p.Centre.x:F0},{p.Centre.y:F0}) -> uv ({uv.x:F4},{uv.y:F4}) -> back {err:F1} m off; drawn on the sheet {drawn}");
                }
            }

            // 2b. D084 (map_sheet_window_origin): the sheet's road links, kept in scene metres, reach Sargot's centre. On a window world
            // without the shift they lie in the whole map's metres, ~20 km off (the valley's origin is 11396, 16280).
            if (WorldPlaces.ById.TryGetValue("town_V1", out Place sargot) && s.Links.Count > 0)
            {
                float nearest = float.MaxValue;
                foreach (MapRoadLink l in s.Links)
                    foreach (Vec2 q in l.Points) nearest = Math.Min(nearest, (q - sargot.Centre).Length);
                _check(nearest < 2000f, $"the sheet's road links come within {nearest:F0} m of Sargot's centre (sheet offset ({s.SceneOffset.x:F0},{s.SceneOffset.y:F0}), " +
                                        $"world origin ({LivingWorld.Origin.x:F0},{LivingWorld.Origin.y:F0}), map_sheet_window_origin {(BattleSettings.MapSheetWindowOrigin ? 1 : 0)})");
            }

            // 3. Open, zoom, pan, close over the running world.
            for (int i = 0; i < 20 && !view.CanOpen(out _); i++) yield return 0.5f;
            _check(view.CanOpen(out string why), $"the map may open now ({why ?? "yes"})");
            float t0 = _world.CurrentTime;
            CampaignTime c0 = CampaignTime.Now;
            bool opened = view.Open();
            _check(opened && view.IsOpen && WorldMapState.Open, $"M's map opened in {view.LastOpenMs:F1} ms, {WorldMapState.Marks.Count} marks");
            if (!opened) yield break;
            yield return 1.5f;
            Shot($"map_{s.Style}_1x");
            {
                // The key legend sits in the side panel, right of the map, clear of the campaign message log (lower left).
                CweMapCanvasWidget canvas = CweMapCanvasWidget.Current;
                TaleWorlds.GauntletUI.BaseTypes.Widget legend = canvas?.ParentWidget?.FindChild("Legend", true);
                float mapRight = canvas == null ? 0f : canvas.GlobalPosition.X + canvas.Size.X;
                _check(legend != null && legend.IsVisible && legend.GlobalPosition.X >= mapRight - 1f,
                       $"the key legend is shown right of the map (legend x {legend?.GlobalPosition.X:F0}, map right edge {mapRight:F0}, visible {legend?.IsVisible})");
            }
            if (WorldPlaces.ById.TryGetValue("town_EN1", out Place en1))
            {
                Vec2 uv = s.WorldToUV(en1.Centre);
                WorldMapState.CenterU = uv.x;
                WorldMapState.CenterV = uv.y;
            }
            view.ZoomBy(4f);
            yield return 1.5f;
            _check(Math.Abs(WorldMapState.Zoom - Math.Min(4f, WorldMapState.MaxZoom)) < 0.01f, $"zoomed to {WorldMapState.Zoom:F2}x");
            Shot($"map_{s.Style}_4x_epicrotea");
            float u0 = WorldMapState.CenterU;
            WorldMapState.CenterU += 0.05f;
            WorldMapState.ClampView();
            _check(Math.Abs(WorldMapState.CenterU - u0 - 0.05f) < 1e-3f, "panned");
            yield return 1f;
            _check(_world.CurrentTime > t0 + 2f && CampaignTime.Now > c0, $"the world kept running under the map (mission +{_world.CurrentTime - t0:F1} s, campaign {c0} -> {CampaignTime.Now})");
            view.Close("test");
            yield return 0.5f;
            _check(!view.IsOpen && !WorldMapState.Open, $"closed ({view.LastCloseReason}); opened {view.Opened} / closed {view.Closed}");

            // 4. Familiarity: a visit ticks the place, a fix closes a leg, the save string round-trips.
            TravelFamiliarityBehavior fam = TravelFamiliarityBehavior.Instance;
            _check(fam != null, "the travel familiarity behaviour is in the campaign");
            if (fam != null && en1 != null)
            {
                int v0 = fam.Visits("town_EN1"), legs0 = fam.D.Legs.Count;
                fam.Sample(en1.Centre + new Vec2(1500f, 0f), null);
                fam.Sample(en1.Centre + new Vec2(900f, 0f), null);
                fam.Sample(en1.Centre + new Vec2(400f, 0f), null);
                fam.Sample(en1.Centre, "town_EN1");
                Place other = WorldPlaces.All.Where(q => q.Kind == "village").OrderBy(q => (q.Centre - en1.Centre).Length).First();
                fam.Sample(en1.Centre + (other.Centre - en1.Centre) * 0.5f, null);
                fam.Sample(other.Centre, other.Id);
                _check(fam.Visits("town_EN1") >= Math.Max(1, v0) && fam.Visits(other.Id) >= 1 && fam.D.FixSettlement == other.Id,
                       $"visits: town_EN1 {v0} -> {fam.Visits("town_EN1")}, {other.Id} {fam.Visits(other.Id)}; last fix {fam.D.FixKind} {fam.D.FixSettlement}");
                _check(fam.D.Legs.Count > legs0, $"pencilled legs {legs0} -> {fam.D.Legs.Count} (the last {fam.D.Legs.LastOrDefault()?.P.Count} points, road {fam.D.Legs.LastOrDefault()?.Road})");
                string json = JsonConvert.SerializeObject(fam.D);
                var back = JsonConvert.DeserializeObject<TravelFamiliarityBehavior.Data>(json);
                _check(back != null && back.Settlements.Count == fam.D.Settlements.Count && back.Legs.Count == fam.D.Legs.Count,
                       $"the save string round-trips ({json.Length / 1024.0:F1} KB: {back?.Settlements.Count} places, {back?.Legs.Count} legs, {back?.Circles.Count} circles)");
                view.Open();
                yield return 1f;
                int ticks = WorldMapState.Marks.Count(m => (m.Cell == "tick" || m.Cell == "dot") && (m.Link == "town_EN1" || m.Link == other.Id));
                int strokes = WorldMapState.Marks.Count(m => m.Kind == MarkKind.Stroke);
                _check(s.Style == "precise" || ticks >= 2 && strokes >= 1, $"marks on the open map: {ticks} ink ticks for the two places, {strokes} pencil strokes, {WorldMapState.Marks.Count} in all");
                // Clearly visible (playtest: too faint): solid ticks beside the glyph on a halo, legs >= 5 px with a halo.
                MapMark tick = WorldMapState.Marks.FirstOrDefault(m => m.Cell == "tick" && m.Link == "town_EN1");
                bool tickHalo = WorldMapState.Marks.Any(m => m.Cell == "tick" && m.Link == null && m.SizePx > (tick?.SizePx ?? 99f));
                // the graphite line itself (the pale halo under it is wider and fainter)
                MapMark leg = WorldMapState.Marks.Where(m => m.Kind == MarkKind.Stroke && m.Alpha >= 0.8f).OrderBy(m => m.SizePx).FirstOrDefault();
                bool legHalo = leg != null && WorldMapState.Marks.Any(m => m.Kind == MarkKind.Stroke && m.SizePx > leg.SizePx && m.Alpha < leg.Alpha);
                _check(s.Style == "precise" || tick != null && tick.SizePx >= 28f && tick.Alpha >= 0.99f && Math.Abs(tick.OffsetX) >= 12f && tickHalo && leg != null && leg.SizePx >= 5f && leg.Alpha >= 0.85f && legHalo,
                       $"visible ink and pencil: tick {tick?.SizePx:F0} px, alpha {tick?.Alpha:F2}, offset {tick?.OffsetX:F0} px, halo {tickHalo}; leg {leg?.SizePx:F0} px, alpha {leg?.Alpha:F2}, halo {legHalo}");
                Shot($"map_{s.Style}_marks");
                view.Close("test");
                yield return 0.5f;
            }

            // 4b. Recognition: in a region with 12 h, a visited town just ahead reads "<name>, ahead".
            if (fam != null && en1 != null && _world.MainAgent != null)
            {
                Agent me = _world.MainAgent;
                Vec2 facing = (me.HasMount ? me.MountAgent.LookDirection : me.LookDirection).AsVec2.Normalized();
                Vec2 at = en1.Centre - facing * (en1.Radius + 350f);   // nothing else can stand nearer ahead
                Place region = WorldPlaces.RegionOf(at);
                if (!fam.D.Hours.TryGetValue("main", out var hours)) fam.D.Hours["main"] = hours = new Dictionary<string, float>();
                hours.TryGetValue(region.Id, out float h0);
                hours[region.Id] = Math.Max(h0, Recognition.FamiliarHours + 1f);
                int lines0 = view.Recognition.Lines;
                view.Recognition.Tick(2f, me, at, false);
                _check(view.Recognition.Lines > lines0 && view.Recognition.LastLine?.Contains(en1.Settlement.Name.ToString()) == true,
                       $"recognition in a familiar region ({region.Id}, {hours[region.Id]:F0} h): \"{view.Recognition.LastLine}\"");
                hours[region.Id] = h0;
            }

            // 5. Where are we: sigma, the error it gives, the words, the circles.
            WhereAreWe.TestMode = true;
            try
            {
                var rng = new Random(11);
                WhereAreWe.SeedForTests(1084);
                var ratios = new List<float>();
                int named = 0, doubled = 0;
                List<Place> towns = WorldPlaces.All.Where(q => q.Kind == "town").ToList();
                string sample = null;
                for (int k = 0; k < 400; k++)
                {
                    Place q = towns[rng.Next(towns.Count)];
                    double ang = rng.NextDouble() * Math.PI * 2, r = 800 + rng.NextDouble() * 2500;
                    var at = q.Centre + new Vec2((float)(Math.Cos(ang) * r), (float)(Math.Sin(ang) * r));
                    WhereAreWe.Answer ans = WhereAreWe.Ask(Hero.MainHero.CharacterObject, Hero.MainHero, at, null);
                    if (ans == null) continue;
                    ratios.Add((ans.Estimate - at).Length / Math.Max(1f, ans.Sigma));
                    if (!string.IsNullOrEmpty(ans.Text) && WorldPlaces.All.Any(x => ans.Text.Contains(x.Settlement.Name.ToString())) || (s.Landmarks.Any(l => ans.Text.Contains(l.Name)))) named++;
                    sample ??= $"{ans.Text} (sigma {ans.Sigma:F0} m)";
                    if (ans.Text.IndexOf("somewhere", StringComparison.OrdinalIgnoreCase) != ans.Text.LastIndexOf("somewhere", StringComparison.OrdinalIgnoreCase)) doubled++;
                    if (k % 40 == 39) yield return 0.05f;
                }
                ratios.Sort();
                float median = ratios.Count > 0 ? ratios[ratios.Count / 2] : 0f;
                // 2-D Gaussian error: |e - p| is Rayleigh, median sigma * sqrt(2 ln 2) = 1.177 sigma; 400 answers put the
                // sample median within about +-0.06 sigma of it.
                _check(ratios.Count >= 380 && median > 1.08f && median < 1.28f, $"{ratios.Count} answers: median error {median:F2} sigma (expected 1.18)");
                string vague = WhereAreWe.Words(Hero.MainHero.CharacterObject, Hero.MainHero, towns[0].Centre + new Vec2(2500f, 0f), 6000f);
                // "Somewhere near X" or "Somewhere within sight of X" (the reference nearest the guess decides), after a culture's
                // voice if any: the hedge's one "somewhere" and no second
                int first = vague.IndexOf("somewhere ", StringComparison.OrdinalIgnoreCase);
                _check(doubled == 0 && first >= 0 && vague.IndexOf("somewhere", first + 1, StringComparison.OrdinalIgnoreCase) < 0,
                       $"wording: no doubled \"somewhere\" in {ratios.Count} answers ({doubled} found); a very vague one reads \"{vague}\"");
                _check(named >= ratios.Count * 0.9f, $"{named} of {ratios.Count} answers name a settlement or landmark; e.g. \"{sample}\"");
                _check(fam == null || fam.D.Circles.Count <= 3, $"circles kept: {fam?.D.Circles.Count}");
                view.AskScout();
                _check(WhereAreWe.LastAnswer != null, $"the scout key path answers: {WhereAreWe.LastAnswer?.Character?.Name}: \"{WhereAreWe.LastAnswer?.Text}\"");
            }
            finally
            {
                WhereAreWe.TestMode = false;
            }

            // 6. The fog veil's dynamic texture (spike 3: CreateFromByteArray, R/B order, swap and release).
            var px = new byte[512 * 512 * 4];
            int swaps = 0;
            for (int k = 0; k < 20; k++)
            {
                for (int i = 0; i < px.Length; i += 4)
                {
                    int x = (i / 4) % 512, y = (i / 4) / 512;
                    bool corner = x < 64 && y < 64;
                    px[i] = (byte)(corner ? 255 : 30);        // red in the top-left corner (the byte order check)
                    px[i + 1] = (byte)(k * 12);
                    px[i + 2] = 30;
                    px[i + 3] = 200;
                }
                if (WorldMapTextures.SetVeil(px, 512, 512) != null) swaps++;
                yield return 0.5f;
            }
            _check(swaps == 20, $"fog veil rebuilt and swapped {swaps} of 20 times (CreateFromByteArray)");
            if (s.Style != "precise") WorldMapState.Veil = null;   // the traveller sheet has no fog
            _record($"  seen parties remembered {view.SeenParties}; explored fog cells {fam?.ExploredCount()}; danger warnings {view.DangerWarnings}");
        }
    }
}
