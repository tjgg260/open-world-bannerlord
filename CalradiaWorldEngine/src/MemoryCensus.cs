using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using TaleWorlds.Engine;

namespace CalradiaWorldEngine
{
    /// <summary>Who holds the process's memory, in the engine's own words: its native and application statistics, its
    /// memory by category, and the committed private memory by reservation (largest first, and by size class). Written
    /// beside the allocation trace's dumps (memory_census_&lt;tag&gt;.txt in the module folder) so two points of a ride
    /// can be compared: `tools/census_diff.py`. A diagnostic: only with the run file alloc_trace.txt, never in play.</summary>
    internal static class MemoryCensus
    {
        [DllImport("kernel32")] private static extern UIntPtr VirtualQuery(IntPtr address, out Mbi info, UIntPtr length);

        [StructLayout(LayoutKind.Sequential)]
        private struct Mbi
        {
            public IntPtr BaseAddress, AllocationBase;
            public uint AllocationProtect;
            public ushort PartitionId;
            public UIntPtr RegionSize;
            public uint State, Protect, Type;
        }

        public static void Write(string tag)
        {
            if (!AllocTrace.Installed) return;
            try
            {
                var sb = new StringBuilder();
                Section(sb, "native", () => Utilities.GetNativeMemoryStatistics());
                Section(sb, "application", () => Utilities.GetApplicationMemoryStatistics());
                Section(sb, "gpu", () => $"gpu {Utilities.GetGPUMemoryMB()} MB; vertex buffer chunks {Utilities.GetVertexBufferChunkSystemMemoryUsage()}");
                Section(sb, "categories", () =>
                {
                    var c = new StringBuilder();
                    for (int i = 0; i < 256; i++)
                    {
                        int m = Utilities.GetMemoryUsageOfCategory(i);
                        if (m != 0) c.AppendLine($"category {i} {m}");
                    }
                    return c.ToString();
                });
                Section(sb, "private", PrivateMap);
                File.WriteAllText(System.IO.Path.Combine(ModulePaths.Own, $"memory_census_{tag}.txt"), sb.ToString());
            }
            catch (Exception e) { Log.Info($"memory census {tag} failed: {e.GetType().Name}: {e.Message}"); }
        }

        private static void Section(StringBuilder sb, string name, Func<string> text)
        {
            sb.AppendLine($"--- {name} ---");
            try { sb.AppendLine(text()); } catch (Exception e) { sb.AppendLine($"failed: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>Committed private memory by reservation: a total, a table by the reservation's committed size class, and
        /// every reservation of 1 MB and more ("region &lt;base&gt; &lt;bytes&gt;").</summary>
        private static string PrivateMap()
        {
            var byBase = new Dictionary<long, long>();
            long addr = 0x10000, image = 0, mapped = 0;
            int size = Marshal.SizeOf(typeof(Mbi));
            while (addr < 0x7FFFFFFF0000L)
            {
                if (VirtualQuery(new IntPtr(addr), out Mbi m, (UIntPtr)size) == UIntPtr.Zero) break;
                long len = (long)m.RegionSize.ToUInt64();
                if (m.State == 0x1000)
                {
                    if (m.Type == 0x20000) { long b = m.AllocationBase.ToInt64(); byBase[b] = (byBase.TryGetValue(b, out long c) ? c : 0) + len; }
                    else if (m.Type == 0x1000000) image += len;
                    else mapped += len;
                }
                addr = m.BaseAddress.ToInt64() + len;
            }
            var sb = new StringBuilder();
            sb.AppendLine($"private committed {byBase.Values.Sum() >> 20} MB in {byBase.Count} reservations; images {image >> 20} MB; mapped {mapped >> 20} MB");
            long[] edge = { 64L << 10, 1L << 20, 2L << 20, 4L << 20, 16L << 20, 64L << 20, 256L << 20, long.MaxValue };
            string[] label = { "under 64 KB", "64 KB - 1 MB", "1 - 2 MB", "2 - 4 MB", "4 - 16 MB", "16 - 64 MB", "64 - 256 MB", "256 MB and more" };
            for (int i = 0; i < edge.Length; i++)
            {
                long lo = i == 0 ? 0 : edge[i - 1], hi = edge[i];
                var inClass = byBase.Values.Where(v => v >= lo && v < hi).ToList();
                sb.AppendLine($"class {label[i]}: {inClass.Count} reservations, {inClass.Sum() >> 20} MB");
            }
            foreach (var kv in byBase.Where(k => k.Value >= 1L << 20).OrderByDescending(k => k.Value)) sb.AppendLine($"region {kv.Key:X} {kv.Value}");
            return sb.ToString();
        }
    }
}
