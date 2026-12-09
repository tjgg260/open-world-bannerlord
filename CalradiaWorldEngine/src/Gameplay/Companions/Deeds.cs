using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Companions
{
    /// <summary>What the player did lately, for the companions to remark on (banter after a fight, the campfire's
    /// "about what you did"). The list is kept for this session only (a few days of deeds); with alive_deeds every deed is
    /// also a Knowledge fact (<see cref="Deeds.Spread"/>), which is saved and travels like any news.
    /// The first four kinds are the companions' (banter and the campfire read them); the others only spread as news.</summary>
    public enum DeedKind { Victory, Defeat, Raid, Execution, Helped, Contest, Job, Crime }

    public sealed class Deed
    {
        public DeedKind Kind;
        public CampaignTime When;
        /// <summary>The other side (a party or a village), for the line's {WHO}.</summary>
        public string Who;
        public int Casualties, Prisoners;
        /// <summary>What was done, in the third person without the doer ("won the archery at Epicrotea"); null: by kind.</summary>
        public string Text;
        /// <summary>Told of with the name (a rider of renown) or as a stranger: null = by the player's renown.</summary>
        public bool? Named;
        /// <summary>R-150: the faction id of the other side (the beaten party's realm, the raided village's, the victim's), or null.</summary>
        public string Against;
    }

    public static class Deeds
    {
        private static readonly List<Deed> Log = new List<Deed>();

        /// <summary>A deed was done (banter picks it up as a trigger).</summary>
        public static event Action<Deed> Done;
        /// <summary>A deed of the other kinds (help given, a task done, a crime seen): the companions' roadside remarks.</summary>
        public static event Action<Deed> Noted;

        public static IReadOnlyList<Deed> All => Log;

        /// <summary>The latest deed within the last days, or null.</summary>
        public static Deed Latest(float days = 3f) =>
            Log.LastOrDefault(d => d.Kind <= DeedKind.Execution && d.When.ElapsedDaysUntilNow <= days);   // (the companions speak of fights, raids and executions)

        public static void Add(Deed d)
        {
            Log.Add(d);
            if (Log.Count > 40) Log.RemoveAt(0);
            CalradiaWorldEngine.Log.Info($"companions: deed {d.Kind} ({d.Who}, casualties {d.Casualties}, prisoners {d.Prisoners})");
            if (BattleSettings.AliveDeeds) Spread(d);
            if (d.Kind <= DeedKind.Execution) Done?.Invoke(d);
            else Noted?.Invoke(d);
        }

        /// <summary>Renown from which strangers know the player by name.</summary>
        public const float FameRenown = 150f;

        /// <summary>A deed is news (ALIVE_WORLD A4): a Knowledge fact (<see cref="Knowledge.FactKind.Deed"/>, local) at the place, held
        /// by those who saw it -- the settlements and parties near -- and carried by them like any news: the next town has heard, at the
        /// pace of the people who saw it. Named if the player is renowned, else "a stranger"; the fact is saved with the store. The
        /// player knows it at once (it is their own doing).</summary>
        public static void Spread(Deed d)
        {
            try
            {
                Knowledge.KnowledgeBehavior k = Knowledge.KnowledgeBehavior.Instance;
                if (k == null || !Knowledge.KnowledgeBehavior.Active || MobileParty.MainParty == null) return;
                Vec2 at = MobileParty.MainParty.Position.ToVec2();
                Settlement near = Knowledge.LogFacts.Nearest(at);
                bool spoken = BattleSettings.DeedsSpoken;
                // R-150: the nearest place hears of it only if it could have seen it; else only the parties that saw it carry it
                Settlement holder = !spoken || near != null && (near.Position.ToVec2() - at).Length < Knowledge.KnowledgeBehavior.WitnessSettlementRange ? near : null;
                string place = near != null ? near.Name.ToString() : "the road";
                bool named = d.Named ?? Clan.PlayerClan.Renown >= FameRenown;
                string actor = named ? Hero.MainHero.Name.ToString() : "a stranger";
                string what;
                switch (d.Kind)
                {
                    case DeedKind.Victory: what = d.Text ?? $"won a fight against {d.Who} near {place}"; break;
                    case DeedKind.Defeat: what = d.Text ?? $"was beaten by {d.Who} near {place}"; break;
                    case DeedKind.Raid: what = d.Text ?? $"raided {d.Who}"; break;
                    case DeedKind.Execution: what = d.Text ?? $"had {d.Who} put to death"; break;
                    case DeedKind.Helped: what = d.Text ?? $"helped travellers on the road near {place}"; break;
                    case DeedKind.Contest: what = d.Text ?? $"won a contest at {place}"; break;
                    case DeedKind.Job: what = d.Text ?? $"carried out a task near {place}"; break;
                    default: what = d.Text ?? $"was seen breaking the peace near {place}"; break;
                }
                var f = new Knowledge.Fact
                {
                    Kind = Knowledge.FactKind.Deed,
                    Importance = d.Kind == DeedKind.Raid || d.Kind == DeedKind.Execution ? Knowledge.Importance.Regional : Knowledge.Importance.Local,
                    X = at.x, Y = at.y, Settlement = holder?.StringId, AboutPlayer = true,
                    Text = $"{actor} {what}",
                };
                if (spoken) { f.Deed = d.Kind.ToString(); f.Named = named; f.Against = d.Against; }
                k.Add(f);
                f.PlayerSource = "you";   // (the witness rule took it as "you saw it" at Add)
                k.PlayerLearn(f, "you");
                if (spoken) DeedsSpoken.Forget();
            }
            catch (Exception e) { CalradiaWorldEngine.Log.Info($"companions: a deed could not be made news: {e.GetType().Name}: {e.Message}"); }
        }

        internal static void OnQuestCompleted(QuestBase quest, QuestBase.QuestCompleteDetails detail)
        {
            if (detail != QuestBase.QuestCompleteDetails.Success || quest == null) return;
            string giver = quest.QuestGiver?.Name?.ToString();
            Add(new Deed { Kind = DeedKind.Job, When = CampaignTime.Now, Who = giver ?? "someone", Text = giver != null ? $"did {giver} a service" : null });
        }

        public static void Clear() => Log.Clear();

        // ---- campaign events (CompanionsBehavior)

        internal static void OnPlayerBattleEnd(MapEvent e)
        {
            if (e == null || !e.IsPlayerMapEvent || e.IsRaid) return;
            BattleSideEnum mine = e.PlayerSide;
            bool won = e.WinningSide == mine;
            bool lost = e.WinningSide != BattleSideEnum.None && e.WinningSide != mine;
            if (!won && !lost) return;
            MapEventSide other = e.GetMapEventSide(mine == BattleSideEnum.Attacker ? BattleSideEnum.Defender : BattleSideEnum.Attacker);
            MapEventSide ours = e.GetMapEventSide(mine);
            Add(new Deed
            {
                Kind = won ? DeedKind.Victory : DeedKind.Defeat,
                When = CampaignTime.Now,
                Who = other?.LeaderParty?.Name?.ToString() ?? "them",
                Against = other?.LeaderParty?.MapFaction?.StringId,
                Casualties = ours?.TroopCasualties ?? 0,
                Prisoners = won ? TaleWorlds.CampaignSystem.Party.MobileParty.MainParty.PrisonRoster.TotalManCount : 0,
            });
        }

        internal static void OnRaidCompleted(BattleSideEnum winner, TaleWorlds.CampaignSystem.MapEvents.RaidEventComponent raid)
        {
            MapEvent e = raid?.MapEvent;
            if (e == null || !raid.IsPlayerMapEvent || e.PlayerSide != BattleSideEnum.Attacker || winner != BattleSideEnum.Attacker) return;
            Add(new Deed { Kind = DeedKind.Raid, When = CampaignTime.Now, Who = e.MapEventSettlement?.Name?.ToString() ?? "the village", Against = e.MapEventSettlement?.MapFaction?.StringId });
        }

        internal static void OnHeroKilled(Hero victim, Hero killer, KillCharacterAction.KillCharacterActionDetail detail, bool notify)
        {
            if (killer != Hero.MainHero || detail != KillCharacterAction.KillCharacterActionDetail.Executed) return;
            Add(new Deed { Kind = DeedKind.Execution, When = CampaignTime.Now, Who = victim?.Name?.ToString() ?? "the prisoner", Against = victim?.MapFaction?.StringId });
        }
    }
}
