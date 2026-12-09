using System;

namespace CalradiaWorldEngine
{
    /// <summary>Pure rule for XmlPoolPatch's pool size (tested offline: XmlPoolRulesTests).</summary>
    public static class XmlPoolRules
    {
        public const int BasePoolMb = 512;   // what every world got before 12-07
        public const int MaxPoolMb = 1792;   // 0x70000000: leaves 256 MB under 2^31 for the engine's 32-bit "offset + size" checks

        /// <summary>Pool MB for the xml_pool_mb setting (0 = auto) and the module's largest scene.xscene in bytes:
        /// a set value clamped to 32..1792; auto = 4x the scene, at least 512, at most 1792.</summary>
        public static int PoolMbFor(int settingMb, long largestSceneBytes)
        {
            if (settingMb > 0) return Math.Max(32, Math.Min(MaxPoolMb, settingMb));
            long auto = (Math.Max(0L, largestSceneBytes) * 4 + (1 << 20) - 1) >> 20;
            return (int)Math.Max(BasePoolMb, Math.Min(MaxPoolMb, auto));
        }

        /// <summary>A scene.xscene under this size keeps the engine's own 4 MB buffers: the shipped world (8.9 MB) ran on
        /// them through 0.1 and 0.2. The streamed whole map (11.6 MB, run 20261207_134603) overflowed the arena at
        /// Native+0xE0688 on them.</summary>
        public const long StockBuffersUnderBytes = 10L << 20;

        /// <summary>Physics set-up arena MB (PhysicsArenaPatch) for physics_arena_mb (0 = auto) and the largest scene:
        /// a set value clamped to 4..1792; auto = 4 (the engine's own, no patch) below a 10 MB scene, else 4 MB for each
        /// MB of scene xml, at least 16 and at most 1024 (0x180-byte records; the unstreamed 460 MB whole map, 1.59 M
        /// entities, ran on 1024).</summary>
        public static int ArenaMbFor(int settingMb, long largestSceneBytes)
        {
            if (settingMb > 0) return Math.Max(4, Math.Min(MaxPoolMb, settingMb));
            if (largestSceneBytes < StockBuffersUnderBytes) return 4;
            long auto = ((largestSceneBytes + (1 << 20) - 1) >> 20) * 4;
            return (int)Math.Max(16, Math.Min(1024, auto));
        }

        /// <summary>Scene list pool MB (PhysicsArenaPatch, scene_list_pool_mb; 0 = auto): a set value clamped to 4..1792;
        /// auto = 4 (the engine's own) below a 10 MB scene, else 1 MB for each MB of scene xml, at least 16, at most 256.</summary>
        public static int ListPoolMbFor(int settingMb, long largestSceneBytes)
        {
            if (settingMb > 0) return Math.Max(4, Math.Min(MaxPoolMb, settingMb));
            if (largestSceneBytes < StockBuffersUnderBytes) return 4;
            long auto = (largestSceneBytes + (1 << 20) - 1) >> 20;
            return (int)Math.Max(16, Math.Min(256, auto));
        }
    }
}
