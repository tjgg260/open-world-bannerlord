using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.ScreenSystem;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// Simulated input for unattended tests (controls pass, 2026-10-20). Every key query in the game goes through
    /// TaleWorlds.InputSystem.Input's one IInputManager; this wraps it, forwards everything, and answers for the keys a test
    /// is holding: pressed on the first frame, down while held, released on the frame after. It can also make the game see
    /// a controller with the mouse idle (Input.IsGamepadActive), and move the mouse. Installed only by tests, removed after.
    /// </summary>
    public sealed class SimInput : IInputManager
    {
        private static readonly FieldInfo ManagerField = typeof(Input).GetField("_inputManager", BindingFlags.Static | BindingFlags.NonPublic);
        private static SimInput _installed;

        private readonly IInputManager _inner;
        private readonly Dictionary<InputKey, int> _held = new Dictionary<InputKey, int>();   // key -> frames left
        private readonly HashSet<InputKey> _pressedNow = new HashSet<InputKey>(), _releasedNow = new HashSet<InputKey>();
        private float _mouseX, _mouseY;

        /// <summary>The game sees a controller connected and the mouse idle (gamepad mode).</summary>
        public bool Gamepad;

        private SimInput(IInputManager inner) { _inner = inner; }

        public static SimInput Current => _installed;

        public static SimInput Install()
        {
            if (_installed != null) return _installed;
            if (!(ManagerField?.GetValue(null) is IInputManager inner)) return null;
            _installed = new SimInput(inner);
            ManagerField.SetValue(null, _installed);
            PatchScreenUpdate();
            return _installed;
        }

        public static void Uninstall()
        {
            if (_installed == null) return;
            ManagerField?.SetValue(null, _installed._inner);
            _installed = null;
        }

        /// <summary>Holds a key for some frames (1 = a tap). From the next frame: pressed for that one frame, down for the
        /// hold, released on the frame after it -- whatever reads it during each frame sees one state (Tick moves them on at
        /// the frame's start).</summary>
        public void Press(InputKey key, int frames = 2)
        {
            if (key == InputKey.Invalid) return;
            _pending[key] = Math.Max(1, frames);
        }

        /// <summary>Lets go of a held key (released next frame).</summary>
        public void Release(InputKey key)
        {
            if (_held.ContainsKey(key)) _held[key] = 1;
            _pending.Remove(key);
        }

        /// <summary>Mouse movement for the next frame.</summary>
        public void MoveMouse(float dx, float dy) { _nextMouseX = dx; _nextMouseY = dy; }

        /// <summary>A stick held at a position (ControllerLStick: movement, ControllerRStick: camera) until Stick(key, zero).</summary>
        public void Stick(InputKey stick, Vec2 at)
        {
            if (at.LengthSquared < 1e-6f) _sticks.Remove(stick);
            else _sticks[stick] = at;
        }

        private readonly Dictionary<InputKey, Vec2> _sticks = new Dictionary<InputKey, Vec2>();

        public bool IsHeld(InputKey key) => _held.ContainsKey(key) || _pending.ContainsKey(key);

        public void ReleaseAll()
        {
            _pending.Clear();
            foreach (InputKey k in new List<InputKey>(_held.Keys)) _held[k] = 1;
            _sticks.Clear();
        }

        /// <summary>The game sees the mouse in use (a keyboard-and-mouse player): native ignores some keyboard keys while
        /// a connected pad counts as active (crouch by key: !Input.IsGamepadActive), and an unattended machine with a pad
        /// plugged in and the mouse idle reads as pad play.</summary>
        public bool KeyboardMouse;

        private bool _driven;

        /// <summary>At the start of each frame (SubModule's application tick) -- only until the screen manager's own frame
        /// start is seen (ScreenEarlyUpdatePrefix), which then moves the keys on instead.</summary>
        public static void Tick()
        {
            SimInput s = _installed;
            if (s == null || s._driven) return;
            s.Advance();
        }

        /// <summary>Moves the keys on one frame, first thing in the frame: just before ScreenManager.EarlyUpdate, where the
        /// focused layer records the keys pressed (RegisterDownKeys), so a press is pressed for exactly one frame. The engine's
        /// frame (Native 0x34AF0, v1.5.5): EngineScreenManager.PreTick = EarlyUpdate (0x35385, table 0xDA2290 +0xA8), then
        /// Managed.ApplicationTick (0x353CA), then EngineScreenManager.Update (0x354A7, +0xB8), then ScreenManager.Tick
        /// (vtable +0x40 at 0x354BA, 0x563910 > 0x55CD30, +0xB0). Keys moved on in ScreenManager.Update, as they were until
        /// 2026-11-01, stayed "pressed" through the next frame's EarlyUpdate: a screen opened by the press in Tick, with its
        /// layer made at once, recorded it there and shut on the simulated release -- J (quests) and N (encyclopedia) only,
        /// the only screens that both make their layer in the same frame and close on their key's release
        /// (IsGameKeyReleased counts only keys its layer recorded). Inventory and party make theirs a frame later (OnReady);
        /// clan and character close on Pressed.</summary>
        private void Advance()
        {
            SimInput s = this;
            s._pressedNow.Clear();
            s._releasedNow.Clear();
            foreach (InputKey k in new List<InputKey>(s._held.Keys))
            {
                if (--s._held[k] > 0) continue;
                s._held.Remove(k);
                s._releasedNow.Add(k);
            }
            foreach (KeyValuePair<InputKey, int> kv in s._pending)
            {
                s._held[kv.Key] = kv.Value;
                s._pressedNow.Add(kv.Key);
            }
            s._pending.Clear();
            s._mouseX = s._nextMouseX; s._mouseY = s._nextMouseY;
            s._nextMouseX = s._nextMouseY = 0f;
        }

        private static bool _patched;

        private static void PatchScreenUpdate()
        {
            if (_patched) return;
            _patched = true;
            try
            {
                var target = AccessTools.Method(typeof(ScreenManager), nameof(ScreenManager.EarlyUpdate), new[] { typeof(Vec2) });
                new Harmony("calradiaworldengine.siminput").Patch(target, prefix: new HarmonyMethod(typeof(SimInput), nameof(ScreenEarlyUpdatePrefix)));
            }
            catch (Exception e)
            {
                Log.Info("simulated input: ScreenManager.EarlyUpdate not patched, keys move on in the application tick: " + e.Message);
            }
        }

        private static void ScreenEarlyUpdatePrefix()
        {
            SimInput s = _installed;
            if (s == null) return;
            s._driven = true;
            s.Advance();
        }

        private readonly Dictionary<InputKey, int> _pending = new Dictionary<InputKey, int>();
        private float _nextMouseX, _nextMouseY;

        private bool Held(InputKey k) => _held.ContainsKey(k);

        // ---- IInputManager: our keys answered, everything else forwarded

        public bool IsKeyPressed(InputKey key) => _pressedNow.Contains(key) || _inner.IsKeyPressed(key);
        public bool IsKeyDown(InputKey key) => Held(key) || _inner.IsKeyDown(key);
        public bool IsKeyDownImmediate(InputKey key) => Held(key) || _inner.IsKeyDownImmediate(key);
        public bool IsKeyReleased(InputKey key) => _releasedNow.Contains(key) || _inner.IsKeyReleased(key);
        public Vec2 GetKeyState(InputKey key) => _sticks.TryGetValue(key, out Vec2 v) ? v : Held(key) ? new Vec2(1f, 0f) : _inner.GetKeyState(key);

        public bool IsMouseActive() => !Gamepad && (KeyboardMouse || _inner.IsMouseActive());
        public bool IsControllerConnected() => Gamepad || _inner.IsControllerConnected();
        public Input.ControllerTypes GetControllerType() => Gamepad ? Input.ControllerTypes.Xbox : _inner.GetControllerType();

        public float GetMouseMoveX() => _mouseX != 0f ? _mouseX : _inner.GetMouseMoveX();
        public float GetMouseMoveY() => _mouseY != 0f ? _mouseY : _inner.GetMouseMoveY();
        public float GetNormalizedMouseMoveX() => _mouseX != 0f ? _mouseX : _inner.GetNormalizedMouseMoveX();
        public float GetNormalizedMouseMoveY() => _mouseY != 0f ? _mouseY : _inner.GetNormalizedMouseMoveY();

        public float GetMousePositionX() => _inner.GetMousePositionX();
        public float GetMousePositionY() => _inner.GetMousePositionY();
        public float GetMouseScrollValue() => _inner.GetMouseScrollValue();
        public bool IsAnyTouchActive() => _inner.IsAnyTouchActive();
        public void PressKey(InputKey key) => _inner.PressKey(key);
        public void ClearKeys() => _inner.ClearKeys();
        public int GetVirtualKeyCode(InputKey key) => _inner.GetVirtualKeyCode(key);
        public void SetClipboardText(string text) => _inner.SetClipboardText(text);
        public string GetClipboardText() => _inner.GetClipboardText();
        public float GetGyroX() => _inner.GetGyroX();
        public float GetGyroY() => _inner.GetGyroY();
        public float GetGyroZ() => _inner.GetGyroZ();
        public float GetMouseSensitivity() => _inner.GetMouseSensitivity();
        public float GetMouseDeltaZ() => _inner.GetMouseDeltaZ();
        public void UpdateKeyData(byte[] keyData) => _inner.UpdateKeyData(keyData);
        public Vec2 GetResolution() => _inner.GetResolution();
        public Vec2 GetDesktopResolution() => _inner.GetDesktopResolution();
        public void SetCursorPosition(int x, int y) => _inner.SetCursorPosition(x, y);
        public void SetCursorFriction(float frictionValue) => _inner.SetCursorFriction(frictionValue);
        public InputKey[] GetClickKeys() => _inner.GetClickKeys();
        public void SetRumbleEffect(float[] lowFrequencyLevels, float[] lowFrequencyDurations, int numLowFrequencyElements, float[] highFrequencyLevels, float[] highFrequencyDurations, int numHighFrequencyElements) =>
            _inner.SetRumbleEffect(lowFrequencyLevels, lowFrequencyDurations, numLowFrequencyElements, highFrequencyLevels, highFrequencyDurations, numHighFrequencyElements);
        public void SetTriggerFeedback(byte leftTriggerPosition, byte leftTriggerStrength, byte rightTriggerPosition, byte rightTriggerStrength) =>
            _inner.SetTriggerFeedback(leftTriggerPosition, leftTriggerStrength, rightTriggerPosition, rightTriggerStrength);
        public void SetTriggerWeaponEffect(byte leftStartPosition, byte leftEnd_position, byte leftStrength, byte rightStartPosition, byte rightEndPosition, byte rightStrength) =>
            _inner.SetTriggerWeaponEffect(leftStartPosition, leftEnd_position, leftStrength, rightStartPosition, rightEndPosition, rightStrength);
        public void SetTriggerVibration(float[] leftTriggerAmplitudes, float[] leftTriggerFrequencies, float[] leftTriggerDurations, int numLeftTriggerElements, float[] rightTriggerAmplitudes, float[] rightTriggerFrequencies, float[] rightTriggerDurations, int numRightTriggerElements) =>
            _inner.SetTriggerVibration(leftTriggerAmplitudes, leftTriggerFrequencies, leftTriggerDurations, numLeftTriggerElements, rightTriggerAmplitudes, rightTriggerFrequencies, rightTriggerDurations, numRightTriggerElements);
        public void SetLightbarColor(float red, float green, float blue) => _inner.SetLightbarColor(red, green, blue);
    }
}
