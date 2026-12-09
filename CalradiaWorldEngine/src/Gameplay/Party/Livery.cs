using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Party
{
    /// <summary>
    /// troop_livery (R-102, owner G3): a party's men spawned into the world wear their side's colours and carry its banner on their
    /// shields, as native's battle troops do. A player's report (11-15, Discord): "i was fighting derthert and he and his troops were
    /// in some odd white/cream dull color with no icons or color on their shields".
    /// <para>Native (v1.5.7, Mission.GetAgentBuildDataToSpawnTroop): every troop gets <c>.Banner(troopOrigin.Banner)</c> and
    /// <c>.ClothingColor1(team.Color).ClothingColor2(team.Color2)</c>; Mission.SpawnAgent hands <c>AgentBuildData.AgentBanner</c> to
    /// Agent.InitializeMissionEquipment, which puts the banner on shields; the origin's own banner is NOT used for that. Several of our
    /// spawners set the origin's banner only (OpenWorldBattles.Spawn, LivingWorld's walking parties), and PartyPresence gave the banner
    /// to its banner bearers alone: those men had blank shields and the engine's default clothing colours.</para>
    /// <para>The colours: the REALM's (MapFaction: a kingdom's colours, or the clan's own when it has no kingdom), as native dresses a
    /// battle's troops in their side's colours; the player's party its map faction's too (the player clan when independent). Not the
    /// lord clan's (society_heraldry's walkers): many clans' own colours are dull -- Arthamund's (Vlandia) are FFCCC3AB / FFCCC3AB, a
    /// cream, and O2 20261115_230228's pictures showed his men in exactly the "white/cream dull" of the report. The banner (the clan's)
    /// on the shields still tells the clans of one realm apart. The banner: the player's party the player clan's, any other party its
    /// own (PartyBase.Banner, the leader clan's). 0 = as before (each spawner's own choice).</para>
    /// </summary>
    internal static class Livery
    {
        /// <summary>Men dressed so far (tests).</summary>
        public static int Dressed, WithBanner;

        /// <summary>The party's banner and colours on a man about to be spawned; nothing with the switch off or no party.</summary>
        public static AgentBuildData Dress(AgentBuildData data, PartyBase party)
        {
            if (data == null || party == null || !BattleSettings.TroopLivery) return data;
            try
            {
                bool player = party == PartyBase.MainParty;
                Banner banner = player ? Clan.PlayerClan?.Banner : party.Banner;
                if (banner != null)
                {
                    data.Banner(banner);
                    WithBanner++;
                }
                if (Colours(party, player, out uint c1, out uint c2)) data.ClothingColor1(c1).ClothingColor2(c2);
                Dressed++;
            }
            catch (Exception e)
            {
                if (Dressed == 0) Log.Info($"livery: dressing a man of {party.Name} failed: {e.GetType().Name}: {e.Message}");
            }
            return data;
        }

        /// <summary>The colours a party's men wear: its realm's (the kingdom's, or the clan's own when it has none); the player's party
        /// its map faction's (the player clan when independent).</summary>
        public static bool Colours(PartyBase party, bool player, out uint c1, out uint c2)
        {
            c1 = c2 = 0;
            IFaction f = player ? (Clan.PlayerClan?.MapFaction ?? Clan.PlayerClan) : party.MapFaction;
            if (f == null) return false;
            c1 = f.Color;
            c2 = f.Color2;
            return true;
        }

        public static string Report() => $"livery (troop_livery={(BattleSettings.TroopLivery ? 1 : 0)}): {Dressed} men dressed in their side's colours, {WithBanner} with its banner on their shields";
    }
}
