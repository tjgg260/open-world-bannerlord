using System;
using System.Collections.Generic;
using System.Linq;
using SandBox;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Settlements.Locations;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// Sailors in the taverns of port towns (battle_settings naval_tavern_sailors): an additive guest list, the native
    /// way -- when a location's characters are ready to spawn (CampaignEvents.LocationCharactersAreReadyToSpawnEvent) and
    /// the location is a port town's tavern, two to four of the town's seafaring folk (its culture's shipwrights and
    /// caravan guards, War Sails' characters, else townsmen) are added as common patrons ("npc_common", the native
    /// wanderer behaviours). The tavern's own cast (the towns lane's SettlementPeople, native's tavern behaviours) is
    /// untouched: these are extra LocationCharacters it spawns like any other.
    /// </summary>
    public sealed class TavernSailorsBehavior : CampaignBehaviorBase
    {
        public static int Added { get; private set; }
        private static readonly Dictionary<string, int> Filled = new Dictionary<string, int>();

        public override void RegisterEvents() => CampaignEvents.LocationCharactersAreReadyToSpawnEvent.AddNonSerializedListener(this, OnReady);
        public override void SyncData(IDataStore dataStore) { }

        private static void OnReady(Dictionary<string, int> free)
        {
            if (!BattleSettings.NavalTavernSailors) return;
            try
            {
                Settlement s = Settlement.CurrentSettlement;
                if (s == null || !s.IsTown || !s.HasPort || s.LocationComplex == null) return;
                Location tavern = s.LocationComplex.GetLocationWithId("tavern");
                if (tavern == null || CampaignMission.Current?.Location != tavern) return;
                int day = (int)CampaignTime.Now.ToDays;
                if (Filled.TryGetValue(s.StringId, out int was) && was == day) return;   // (once a day a town)
                Filled[s.StringId] = day;
                CultureObject c = s.Culture;
                var folk = CharacterObject.All.Where(x => x.Culture == c && !x.IsHero &&
                        (x.Occupation.ToString() == "ShipWright" || x.Occupation == Occupation.CaravanGuard)).ToList();
                if (folk.Count == 0 && c?.Townsman != null) folk.Add(c.Townsman);
                if (folk.Count == 0) return;
                int n = 2 + MBRandom.RandomInt(3);
                for (int i = 0; i < n; i++)
                {
                    CharacterObject who = folk[MBRandom.RandomInt(folk.Count)];
                    Monster monster = FaceGen.GetMonsterWithSuffix(who.Race, "_settlement");
                    Campaign.Current.Models.AgeModel.GetAgeLimitForLocation(who, out int minAge, out int maxAge);
                    var lc = new LocationCharacter(new AgentData(new SimpleAgentOrigin(who)).Monster(monster).Age(MBRandom.RandomInt(Math.Max(minAge, 18), Math.Max(maxAge, 25))),
                        SandBoxManager.Instance.AgentBehaviorManager.AddWandererBehaviors, Tag, true, LocationCharacter.CharacterRelations.Neutral, null, true);
                    tavern.AddCharacter(lc);
                    Added++;
                }
                Log.Info($"tavern sailors: {n} sailors in the tavern of {s.Name}");
            }
            catch (Exception e)
            {
                Log.Info($"tavern sailors: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>The spawn tag: a tavern's common patrons' spots (native's npc_common).</summary>
        private const string Tag = "npc_common";
    }
}
