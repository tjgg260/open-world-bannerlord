using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// HOTFIX row 12 (the user, 11-14: "Use another key"): the open world's quicksave was F5, which is also native's order key 5, so
    /// giving that order while travelling saved the game. The shipped quicksave_key is held here against the key census of run
    /// 20261114_223703 (play:things_keys on v1.5.7 with NavalDLC loaded: 25 key categories, 100 game keys, 148 hot keys) and against
    /// every key our own code polls outside the key tables (the census misses those: ' is ours for a raid's wait, yet listed free).
    /// A new key for anything should be added to this census check before it ships.
    /// </summary>
    [Collection("BattleSettings")]
    public class KeyRulesTests
    {
        /// <summary>The census lines of run 20261114_223703's autotest_result.txt (things_keys), as printed.</summary>
        private static readonly string[] Census =
        {
            "  key tables: 25 categories, 100 game keys, 148 hot keys bound",
            "  Insert: CweWorldMapHotKeyCategory/CweBattleChoice, ours/world_story_book_key (chronicle), ours/playtest snapshot",
            "  Delete: GenericPanelGameKeyCategory/Delete, CweWorldMapHotKeyCategory/CweSettlementMenu, ours/news_key (news page)",
            "  free of every table and of ours: OpenBraces CloseBraces Apostrophe NumpadMultiply NumpadSlash NumpadPeriod Numpad0 F12",
            "  Home: ours/torch_key",
            "  End: ours/playtest snapshot",
            "  PageUp: ours/free_camera_key",
            "  PageDown: ours/free_camera_slow_key",
            "  BackSpace: MissionOrderHotkeyCategory/ViewOrders, PhotoModeHotKeyCategory/TakePictureWithAdditionalPasses",
            "  F1: MissionOrderHotkeyCategory/SelectOrder1",
            "  F2: MissionOrderHotkeyCategory/SelectOrder2, Cheats/MissionScreenHotkeyKillFriendlyAgent",
            "  F3: MissionOrderHotkeyCategory/SelectOrder3, Cheats/MissionScreenHotkeyKillYourSelf",
            "  F4: MissionOrderHotkeyCategory/SelectOrder4, Cheats/MissionScreenHotkeyKillEnemyAgent",
            "  F5: MapHotKeyCategory/QuickSave, MissionOrderHotkeyCategory/SelectOrder5, Cheats/MissionScreenHotkeySwitchAgentToAi",
            "  F6: MissionOrderHotkeyCategory/SelectOrder6",
            "  F7: MissionOrderHotkeyCategory/SelectOrder7",
            "  F8: MissionOrderHotkeyCategory/SelectOrder8",
        };

        /// <summary>Every InputKey our mod's code (tests aside) reads by name, from a grep of CalradiaWorldEngine/src on claude/rc-157
        /// 391722dc -- polled outside any key table, so the census cannot see them all.</summary>
        private static readonly string[] OursPolled =
        {
            "LeftControl", "RightControl", "LeftShift", "RightShift", "W", "U", "O", "G", "F", "D", "A", "T", "Space", "B", "Z", "Y", "S",
            "K", "Insert", "F5", "F10", "E", "X", "V", "Up", "Slash", "SemiColon", "Right", "R", "Q", "Period", "PageUp", "PageDown", "P",
            "NumpadPlus", "NumpadMinus", "N", "Minus", "M", "Left", "L", "H", "F9", "F11", "Equals", "Enter", "End", "Down", "Delete", "D9",
            "Comma", "C", "Apostrophe",
        };

        private static string ProfileValue(string key)
        {
            foreach (string raw in BattleSettings.ProfileText().Split('\n'))
            {
                string line = raw.Trim();
                if (line.StartsWith(key + "=", StringComparison.Ordinal)) return line.Substring(key.Length + 1).Trim();
            }
            return null;
        }

        [Fact]
        public void TheCensusShowsF5sClashWithNativesOrderKey()
        {
            Dictionary<string, List<string>> users = KeyRules.ParseCensus(Census, out HashSet<string> free);
            List<string> clash = KeyRules.Clashes("F5", users, "MapHotKeyCategory/QuickSave");
            Assert.Contains("MissionOrderHotkeyCategory/SelectOrder5", clash);   // the bug this row fixes
            Assert.DoesNotContain("F5", free);
            Assert.False(users.ContainsKey("key tables"));                       // a sentence, not a key
        }

        [Fact]
        public void TheShippedQuicksaveKeyIsFreeInEveryTableAndInOurCode()
        {
            string key = ProfileValue("quicksave_key");
            Assert.False(string.IsNullOrEmpty(key), "quicksave_key is in the shipping profile");
            Assert.False(KeyRules.IsNative(key), "the shipped key is our own, not the campaign map's F5");
            Dictionary<string, List<string>> users = KeyRules.ParseCensus(Census, out HashSet<string> free);
            Assert.Contains(key, free);
            Assert.Empty(KeyRules.Clashes(key, users));
            Assert.DoesNotContain(OursPolled, k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
            Assert.Equal(key, BattleSettings.QuickSaveKey);   // the code's default reads the profile's
        }

        /// <summary>R-89: the march pace key (march_pace_key). Its first default, N, is polled by the free camera's orders.</summary>
        [Fact]
        public void TheShippedMarchPaceKeyIsFreeInEveryTableAndInOurCode()
        {
            string key = ProfileValue("march_pace_key");
            Assert.False(string.IsNullOrEmpty(key), "march_pace_key is in the shipping profile");
            Dictionary<string, List<string>> users = KeyRules.ParseCensus(Census, out HashSet<string> free);
            Assert.Contains(key, free);
            Assert.Empty(KeyRules.Clashes(key, users));
            Assert.DoesNotContain(OursPolled, k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
            Assert.NotEqual(ProfileValue("quicksave_key"), key);
            Assert.Equal(key, BattleSettings.MarchPaceKey);
            Assert.Contains("N", OursPolled);   // why it is not N
        }

        /// <summary>R-162: the minimap's hide-and-show key (minimap_key), free of every table, of our polled keys and of our other free-key picks.</summary>
        [Fact]
        public void TheShippedMinimapKeyIsFreeInEveryTableAndInOurCode()
        {
            string key = ProfileValue("minimap_key");
            Assert.False(string.IsNullOrEmpty(key), "minimap_key is in the shipping profile");
            Dictionary<string, List<string>> users = KeyRules.ParseCensus(Census, out HashSet<string> free);
            Assert.Contains(key, free);
            Assert.Empty(KeyRules.Clashes(key, users));
            Assert.DoesNotContain(OursPolled, k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
            Assert.NotEqual(ProfileValue("quicksave_key"), key);
            Assert.NotEqual(ProfileValue("march_pace_key"), key);
            Assert.Equal(key, BattleSettings.MinimapKey);
        }

        [Theory]
        [InlineData("native", true)]
        [InlineData(" Native ", true)]
        [InlineData("F12", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void NativeMeansTheCampaignMapsBinding(string value, bool native) => Assert.Equal(native, KeyRules.IsNative(value));

        [Fact]
        public void ClashesLeaveOutTheKeysOwnBinding()
        {
            var users = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase) { ["F12"] = new List<string> { "CweWorldMapHotKeyCategory/CweQuickSave" } };
            Assert.Empty(KeyRules.Clashes("f12", users, "CweWorldMapHotKeyCategory/CweQuickSave"));
            Assert.Single(KeyRules.Clashes("F12", users));
            Assert.Empty(KeyRules.Clashes("F11", users));
        }
    }
}
