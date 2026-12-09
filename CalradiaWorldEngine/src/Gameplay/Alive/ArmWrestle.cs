using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Knowledge;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.MissionViews;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// Arm-wrestling (ALIVE_WORLD.md 4.7, alive_tavern_armwrestle), without new clips: native has no arm-wrestling
    /// animation, so the two sit face to face at the board-game table (the gambler chairs, native sitting actions: the
    /// host is sent aside for the bout), the room gathers round, and the contest is a strength bar. Hold the attack key
    /// (left mouse, right trigger or space) and a power gauge fills; let go while it is in the green for a strong push,
    /// in the amber for a small one, and a push let go too early or too late (or held until it spills over) gives ground.
    /// The patron pulls the balance back all the while, harder for his troop tier and his Athletics, with a surge now
    /// and then. Over the bar's end is a win. A wager (20, 50 or 100) is paid double on a win; the result is news.
    /// </summary>
    public sealed class ArmWrestle : MissionLogic
    {
        public enum Phase { None, Seating, Contest, Over }

        public static ArmWrestle Instance => Mission.Current?.GetMissionBehavior<ArmWrestle>();

        public Phase Now { get; private set; }
        public float Balance { get; private set; } = 0.5f;   // 0 = lost, 1 = won
        public float Charge { get; private set; }
        public bool Holding { get; private set; }
        public string LastResult { get; private set; } = "";
        public int Bouts { get; private set; }
        public Agent Opponent => _patron;
        public bool SweetNow => Charge >= Sweet0 && Charge <= Sweet1;
        public bool GoodNow => Charge >= Good0 && Charge < Sweet0;

        public const float Sweet0 = 0.72f, Sweet1 = 0.95f, Good0 = 0.5f, FillPerSecond = 0.8f, Spill = 1.15f, MaxSeconds = 60f;

        private Agent _patron;
        private int _stake;
        private float _t, _started, _surgeAt, _oppRate, _pushPower, _seatedAt;
        private bool _wasHeld;
        private readonly Random _rnd = new Random();
        private readonly List<Agent> _crowd = new List<Agent>();
        private static Action _after;

        private static bool InTavern => TavernLife.PlayerAtTavern;   // (the tavern's room, or its yard: alive_tavern_yard)

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            try
            {
                if (_after != null && Campaign.Current?.ConversationManager?.IsConversationInProgress != true)
                {
                    Action a = _after;
                    _after = null;
                    a();
                }
                if (Now == Phase.Seating) Seat();
                else if (Now == Phase.Contest) Wrestle(dt);
                else if (Now == Phase.Over && _t >= _release) Release();
            }
            catch (Exception e)
            {
                Log.Info($"arm-wrestle: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                Abort("a fault");
            }
        }

        protected override void OnEndMission() { if (Now != Phase.None) Abort("the mission ended"); }

        // ---------------------------------------------------------------- the bout

        /// <summary>Starts a bout with a patron once the talk has closed (tests call it directly).</summary>
        public bool Begin(Agent patron, int stake)
        {
            TavernLife tl = TavernLife.Instance;
            if (!BattleSettings.AliveTavernArmwrestle || Now != Phase.None || patron == null || tl == null || Agent.Main == null) return false;
            if (!tl.SeatForContest(patron))
            {
                InformationManager.DisplayMessage(new InformationMessage("There is no table free to wrestle at.", Colors.Red));
                return false;
            }
            if (stake > 0) GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, stake, false);
            _patron = patron;
            _stake = stake;
            Balance = 0.5f;
            Charge = 0f;
            _wasHeld = false;
            _seatedAt = _t;
            Now = Phase.Seating;
            Gather();
            Log.Info($"arm-wrestle: {patron.Name} and the player take the table, stake {stake}");
            return true;
        }

        private void Gather()
        {
            Agent me = Agent.Main;
            _crowd.Clear();
            int k = 0;
            foreach (Agent p in TavernExtras.PatronsNear(me, 16f).Where(a => a != _patron).OrderBy(a => (a.Position - me.Position).LengthSquared).Take(5))
            {
                double ang = 2.2 + k++ * 0.55;
                TavernExtras.WalkTo(p, me.Position + new Vec3((float)Math.Cos(ang) * 2.8f, (float)Math.Sin(ang) * 2.8f, 0f), 1.5f);
                _crowd.Add(p);
            }
        }

        private void Seat()
        {
            Agent me = Agent.Main;
            if (_patron == null || !_patron.IsActive() || me == null) { Abort("the patron is gone"); return; }
            bool both = me.CurrentlyUsedGameObject != null && _patron.CurrentlyUsedGameObject != null;
            if (!both && _t - _seatedAt < 4f) return;   // (the sitting-down clips)
            if (!both) { Abort("they would not sit"); return; }
            if (_t - _seatedAt < 2.5f) return;
            Tuning();
            Now = Phase.Contest;
            _started = _t;
            _surgeAt = _t + 3f + (float)_rnd.NextDouble() * 2f;
            InformationManager.DisplayMessage(new InformationMessage("Hold the attack button, let go in the green. Elbows on the table!", Colors.Yellow));
            Log.Info($"arm-wrestle: begins (the patron pulls {_oppRate:F3}/s, your push x{_pushPower:F2})");
        }

        /// <summary>The patron's pull from his troop tier and Athletics; the player's push from his Athletics.</summary>
        private void Tuning()
        {
            CharacterObject c = _patron.Character as CharacterObject;
            int tier = c != null ? Math.Max(1, c.Tier) : 2;
            int athl = c != null ? c.GetSkillValue(DefaultSkills.Athletics) : 30;
            _oppRate = 0.022f + 0.008f * tier + athl / 3000f;
            _pushPower = 1f + Hero.MainHero.GetSkillValue(DefaultSkills.Athletics) / 300f;
        }

        private static bool AttackHeld() =>
            Input.IsKeyDown(InputKey.LeftMouseButton) || Input.IsKeyDown(InputKey.ControllerRTrigger) || Input.IsKeyDown(InputKey.Space);

        private void Wrestle(float dt)
        {
            Agent me = Agent.Main;
            if (_patron == null || !_patron.IsActive() || me == null || !me.IsActive()) { Abort("the patron is gone"); return; }
            if (me.CurrentlyUsedGameObject == null) { Abort("you got up"); return; }
            bool held = AttackHeld();
            Holding = held;
            if (held)
            {
                Charge += dt * FillPerSecond;
                if (Charge > Spill)
                {
                    Balance -= 0.03f;   // the push spills over: ground given
                    Charge = 0f;
                    _wasHeld = false;
                    held = false;
                }
            }
            else if (_wasHeld)
            {
                Push(Charge);
                Charge = 0f;
            }
            _wasHeld = held;
            Balance -= _oppRate * dt;
            if (_t >= _surgeAt)
            {
                Balance -= 0.035f;
                _surgeAt = _t + 3f + (float)_rnd.NextDouble() * 3f;
            }
            Balance = MathF.Clamp(Balance, 0f, 1f);
            if (Balance >= 1f) Finish(true);
            else if (Balance <= 0f) Finish(false);
            else if (_t - _started > MaxSeconds) Finish(Balance >= 0.5f);
        }

        /// <summary>A push let go at this charge (tests call it).</summary>
        public void Push(float charge)
        {
            if (charge >= Sweet0 && charge <= Sweet1) Balance += 0.12f * _pushPower;
            else if (charge >= Good0 && charge < Sweet0) Balance += 0.05f * _pushPower;
            else Balance -= 0.02f;
            Balance = MathF.Clamp(Balance, 0f, 1f);
        }

        private void Finish(bool won)
        {
            Now = Phase.Over;
            Settlement town = TavernLife.TavernTown;
            string who = _patron?.Name.ToString() ?? "a local";
            if (won)
            {
                if (_stake > 0) GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, 2 * _stake, false);
                GainRenownAction.Apply(Hero.MainHero, 1f, false);
                Hero.MainHero.AddSkillXp(DefaultSkills.Athletics, 40f);
                LastResult = $"you put {who}'s hand on the table" + (_stake > 0 ? $" and win {_stake} denars" : "");
            }
            else
            {
                Hero.MainHero.AddSkillXp(DefaultSkills.Athletics, 10f);
                LastResult = $"{who} puts your hand on the table" + (_stake > 0 ? $" and takes your {_stake} denars" : "");
            }
            Bouts++;
            InformationManager.DisplayMessage(new InformationMessage(LastResult, won ? Colors.Green : Colors.Yellow));
            Deed(town, won, who);
            int k = 0;
            foreach (Agent p in _crowd.Where(a => a != null && a.IsActive())) Happenings.PoseAny(p, "act_cheering_low_0" + (1 + k++ % 9), "act_applaud_" + (1 + k % 7));
            Log.Info("arm-wrestle: " + LastResult);
            _release = _t + 3f;
        }

        private float _release;

        private static void Deed(Settlement town, bool won, string who)
        {
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (k == null || !KnowledgeBehavior.Active || town == null) return;
            Vec2 map = town.GatePosition.ToVec2();
            k.Add(new Fact
            {
                Kind = FactKind.Deed, Importance = Importance.Local, Truth = Truth.True,
                Text = won ? $"{RoadsideExtras.Who()} beat {who} at arm-wrestling in the tavern of {town.Name}." : $"{who} beat {RoadsideExtras.Who()} at arm-wrestling in the tavern of {town.Name}.",
                X = map.x, Y = map.y, Settlement = town.StringId,
            });
        }

        private void Release()
        {
            TavernLife.Instance?.ReleaseContest(_patron);
            foreach (Agent p in _crowd.Where(a => a != null && a.IsActive())) { try { p.DisableScriptedMovement(); p.SetMaximumSpeedLimit(-1f, false); p.SetActionChannel(0, ActionIndexCache.act_none, ignorePriority: true); } catch (Exception) { } }
            _crowd.Clear();
            _patron = null;
            Now = Phase.None;
        }

        /// <summary>The bout broken off: the stake back, everyone up.</summary>
        public void Abort(string why)
        {
            if (Now == Phase.None) return;
            if (_stake > 0 && Now != Phase.Over) GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, _stake, false);
            Log.Info($"arm-wrestle: broken off ({why})");
            Now = Phase.None;
            Release();
        }

        // ---------------------------------------------------------------- the talk

        public static void AddDialogs(CampaignGameStarter st)
        {
            st.AddPlayerLine("cwe_arm_ask", "cwe_brawl", "cwe_arm_stake", "{=cwe_arm_ask}Care to arm-wrestle? Winner takes the stake.", Offered, null, 58);
            st.AddDialogLine("cwe_arm_stake", "cwe_arm_stake", "cwe_arm_pick", "{=cwe_arm_stake}Ha! You? Sit, then. What's the wager?", null, null);
            st.AddPlayerLine("cwe_arm_20", "cwe_arm_pick", "close_window", "{=cwe_arm_20}Twenty denars.", null, () => Start(20), 100, (out TextObject why) => Can(20, out why));
            st.AddPlayerLine("cwe_arm_50", "cwe_arm_pick", "close_window", "{=cwe_arm_50}Fifty denars.", null, () => Start(50), 100, (out TextObject why) => Can(50, out why));
            st.AddPlayerLine("cwe_arm_100", "cwe_arm_pick", "close_window", "{=cwe_arm_100}A hundred denars.", null, () => Start(100), 100, (out TextObject why) => Can(100, out why));
            st.AddPlayerLine("cwe_arm_0", "cwe_arm_pick", "close_window", "{=cwe_arm_0}For the honour of it.", null, () => Start(0));
            st.AddPlayerLine("cwe_arm_no", "cwe_arm_pick", "close_window", "{=cwe_arm_no}Not today.", null, null, 1);
        }

        private static bool Offered()
        {
            ArmWrestle a = Instance;
            TavernLife tl = TavernLife.Instance;
            return BattleSettings.AliveTavernArmwrestle && a != null && a.Now == Phase.None && InTavern && tl != null && tl.HasContestSeats;
        }

        private static bool Can(int amount, out TextObject why)
        {
            why = null;
            if (Hero.MainHero.Gold >= amount) return true;
            why = new TextObject("{=cwe_alive_nocoin}You haven't the coin.");
            return false;
        }

        private static void Start(int stake)
        {
            Agent patron = (Agent)Campaign.Current.ConversationManager.OneToOneConversationAgent;
            _after = () => Instance?.Begin(patron, stake);
        }
    }

    /// <summary>The bars of the bout (GUI/Prefabs/CweArmWrestle.xml), shown while a bout runs.</summary>
    public sealed class ArmWrestleView : MissionView
    {
        private GauntletLayer _layer;
        private GauntletMovieIdentifier _movie;
        private ArmWrestleVM _vm;
        private float _next;

        public override void OnMissionScreenInitialize()
        {
            base.OnMissionScreenInitialize();
            if (!BattleSettings.AliveTavernArmwrestle) return;
            try
            {
                _vm = new ArmWrestleVM();
                _layer = new GauntletLayer("CweArmWrestle", 1);
                _movie = _layer.LoadMovie("CweArmWrestle", _vm);
                MissionScreen.AddLayer(_layer);
            }
            catch (Exception e)
            {
                Log.Info($"arm-wrestle: the bars failed: {e.GetType().Name}: {e.Message}");
                _layer = null;
                _vm = null;
            }
        }

        public override void OnMissionScreenFinalize()
        {
            try
            {
                if (_layer != null)
                {
                    if (_movie != null) _layer.ReleaseMovie(_movie);
                    MissionScreen.RemoveLayer(_layer);
                }
                _vm?.OnFinalize();
            }
            catch (Exception) { }
            _layer = null;
            base.OnMissionScreenFinalize();
        }

        public override void OnMissionScreenTick(float dt)
        {
            base.OnMissionScreenTick(dt);
            if (_vm == null || (_next -= dt) > 0f) return;
            _next = 0.04f;
            ArmWrestle a = ArmWrestle.Instance;
            bool show = a != null && (a.Now == ArmWrestle.Phase.Contest || a.Now == ArmWrestle.Phase.Over);
            _vm.IsShown = show;
            if (!show) return;
            _vm.BalanceWidth = (float)Math.Round(460f * a.Balance);
            _vm.PowerWidth = (float)Math.Round(460f * Math.Min(1f, a.Charge / ArmWrestle.Spill));
            _vm.IsSweet = a.SweetNow;
            _vm.IsGood = a.GoodNow;
            _vm.IsPlain = !a.SweetNow && !a.GoodNow;
            _vm.Hint = a.Now == ArmWrestle.Phase.Over ? a.LastResult : a.Holding ? "Let go in the green..." : "Hold the attack button";
        }
    }

    public sealed class ArmWrestleVM : ViewModel
    {
        private bool _isShown, _isSweet, _isGood, _isPlain = true;
        private float _balanceWidth = 230f, _powerWidth;
        private string _hint = "";

        [DataSourceProperty] public bool IsShown { get => _isShown; set { if (value != _isShown) { _isShown = value; OnPropertyChangedWithValue(value, "IsShown"); } } }
        // (Floats: the widget's SuggestedWidth is a float and Gauntlet binds it both ways; see CombatHudVM.)
        [DataSourceProperty] public float BalanceWidth { get => _balanceWidth; set { if (Math.Abs(value - _balanceWidth) > 0.01f) { _balanceWidth = value; OnPropertyChangedWithValue(value, "BalanceWidth"); } } }
        [DataSourceProperty] public float PowerWidth { get => _powerWidth; set { if (Math.Abs(value - _powerWidth) > 0.01f) { _powerWidth = value; OnPropertyChangedWithValue(value, "PowerWidth"); } } }
        [DataSourceProperty] public bool IsSweet { get => _isSweet; set { if (value != _isSweet) { _isSweet = value; OnPropertyChangedWithValue(value, "IsSweet"); } } }
        [DataSourceProperty] public bool IsGood { get => _isGood; set { if (value != _isGood) { _isGood = value; OnPropertyChangedWithValue(value, "IsGood"); } } }
        [DataSourceProperty] public bool IsPlain { get => _isPlain; set { if (value != _isPlain) { _isPlain = value; OnPropertyChangedWithValue(value, "IsPlain"); } } }
        [DataSourceProperty] public string Hint { get => _hint; set { if (value != _hint) { _hint = value ?? ""; OnPropertyChangedWithValue(_hint, "Hint"); } } }
    }
}
