using System;
using System.Collections.Generic;
using System.Reflection;
using CalradiaWorldEngine.Gameplay.Logic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.TournamentGames;

namespace CalradiaWorldEngine.Gameplay.Compat.Tournaments
{
    /// <summary>
    /// Workstream 8, the heralds (compat_tournaments; only while Tournaments XPanded, Arena Overhaul Redux or More Arena Events is loaded).
    /// A tournament that appears in a town (native's calendar, or Arena Overhaul's grand tournament, or More Arena Events' prisoner fight)
    /// is cried: a <see cref="Alive.ProclamationsBehavior"/> proclamation for the host realm, which its criers read once in each town within a
    /// week, with the town, the host, the days until the lists open and the prize. The field outside the gate, its herald and its crowd are
    /// already there while a town holds a tournament (Alive/Contests); the notice board says so too (Alive/NoticeBoards). One look a day.
    /// Not saved: the first look after a load records what is there and announces nothing (old news).
    /// </summary>
    public class TournamentHeralds : CampaignBehaviorBase
    {
        private readonly Dictionary<string, TournamentGame> _known = new Dictionary<string, TournamentGame>();
        private bool _primed;

        /// <summary>Counters and the last cry (tests, logs).</summary>
        public static int Cried { get; private set; }
        public static string LastCry { get; private set; } = "";

        public override void RegisterEvents() => CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, Daily);

        public override void SyncData(IDataStore dataStore) { }

        private void Daily()
        {
            if (!TournamentCompat.On || !(TournamentCompat.Txp || TournamentCompat.Aor || TournamentCompat.Mae)) return;
            try
            {
                var gone = new List<string>(_known.Keys);
                foreach (Settlement s in Settlement.All)
                {
                    if (!s.IsTown || s.Town == null) continue;
                    TournamentGame game = Campaign.Current.TournamentManager.GetTournamentGame(s.Town);
                    if (game == null) continue;
                    gone.Remove(s.StringId);
                    bool seen = _known.TryGetValue(s.StringId, out TournamentGame was) && ReferenceEquals(was, game);
                    _known[s.StringId] = game;
                    if (seen) continue;
                    Kingdom host = Host(game, s);
                    if (!TournamentCompatRules.Announces(_primed ? 0.0 : 99.0, false, host != null)) continue;
                    Cry(s, game, host);
                }
                foreach (string id in gone) _known.Remove(id);   // (held or lapsed: the next one is news again)
                _primed = true;
            }
            catch (Exception e) { Log.Info($"tournament compat: the heralds' look failed: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>The realm that holds it: a grand tournament's host kingdom (Arena Overhaul), else the town's own.</summary>
        private static Kingdom Host(TournamentGame game, Settlement s)
        {
            try
            {
                if (game.GetType().Name == "GrandTournamentGame" && game.GetType().GetProperty("HostKingdom")?.GetValue(game) is Kingdom k) return k;
            }
            catch (Exception) { }
            return s.MapFaction as Kingdom;
        }

        private static void Cry(Settlement s, TournamentGame game, Kingdom host)
        {
            bool grand = game.GetType().Name == "GrandTournamentGame";
            int days = 0;
            try
            {
                if (grand && game.GetType().GetProperty("StartTime")?.GetValue(game) is CampaignTime start)
                    days = TournamentCompatRules.DaysAhead(start.ToDays, CampaignTime.Now.ToDays);
            }
            catch (Exception) { }
            string lord = host.Leader != null ? host.Leader.Name.ToString() : host.Name.ToString();
            string text = TournamentCompatRules.Announcement(s.Name.ToString(), lord, days, game.Prize?.Name?.ToString(), grand);
            Alive.ProclamationsBehavior.Add(host, text);
            Cried++;
            LastCry = text;
            Log.Info($"tournament compat: the heralds cry {s.Name}'s {(grand ? "grand " : "")}tournament for {host.Name}");
        }
    }
}
