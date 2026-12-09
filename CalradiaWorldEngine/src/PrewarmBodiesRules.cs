using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Xml;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// The rules of prewarm_prefab_bodies (NativeSettlementLoader.Prewarm), apart from the engine so they can be tested offline.
    ///
    /// The world's prewarm scene (stream_settlements.py, _prewarm_stubs) holds one bare copy of every entity of the pieces
    /// that carries a resource itself: a mesh component, a physics shape, an occluder. A placed prefab
    /// (<c>&lt;game_entity prefab="log_beech_a"&gt;</c> with only a transform) carries none of its own, so the prefab's bodies are
    /// never prewarmed. They load the first time a piece holding one switches its bodies on, on the main thread: "deferred
    /// bodies of cwe_piece_tile_c10_5_0001 took 678 ms" (run 20261123_201455; the same tile 1 ms on its second load), and
    /// tile_c12_15_0019 1,705 ms (run 20261123_120818, D055 b). On rm89nw1, 1,563 of the 1,667 battle-tile pieces and 6,384
    /// of the 13,877 settlement pieces name a prefab whose body the prewarm lacks (1,541 distinct shapes).
    ///
    /// The fix reads the loaded modules' Prefabs xml (each prefab's physics shapes, and the prefabs it places in turn) and the
    /// world's packs (the prefab names placed), and queues every shape not already prewarmed into the engine's physics-shape
    /// preload, under the loading screen.
    /// </summary>
    internal static class PrewarmBodiesRules
    {
        /// <summary>One prefab definition: the physics shapes in its tree and the prefabs it places.</summary>
        internal sealed class Def
        {
            public readonly List<string> Shapes = new List<string>();
            public readonly List<string> Placed = new List<string>();
        }

        private static readonly Regex PrefabAttr = new Regex("prefab=\"([^\"]+)\"", RegexOptions.Compiled);

        /// <summary>Adds the prefab names a piece pack (or scene xml) places.</summary>
        public static void AddPlaced(string text, HashSet<string> placed)
        {
            foreach (Match m in PrefabAttr.Matches(text)) placed.Add(m.Groups[1].Value);
        }

        /// <summary>Reads one Prefabs xml: every top-level game_entity's shapes and placed prefabs. The first definition of a
        /// name wins (callers read the modules in load order).</summary>
        public static void ReadDefs(TextReader xml, Dictionary<string, Def> defs)
        {
            var settings = new XmlReaderSettings { IgnoreComments = true, IgnoreWhitespace = true, DtdProcessing = DtdProcessing.Ignore };
            using (XmlReader r = XmlReader.Create(xml, settings))
            {
                Def cur = null;
                int topDepth = -1;
                bool skip = false;
                while (r.Read())
                {
                    if (r.NodeType == XmlNodeType.Element)
                    {
                        if (r.Name == "game_entity" && topDepth < 0)
                        {
                            if (r.IsEmptyElement) continue;
                            string name = r.GetAttribute("name") ?? "";
                            topDepth = r.Depth;
                            skip = name.Length == 0 || defs.ContainsKey(name);
                            cur = skip ? null : new Def();
                            if (!skip) defs[name] = cur;
                        }
                        else if (cur != null && r.Name == "physics")
                        {
                            string s = r.GetAttribute("shape");
                            if (!string.IsNullOrEmpty(s)) cur.Shapes.Add(s);
                        }
                        else if (cur != null && r.Name == "game_entity")
                        {
                            string p = r.GetAttribute("prefab");
                            if (!string.IsNullOrEmpty(p)) cur.Placed.Add(p);
                        }
                    }
                    else if (r.NodeType == XmlNodeType.EndElement && topDepth >= 0 && r.Name == "game_entity" && r.Depth == topDepth)
                    {
                        topDepth = -1;
                        cur = null;
                        skip = false;
                    }
                }
            }
        }

        /// <summary>Every physics shape the placed prefabs need (through the prefabs they place, any depth, cycles cut), less
        /// those already prewarmed, in a stable order. unknown: placed names no Prefabs xml defines (asset-package prefabs).</summary>
        public static List<string> Missing(Dictionary<string, Def> defs, IEnumerable<string> placed, ICollection<string> already, out int unknown)
        {
            var shapes = new SortedSet<string>(StringComparer.Ordinal);
            var seen = new HashSet<string>();
            var stack = new Stack<string>();
            unknown = 0;
            foreach (string p in placed)
            {
                if (!defs.ContainsKey(p)) { unknown++; continue; }
                stack.Push(p);
            }
            while (stack.Count > 0)
            {
                string p = stack.Pop();
                if (!seen.Add(p) || !defs.TryGetValue(p, out Def d)) continue;
                foreach (string s in d.Shapes) if (!already.Contains(s)) shapes.Add(s);
                foreach (string q in d.Placed) if (!seen.Contains(q)) stack.Push(q);
            }
            return new List<string>(shapes);
        }
    }
}
