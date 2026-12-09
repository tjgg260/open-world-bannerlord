using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Pacing;
using CalradiaWorldEngine.Gameplay.Patches;
using CalradiaWorldEngine.Gameplay.Save;
using CalradiaWorldEngine.Gameplay.World;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>"play:land_marks" (R-142; land_marks and its pieces pinned on, crop_calendar on): the lasting marks in one load.
        /// 1. Fields: the land plan read; strips near the start found in its furlongs; the look of the nearest furlong today and what
        ///    the strips show. Shot land_marks_field.
        /// 2. Sites: every charcoal camp, mine and quarry the world has, visited from 300 m facing away (marks are placed out of
        ///    sight only), then faced from 25 m: the kiln or face standing on the ground in the state the rules say, spoil heaps as
        ///    many as the rules say. Shots land_marks_kiln, land_marks_mine.
        /// 3. Burned (FORCED: the raid itself is noted by the word, not fought; what is proved is the look): the start's nearest
        ///    village noted raided today; its standing furlongs' strips go bare and charred at the next calendar read.
        /// 4. Save and reload: the ledger (the raid, the epoch) comes back.
        /// PASS: furlongs read and strips in them, every kiln and face placed on the ground in its rule state, the raid back after the
        /// reload, no frame of the word over 100 ms (the runner's frame log).</summary>
        private IEnumerable<float> LandMarksWord()
        {
            foreach (string k in new[] { "land_marks", "land_marks_fields", "land_marks_burned", "land_marks_kilns", "land_marks_mines", "crop_calendar" }) Pin(k, TurnOn(k));
            CampaignTicker.ForcedHour = 11f;
            GoHome();
            yield return 8f;
            LandMarksView view = LandMarksView.Instance;
            if (view == null || LandMarksBehavior.Instance == null) { Fail("a system is missing (LandMarksView or LandMarksBehavior)"); CampaignTicker.ForcedHour = -1f; yield break; }

            // 1. Fields.
            for (int i = 0; i < 70 && CropCalendar.InFurlongs == 0; i++) yield return 1f;   // the calendar re-reads every 30 s; new pieces as they stream
            Vec2 here = _world.MainAgent.Position.AsVec2;
            Furlong near = LandMarks.FurlongAt(null, _world.MainAgent.Position);
            Record($"  fields: {CropCalendar.Count} stage entities, {CropCalendar.InFurlongs} in the plan's furlongs, day {LandMarks.DayOfYear} of the year; furlong at the start: {(near == null ? "none" : near.Id + " " + near.Crop)}");
            Check(CropCalendar.InFurlongs > 0, "strips near the start follow the land plan's furlongs");
            Furlong shotAt = NearestFurlong(here, 1500f);
            if (shotAt != null)
            {
                FieldLook? look = LandMarks.LookOf(shotAt, out float reaped);
                Record($"  the nearest corn furlong {shotAt.Id} ({shotAt.Crop}, {shotAt.Village}): {look?.ToString() ?? "season's"}, reaped {reaped:P0}");
                Vec2 c = new Vec2(shotAt.X, shotAt.Y), side = (here - c).Length > 1f ? (here - c).Normalized() : new Vec2(1f, 0f);
                _world.MainAgent.TeleportToPosition(Ground(c + side * (shotAt.Radius + 15f)));
                _world.MainAgent.LookDirection = new Vec3(-side.x, -side.y, 0f);
                yield return 4f;
                foreach (float s in ThingsShots.Take("land_marks_field", c, Record)) yield return s;
            }

            // 2. Sites.
            int sites = 0, placed = 0, inState = 0, onGround = 0;
            foreach (WorkSite site in WorkSites.Of(_world).Where(s => s.Kind == "charcoal" || s.Kind == "mine" || s.Kind == "quarry").ToList())
            {
                sites++;
                Vec2 f = site.Facing.Length > 0.1f ? site.Facing.Normalized() : new Vec2(0f, 1f);
                _world.MainAgent.TeleportToPosition(Ground(site.At.AsVec2 + f * 300f));
                _world.MainAgent.LookDirection = new Vec3(f.x, f.y, 0f);   // away: the marks are laid out of sight
                for (int i = 0; i < 10 && view.MainAt(site.Id) == null && view.SpoilAt(site.Id) == 0; i++) yield return 1f;
                _world.MainAgent.TeleportToPosition(Ground(site.At.AsVec2 + f * 25f));
                _world.MainAgent.LookDirection = new Vec3(-f.x, -f.y, 0f);
                yield return 3f;
                GameEntity main = view.MainAt(site.Id);
                int spoil = view.SpoilAt(site.Id), wantSpoil = site.Kind == "charcoal" ? 0 : LandMarksRules.SpoilHeaps(LandMarks.DaysSinceEpoch);
                MarkState? shown = view.ShownAt(site.Id);
                MarkState? want = site.Kind == "charcoal" ? LandMarksRules.KilnOn(site.Id, LandMarks.Day, LandMarks.Season, Settlement.Find(site.Village ?? "")?.Village?.VillageState != Village.VillageStates.Looted)
                                : site.Kind == "mine" ? LandMarksRules.MineOn(site.Id, LandMarksRules.OreOf(Settlement.Find(site.Village ?? "")?.Village?.VillageType?.StringId), LandMarks.DaysSinceEpoch) : (MarkState?)null;
                bool hasMain = site.Kind == "quarry" || main != null;
                if (hasMain && spoil >= wantSpoil) placed++;
                if (want == null || shown == want) inState++;
                float ground = main != null ? _world.Scene.GetTerrainHeight(main.GlobalPosition.AsVec2, true) : 0f;
                if (main == null || Math.Abs(main.GlobalPosition.z - ground) < 0.2f) onGround++;
                Record($"  {site.Id} {site.Kind} ({site.Village}): {(main == null ? "no PB piece" : main.Name)} {shown?.ToString() ?? "-"} (rules {want?.ToString() ?? "-"}), spoil {spoil}/{wantSpoil}");
                if (main != null && (site.Kind == "charcoal" && placed == 1 || site.Kind == "mine"))
                    foreach (float s in ThingsShots.Take(site.Kind == "charcoal" ? "land_marks_kiln" : "land_marks_mine", site.At.AsVec2, Record)) yield return s;
            }
            Record($"  sites: {view.Report()}");
            Check(sites > 0, $"the world has charcoal camps, mines or quarries ({sites})");
            Check(placed == sites, $"every site got its kiln or face and its spoil ({placed} of {sites}; without the PB companion the faces are missing)");
            Check(inState == sites, $"each shows the state its rules give ({inState} of {sites})");
            Check(onGround == sites, $"each kiln and face stands on the ground ({onGround} of {sites})");

            // 3. Burned (forced raid).
            Settlement v = Settlement.All.Where(s => s.IsVillage && shotAt != null && s.StringId == shotAt.Village).FirstOrDefault();
            if (v == null) Record("  burned: no village owns the nearest furlong; skipped");
            else
            {
                LandMarksBehavior.Instance.Note(new LandMark { Kind = "raid", Key = v.StringId, X = v.Position.ToVec2().x, Y = v.Position.ToVec2().y, Hours = CampaignTime.Now.ToHours, Value = LandMarks.DayOfYear });
                FieldLook? look = LandMarks.LookOf(shotAt, out _);
                for (int i = 0; i < 35 && CropCalendar.CharredNow == 0; i++) yield return 1f;
                Record($"  burned (forced raid on {v.Name}): {shotAt.Id} looks {look}; {CropCalendar.CharredNow} strip entities charred");
                bool standing = LandMarksRules.FieldLookOn(shotAt, LandMarks.DayOfYear, out _) != FieldLook.Bare;
                Check(!standing || (look == FieldLook.Burned && CropCalendar.CharredNow > 0), standing ? "the raided village's standing corn shows burned" : "the corn was not standing today: nothing to burn (passes)");
                foreach (float s in ThingsShots.Take("land_marks_burned", new Vec2(shotAt.X, shotAt.Y), Record)) yield return s;
            }

            // 4. Save and reload.
            double epoch = LandMarks.EpochDays;
            int marks = LandMarksBehavior.Instance.Marks.Count;
            string name = "cwe_test_marks_" + Guid.NewGuid().ToString("N").Substring(0, 8);
            Check(SaveService.SaveAs(name), $"save as {name}");
            for (int i = 0; i < 60 && SaveService.IsSaving; i++) yield return 0.5f;
            GameplayPatches.AllowEndOpenWorld = true;
            MBGameManager.EndGame();
            for (int i = 0; i < 120 && !(Game.Current == null && GameStateManager.Current?.ActiveState is InitialState); i++) yield return 0.5f;
            GameplayPatches.AllowEndOpenWorld = false;
            var loaded = MBSaveLoad.LoadSaveGameData(name);
            Check(loaded != null && loaded.Successful, $"loaded {name}");
            if (loaded == null || !loaded.Successful) { CampaignTicker.ForcedHour = -1f; yield break; }
            MBGameManager.StartNewGame(new SandBox.SandBoxGameManager(loaded));
            Mission old = _world;
            for (int i = 0; i < 400 && !(OpenWorldCampaignContext.Current != null && OpenWorldCampaignContext.Current.Mission != old && OpenWorldCampaignContext.Current.Mission.MainAgent != null); i++) yield return 0.5f;
            if (OpenWorldCampaignContext.Current != null) _world = OpenWorldCampaignContext.Current.Mission;
            for (int i = 0; i < 20; i++) yield return 0.5f;
            int back = LandMarksBehavior.Instance?.Marks.Count ?? -1;
            Check(back == marks && Math.Abs(LandMarks.EpochDays - epoch) < 1e-6 && (v == null || LandMarks.Index.Of("raid", v.StringId) != null),
                  $"the ledger came back with the save ({back} of {marks} marks, epoch {LandMarks.EpochDays:F1} was {epoch:F1})");
            CampaignTicker.ForcedHour = -1f;
        }

        private static Furlong NearestFurlong(Vec2 at, float within)
        {
            Furlong best = null;
            float bestD = within;
            foreach (Furlong f in LandMarks.All)
            {
                if (f.Sow.Count == 0 || f.Reap.Count == 0) continue;
                float d = (new Vec2(f.X, f.Y) - at).Length;
                if (d < bestD) { bestD = d; best = f; }
            }
            return best;
        }
    }
}
