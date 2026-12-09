using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.KingdomClan
{
    /// <summary>
    /// The player in an army (Phase 4, DRAFT behind <see cref="KingdomLayer.Enabled"/>; not yet tested in game).
    /// - In someone else's army the main party is attached to the leader's, and the campaign moves it (the leader's
    ///   target plus its formation offset, as on the map). OpenWorldPlayer must then stop writing the player's position
    ///   into the party, or the two fight. The player walks with the army; straying past <see cref="LeashMetres"/> for
    ///   <see cref="LeashSeconds"/> is the native "Leave Army".
    /// - Leading an army: the members steer on the main party's NextTargetPosition (MobileParty.CalculateSpeed's
    ///   attached branch), which is set to where the player is.
    /// - The "army_wait" menu (the generic state menu of a party in an army) stays unseen while the player walks with it,
    ///   so the leave key can't take its "Leave Army".
    /// </summary>
    internal static class ArmyMembership
    {
        public const float LeashMetres = 250f, LeashSeconds = 30f;
        private static float _away;
        private static bool _warned;

        /// <summary>OpenWorldPlayer, each frame before it writes the main party's position: true while the campaign moves
        /// the party (the player is a member of someone else's army).</summary>
        public static bool FollowsArmy(Agent me, float dt)
        {
            MobileParty mp = MobileParty.MainParty;
            if (!KingdomLayer.On || mp?.AttachedTo == null)
            {
                _away = 0f;
                _warned = false;
                return false;
            }
            Vec2 at = LivingWorld.MapToScene(mp.Position.ToVec2());
            if (Gameplay.Start.WindowStart.ArmyBeyond(at))
            {
                // window_guard: the army has marched beyond the land the world holds. The player can't follow; that is no desertion.
                Gameplay.Start.WindowStart.LeaveArmyBeyond(mp, at);
                _away = 0f;
                _warned = false;
                return false;
            }
            if ((me.Position.AsVec2 - at).Length < LeashMetres)
            {
                _away = 0f;
                _warned = false;
                return true;
            }
            _away += dt;
            if (!_warned)
            {
                _warned = true;
                InformationManager.DisplayMessage(new InformationMessage("The army is moving on without you. Catch up, or you will leave it."));
            }
            if (_away < LeashSeconds) return true;
            Log.Info($"kingdom: the player strayed {(me.Position.AsVec2 - at).Length:F0} m from the army for {LeashSeconds:F0} s -- left it");
            Enlisted.EnlistBehavior.OnLeash();   // R-112: a soldier who strays is a deserter
            mp.Army = null;   // the army_wait menu's "Leave Army"
            InformationManager.DisplayMessage(new InformationMessage("You have left the army."));
            _away = 0f;
            return false;
        }

        /// <summary>OpenWorldPlayer, after it moved the main party to the player.</summary>
        public static void Moved()
        {
            MobileParty mp = MobileParty.MainParty;
            if (KingdomLayer.On && mp?.Army != null && mp.Army.LeaderParty == mp) mp.NextTargetPosition = mp.Position;
        }

        /// <summary>The army_wait menu while the player walks with the army, and army_wait_at_settlement -- the same state menu
        /// once the party it follows is inside a town, castle or village (DefaultEncounterGameMenuModel.GetGenericStateMenu) --
        /// while the player is a member of the army (army_town_wait_hidden; shown, it was a modal wait menu on the walking
        /// player, a day to every 20 s). (SettlementPresence.IsHiddenVisitMenu.)</summary>
        public static bool HidesMenu(MenuContext menu)
        {
            if (!KingdomLayer.On) return false;
            string id = menu?.GameMenu?.StringId;
            MobileParty mp = MobileParty.MainParty;
            if (id == "army_wait") return mp?.AttachedTo != null;
            if (id == Compat.ServeAsSoldierRules.WaitMenu && Compat.ServeAsSoldierCompat.StandsDown && mp?.AttachedTo != null)   // (compat_serveassoldier: SaS's own wait menu, while the army moves)
                return Compat.ServeAsSoldierRules.HidesMenu(id, true, true, Compat.ServeAsSoldierCompat.ArmyHalted(mp));
            return id == "army_wait_at_settlement" && BattleSettings.ArmyTownWaitHidden && mp != null &&
                   (mp.AttachedTo != null || (mp.Army != null && mp.Army.LeaderParty != mp));
        }
    }
}
