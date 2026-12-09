using System.Collections.Generic;
using TaleWorlds.Core;
using TaleWorlds.InputSystem;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.WorldMap
{
    /// <summary>
    /// The open world's keys (MAP_UI_ENGINE.md 4): M opens the map (no native mission key uses M), H asks the scout where we
    /// are (H is only bound in photo mode), a second press within 3 s asks the men -- and, since the pad pass, T rest / wait,
    /// Y scouts, U notices, G army, O ambush and the settlement menu: the mod's keys, which had been keyboard reads (<c>Input.IsKeyPressed</c>)
    /// that a pad player could not reach. Registered once with HotKeyManager.RegisterContext; read through
    /// <see cref="Pressed(string, IInputContext)"/>. HotKeys (string ids), not GameKeys: a GameKey's id is a GLOBAL index into
    /// each InputContext's one key list, so a new category's ids would overwrite native keys (movement) or run past the
    /// list's end.
    /// <para>With pad_keys the category is AuxiliarySerializedAndShownInOptions, so Options > Keys lists every key below
    /// (a keyboard slot, and a pad slot while the pad is the active device) and a rebinding is kept in the game's key file.
    /// Native binds every pad button in the world (read from the HotKeyManager categories, 2026-10-31): only the D-pad right
    /// (push to talk: multiplayer voice) and up (cheer: its view is not in the world) are free outright, left holds the
    /// character-view camera, LB shows the indicators while held, RB is the equipment wheel, the rest are the sticks, the
    /// triggers, the face buttons, View (Encyclopedia, single orders) and Menu (Esc). So the defaults are D-pad right /
    /// up / left alone for T / M / H, and the same three with LB held for U / Y / G, with LT held for O and the settlement
    /// menu (right, up): a layer is
    /// a held shoulder, native's reading of which is harmless (indicators, guard up), and the plain keys do not fire while
    /// one is held. The hold is in code (<see cref="Layer"/>), the Options slot shows the D-pad button and the description
    /// the hold. Nothing fires from a pad while the order menu is open (its formation select is the same D-pad).</para>
    /// </summary>
    public sealed class CweMapKeys : GameKeyContext
    {
        public const string CategoryId = "CweWorldMapHotKeyCategory";
        public const string HorseCall = "CweHorseCall";   // R-153 horse_call
        public const string OpenMap = "CweOpenWorldMap", AskScout = "CweAskWhereWeAre", Rest = "CweRestWait", Scouts = "CweScouts",
            Notices = "CweNotices", Army = "CweArmy", Ambush = "CweAmbush", SettlementMenu = "CweSettlementMenu", BattleChoice = "CweBattleChoice",
            QuickSave = "CweQuickSave", MarchPace = "CweMarchPace", Greet = "CweGreet", Minimap = "CweMinimap";

        /// <summary>The shoulder held with a pad key: none (the D-pad alone), LB (the bumper) or LT (the trigger).</summary>
        public enum Layer { None, Bumper, Trigger, Both }   // Both: LB and LT held together (R-153; down is native's crouch)

        private sealed class Entry
        {
            public string Id, Name, Description;
            public InputKey Pc, Pad;
            public Layer Layer;
        }

        private static List<Entry> Entries()
        {
            List<Entry> all = BaseEntries();
            // HOTFIX row 12: the quicksave on a key of its own (quicksave_key; "native" leaves it on the campaign map's binding, read by QuickSaveKey).
            if (BattleSettings.ManualSave && !KeyRules.IsNative(BattleSettings.QuickSaveKey))
                all.Add(new Entry { Id = QuickSave, Name = "Quick save", Description = "Save over the campaign's active slot.", Pc = KeyOf(BattleSettings.QuickSaveKey, InputKey.F12), Pad = InputKey.Invalid });
            if (BattleSettings.HorseCall) all.Add(new Entry { Id = HorseCall, Name = "Call your horse", Description = "Whistle for your horse: it answers and comes to your side (pad: hold LB and LT, D-pad up).", Pc = KeyOf(BattleSettings.HorseCallKey, InputKey.Q), Pad = InputKey.ControllerLUp, Layer = Layer.Both });
            if (BattleSettings.BattleChoices) all.Add(new Entry { Id = BattleChoice, Name = "The battle's choices", Description = "In a field battle: send troops, surrender, demand theirs (pad: hold LT).", Pc = InputKey.Insert, Pad = InputKey.ControllerLLeft, Layer = Layer.Trigger });
            // R-148 player_greet: greet the person in front (tap kindly, hold roughly); keyboard only for now.
            if (BattleSettings.PlayerGreet) all.Add(new Entry { Id = Greet, Name = "Greet", Description = "Greet the person in front of you: tap to greet kindly, hold to warn them off.", Pc = KeyOf(BattleSettings.PlayerGreetKey, InputKey.N), Pad = InputKey.Invalid });
            if (BattleSettings.MarchPaces) all.Add(new Entry { Id = MarchPace, Name = "March pace", Description = "Your party's pace: walk, quick march, all-out.", Pc = KeyOf(BattleSettings.MarchPaceKey, InputKey.OpenBraces), Pad = InputKey.Invalid });
            // R-162 minimap: hide or show the disc (minimap_key; the numpad * by default, free in the key census).
            if (BattleSettings.Minimap) all.Add(new Entry { Id = Minimap, Name = "Minimap", Description = "Hide or show the minimap in the bottom-left.", Pc = KeyOf(BattleSettings.MinimapKey, InputKey.NumpadMultiply), Pad = InputKey.Invalid });
            return all;
        }

        private static List<Entry> BaseEntries() => new List<Entry>
        {
            new Entry { Id = Rest, Name = "Rest, camp, wait", Description = "Make camp in the field, or wait in a town, castle or village.", Pc = InputKey.T, Pad = InputKey.ControllerLRight },
            new Entry { Id = OpenMap, Name = "World map", Description = "Open the map of the lands you know.", Pc = InputKey.M, Pad = InputKey.ControllerLUp },
            new Entry { Id = AskScout, Name = "Where are we", Description = "Ask the scout where you are; twice in 3 seconds asks the men.", Pc = InputKey.H, Pad = InputKey.ControllerLLeft },
            new Entry { Id = Notices, Name = "Notices", Description = "Take the cursor to click a notice (pad: hold LB).", Pc = KeyOf(BattleSettings.NoticesKey, InputKey.U), Pad = InputKey.ControllerLRight, Layer = Layer.Bumper },
            new Entry { Id = Scouts, Name = "Scouts out / back", Description = "Send your riders ahead as scouts, or call them back (pad: hold LB).", Pc = InputKey.Y, Pad = InputKey.ControllerLUp, Layer = Layer.Bumper },
            new Entry { Id = Army, Name = "Army", Description = "Raise or manage your army (pad: hold LB).", Pc = KeyOf(BattleSettings.ArmyKey, InputKey.G), Pad = InputKey.ControllerLLeft, Layer = Layer.Bumper },
            new Entry { Id = Ambush, Name = "Ambush", Description = "Take cover with your men and spring the ambush (pad: hold LT).", Pc = KeyOf(BattleSettings.AmbushKey, InputKey.O), Pad = InputKey.ControllerLRight, Layer = Layer.Trigger },
            new Entry { Id = SettlementMenu, Name = "Settlement menu", Description = "Show the town, castle, village or camp menu over the world: every button, even those with no place to walk to (pad: hold LT).", Pc = InputKey.Delete, Pad = InputKey.ControllerLUp, Layer = Layer.Trigger },
        };

        private static bool _registered;
        private static CweMapKeys _context;
        private static readonly Dictionary<string, Layer> Layers = new Dictionary<string, Layer>();

        public CweMapKeys() : base(CategoryId, 0, BattleSettings.PadKeys ? GameKeyContextType.AuxiliarySerializedAndShownInOptions : GameKeyContextType.Default)
        {
            bool pad = BattleSettings.PadKeys;   // (off: the keyboard keys alone, out of Options, as before)
            foreach (Entry e in Entries())
            {
                var keys = new List<Key> { new Key(e.Pc) };
                if (pad && e.Pad != InputKey.Invalid) keys.Add(new Key(e.Pad));
                RegisterHotKey(new HotKey(e.Id, CategoryId, keys));
                Layers[e.Id] = e.Layer;
            }
        }

        private static InputKey KeyOf(string name, InputKey fallback) =>
            System.Enum.TryParse(name, true, out InputKey k) && k != InputKey.Invalid ? k : fallback;

        public static void Register()
        {
            if (_registered) return;
            _registered = true;
            _context = new CweMapKeys();
            HotKeyManager.RegisterContext(_context, !BattleSettings.PadKeys);
            if (BattleSettings.PadKeys) AddTexts();
        }

        public static GameKeyContext Category { get { Register(); return _context; } }

        /// <summary>The names Options > Keys shows (str_hotkey_category_name / _name / _description by "category_id"; without them it
        /// shows the raw ids). The game text manager is reloaded with the language, so this runs again when a world opens.</summary>
        public static void AddTexts()
        {
            try
            {
                GameTextManager texts = Module.CurrentModule?.GlobalTextManager;
                if (texts == null) return;
                Set(texts, "str_hotkey_category_name", CategoryId, "Open world");
                foreach (Entry e in Entries())
                {
                    Set(texts, "str_hotkey_name", CategoryId + "_" + e.Id, e.Name);
                    Set(texts, "str_hotkey_description", CategoryId + "_" + e.Id, e.Description);
                }
            }
            catch (System.Exception e)
            {
                Log.Info($"keys: option texts not added: {e.GetType().Name}: {e.Message}");
            }
        }

        private static void Set(GameTextManager texts, string id, string variation, string text) =>
            texts.AddGameText(id).SetVariationWithId(variation, new TextObject("{=!}" + text), new List<GameTextManager.ChoiceTag>());

        /// <summary>The key was pressed this frame, read from the game's input as a whole (the mod's mission behaviours' way).</summary>
        public static bool Pressed(string id) => Pressed(id, null);

        /// <summary>The key is held now (keyboard keys only; a pad key with its layer), from the game's input as a whole.</summary>
        public static bool Down(string id)
        {
            HotKey hot = Find(id);
            if (hot == null) return false;
            foreach (Key key in hot.Keys)
            {
                if (key == null || key.InputKey == InputKey.Invalid) continue;
                if (key.IsControllerInput && !LayerHeld(id)) continue;
                if (Input.IsKeyDown(key.InputKey)) return true;
            }
            return false;
        }

        /// <summary>The key was pressed this frame in this layer's input (null: the game's input as a whole). A keyboard key is
        /// read as it is; a pad key only with the hold of its <see cref="Layer"/> and nothing else held.</summary>
        public static bool Pressed(string id, IInputContext input)
        {
            HotKey hot = Find(id);
            if (hot == null) return false;
            foreach (Key key in hot.Keys)
            {
                if (key == null || key.InputKey == InputKey.Invalid) continue;
                if (key.IsControllerInput && !LayerHeld(id)) continue;
                if (input != null ? input.IsKeyPressed(key.InputKey) : Input.IsKeyPressed(key.InputKey)) return true;
            }
            return false;
        }

        internal static HotKey Find(string id)
        {
            Register();
            return _context.GetHotKey(id);
        }

        /// <summary>The shoulders held are exactly this key's layer (LB for U / Y / G, LT for O, neither for the rest), and the order
        /// menu, whose formation select is the same D-pad, is not open.</summary>
        private static bool LayerHeld(string id)
        {
            if (Mission.Current != null && Mission.Current.IsOrderMenuOpen) return false;
            Layers.TryGetValue(id, out Layer want);
            bool bumper = Input.IsKeyDown(InputKey.ControllerLBumper), trigger = Input.IsKeyDown(InputKey.ControllerLTrigger);
            switch (want)
            {
                case Layer.Bumper: return bumper && !trigger;
                case Layer.Trigger: return trigger && !bumper;
                case Layer.Both: return trigger && bumper;
                default: return !bumper && !trigger;
            }
        }

        /// <summary>The key as the player has it now, for a message: the pad's (with its hold) while the pad is the active device, else the keyboard's.</summary>
        public static string Describe(string id) => Describe(id, Input.IsGamepadActive);

        /// <summary>The key's pad button (with its hold), or its keyboard key.</summary>
        public static string Describe(string id, bool pad)
        {
            HotKey hot = Find(id);
            if (hot == null) return id;
            foreach (Key key in hot.Keys)
            {
                if (key == null || key.InputKey == InputKey.Invalid || key.IsControllerInput != pad) continue;
                if (!pad) return key.InputKey.ToString();
                Layers.TryGetValue(id, out Layer layer);
                return (layer == Layer.Bumper ? "LB + " : layer == Layer.Trigger ? "LT + " : layer == Layer.Both ? "LB + LT + " : "") + PadName(key.InputKey);
            }
            return id;
        }

        private static string PadName(InputKey key)
        {
            switch (key)
            {
                case InputKey.ControllerLUp: return "D-pad up";
                case InputKey.ControllerLDown: return "D-pad down";
                case InputKey.ControllerLLeft: return "D-pad left";
                case InputKey.ControllerLRight: return "D-pad right";
                default: return key.ToString();
            }
        }

        /// <summary>The pad's keys in one line, for the start-up message (the keyboard's are CampRest.KeyList).</summary>
        public static string PadList => $"{Describe(Rest, true)} camp / wait, {Describe(OpenMap, true)} map, {Describe(AskScout, true)} where you are, {Describe(Notices, true)} notices, " +
                                        $"{Describe(Scouts, true)} scouts, {Describe(Army, true)} army, {Describe(Ambush, true)} ambush, {Describe(SettlementMenu, true)} settlement menu";
    }
}
