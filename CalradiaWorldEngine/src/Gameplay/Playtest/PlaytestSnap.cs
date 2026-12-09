using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Playtest
{
    /// <summary>
    /// Playtest snapshots on demand (tools/snap.ps1; user, 2026-10-16). Every half second it looks for
    /// <c>playtest\snap_request.txt</c> in the module folder; when it appears it is deleted, the screen is captured
    /// (Utilities.TakeScreenshotAsPng: works in fullscreen) to <c>playtest\snap_NNN.png</c>, and <c>snap_NNN.txt</c> says where
    /// the player is and what is around: position, heading, map and sheet coordinates, the nearest settlements, inside or
    /// not, date, season, sun, weather, mount, parties shown within 1 km, frame time, memory, the last log warnings.
    /// <c>snap_NNN.done</c> is written last, once the png is on disk (the engine writes it after the frame), so a reader
    /// knows the pair is complete. With no request file it costs one file check every half second.
    /// </summary>
    public class PlaytestSnap : MissionLogic
    {
        private static string Folder => Path.Combine(ModulePaths.Own, "playtest");

        /// <summary>The snapshot keys: End or Insert (native single-player uses neither -- Insert only in its debug keys;
        /// not F9: battle orders; not F10-F12: engine tests, Steam). On a laptop either may need Fn.</summary>
        public static readonly InputKey[] Keys = { InputKey.End, InputKey.Insert };
        public static string KeyName => BattleSettings.SnapKeysFree && BattleSettings.WorldStory ? "End" : "End / Insert";

        /// <summary>snap_keys_free: a snapshot key the chronicle book also uses (world_story_book_key, Insert by default) is left to
        /// the book while the world story is on: reading the chronicle took a snapshot too (the relay's audit, 11-12). End still snaps.</summary>
        private static bool TakenByChronicle(InputKey k) =>
            BattleSettings.SnapKeysFree && BattleSettings.WorldStory && string.Equals(BattleSettings.WorldStoryBookKey?.Trim(), k.ToString(), System.StringComparison.OrdinalIgnoreCase);
        private static string RequestFile => Path.Combine(Folder, "snap_request.txt");

        private float _check, _frameAvg = -1f, _worstFrame, _worstAge;
        private string _pendingPng, _pendingDone;
        private float _pendingFor;
        private int _pendingNumber;
        private long _lastSize = -1;
        private WorldMap.WorldMapSheet _sheet;
        private bool _sheetTried;

        public override void OnMissionTick(float dt)
        {
            // Frame time (real seconds), for the report.
            _frameAvg = _frameAvg < 0f ? dt : _frameAvg * 0.95f + dt * 0.05f;
            if ((_worstAge += dt) > 10f) { _worstAge = 0f; _worstFrame = 0f; }
            _worstFrame = Math.Max(_worstFrame, dt);
            MountProbe.Tick();
            if (_pendingDone != null) { FinishPending(dt); return; }
            if (Keys.Any(k => TaleWorlds.InputSystem.Input.IsKeyPressed(k) && !TakenByChronicle(k)))
            {
                try { Take(); }
                catch (Exception e) { Log.Info($"snap: failed: {e.GetType().Name}: {e.Message}"); }
                return;
            }
            if (BattleSettings.SnapPollWorker)
            {
                // snap_poll_worker: the request file is looked for (and deleted) on a pool thread; the main thread only reads a flag.
                if (_poll == null) _poll = StartPoll();
                string err = _poll.TakeError();
                if (err != null) Log.Info($"snap: request check failed: {err}");
                if (!_poll.TakeSeen()) return;
                try { Take(); }
                catch (Exception e) { Log.Info($"snap: failed: {e.GetType().Name}: {e.Message}"); }
                return;
            }
            if ((_check -= dt) > 0f) return;
            _check = 0.5f;
            try
            {
                if (!File.Exists(RequestFile)) return;
                File.Delete(RequestFile);
                Take();
            }
            catch (Exception e)
            {
                Log.Info($"snap: failed: {e.GetType().Name}: {e.Message}");
            }
        }

        private FilePoll _poll;

        /// <summary>The path is resolved here, on the main thread; the worker touches only that file.</summary>
        private static FilePoll StartPoll()
        {
            string request = RequestFile;
            return new FilePoll(() =>
            {
                if (!File.Exists(request)) return false;
                File.Delete(request);
                return true;
            }, 500);
        }

        public override void OnRemoveBehavior()
        {
            _poll?.Dispose();
            _poll = null;
            base.OnRemoveBehavior();
        }

        private void Take()
        {
            Directory.CreateDirectory(Folder);
            int n = 1;
            while (File.Exists(Path.Combine(Folder, $"snap_{n:D3}.txt")) || File.Exists(Path.Combine(Folder, $"snap_{n:D3}.png"))) n++;
            string stem = Path.Combine(Folder, $"snap_{n:D3}");
            TaleWorlds.Engine.Utilities.TakeScreenshotAsPng(stem + ".png");
            File.WriteAllText(stem + ".txt", Describe(n), Encoding.UTF8);
            _pendingPng = stem + ".png";
            _pendingDone = stem + ".done";
            _pendingNumber = n;
            _pendingFor = 0f;
            _lastSize = -1;
            Log.Info($"snap: snap_{n:D3} taken");
        }

        /// <summary>The engine writes the png after the frame: .done once it is there and no longer growing (at most 8 s).</summary>
        private void FinishPending(float dt)
        {
            _pendingFor += dt;
            long size = File.Exists(_pendingPng) ? new FileInfo(_pendingPng).Length : -1;
            bool ready = size > 0 && size == _lastSize;
            _lastSize = size;
            if (!ready && _pendingFor < 8f) return;
            try
            {
                File.WriteAllText(_pendingDone, ready ? "ok" : "no png after 8 s");
            }
            catch (Exception e) { Log.Info($"snap: writing {_pendingDone} failed: {e.Message}"); }
            // (Shown only now: after the picture, so the message is not in it.)
            InformationManager.DisplayMessage(new InformationMessage(ready ? $"Snapshot {_pendingNumber} saved" : $"Snapshot {_pendingNumber}: no picture (details saved)"));
            _pendingDone = _pendingPng = null;
        }

        private string Describe(int n)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"snap {n:D3} at {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            Agent me = Mission.MainAgent;
            Vec3 pos = me != null && me.IsActive() ? me.Position : Vec3.Invalid;
            if (pos.IsValid)
            {
                Vec2 look = me.LookDirection.AsVec2;
                float heading = (MathF.Atan2(look.x, look.y) * 180f / MathF.PI + 360f) % 360f;
                Vec2 map = LivingWorld.SceneToMap(pos.AsVec2);
                sb.AppendLine($"player: scene ({pos.x:F1}, {pos.y:F1}, {pos.z:F1}), heading {heading:F0} deg ({Compass(look)}), campaign map ({map.x:F2}, {map.y:F2})");
                string sheet = SheetPosition(pos.AsVec2);
                if (sheet != null) sb.AppendLine("traveller's map sheet: " + sheet);
                sb.AppendLine($"mounted: {(me.HasMount ? "yes, " + me.MountAgent.Name : "no")}; fast horse setting {BattleSettings.PlayerHorseSpeed:F1}x");
            }
            else sb.AppendLine("player: no agent (down, between respawns, or in a screen)");

            // Where: settlement / interior.
            Settlement inside = MobileParty.MainParty?.CurrentSettlement;
            var interior = Interiors.Interiors.Current;
            sb.AppendLine($"inside: {(interior != null ? $"the {interior.LocationId} of {interior.SettlementId} ({interior.Scene})" : inside != null ? inside.Name.ToString() : "no -- in the open")}" +
                          $"{(PlayerCaptivity.IsCaptive ? "; a PRISONER" : "")}");
            if (pos.IsValid)
            {
                var near = Settlement.All.Where(s => s.IsTown || s.IsCastle || s.IsVillage || s.IsHideout)
                    .Select(s => (S: s, Off: LivingWorld.MapToScene(s.Position.ToVec2()) - pos.AsVec2))
                    .OrderBy(x => x.Off.LengthSquared).Take(3).ToList();
                sb.AppendLine("nearest: " + string.Join("; ", near.Select(x => $"{x.S.Name} ({Kind(x.S)}, {x.S.MapFaction?.Name}) {x.Off.Length:F0} m {Compass(x.Off)}")));
            }

            // When, sky, weather.
            try
            {
                var sky = World.WorldClock.Now();
                sb.AppendLine($"campaign: {CampaignTime.Now} hour {CampaignTime.Now.CurrentHourInDay}, season {CampaignTime.Now.GetSeasonOfYear}; " +
                              $"sun elevation {sky.SunElevation:F1} bearing {sky.SunBearing:F0}{(sky.Dark ? ", dark" : "")}; moon {sky.MoonIllumination * 100f:F0}% lit; weather {World.WorldWeather.Current}");
            }
            catch (Exception e) { sb.AppendLine($"campaign: {CampaignTime.Now} (sky unavailable: {e.Message})"); }

            // Parties shown within 1 km.
            Party.PartyPresence pp = Party.PartyPresence.Instance;
            if (pp != null)
            {
                var shown = pp.Report().Where(line => Regex.Match(line, @"\) (\d+) m away") is Match m && m.Success && int.Parse(m.Groups[1].Value) <= 1000).ToList();
                sb.AppendLine($"parties shown within 1 km ({shown.Count}; {pp.Walkers} men walking in all{(pp.PrisonersShown > 0 ? $", {pp.PrisonersShown} prisoners" : "")}):");
                foreach (string line in shown) sb.AppendLine("  " + line);
            }

            // Performance.
            Process proc = Process.GetCurrentProcess();
            sb.AppendLine($"frame: {_frameAvg * 1000f:F1} ms average, {_worstFrame * 1000f:F0} ms worst in the last 10 s; private {proc.PrivateMemorySize64 >> 20} MB, " +
                          $"working set {proc.WorkingSet64 >> 20} MB; {Mission.AllAgents.Count} agents");

            sb.AppendLine("last log warnings:");
            foreach (string w in LastWarnings(5)) sb.AppendLine("  " + w);
            return sb.ToString();
        }

        private string SheetPosition(Vec2 world)
        {
            if (!_sheetTried)
            {
                _sheetTried = true;
                try { _sheet = WorldMap.WorldMapSheet.Load(WorldMap.WorldMapSheet.FolderFor(ModulePaths.Own), "traveller"); }
                catch (Exception e) { Log.Info($"snap: the traveller's sheet would not load: {e.Message}"); }
            }
            if (_sheet == null) return null;
            try
            {
                Vec2 px = _sheet.WorldToSheetPx(world);
                Vec2 uv = _sheet.WorldToUV(world);
                return $"pixel ({px.x:F0}, {px.y:F0}), uv ({uv.x:F3}, {uv.y:F3}) on {_sheet.TextureFile}";
            }
            catch (Exception) { return null; }
        }

        private static readonly Regex Warning = new Regex(@"fail|error|exception|warn|refused|could not|cannot|unreadable|give up|gave up", RegexOptions.IgnoreCase);

        /// <summary>The last log lines that read like warnings (the log is shared with its writer thread).</summary>
        private static List<string> LastWarnings(int count)
        {
            var found = new List<string>();
            try
            {
                string path = Path.Combine(ModulePaths.Own, "cwe_log.txt");
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    long start = Math.Max(0, fs.Length - 512 * 1024);
                    fs.Seek(start, SeekOrigin.Begin);
                    using (var r = new StreamReader(fs))
                    {
                        string[] lines = r.ReadToEnd().Split('\n');
                        for (int i = lines.Length - 1; i >= 0 && found.Count < count; i--)
                        {
                            string l = lines[i].TrimEnd('\r');
                            if (l.StartsWith("   at ") || !Warning.IsMatch(l)) continue;
                            found.Add(l.Length > 300 ? l.Substring(0, 300) + "..." : l);
                        }
                    }
                }
            }
            catch (Exception e) { found.Add($"(log unreadable: {e.Message})"); }
            found.Reverse();
            if (found.Count == 0) found.Add("(none)");
            return found;
        }

        private static string Kind(Settlement s) => s.IsTown ? "town" : s.IsCastle ? "castle" : s.IsVillage ? "village" : s.IsHideout ? "hideout" : "place";

        /// <summary>Eight-point compass from a scene offset (+y north, +x east, as the campaign map).</summary>
        private static string Compass(Vec2 v)
        {
            if (v.LengthSquared < 1e-4f) return "here";
            string[] names = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
            float a = (MathF.Atan2(v.x, v.y) * 180f / MathF.PI + 360f + 22.5f) % 360f;
            return names[(int)(a / 45f) % 8];
        }
    }
}
