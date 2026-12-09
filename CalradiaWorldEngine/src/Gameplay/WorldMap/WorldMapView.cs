using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.MissionViews;
using TaleWorlds.MountAndBlade.View.Screens;
using TaleWorlds.ScreenSystem;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.WorldMap
{
    /// <summary>
    /// The world map on M (MAP_UI_DESIGN.md 3 and 9, MAP_UI_ENGINE.md): a Gauntlet layer at priority 45 on the mission
    /// screen (under conversations and the escape menu), showing the baked sheet in one canvas widget. The world keeps
    /// running (battle_settings map_pause=1 pauses it).
    /// Two styles (battle_settings map_style: 0 traveller, the default; 1 precise):
    /// - traveller: the crude itinerary sheet, no player marker; the owner's ink (ticks at visited places), the pencilled
    ///   route up to the last fix, companions' circles from "where are we", pencil pins, and in a very familiar region
    ///   the player's own "about here" ring. Space goes to the last place you were sure of.
    /// - precise: the player's arrow, settlements tinted by their owner's colour (towns always, castles from 1.5x,
    ///   villages from 3x; sieges and raids flagged), spotted hideouts, tracked quest targets, parties seen in the world
    ///   (live, then fading for a day), pins and a waypoint, under a fog of war (a 512 x 512 veil rebuilt when cells are
    ///   explored).
    /// The map doesn't open in a conversation, a menu (but the unseen settlement visit), the player's battle, captivity;
    /// it closes when one starts. It does not pause the world: a hostile party coming within 1 km is announced over it
    /// (user decision 2026-10-15: warn, don't pause). Also samples the player for the familiarity behaviour every
    /// 0.5 s, gives the quiet "X, ahead" recognition lines (<see cref="Recognition"/>), and takes the "ask the scout" key
    /// (H; again within 3 s: the men).
    /// </summary>
    public class WorldMapView : MissionView
    {
        public static WorldMapView Current { get; private set; }

        public static bool Precise => BattleSettings.MapStyle == 1;

        private GauntletLayer _layer;
        private GauntletMovieIdentifier _movie;
        private WorldMapVM _vm;
        private float _sampleTimer, _refreshTimer, _t, _askPressedAt = -99f, _lastClickAt = -99f;
        private string _lastClickLink;
        private int _builtMarks = -1, _builtFog = -1;
        private Vec2 _selfRing = Vec2.Invalid;
        private float _selfRingSigma;
        private readonly Dictionary<MobileParty, (Vec2 At, float Hour)> _seen = new Dictionary<MobileParty, (Vec2, float)>();
        private int[] _veilIndex;
        private readonly Recognition _recognition = new Recognition();
        private readonly Dictionary<MobileParty, float> _warned = new Dictionary<MobileParty, float>();
        public const float DangerMetres = 1000f;

        /// <summary>Tests: the recognition lines given so far.</summary>
        internal Recognition Recognition => _recognition;
        public int DangerWarnings { get; private set; }

        public bool IsOpen => _layer != null;
        public int Opened { get; private set; }
        public int Closed { get; private set; }
        public double LastOpenMs { get; private set; }
        public string LastCloseReason { get; private set; }
        public int SeenParties => _seen.Count;

        public override void OnMissionScreenInitialize()
        {
            base.OnMissionScreenInitialize();
            Current = this;
            try
            {
                CweMapKeys.Register();
                CweMapKeys.AddTexts();   // (the key names in Options > Keys; again after a language change)
                MissionScreen.SceneLayer?.Input.RegisterHotKeyCategory(CweMapKeys.Category);
                WorldPlaces.Load(Mission.SceneName);
                LoadSheet();
            }
            catch (Exception e)
            {
                Log.Info($"world map: setup failed: {e.GetType().Name}: {e.Message}");
            }
        }

        public override void OnMissionScreenFinalize()
        {
            Close("mission end");
            WorldMapTextures.Clear();
            WorldMapState.Sheet = null;
            WorldMapState.SheetTexture = WorldMapState.Atlas = WorldMapState.Veil = null;
            if (Current == this) Current = null;
            base.OnMissionScreenFinalize();
        }

        /// <summary>The newest bake of the chosen style (else the other one), its textures preloaded.</summary>
        private void LoadSheet()
        {
            string folder = WorldMapSheet.FolderFor(WorldData.Root);
            string style = Precise ? "precise" : "traveller";
            WorldMapSheet s = WorldMapSheet.Load(folder, style) ?? WorldMapSheet.Load(folder, Precise ? "traveller" : "precise");
            WorldMapState.Sheet = s;
            if (s == null)
            {
                Log.Info($"world map: no baked sheet in {folder} (tools/world/map_prototype/render_map.py --style {style} --bake)");
                return;
            }
            WorldMapState.SheetTexture = WorldMapTextures.Get(folder, s.TextureFile);
            WorldMapState.Atlas = WorldMapTextures.Get(folder, s.AtlasFile);
            WorldMapState.MaxZoom = s.Style == "precise" ? 8f : 4f;
            if (TravelFamiliarityBehavior.Instance != null) TravelFamiliarityBehavior.Instance.WorldSize = s.World;
            Log.Info($"world map: sheet {s.Style} {s.Stamp} ({s.Landmarks.Count} landmarks, {s.Links.Count} road links, {s.Drawn.Count} places drawn, warp {s.HasWarp})");
        }

        // ---- where the player is ----

        /// <summary>The player's world position: the settlement's centre while inside one of its interiors (the pocket is
        /// in the sky above it), else the agent's, else the main party's.</summary>
        public static Vec2 PlayerWorldPosition()
        {
            if (Interiors.Interiors.IsInside && Interiors.Interiors.Current != null &&
                WorldPlaces.ById.TryGetValue(Interiors.Interiors.Current.SettlementId, out Place p)) return p.Centre;
            Agent me = Mission.Current?.MainAgent;
            if (me != null) return me.Position.AsVec2;
            return MobileParty.MainParty != null ? LivingWorld.MapToScene(MobileParty.MainParty.Position.ToVec2()) : Vec2.Zero;
        }

        /// <summary>The settlement the player is in (a visit, or one of its interiors), or null.</summary>
        public static string PlayerSettlementId()
        {
            if (Interiors.Interiors.IsInside) return Interiors.Interiors.Current?.SettlementId;
            Settlement s = MobileParty.MainParty?.CurrentSettlement;
            return s != null && (s.IsTown || s.IsCastle || s.IsVillage) ? s.StringId : null;
        }

        // ---- tick ----

        public override void OnMissionScreenTick(float dt)
        {
            base.OnMissionScreenTick(dt);
            _t += dt;
            try
            {
                Tick(dt);
            }
            catch (Exception e)
            {
                Log.Info($"world map: tick failed: {e.GetType().Name}: {e.Message} at {e.StackTrace?.Replace("\r", "").Replace("\n", " | ")}");
            }
        }

        private void Tick(float dt)
        {
            if (Campaign.Current == null || Context.OpenWorldCampaignContext.Current == null) return;
            if ((_sampleTimer -= dt) <= 0f)
            {
                _sampleTimer = 0.5f;
                Vec2 p = PlayerWorldPosition();
                TravelFamiliarityBehavior.Instance?.Sample(p, PlayerSettlementId());
                if (Precise) UpdateSeen(p);
            }
            _recognition.Tick(dt, Mission.MainAgent, PlayerWorldPosition(), PlayerSettlementId() != null);
            if (!IsOpen)
            {
                InputContext scene = MissionScreen.SceneLayer?.Input;
                if (scene == null || !CanOpen(out _)) return;
                if (CweMapKeys.Pressed(CweMapKeys.OpenMap, scene)) Open();
                else if (CweMapKeys.Pressed(CweMapKeys.AskScout, scene))   // (a raid being walked waits on ' now: VC2)
                {
                    if (_t - _askPressedAt < 3f) AskMen();
                    else AskScout();
                    _askPressedAt = _t;
                }
                return;
            }
            string why = CloseReason();
            if (why != null)
            {
                Close(why);
                return;
            }
            WarnOfDanger();
            InputContext input = _layer.Input;
            bool typing = _layer.IsFocusedOnInput();
            if (!typing && (CweMapKeys.Pressed(CweMapKeys.OpenMap, input) || input.IsHotKeyReleased("Exit")))
            {
                Close("closed by the player");
                return;
            }
            if (!typing) Keys(input, dt);
            Clicks();
            if ((_refreshTimer -= dt) <= 0f || _builtMarks != (TravelFamiliarityBehavior.Instance?.MarksVersion ?? 0))
            {
                _refreshTimer = 0.25f;
                RebuildMarks();
                if (Precise) RebuildVeil();
            }
            UpdateTexts();
        }

        private void Keys(InputContext input, float dt)
        {
            float pan = 0.6f / WorldMapState.Zoom * dt;
            if (input.IsKeyDown(InputKey.W) || input.IsKeyDown(InputKey.Up)) WorldMapState.CenterV -= pan;
            if (input.IsKeyDown(InputKey.S) || input.IsKeyDown(InputKey.Down)) WorldMapState.CenterV += pan;
            if (input.IsKeyDown(InputKey.A) || input.IsKeyDown(InputKey.Left)) WorldMapState.CenterU -= pan;
            if (input.IsKeyDown(InputKey.D) || input.IsKeyDown(InputKey.Right)) WorldMapState.CenterU += pan;
            if (input.IsKeyPressed(InputKey.Equals) || input.IsKeyPressed(InputKey.NumpadPlus)) ZoomBy(1.25f);
            if (input.IsKeyPressed(InputKey.Minus) || input.IsKeyPressed(InputKey.NumpadMinus)) ZoomBy(0.8f);
            if (input.IsKeyPressed(InputKey.L)) _vm.ExecuteToggleLegend();
            if (input.IsKeyPressed(InputKey.Space)) CentreOnHome();
            WorldMapState.ClampView();
        }

        public void ZoomBy(float f)
        {
            WorldMapState.Zoom *= f;
            WorldMapState.ClampView();
        }

        /// <summary>Precise: the player. Traveller: the last fix (the newest circle if none) -- there is no player marker.</summary>
        private void CentreOnHome()
        {
            WorldMapSheet s = WorldMapState.Sheet;
            if (s == null) return;
            Vec2 at;
            TravelFamiliarityBehavior fam = TravelFamiliarityBehavior.Instance;
            if (Precise) at = PlayerWorldPosition();
            else if (fam != null && fam.D.FixHour >= 0f) at = new Vec2(fam.D.FixX, fam.D.FixY);
            else if (fam != null && fam.D.Circles.Count > 0) at = new Vec2(fam.D.Circles.Last().X, fam.D.Circles.Last().Y);
            else return;
            Vec2 uv = s.WorldToUV(at);
            WorldMapState.CenterU = uv.x;
            WorldMapState.CenterV = uv.y;
        }

        // ---- open, close ----

        public bool CanOpen(out string why)
        {
            why = null;
            Mission m = Mission;
            Campaign c = Campaign.Current;
            if (WorldMapState.Sheet == null || WorldMapState.SheetTexture == null) why = "no baked sheet";
            else if (m.MainAgent == null) why = "no player";
            else if (m.Mode == MissionMode.Conversation || m.Mode == MissionMode.Battle || m.Mode == MissionMode.Deployment) why = $"mission mode {m.Mode}";
            else if (Context.OpenWorldCampaignContext.InPlayerFight) why = "in a battle";
            else if (c.ConversationManager?.IsConversationInProgress == true) why = "in a conversation";
            else if (c.CurrentMenuContext != null && !Settlements.SettlementPresence.IsHiddenVisitMenu(c.CurrentMenuContext)) why = "a menu is open";
            else if (PlayerCaptivity.IsCaptive) why = "a prisoner";
            else if (!(ScreenManager.TopScreen is MissionScreen)) why = "a screen is open";
            return why == null;
        }

        private string CloseReason()
        {
            if (!CanOpen(out string why) && why != "a screen is open") return why;   // the encyclopedia opens over the map
            return null;
        }

        /// <summary>The map doesn't pause the world, so it warns: a hostile party within 1 km is named over the map (once
        /// per party per half minute), with how far off it is. The encounter itself closes the map (a conversation, a
        /// battle).</summary>
        private void WarnOfDanger()
        {
            Vec2 p = PlayerWorldPosition();
            IFaction mine = Hero.MainHero?.MapFaction;
            if (mine == null) return;
            Sight.SightLogic sight = BattleSettings.LineOfSight && Sight.SightLogic.Ready ? Sight.SightLogic.Instance : null;
            foreach (MobileParty mp in MobileParty.All)
            {
                if (mp == MobileParty.MainParty || !mp.IsActive || mp.CurrentSettlement != null || mp.MapFaction == null || !mp.MapFaction.IsAtWarWith(mine)) continue;
                Vec2 there = LivingWorld.MapToScene(mp.Position.ToVec2());
                float d = (there - p).Length;
                if (d > DangerMetres || _warned.TryGetValue(mp, out float at) && _t - at < 30f) continue;
                // R-92 line of sight: only a party seen, or heard (then without its name).
                bool heardOnly = false;
                if (sight != null)
                {
                    if (!sight.PlayerSees(mp))
                    {
                        if (!sight.PlayerHears(mp)) continue;
                        heardOnly = true;
                    }
                }
                _warned[mp] = _t;
                DangerWarnings++;
                Vec2 off = there - p;
                string line = heardOnly
                    ? $"{(mp.Party.NumberOfMenWithHorse * 2 > mp.MemberRoster.TotalManCount ? "Hoofbeats" : "Men moving")} to the {Sight.SightRules.Compass(off.x, off.y)}, about {d / 1000f:F1} km off!"
                    : $"{mp.Name} {(d < 300f ? "is upon you" : "approaching")}, {d / 1000f:F1} km off!";
                InformationManager.DisplayMessage(new InformationMessage(line, new Color(0.95f, 0.35f, 0.25f)));
                if (_vm != null) _vm.AnswerText = line;
                Log.Info("world map: danger: " + line);
            }
        }

        public bool Open()
        {
            if (IsOpen) return true;
            if (!CanOpen(out string why))
            {
                Log.Info($"world map: not opened ({why})");
                return false;
            }
            var w = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                _vm = new WorldMapVM(this, !Precise);
                _layer = new GauntletLayer("CweWorldMap", 45);
                _layer.Input.RegisterHotKeyCategory(HotKeyManager.GetCategory("GenericPanelGameKeyCategory"));
                _layer.Input.RegisterHotKeyCategory(CweMapKeys.Category);
                _movie = _layer.LoadMovie("CweWorldMap", _vm);
                _layer.InputRestrictions.SetInputRestrictions(true, InputUsageMask.All);
                MissionScreen.AddLayer(_layer);
                _layer.IsFocusLayer = true;
                ScreenManager.TrySetFocus(_layer);
                WorldMapState.Open = true;
                WorldMapState.MinZoom = 1f;
                if (Precise || Opened == 0) CentreOnHome();
                if (Opened == 0) _vm.LegendVisible = true;   // shown the first time
                OwnReckoning();
                _builtFog = -1;
                RebuildMarks();
                if (Precise) RebuildVeil();
                UpdateTexts();
                if (BattleSettings.MapPause) MBCommon.PauseGameEngine();
                Opened++;
                LastOpenMs = w.Elapsed.TotalMilliseconds;
                Log.Info($"world map: opened ({WorldMapState.Sheet.Style}) in {LastOpenMs:F1} ms, zoom {WorldMapState.Zoom:F2}, {WorldMapState.Marks.Count} marks");
                return true;
            }
            catch (Exception e)
            {
                Log.Info($"world map: open failed: {e.GetType().Name}: {e.Message}");
                Close("open failed");
                return false;
            }
        }

        public void Close(string reason = "closed")
        {
            if (_layer == null) return;
            WorldMapState.Open = false;
            try
            {
                _layer.IsFocusLayer = false;
                _layer.InputRestrictions.ResetInputRestrictions();
                ScreenManager.TryLoseFocus(_layer);
                if (_movie != null) _layer.ReleaseMovie(_movie);
                MissionScreen.RemoveLayer(_layer);
                _vm?.OnFinalize();
            }
            catch (Exception e)
            {
                Log.Info($"world map: closing: {e.GetType().Name}: {e.Message}");
            }
            if (BattleSettings.MapPause) MBCommon.UnPauseGameEngine();
            _layer = null;
            _movie = null;
            _vm = null;
            Closed++;
            LastCloseReason = reason;
            Log.Info($"world map: closed ({reason})");
        }

        // ---- clicks, hover, texts ----

        private MapMark MarkAt(Vec2 uv, float px)
        {
            float r = px / Math.Max(1f, WorldMapState.Zoom * 1000f);   // ~px at a 1000 px tall canvas
            MapMark best = null;
            float bd = r;
            foreach (MapMark m in WorldMapState.Marks)
            {
                if (m.Kind != MarkKind.Icon || m.Link == null && m.Hover == null || WorldMapState.Zoom < m.MinZoom) continue;
                float d = (m.UV - uv).Length;
                if (d < bd)
                {
                    bd = d;
                    best = m;
                }
            }
            return best;
        }

        private void Clicks()
        {
            WorldMapSheet s = WorldMapState.Sheet;
            if (WorldMapState.PendingClick.HasValue)
            {
                Vec2 uv = WorldMapState.PendingClick.Value;
                WorldMapState.PendingClick = null;
                MapMark m = MarkAt(uv, 16f);
                Place place = m?.Link != null && WorldPlaces.ById.TryGetValue(m.Link, out Place pl) ? pl : null;
                if (place == null && !Precise)
                {
                    // Traveller: the sheet draws the places; a click picks the drawn place under it.
                    Vec2 world = s.UVToWorld(uv);
                    place = WorldPlaces.Nearest(world, q => s.Drawn.Contains(q.Id));
                    if (place != null && (s.WorldToUV(place.Centre) - uv).Length * WorldMapState.Zoom * 1000f > 20f) place = null;
                }
                if (place != null && place.Id == _lastClickLink && _t - _lastClickAt < 0.45f)
                {
                    _vm.InfoSettlementId = place.Id;
                    _vm.ExecuteOpenEncyclopedia();
                }
                _lastClickAt = _t;
                _lastClickLink = place?.Id;
                _vm.InfoSettlementId = place?.Id;
                _vm.InfoText = place == null ? "" : Describe(place);
            }
            if (WorldMapState.PendingAltClick.HasValue)
            {
                Vec2 uv = WorldMapState.PendingAltClick.Value;
                WorldMapState.PendingAltClick = null;
                TravelFamiliarityBehavior fam = TravelFamiliarityBehavior.Instance;
                if (fam == null) return;
                Vec2 world = s.UVToWorld(uv);
                float near = 20f / Math.Max(1f, WorldMapState.Zoom * 1000f) * s.SourceSize / s.MS * s.World;   // ~20 px in metres
                if (_layer.Input.IsShiftDown()) fam.RemovePinNear(world, near);
                else
                {
                    var pin = fam.D.Pins.OrderBy(q => (new Vec2(q.X, q.Y) - world).Length).FirstOrDefault();
                    if (pin != null && (new Vec2(pin.X, pin.Y) - world).Length < near && Precise) fam.SetWaypoint(pin);
                    else fam.AddPin(world);
                }
            }
        }

        private string Describe(Place p)
        {
            Settlement s = p.Settlement;
            TravelFamiliarityBehavior fam = TravelFamiliarityBehavior.Instance;
            int visits = fam?.Visits(p.Id) ?? 0;
            string name = Precise ? s.Name.ToString() : WorldMapState.Sheet.NameOnSheet(p.Id, s.Name.ToString());
            string kind = p.Kind == "town" ? "town" : p.Kind == "castle" ? "castle" : p.Kind == "village" ? "village" : "hideout";
            string owner = s.OwnerClan != null ? $"{s.OwnerClan.Name}{(s.OwnerClan.Kingdom != null ? ", " + s.OwnerClan.Kingdom.Name : "")}" : "";
            string seen = visits > 0 ? $"\nVisited {(visits == 1 ? "once" : visits + " times")}" : "\nNot visited";
            if (!Precise) return $"{name}\nA {kind}{(owner.Length > 0 ? " of " + owner : "")}{seen}\n(double click: encyclopedia)";
            float d = (p.Centre - PlayerWorldPosition()).Length;
            string state = s.IsUnderSiege ? "\nUnder siege" : s.IsVillage && s.Village?.VillageState == Village.VillageStates.BeingRaided ? "\nBeing raided" : "";
            string pros = s.Town != null ? $"\nProsperity {s.Town.Prosperity:F0}" : "";
            return $"{name}\nA {kind}{(owner.Length > 0 ? " of " + owner : "")}{pros}{state}\n{d / 4830f:F1} leagues ({d / 1000f:F1} km) from you{seen}\n(double click: encyclopedia)";
        }

        private void UpdateTexts()
        {
            if (_vm == null) return;
            Vec2 h = WorldMapState.HoverUV;
            MapMark m = h.IsValid ? MarkAt(h, 14f) : null;
            _vm.HoverText = m?.Hover ?? "";
            string zoom = $"{WorldMapState.Zoom:F1}x";
            if (Precise && h.IsValid && WorldMapState.Sheet != null)
            {
                float d = (WorldMapState.Sheet.UVToWorld(h) - PlayerWorldPosition()).Length;
                _vm.ReadoutText = $"{zoom}   {d / 4830f:F1} leagues ({d / 1000f:F1} km) from you";
            }
            else _vm.ReadoutText = zoom;
        }

        // ---- asking ----

        public void AskHero(Hero h)
        {
            if (h == null) return;
            WhereAreWe.Answer a = WhereAreWe.Ask(h.CharacterObject, h, PlayerWorldPosition(), PlayerSettlementId());
            Show(a, h == Hero.MainHero ? "You reckon" : $"{h.Name} reckons");
        }

        public void AskScout()
        {
            Hero s = WhereAreWe.Scout();
            if (s != null) AskHero(s);
            else AskMen();
        }

        public void AskMen()
        {
            CharacterObject c = WhereAreWe.BestTroop(PlayerWorldPosition());
            if (c == null)
            {
                AskHero(Hero.MainHero);
                return;
            }
            WhereAreWe.Answer a = WhereAreWe.Ask(c, null, PlayerWorldPosition(), PlayerSettlementId());
            Show(a, $"One of your {c.Name} reckons");
        }

        private void Show(WhereAreWe.Answer a, string who)
        {
            if (a == null) return;
            WhereAreWe.Say(a);
            if (_vm != null) _vm.AnswerText = $"{who}: \"{a.Text}\"";
            _builtMarks = -1;
        }

        /// <summary>Traveller: in a region the player knows well (48 h, 3 visits), their own pencil "about here" ring.</summary>
        private void OwnReckoning()
        {
            _selfRing = Vec2.Invalid;
            if (Precise || Hero.MainHero == null) return;
            TravelFamiliarityBehavior fam = TravelFamiliarityBehavior.Instance;
            Vec2 p = PlayerWorldPosition();
            Place region = WorldPlaces.RegionOf(p);
            if (fam == null || region == null || fam.RegionHours("main", region.Id) < 48f || fam.Visits(region.Id) < 3) return;
            float sigma = WhereAreWe.Sigma(Hero.MainHero.CharacterObject, Hero.MainHero, p, out _);
            if (sigma > 400f) return;
            var rng = new Random();
            double a = rng.NextDouble() * Math.PI * 2, r = sigma * Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble()));
            _selfRing = p + new Vec2((float)(Math.Cos(a) * r), (float)(Math.Sin(a) * r));
            _selfRingSigma = sigma;
        }

        // ---- marks ----

        private static readonly Color Graphite = new Color(0.12f, 0.12f, 0.14f);
        private static readonly Color OwnerInk = new Color(0.08f, 0.12f, 0.42f);
        private static readonly Color Halo = new Color(0.97f, 0.93f, 0.82f);
        /// <summary>Visibility (playtest 2026-10-15: ticks and legs were too faint): sizes in screen pixels.</summary>
        internal const float TickPx = 30f, TickHaloPx = 38f, TickOffsetPx = 17f, LegRoadPx = 6f, LegOffRoadPx = 5f;
        private static readonly Color WaxRed = new Color(0.62f, 0.08f, 0.06f);
        private static readonly Color Gold = new Color(0.85f, 0.65f, 0.15f);

        private void RebuildMarks()
        {
            WorldMapSheet s = WorldMapState.Sheet;
            TravelFamiliarityBehavior fam = TravelFamiliarityBehavior.Instance;
            List<MapMark> marks = WorldMapState.Marks;
            marks.Clear();
            _builtMarks = fam?.MarksVersion ?? 0;
            if (s == null) return;
            float hour = (float)CampaignTime.Now.ToHours;
            if (Precise) PreciseMarks(s, marks, hour);
            else
            {
                TravellerMarks(s, marks, fam, hour);
                if (BattleSettings.QuestMapRings) QuestRings(s, marks);
            }
            // pins (both styles)
            if (fam != null)
                foreach (TravelFamiliarityBehavior.Pin pin in fam.D.Pins)
                    marks.Add(Precise
                        ? new MapMark { Kind = MarkKind.Icon, Cell = "pin", UV = s.WorldToUV(new Vec2(pin.X, pin.Y)), SizePx = pin.Waypoint ? 30f : 24f, Color = pin.Waypoint ? Gold : WaxRed, Hover = pin.Waypoint ? "Waypoint" : "Pin" }
                        : new MapMark { Kind = MarkKind.Icon, Cell = "cross", UV = s.WorldToUV(new Vec2(pin.X, pin.Y)), SizePx = 16f, Color = Graphite, Alpha = 0.8f, Hover = "Your mark" });
            foreach (var provider in WorldMapState.Providers.ToList())
            {
                try { marks.AddRange(provider(s)); }
                catch (System.Exception e) { Log.Info($"world map: a mark provider failed: {e.Message}"); }
            }
        }

        private void TravellerMarks(WorldMapSheet s, List<MapMark> marks, TravelFamiliarityBehavior fam, float hour)
        {
            if (fam == null) return;
            // The pencilled route, leg by leg, up to the last fix (never to the live position).
            foreach (TravelFamiliarityBehavior.Leg leg in fam.D.Legs)
            {
                Vec2[] path = leg.P.Select(q => s.WorldToUV(new Vec2(q[0], q[1]))).ToArray();
                // a pale halo under the graphite, so the line reads over the sheet's red roads and dark hatching
                marks.Add(new MapMark { Kind = MarkKind.Stroke, Cell = "pencil", Path = path, SizePx = (leg.Road ? LegRoadPx : LegOffRoadPx) + 4f, Color = Halo, Alpha = 0.55f });
                marks.Add(new MapMark { Kind = MarkKind.Stroke, Cell = "pencil", Path = path, SizePx = leg.Road ? LegRoadPx : LegOffRoadPx, Color = Graphite, Alpha = leg.Road ? 0.95f : 0.85f });
            }
            // The owner's ink: a tick at every place visited (and a dot where the sheet doesn't draw it).
            foreach (KeyValuePair<string, TravelFamiliarityBehavior.SettlementFam> kv in fam.D.Settlements)
            {
                if (kv.Value.Visits <= 0 || !WorldPlaces.ById.TryGetValue(kv.Key, out Place p)) continue;
                Vec2 uv = s.WorldToUV(p.Centre);
                if (!s.Drawn.Contains(kv.Key)) marks.Add(new MapMark { Kind = MarkKind.Icon, Cell = "dot", UV = uv, SizePx = 9f, Color = OwnerInk, Alpha = 0.9f, Link = kv.Key, Hover = $"{p.Settlement.Name} (your hand)" });
                // beside the place (up and right, clear of a town's glyph), on a parchment halo
                marks.Add(new MapMark { Kind = MarkKind.Icon, Cell = "tick", UV = uv, OffsetX = TickOffsetPx, OffsetY = -TickOffsetPx, SizePx = TickHaloPx, Color = Halo, Alpha = 0.8f });
                marks.Add(new MapMark { Kind = MarkKind.Icon, Cell = "tick", UV = uv, OffsetX = TickOffsetPx, OffsetY = -TickOffsetPx, SizePx = TickPx, Color = OwnerInk, Alpha = 1f, Link = kv.Key, Hover = $"{s.NameOnSheet(kv.Key, p.Settlement.Name.ToString())}: visited" });
            }
            // Companions' circles: the last three, fading after two days.
            foreach (TravelFamiliarityBehavior.Circle c in fam.D.Circles)
            {
                float age = hour - c.Hour;
                float alpha = age < 48f ? 0.85f : Math.Max(0f, 0.85f * (1f - (age - 48f) / 24f));
                if (alpha <= 0.02f) continue;
                var at = new Vec2(c.X, c.Y);
                marks.Add(new MapMark { Kind = MarkKind.Ring, Cell = "ring", UV = s.WorldToUV(at), SizeUV = 2f * s.MetresToUV(at, c.R), Color = Graphite, Alpha = alpha, Hover = $"{c.Who} reckoned we were here" });
            }
            if (_selfRing.IsValid)
                marks.Add(new MapMark { Kind = MarkKind.Ring, Cell = "ring", UV = s.WorldToUV(_selfRing), SizeUV = 2f * s.MetresToUV(_selfRing, 1.2f * _selfRingSigma), Color = OwnerInk, Alpha = 0.55f, Hover = "About here, you reckon" });
        }

        /// <summary>The traveller map's quest marks (switch quest_map_rings; the precise style pins the same on its own): a pencilled
        /// ring in wax red about each tracked quest target -- close about a settlement, wide about a man or a party that moves --
        /// and a ring about each camp the player has heard of and not seen (HideoutRumours).</summary>
        private void QuestRings(WorldMapSheet s, List<MapMark> marks)
        {
            foreach (ITrackableBase t in TrackedObjects())
            {
                Vec3 mp = t.GetPosition();
                Vec2 w = LivingWorld.MapToScene(new Vec2(mp.x, mp.y));
                marks.Add(new MapMark
                {
                    Kind = MarkKind.Ring, Cell = "ring", UV = s.WorldToUV(w), SizeUV = 2f * s.MetresToUV(w, t is Settlement ? 350f : 900f),
                    Color = WaxRed, Alpha = 0.85f, Hover = "Your errand: " + (t.GetName()?.ToString() ?? "a quest"),
                });
            }
            Hideouts.HideoutRumours known = Hideouts.HideoutRumours.Instance;
            if (known == null) return;
            foreach (Place p in WorldPlaces.All)
            {
                if (p.Kind != "hideout" || p.Settlement.IsVisible || !known.Rumoured(p.Id, out Vec2 heard)) continue;
                marks.Add(new MapMark { Kind = MarkKind.Ring, Cell = "ring", UV = s.WorldToUV(heard), SizeUV = 2f * s.MetresToUV(heard, 600f), Color = Graphite, Alpha = 0.5f, Hover = "Bandits, said to be about here" });
            }
        }

        private static Color Owner(Settlement st)
        {
            uint c = st.OwnerClan?.Kingdom?.Color ?? st.OwnerClan?.Color ?? 0xFF808080u;
            Color k = Color.FromUint(c);
            var parchment = new Color(0.86f, 0.78f, 0.62f);
            return new Color(k.Red * 0.65f + parchment.Red * 0.35f, k.Green * 0.65f + parchment.Green * 0.35f, k.Blue * 0.65f + parchment.Blue * 0.35f);
        }

        private bool Explored(Vec2 world)
        {
            TravelFamiliarityBehavior fam = TravelFamiliarityBehavior.Instance;
            if (fam == null) return true;
            float cell = fam.WorldSize / TravelFamiliarityBehavior.FogN;
            int i = (int)(world.x / cell), j = (int)((fam.WorldSize - world.y) / cell);
            return i >= 0 && j >= 0 && i < TravelFamiliarityBehavior.FogN && j < TravelFamiliarityBehavior.FogN && fam.Explored(i, j);
        }

        private void PreciseMarks(WorldMapSheet s, List<MapMark> marks, float hour)
        {
            // Settlements: towns always (known by name), castles and villages once their country is explored.
            foreach (Place p in WorldPlaces.All)
            {
                Settlement st = p.Settlement;
                if (p.Kind == "hideout")
                {
                    if (!st.IsVisible)
                    {
                        // Not spotted: a rumour is an "about here" ring, never a place; a camp seen empty is an old camp.
                        var known = Hideouts.HideoutRumours.Instance;
                        if (known != null && known.Rumoured(p.Id, out Vec2 heard))
                            marks.Add(new MapMark { Kind = MarkKind.Ring, Cell = "ring", UV = s.WorldToUV(heard), SizeUV = 2f * s.MetresToUV(heard, 600f), Color = Graphite, Alpha = 0.5f, Hover = "Bandits, said to be about here" });
                        else if (known != null && known.Seen(p.Id))
                            marks.Add(new MapMark { Kind = MarkKind.Icon, Cell = "hideout", UV = s.WorldToUV(p.Centre), SizePx = 16f, Color = Graphite, Alpha = 0.45f, Hover = "An old camp", MinZoom = 1.5f });
                        continue;
                    }
                    bool infested = st.Hideout?.IsInfested == true;
                    marks.Add(new MapMark { Kind = MarkKind.Icon, Cell = "hideout", UV = s.WorldToUV(p.Centre), SizePx = 20f, Color = new Color(0.15f, 0.12f, 0.1f), Hover = infested ? "A bandit hideout" : "A cleared hideout", MinZoom = 1f });
                    if (!infested) marks.Add(new MapMark { Kind = MarkKind.Icon, Cell = "cross", UV = s.WorldToUV(p.Centre), SizePx = 20f, Color = WaxRed, Alpha = 0.8f });
                    continue;
                }
                if (p.Kind != "town" && !Explored(p.Centre)) continue;
                Vec2 uv = s.WorldToUV(p.Centre);
                float size = p.Kind == "town" ? 26f : p.Kind == "castle" ? 20f : 14f;
                float minZoom = p.Kind == "town" ? 1f : p.Kind == "castle" ? 1.5f : 3f;
                string owner = st.OwnerClan?.Kingdom?.Name?.ToString() ?? st.OwnerClan?.Name?.ToString() ?? "";
                marks.Add(new MapMark { Kind = MarkKind.Icon, Cell = p.Kind, UV = uv, SizePx = size, Color = Owner(st), MinZoom = minZoom, Link = p.Id, Hover = $"{st.Name}{(owner.Length > 0 ? " (" + owner + ")" : "")}" });
                bool raided = st.IsVillage && st.Village?.VillageState == Village.VillageStates.BeingRaided;
                if (st.IsUnderSiege || raided)
                    marks.Add(new MapMark { Kind = MarkKind.Icon, Cell = "flame", UV = uv + new Vec2(0.006f, -0.006f), SizePx = 14f, Color = WaxRed, MinZoom = minZoom, Hover = st.IsUnderSiege ? $"{st.Name}: under siege" : $"{st.Name}: being raided" });
            }
            // Tracked quest targets (what the native map marks).
            foreach (ITrackableBase t in TrackedObjects())
            {
                Vec3 mp = t.GetPosition();
                Vec2 w = LivingWorld.MapToScene(new Vec2(mp.x, mp.y));
                marks.Add(new MapMark { Kind = MarkKind.Icon, Cell = "pin", UV = s.WorldToUV(w), SizePx = 26f, Color = WaxRed, Hover = t.GetName()?.ToString() ?? "Quest" });
            }
            // Parties seen: live within sight, then a fading "last seen" for a day.
            Sight.SightLogic sight = BattleSettings.LineOfSight && Sight.SightLogic.Ready ? Sight.SightLogic.Instance : null;
            if (sight != null) SightMarks(s, marks, sight);
            else foreach (KeyValuePair<MobileParty, (Vec2 At, float Hour)> kv in _seen)
            {
                float age = hour - kv.Value.Hour;
                if (age > 24f || !kv.Key.IsActive) continue;
                bool army = kv.Key.Army != null && kv.Key.Army.LeaderParty == kv.Key;
                uint col = kv.Key.MapFaction?.Color ?? 0xFF606060u;
                marks.Add(new MapMark
                {
                    Kind = MarkKind.Icon, Cell = army ? "army" : "banner", UV = s.WorldToUV(kv.Value.At), SizePx = army ? 26f : 18f, Color = Color.FromUint(col),
                    Alpha = age < 0.3f ? 1f : Math.Max(0.25f, 0.8f * (1f - age / 24f)), Hover = age < 0.3f ? kv.Key.Name.ToString() : $"{kv.Key.Name} (seen {age:F0} h ago)",
                });
            }
            // The player's arrow (heading: 0 = north, clockwise).
            Agent me = Mission.MainAgent;
            Vec2 at = PlayerWorldPosition();
            Vec2 dir = me != null ? (me.HasMount ? me.MountAgent.LookDirection.AsVec2 : me.LookDirection.AsVec2) : new Vec2(0f, 1f);
            float heading = (float)(Math.Atan2(dir.x, dir.y) * 180.0 / Math.PI);
            marks.Add(new MapMark { Kind = MarkKind.Icon, Cell = "arrow", UV = s.WorldToUV(at), SizePx = 30f, RotationDeg = heading * BattleSettings.MapArrowSign, Color = WaxRed, Hover = "You" });
            if (MobileParty.MainParty?.MemberRoster != null && MobileParty.MainParty.MemberRoster.TotalManCount > 1)
                marks.Add(new MapMark { Kind = MarkKind.Icon, Cell = "banner", UV = s.WorldToUV(at) + new Vec2(0.005f, 0.004f), SizePx = 16f, Color = Color.FromUint(Clan.PlayerClan?.Color ?? 0xFF803020u), Hover = $"Your party, {MobileParty.MainParty.MemberRoster.TotalManCount} men" });
        }

        private static readonly FieldInfo TrackedField = typeof(VisualTrackerManager).GetField("_trackedObjects", BindingFlags.Instance | BindingFlags.NonPublic);

        private static IEnumerable<ITrackableBase> TrackedObjects()
        {
            var vt = Campaign.Current?.VisualTrackerManager;
            if (vt == null || TrackedField == null || !(TrackedField.GetValue(vt) is IDictionary dict)) yield break;
            foreach (object k in dict.Keys)
                if (k is ITrackableBase t) yield return t;
        }

        /// <summary>R-92 line of sight: the marks come from the sight logic's last-known book. Live while seen; then where it was
        /// last seen, its heading and a rough count, fading over a day; a party only heard is a nameless grey mark near where
        /// the sound came from.</summary>
        private static void SightMarks(WorldMapSheet s, List<MapMark> marks, Sight.SightLogic sight)
        {
            double now = CampaignTime.Now.ToHours;
            Hero scout = MobileParty.MainParty?.EffectiveScout ?? Hero.MainHero;
            float skill = scout != null ? scout.GetSkillValue(DefaultSkills.Scouting) / 300f : 0f;
            foreach (KeyValuePair<MobileParty, Sight.LastKnown> kv in sight.Book.All)
            {
                Sight.LastKnown k = kv.Value;
                float age = (float)(now - k.Hours);
                if (age > 24f || !kv.Key.IsActive) continue;
                Vec2 at = new Vec2(k.X, k.Y);
                if (k.Heard)
                {
                    marks.Add(new MapMark
                    {
                        Kind = MarkKind.Icon, Cell = "banner", UV = s.WorldToUV(at), SizePx = 14f, Color = Color.FromUint(0xFF707070u),
                        Alpha = age < 0.3f ? 0.6f : Math.Max(0.2f, 0.5f * (1f - age / 24f)), Hover = age < 0.3f ? "Heard, not seen" : $"Heard {age:F0} h ago",
                    });
                    continue;
                }
                bool live = sight.PlayerSees(kv.Key);
                bool army = kv.Key.Army != null && kv.Key.Army.LeaderParty == kv.Key;
                uint col = kv.Key.MapFaction?.Color ?? 0xFF606060u;
                string heading = k.HeadingX * k.HeadingX + k.HeadingY * k.HeadingY > 0.01f ? $", heading {Sight.SightRules.Compass(k.HeadingX, k.HeadingY)}" : "";
                marks.Add(new MapMark
                {
                    Kind = MarkKind.Icon, Cell = army ? "army" : "banner", UV = s.WorldToUV(at), SizePx = army ? 26f : 18f, Color = Color.FromUint(col),
                    Alpha = live ? 1f : Math.Max(0.25f, 0.8f * (1f - age / 24f)),
                    Hover = live ? kv.Key.Name.ToString() : $"{kv.Key.Name} (seen {(age < 1f ? $"{age * 60f:F0} min" : $"{age:F0} h")} ago{heading}, {Sight.SightRules.RoughCount(k.Men, skill)})",
                });
            }
        }

        private void UpdateSeen(Vec2 p)
        {
            if (BattleSettings.LineOfSight && Sight.SightLogic.Ready) return;   // (R-92: the sight logic keeps what was seen)
            float hour = (float)CampaignTime.Now.ToHours;
            float r2 = TravelFamiliarityBehavior.SightMetres * TravelFamiliarityBehavior.SightMetres;
            foreach (MobileParty mp in MobileParty.All)
            {
                if (mp == MobileParty.MainParty || !mp.IsActive || mp.CurrentSettlement != null || mp.IsMilitia || mp.IsGarrison) continue;
                Vec2 w = LivingWorld.MapToScene(mp.Position.ToVec2());
                if ((w - p).LengthSquared < r2) _seen[mp] = (w, hour);
            }
            if (_seen.Count > 400)
                foreach (MobileParty old in _seen.Where(kv => hour - kv.Value.Hour > 24f || !kv.Key.IsActive).Select(kv => kv.Key).ToList()) _seen.Remove(old);
        }

        // ---- fog veil (precise) ----

        private const int VeilN = 512;

        /// <summary>The veil over the whole sheet image: unexplored map cells in blank parchment (alpha 1, a little noise for
        /// a ragged edge), explored ones and the frame clear. The GPU's bilinear filter softens the edge.</summary>
        private void RebuildVeil()
        {
            TravelFamiliarityBehavior fam = TravelFamiliarityBehavior.Instance;
            WorldMapSheet s = WorldMapState.Sheet;
            if (fam == null || s == null || fam.FogVersion == _builtFog) return;
            _builtFog = fam.FogVersion;
            if (_veilIndex == null)
            {
                _veilIndex = new int[VeilN * VeilN];
                float cell = fam.WorldSize / TravelFamiliarityBehavior.FogN;
                for (int b = 0; b < VeilN; b++)
                    for (int a = 0; a < VeilN; a++)
                    {
                        float px = (a + 0.5f) / VeilN * s.SourceSize - s.B, py = (b + 0.5f) / VeilN * s.SourceSize - s.B;
                        if (px < 0 || py < 0 || px >= s.MS || py >= s.MS) { _veilIndex[b * VeilN + a] = -1; continue; }
                        int i = (int)(px / s.MS * s.World / cell), j = (int)(py / s.MS * s.World / cell);
                        _veilIndex[b * VeilN + a] = Math.Min(TravelFamiliarityBehavior.FogN - 1, j) * TravelFamiliarityBehavior.FogN + Math.Min(TravelFamiliarityBehavior.FogN - 1, i);
                    }
            }
            var rgba = new byte[VeilN * VeilN * 4];
            var rng = new Random(7);
            for (int k = 0; k < _veilIndex.Length; k++)
            {
                int f = _veilIndex[k];
                bool hidden = f >= 0 && !fam.Explored(f % TravelFamiliarityBehavior.FogN, f / TravelFamiliarityBehavior.FogN);
                int n = rng.Next(12);
                rgba[k * 4] = (byte)(218 - n);
                rgba[k * 4 + 1] = (byte)(200 - n);
                rgba[k * 4 + 2] = (byte)(160 - n);
                rgba[k * 4 + 3] = hidden ? (byte)(238 + rng.Next(18)) : (byte)0;
            }
            WorldMapState.Veil = WorldMapTextures.SetVeil(rgba, VeilN, VeilN);
        }
    }
}
