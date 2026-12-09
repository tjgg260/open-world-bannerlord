using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Knowledge;
using CalradiaWorldEngine.Gameplay.WorldMap;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.WarMarks
{
    /// <summary>
    /// A flame on the traveller's map where a village was raided (WISHLIST_WORLD 2l; battle_settings raid_flame_marker): the villages
    /// the player knows (from the Knowledge layer: a raid heard of, saw, or was told) were raided in the last five days, and any village
    /// they can see burning now (within 8 map units). The traveller's map has no live truth of the whole land, only what the
    /// traveller has learned.
    /// </summary>
    public class RaidFlames : MissionLogic
    {
        public const double KnownDays = 5.0;
        public const float SeeUnits = 8f;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnBehaviorInitialize() => WorldMapState.Providers.Add(Marks);

        public override void OnRemoveBehavior()
        {
            WorldMapState.Providers.Remove(Marks);
            base.OnRemoveBehavior();
        }

        private static IEnumerable<MapMark> Marks(WorldMapSheet sheet)
        {
            if (!BattleSettings.RaidFlameMarker || Campaign.Current == null) yield break;
            var shown = new HashSet<string>();
            var list = new List<MapMark>();
            try
            {
                Vec2 me = MobileParty.MainParty.Position.ToVec2();
                KnowledgeBehavior k = KnowledgeBehavior.Instance;
                double now = CampaignTime.Now.ToHours;
                if (k != null)
                {
                    foreach (Fact f in k.Facts.Where(x => x.Kind == FactKind.Raid && x.PlayerKnows && x.Settlement != null && now - x.When < KnownDays * 24))
                    {
                        Settlement s = Settlement.Find(f.Settlement);
                        if (s == null || !s.IsVillage || s.Village.VillageState == Village.VillageStates.BeingRaided || !shown.Add(s.StringId)) continue;   // (the map marks a burning village itself)
                        list.Add(Flame(sheet, s, $"{s.Name}: raided {Ago(f.AgeHours(now))}"));
                    }
                }
                foreach (Settlement s in Settlement.All.Where(x => x.IsVillage && x.Village != null && x.Village.VillageState != Village.VillageStates.Normal && x.Village.VillageState != Village.VillageStates.BeingRaided && (x.Position.ToVec2() - me).Length < SeeUnits))
                {
                    if (shown.Add(s.StringId)) list.Add(Flame(sheet, s, $"{s.Name}: {(s.Village.VillageState == Village.VillageStates.BeingRaided ? "burning" : "looted")}"));
                }
            }
            catch (System.Exception e)
            {
                Log.Info($"warmarks: the raid flames: {e.GetType().Name}: {e.Message}");
            }
            foreach (MapMark m in list) yield return m;
        }

        private static MapMark Flame(WorldMapSheet sheet, Settlement s, string hover) => new MapMark
        {
            Kind = MarkKind.Icon, Cell = "flame", UV = sheet.WorldToUV(LivingWorld.MapToScene(s.Position.ToVec2())), SizePx = 20f, Alpha = 0.95f,
            Color = new Color(0.70f, 0.20f, 0.08f), Hover = hover, Link = s.StringId,
        };

        private static string Ago(double hours) => hours < 12 ? "today" : hours < 36 ? "yesterday" : $"{System.Math.Round(hours / 24)} days ago";
    }
}
