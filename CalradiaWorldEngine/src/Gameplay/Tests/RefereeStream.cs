using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TaleWorlds.Library;

namespace CalradiaWorldEngine
{
    public partial class NativeSettlementLoader
    {
        /// <summary>The referee's stream state (R-132 WP7, Gameplay/Tests/Referee.cs): every settlement and flora cell unit the loader
        /// holds, with whether its pieces are in the world, so the inspector is compared with what was streamed in, not with
        /// everything. Read-only; called once per referee stop.</summary>
        internal static string RefereeStreamState(Vec3 player)
        {
            var inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder(1 << 16);
            sb.Append("# player\tx\ty\tz\n").Append("player\t").Append(player.x.ToString("F2", inv)).Append('\t')
              .Append(player.y.ToString("F2", inv)).Append('\t').Append(player.z.ToString("F2", inv)).Append('\n');
            sb.Append("# unit\tid\tkind\tcx\tcy\tnear\tunpacked\tcomplete\tremoving\tshown\tshellin\tgroups\n");
            NativeSettlementLoader l = _current;
            if (l == null) return sb.Append("# no loader\n").ToString();
            void Row(Settlement s, string kind)
            {
                sb.Append("unit\t").Append(s.Id).Append('\t').Append(kind).Append('\t').Append(s.Centre.x.ToString("F1", inv)).Append('\t')
                  .Append(s.Centre.y.ToString("F1", inv)).Append('\t').Append(s.Near ? 1 : 0).Append('\t').Append(s.Unpacked ? 1 : 0).Append('\t')
                  .Append(s.Complete ? 1 : 0).Append('\t').Append(s.Removing ? 1 : 0).Append('\t').Append(s.Shown ? 1 : 0).Append('\t')
                  .Append(s.ShellIn ? 1 : 0).Append('\t').Append(s.Groups?.Count ?? 0).Append('\n');
            }
            if (l._settlements != null) foreach (Settlement s in l._settlements.Values) Row(s, s.Kind ?? "");
            foreach (Settlement s in l._floraActive) Row(s, "flora");
            return sb.ToString();
        }
    }
}
