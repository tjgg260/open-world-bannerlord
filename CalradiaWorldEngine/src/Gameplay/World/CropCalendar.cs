using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using CalradiaWorldEngine.Gameplay.Alive;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// The crop calendar (PLAN_LOOKS_FIDELITY_KCD2 4.7; battle_settings crop_calendar): the countryside's crop strips
    /// (tools/world/countryside.py) carry every stage of the year, and only the season's shows.
    /// <list type="bullet">
    /// <item><b>spring</b>: young green wheat (native's wheat_group_spring);</item>
    /// <item><b>summer</b>, the first half: the wheat growing (wheat_group_summer);</item>
    /// <item><b>ripe</b>, the second half of summer: gold for the harvest (wheat_group_fall);</item>
    /// <item><b>bare</b>, autumn and winter: the harvested strips, stubble and straw (the decals the strips always had).</item>
    /// </list>
    /// The builder tags each stage's merged entity "cwe_crop_spring" / "_summer" / "_ripe" and the stubble decals
    /// "cwe_crop_bare". A piece is scanned as it goes into the world (as CityClutter does), and the stages flip when the
    /// season turns (checked every 30 s). crop_calendar=0: the strips stay bare all year, as before.
    /// R-142 land_marks_fields: a strip inside a corn furlong of S5's land plan follows that furlong's own year instead
    /// (LandMarksRules.FieldLookOn: sown, green, ripe, cut strip by strip as its reapers work, stubble), and land_marks_burned
    /// leaves a raided furlong's strips bare and charred until it is next ploughed. Re-read once a day and when a raid is noted.
    /// </summary>
    internal static class CropCalendar
    {
        public static readonly string[] Stages = { "spring", "summer", "ripe", "bare" };

        private sealed class Item
        {
            public GameEntity Entity;
            public int Stage;
            public Furlong Furlong;   // R-142: the land plan's furlong it lies in (null: the season's stage)
            public string Key;
            public bool Charred;
        }

        private static readonly List<Item> _all = new List<Item>();
        internal static readonly bool WorldStateAll = WorldStatics.Register("CropCalendar._all", Clear, () => _all.Count);
        private static int _shown = -1, _version = -1;
        private static DateTime _nextCheck;

        public static int Count => _all.Count;
        public static string Current => Stages[Stage()];

        /// <summary>R-142: strips that follow a furlong of the land plan, and how many show charred.</summary>
        public static int InFurlongs { get; private set; }
        public static int CharredNow { get; private set; }

        /// <summary>Tests: the stage forced (0..3; -1 = by the calendar).</summary>
        public static int ForcedStage = -1;

        public static int Stage()
        {
            if (ForcedStage >= 0) return ForcedStage;
            if (!BattleSettings.CropCalendar || Campaign.Current == null) return 3;
            switch (CampaignTime.Now.GetSeasonOfYear)
            {
                case CampaignTime.Seasons.Spring: return 0;
                case CampaignTime.Seasons.Summer: return CampaignTime.Now.GetDayOfSeason < Math.Max(1, CampaignTime.DaysInSeason) / 2 ? 1 : 2;
                default: return 3;
            }
        }

        private static bool ByPlan => BattleSettings.CropCalendar && LandMarks.Fields && ForcedStage < 0 && Campaign.Current != null;

        /// <summary>A piece just went into the world: its crop stages are tracked and set for the season.</summary>
        public static void Scan(GameEntity piece)
        {
            if (piece == null) return;
            var tree = new List<GameEntity>();
            piece.GetChildrenRecursive(ref tree);
            int now = Stage();
            bool plan = ByPlan;
            foreach (GameEntity e in tree)
            {
                if (e == null) continue;
                for (int k = 0; k < Stages.Length; k++)
                {
                    if (!e.HasTag("cwe_crop_" + Stages[k])) continue;
                    var it = new Item { Entity = e, Stage = k };
                    if (plan)
                    {
                        try
                        {
                            Vec3 c = (e.GlobalBoxMin + e.GlobalBoxMax) * 0.5f;
                            it.Furlong = LandMarks.FurlongAt(e, c);
                            if (it.Furlong != null) { it.Key = it.Furlong.Id + "@" + (int)Math.Round(c.x) + "," + (int)Math.Round(c.y); InFurlongs++; }
                        }
                        catch (Exception) { it.Furlong = null; }
                    }
                    _all.Add(it);
                    Show(it, now);
                    break;
                }
            }
        }

        /// <summary>Shows or hides one stage entity: the furlong's look when it follows the plan, else the season's.</summary>
        private static void Show(Item it, int now)
        {
            int want = now;
            bool charred = false;
            if (it.Furlong != null && ByPlan)
            {
                FieldLook? l = LandMarks.LookOf(it.Furlong, out float reaped);
                if (l == FieldLook.Burned) { want = 3; charred = true; }
                else if (l == FieldLook.Ripe && LandMarksRules.StripReaped(it.Key, reaped)) want = 3;
                else if (l != null) want = (int)l.Value;
            }
            bool on = it.Stage == want;
            it.Entity.SetVisibilityExcludeParents(on);
            charred &= on;
            if (charred != it.Charred)
            {
                try { it.Entity.SetFactorColor(charred ? WarMarks.VillageScars.Charred : WarMarks.VillageScars.Clean); } catch (Exception) { }
                it.Charred = charred;
                CharredNow += charred ? 1 : -1;
            }
        }

        public static void Tick()
        {
            if (_all.Count == 0 || DateTime.UtcNow < _nextCheck) return;
            _nextCheck = DateTime.UtcNow.AddSeconds(30);
            int now = Stage();
            if (ByPlan) LandMarks.TickDay();
            int version = ByPlan ? LandMarks.Version : -1;
            if (now == _shown && version == _version) { Prune(); return; }
            _shown = now;
            _version = version;
            for (int i = _all.Count - 1; i >= 0; i--)
            {
                Item it = _all[i];
                if (it.Entity == null || it.Entity.Scene == null) { Drop(i); continue; }
                Show(it, now);
            }
            Log.Info($"crop calendar: the fields show {Stages[now]} ({_all.Count} stage entities" +
                     (version >= 0 ? $"; {InFurlongs} by the land plan on day {LandMarks.DayOfYear} of the year, {CharredNow} charred)" : ")"));
        }

        private static void Drop(int i)
        {
            Item it = _all[i];
            if (it.Furlong != null) InFurlongs--;
            if (it.Charred) CharredNow--;
            _all.RemoveAt(i);
        }

        private static void Prune()
        {
            for (int i = _all.Count - 1; i >= 0; i--)
                if (_all[i].Entity == null || _all[i].Entity.Scene == null) Drop(i);
        }

        public static void Clear() { _all.Clear(); _shown = -1; _version = -1; InFurlongs = 0; CharredNow = 0; }
    }
}
