using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Logic;
using CalradiaWorldEngine.Gameplay.Menus;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Siege;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using CampaignSettlement = TaleWorlds.CampaignSystem.Settlements.Settlement;

namespace CalradiaWorldEngine.Gameplay.Sieges
{
    /// <summary>
    /// R-146 Phase 2, sieges by word (switch siege_by_dialogue; rules and lines: SiegeWordRules). The player's siege menus live
    /// on unseen (<see cref="HidesMenu"/>, read by OpenWorldMenus through SettlementPresence.IsHiddenVisitMenu), and the
    /// player's captain -- the first companion walking with the host, else the first of its men -- speaks for them:
    /// <list type="bullet">
    /// <item>near an enemy town or castle that has shut its gates (the alarm, Phase 1) he rides up: "Do we make camp, my
    /// lord?" -- "Make camp. We besiege X." opens the settlement's outside menu unseen (EncounterManager, as the map does)
    /// and runs its own "town_besiege" (NativeMenuOption.Run: native's condition, then its consequence);</item>
    /// <item>while a siege menu waits on the player, he brings the decision (SiegeWordRules.Asks) and the lines run native's
    /// options; the player can also talk to him at any time;</item>
    /// <item>"what shall the men build?": the attacker side's strategy (SetSiegeStrategy), so native builds the engines
    /// (D151: the open-world player siege built none).</item>
    /// </list>
    /// With the switch off native's menus show over the world as before.
    /// </summary>
    public class SiegeByWord : MissionLogic
    {
        public static SiegeByWord Instance => Mission.Current?.GetMissionBehavior<SiegeByWord>();
        public static bool On => BattleSettings.SiegeByDialogue;

        private const float TickEvery = 0.5f, WalkUpSeconds = 25f, TalkMetres = 6f, TalkLateMetres = 30f;

        private float _t, _timer;
        private Agent _captain;
        private CampaignSettlement _target;
        private string _bringing;            // the hidden menu (or "offer") the captain is coming to talk about
        private float _bringingSince;
        private string _waitingMenu;
        private float _waitingSince;
        private readonly Dictionary<string, float> _askedAt = new Dictionary<string, float>();
        private readonly Dictionary<string, double> _saidNo = new Dictionary<string, double>();
        private SiegeWordRules.Line _pending;
        private CampaignSettlement _termsFrom;
        private Action _acceptTerms;
        private int _besiegeStep;
        private CampaignSettlement _besieging;

        /// <summary>Counters and the last outcome (tests, logs).</summary>
        public int Offers { get; private set; }
        public int Brought { get; private set; }
        public int Talks { get; private set; }
        public readonly List<string> Ran = new List<string>();
        public string LastWhy { get; private set; } = "";
        public Agent Captain => _captain;
        public string Opening { get; private set; }

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        /// <summary>SiegeSurrender: a starving garrison's terms (its keys for its men's lives); the captain brings the herald's
        /// words. (A herald walking out under a white cloth is Phase 3's daily parley.)</summary>
        public void OfferTerms(CampaignSettlement s, Action accept)
        {
            _termsFrom = s;
            _acceptTerms = accept;
            Log.Info($"siege by word: {s.Name}'s herald offers terms; the captain will bring them");
        }

        public bool TermsWaiting => _termsFrom != null;

        public void TermsAnswered(bool accept)
        {
            Action a = _acceptTerms;
            CampaignSettlement s = _termsFrom;
            _termsFrom = null;
            _acceptTerms = null;
            Opening = null;
            Log.Info($"siege by word: terms from {s?.Name} {(accept ? "accepted" : "refused")}");
            if (accept && a != null) _acceptAfterTalk = a;
        }

        private Action _acceptAfterTalk;

        /// <summary>OpenWorldMenus (via SettlementPresence.IsHiddenVisitMenu): a siege menu the player answers by word.</summary>
        public static bool HidesMenu(MenuContext menu)
        {
            string id = menu?.GameMenu?.StringId;
            if (!On || id == null) return false;
            if (SiegeWordRules.HiddenMenus.Contains(id)) return true;
            SiegeByWord w = Instance;
            return w != null && w._besieging != null && Array.IndexOf(SiegeWordRules.OutsideMenus, id) >= 0;
        }

