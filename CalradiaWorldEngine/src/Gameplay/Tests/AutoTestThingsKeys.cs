using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.InputSystem;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:things_keys (2026-11-13, the relay's audit: the chronicle and the battle's choices both on Insert, the news page and the
        /// settlement menu both on Delete): a census of every keyboard key the game's key tables hold in this mission (native's
        /// categories and ours, by HotKeyManager) and of the keys our code polls itself (the battle_settings key lines, the snapshot,
        /// the cameras). It logs each key's users and, for a list of candidates, which are free, so new keys for the chronicle and the
        /// news page are chosen from the game's real bindings. Reads only; nothing is pressed.
        /// </summary>
        private IEnumerable<float> ThingsKeys()
        {
            var users = new Dictionary<InputKey, List<string>>();
            void Use(InputKey k, string who)
            {
                if (k == InputKey.Invalid) return;
                if (!users.TryGetValue(k, out List<string> l)) users[k] = l = new List<string>();
                if (!l.Contains(who)) l.Add(who);
            }
            int cats = 0, gameKeys = 0, hotKeys = 0;
            foreach (GameKeyContext c in HotKeyManager.GetAllCategories())
            {
                if (c == null) continue;
                cats++;
                foreach (GameKey g in c.RegisteredGameKeys)
                {
                    if (g?.KeyboardKey == null) continue;
                    gameKeys++;
                    Use(g.KeyboardKey.InputKey, $"{c.GameKeyCategoryId}/{g.StringId}");
                }
                foreach (HotKey h in c.RegisteredHotKeys)
                {
                    if (h?.Keys == null) continue;
                    hotKeys++;
                    foreach (Key k in h.Keys)
                        if (k != null && (k.IsKeyboardInput || k.IsMouseButtonInput)) Use(k.InputKey, $"{c.GameKeyCategoryId}/{h.Id}");
                }
            }
            Record($"  key tables: {cats} categories, {gameKeys} game keys, {hotKeys} hot keys bound");
            // Keys our code polls itself (not in any table).
            void Setting(string name, string value)
            {
                if (Enum.TryParse(value?.Trim() ?? "", true, out InputKey k)) Use(k, "ours/" + name);
                else Record($"  ours/{name}: '{value}' is no key");
            }
            Setting("world_story_book_key (chronicle)", BattleSettings.WorldStoryBookKey);
            Setting("news_key (news page)", BattleSettings.NewsKey);
            Setting("torch_key", BattleSettings.TorchKey);
            Setting("free_camera_key", BattleSettings.FreeCameraKey);
            Setting("free_camera_slow_key", BattleSettings.FreeCameraSlowKey);
            Setting("notices_key", BattleSettings.NoticesKey);
            Setting("army_key", BattleSettings.ArmyKey);
            Setting("ambush_key", BattleSettings.AmbushKey);
            Setting("army_overlay_key", BattleSettings.ArmyOverlayKey);
            Setting("horse_call_key", BattleSettings.HorseCallKey);
            Setting("single_order_key", BattleSettings.SingleOrderKey);
            foreach (InputKey k in Playtest.PlaytestSnap.Keys) Use(k, "ours/playtest snapshot");
            foreach (var (k, who) in new[]
            {
                (InputKey.F9, "ours/terrain export (map)"), (InputKey.F10, "ours/test view"), (InputKey.F11, "ours/test view"),
                (InputKey.Period, "ours/free camera keyframe"), (InputKey.Slash, "ours/free camera play"), (InputKey.Comma, "ours/free camera clear"),
                (InputKey.Equals, "ours/world map zoom (map open)"), (InputKey.Minus, "ours/world map zoom (map open)"), (InputKey.L, "ours/world map legend (map open)"),
            })
                Use(k, who);
            foreach (InputKey k in new[] { InputKey.Insert, InputKey.Delete })
                Record($"  {k}: {(users.TryGetValue(k, out List<string> l) ? string.Join(", ", l) : "nobody")}");
            var candidates = new[]
            {
                InputKey.Insert, InputKey.Delete, InputKey.Home, InputKey.End, InputKey.PageUp, InputKey.PageDown,
                InputKey.B, InputKey.J, InputKey.K, InputKey.L, InputKey.N, InputKey.Q, InputKey.R, InputKey.V, InputKey.X,
                InputKey.BackSlash, InputKey.OpenBraces, InputKey.CloseBraces, InputKey.Apostrophe, InputKey.SemiColon, InputKey.Tilde,
                InputKey.Comma, InputKey.Period, InputKey.Slash, InputKey.Minus, InputKey.Equals, InputKey.CapsLock, InputKey.BackSpace,
                InputKey.NumpadMultiply, InputKey.NumpadSlash, InputKey.NumpadPeriod, InputKey.NumpadEnter, InputKey.Numpad0,
                InputKey.Numpad1, InputKey.Numpad5, InputKey.D5, InputKey.D6, InputKey.D7, InputKey.D8, InputKey.D9, InputKey.D0,
                InputKey.F1, InputKey.F2, InputKey.F3, InputKey.F4, InputKey.F5, InputKey.F6, InputKey.F7, InputKey.F8, InputKey.F12,
            };
            Record("  free of every table and of ours: " + string.Join(" ", candidates.Where(k => !users.ContainsKey(k))));
            foreach (InputKey k in candidates.Where(users.ContainsKey))
                Record($"  {k}: {string.Join(", ", users[k].Take(8))}{(users[k].Count > 8 ? $" (+{users[k].Count - 8})" : "")}");
            Check(cats > 0 && gameKeys > 0, $"the game's key tables read ({cats} categories)");
            yield break;
        }
    }
}
