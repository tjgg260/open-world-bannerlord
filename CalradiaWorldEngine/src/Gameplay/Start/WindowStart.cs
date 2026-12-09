using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Logic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Start
{
    /// <summary>
    /// battle_settings window_guard (0): the hero is never put beyond the land a window world holds (Logic/WindowRules has the rule and why).
    /// <list type="bullet">
    /// <item>A new campaign (NewCampaignStart, once character creation is over): a culture's starting point beyond the land puts the party at the start
    /// settlement's gate before the world opens. Story mode is left to its tutorial; the open-world guard below catches it when the world opens.</item>
    /// <item>The world opening (LivingWorld.OpenWorldMission: a new game, a load, Ctrl+O, tests): a free party beyond the land is moved there, with one
    /// line on screen; a save from another version of the world says so.</item>
    /// <item>The hero's spawn (OpenWorldPlayer): a spawn point beyond the land is the start's gate (a captive, an army member, a ship at sea).</item>
    /// <item>A captor beyond the land (CaptivityPresence) holds the prisoner where he stands; an army marching out of it (ArmyMembership) lets the player go,
    /// with no desertion.</item>
    /// </list>
    /// </summary>
    public static class WindowStart
    {
        public static bool On => BattleSettings.WindowGuard;

        private static string _boxScene;
        private static WindowBox _box;

        /// <summary>The land of this world's scene (its .xscene terrain), read once per world; null when unknown (then all is land).</summary>
        public static WindowBox Box
        {
            get
            {
                string scene = LivingWorld.Scene;
                if (_boxScene == scene) return _box;
                _boxScene = scene;
                _box = null;
                string file = System.IO.Path.Combine(WorldData.Root, "SceneObj", scene, "scene.xscene");
                try
                {
                    if (System.IO.File.Exists(file))
                        using (var r = new System.IO.StreamReader(file)) _box = WindowRules.ReadTerrain(r);
                }
                catch (Exception e) { Log.Info($"window: reading {scene}'s terrain failed: {e.GetType().Name}: {e.Message}"); }
                Vec2 m0 = LivingWorld.SceneToMap(new Vec2(_box?.X0 ?? 0f, _box?.Y0 ?? 0f)), m1 = LivingWorld.SceneToMap(new Vec2(_box?.X1 ?? 0f, _box?.Y1 ?? 0f));
                Log.Info(_box == null ? $"window: {scene} has no terrain element to read ({file}): every place counts as land"
                                      : $"window: {scene}'s land is scene {_box} (map {m0.x:F1},{m0.y:F1} to {m1.x:F1},{m1.y:F1}), a hero kept {WindowRules.Rim:F0} m in from its edge");
                return _box;
            }
        }

        /// <summary>Whether a scene point is in the land (always, with the switch off or the land unknown).</summary>
        public static bool Inside(Vec2 scene) => !On || WindowRules.Inside(Box, scene.x, scene.y);

        /// <summary>Tests (play:chargen_window): what the new-game rule did.</summary>
        public static Vec2 NativeStartMap = Vec2.Invalid;
        public static bool NewGameMoved;
        public static int Moves;
        public static string LastLine;
        public static string StartWhy;

        /// <summary>The start settlement of this world (window_start, else the town nearest the land's middle); null when none is in the land.</summary>
        public static Settlement Start()
        {
            WindowBox b = Box;
            var sites = new List<StartSite>();
            var settlements = new List<Settlement>();
            foreach (Settlement s in Settlement.All)
            {
                if (!(s.IsTown || s.IsCastle || s.IsVillage)) continue;
                Vec2 g = LivingWorld.MapToScene(s.GatePosition.ToVec2());
                sites.Add(new StartSite(s.StringId, s.Name?.ToString() ?? s.StringId, s.IsTown, g.x, g.y));
                settlements.Add(s);
            }
            int i = WindowRules.PickStart(b, BattleSettings.WindowStartSettlement, sites, out string why);
            StartWhy = why;
            return i < 0 ? null : settlements[i];
        }

        /// <summary>The start's gate in scene metres, facing the town; false when there is none.</summary>
        public static bool StartScene(out Vec2 at, out Vec2 facing, out string name)
        {
            Settlement s = Start();
            at = Vec2.Invalid;
            facing = new Vec2(0f, 1f);
            name = s?.Name?.ToString();
            if (s == null) return false;
            at = LivingWorld.MapToScene(s.GatePosition.ToVec2());
            Vec2 c = LivingWorld.MapToScene(s.Position.ToVec2());
            WindowRules.Facing(at.x, at.y, c.x, c.y, out float dx, out float dy);
            facing = new Vec2(dx, dy);
            return true;
        }

        private static bool IsStoryMode() => Game.Current?.GameType?.GetType().Name.IndexOf("StoryMode", StringComparison.Ordinal) >= 0;

        /// <summary>NewCampaignStart, character creation over (after every native listener): a start beyond the land is the start settlement's gate.</summary>
        public static void NewCampaign()
        {
            NewGameMoved = false;
            MobileParty mp = MobileParty.MainParty;
            if (!On || mp == null) return;
            NativeStartMap = mp.Position.ToVec2();
            Vec2 at = LivingWorld.MapToScene(NativeStartMap);
            if (WindowRules.Inside(Box, at.x, at.y))
            {
                Log.Info($"window: a new game starts in the land, at map ({NativeStartMap.x:F1},{NativeStartMap.y:F1}) = scene ({at.x:F0},{at.y:F0})");
                return;
            }
            if (IsStoryMode())
            {
                Log.Info($"window: a story-mode start at map ({NativeStartMap.x:F1},{NativeStartMap.y:F1}) is beyond the land; left to the tutorial (the world's opening moves it)");
                return;
            }
            Settlement s = Start();
            if (s == null)
            {
                Log.Info($"window: a new game starts beyond the land at scene ({at.x:F0},{at.y:F0}) and no settlement is in it: left there");
                return;
            }
            mp.Position = s.GatePosition;
            NewGameMoved = true;
            Moves++;
            Log.Info($"window: the {Hero.MainHero?.Culture?.Name} starting point map ({NativeStartMap.x:F1},{NativeStartMap.y:F1}) = scene ({at.x:F0},{at.y:F0}) is beyond the land ({Box}); " +
                     $"the party starts at {s.Name}'s gate, map {s.GatePosition.ToVec2()} ({StartWhy})");
        }

        private static string _pendingLine;

        /// <summary>LivingWorld.OpenWorldMission, before anything opens: a free party beyond the land is moved to the start (one line on screen); false
        /// refuses the opening (the party in a settlement beyond the land that it could not be taken out of).</summary>
        public static bool BeforeOpen()
        {
            string otherWorld = Save.OpenWorldSaveBehavior.TakeOtherWorld();
            if (!On) return true;
            MobileParty mp = MobileParty.MainParty;
            if (mp == null) return true;
            WindowBox b = Box;
            Vec3? pending = Save.OpenWorldSaveBehavior.PendingSpawn;
            if (pending != null && !WindowRules.Inside(b, pending.Value.x, pending.Value.y))
            {
                Log.Info($"window: the saved spot scene ({pending.Value.x:F0},{pending.Value.y:F0}) is beyond the land; the party's place instead");
                Save.OpenWorldSaveBehavior.DropSpawn();
                pending = null;
            }
            Vec2 at = LivingWorld.MapToScene(mp.Position.ToVec2());
            bool inside = pending != null || WindowRules.Inside(b, at.x, at.y);
            bool free = !PlayerCaptivity.IsCaptive && mp.AttachedTo == null;
            if (inside || !free)
            {
                if (otherWorld != null) Say(WindowRules.LineOtherWorld(StartName(), false), $"a save from {otherWorld}");
                if (!inside) Log.Info($"window: the party is beyond the land at scene ({at.x:F0},{at.y:F0}) but not free to move ({(PlayerCaptivity.IsCaptive ? "a prisoner" : "in an army")}): the hero's spawn is kept in the land");
                return true;
            }
            Settlement s = Start();
            if (s == null)
            {
                Log.Info($"window: the party is beyond the land at scene ({at.x:F0},{at.y:F0}) and no settlement is in it: opened there");
                return true;
            }
            if (mp.CurrentSettlement != null)
            {
                Settlement held = mp.CurrentSettlement;
                try
                {
                    if (PlayerEncounter.Current != null)
                    {
                        PlayerEncounter.LeaveSettlement();
                        PlayerEncounter.Finish(true);
                    }
                    else TaleWorlds.CampaignSystem.Actions.LeaveSettlementAction.ApplyForParty(mp);
                    if (Campaign.Current.CurrentMenuContext != null) GameMenu.ExitToLast();
                }
                catch (Exception e) { Log.Info($"window: leaving {held.Name} failed: {e.GetType().Name}: {e.Message}"); }
                if (mp.CurrentSettlement != null)
                {
                    Say(WindowRules.LineInSettlement(s.Name.ToString(), held.Name.ToString()), "refused", now: true);
                    return false;
                }
                Log.Info($"window: the party left {held.Name} (beyond the land) for the start");
            }
            mp.Position = s.GatePosition;
            Moves++;
            Log.Info($"window: the party stood beyond the land at map {LivingWorld.SceneToMap(at)} = scene ({at.x:F0},{at.y:F0}); moved to {s.Name}'s gate, map {s.GatePosition.ToVec2()} ({StartWhy})");
            Say(otherWorld != null ? WindowRules.LineOtherWorld(s.Name.ToString(), true) : WindowRules.LineBeyond(s.Name.ToString()), otherWorld != null ? $"a save from {otherWorld}" : "beyond the land");
            return true;
        }

        private static string StartName() => Start()?.Name?.ToString() ?? "the valley";

        private static void Say(string line, string why, bool now = false)
        {
            LastLine = line;
            Log.Info($"window: on screen ({why}): \"{line}\"");
            if (now) InformationManager.DisplayMessage(new InformationMessage(line));
            else _pendingLine = line;   // shown once the world's loading screen is down (a message under it is never seen)
        }

        /// <summary>OpenWorldPlayer, each tick: the line waiting for the loading screen to go.</summary>
        public static void Tick()
        {
            if (_pendingLine == null) return;
            bool loading = true;
            try { loading = TaleWorlds.Engine.LoadingWindow.IsLoadingWindowActive; } catch { }
            if (loading) return;
            InformationManager.DisplayMessage(new InformationMessage(_pendingLine));
            _pendingLine = null;
        }

        /// <summary>OpenWorldPlayer, every spawn of the hero: a point beyond the land is the start's gate. True when it moved the point.</summary>
        public static bool KeepSpawn(ref Vec2 at, ref Vec2 facing, string what)
        {
            if (Inside(at)) return false;
            if (!StartScene(out Vec2 gate, out Vec2 face, out string name)) return false;
            Log.Info($"window: {what} at scene ({at.x:F0},{at.y:F0}) is beyond the land; the hero is put at {name}'s gate ({gate.x:F0},{gate.y:F0})");
            at = gate;
            facing = face;
            Moves++;
            return true;
        }

        /// <summary>ArmyMembership: true when the army (at this scene point) has left the land; the player is then let go, with no desertion.</summary>
        public static bool ArmyBeyond(Vec2 armyAt) => !Inside(armyAt);

        /// <summary>ArmyMembership, the army beyond the land: out of it, with no mark against the player (an enlisted soldier's service ends as an army's end does).</summary>
        public static void LeaveArmyBeyond(MobileParty mp, Vec2 armyAt)
        {
            Log.Info($"window: the army is beyond the land at scene ({armyAt.x:F0},{armyAt.y:F0}); the player stays behind and leaves it (no desertion)");
            var enlist = Enlisted.EnlistBehavior.Instance;
            if (enlist != null && enlist.Record != null) enlist.Leave(Enlisted.LeaveCause.ArmyEnded, false);
            if (mp.Army != null)
            {
                Enlisted.EnlistBehavior.ExitArmyMenu();
                mp.Army = null;
            }
            Say(WindowRules.LineArmyBeyond(StartName()), "the army left the land", now: true);
        }
    }
}
