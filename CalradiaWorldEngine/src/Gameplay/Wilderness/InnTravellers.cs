using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Wilderness
{
    /// <summary>
    /// R-88 (tools/design/ROADSIDE_INNS.md "travellers"), behind battle_settings alive_inn_travellers (default 0): a caravan or a lord's
    /// host that passes within <see cref="Reach"/> m of an inn stops in its yard. By day one party in four stops for an hour; from 18:00
    /// to 05:00 one in two sleeps over, until 06:00, so the yard has people at night too. At most three at an inn (two of them
    /// sleeping), six in the world. The rule is Logic/InnRules.Traveller (tested without the game: tools/tests InnRulesTests); this
    /// class reads the world and does the holding. Not hostile to the inn's owner, not in an army or a siege, not a quest's party,
    /// not one another system holds (an ambush, a camp), and at most 60 men.
    /// <list type="bullet">
    /// <item>The campaign's hourly tick makes the stays; a party stopped goes to the inn's middle (SetMoveGoToPoint), is held there
    /// (decisions off) and let go at its time. Near the player the party's men are shown at the yard by the same walkers as any party.</item>
    /// <item><b>Saves:</b> DoNotMakeNewDecisions is saved, so every stay is ended before every save (OnBeforeSaveEvent), as PartyAmbushes does
    /// its holds. A party let go for a save is not held out of a new stay for long (an hour); one that finished its stay waits
    /// <see cref="RestHours"/> hours before it stops anywhere again.</item>
    /// <item><b>Cost:</b> one pass an hour over the caravans and lords of the world against the inn sites within 150 m of each, as
    /// WildernessBehavior.PassNews does for the news; nothing per frame.</item>
    /// <item>Not built: the leader sitting at a table, the men at the fire, the party's horses at the rail. They are tests for the game.</item>
    /// </list>
    /// </summary>
    public static class InnTravellers
    {
        public static bool Enabled => BattleSettings.AliveInnTravellers && BattleSettings.Wilderness;

        public const float Reach = 150f, InYardMetres = 30f, RestHours = 4f;

        private sealed class Held
        {
            public MobileParty Party;
            public WildSite Inn;
            public Logic.InnRules.Stay Kind;
            public CampaignTime Until;
            public bool Arrived;
        }

        private static readonly List<Held> _held = new List<Held>();
        private static readonly Dictionary<MobileParty, CampaignTime> _rest = new Dictionary<MobileParty, CampaignTime>();

        /// <summary>What the tests read.</summary>
        public static int Rested { get; private set; }
        public static int Slept { get; private set; }
        public static int Released { get; private set; }
        public static string LastStay { get; private set; } = "";
        public static IReadOnlyList<MobileParty> Holding => _held.Select(h => h.Party).ToList();
        public static int HeldCount => _held.Count;

        /// <summary>A new campaign: nothing is held, nothing rests.</summary>
        public static void Reset()
        {
            _held.Clear();
            _rest.Clear();
        }

        private static bool Resting(MobileParty p) => _rest.TryGetValue(p, out CampaignTime until) && until.IsFuture;

        /// <summary>The campaign's hourly tick: end the stays that are due or void, then let parties that pass an inn stop.</summary>
        public static void Hourly()
        {
            if (!Enabled)
            {
                if (_held.Count > 0) LetAllGo("switched off");
                return;
            }
            try
            {
                string scene = Context.OpenWorldCampaignContext.Current?.Mission?.SceneName;
                if (scene == null) return;
                for (int i = _held.Count - 1; i >= 0; i--) Tend(_held[i]);
                float hour = CampaignTime.Now.CurrentHourInDay;
                int day = (int)CampaignTime.Now.ToDays;
                foreach (MobileParty p in MobileParty.All)
                {
                    if (_held.Count >= Logic.InnRules.MaxInWorld) break;
                    if (!Candidate(p)) continue;
                    Vec2 at = LivingWorld.MapToScene(p.Position.ToVec2());
                    foreach (WildSite s in WildSites.Near(scene, at, Reach))
                    {
                        if (s.Kind != "inn") continue;
                        int atInn = 0, sleepingAtInn = 0;
                        foreach (Held h in _held)
                            if (h.Inn == s) { atInn++; if (h.Kind == Logic.InnRules.Stay.Sleep) sleepingAtInn++; }
                        bool hostile = s.Owner?.MapFaction != null && p.MapFaction != null && p.MapFaction.IsAtWarWith(s.Owner.MapFaction);
                        Logic.InnRules.Stay stay = Logic.InnRules.Traveller(p.IsCaravan || p.IsLordParty, p.MemberRoster.TotalHealthyCount, hostile,
                            p.Army != null || p.SiegeEvent != null, hour, atInn, sleepingAtInn, _held.Count, Logic.InnRules.Roll(p.StringId, day, (int)hour));
                        if (stay == Logic.InnRules.Stay.No) continue;
                        Begin(p, s, stay, hour);
                        break;
                    }
                }
            }
            catch (Exception e)
            {
                Log.Info($"inn travellers: the hourly pass failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
            }
        }

        /// <summary>A party another system does not hold and that may stop: a caravan or a lord's host on the move.</summary>
        private static bool Candidate(MobileParty p)
        {
            if (p == null || p == MobileParty.MainParty || !p.IsActive || p.MapEvent != null || p.CurrentSettlement != null || p.IsCurrentlyAtSea) return false;
            if (!(p.IsCaravan || (p.IsLordParty && p.LeaderHero != null))) return false;
            if (p.LeaderHero?.Clan == Clan.PlayerClan || p.Party.Owner?.Clan == Clan.PlayerClan) return false;   // (the player's own parties are the player's to move)
            if (p.Ai.DoNotMakeNewDecisions || p.IsCurrentlyUsedByAQuest || Resting(p)) return false;
            foreach (Held h in _held) if (h.Party == p) return false;
            return true;
        }

        private static void Begin(MobileParty p, WildSite inn, Logic.InnRules.Stay stay, float hour)
        {
            float hours = Logic.InnRules.StayHours(stay, hour);
            var h = new Held { Party = p, Inn = inn, Kind = stay, Until = CampaignTime.HoursFromNow(hours) };
            _held.Add(h);
            p.SetMoveGoToPoint(new CampaignVec2(LivingWorld.SceneToMap(inn.At), true), MobileParty.NavigationType.Default);
            p.Ai.SetDoNotMakeNewDecisions(true);
            if (stay == Logic.InnRules.Stay.Sleep) Slept++; else Rested++;
            LastStay = $"{p.Name} ({p.MemberRoster.TotalHealthyCount} men) {(stay == Logic.InnRules.Stay.Sleep ? "sleeps over" : "stops")} at {inn.Name} for {hours:F1} h";
            Log.Info("inn travellers: " + LastStay);
        }

        /// <summary>One stay's hour: let it go when it is due, void, or the host is called to something else; hold it once it is in the yard.</summary>
        private static void Tend(Held h)
        {
            MobileParty p = h.Party;
            if (!p.IsActive || p.MapEvent != null || p.MemberRoster.TotalHealthyCount == 0) { LetGo(h, "the party is gone or fighting"); return; }
            if (p.Army != null || p.SiegeEvent != null) { LetGo(h, "called to an army or a siege"); return; }
            if (!h.Until.IsFuture) { LetGo(h, "its time is up"); return; }
            if (!h.Arrived && (LivingWorld.MapToScene(p.Position.ToVec2()) - h.Inn.At).Length < InYardMetres)
            {
                h.Arrived = true;
                p.SetMoveModeHold();
            }
        }

        private static void LetGo(Held h, string why)
        {
            _held.Remove(h);
            if (h.Party != null && h.Party.IsActive) h.Party.Ai.SetDoNotMakeNewDecisions(false);
            if (h.Party != null) _rest[h.Party] = CampaignTime.HoursFromNow(why == SavingWhy ? 1f : RestHours);
            Released++;
            Log.Info($"inn travellers: let go -- {h.Party?.Name} at {h.Inn?.Name}: {why}");
        }

        public const string SavingWhy = "saving (a party's own decisions are saved)";

        /// <summary>Every stay ended, before a save or when the world closes.</summary>
        public static void LetAllGo(string why)
        {
            foreach (Held h in _held.ToList()) LetGo(h, why);
        }
    }
}
