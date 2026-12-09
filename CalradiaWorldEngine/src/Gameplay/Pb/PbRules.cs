using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Pb
{
    /// <summary>R-141: the rules for Persistent Bannerlord's music and guns, with no game types (PbRulesTests). The numbers
    /// the generators share (tools/assets/pb/pb_music.py: THEME_BASE) are copied here and checked by the tests.</summary>
    public static class PbRules
    {
        // ------------------------------------------------------------------ music (pb_music)

        /// <summary>Our soundtrack themes are ThemeBase + the native theme they join (pb_music.py THEME_BASE).</summary>
        public const int ThemeBase = 91400000;
        public const int ThemeSpan = 1000000;

        public static bool IsPbTheme(int id) => id >= ThemeBase && id < ThemeBase + ThemeSpan;

        public enum MergeStep { Keep, MoveInto, Drop }

        /// <summary>What the load does with one theme: native themes are kept as they are; ours move their groups into the
        /// native theme they name when pb_music is on and that theme exists, else they are dropped (never played as themes
        /// of their own, never left as extra themes when the switch is off).</summary>
        public static MergeStep Step(int themeId, bool on, ISet<int> nativeIds, out int target)
        {
            target = -1;
            if (!IsPbTheme(themeId)) return MergeStep.Keep;
            int t = themeId - ThemeBase;
            if (!on || !nativeIds.Contains(t)) return MergeStep.Drop;
            target = t;
            return MergeStep.MoveInto;
        }

        // ------------------------------------------------------------------ the gunpowder company (pb_gun_company)

        /// <summary>A town big enough for a foreign company to winter in: prosperity at least this (native's big towns sit
        /// at 5,000-9,000; the smallest at 1,500-3,000).</summary>
        public const float CompanyTownProsperity = 5000f;
        /// <summary>The chance a tavern's re-rolled mercenaries are the Sulphur Company instead (native re-rolls when the
        /// last lot was hired or left): about one big town in twelve at a time.</summary>
        public const float CompanyChance = 0.08f;

        public static bool CompanyHere(bool isTown, float prosperity, float roll)
            => isTown && prosperity >= CompanyTownProsperity && roll < CompanyChance;

        /// <summary>Which of the line a tavern offers: the handgonners mostly, the arquebusiers in the richest towns.</summary>
        public static int CompanyTier(float prosperity, float roll) => prosperity >= 8000f && roll < 0.35f ? 1 : 0;

        /// <summary>How many: few, like native's better mercenaries (3-7).</summary>
        public static int CompanyCount(float roll) => 3 + (int)Math.Floor(Math.Min(0.999f, Math.Max(0f, roll)) * 5f);

        // ------------------------------------------------------------------ a shot (pb_gun_company / pb_late_era)

        /// <summary>The fright of a gun going off: enemies within FrightRadius lose morale, the nearer the more; at most
        /// once per FrightCooldown seconds each, so a volley of twenty does not break a man twenty times.</summary>
        public const float FrightRadius = 18f, FrightMax = 6f, FrightCooldown = 8f;

        public static float Fright(float distance)
        {
            if (distance < 0f || distance >= FrightRadius) return 0f;
            float k = 1f - distance / FrightRadius;
            return -FrightMax * k * k;
        }

        /// <summary>A horse within this of a shot may bolt (native's panic on a mount, once per cooldown).</summary>
        public const float HorseBoltRadius = 10f;

        // ------------------------------------------------------------------ balance (both)

        /// <summary>PB's guns are set against native's crossbows (missile speed about 65, damage about 80 in 1.5.7). When
        /// another mod (RBM) changes the crossbows, the guns keep the same place against them: their speed and damage are
        /// scaled by the loaded crossbows' means over native's. The scale is clamped (0.5-6) so a broken item list cannot
        /// make a gun silly.</summary>
        public const float NativeCrossbowSpeed = 65f, NativeCrossbowDamage = 80f;

        public static (float speed, float damage) GunScale(float meanCrossbowSpeed, float meanCrossbowDamage)
        {
            float s = meanCrossbowSpeed > 0f ? meanCrossbowSpeed / NativeCrossbowSpeed : 1f;
            float d = meanCrossbowDamage > 0f ? meanCrossbowDamage / NativeCrossbowDamage : 1f;
            return (Math.Min(6f, Math.Max(0.5f, s)), Math.Min(6f, Math.Max(0.5f, d)));
        }

        // ------------------------------------------------------------------ the bombard (pb_bombard)

        /// <summary>Only a rich realm brings a bombard, and only to a long siege: its ruling clan's gold at least this, and
        /// the siege at least BombardDays old. It replaces the camp's onager (the stone thrower it stands in for).</summary>
        public const int BombardGold = 400000;
        public const float BombardDays = 5f;

        public static bool Bombard(string engineId, int rulerClanGold, float siegeDays)
            => engineId == "onager" && rulerClanGold >= BombardGold && siegeDays >= BombardDays;

        // ------------------------------------------------------------------ late era (pb_late_era)

        /// <summary>In the late era a crossbowman of tier three and up carries a gun instead: a tier 3 the handgonne, tier 4
        /// the early arquebus, tier 5+ the arquebus. Below tier 3, and every other troop, keeps native kit.</summary>
        public static string LateEraGun(int tier)
            => tier >= 5 ? "pb141_arquebus" : tier == 4 ? "pb141_early_arquebus" : tier == 3 ? "pb141_handgonne" : null;

        /// <summary>How many guns and lots of balls a town's market holds in the late era: by prosperity, none in small towns.</summary>
        public static int LateEraStock(float prosperity) => prosperity < 3000f ? 0 : prosperity < 6000f ? 1 : 2;
    }
}
