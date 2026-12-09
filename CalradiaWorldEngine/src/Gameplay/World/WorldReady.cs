using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// The WorldReady gate (VISION.md standards; engine review 2026-10-22 finding 2; S2 brief step 5). Every engine
    /// patch and reflection target the open world leans on is listed with its status: at start-up into the log (one
    /// block after the patches apply), and at world open. A load-bearing one that was wanted and did not apply refuses
    /// to open the world, on screen, instead of faulting in the first streamed piece or the entity pool. A patch that is
    /// off by its own switch is "off", not a failure. world_ready_gate=0 keeps the list and the log but opens anyway.
    /// </summary>
    public static class WorldReady
    {
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);

        public const uint EngineStamp = 0x6ac88eb2;

        public sealed class Item
        {
            public string Name, Status, Why;
            public bool LoadBearing, Wanted, Ok;
            public override string ToString() => $"{(Ok || !Wanted ? "ok " : "MISSING")} {Name}: {Status}{(LoadBearing ? "" : " (optional)")}";
        }

        public static IReadOnlyList<Item> LastItems { get; private set; } = Array.Empty<Item>();

        private static Item Make(string name, bool loadBearing, bool wanted, bool ok, string status, string why) =>
            new Item { Name = name, LoadBearing = loadBearing, Wanted = wanted, Ok = ok, Status = wanted ? status : "off (" + status + ")", Why = why };

        /// <summary>The whole list, now.</summary>
        public static List<Item> Items()
        {
            var items = new List<Item>();
            uint stamp = 0;
            try
            {
                IntPtr image = GetModuleHandle("TaleWorlds.Native.dll");
                if (image != IntPtr.Zero) { int pe = Marshal.ReadInt32(image + 0x3C); stamp = (uint)Marshal.ReadInt32(image + pe + 8); }
            }
            catch (Exception) { }
            bool engine = EngineMap.Known;   // canon 0x6ac88eb2, or a build with an address table (EngineMap)
            items.Add(Make("engine build", true, true, engine, $"TaleWorlds.Native.dll {stamp:x8}: {EngineMap.Status}",
                "every patch below reads and writes this build's offsets"));
            string skipFile = Path.Combine(ModulePaths.Own, "no_world_patches.txt");
            string skip = File.Exists(skipFile) ? File.ReadAllText(skipFile) : "";
            bool poolWanted = !(skip.Length > 0 && (skip.Contains("all") || skip.Contains("pool") || skip.Trim().Length == 0 && File.Exists(skipFile)));
            items.Add(Make("XmlPoolPatch (position limit 200 km, entity pools)", true, poolWanted, XmlPoolPatch.Applied, XmlPoolPatch.Applied ? "applied" : "not applied",
                "a 52 km world's positions pass the engine's 10,385 m clamp; the 32 MB entity pool"));
            int shiftWanted = BattleSettings.RenderAllocShift;
            items.Add(Make("RenderAllocPatch (render objects a frame)", true, shiftWanted != 12, RenderAllocPatch.Shift == shiftWanted,
                RenderAllocPatch.Shift == shiftWanted ? $"page shift {RenderAllocPatch.Shift}" : $"shift {RenderAllocPatch.Shift}, wanted {shiftWanted}",
                "the 262k-per-frame render-object overflow froze the first frames"));
            items.Add(Make("NavmeshImportPatch (incremental navmesh imports)", true, NavmeshImportPatch.Enabled, NavmeshImportPatch.Active, NavmeshImportPatch.Active ? "applied" : "not applied",
                "streamed settlement navmeshes import in ~1 s instead of a whole-world recompute"));
            items.Add(Make("NodeCapPatch (terrain nodes per axis)", true, NodeCapPatch.Requested, NodeCapPatch.Applied, NodeCapPatch.Applied ? $"{NodeCapPatch.Cap}x{NodeCapPatch.Cap} nodes" : "not applied",
                "the whole-map terrain has more than 16x16 nodes"));
            bool occlWanted = !(skip.Contains("occlusion") || skip.Contains("all"));
            items.Add(Make("OcclusionLeakPatch (culler frees its arrays)", true, occlWanted, OcclusionLeakPatch.Applied, OcclusionLeakPatch.Applied ? "applied" : "not applied",
                "4 GB of leaked vertex arrays per lap of the world without it"));
            string missing = CampaignTicker.MissingReflection;
            items.Add(Make("campaign tick (Campaign.RealTick / Tick / LateAITick by reflection)", true, true, missing.Length == 0, missing.Length == 0 ? "found" : "missing " + missing,
                "the campaign runs underneath the open world through these"));
            bool ringWanted = BattleSettings.TerrainRing != 0;
            items.Add(Make("TerrainLod (fine-height ring, scratch-slot probe)", ringWanted, true, TerrainLod.Ready, TerrainLod.Ready ? "engine functions bound" : "not bound (other build)",
                "node resolution changes and the scratch scene's dead-slot probe read this build's scene offsets"));
            items.Add(Make("CultureAtmospheres name patch (0x62B8D1)", false, BattleSettings.CultureAtmospheres, CultureAtmospheres.PatchActive, CultureAtmospheres.PatchStatus,
                "culture and weather skies; campaign_map curves without it"));
            items.Add(Make("EnvmapPatch (probe far plane)", false, BattleSettings.EnvmapFar > 0f, EnvmapPatch.Active, EnvmapPatch.Active ? $"{EnvmapPatch.Far:F0} m" : "not applied", "cheaper environment refreshes"));
            items.Add(Make("AStarCapPatch (path search cap)", false, BattleSettings.PathSearchCap > 0, AStarCapPatch.Installed, AStarCapPatch.Installed ? $"cap {AStarCapPatch.CurrentCap}" : "not installed", "bounded whole-map path searches"));
            items.Add(Make("FloraPatch (far grass bands)", false, BattleSettings.GrassFarDistance > 0, FloraPatch.Applied, FloraPatch.Applied ? "applied" : "not applied", "grass draw distance"));
            LastItems = items;
            return items;
        }

        /// <summary>The load-bearing items that were wanted and are not in place.</summary>
        public static List<Item> Missing(List<Item> items) => items.Where(i => i.LoadBearing && i.Wanted && !i.Ok).ToList();

        /// <summary>SubModule, after the patches apply: the status block in the log.</summary>
        public static void LogStartup()
        {
            try
            {
                List<Item> items = Items();
                List<Item> missing = Missing(items);
                Log.Info($"world ready: {items.Count(i => i.Ok || !i.Wanted)} of {items.Count} in place, {missing.Count} load-bearing missing{(BattleSettings.WorldReadyGate ? "" : " (gate off: world_ready_gate=0)")}");
                foreach (Item i in items) Log.Info("  " + i);
            }
            catch (Exception e) { Log.Info($"world ready: status failed: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>At world open: true when the world must not open (and the reason is on screen and in the log).</summary>
        public static bool Refuse(string context)
        {
            List<Item> missing;
            try
            {
                List<Item> items = Items();
                missing = Missing(items);
                Log.Info($"world ready ({context}): {string.Join("; ", items.Select(i => i.ToString()))}");
            }
            catch (Exception e)
            {
                Log.Info($"world ready: check failed: {e.GetType().Name}: {e.Message}; opening anyway");
                return false;
            }
            if (missing.Count == 0) return false;
            string lines = string.Join("\n", missing.Select(i => $"- {i.Name}: {i.Status}. {i.Why}."));
            string text = "The open world cannot open safely: an engine change it leans on is not in place.\n\n" + lines +
                          "\n\nUsually the game was updated and the module's patches are for an older build (TaleWorlds.Native.dll " + $"{EngineStamp:x8}" + "). The campaign map still works.";
            if (!BattleSettings.WorldReadyGate)
            {
                Log.Info("world ready: load-bearing patches missing (" + string.Join(", ", missing.Select(i => i.Name)) + ") -- opening anyway, world_ready_gate=0", onScreen: true);
                return false;
            }
            Log.Info("world ready: REFUSED to open the world: " + string.Join("; ", missing.Select(i => $"{i.Name}: {i.Status}")));
            try
            {
                InformationManager.ShowInquiry(new InquiryData("Open world not ready", text, true, false, "OK", "", null, null), true);
            }
            catch (Exception)
            {
                InformationManager.DisplayMessage(new InformationMessage("Open world not ready: " + string.Join(", ", missing.Select(i => i.Name))));
            }
            if (AutoTest.Enabled)
            {
                try { File.WriteAllText(Path.Combine(ModulePaths.Own, "autotest_result.txt"), "WORLD NOT READY: " + string.Join("; ", missing.Select(i => $"{i.Name}: {i.Status}")) + "\nAUTOTEST DONE\n"); }
                catch (Exception) { }
            }
            return true;
        }
    }
}
