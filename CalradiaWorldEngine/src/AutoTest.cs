using System.IO;
using System.Linq;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.CustomBattle;
using TaleWorlds.MountAndBlade.CustomBattle.CustomBattle;
using Path = System.IO.Path;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Unattended in-game test. Enabled while Modules/CalradiaWorldEngine/autotest.txt exists. From the main menu it
    /// starts a custom game and a 1v1 field battle; AutoTestMission then runs the engine checks and quits the game.
    /// </summary>
    internal static class AutoTest
    {
        /// <summary>autotest.txt as last read. Enabled, Mode and Arguments each read the file on every call, and the tests
        /// ask every frame (AutoTestLiving asks ~10 times a frame: 0.6-0.9 ms of every livingnew frame figure, battlebody
        /// 11-09). The file is read at most every <see cref="SnapshotMs"/> ms now, and at once after the mod deletes it
        /// (<see cref="Forget"/>); each value is worked out exactly as its getter did.</summary>
        private sealed class Snapshot
        {
            public int At;
            public bool Exists;
            public string Mode = "";
            public string[] Arguments = new string[0];
        }

        private const int SnapshotMs = 250;
        private static volatile Snapshot _snapshot;

        private static Snapshot Current
        {
            get
            {
                Snapshot s = _snapshot;
                int now = System.Environment.TickCount;
                if (s != null && unchecked((uint)(now - s.At)) < SnapshotMs) return s;
                string path = Path.Combine(ModulePaths.Own, "autotest.txt");
                s = new Snapshot { At = now };
                try
                {
                    s.Exists = File.Exists(path);
                }
                catch
                {
                }
                if (s.Exists)
                {
                    try
                    {
                        string text = File.ReadAllText(path).Trim();
                        int space = text.IndexOfAny(new[] { (char)32, (char)10, (char)13 });
                        s.Mode = (space < 0 ? text : text.Substring(0, space)).ToLowerInvariant();
                    }
                    catch
                    {
                    }
                    try
                    {
                        string line = File.ReadAllLines(path)[0];
                        int paren = line.IndexOf('(');
                        if (paren >= 0) line = line.Substring(0, paren);
                        string[] words = line.Split(new[] { ' ', '\t' }, System.StringSplitOptions.RemoveEmptyEntries);
                        if (words.Length > 1) s.Arguments = words.Skip(1).ToArray();
                    }
                    catch
                    {
                    }
                    // 0.1.1: a free-play launch line left from an earlier start (the game closed before the world opened,
                    // e.g. during the first, shader-compiling load) must not start a new campaign on the next normal start.
                    // The start files write it seconds before the game starts, so a line written well before this process
                    // started is stale: it goes, and this start is a normal one.
                    if ((s.Mode == "playnew" || s.Mode == "livingplay") && IsStaleLaunchLine(path))
                    {
                        try
                        {
                            File.Delete(path);
                            Log.Info("autotest: a free-play launch line from an earlier start was found and removed; this start is a normal one");
                        }
                        catch
                        {
                        }
                        s.Exists = false;
                        s.Mode = "";
                        s.Arguments = new string[0];
                    }
                }
                _snapshot = s;
                return s;
            }
        }

        private static System.DateTime _processStartUtc = System.DateTime.MinValue;

        /// <summary>True when autotest.txt was written more than two minutes before this game process started (read once).</summary>
        private static bool IsStaleLaunchLine(string path)
        {
            try
            {
                // The test runner (tools/run_autotest.ps1) writes its line at the claim and may build for minutes before it starts
                // the game: its lines carry "unattended engine test" and are never stale.
                if (File.ReadAllText(path).Contains("unattended engine test"))
                    return false;
                if (_processStartUtc == System.DateTime.MinValue)
                    _processStartUtc = System.Diagnostics.Process.GetCurrentProcess().StartTime.ToUniversalTime();
                return File.GetLastWriteTimeUtc(path) < _processStartUtc.AddMinutes(-2);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>After autotest.txt is deleted or written by the mod itself: the next read is from the disk.</summary>
        public static void Forget() => _snapshot = null;

        public static bool Enabled => Current.Exists;

        /// <summary>First word of autotest.txt: "export" dumps the campaign map terrain; anything else runs the walk test.</summary>
        public static string Mode => Current.Mode;

        /// <summary>Words after the mode on the first line of autotest.txt, up to an opening parenthesis. The array is
        /// shared between callers: read it, never write to it.</summary>
        public static string[] Arguments => Current.Arguments;

        /// <summary>harvest: the scene names given; worlddata: every battle scene in SandBox's sp_battle_scenes.xml. With the
        /// War Sails DLC loaded, worlddata takes the DLC's battle scenes too (Nord, coastal, open sea, river) but skips
        /// scenes already harvested (a harvest records its modules, and the builder only trusts prefabs from a DLC
        /// harvest when building with the DLC), then the scene names given.</summary>
        private static System.Collections.Generic.IEnumerable<string> HarvestList()
        {
            if (Mode != "worlddata")
            {
                return Arguments;
            }
            var lists = new System.Collections.Generic.List<string> { "SandBox" };
            if (TerrainExporter.NavalLoaded) lists.Add("NavalDLC");
            var ids = lists.SelectMany(m => System.Xml.Linq.XDocument.Load(Path.Combine(TaleWorlds.Library.BasePath.Name, "Modules", m, "ModuleData", "sp_battle_scenes.xml"))
                .Descendants("Scene").Select(e => (string)e.Attribute("id"))).Where(id => !string.IsNullOrEmpty(id));
            if (TerrainExporter.NavalLoaded)
            {
                ids = ids.Where(id => !File.Exists(Path.Combine(SceneHarvester.HarvestRoot, id, "heights.bin"))).Concat(Arguments);
            }
            return ids.Distinct().ToList();
        }

        private static int _stage;
        private static float _timer;
        private static float _chargenWait;
        private static bool _focusPauseOff;

        // "ridepause:S": real-clock end of a test pause (app tick, which runs while the engine is paused); 0 = none.
        private static long _resumeAt;
        public static void PauseFor(int seconds) => _resumeAt = System.Diagnostics.Stopwatch.GetTimestamp() + seconds * System.Diagnostics.Stopwatch.Frequency;

        public static void Tick(float dt)
        {
            _timer += dt;
            if (_resumeAt != 0 && System.Diagnostics.Stopwatch.GetTimestamp() >= _resumeAt)
            {
                _resumeAt = 0;
                MBCommon.UnPauseGameEngine();
                Log.Info("autotest: ridepause over, game resumed");
            }
            // Unattended runs: native opens the escape menu (and pauses the mission) whenever the game window loses
            // focus (BannerlordConfig.StopGameOnFocusLost, MissionGauntletSingleplayerEscapeMenu.OnFocusChangeOnGameWindow).
            // Any window popping up on the desktop then froze the rest of the run under the menu (play group B,
            // 2026-10-19). Only in memory, never saved; free play (livingplay / playnew) keeps the player's setting.
            if (!_focusPauseOff)
            {
                _focusPauseOff = true;   // decided once, on the first tick (a free-play launch deletes autotest.txt later)
                string mode = Mode;
                if (mode != "livingplay" && mode != "playnew" && BannerlordConfig.StopGameOnFocusLost)
                {
                    BannerlordConfig.StopGameOnFocusLost = false;
                    Log.Info("autotest: pause on focus loss off for this run (in memory only)");
                }
                // "set:key=value" on the mode line: a battle_settings value for this run only (A/Bs on a shared module copy
                // without editing its battle_settings.txt, e.g. set:campaign_tick_every=2).
                foreach (string arg in Arguments.Where(a => a.StartsWith("set:") && a.IndexOf('=') > 4))
                {
                    int eq = arg.IndexOf('=');
                    string key = arg.Substring(4, eq - 4), value = arg.Substring(eq + 1);
                    string loaded = BattleSettings.Raw(key);
                    BattleSettings.Override(key, value);
                    Log.Info($"autotest: battle_settings {key} = {value} for this run");
                    // a key read only while the module loaded: this word changes nothing (or only one way). Said in the log and
                    // in the result (autotest_void.txt, appended to autotest_result.txt by tools/run_autotest.ps1).
                    string reason = SettingsLoadTime.VoidReason(key, loaded, value);
                    if (reason != null)
                    {
                        Log.Info("autotest: " + reason);
                        try { File.AppendAllText(Path.Combine(ModulePaths.Own, "autotest_void.txt"), reason + System.Environment.NewLine); }
                        catch (IOException) { }
                    }
                }
                // set:ship_level_patch=1: NativePatcher read the switch at load, before these words; the patch goes in now, at
                // the main menu, with no mission (so no water query) running. Already in, or its bytes changed: Apply skips.
                // set:nav_face_above_m=3 (and/or _below_m): the face window patch goes in now, at the main menu, or takes the new window.
                if (NavFaceWindowPatch.Wanted || NavFaceWindowPatch.Active)
                {
                    NavFaceWindowPatch.Apply();
                    Log.Info($"autotest: nav face window from the mode line: {NavFaceWindowPatch.Status}");
                }
                if (BattleSettings.WaterFieldQuery && !Gameplay.World.WaterFieldPatch.Patched)
                {
                    Gameplay.World.WaterFieldPatch.Apply();   // One Water Field S1 (set:water_field_query=1); ShipLevelPatch stays out
                    Log.Info($"autotest: water_field_query from the mode line: {Gameplay.World.WaterFieldPatch.Status}");
                }
                else if (!BattleSettings.WaterFieldQuery && (BattleSettings.ShipLevelPatch || BattleSettings.DryLandQuery) && !Gameplay.World.ShipLevelPatch.Active)
                {
                    Gameplay.World.ShipLevelPatch.Apply();
                    Log.Info($"autotest: ship_level_patch from the mode line: {Gameplay.World.ShipLevelPatch.Status}");
                }
                // set:physx_uncached_sets=1|2: the same -- its two stubs go in now, at the menu, before any world makes a shape set.
                if (BattleSettings.PhysxUncachedSets > 0 && !PhysxShapeSets.Applied)
                {
                    PhysxShapeSets.Apply();
                    Log.Info($"autotest: physx_uncached_sets from the mode line: {(PhysxShapeSets.Applied ? "applied" : "NOT applied")}");
                }
                // set:formation_recache_once=1: the same -- its three patches went in (or not) at load, before these words.
                // set:charge_line_fast=N: the same -- its patches went in (or not) at load.
                if (BattleSettings.ChargeLineFastLevel > 0 && !Gameplay.Battle.ChargeLineFast.Active)
                {
                    Gameplay.Battle.ChargeLineFast.ApplyLate();
                    Log.Info($"autotest: charge_line_fast from the mode line: {Gameplay.Battle.ChargeLineFast.Status}");
                }
                // set:widen_search_fast=N: the same.
                if (BattleSettings.WidenSearchFastLevel > 0 && !Gameplay.Battle.WidenSearchFast.Active)
                {
                    Gameplay.Battle.WidenSearchFast.ApplyLate();
                    Log.Info($"autotest: widen_search_fast from the mode line: {Gameplay.Battle.WidenSearchFast.Status}");
                }
                // set:frame_change_fast=N: the same.
                if (BattleSettings.FrameChangeFastLevel > 0 && !Gameplay.Battle.FrameChangeFast.Active)
                {
                    Gameplay.Battle.FrameChangeFast.ApplyLate();
                    Log.Info($"autotest: frame_change_fast from the mode line: {Gameplay.Battle.FrameChangeFast.Status}");
                }
                if ((BattleSettings.FormationRecacheOnce || BattleSettings.BattleEndRecache) &&
                    (!Gameplay.Battle.FormationRecache.Active || (BattleSettings.FormationRecacheOnce && !Gameplay.Battle.FormationRecache.TickPatched)))
                {
                    Gameplay.Battle.FormationRecache.ApplyLate();
                    Log.Info($"autotest: formation_recache_once / battle_end_batch=2 from the mode line: {Gameplay.Battle.FormationRecache.Status}");
                }
                // set:terrain_season_shaders=1 (R-97): the same -- its cave went in (or not) at load, before these words; the main menu draws no world terrain.
                if (BattleSettings.TerrainSeasonShadersSetting && !TerrainSeasonShaders.Applied)
                {
                    TerrainSeasonShaders.Apply();
                    Log.Info($"autotest: terrain_season_shaders from the mode line: {(TerrainSeasonShaders.Applied ? "applied" : "not applied (see the line above)")}");
                }
            }
            GameStateManager states = GameStateManager.Current;
            switch (_stage)
            {
                case 0:
                    if (Game.Current == null && states?.ActiveState is InitialState && _timer > 5f && Mode == "export")
                    {
                        _stage = 9;
                        try
                        {
                            TerrainExporter.ExportMainMapWithoutCampaign();
                            File.WriteAllText(Path.Combine(ModulePaths.Own, "autotest_result.txt"), "EXPORT OK\nAUTOTEST DONE\n");
                        }
                        catch (System.Exception e)
                        {
                            File.WriteAllText(Path.Combine(ModulePaths.Own, "autotest_result.txt"), "EXPORT FAILED: " + e + "\nAUTOTEST DONE\n");
                        }
                        TaleWorlds.Engine.Utilities.QuitGame();
                    }
                    else if (Game.Current == null && states?.ActiveState is InitialState && _timer > 5f && Mode == "meshdump")
                    {
                        // "meshdump <meta mesh> ...": vertices of meta meshes for the world bake (MeshExport).
                        _stage = 9;
                        string r = Arguments.Contains("materials") ? MeshExport.Materials() : Arguments.Contains("physics") ? MeshExport.Physics(System.Linq.Enumerable.Where(Arguments, x => x != "physics")) : Arguments.Contains("skeletons") ? Gameplay.Wildlife.AnimalAssets.DumpSkeletons() : MeshExport.Run(Arguments);
                        Log.Info("meshdump: " + r);
                        File.WriteAllText(Path.Combine(ModulePaths.Own, "autotest_result.txt"), r + "AUTOTEST DONE" + System.Environment.NewLine);
                        TaleWorlds.Engine.Utilities.QuitGame();
                    }
                    else if (Game.Current == null && states?.ActiveState is InitialState && _timer > 5f && (Mode == "harvest" || Mode == "worlddata"))
                    {
                        _stage = 9;
                        var lines = new System.Collections.Generic.List<string>();
                        if (Mode == "worlddata")
                        {
                            try
                            {
                                TerrainExporter.ExportMainMapWithoutCampaign();
                                lines.Add("EXPORT OK");
                            }
                            catch (System.Exception e)
                            {
                                lines.Add("EXPORT FAILED: " + e);
                            }
                        }
                        foreach (string sceneName in HarvestList())
                        {
                            try
                            {
                                lines.Add(SceneHarvester.Harvest(sceneName, Mode == "worlddata" && !Arguments.Contains(sceneName) ? 2f : 1f));
                            }
                            catch (System.Exception e)
                            {
                                lines.Add($"HARVEST FAILED {sceneName}: {e}");
                            }
                            File.WriteAllLines(Path.Combine(ModulePaths.Own, "autotest_result.txt"), lines);
                        }
                        lines.Add("AUTOTEST DONE");
                        File.WriteAllLines(Path.Combine(ModulePaths.Own, "autotest_result.txt"), lines);
                        TaleWorlds.Engine.Utilities.QuitGame();
                    }
                    else if (Game.Current == null && states?.ActiveState is InitialState && _timer > 5f && (Mode == "living" || Mode == "livingplay"))
                    {
                        // Living world: load a campaign save (read only -- nothing here ever saves), then open the open
                        // world over it as soon as the campaign map is up (stage 3).
                        _stage = 3;
                        string save = Arguments.Length > 0 ? Arguments[0] : "save001";
                        if (Arguments.Length > 1 && float.TryParse(Arguments[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float scale))
                        {
                            CampaignTicker.TimeScale = scale;
                        }
                        // Tests run at their own time scale (play:pacing turns pacing on for itself); free play
                        // (livingplay / playnew) follows battle_settings' pacing, on by default.
                        if (Mode == "living" || Mode == "livingnew") Gameplay.Pacing.RealTimePacing.Override = false;
                        Log.Info($"autotest: main menu reached, loading campaign save {save}");
                        TaleWorlds.SaveSystem.Load.LoadResult loaded = MBSaveLoad.LoadSaveGameData(save);
                        if (loaded == null || !loaded.Successful)
                        {
                            Log.Info($"autotest: loading {save} failed: {(loaded == null ? "no result" : string.Join("; ", loaded.Errors.Select(e => e.ToString())))}");
                            File.WriteAllText(Path.Combine(ModulePaths.Own, "autotest_result.txt"), "LOAD FAILED\nAUTOTEST DONE\n");
                            TaleWorlds.Engine.Utilities.QuitGame();
                            break;
                        }
                        MBGameManager.StartNewGame(new SandBox.SandBoxGameManager(loaded));
                    }
                    else if (Game.Current == null && states?.ActiveState is InitialState && _timer > 5f && (Mode == "livingnew" || Mode == "playnew"))
                    {
                        // "livingnew [settlement id] [time scale]": a NEW sandbox campaign (the main menu's own start; with
                        // War Sails loaded, the DLC's map), character creation finished with its defaults, the party put
                        // at the settlement's gate, then the open world over it -- the play path without a save (the
                        // user's saves need their other mods). Nothing is ever saved. "playnew" is the same start for
                        // free play: no test behaviour, and it never quits.
                        _stage = 4;
                        if (Arguments.Length > 1 && float.TryParse(Arguments[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float scale))
                        {
                            CampaignTicker.TimeScale = scale;
                        }
                        // Tests run at their own time scale (play:pacing turns pacing on for itself); free play
                        // (livingplay / playnew) follows battle_settings' pacing, on by default.
                        if (Mode == "living" || Mode == "livingnew") Gameplay.Pacing.RealTimePacing.Override = false;
                        // "realpace": the campaign at the pace the user plays (real-time pacing on), for frame costs that match
                        // play -- at the test's own scale parties cross the map at 40-60 m/s and stream past all the time.
                        if (Mode == "livingnew" && Arguments.Contains("realpace")) Gameplay.Pacing.RealTimePacing.Override = true;
                        if (Arguments.Length > 2 && float.TryParse(Arguments[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float hour))
                        {
                            CampaignTicker.ForcedHour = hour;   // e.g. 12 or 23: day / night frame costs
                            CampaignTicker.ForcedHourFlows = Arguments.Contains("hourflow");   // ... or starting there and running on
                        }
                        Log.Info("autotest: main menu reached, starting a new sandbox campaign");
                        var options = SandBox.AdvancedStartOptions.AdvancedStartOptionsManager.CreateCampaignStartOptions();
                        MBGameManager.StartNewGame(new SandBox.SandBoxGameManager(() => new TaleWorlds.CampaignSystem.Campaign(TaleWorlds.CampaignSystem.CampaignGameMode.Campaign, options.GetChangedOptions())));
                    }
                    else if (Game.Current == null && states?.ActiveState is InitialState && _timer > 5f)
                    {
                        Log.Info("autotest: main menu reached, starting custom game");
                        _stage = 1;
                        MBGameManager.StartNewGame(new CustomGameManager());
                    }
                    break;
                case 4:
                    if (Mode == "playnew" && Arguments.Contains("quick"))
                    {
                        // explore.ps1 -QuickStart: free play with the default character (intro and creation skipped, as
                        // the tests do) -- for a controller, or when creation is in the way.
                        if (Game.Current?.GameStateManager.ActiveState is VideoPlaybackState quickIntro) quickIntro.OnVideoFinished();
                        else if (Game.Current?.GameStateManager.ActiveState is TaleWorlds.CampaignSystem.CharacterCreationContent.CharacterCreationState quick)
                        {
                            _stage = 5;
                            Log.Info("autotest: free play, quick start -- character creation finished with its defaults");
                            quick.FinalizeCharacterCreationState();
                        }
                    }
                    else if (Mode == "playnew")
                    {
                        // Free play: the intro and the native character creation are the player's (culture, face,
                        // background, banner, clan); the world opens once they are done (stage 5 waits for the map).
                        if (Game.Current?.GameStateManager.ActiveState is TaleWorlds.CampaignSystem.CharacterCreationContent.CharacterCreationState)
                        {
                            _stage = 5;
                            Log.Info("autotest: character creation up -- the player's (free play)");
                        }
                    }
                    else if (Game.Current?.GameStateManager.ActiveState is VideoPlaybackState intro)
                    {
                        // SandBoxGameManager.OnLoadFinished plays the campaign intro video before character creation on
                        // every new campaign; finish it the way the video screen does when it ends (its delegate launches
                        // character creation, which cleans the video state away).
                        Log.Info("autotest: campaign intro video up, skipping it");
                        intro.OnVideoFinished();
                    }
                    else if (Game.Current?.GameStateManager.ActiveState is TaleWorlds.CampaignSystem.CharacterCreationContent.CharacterCreationState cc)
                    {
                        if (Arguments.Any(a => a.StartsWith("play:") && a.Contains("chargen")))
                        {
                            // play:chargen: the native stages driven with choices that are not the defaults, a step a
                            // second (the screens rebuild their views on each stage).
                            if ((_chargenWait -= dt) > 0f) break;
                            _chargenWait = 1f;
                            if (Gameplay.Start.ChargenDriver.Step(cc)) _stage = 5;
                            break;
                        }
                        _stage = 5;
                        Log.Info("autotest: character creation up, finishing it with its defaults");
                        cc.FinalizeCharacterCreationState();
                    }
                    break;
                case 5:
                    if (Game.Current?.GameStateManager.ActiveState is TaleWorlds.CampaignSystem.CharacterCreationContent.CharacterCreationState creating)
                    {
                        LogCreationProgress(creating);
                        CreationRequests(creating, dt);
                        break;
                    }
                    if (Game.Current?.GameStateManager.ActiveState is TaleWorlds.CampaignSystem.GameState.MapState)
                    {
                        // The start: a settlement's gate (tests), or "native" -- where character creation put the party
                        // (the culture's starting point). Free play starts natively unless a settlement is given.
                        string id = Arguments.Length > 0 ? Arguments[0] : Mode == "playnew" ? "native" : "town_EN1";
                        var start = id == "native" ? null : TaleWorlds.CampaignSystem.Settlements.Settlement.Find(id);
                        if (id == "native") Log.Info($"autotest: the party starts where character creation put it, map {TaleWorlds.CampaignSystem.Party.MobileParty.MainParty.Position.ToVec2()}");
                        else
                        if (start != null)
                        {
                            // (A 4th argument "centre": the settlement's own position instead of its gate.)
                            TaleWorlds.CampaignSystem.Party.MobileParty.MainParty.Position = Arguments.Length > 3 && Arguments[3] == "centre" ? start.Position : start.GatePosition;
                            Log.Info($"autotest: main party put at {id}'s gate, map {start.GatePosition.ToVec2()}");
                        }
                        else Log.Info($"autotest: no settlement {id}; the party stays at map {TaleWorlds.CampaignSystem.Party.MobileParty.MainParty.Position.ToVec2()}");
                        _stage = 3;
                    }
                    break;
                case 3:
                    if (Game.Current?.GameStateManager.ActiveState is TaleWorlds.CampaignSystem.GameState.MapState)
                    {
                        if (Gameplay.Tests.CampaignWarmUp.Wanted && !Gameplay.Tests.CampaignWarmUp.Tick()) break;   // ("warm:<days>": the campaign's own traffic is out first)
                        _stage = 9;
                        // "horse=N" on the launch line (explore.ps1 -FastHorse): the player's mount at N times its speed.
                        string horse = Arguments.FirstOrDefault(a => a.StartsWith("horse="));
                        if (horse != null && float.TryParse(horse.Substring(6), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float hs))
                        {
                            BattleSettings.LaunchHorseSpeed = hs;
                            Log.Info($"autotest: fast horse for this launch: {BattleSettings.PlayerHorseSpeed:F1}x (asked {hs:F1}x, at most {BattleSettings.MaxHorseSpeed:F0}x)");
                        }
                        if (Arguments.Contains("nativetown"))
                        {
                            // "nativetown" (the native ceiling, Gameplay/Tests/NativeCeiling): no open world -- the settlement
                            // entered natively and its own town centre opened as native's menu does, townsfolk and all.
                            _stage = 20;
                            _timer = 0f;
                            break;
                        }
                        Log.Info("autotest: campaign map up, opening the open world over it");
                        try
                        {
                            LivingWorld.OpenWorldMission();
                            if (Mode == "livingplay" || Mode == "playnew")
                            {
                                // Free play: the launch flag goes, so the next normal start of the game is untouched.
                                File.Delete(Path.Combine(ModulePaths.Own, "autotest.txt"));
                                Forget();
                            }
                        }
                        catch (System.Exception e)
                        {
                            Log.Info("autotest: opening the open world failed: " + e);
                        }
                    }
                    break;
                case 20:
                    if ((_timer += dt) > 3f && Game.Current?.GameStateManager.ActiveState is TaleWorlds.CampaignSystem.GameState.MapState)
                    {
                        _stage = 21;
                        Gameplay.Tests.NativeCeiling.EnterTownCentre(Arguments.Length > 0 ? Arguments[0] : "town_EN1");
                    }
                    break;
                case 1:
                    if (Game.Current?.GameStateManager.ActiveState is CustomBattleState)
                    {
                        _stage = 2;
                        try
                        {
                            StartBattle();
                        }
                        catch (System.Exception e)
                        {
                            Log.Info("autotest: StartBattle failed: " + e);
                        }
                    }
                    break;
            }
        }

        private static string _creationSeen;

        /// <summary>Free play: where the player is in character creation, logged on every change (a creation that never
        /// finished left nothing to go on: playtest 2026-10-17, a controller).</summary>
        private static void LogCreationProgress(TaleWorlds.CampaignSystem.CharacterCreationContent.CharacterCreationState cc)
        {
            try
            {
                var m = cc.CharacterCreationManager;
                string now = $"stage {m.CurrentStage?.GetType().Name ?? "none"} ({m.GetIndexOfCurrentStage() + 1} of {m.GetTotalStagesCount()})" +
                             $"{(m.CurrentStage is TaleWorlds.CampaignSystem.CharacterCreationContent.CharacterCreationNarrativeStage && m.CurrentMenu != null ? $", menu {m.CurrentMenu.StringId}" : "")}" +
                             $", culture {m.CharacterCreationContent.SelectedCulture?.StringId ?? "none"}, gamepad {TaleWorlds.InputSystem.Input.IsGamepadActive}";
                if (now == _creationSeen) return;
                _creationSeen = now;
                Log.Info("autotest: character creation -- " + now);
            }
            catch (System.Exception e)
            {
                if (_creationSeen != "failed") Log.Info("autotest: reading character creation failed: " + e.Message);
                _creationSeen = "failed";
            }
        }

        /// <summary>Free play, from outside while creation is up (tools/snap.ps1 works here too; tools/finish_creation.ps1):
        /// <c>playtest\snap_request.txt</c> -- a screenshot of the creation screen and where it is; <c>playtest\finish_creation.txt</c>
        /// -- creation finished from wherever it is, with the choices made so far and defaults for the rest.</summary>
        private static void CreationRequests(TaleWorlds.CampaignSystem.CharacterCreationContent.CharacterCreationState cc, float dt)
        {
            if ((_creationCheck -= dt) > 0f) return;
            _creationCheck = 0.5f;
            try
            {
                string folder = System.IO.Path.Combine(ModulePaths.Own, "playtest");
                string snap = System.IO.Path.Combine(folder, "snap_request.txt"), finish = System.IO.Path.Combine(folder, "finish_creation.txt");
                if (File.Exists(snap))
                {
                    File.Delete(snap);
                    int n = 1;
                    while (File.Exists(System.IO.Path.Combine(folder, $"snap_{n:D3}.txt")) || File.Exists(System.IO.Path.Combine(folder, $"snap_{n:D3}.png"))) n++;
                    string stem = System.IO.Path.Combine(folder, $"snap_{n:D3}");
                    TaleWorlds.Engine.Utilities.TakeScreenshotAsPng(stem + ".png");
                    File.WriteAllText(stem + ".txt", $"snap {n:D3} at {System.DateTime.Now:yyyy-MM-dd HH:mm:ss} -- in character creation: {_creationSeen}\r\n");
                    File.WriteAllText(stem + ".done", "ok");   // (the png lands after the frame: snap.ps1 reads the txt)
                    Log.Info($"autotest: snap_{n:D3} taken in character creation");
                }
                if (File.Exists(finish))
                {
                    File.Delete(finish);
                    Log.Info($"autotest: finish_creation.txt -- character creation finished from {_creationSeen}");
                    cc.FinalizeCharacterCreationState();
                }
            }
            catch (System.Exception e) { Log.Info("autotest: creation request failed: " + e.Message); }
        }

        private static float _creationCheck;

        /// <summary>nativetest / explorenative / walktest / siegetest: the scene named after the mode; pair: the first request's
        /// settlement's native scene (pair_frames.tsv); otherwise the stock plains battle map.</summary>
        private static string BattleScene => Mode == "pair" ? AutoTestPair.NativeScene() ?? "battle_terrain_h" :
            (Mode == "nativetest" || Mode == "explorenative" || Mode == "walktest" || Mode == "siegetest" || Mode == "agenttest" || Mode == "roadview" || Mode == "terraincheck") && Arguments.Length > 0 ? Arguments[0] : "battle_terrain_h";

        private static void StartBattle()
        {
            var characters = CustomBattleData.Characters.ToList();
            var factions = CustomBattleData.Factions.ToList();
            CustomBattleCombatant[] parties = CustomBattleHelper.GetCustomBattleParties(
                characters[0], characters[2], characters[1], factions[0], new[] { 1, 0, 0, 0 }, null,
                factions[1 % factions.Count], new[] { 1, 0, 0, 0 }, null, true);
            // The pair harness' native half: the settlement scene's peacetime levels and the requested hour (the custom
            // battle's own atmosphere for that hour: BannerlordMissions.CreateAtmosphereInfoForMission maps 6/12/15/18/22
            // to its TOD atmospheres; AutoTestPair sets the nearest one for other hours).
            float hour = Mode == "pair" ? AutoTestPair.NativeHour() : 12f;
            string levels = Mode == "pair" ? AutoTestPair.NativeLevels() : null;
            if (levels == "") levels = null;
            CustomBattleData data = CustomBattleHelper.PrepareBattleData(
                characters[0], characters[2], parties[0], parties[1], CustomBattlePlayerSide.Attacker, CustomBattlePlayerType.Sergeant,
                "Battle", BattleScene, "summer", hour, null, null, null, 0, false, levels);
            Log.Info($"autotest: starting battle on {BattleScene} as {characters[0].Name}" + (Mode == "pair" ? $" (pair: hour {hour:F1}, levels \"{levels ?? ""}\")" : ""));
            CustomBattleHelper.StartGame(data);
        }
    }
}
