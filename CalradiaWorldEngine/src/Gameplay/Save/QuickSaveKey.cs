using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.WorldMap;
using TaleWorlds.Core;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Save
{
    /// <summary>
    /// The quicksave key in the open world (switch manual_save): quicksave_key, the ] key (CloseBraces) by default, a key of the open world's own
    /// category (CweMapKeys.QuickSave, rebindable in Options > Keys). HOTFIX row 12 (the user, 11-14: "Use another key"): it was
    /// the native QuickSave binding of the map (MapHotKeyCategory game key 54, F5), which is also native's order key 5, so giving
    /// that order while travelling saved the game. quicksave_key=native keeps that binding (0.1.2). The campaign map reads its own
    /// key on its own screen, which the world does not have. It saves over the campaign's active slot only when that slot is the world's own
    /// (<see cref="SaveService.ForeignSlot"/>): a campaign loaded from a save made on the campaign map is never written over
    /// by a key press -- Esc > Save asks first.
    /// </summary>
    public class QuickSaveKey : MissionLogic
    {
        private const int NativeQuickSave = 54;

        private InputKey _key = InputKey.F5;
        private bool _native;

        /// <summary>The key's name for messages (the start-up key list).</summary>
        public static string KeyName => KeyRules.IsNative(BattleSettings.QuickSaveKey)
            ? (HotKeyManager.GetCategory("MapHotKeyCategory")?.GetGameKey(NativeQuickSave)?.KeyboardKey?.InputKey ?? InputKey.F5).ToString()
            : CweMapKeys.Describe(CweMapKeys.QuickSave, false);

        public override void AfterStart()
        {
            base.AfterStart();
            _native = KeyRules.IsNative(BattleSettings.QuickSaveKey);
            _key = HotKeyManager.GetCategory("MapHotKeyCategory")?.GetGameKey(NativeQuickSave)?.KeyboardKey?.InputKey ?? InputKey.F5;
            Log.Info($"keys: {KeyName}{(_native ? " (the campaign map's binding)" : "")} quicksaves over {MBSaveLoad.ActiveSaveSlotName ?? "a new slot"}{(SaveService.ForeignSlot() != null ? " (asks first: that save was made on the campaign map)" : "")}");
        }

        public override void OnMissionTick(float dt)
        {
            if (!BattleSettings.ManualSave || OpenWorldCampaignContext.Current == null) return;
            if (!(_native ? Input.IsKeyPressed(_key) : CweMapKeys.Pressed(CweMapKeys.QuickSave))) return;
            string foreign = SaveService.ForeignSlot();
            if (foreign != null)
            {
                string note = $"Not saved: \"{foreign}\" was saved on the campaign map. Esc > Save replaces it, Esc > Save As keeps it.";
                Log.Info("save: no quicksave -- " + note);
                InformationManager.DisplayMessage(new InformationMessage(note));
                return;
            }
            SaveService.ManualQuickSave();
        }
    }
}
