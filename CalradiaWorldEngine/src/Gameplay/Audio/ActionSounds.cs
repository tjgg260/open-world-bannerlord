using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Alive;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Audio
{
    /// <summary>
    /// action_sounds (D108; tools/design/ACTION_SOUNDS.md): the key actions make a sound, with native events and voices only.
    /// - An ambush springs: up to three of its men shout (their voice's yell), nearest the player first.
    /// - A tavern brawl: the room cheers as the ring clears and the keeper yells; the crowd roars every 5-9 s while it lasts;
    ///   a big cheer for a winner at the end.
    /// - Searching a body: a sack's rustle, and the coins' clink for a purse.
    /// - The notice board: a page turned as it is read, the quest chime as a notice is taken down.
    /// Every call is a no-op with the switch off, and none throws. Counts by kind for the test word.
    /// </summary>
    public static class ActionSounds
    {
        public static bool Enabled => BattleSettings.ActionSounds;

        /// <summary>Sounds made this game, by kind (shout, brawl_start, keeper, crowd, loot, purse, board_read, board_take).</summary>
        public static readonly Dictionary<string, int> Made = new Dictionary<string, int>();

        private static readonly Random Rng = new Random(108);
        private static FistFights.Fight _brawl;
        private static Vec3 _ring = Vec3.Invalid;
        private static float _nextRoar;
        private static int _roars;
        private static bool _endRoared;

        private static void Count(string kind) => Made[kind] = (Made.TryGetValue(kind, out int n) ? n : 0) + 1;

        /// <summary>Tests: sounds of this kind made so far.</summary>
        public static int Of(string kind) => Made.TryGetValue(kind, out int n) ? n : 0;

        private static bool At(int id, Vec3 where, string kind)
        {
            Mission m = Mission.Current;
            if (m == null || id < 0 || !where.IsValid) return false;
            m.MakeSound(id, where, false, true, -1, -1);
            Count(kind);
            return true;
        }

        private static bool Yell(Agent a, string kind)
        {
            if (a == null || !a.IsActive() || !a.IsHuman) return false;
            a.MakeVoice(SkinVoiceManager.VoiceType.Yell, SkinVoiceManager.CombatVoiceNetworkPredictionType.NoPrediction);
            Count(kind);
            return true;
        }

        // ---------------------------------------------------------------- the ambush

        /// <summary>An ambush springs: up to three of its men shout, nearest the player first.</summary>
        public static void AmbushSprings(IList<Agent> men)
        {
            if (!Enabled || men == null) return;
            try
            {
                Agent me = Agent.Main;
                var live = new List<Agent>();
                foreach (Agent a in men) if (a != null && a.IsActive() && a.IsHuman) live.Add(a);
                if (me != null) live.Sort((x, y) => (x.Position - me.Position).LengthSquared.CompareTo((y.Position - me.Position).LengthSquared));
                int n = ActionSoundRules.Shouters(live.Count);
                for (int i = 0; i < n; i++) Yell(live[i], "shout");
            }
            catch (Exception e) { Log.Info($"action sounds: ambush: {e.GetType().Name}: {e.Message}"); }
        }

        // ---------------------------------------------------------------- the brawl

        /// <summary>A tavern brawl begins: the room's cheer at the ring, the keeper's yell.</summary>
        public static void BrawlStarts(FistFights.Fight f, Agent patron)
        {
            if (!Enabled || f == null) return;
            try
            {
                _brawl = f;
                _ring = patron != null && patron.IsActive() ? patron.Position : Agent.Main?.Position ?? Vec3.Invalid;
                _roars = 0;
                _endRoared = false;
                _nextRoar = (Mission.Current?.CurrentTime ?? 0f) + ActionSoundRules.CrowdGap(Rng);
                Roar(ActionSoundRules.Roar(0, true, false, false), "brawl_start");
                Agent keeper = Keeper(_ring);
                if (keeper != null) Yell(keeper, "keeper");
            }
            catch (Exception e) { Log.Info($"action sounds: brawl: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>Every mission tick (TavernBrawl.Tick): the crowd's roars while the brawl lasts, and its end.</summary>
        public static void BrawlTick()
        {
            FistFights.Fight f = _brawl;
            if (f == null) return;
            if (!Enabled) { _brawl = null; return; }
            try
            {
                if (f.Over)
                {
                    if (!_endRoared) Roar(ActionSoundRules.Roar(_roars, false, true, f.Winner != 0), "crowd_end");
                    _endRoared = true;
                    _brawl = null;
                    return;
                }
                float now = Mission.Current?.CurrentTime ?? 0f;
                if (now < _nextRoar) return;
                _nextRoar = now + ActionSoundRules.CrowdGap(Rng);
                CrowdRoar r = ActionSoundRules.Roar(_roars, false, false, false);
                if (r != CrowdRoar.None && Roar(r, "crowd")) _roars++;
            }
            catch (Exception e) { Log.Info($"action sounds: brawl tick: {e.GetType().Name}: {e.Message}"); _brawl = null; }
        }

        private static int _small = -2, _medium = -2, _big = -2;

        private static bool Roar(CrowdRoar r, string kind)
        {
            switch (r)
            {
                case CrowdRoar.Small:
                    if (_small == -2) _small = SoundEvent.GetEventIdFromString("event:/mission/ambient/detail/arena/cheer_small");
                    return At(_small, _ring, kind);
                case CrowdRoar.Medium:
                    if (_medium == -2) _medium = SoundEvent.GetEventIdFromString("event:/mission/ambient/detail/arena/cheer_medium");
                    return At(_medium, _ring, kind);
                case CrowdRoar.Big:
                    if (_big == -2) _big = SoundEvent.GetEventIdFromString("event:/mission/ambient/detail/arena/cheer_big");
                    return At(_big, _ring, kind);
                default:
                    return false;
            }
        }

        /// <summary>The tavern keeper within 30 m of the ring (by occupation), or null.</summary>
        private static Agent Keeper(Vec3 ring)
        {
            Mission m = Mission.Current;
            if (m == null || !ring.IsValid) return null;
            foreach (Agent a in m.Agents)
            {
                if (a == null || !a.IsActive() || !a.IsHuman || a == Agent.Main) continue;
                if (!(a.Character is CharacterObject c) || c.Occupation != Occupation.Tavernkeeper) continue;
                if ((a.Position - ring).LengthSquared <= 900f) return a;
            }
            return null;
        }

        // ---------------------------------------------------------------- looting and the board

        private static int _sack = -2, _coins = -2, _page = -2, _quest = -2;

        /// <summary>A body searched: a sack's rustle, and a purse's clink.</summary>
        public static void BodySearched(bool purse)
        {
            if (!Enabled) return;
            try
            {
                Vec3 at = Agent.Main?.Position ?? Vec3.Invalid;
                if (_sack == -2) _sack = SoundEvent.GetEventIdFromString("event:/ui/inventory/sack");
                At(_sack, at, "loot");
                if (purse)
                {
                    if (_coins == -2) _coins = SoundEvent.GetEventIdFromString("event:/ui/notification/coins_positive");
                    At(_coins, at, "purse");
                }
            }
            catch (Exception e) { Log.Info($"action sounds: loot: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>The notice board read: a page turned.</summary>
        public static void BoardRead()
        {
            if (!Enabled) return;
            try
            {
                if (_page == -2) _page = SoundEvent.GetEventIdFromString("event:/ui/panels/encyclopedia_page");
                At(_page, Agent.Main?.Position ?? Vec3.Invalid, "board_read");
            }
            catch (Exception e) { Log.Info($"action sounds: board: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>A notice taken down: the quest chime.</summary>
        public static void BoardTaken()
        {
            if (!Enabled) return;
            try
            {
                if (_quest == -2) _quest = SoundEvent.GetEventIdFromString("event:/ui/notification/quest_start");
                At(_quest, Agent.Main?.Position ?? Vec3.Invalid, "board_take");
            }
            catch (Exception e) { Log.Info($"action sounds: board: {e.GetType().Name}: {e.Message}"); }
        }

        // ---------------------------------------------------------------- gathering

        private static int _bush = -2;

        /// <summary>Herbs, greens, berries or mushrooms gathered on foot: the hands in the bush (native's villager foley) at the patch,
        /// then the sack's rustle as it goes into the stores.</summary>
        public static void Gathered(Vec3 patch)
        {
            if (!Enabled) return;
            try
            {
                if (_bush == -2) _bush = SoundEvent.GetEventIdFromString("event:/mission/movement/foley/villager/villager_bush_cutting");
                At(_bush, patch.IsValid ? patch : Agent.Main?.Position ?? Vec3.Invalid, "gather");
                if (_sack == -2) _sack = SoundEvent.GetEventIdFromString("event:/ui/inventory/sack");
                At(_sack, Agent.Main?.Position ?? Vec3.Invalid, "gather_stow");
            }
            catch (Exception e) { Log.Info($"action sounds: gather: {e.GetType().Name}: {e.Message}"); }
        }
    }
}
