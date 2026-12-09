using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CharacterCreationContent;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Start
{
    /// <summary>
    /// A new sandbox campaign starts as natively: the intro, then the native character creation (culture, face, the
    /// parents-childhood-youth-adulthood menus, banner, clan name, review) -- and its choices are the hero the world
    /// spawns (culture, looks, equipment, skills) and where it starts (the culture's starting point). When it is over
    /// the open world opens over the map (<c>open_world_on_new_campaign</c>, default 1) instead of leaving the player on
    /// the campaign map until Ctrl+O. Test launches (autotest.txt) open the world themselves.
    /// </summary>
    public class NewCampaignStart : CampaignBehaviorBase
    {
        private static bool _pendingOpen;
        private static float _mapFor;

        public override void RegisterEvents()
        {
            CampaignEvents.OnCharacterCreationIsOverEvent.AddNonSerializedListener(this, OnCharacterCreationIsOver);
        }

        public override void SyncData(IDataStore dataStore)
        {
        }

        private static void OnCharacterCreationIsOver(int pass)
        {
            if (pass != 9) return;   // (dispatched once per priority, 0-9: after every native listener)
            Log.Info($"start: character creation over -- {Hero.MainHero?.Name} of the {Hero.MainHero?.Culture?.Name}, party at map {TaleWorlds.CampaignSystem.Party.MobileParty.MainParty?.Position.ToVec2()}");
            // window_guard: a culture's starting point beyond the land a window world holds is the start settlement's gate (tests too: a test's own
            // start comes after this, and play:chargen_window starts where this leaves the party).
            try { WindowStart.NewCampaign(); }
            catch (Exception e) { Log.Info($"window: the new game's start failed: {e.GetType().Name}: {e.Message}"); }
            if (AutoTest.Enabled || !BattleSettings.OpenWorldOnNewCampaign) return;
            _pendingOpen = true;
            _mapFor = 0f;
        }

        /// <summary>GameplayHost.OnApplicationTick: the world opens once the map has been up a moment (the state change
        /// and its first pop-ups settle).</summary>
        public static void Tick(float dt)
        {
            if (!_pendingOpen) return;
            if (Campaign.Current == null) { _pendingOpen = false; return; }
            if (Mission.Current != null || !(Game.Current?.GameStateManager.ActiveState is MapState) || Campaign.Current.CurrentMenuContext != null)
            {
                _mapFor = 0f;
                return;
            }
            if ((_mapFor += dt) < 1f) return;
            _pendingOpen = false;
            try
            {
                Log.Info("start: a new campaign -- opening the open world where the party starts");
                LivingWorld.OpenWorldMission();
            }
            catch (Exception e)
            {
                Log.Info("start: opening the open world failed: " + e, onScreen: true);
            }
        }
    }

    /// <summary>
    /// Tests (play:chargen): drives the native character creation stage by stage the way its screens do, with choices
    /// that are NOT the defaults -- a culture other than the first, the culture's other face, the last option of every
    /// narrative menu -- and records them, so the world can be checked against them.
    /// </summary>
    public static class ChargenDriver
    {
        public static string Culture;
        public static BodyProperties Face;
        public static readonly List<string> Choices = new List<string>();
        public static int SkillsBefore = -1;
        public static bool Done;
        public static string Failure;

        /// <summary>One step a call (the screens rebuild their views on each stage change); true when creation is over.</summary>
        public static bool Step(CharacterCreationState cc)
        {
            try
            {
                CharacterCreationManager m = cc.CharacterCreationManager;
                CharacterCreationStageBase stage = m.CurrentStage;
                if (stage == null) return false;   // the first stage activates with the state
                if (SkillsBefore < 0) SkillsBefore = SkillSum();
                switch (stage)
                {
                    case CharacterCreationCultureStage _:
                    {
                        var cultures = m.CharacterCreationContent.GetCultures().ToList();
                        // "culture:<id>" on the launch line (play:chargen_window): that one, as a player would pick it. Otherwise not the first one
                        // listed (the default the screen pre-selects), and one with a starting point.
                        string asked = AutoTest.Arguments?.FirstOrDefault(a => a.StartsWith("culture:", StringComparison.Ordinal))?.Substring(8);
                        CultureObject c = (asked != null ? cultures.FirstOrDefault(x => x.StringId == asked) : null)
                                          ?? cultures.Skip(1).FirstOrDefault(x => x.StartingPoint.IsNonZero()) ?? cultures.Last();
                        if (asked != null && c.StringId != asked) Log.Info($"chargen: no culture {asked} on the screen; {c.StringId} instead");
                        if (c.DefaultCharacterCreationBodyProperty != null)
                        {
                            CharacterObject.PlayerCharacter.UpdatePlayerCharacterBodyProperties(c.DefaultCharacterCreationBodyProperty.BodyPropertyMax, CharacterObject.PlayerCharacter.Race, CharacterObject.PlayerCharacter.IsFemale);
                        }
                        Hero.MainHero.Culture = c;
                        m.CharacterCreationContent.SetSelectedCulture(c, m);
                        Culture = c.StringId;
                        Log.Info($"chargen: culture {c.StringId} (of {string.Join(", ", cultures.Select(x => x.StringId))})");
                        m.NextStage();
                        break;
                    }
                    case CharacterCreationFaceGeneratorStage _:
                    {
                        // The culture's other end of its face range: a face no default start has.
                        CultureObject c = Hero.MainHero.Culture;
                        BodyProperties face = c.DefaultCharacterCreationBodyProperty != null
                            ? c.DefaultCharacterCreationBodyProperty.BodyPropertyMin
                            : CharacterObject.PlayerCharacter.GetBodyPropertiesMin();
                        CharacterObject.PlayerCharacter.UpdatePlayerCharacterBodyProperties(face, CharacterObject.PlayerCharacter.Race, CharacterObject.PlayerCharacter.IsFemale);
                        Face = Hero.MainHero.BodyProperties;
                        Log.Info($"chargen: face {Face.StaticProperties.KeyPart1:X16}..., age {Hero.MainHero.Age:F0}");
                        m.NextStage();
                        break;
                    }
                    case CharacterCreationNarrativeStage _:
                    {
                        m.StartNarrativeStage();
                        for (int guard = 0; guard < 20 && m.CurrentMenu != null; guard++)
                        {
                            var options = m.GetSuitableNarrativeMenuOptions().ToList();
                            if (options.Count > 0)
                            {
                                NarrativeMenuOption pick = options.Last();
                                m.OnNarrativeMenuOptionSelected(pick);
                                Choices.Add($"{m.CurrentMenu.StringId}: {pick.Text}");
                            }
                            if (!m.TrySwitchToNextMenu()) break;
                        }
                        Log.Info($"chargen: background -- {string.Join("; ", Choices)}");
                        m.NextStage();
                        break;
                    }
                    default:
                        // Banner, clan name, review, options: as offered. The last one applies the final effects (culture,
                        // the menus' skills, attributes, traits, equipment, the starting point) and finishes the state.
                        Log.Info($"chargen: {stage.GetType().Name} as offered");
                        m.NextStage();
                        break;
                }
                if (!(Game.Current.GameStateManager.ActiveState is CharacterCreationState))
                {
                    Done = true;
                    Log.Info($"chargen: over -- {Hero.MainHero.Name}, {Hero.MainHero.Culture.StringId}, skills {SkillsBefore} -> {SkillSum()}, party at map {TaleWorlds.CampaignSystem.Party.MobileParty.MainParty.Position.ToVec2()}");
                    return true;
                }
                return false;
            }
            catch (Exception e)
            {
                Failure = $"{e.GetType().Name}: {e.Message}";
                Log.Info($"chargen: driving the creation failed: {e}");
                cc.FinalizeCharacterCreationState();
                return true;
            }
        }

        public static int SkillSum() => Hero.MainHero == null ? 0 : Game.Current.ObjectManager.GetObjectTypeList<SkillObject>().Sum(s => Hero.MainHero.GetSkillValue(s));
    }
}
