using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.Library;
using TaleWorlds.TwoDimension;

namespace CalradiaWorldEngine.Gameplay.QuestScroll
{
    /// <summary>
    /// The quests screen (J) as a medieval scroll (wishlist: "Quest log as a medieval scroll"). The native screen
    /// (SandBox GauntletQuestsScreen) loads the movie "QuestsScreen" on its QuestsVM; with quest_style=scroll (the
    /// default) the same layer loads "CweQuestScroll" (GUI/Prefabs) on the same view model instead: the native data,
    /// commands and links unchanged (selection, sorting, tracking, the stages and their links, the quest giver's
    /// encyclopedia page, Done), drawn as ink on parchment.
    /// - Parchment: the incidents screen's paper (MapIncidents\paper_texture_tile_colored, sprite category
    ///   ui_map_incidents) over a parchment-coloured base, so the scroll stays legible if the sprite is missing; the
    ///   seal is the kingdom screen's (SPKingdom\king_seal, ui_kingdom). Both categories are loaded with the screen and
    ///   unloaded after it if they were not loaded before.
    /// - Ink and pencil: CweInkWidget (rules, strike-throughs for finished quests, ticks, pencil tallies of progress).
    /// - Any failure to load the scroll falls back to the native movie.
    /// </summary>
    internal static class QuestScrollPatch
    {
        public const string Movie = "CweQuestScroll";
        private static readonly string[] Categories = { "ui_map_incidents", "ui_kingdom" };
        private static readonly List<SpriteCategory> Loaded = new List<SpriteCategory>();
        [ThreadStatic] private static bool _inside;
        private static bool _applied;

        /// <summary>How many times the scroll was shown (tests).</summary>
        public static int Shown { get; private set; }
        public static string LastError { get; private set; }

        public static void Apply(Harmony h)
        {
            if (_applied || h == null) return;
            _applied = true;
            QuestScribe.Apply(h);   // quest_scribe / quest_seals: the notes' wording, lord and notable seals
            var target = AccessTools.Method(typeof(GauntletLayer), nameof(GauntletLayer.LoadMovie), new[] { typeof(string), typeof(ViewModel) });
            var deactivate = AccessTools.Method(AccessTools.TypeByName("SandBox.GauntletUI.GauntletQuestsScreen"), "TaleWorlds.Core.IGameStateListener.OnDeactivate");
            try
            {
                if (target != null) h.Patch(target, prefix: new HarmonyMethod(typeof(QuestScrollPatch), nameof(LoadMoviePrefix)));
                if (deactivate != null) h.Patch(deactivate, postfix: new HarmonyMethod(typeof(QuestScrollPatch), nameof(DeactivatePostfix)));
                Log.Info($"quest scroll: patched (LoadMovie {target != null}, quests screen close {deactivate != null})");
            }
            catch (Exception e)
            {
                Log.Info("quest scroll: patching failed: " + e.Message);
            }
        }

        private static bool LoadMoviePrefix(GauntletLayer __instance, string movieName, ViewModel dataSource, ref GauntletMovieIdentifier __result)
        {
            if (_inside || movieName != "QuestsScreen" || BattleSettings.QuestStyle != "scroll") return true;
            if (!File.Exists(Path.Combine(ModulePaths.Own, "GUI", "Prefabs", Movie + ".xml")))
            {
                LastError = "the scroll prefab is not in the module";
                return true;
            }
            _inside = true;
            try
            {
                LoadCategories();
                __result = __instance.LoadMovie(Movie, dataSource);
                Shown++;
                Log.Info("quest scroll: the quests screen shown as a scroll");
                return false;
            }
            catch (Exception e)
            {
                LastError = $"{e.GetType().Name}: {e.Message}";
                Log.Info("quest scroll: the scroll failed, native screen instead: " + LastError);
                return true;
            }
            finally
            {
                _inside = false;
            }
        }

        private static void LoadCategories()
        {
            foreach (string name in Categories)
            {
                try
                {
                    SpriteCategory c = UIResourceManager.SpriteData.SpriteCategories.TryGetValue(name, out SpriteCategory have) ? have : null;
                    if (c != null && c.IsLoaded) continue;
                    c = UIResourceManager.LoadSpriteCategory(name);
                    if (c != null) Loaded.Add(c);
                }
                catch (Exception e)
                {
                    Log.Info($"quest scroll: sprite category {name}: {e.Message}");
                }
            }
        }

        private static void DeactivatePostfix()
        {
            foreach (SpriteCategory c in Loaded)
            {
                try { c.Unload(); } catch (Exception) { }
            }
            Loaded.Clear();
        }
    }
}
