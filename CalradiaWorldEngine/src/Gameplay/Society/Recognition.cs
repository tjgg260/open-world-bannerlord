using System;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Society
{
    /// <summary>
    /// Being recognised (WISHLIST_SOCIETY_WAR.md section 3; battle_settings <c>society_recognition</c>): the chance that
    /// someone in the world knows the player for who they are. Decisions taken: disguise is by what the player really
    /// wears (the doc's recommendation), not the native pilgrim outfit; people who recognise the player report it -- a
    /// sighting their realm's bounty hunters follow (decision 2, through <see cref="SocietyBehavior"/>, not yet news
    /// in general: the knowledge layer is section 0); disguise is allowed at night, where faces are harder to make out
    /// (decision 3: the native night ban is dropped -- night already cuts the face range to 3 m).
    /// <para>The chance combines independent cues, 1 - (1 - face)(1 - fame)(1 - colours):</para>
    /// <list type="bullet">
    /// <item>face: an observer who has met the player (a hero with HasMet), or someone of a place that knows them well,
    /// within 8 m by day, 3 m at night or indoors, falling off with distance;</item>
    /// <item>fame: the clan's renown (up to 0.4) and regional familiarity -- visits and hours in the region
    /// (TravelFamiliarityBehavior) and deeds near it (<see cref="SocietyBehavior.ReputeAt"/>) -- up to 0.4, by day
    /// within 25 m;</item>
    /// <item>colours: the player's arms -- war gear, their men or banner bearers within 150 m -- known to the observer's
    /// side (any lord or soldier knows a clan of note, renown 300+; commoners the clans of their own region), within
    /// 100 m.</item>
    /// </list>
    /// Disguised (<see cref="IsDisguised"/>) the colours count for nothing and the rest a third.
    /// </summary>
    public static class Recognition
    {
        public sealed class Cues
        {
            public float Face, Fame, Colours, Total;
            public bool Disguised, Dark;
            public override string ToString() => $"face {Face:F2}, fame {Fame:F2}, colours {Colours:F2}{(Disguised ? ", disguised" : "")}{(Dark ? ", dark" : "")} -> {Total:F2}";
        }

        /// <summary>Disguised by what is worn: no war gear (every armour piece civilian, no shield), on foot or a plain horse,
        /// and none of the player's men or banner bearers within 150 m.</summary>
        public static bool IsDisguised(Agent player)
        {
            if (player == null || !player.IsActive()) return false;
            if (WearsWarGear(player)) return false;
            if (Party.PartyPresence.Instance != null && Party.PartyPresence.Instance.PlayerMen.Any(m => (m.Position - player.Position).Length < 150f)) return false;
            return true;
        }

        public static bool WearsWarGear(Agent player)
        {
            Equipment eq = player.SpawnEquipment;
            foreach (EquipmentIndex i in new[] { EquipmentIndex.Head, EquipmentIndex.Body, EquipmentIndex.Cape, EquipmentIndex.Gloves, EquipmentIndex.Leg })
            {
                ItemObject item = eq[i].Item;
                if (item != null && !item.ItemFlags.HasAnyFlag(ItemFlags.Civilian)) return true;
            }
            for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++)
            {
                MissionWeapon w = player.Equipment[i];
                if (!w.IsEmpty && w.Item != null && w.Item.ItemType == ItemObject.ItemTypeEnum.Shield) return true;
            }
            return false;
        }

        public static Cues Evaluate(Agent observer, Agent player)
        {
            var cues = new Cues();
            if (observer == null || player == null) return cues;
            float d = (observer.Position - player.Position).Length;
            cues.Dark = CampaignTime.Now.IsNightTime || Interiors.Interiors.IsInside;
            cues.Disguised = IsDisguised(player);
            Hero observerHero = (observer.Character as CharacterObject)?.HeroObject;
            Settlement near = Nearest(player.Position.AsVec2);
            float familiarity = Familiarity(near);

            // The face.
            float faceRange = cues.Dark ? 3f : 8f;
            bool knowsFace = observerHero != null ? observerHero.HasMet || observerHero.Clan == Clan.PlayerClan : familiarity > 0.6f;
            if (knowsFace && d < faceRange) cues.Face = MathF.Clamp(1f - d / faceRange, 0f, 1f) * 0.95f;

            // Fame: renown and the region.
            float renown = Clan.PlayerClan?.Renown ?? 0f;
            if (d < (cues.Dark ? 8f : 25f)) cues.Fame = MathF.Min(0.4f, renown / 2500f) + 0.4f * familiarity;

            // The arms.
            if (!cues.Disguised && d < 100f)
            {
                bool soldier = observerHero != null && observerHero.IsLord || observer.Character is CharacterObject oc && (oc.Occupation == Occupation.Soldier || oc.Occupation == Occupation.Guard || oc.Occupation == Occupation.PrisonGuard);
                bool knowsArms = soldier ? renown >= 300f || familiarity > 0.2f : familiarity > 0.4f;
                if (knowsArms) cues.Colours = WearsWarGear(player) ? 0.7f : 0.5f;
            }

            float total = 1f - (1f - cues.Face) * (1f - cues.Fame) * (1f - cues.Colours);
            if (cues.Disguised) total *= 0.33f;
            cues.Total = MathF.Clamp(total, 0f, 1f);
            return cues;
        }

        public static float Chance(Agent observer, Agent player) => Evaluate(observer, player).Total;

        /// <summary>How well the region around a settlement knows the player, 0-1: visits (10 = 0.5), hours spent there
        /// (200 h = 0.3), deeds near it (repute 20 = 0.3).</summary>
        public static float Familiarity(Settlement s)
        {
            if (s == null) return 0f;
            float f = 0f;
            var travel = WorldMap.TravelFamiliarityBehavior.Instance;
            if (travel != null)
            {
                if (travel.D.Settlements.TryGetValue(s.StringId, out var fam)) f += MathF.Min(0.5f, fam.Visits * 0.05f);
                if (travel.D.Hours.TryGetValue("main", out var hours) && hours.TryGetValue(s.StringId, out float h)) f += MathF.Min(0.3f, h / 670f);
            }
            float repute = SocietyBehavior.Instance?.ReputeAt(s.StringId) ?? 0f;
            f += MathF.Min(0.3f, repute * 0.015f);
            return MathF.Clamp(f, 0f, 1f);
        }

        public static Settlement Nearest(Vec2 scene)
        {
            Vec2 map = LivingWorld.SceneToMap(scene);
            return Settlement.All.Where(s => s.IsTown || s.IsCastle || s.IsVillage).OrderBy(s => (s.Position.ToVec2() - map).LengthSquared).FirstOrDefault();
        }

        /// <summary>The realm someone serves (for sightings): a hero's, a walker's party's, a townsman's settlement's.</summary>
        public static IFaction RealmOf(Agent a)
        {
            if (a.Character is CharacterObject c && c.IsHero && c.HeroObject?.MapFaction != null) return c.HeroObject.MapFaction;
            MobileParty p = Party.PartyPresence.Instance?.PartyOf(a);
            if (p?.MapFaction != null) return p.MapFaction;
            return Settlement.CurrentSettlement?.MapFaction ?? Nearest(a.Position.AsVec2)?.MapFaction;
        }
    }
}
