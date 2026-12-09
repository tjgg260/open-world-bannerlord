using TaleWorlds.CampaignSystem;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    public static partial class RoadsideTalk
    {
        /// <summary>R-147 x R-158 wave 2 (compat_aii_hailed): can the help a hailer asks for be given now (food for refugees, 20
        /// denars for pilgrims)? The same conditions our scripted lines have.</summary>
        internal static bool CanHelpAii(Happenings.Live l)
        {
            if (l == null || l.Done) return false;
            switch (l.Kind)
            {
                case Happenings.Kind.BrokenWagon: return _helping == null;
                case Happenings.Kind.Wounded: return true;
                case Happenings.Kind.Refugees: return FoodCount() >= 3;
                case Happenings.Kind.Pilgrims: return Hero.MainHero != null && Hero.MainHero.Gold >= 20;
                case Happenings.Kind.LostChild: return !l.Following;
                default: return false;
            }
        }

        /// <summary>compat_aii_hailed: the help agreed in AI Influence's talk, given as our own lines give it (the wheel mended
        /// with the player's hands, the wound tended, food, alms, the child walking home with the player). False if it can't be
        /// given now.</summary>
        internal static bool HelpFromAii(Happenings.Live l, Agent person)
        {
            if (!CanHelpAii(l)) return false;
            _live = l;
            _agent = person;
            switch (l.Kind)
            {
                case Happenings.Kind.BrokenWagon: Help(); break;
                case Happenings.Kind.Wounded: Tend(); break;
                case Happenings.Kind.Refugees: Feed(); break;
                case Happenings.Kind.Pilgrims: Alms(); break;
                case Happenings.Kind.LostChild: TakeChild(); break;
                default: return false;
            }
            return true;
        }
    }
}