        private static string CurrentMenu => Campaign.Current?.CurrentMenuContext?.GameMenu?.StringId;

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (!On || Campaign.Current == null || OpenWorldCampaignContext.Current == null || (_timer -= dt) > 0f) return;
            _timer = TickEvery;
            try { Tick(); }
            catch (Exception e) { LastWhy = $"tick failed: {e.GetType().Name}: {e.Message}"; Log.Info("siege by word: " + LastWhy + "\n" + e.StackTrace); }
        }

        private void Tick()
        {
            bool talking = Campaign.Current.ConversationManager.IsConversationInProgress;
            if (!talking && _besieging != null) { Besiege(); return; }
            if (!talking && _pending != null) { SiegeWordRules.Line l = _pending; _pending = null; Run(l); return; }
            if (!talking && _acceptAfterTalk != null) { Action a = _acceptAfterTalk; _acceptAfterTalk = null; a(); Ran.Add("cwe_sw_terms_yes"); return; }
            Agent me = Mission.MainAgent;
            if (me == null || !me.IsActive()) return;
            bool busy = talking || OpenWorldCampaignContext.InPlayerFight;
            _captain = CaptainNow();
            string menu = CurrentMenu;
            if (menu != _waitingMenu) { _waitingMenu = menu; _waitingSince = _t; }
            if (_bringing != null) { WalkUp(me, busy); return; }
            if (busy || _captain == null) return;
            if (_termsFrom != null && (!_askedAt.TryGetValue("terms", out float tat) || _t - tat >= SiegeWordRules.AskAgainSeconds)) { Bring("terms"); return; }
            if (menu != null && SiegeWordRules.HiddenMenus.Contains(menu))
            {
                float since = _askedAt.TryGetValue(menu, out float at) ? _t - at : float.MaxValue;
                if (SiegeWordRules.BringDecision(menu, _t - _waitingSince, since, false)) Bring(menu);
                return;
            }
            _target = EnemyGateNear(me.Position.AsVec2, out float metres, out bool alarmed);
            if (_target == null || menu != null) return;
            double since0 = _saidNo.TryGetValue(_target.StringId, out double h) ? CampaignTime.Now.ToHours - h : double.MaxValue;
            if (SiegeWordRules.OfferSiege(metres, true, alarmed, _target.IsUnderSiege || PlayerSiege.PlayerSiegeEvent != null, since0, false))
            {
                Offers++;
                Bring("offer");
            }
        }

        // ---- the captain

        /// <summary>The first companion walking with the player's host, else the first of its men.</summary>
        private Agent CaptainNow()
        {
            if (_captain != null && _captain.IsActive()) return _captain;
            Party.PartyPresence pp = Party.PartyPresence.Instance;
            if (pp == null) return null;
            Agent first = null;
            foreach (Agent a in pp.PlayerMen)
            {
                if (a == null || !a.IsActive() || a == Mission.MainAgent) continue;
                if ((a.Character as CharacterObject)?.IsHero == true) return a;
                if (first == null) first = a;
            }
            return first;
        }

        private void Bring(string what)
        {
            _bringing = what;
            _bringingSince = _t;
            if (what != "offer") _askedAt[what] = _t;
            Brought++;
            Log.Info($"siege by word: {_captain?.Name} comes to talk ({what})");
        }

