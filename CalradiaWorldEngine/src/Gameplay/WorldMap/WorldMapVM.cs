using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.WorldMap
{
    /// <summary>One party member the map's "Ask..." list offers (portrait-less for now: name, culture, Scouting).</summary>
    public sealed class CweMapAskerVM : ViewModel
    {
        private readonly Action<CweMapAskerVM> _ask;
        public Hero Hero { get; }
        private string _name, _detail;

        public CweMapAskerVM(Hero hero, Action<CweMapAskerVM> ask)
        {
            Hero = hero;
            _ask = ask;
            _name = hero.Name.ToString();
            _detail = $"{hero.Culture?.Name}, Scouting {hero.GetSkillValue(DefaultSkills.Scouting)}";
        }

        [DataSourceProperty] public string Name { get => _name; set { if (value != _name) { _name = value; OnPropertyChangedWithValue(value, "Name"); } } }
        [DataSourceProperty] public string Detail { get => _detail; set { if (value != _detail) { _detail = value; OnPropertyChangedWithValue(value, "Detail"); } } }

        public void ExecuteAsk() => _ask?.Invoke(this);
    }

    /// <summary>
    /// The map screen's view model (GUI/Prefabs/CweWorldMap.xml): the texts around the canvas (title, hover, the
    /// clicked settlement's info, the readout, the legend), the "Ask..." list, and the buttons. The canvas itself draws
    /// from <see cref="WorldMapState"/>; the view (<see cref="WorldMapView"/>) fills this at 4 Hz.
    /// </summary>
    public sealed class WorldMapVM : ViewModel
    {
        private readonly WorldMapView _view;
        private string _title, _hoverText = "", _infoText = "", _readoutText = "", _legendText = "", _answerText = "";
        private bool _legendVisible, _askVisible, _isTraveller, _hasInfo, _hasAnswer;
        private MBBindingList<CweMapAskerVM> _askers = new MBBindingList<CweMapAskerVM>();

        public string InfoSettlementId;

        public WorldMapVM(WorldMapView view, bool traveller)
        {
            _view = view;
            _isTraveller = traveller;
            _title = traveller ? "Itinerarium Calradiae" : "Calradia";
            _legendText = traveller
                ? "M / Esc  close\nWheel, + / -  zoom\nLeft drag, WASD  pan\nSpace  the last place you were sure of\nLeft click  a place\nRight click  a pencil mark; Shift+right click  rub it out\nAsk...  where do your people reckon you are\nL  this legend"
                : "M / Esc  close\nWheel, + / -  zoom\nLeft drag, WASD  pan\nSpace  centre on you\nLeft click  a place;  double click  its encyclopedia page\nRight click  a pin (again: make it the waypoint)\nShift+right click  remove a pin\nL  this legend";
        }

        [DataSourceProperty] public string Title { get => _title; set { if (value != _title) { _title = value; OnPropertyChangedWithValue(value, "Title"); } } }
        [DataSourceProperty] public string HoverText { get => _hoverText; set { if (value != _hoverText) { _hoverText = value; OnPropertyChangedWithValue(value, "HoverText"); } } }
        [DataSourceProperty] public string InfoText { get => _infoText; set { if (value != _infoText) { _infoText = value; OnPropertyChangedWithValue(value, "InfoText"); HasInfo = !string.IsNullOrEmpty(value); } } }
        [DataSourceProperty] public string ReadoutText { get => _readoutText; set { if (value != _readoutText) { _readoutText = value; OnPropertyChangedWithValue(value, "ReadoutText"); } } }
        [DataSourceProperty] public string LegendText { get => _legendText; set { if (value != _legendText) { _legendText = value; OnPropertyChangedWithValue(value, "LegendText"); } } }
        [DataSourceProperty] public string AnswerText { get => _answerText; set { if (value != _answerText) { _answerText = value; OnPropertyChangedWithValue(value, "AnswerText"); HasAnswer = !string.IsNullOrEmpty(value); } } }
        [DataSourceProperty] public bool LegendVisible { get => _legendVisible; set { if (value != _legendVisible) { _legendVisible = value; OnPropertyChangedWithValue(value, "LegendVisible"); } } }
        [DataSourceProperty] public bool AskVisible { get => _askVisible; set { if (value != _askVisible) { _askVisible = value; OnPropertyChangedWithValue(value, "AskVisible"); } } }
        [DataSourceProperty] public bool IsTraveller { get => _isTraveller; set { if (value != _isTraveller) { _isTraveller = value; OnPropertyChangedWithValue(value, "IsTraveller"); } } }
        [DataSourceProperty] public bool HasInfo { get => _hasInfo; set { if (value != _hasInfo) { _hasInfo = value; OnPropertyChangedWithValue(value, "HasInfo"); } } }
        [DataSourceProperty] public bool HasAnswer { get => _hasAnswer; set { if (value != _hasAnswer) { _hasAnswer = value; OnPropertyChangedWithValue(value, "HasAnswer"); } } }
        [DataSourceProperty] public MBBindingList<CweMapAskerVM> Askers { get => _askers; set { if (value != _askers) { _askers = value; OnPropertyChangedWithValue(value, "Askers"); } } }

        public void ExecuteClose() => _view.Close();
        public void ExecuteToggleLegend() => LegendVisible = !LegendVisible;
        public void ExecuteZoomIn() => _view.ZoomBy(1.25f);
        public void ExecuteZoomOut() => _view.ZoomBy(0.8f);

        public void ExecuteToggleAsk()
        {
            AskVisible = !AskVisible;
            if (!AskVisible) return;
            Askers.Clear();
            foreach (Hero h in WhereAreWe.PartyHeroes()) Askers.Add(new CweMapAskerVM(h, a => _view.AskHero(a.Hero)));
        }

        public void ExecuteAskMen() => _view.AskMen();
        public void ExecuteAskSelf() => _view.AskHero(Hero.MainHero);

        public void ExecuteOpenEncyclopedia()
        {
            TaleWorlds.CampaignSystem.Settlements.Settlement s = InfoSettlementId == null ? null : TaleWorlds.CampaignSystem.Settlements.Settlement.Find(InfoSettlementId);
            if (s != null) Campaign.Current.EncyclopediaManager.GoToLink(s.EncyclopediaLink);
        }
    }
}
