using System;
using CalradiaWorldEngine.Gameplay.Knowledge;
using CalradiaWorldEngine.Gameplay.Logic;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Compat
{
    /// <summary>
    /// compat_fourberie_rumours (F3) and compat_fourberie_witnesses (F4) (tools/design/COMPAT_FOURBERIE.md). Fourberie ends each scheme in a
    /// result game menu; we listen to the same native event it does (<c>CampaignEvents.GameMenuOpened</c>) and read the menu's id
    /// (<see cref="FourberieRules"/>), so there is no patch and no reference to its DLL, and a menu id that no longer exists simply never
    /// fires. Nothing here changes a scheme's outcome or any Fourberie state.
    /// <list type="bullet">
    /// <item><b>F3, the rumour.</b> A scam, an incited rebellion, a forced tribute, extortion or a gang trial leaves hearsay: a Knowledge
    /// rumour (<see cref="Truth.Distorted"/>) at the place, told by the market 10-22 hours later, like any news (the inn, "What news?", the
    /// notice board, couriers). At most 3 a day.</item>
    /// <item><b>F4, the witness.</b> A murder, a heist, a robbery, sabotage or a prison break is a crime. If someone saw it
    /// (<see cref="Society.LawLogic.Witness"/>: within 30 m with a clear line; or it failed, so it was seen), it is the player's R-150 deed
    /// (<see cref="Companions.Deeds"/>: held by those in sight, told by the keeper, shifting prices, remarked on by companions), the town's
    /// sighting of the player is noted for its guards (<see cref="Society.SocietyBehavior.NoteSighting"/>) and the witness is named in the
    /// log. If no one saw it, it is news of an unnamed crime.</item>
    /// </list>
    /// Fourberie's own crime-rating changes are not repeated here.
    /// </summary>
    public sealed class FourberieWorldBehavior : CampaignBehaviorBase
    {
        public static bool RumoursOn => BattleSettings.CompatFourberieRumours;
        public static bool WitnessesOn => BattleSettings.CompatFourberieWitnesses;
        public static bool Loaded => AccessTools.TypeByName("Fourberie.FourberieBehavior") != null;

        public static int Seen, RumoursPlanted, RumoursTold, DeedsAdded, UnnamedNews;
        public static string Last = "";

        private readonly FourberieRules.RumourQueue _queue = new FourberieRules.RumourQueue();
        private readonly FourberieRules.RepeatGuard _guard = new FourberieRules.RepeatGuard();

        public FourberieWorldBehavior() { Seen = RumoursPlanted = RumoursTold = DeedsAdded = UnnamedNews = 0; Last = ""; }

        public override void RegisterEvents()
        {
            CampaignEvents.GameMenuOpened.AddNonSerializedListener(this, OnMenu);
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, Hourly);
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, _ => Describe());
        }

        public override void SyncData(IDataStore dataStore) { }   // (rumours on their way are not saved: a load loses the day's hearsay)

        private static void Describe()
        {
            try
            {
                Type t = AccessTools.TypeByName("Fourberie.FourberieBehavior");
                if (t == null) return;
                Log.Info($"fourberie: {t.Assembly.GetName().Name} {t.Assembly.GetName().Version} is loaded; {FourberieRules.KnownMenus} result menus known (rumours {(RumoursOn ? "on" : "off")}, witnesses {(WitnessesOn ? "on" : "off")})");
            }
            catch (Exception) { }
        }

        private void OnMenu(MenuCallbackArgs args)
        {
            try
            {
                string id = args?.MenuContext?.GameMenu?.StringId;
                if (!FourberieRules.TryResult(id, out FourberieRules.Result r)) return;
                Settlement s = Settlement.CurrentSettlement ?? TaleWorlds.CampaignSystem.Party.MobileParty.MainParty?.CurrentSettlement;
                if (s == null) return;
                double now = CampaignTime.Now.ToHours;
                if (!_guard.TryTake(id, s.StringId, now)) return;
                Seen++;
                if (r.IsCrime) { if (WitnessesOn) Crime(r, s, id); }
                else if (RumoursOn) Rumour(r, s, now);
            }
            catch (Exception e) { Log.Info($"fourberie: a result menu failed: {e.GetType().Name}: {e.Message}"); }
        }

        // ---------------- F3 ----------------

        private void Rumour(FourberieRules.Result r, Settlement s, double now)
        {
            string text = FourberieRules.RumourText(r, s.Name?.ToString());
            if (text.Length == 0) return;
            int seed = (s.StringId?.GetHashCode() ?? 0) ^ (int)Math.Floor(now / 24.0) ^ (int)r.Scheme;
            if (!_queue.Plant(now, s.StringId, text, seed)) return;
            RumoursPlanted++;
            Log.Info($"fourberie: a {r.Scheme} {(r.Success ? "worked" : "failed")} in {s.Name}; the market has it in ~{FourberieRules.DelayHours(seed)} h: {text}");
        }

        private void Hourly()
        {
            if (_queue.Count == 0) return;
            try
            {
                KnowledgeBehavior k = KnowledgeBehavior.Instance;
                if (k == null || !KnowledgeBehavior.Active) return;
                foreach (FourberieRules.Pending p in _queue.Due(CampaignTime.Now.ToHours))
                {
                    Settlement s = Settlement.Find(p.SettlementId);
                    if (s == null) continue;
                    Vec2 pos = s.Position.ToVec2();
                    k.Add(new Fact { Kind = FactKind.Rumour, Importance = Importance.Local, Truth = Truth.Distorted, Text = p.Text, Settlement = s.StringId, X = pos.x, Y = pos.y });
                    RumoursTold++;
                    Last = p.Text;
                    Log.Info($"fourberie: the market of {s.Name} has it: {p.Text}");
                }
            }
            catch (Exception e) { Log.Info($"fourberie: a rumour could not be told: {e.GetType().Name}: {e.Message}"); }
        }

        // ---------------- F4 ----------------

        private static void Crime(FourberieRules.Result r, Settlement s, string menuId)
        {
            Mission m = Mission.Current;
            Agent me = m?.MainAgent;
            Agent witness = null;
            try { if (me != null) witness = m.GetMissionBehavior<Society.LawLogic>()?.Witness(me.Position, null); } catch (Exception) { }
            string place = s.Name?.ToString();
            if (FourberieRules.IsSeen(r, witness != null))
            {
                string text = FourberieRules.DeedText(r, place);
                if (text.Length == 0) return;
                Companions.Deeds.Add(new Companions.Deed { Kind = Companions.DeedKind.Crime, When = CampaignTime.Now, Who = place, Against = s.MapFaction?.StringId, Text = text });
                DeedsAdded++;
                if (witness != null && me != null)
                {
                    Society.SocietyBehavior.Instance?.NoteSighting(s.MapFaction, me.Position.AsVec2, s.StringId, witness.Name);
                    Society.SocietyBehavior.Instance?.AddRepute(s.StringId, 1f);
                }
                Last = text;
                Log.Info($"fourberie: {r.Scheme} {(r.Success ? "done" : "failed")} in {place} ({menuId}): {(witness != null ? "seen by " + witness.Name : "caught")}: the player {text}");
                return;
            }
            string news = FourberieRules.UnnamedNews(r, place);
            if (news.Length == 0) return;
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (k == null || !KnowledgeBehavior.Active) return;
            Vec2 pos = s.Position.ToVec2();
            k.Add(new Fact { Kind = FactKind.Crime, Importance = Importance.Local, Truth = Truth.True, Text = news, Settlement = s.StringId, X = pos.x, Y = pos.y });
            UnnamedNews++;
            Last = news;
            Log.Info($"fourberie: {r.Scheme} in {place} ({menuId}) was not seen: {news}");
        }
    }
}