        private void WalkUp(Agent me, bool busy)
        {
            if (busy || _captain == null || !_captain.IsActive()) { _bringing = null; return; }
            float d = (_captain.Position - me.Position).Length;
            bool late = _t - _bringingSince > WalkUpSeconds;
            if (d <= TalkMetres || (late && d <= TalkLateMetres))
            {
                string what = _bringing;
                _bringing = null;
                _captain.DisableScriptedMovement();
                Opening = what == "offer"
                    ? $"{_target?.Name} has shut its gates against us, my lord. Do we make camp?"
                    : what == "terms" && _termsFrom != null
                    ? $"A herald from the walls, my lord. {_termsFrom.Name} will open its gates if the garrison may march out with their lives."
                    : (SiegeWordRules.Asks.TryGetValue(what, out string q) ? q : "My lord?").Replace("{CWE_SW_TOWN}", TownName());
                if (Conversation.OpenWorldConversations.Instance?.StartTalk(_captain) == true) Talks++;
                else Opening = null;
                return;
            }
            if (late && d > TalkLateMetres) { _bringing = null; return; }   // (too far to come: asked again later)
            Vec3 to = me.Position + (_captain.Position - me.Position).NormalizedCopy() * 3f;
            var wp = new TaleWorlds.Engine.WorldPosition(Mission.Scene, to);
            _captain.SetScriptedPosition(ref wp, false);
        }

        /// <summary>The enemy town or castle whose gate is nearest the player (within twice the offer distance), how far, and
        /// whether it is alarmed (Phase 1's alarm, or its gates shut).</summary>
        private CampaignSettlement EnemyGateNear(Vec2 at, out float metres, out bool alarmed)
        {
            metres = -1f;
            alarmed = false;
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            IFaction mine = MobileParty.MainParty?.MapFaction;
            if (loader == null || mine == null) return null;
            CampaignSettlement best = null;
            float bestD = SiegeWordRules.OfferMetres * 2f;
            foreach ((string id, string kind, Vec2 centre, bool assembled) in loader.LiveSettlements)
            {
                if (!assembled || (centre - at).Length > 2500f) continue;
                CampaignSettlement s = CampaignSettlement.Find(id);
                if (s == null || !s.IsFortification || s.MapFaction == null || !FactionManager.IsAtWarAgainstFaction(mine, s.MapFaction)) continue;
                float d = (centre - at).Length;
                foreach (Vec3 g in loader.GatePositions(id)) d = Math.Min(d, (g.AsVec2 - at).Length);
                if (d >= bestD) continue;
                bestD = d;
                best = s;
                alarmed = SiegeAlarm.Instance?.StateOf(id) == SiegeAlarmRules.State.Alarm || !loader.GatesOpen(id);
            }
            if (best != null) metres = bestD;
            return best;
        }

        private string TownName() => (_target ?? PlayerSiege.BesiegedSettlement)?.Name?.ToString() ?? "the town";

        // ---- what can be said (the dialogue's conditions)

        /// <summary>Whether this conversation is the captain's (his opening, or the player talking to him) and something can be said.</summary>
        public bool CaptainTalk()
        {
            Agent partner = Campaign.Current.ConversationManager.OneToOneConversationAgent as Agent;
            if (!On || partner == null || partner != _captain) return false;
            if (Opening == null) Opening = _termsFrom != null ? $"A herald came from the walls, my lord. {_termsFrom.Name} will open its gates if the garrison may march out with their lives." : "My lord?";
            MBTextManager.SetTextVariable("CWE_SW_ASK", Opening);
            MBTextManager.SetTextVariable("CWE_SW_TOWN", TownName());
            return TermsWaiting || SiegeWordRules.Lines.Any(CanSay);
        }

        public bool CanSay(SiegeWordRules.Line l)
        {
            if (!On) return false;
            MBTextManager.SetTextVariable("CWE_SW_TOWN", TownName());
            string menu = CurrentMenu;
            if (!SiegeWordRules.Fits(l, menu)) return false;
            switch (l.Kind)
            {
                case SiegeWordRules.Kind.Besiege:
                    return _target != null && !_target.IsUnderSiege && PlayerSiege.PlayerSiegeEvent == null && MobileParty.MainParty != null &&
                           !MobileParty.MainParty.IsCurrentlyAtSea && PartyBase.MainParty.NumberOfHealthyMembers > 0 &&
                           FactionManager.IsAtWarAgainstFaction(Hero.MainHero.MapFaction, _target.MapFaction);
                case SiegeWordRules.Kind.Build:
                    ISiegeEventSide side = AttackerSide();
                    return side != null && side.SiegeStrategy?.StringId != StrategyOf(l)?.StringId;
                default:
                    MenuContext m = Campaign.Current.CurrentMenuContext;
                    string opt = SiegeWordRules.OptionIn(l, o => NativeMenuOption.IndexOf(m, o) >= 0);
                    return opt != null && NativeMenuOption.Available(m, opt);
            }
        }

