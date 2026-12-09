using System.IO;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Where this copy of the module lives and where the world data is. Two copies of the module can be installed side
    /// by side (e.g. Modules\CalradiaWorldEngine and Modules\CalradiaWorldEngineAgents), each with its own DLL, log,
    /// autotest.txt, result file and engine-patch switches; only one is loaded per game. A copy whose folder holds
    /// world_data.txt (naming another module folder) reads the built world from there instead of keeping its own.
    /// </summary>
    internal static class ModulePaths
    {
        /// <summary>This module's folder: two levels above bin\Win64_Shipping_Client\CalradiaWorldEngine.dll.</summary>
        public static readonly string Own = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(typeof(ModulePaths).Assembly.Location), "..", ".."));

        /// <summary>The world data folder: Own, unless Own\world_data.txt names another module folder.</summary>
        public static readonly string Data = ResolveData();

        private static string ResolveData()
        {
            string pointer = Path.Combine(Own, "world_data.txt");
            if (!File.Exists(pointer)) return Own;
            string other = File.ReadAllText(pointer).Trim();
            return other.Length == 0 ? Own : Path.GetFullPath(Path.Combine(Own, "..", other));
        }
    }
}
