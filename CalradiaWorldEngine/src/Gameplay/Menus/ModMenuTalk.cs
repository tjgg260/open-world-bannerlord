using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.Menus
{
    /// <summary>
    /// Other mods' visit-menu options as talk (mod compatibility workstream 2, switch mod_menus_as_talk; tools/design/MOD_MENUS_AS_TALK.md;
    /// rules in <see cref="ModMenuTalkRules"/>). The world never shows the town, castle and village menus, but they stay open (hidden) while
    /// the player is in a settlement, so their options' code still has its context. A person of the right kind (merchant, notable,
    /// innkeeper, lord, door guard) offers "I have other business with you."; behind it, one line per option of the table that is loaded and
    /// available now. The option's own condition is asked (GameMenuOption.GetConditionsHold against the hidden visit menu), its own text is
    /// the line unless the table words it, and when the talk has ended its own code runs as a click would (GameMenuOption.RunConsequence, or
    /// NativeMenuOption.Run in its own menu). An option that leads to its mod's own menu opens that menu over the world (OpenWorldMenuView
    /// shows every menu but the three visit menus): the native menu, briefly, as the fallback. A row marked how=menu opens its menu instead
    /// of running the option, for options whose code needs its menu. Without the table's mods nothing is offered.
    /// </summary>
    public sealed class ModMenuTalk : CampaignBehaviorBase
    {
        public const string TablePath = "ModuleData/ModMenuTalk/mod_menu_talk.tsv";
        private static readonly string[] Hubs = { "hero_main_options", "town_or_village_player", "tavernkeeper_talk", "cwe_door_guard_talk" };

        private static ModMenuTalkRules.Table _table;
        private static readonly Dictionary<ModMenuTalkRules.Row, GameMenuOption> Options = new Dictionary<ModMenuTalkRules.Row, GameMenuOption>();
        private static readonly HashSet<ModMenuTalkRules.Row> Missing = new HashSet<ModMenuTalkRules.Row>();
        private static readonly HashSet<string> ThrewOnce = new HashSet<string>();
        private static List<ModMenuTalkRules.Row> _offers = new List<ModMenuTalkRules.Row>();
        private static List<string> _kinds = new List<string>();
        private static string _hub, _answer;
        private static ModMenuTalkRules.Row _picked;

        /// <summary>For tests and the log.</summary>
        public static int Offered, Ran, OpenedMenus, Refused;
        public static string Last = "";

        /// <summary>
        /// The one call to R-163 B1's "pass time" verb (branch claude/r-163-time): sleep, camp or wait for this many hours with a fade, the campaign
        /// clock moving as the map's fast-forward did. The time lane sets it at session start (it is a stub until then: null). Arguments: hours,
        /// and why (the row's mod and option, for the log). Returns false when time cannot pass now. A row with how=time is offered only while
        /// this is set, so a mod's wait is never lost nor run as a menu.
        /// </summary>
        public static Func<int, string, bool> PassTime;
        /// <summary>For tests and the log: how many times a wait became "pass time".</summary>
        public static int PassedTime;
        public static ModMenuTalkRules.Table Table => _table;

        public override void RegisterEvents() => CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, AddDialogs);
        public override void SyncData(IDataStore dataStore) { }

        /// <summary>A compat module's own person: rows naming this kind ("mod_" + a name, ModMenuTalkRules.IsModKind) are offered by whoever the
        /// test accepts (the conversation's hero, or null, and its character). Call at session start; a second call for a kind replaces it.</summary>
        public static void RegisterKind(string kind, Func<Hero, CharacterObject, bool> test)
        {
            if (!ModMenuTalkRules.IsModKind(kind) || test == null) { Log.Info($"mod menus as talk: kind '{kind}' not registered (needs mod_ and a test)"); return; }
            ModKinds[kind] = test;
        }

        private static readonly Dictionary<string, Func<Hero, CharacterObject, bool>> ModKinds = new Dictionary<string, Func<Hero, CharacterObject, bool>>();

        /// <summary>Every table in ModuleData/ModMenuTalk: ours (mod_menu_talk.tsv) first, then any other a compat module ships (one writer per
        /// file), in name order. A row a later file repeats (the same mod, menu and option) is left out.</summary>
        private static void Load()
        {
            Options.Clear();
            Missing.Clear();
            _table = new ModMenuTalkRules.Table();
            string main = Path.Combine(ModulePaths.Own, TablePath.Replace('/', Path.DirectorySeparatorChar));
            string dir = Path.GetDirectoryName(main);
            var files = new List<string>();
            try
            {
                if (File.Exists(main)) files.Add(main);
                if (Directory.Exists(dir))
                    files.AddRange(Directory.GetFiles(dir, "*.tsv").Where(f => !string.Equals(f, main, StringComparison.OrdinalIgnoreCase)).OrderBy(f => f, StringComparer.OrdinalIgnoreCase));
            }
            catch (Exception e) { _table.Problems.Add(e.GetType().Name + ": " + e.Message); }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string f in files)
            {
                try
                {
                    ModMenuTalkRules.Table t = ModMenuTalkRules.Parse(File.ReadAllText(f));
                    foreach (string p in t.Problems) _table.Problems.Add(Path.GetFileName(f) + ": " + p);
                    foreach (ModMenuTalkRules.Row r in t.Rows)
                    {
                        if (seen.Add(r.ToString())) _table.Rows.Add(r);
                        else _table.Problems.Add($"{Path.GetFileName(f)}: {r} is in an earlier table");
                    }
                }
                catch (Exception e) { _table.Problems.Add(Path.GetFileName(f) + ": " + e.GetType().Name + ": " + e.Message); }
            }
            Log.Info($"mod menus as talk: {_table.Rows.Count} options from {files.Count} tables in {dir}" +
                     (_table.Problems.Count > 0 ? $"; {_table.Problems.Count} rows left out: {string.Join(" | ", _table.Problems.Take(8))}" : ""));
        }

        private static void AddDialogs(CampaignGameStarter st)
        {
            Load();
            foreach (string token in Hubs)
            {
                string t = token;
                st.AddPlayerLine("cwe_mmt_hub_" + t, t, "cwe_mmt_open", "{=cwe_mmt_hub}I have other business with you.", () => HubCondition(t), () => _hub = t, 96);
            }
            st.AddDialogLine("cwe_mmt_open_line", "cwe_mmt_open", "cwe_mmt_options", "{=cwe_mmt_open}Go on.", null, null);
            for (int i = 0; i < ModMenuTalkRules.MaxOffered; i++)
            {
                int slot = i;
                st.AddPlayerLine("cwe_mmt_opt_" + slot, "cwe_mmt_options", "cwe_mmt_answer", "{=!}{CWE_MMT_" + slot + "}", () => slot < _offers.Count, () => Pick(slot), 100 - slot);
            }
            st.AddPlayerLine("cwe_mmt_never", "cwe_mmt_options", "cwe_mmt_back", "{=D33fIGQe}Never mind.", null, null, 1);
            st.AddDialogLine("cwe_mmt_answer_line", "cwe_mmt_answer", "close_window", "{=!}{CWE_MMT_ANSWER}",
                () => { MBTextManager.SetTextVariable("CWE_MMT_ANSWER", _answer ?? ""); return true; }, AfterTalk);
            foreach (string token in Hubs)
            {
                string t = token;
                st.AddDialogLine("cwe_mmt_back_" + t, "cwe_mmt_back", t, "{=cwe_ask_back}Anything else?", () => _hub == t, null);
            }
            st.AddDialogLine("cwe_mmt_back_any", "cwe_mmt_back", "close_window", "{=cwe_ask_bye}Fare you well.", null, null, 1);
        }

        /// <summary>The hub line shows when this person, of this hub, offers at least one option now; the offers fill the slots.</summary>
        private static bool HubCondition(string token)
        {
            _offers.Clear();
            if (!BattleSettings.ModMenusAsTalk || _table == null || _table.Rows.Count == 0) return false;
            MenuContext ctx = Campaign.Current?.CurrentMenuContext;
            if (ctx?.GameMenu == null) return false;   // a menu is the context the options' code expects: in a visit it is the hidden visit menu
            bool inVisit = Settlement.CurrentSettlement != null;
            Hero h = Hero.OneToOneConversationHero;
            CharacterObject c = CharacterObject.OneToOneConversationCharacter;
            if (c == null || c.IsPlayerCharacter || h == Hero.MainHero) return false;
            bool fits = token == "hero_main_options" ? h != null :
                        token == "tavernkeeper_talk" ? c.Occupation == Occupation.Tavernkeeper :
                        token == "cwe_door_guard_talk" ? h == null :
                        h == null && c.Occupation != Occupation.Tavernkeeper;
            if (!fits) return false;
            bool companion = h != null && h.IsPlayerCompanion;
            bool family = h != null && h != Hero.MainHero && h.Clan != null && h.Clan == Clan.PlayerClan;
            _kinds = ModMenuTalkRules.KindsOf(c.Occupation.ToString(), h != null, h?.IsNotable == true, h?.IsLord == true, companion, family);
            if (token == "cwe_door_guard_talk" && !_kinds.Contains(ModMenuTalkRules.Kinds.Guard)) _kinds.Add(ModMenuTalkRules.Kinds.Guard);
            foreach (KeyValuePair<string, Func<Hero, CharacterObject, bool>> mk in ModKinds)
            {
                bool its;
                try { its = mk.Value(h, c); }
                catch (Exception e) { its = false; if (ThrewOnce.Add("kind:" + mk.Key)) Log.Info($"mod menus as talk: kind {mk.Key}'s test threw {e.GetType().Name}: {e.Message}"); }
                if (its) _kinds.Add(mk.Key);
            }
            // a visit row needs a visit (the hidden menu is its context); a mod's own-menu row needs its switch, and a how=time row the time verb
            _offers = ModMenuTalkRules.Offer(_table.Rows, _kinds, r => OptionOf(r) != null,
                r => (inVisit || r.Kind != ModMenuTalkRules.RowKinds.Visit) && Available(r, ctx),
                BattleSettings.ModOwnMenusAsTalk, PassTime != null);
            for (int i = 0; i < _offers.Count; i++)
            {
                ModMenuTalkRules.Row r = _offers[i];
                TextObject line = !string.IsNullOrEmpty(r.Line) ? new TextObject(r.Line) : OptionOf(r).Text;
                MBTextManager.SetTextVariable("CWE_MMT_" + i, line);
            }
            if (_offers.Count > 0) Offered++;
            return _offers.Count > 0;
        }

        /// <summary>The option of a row in this game, or null when its menu or option is not here (its mod not loaded).</summary>
        private static GameMenuOption OptionOf(ModMenuTalkRules.Row r)
        {
            if (Options.TryGetValue(r, out GameMenuOption o)) return o;
            if (Missing.Contains(r)) return null;
            o = Campaign.Current?.GameMenuManager?.GetGameMenu(r.Menu)?.MenuOptions?.FirstOrDefault(x => x.IdString == r.Option);
            if (o == null) { Missing.Add(r); return null; }
            Options[r] = o;
            return o;
        }

        /// <summary>The option's own condition, asked against the hidden visit menu, and enabled. A condition that throws is not available.</summary>
        private static bool Available(ModMenuTalkRules.Row r, MenuContext ctx)
        {
            GameMenuOption o = OptionOf(r);
            if (o == null) return false;
            try { return o.GetConditionsHold(Game.Current, ctx) && o.IsEnabled; }
            catch (Exception e)
            {
                if (ThrewOnce.Add(r.ToString())) Log.Info($"mod menus as talk: {r} condition threw {e.GetType().Name}: {e.Message} (not offered)");
                return false;
            }
        }

        private static void Pick(int slot)
        {
            _picked = slot < _offers.Count ? _offers[slot] : null;
            _answer = _picked == null ? "" : ModMenuTalkRules.AnswerFor(_picked, _kinds, (Hero.OneToOneConversationHero?.StringId ?? "").GetHashCode() ^ slot);
        }

        /// <summary>The option runs once the talk has ended (its code may open a screen or a menu), never inside the conversation.</summary>
        private static void AfterTalk()
        {
            ModMenuTalkRules.Row r = _picked;
            _picked = null;
            if (r == null) return;
            Campaign.Current.ConversationManager.ConversationEndOneShot += () =>
            {
                try { Run(r); }
                catch (Exception e) { Refused++; Last = $"{r} threw {e.GetType().Name}"; Log.Info($"mod menus as talk: {r} threw: {e}"); }
            };
        }

        private static void Run(ModMenuTalkRules.Row r)
        {
            MenuContext ctx = Campaign.Current?.CurrentMenuContext;
            GameMenuOption o = OptionOf(r);
            if (ctx?.GameMenu == null || o == null) { Refused++; Last = $"{r}: no menu context or option"; Log.Info("mod menus as talk: " + Last); return; }
            string before = ctx.GameMenu.StringId;
            if (r.How == ModMenuTalkRules.Hows.Time)
            {
                // the option only led to a wait: its code does not run; the player passes the time in the world instead
                Func<int, string, bool> pass = PassTime;
                bool ok = false;
                if (pass != null) ok = pass(r.Hours, r.ToString());
                if (!ok) { Refused++; Last = $"{r}: time could not pass"; Log.Info("mod menus as talk: " + Last); return; }
                PassedTime++;
                Last = $"{r}: passed {r.Hours} h";
                Log.Info("mod menus as talk: " + Last);
                return;
            }
            if (r.How == ModMenuTalkRules.Hows.Menu)
            {
                GameMenu.SwitchToMenu(r.Menu);   // shown over the world (not a visit menu): the player picks the option there
                OpenedMenus++;
                Last = $"{r}: opened {r.Menu} for the player";
            }
            else if (before == r.Menu)
            {
                if (!NativeMenuOption.Run(ctx, r.Option, out string why)) { Refused++; Last = $"{r}: {why}"; Log.Info("mod menus as talk: " + Last); return; }
                Ran++;
                Last = $"{r}: ran in {before}";
            }
            else
            {
                if (!(o.GetConditionsHold(Game.Current, ctx) && o.IsEnabled)) { Refused++; Last = $"{r}: no longer available"; Log.Info("mod menus as talk: " + Last); return; }
                o.RunConsequence(ctx);
                Ran++;
                Last = $"{r}: ran from {before}";
            }
            string after = Campaign.Current?.CurrentMenuContext?.GameMenu?.StringId;
            if (after != null && after != before && Array.IndexOf(ModMenuTalkRules.VisitMenus, after) < 0)
            {
                if (r.How != ModMenuTalkRules.Hows.Menu) OpenedMenus++;
                Last += $"; its menu {after} is shown over the world";
            }
            Log.Info("mod menus as talk: " + Last);
        }
    }
}