        /// <summary>The player said it: a build order now, the rest once the talk is over (menus cannot switch mid-talk).</summary>
        public void Said(SiegeWordRules.Line l)
        {
            Log.Info($"siege by word: the player says \"{l.Text.Replace("{CWE_SW_TOWN}", TownName())}\" ({l.Id})");
            Opening = null;
            if (SiegeWordRules.EndsSiege(l.Id))
            {
                // (Not offered again at once: as after "Not now".)
                CampaignSettlement left = PlayerSiege.BesiegedSettlement ?? _target;
                if (left != null) _saidNo[left.StringId] = CampaignTime.Now.ToHours;
            }
            if (l.Kind == SiegeWordRules.Kind.Build)
            {
                ISiegeEventSide side = AttackerSide();
                SiegeStrategy s = StrategyOf(l);
                if (side != null && s != null)
                {
                    side.SetSiegeStrategy(s);
                    Ran.Add(l.Id);
                    LastWhy = $"strategy {s.StringId}";
                    Log.Info($"siege by word: the camp builds for {s.StringId}");
                }
                return;
            }
            _pending = l;
        }

        public void SaidNo()
        {
            Opening = null;
            if (_target != null && CurrentMenu == null) _saidNo[_target.StringId] = CampaignTime.Now.ToHours;
        }

        private static ISiegeEventSide AttackerSide()
        {
            SiegeEvent e = PlayerSiege.PlayerSiegeEvent;
            if (e == null || MobileParty.MainParty.BesiegerCamp == null) return null;
            if (Campaign.Current.Models.EncounterModel.GetLeaderOfSiegeEvent(e, BattleSideEnum.Attacker) != Hero.MainHero) return null;
            return e.GetSiegeEventSide(BattleSideEnum.Attacker);
        }

        private static SiegeStrategy StrategyOf(SiegeWordRules.Line l)
        {
            switch (l.Strategy)
            {
                case "PrepareAssault": return DefaultSiegeStrategies.PrepareAssault;
                case "BreachWalls": return DefaultSiegeStrategies.BreachWalls;
                case "WearOutDefenders": return DefaultSiegeStrategies.WearOutDefenders;
                case "PreserveStrength": return DefaultSiegeStrategies.PreserveStrength;
                default: return null;
            }
        }

        // ---- doing it

        private void Run(SiegeWordRules.Line l)
        {
            if (l.Kind == SiegeWordRules.Kind.Besiege)
            {
                if (_target == null) { LastWhy = "besiege: no target"; return; }
                _besieging = _target;
                _besiegeStep = 0;
                Besiege();
                return;
            }
            MenuContext m = Campaign.Current.CurrentMenuContext;
            string opt = SiegeWordRules.OptionIn(l, o => NativeMenuOption.IndexOf(m, o) >= 0);
            bool ok = opt != null && NativeMenuOption.Run(m, opt, out string why) ;
            LastWhy = ok ? $"{opt} run in {m?.GameMenu?.StringId}" : $"{l.Option} NOT run in {m?.GameMenu?.StringId ?? "no menu"}";
            if (ok) Ran.Add(l.Id);
            Log.Info("siege by word: " + LastWhy);
        }

