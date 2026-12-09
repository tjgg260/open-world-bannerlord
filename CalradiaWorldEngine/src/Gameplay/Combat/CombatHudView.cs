using System;
using System.Collections.Generic;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.MissionViews;

namespace CalradiaWorldEngine.Gameplay.Combat
{
    /// <summary>The player's stamina bar and wounds (GUI/Prefabs/CweCombatHud.xml), above native's health bar. Shown while
    /// the player is short of breath or hurt; out of the way otherwise.</summary>
    public sealed class CombatHudView : MissionView
    {
        private GauntletLayer _layer;
        private GauntletMovieIdentifier _movie;
        private CombatHudVM _vm;
        public static CombatHudView Instance { get; private set; }
        public CombatHudVM VM => _vm;
        private float _next;

        public override void OnMissionScreenInitialize()
        {
            base.OnMissionScreenInitialize();
            Instance = this;
            if (!CombatMechanics.StaminaOn && !CombatMechanics.InjuriesOn && !LastingWounds.On) return;
            try
            {
                _vm = new CombatHudVM();
                _layer = new GauntletLayer("CweCombatHud", 1);
                _movie = _layer.LoadMovie("CweCombatHud", _vm);
                MissionScreen.AddLayer(_layer);
            }
            catch (Exception e)
            {
                Log.Info($"combat: the HUD failed: {e.GetType().Name}: {e.Message}");
                _layer = null;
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
            _next = 0.1f;
            // A lost eye: that side of the view darkened (native's melee-hit edge gradients), always.
            _vm.BlindLeft = LastingWounds.On && Agent.Main != null && LastingWounds.Has(TaleWorlds.CampaignSystem.Hero.MainHero, Wound.LostLeftEye);
            _vm.BlindRight = LastingWounds.On && Agent.Main != null && LastingWounds.Has(TaleWorlds.CampaignSystem.Hero.MainHero, Wound.LostRightEye);
            CombatMechanics m = CombatMechanics.Instance;
            CombatMechanics.State s = m?.StateOf(Agent.Main);
            if (s == null || Agent.Main == null || !Agent.Main.IsActive())
            {
                _vm.IsShown = false;
                return;
            }
            float f = CombatMechanics.StaminaOn ? Math.Max(0f, Math.Min(1f, s.Stamina / s.Max)) : 1f;
            f = Math.Min(f, Survival.RunWind.Share);   // (the wind of the run, out of a fight: 1 with party_pursuit_run_wind off)
            var wounds = new List<string>();
            if (CombatMechanics.InjuriesOn)
            {
                if (s.Leg >= 0.15f) wounds.Add(s.Leg >= 0.6f ? "leg badly hurt" : "leg hurt");
                if (s.Arm >= 0.15f) wounds.Add(s.Arm >= 0.6f ? "arm badly hurt" : "arm hurt");
                if (s.Dazed) wounds.Add("dazed");
            }
            _vm.WoundText = string.Join(", ", wounds);
            _vm.BarWidth = (float)Math.Round(260f * f);
            _vm.IsSpent = f < 0.05f;
            _vm.IsTired = f >= 0.05f && f < 0.25f;
            _vm.IsFresh = f >= 0.25f;
            _vm.IsShown = f < 0.995f || wounds.Count > 0;
        }
    }

    public sealed class CombatHudVM : ViewModel
    {
        private bool _isShown, _hasWounds, _isFresh = true, _isTired, _isSpent, _blindLeft, _blindRight;
        private float _barWidth = 260;
        private string _woundText = "";

        [DataSourceProperty] public bool IsShown { get => _isShown; set { if (value != _isShown) { _isShown = value; OnPropertyChangedWithValue(value, "IsShown"); } } }
        [DataSourceProperty] public bool HasWounds { get => _hasWounds; set { if (value != _hasWounds) { _hasWounds = value; OnPropertyChangedWithValue(value, "HasWounds"); } } }
        // (A float: the widget's SuggestedWidth is a float and Gauntlet binds it both ways -- an int property threw "System.Single
        // cannot be converted to System.Int32" inside invoke and took the game down the first time the player's own bar showed.)
        [DataSourceProperty] public float BarWidth { get => _barWidth; set { if (Math.Abs(value - _barWidth) > 0.01f) { _barWidth = value; OnPropertyChangedWithValue(value, "BarWidth"); } } }
        [DataSourceProperty] public bool BlindLeft { get => _blindLeft; set { if (value != _blindLeft) { _blindLeft = value; OnPropertyChangedWithValue(value, "BlindLeft"); } } }
        [DataSourceProperty] public bool BlindRight { get => _blindRight; set { if (value != _blindRight) { _blindRight = value; OnPropertyChangedWithValue(value, "BlindRight"); } } }
        [DataSourceProperty] public bool IsFresh { get => _isFresh; set { if (value != _isFresh) { _isFresh = value; OnPropertyChangedWithValue(value, "IsFresh"); } } }
        [DataSourceProperty] public bool IsTired { get => _isTired; set { if (value != _isTired) { _isTired = value; OnPropertyChangedWithValue(value, "IsTired"); } } }
        [DataSourceProperty] public bool IsSpent { get => _isSpent; set { if (value != _isSpent) { _isSpent = value; OnPropertyChangedWithValue(value, "IsSpent"); } } }
        [DataSourceProperty] public string WoundText { get => _woundText; set { if (value != _woundText) { _woundText = value ?? ""; OnPropertyChangedWithValue(_woundText, "WoundText"); HasWounds = _woundText.Length > 0; } } }
    }
}
