using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>The land a world scene holds, in scene metres: its terrain, from (0,0) to nodes x node size (rm89vc*: 6 x 1628 = 9768 m, map x 227.2-423.3,
    /// y 324.4-521.0 through the window's frame).</summary>
    public sealed class WindowBox
    {
        public readonly float X0, Y0, X1, Y1;

        public WindowBox(float x0, float y0, float x1, float y1)
        {
            X0 = x0; Y0 = y0; X1 = x1; Y1 = y1;
        }

        public float CentreX => (X0 + X1) * 0.5f;
        public float CentreY => (Y0 + Y1) * 0.5f;

        public override string ToString() => string.Format(CultureInfo.InvariantCulture, "{0:F0},{1:F0} to {2:F0},{3:F0}", X0, Y0, X1, Y1);
    }

    /// <summary>A settlement the start may be: its id, name, whether it is a town, and its gate in scene metres.</summary>
    public struct StartSite
    {
        public string Id, Name;
        public bool IsTown;
        public float X, Y;

        public StartSite(string id, string name, bool isTown, float x, float y)
        {
            Id = id; Name = name; IsTown = isTown; X = x; Y = y;
        }
    }

    /// <summary>
    /// battle_settings window_guard (0): the hero is never put beyond the land a window world holds (the audit of 2026-11-27, gap1_beyond_the_valley and
    /// gap4_first_launch, sev 1). A valley build (rm89vc*) is 9.8 km of Calradia; the campaign is all of it. After character creation the world opened at the
    /// culture's starting point, and only Vlandia's (305,414) and Battania's (397,476) lie in the valley: Empire, the one the screen picks, starts at (776,280),
    /// 17.6 km east of its edge, with no ground, road or person in reach. Captors, armies, a save from another world and Ctrl+O did the same.
    /// The rule: a point is in the land when it lies inside the terrain by at least <see cref="Rim"/> (the last few hundred metres end in nothing, and the
    /// navmesh stops short of the terrain's edge). A start beyond it goes to the window's start settlement's gate: the settlement the data names (window_start,
    /// Sargot today, as the test words and FIRST_EVENING assume) when it is in the land, else the town nearest the land's middle. No game types
    /// (WindowRulesTests); Gameplay/Start/WindowStart applies it.
    /// </summary>
    public static class WindowRules
    {
        /// <summary>Metres in from the terrain's edge a hero may be put (the builders keep their own places 120-150 m in: wild_build WINDOW_RIM, lookouts RIM).</summary>
        public const float Rim = 250f;

        private static readonly Regex Attr = new Regex("\\b(node_dimension_x|node_dimension_y|node_size)=\"([-0-9.eE+]+)\"", RegexOptions.CultureInvariant);

        /// <summary>The land of a scene from its .xscene's terrain element (node_dimension_x, node_dimension_y, node_size); null when the element or a value is
        /// missing or not positive.</summary>
        public static WindowBox FromTerrainElement(string element)
        {
            if (string.IsNullOrEmpty(element)) return null;
            float nx = 0f, ny = 0f, size = 0f;
            foreach (Match m in Attr.Matches(element))
            {
                if (!float.TryParse(m.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float v)) return null;
                switch (m.Groups[1].Value)
                {
                    case "node_dimension_x": nx = v; break;
                    case "node_dimension_y": ny = v; break;
                    default: size = v; break;
                }
            }
            if (nx <= 0f || ny <= 0f || size <= 0f || float.IsNaN(size) || float.IsInfinity(nx * size) || float.IsInfinity(ny * size)) return null;
            return new WindowBox(0f, 0f, nx * size, ny * size);
        }

        /// <summary>Reads a .xscene up to its terrain element (it may run over several lines) and takes the land from it; null when there is none.</summary>
        public static WindowBox ReadTerrain(TextReader r)
        {
            string line;
            System.Text.StringBuilder element = null;
            while ((line = r.ReadLine()) != null)
            {
                if (element == null)
                {
                    int at = line.IndexOf("<terrain ", StringComparison.Ordinal);
                    if (at < 0) continue;
                    element = new System.Text.StringBuilder();
                    line = line.Substring(at);
                }
                int end = line.IndexOf('>');
                element.Append(end < 0 ? line : line.Substring(0, end + 1)).Append(' ');
                if (end >= 0 || element.Length > 8192) return FromTerrainElement(element.ToString());
            }
            return element == null ? null : FromTerrainElement(element.ToString());
        }

        /// <summary>Whether a scene point is in the land: inside the terrain by at least <paramref name="rim"/> metres. A world whose land is not known is all land.</summary>
        public static bool Inside(WindowBox b, float x, float y, float rim = Rim)
        {
            if (b == null) return true;
            if (float.IsNaN(x) || float.IsNaN(y)) return false;
            return x >= b.X0 + rim && y >= b.Y0 + rim && x <= b.X1 - rim && y <= b.Y1 - rim;
        }

        /// <summary>The start: the settlement the data names when its gate is in the land; else the town in the land nearest its middle; else any settlement in
        /// the land nearest its middle. -1 when none is (a world with no settlement in its land: nothing to move to). <paramref name="why"/> says which.</summary>
        public static int PickStart(WindowBox b, string wanted, IList<StartSite> sites, out string why)
        {
            why = "no settlement in the land";
            if (sites == null || sites.Count == 0) return -1;
            int named = -1;
            for (int i = 0; i < sites.Count; i++)
                if (!string.IsNullOrEmpty(wanted) && sites[i].Id == wanted) { named = i; break; }
            if (named >= 0 && Inside(b, sites[named].X, sites[named].Y))
            {
                why = "window_start";
                return named;
            }
            float cx = b?.CentreX ?? 0f, cy = b?.CentreY ?? 0f;
            for (int pass = 0; pass < 2; pass++)
            {
                int best = -1;
                float bestD = float.MaxValue;
                for (int i = 0; i < sites.Count; i++)
                {
                    StartSite s = sites[i];
                    if ((pass == 0 && !s.IsTown) || !Inside(b, s.X, s.Y)) continue;
                    float d = (s.X - cx) * (s.X - cx) + (s.Y - cy) * (s.Y - cy);
                    if (d < bestD || (d == bestD && best >= 0 && string.CompareOrdinal(s.Id, sites[best].Id) < 0)) { bestD = d; best = i; }
                }
                if (best < 0) continue;
                string lost = string.IsNullOrEmpty(wanted) ? "no window_start" : named < 0 ? $"window_start {wanted} is not in this world" : $"window_start {wanted} is beyond the land";
                why = $"{lost}: the {(pass == 0 ? "town" : "settlement")} nearest the land's middle";
                return best;
            }
            return -1;
        }

        /// <summary>The way to face at the start: from the gate towards the settlement's middle (the town ahead of you); north when they coincide.</summary>
        public static void Facing(float gateX, float gateY, float centreX, float centreY, out float dx, out float dy)
        {
            dx = centreX - gateX;
            dy = centreY - gateY;
            float l = (float)Math.Sqrt(dx * dx + dy * dy);
            if (l < 1f || float.IsNaN(l)) { dx = 0f; dy = 1f; return; }
            dx /= l;
            dy /= l;
        }

        /// <summary>The valley's name for the player: "the Sargot valley".</summary>
        public static string Valley(string startName) => $"the {startName} valley";

        /// <summary>On screen after a load or Ctrl+O with the party beyond the land.</summary>
        public static string LineBeyond(string startName) =>
            $"The open world holds {Valley(startName)}. Your party stood beyond it, so you begin at {startName}'s gate.";

        /// <summary>On screen after loading a save made in another version of the open world.</summary>
        public static string LineOtherWorld(string startName, bool moved) => moved
            ? $"This save comes from another version of the open world, and your party stood beyond {Valley(startName)}. You begin at {startName}'s gate."
            : "This save comes from another version of the open world. You carry on where your party stood.";

        /// <summary>On screen when the army the player marches with leaves the land.</summary>
        public static string LineArmyBeyond(string startName) =>
            $"The army marches on beyond {Valley(startName)}, where you cannot follow. You stay behind, with no mark against you.";

        /// <summary>On screen when the party is in a settlement beyond the land and could not be taken out of it.</summary>
        public static string LineInSettlement(string startName, string settlement) =>
            $"Your party is in {settlement}, beyond {Valley(startName)}. Leave {settlement} on the map first.";
    }
}