        /// <summary>The besiege line, in two ticks: the encounter at the settlement (its outside menu, unseen), then its own
        /// "town_besiege" -- the map's way, so native's conditions and the siege's start are native's.</summary>
        private void Besiege()
        {
            CampaignSettlement s = _besieging;
            if (_besiegeStep == 0)
            {
                _besiegeStep = 1;
                if (CurrentMenu == null) EncounterManager.StartSettlementEncounter(MobileParty.MainParty, s);
                return;
            }
            _besieging = null;
            MenuContext m = Campaign.Current.CurrentMenuContext;
            string id = m?.GameMenu?.StringId;
            bool ok = id != null && Array.IndexOf(SiegeWordRules.OutsideMenus, id) >= 0 && NativeMenuOption.Run(m, "town_besiege", out string why);
            LastWhy = ok ? $"town_besiege run: {s.Name} under siege {s.IsUnderSiege}" : $"town_besiege NOT run (menu {id ?? "none"})";
            if (ok) Ran.Add("cwe_sw_besiege");
            Log.Info("siege by word: " + LastWhy);
            if (!ok && id != null && Array.IndexOf(SiegeWordRules.OutsideMenus, id) >= 0)
            {
                // (Native refused: leave the outside menu as its own Leave does, or it would sit there unseen.)
                NativeMenuOption.Run(m, "town_outside_leave", out _);
            }
        }
    }

    /// <summary>R-146 Phase 2's lines (SiegeWordRules.Lines), on the captain's own token: his opening when he comes to talk,
    /// and "About the siege..." when the player talks to a companion.</summary>
    public class SiegeByWordDialogs : CampaignBehaviorBase
    {
        public override void RegisterEvents() => CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, AddDialogs);

        public override void SyncData(IDataStore dataStore) { }

        private static void AddDialogs(CampaignGameStarter starter)
        {
            starter.AddDialogLine("cwe_sw_open", "start", "cwe_sw_orders", "{=!}{CWE_SW_ASK}", () => SiegeByWord.Instance?.CaptainTalk() == true, null, 300);
            starter.AddPlayerLine("cwe_sw_ask", "hero_main_options", "cwe_sw_ask_r", "{=!}About the siege, captain...",
                                  () => SiegeByWord.Instance?.CaptainTalk() == true, null, 104);
            starter.AddDialogLine("cwe_sw_ask_r", "cwe_sw_ask_r", "cwe_sw_orders", "{=!}My lord?", null, null);
            foreach (SiegeWordRules.Line line in SiegeWordRules.Lines)
            {
                SiegeWordRules.Line l = line;
                starter.AddPlayerLine(l.Id, "cwe_sw_orders", l.Id + "_r", "{=!}" + l.Text, () => SiegeByWord.Instance?.CanSay(l) == true,
                                      () => SiegeByWord.Instance?.Said(l), 110);
                starter.AddDialogLine(l.Id + "_r", l.Id + "_r", "close_window", "{=!}" + l.Reply, null, null);
            }
            starter.AddPlayerLine("cwe_sw_terms_yes", "cwe_sw_orders", "cwe_sw_terms_yes_r", "{=!}Accepted. Let them march out.",
                                  () => SiegeByWord.Instance?.TermsWaiting == true, () => SiegeByWord.Instance?.TermsAnswered(true), 120);
            starter.AddDialogLine("cwe_sw_terms_yes_r", "cwe_sw_terms_yes_r", "close_window", "{=!}I'll tell the herald. The keys will be yours by noon.", null, null);
            starter.AddPlayerLine("cwe_sw_terms_no", "cwe_sw_orders", "cwe_sw_terms_no_r", "{=!}No terms. They can starve.",
                                  () => SiegeByWord.Instance?.TermsWaiting == true, () => SiegeByWord.Instance?.TermsAnswered(false), 119);
            starter.AddDialogLine("cwe_sw_terms_no_r", "cwe_sw_terms_no_r", "close_window", "{=!}He'll carry that back. They won't like it.", null, null);
            starter.AddPlayerLine("cwe_sw_later", "cwe_sw_orders", "cwe_sw_later_r", "{=!}Not now.", null, () => SiegeByWord.Instance?.SaidNo(), 1);
            starter.AddDialogLine("cwe_sw_later_r", "cwe_sw_later_r", "close_window", "{=!}As you say, my lord.", null, null);
        }
    }
}
