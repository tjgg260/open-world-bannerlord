using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CalradiaWorldEngine.Gameplay.Knowledge;
using CalradiaWorldEngine.Gameplay.Logic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Compat
{
    /// <summary>One thing a mod started that names a place: a quest, with the places it named (Logic/ModPlaceRules).</summary>
    public sealed class ModHappening
    {
        public string QuestId, Title, Source, GiverId, GiverName;
        public readonly List<ModPlaceRules.Named> Places = new List<ModPlaceRules.Named>();
        public double StartedHours;
        public int FactId = -1;
    }

    /// <summary>
    /// mod_places (MOD_COMPAT_PLAN workstream 4; tools/design/MOD_PLACES.md): mod-made quests take place somewhere real, with no
    /// per-mod code. Any QuestBase from a mod (not the game's, not ours) is read the way native itself knows it: its giver
    /// (<see cref="QuestBase.QuestGiver"/>), the objects it tracks (<see cref="QuestManager.GetAllTrackedObjectsOfAQuest"/>) and the
    /// settlement, hero and party objects it holds in fields. Three things follow:
    /// <list type="bullet">
    /// <item>The hero stands there: the quest's mission listeners (BeforeMissionOpened and the rest, where a quest puts its people into
    /// a settlement's locations) are replayed per visit, as for the four native quests (Quests/VisitMissionEvents.Allowed), so a mod
    /// quest's characters are in the cast (<see cref="AllowsListener"/>).</item>
    /// <item>Someone tells the player: the start is a Knowledge fact at the settlement it names, held and carried like any news: the inn,
    /// "What news?", the notice board, couriers (<see cref="FactKind.Other"/>, Local).</item>
    /// <item>R-162's minimap marker: <see cref="Markers"/> and <see cref="Changed"/>.</item>
    /// </list>
    /// A quest ending takes its markers down and tells how it ended. Nothing here runs without a mod's quest in the game.
    /// </summary>
    public sealed class ModPlacesBehavior : CampaignBehaviorBase
    {
        public static bool On => BattleSettings.ModPlaces;
        public static ModPlacesBehavior Instance { get; private set; }

        private readonly Dictionary<string, ModHappening> _live = new Dictionary<string, ModHappening>();
        private readonly ModPlaceRules.Told _told = new ModPlaceRules.Told();
        public static int Started, Told, Ended, Skipped;
        public static string LastTold = "";

        /// <summary>R-162: one marker per place a live mod happening names. Read on the main thread; <see cref="Changed"/> fires after any change.</summary>
        public static IReadOnlyList<ModPlaceRules.Marker> Markers => _markers;
        private static List<ModPlaceRules.Marker> _markers = new List<ModPlaceRules.Marker>();
        public static event Action Changed;
        public static IReadOnlyCollection<ModHappening> Live => Instance?._live.Values;

        public ModPlacesBehavior() { Instance = this; _markers = new List<ModPlaceRules.Marker>(); Started = Told = Ended = Skipped = 0; }

        public override void RegisterEvents()
        {
            Instance = this;
            CampaignEvents.OnQuestStartedEvent.AddNonSerializedListener(this, OnQuestStarted);
            CampaignEvents.QuestLogAddedEvent.AddNonSerializedListener(this, OnQuestLog);
            CampaignEvents.OnQuestCompletedEvent.AddNonSerializedListener(this, OnQuestCompleted);
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, _ => Rebuild());
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, Daily);
        }

        public override void SyncData(IDataStore dataStore) { }

        // ---------------- which quests ----------------

        private static readonly Dictionary<Type, bool> IsModType = new Dictionary<Type, bool>();

        /// <summary>Is this object one of a mod's quests (a QuestBase from an assembly that is neither the game's nor ours)?</summary>
        public static bool IsModQuest(object o)
        {
            if (!(o is QuestBase)) return false;
            Type t = o.GetType();
            if (IsModType.TryGetValue(t, out bool b)) return b;
            b = ModPlaceRules.IsModAssembly(t.Assembly.GetName().Name);
            IsModType[t] = b;
            return b;
        }

        /// <summary>The quest listeners VisitMissionEvents replays besides its four native ones: a mod's quest that is still going.</summary>
        public static bool AllowsListener(object owner) =>
            On && BattleSettings.ModQuestScenes && owner is QuestBase q && q.IsOngoing && IsModQuest(owner);

        // ---------------- a quest begins, changes, ends ----------------

        private void OnQuestStarted(QuestBase quest)
        {
            try
            {
                if (!On || !IsModQuest(quest)) return;
                Started++;
                Track(quest, true);
            }
            catch (Exception e) { Log.Info($"mod places: a quest start failed: {e.GetType().Name}: {e.Message}"); }
        }

        private void OnQuestLog(QuestBase quest, bool hide)
        {
            try
            {
                // (the places a quest names change as it goes: a new target, a party it hunts)
                if (On && quest != null && _live.ContainsKey(quest.StringId)) Track(quest, false);
            }
            catch (Exception e) { Log.Info($"mod places: a quest log failed: {e.GetType().Name}: {e.Message}"); }
        }

        private void OnQuestCompleted(QuestBase quest, QuestBase.QuestCompleteDetails detail)
        {
            try
            {
                if (!On || quest == null || !_live.TryGetValue(quest.StringId, out ModHappening h)) return;
                _live.Remove(quest.StringId);
                Ended++;
                RebuildMarkers();
                bool success = detail == QuestBase.QuestCompleteDetails.Success;
                int where = ModPlaceRules.NewsPlace(h.Places);
                Settlement at = where >= 0 ? Settlement.Find(ModPlaceRules.SettlementOf(h.Places[where])) : null;
                string text = ModPlaceRules.QuestDoneNews(h.Title, h.GiverName, at?.Name?.ToString(), success);
                if (text.Length > 0 && at != null && (success || detail == QuestBase.QuestCompleteDetails.Fail)) AddFact(text, at);
                Log.Info($"mod places: {h.Source}'s quest \"{h.Title}\" ended ({detail}); {_live.Count} still going");
            }
            catch (Exception e) { Log.Info($"mod places: a quest end failed: {e.GetType().Name}: {e.Message}"); }
        }

        private void Daily()
        {
            if (!On) return;
            // a quest that ended without the event (a mod finalised it itself, a save edit): its markers go
            var gone = _live.Keys.Where(id => { QuestBase q = Campaign.Current?.QuestManager?.Quests?.FirstOrDefault(x => x.StringId == id); return q == null || q.IsFinalized; }).ToList();
            foreach (string id in gone) { _live.Remove(id); Ended++; }
            if (gone.Count > 0) RebuildMarkers();
        }

        /// <summary>A loaded game: the mod quests still going are known again (their markers; no new news: the facts were saved).</summary>
        private void Rebuild()
        {
            if (!On || Campaign.Current?.QuestManager == null) return;
            _live.Clear();
            foreach (QuestBase q in Campaign.Current.QuestManager.Quests.ToList())
            {
                if (q == null || !q.IsOngoing || !IsModQuest(q)) continue;
                _told.TryTake(q.StringId, CampaignTime.Now.ToDays);   // (told of in the save already)
                Track(q, false);
            }
            if (_live.Count > 0) Log.Info($"mod places: {_live.Count} mod quests going: {string.Join(", ", _live.Values.Select(h => h.Source + ": " + h.Title).Take(6))}");
        }

        // ---------------- the places a quest names ----------------

        private void Track(QuestBase quest, bool fresh)
        {
            var h = new ModHappening
            {
                QuestId = quest.StringId,
                Title = quest.Title?.ToString() ?? "",
                Source = ModPlaceRules.ModName(quest.GetType().Assembly.GetName().Name),
                StartedHours = CampaignTime.Now.ToHours,
            };
            Hero giver = quest.QuestGiver;
            if (giver != null) { h.GiverId = giver.StringId; h.GiverName = giver.Name?.ToString(); AddNamed(h.Places, giver, true); }
            try
            {
                foreach (ITrackableCampaignObject o in Campaign.Current.QuestManager.GetAllTrackedObjectsOfAQuest(quest)) AddNamed(h.Places, o, false);
            }
            catch (Exception) { }
            foreach (object o in FieldObjects(quest)) AddNamed(h.Places, o, false);
            _live[quest.StringId] = h;
            RebuildMarkers();
            if (!fresh) return;
            int p = ModPlaceRules.NewsPlace(h.Places);
            Log.Info($"mod places: {h.Source}'s quest \"{h.Title}\" names {h.Places.Count} places ({string.Join(", ", h.Places.Select(n => n.Kind + " " + n.Name).Take(5))}); news at {(p >= 0 ? h.Places[p].SettlementName ?? h.Places[p].Name : "nowhere")}");
            if (p < 0) { Skipped++; return; }
            Settlement at = Settlement.Find(ModPlaceRules.SettlementOf(h.Places[p]));
            string text = ModPlaceRules.QuestNews(h.Title, h.GiverName, at?.Name?.ToString());
            if (text.Length == 0 || at == null) { Skipped++; return; }
            if (!_told.TryTake(quest.StringId, CampaignTime.Now.ToDays)) { Skipped++; return; }
            h.FactId = AddFact(text, at);
        }

        /// <summary>A Knowledge fact at the settlement: held there and by those in sight, carried by couriers and travellers, told at the inn and by
        /// anyone asked "What news?". Never a duplicate of a line already held (a loaded game).</summary>
        private static int AddFact(string text, Settlement at)
        {
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (k == null || at == null || !KnowledgeBehavior.Active) return -1;
            if (k.Facts.Any(f => f.Kind == FactKind.Other && f.Text == text)) return -1;
            Vec2 pos = at.Position.ToVec2();
            Fact f2 = k.Add(new Fact { Kind = FactKind.Other, Importance = Importance.Local, Truth = Truth.True, Text = text, Settlement = at.StringId, X = pos.x, Y = pos.y });
            Told++;
            LastTold = text;
            Log.Info($"mod places: told at {at.Name}: {text}");
            return f2?.Id ?? -1;
        }

        private static void AddNamed(List<ModPlaceRules.Named> into, object o, bool giver)
        {
            switch (o)
            {
                case Settlement s when s.IsTown || s.IsCastle || s.IsVillage:
                {
                    Vec2 p = s.Position.ToVec2();
                    ModPlaceRules.AddOnce(into, new ModPlaceRules.Named(ModPlaceRules.Kind.Settlement, s.StringId, s.Name?.ToString(), p.x, p.y, s.StringId, s.Name?.ToString(), giver));
                    break;
                }
                case Hero h when h.IsAlive:
                {
                    Settlement s = h.CurrentSettlement ?? h.PartyBelongedTo?.CurrentSettlement ?? h.StayingInSettlement;
                    Vec2 p = s != null ? s.Position.ToVec2() : h.PartyBelongedTo != null ? h.PartyBelongedTo.Position.ToVec2() : (h.HomeSettlement?.Position.ToVec2() ?? Vec2.Zero);
                    ModPlaceRules.AddOnce(into, new ModPlaceRules.Named(ModPlaceRules.Kind.Hero, h.StringId, h.Name?.ToString(), p.x, p.y, s?.StringId, s?.Name?.ToString(), giver));
                    break;
                }
                case MobileParty mp when mp.IsActive:
                {
                    Settlement s = mp.CurrentSettlement ?? mp.LastVisitedSettlement;
                    Vec2 p = mp.Position.ToVec2();
                    ModPlaceRules.AddOnce(into, new ModPlaceRules.Named(ModPlaceRules.Kind.Party, mp.StringId, mp.Name?.ToString(), p.x, p.y, mp.CurrentSettlement?.StringId, mp.CurrentSettlement?.Name?.ToString(), false));
                    break;
                }
            }
        }

        // ---------------- the objects a quest holds in its fields (by game type, never by the mod's) ----------------

        private static readonly Dictionary<Type, FieldInfo[]> FieldCache = new Dictionary<Type, FieldInfo[]>();

        private static FieldInfo[] FieldsOf(Type t)
        {
            if (FieldCache.TryGetValue(t, out FieldInfo[] f)) return f;
            var list = new List<FieldInfo>();
            for (Type c = t; c != null && c != typeof(QuestBase) && c != typeof(object); c = c.BaseType)
                foreach (FieldInfo fi in c.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    Type ft = fi.FieldType;
                    if (ft == typeof(Settlement) || ft == typeof(Hero) || ft == typeof(MobileParty)) list.Add(fi);
                }
            return FieldCache[t] = list.ToArray();
        }

        private static IEnumerable<object> FieldObjects(QuestBase quest)
        {
            foreach (FieldInfo fi in FieldsOf(quest.GetType()))
            {
                object v = null;
                try { v = fi.GetValue(quest); } catch (Exception) { }
                if (v != null) yield return v;
            }
        }

        private void RebuildMarkers()
        {
            var list = new List<ModPlaceRules.Marker>();
            foreach (ModHappening h in _live.Values) list.AddRange(ModPlaceRules.Markers(h.QuestId, h.Title, h.Source, h.Places));
            _markers = list;
            try { Changed?.Invoke(); } catch (Exception e) { Log.Info("mod places: a marker listener threw: " + e.Message); }
        }

        /// <summary>The settlement's live mod happenings, for whoever speaks of the place (tests, the minimap).</summary>
        public static IEnumerable<ModHappening> At(string settlementId) =>
            Instance == null ? Enumerable.Empty<ModHappening>() : Instance._live.Values.Where(h => h.Places.Any(p => ModPlaceRules.SettlementOf(p) == settlementId));

        /// <summary>For the inquiry bridge (workstream 2): a popup or message a mod showed names a settlement, so the place holds that as news.</summary>
        public static bool NoteText(string source, string text)
        {
            try
            {
                if (!On || Instance == null || string.IsNullOrWhiteSpace(text)) return false;
                Settlement named = Settlement.All.Where(s => (s.IsTown || s.IsVillage || s.IsCastle) && s.Name != null).OrderByDescending(s => s.Name.ToString().Length)
                                           .FirstOrDefault(s => text.IndexOf(s.Name.ToString(), StringComparison.Ordinal) >= 0);
                if (named == null) return false;
                string line = ModPlaceRules.QuestNews(text.Length > 150 ? text.Substring(0, 150) : text, null, named.Name.ToString());
                if (line.Length == 0 || !Instance._told.TryTake("text:" + (source ?? "") + ":" + line, CampaignTime.Now.ToDays)) return false;
                return AddFact(line, named) >= 0;
            }
            catch (Exception) { return false; }
        }
    }
}
