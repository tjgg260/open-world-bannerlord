using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using WindowRules = CalradiaWorldEngine.Gameplay.Logic.WindowRules;
using WindowBox = CalradiaWorldEngine.Gameplay.Logic.WindowBox;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:chargen_window (window_guard; the audit's gap1/gap4 sev-1): a real new game on a window world, started the way a player starts one.
        /// Run as "livingnew native 1 play:chargen_window culture:empire set:window_guard=1" (and culture:vlandia): "native" means no test move to a
        /// gate; the native character creation is driven stage by stage (ChargenDriver) with the culture asked for, and the world opens where that leaves
        /// the party. Empire's starting point (776,280) lies 17.6 km beyond the valley's edge, Vlandia's (305,414) half a kilometre west of Sargot.
        /// Checks: the creation went through with that culture; the player stands in the valley's land, on its walkable ground; a start beyond the land
        /// opened at the start settlement's gate (window_start), one in it at the culture's own point; the party's map place follows the player. With
        /// window_guard=0 the same word shows the defect (Empire stands beyond the land).
        /// </summary>
        private IEnumerable<float> ChargenWindow()
        {
            bool guard = BattleSettings.WindowGuard;
            Record($"  window_guard {(guard ? 1 : 0)} as launched, window_start {BattleSettings.WindowStartSettlement}");
            string asked = null;
            foreach (string a in AutoTest.Arguments) if (a.StartsWith("culture:", StringComparison.Ordinal)) asked = a.Substring(8);
            Check(Start.ChargenDriver.Done && Start.ChargenDriver.Failure == null,
                  $"native character creation went through every stage: culture {Start.ChargenDriver.Culture}{(Start.ChargenDriver.Failure != null ? $", FAILED: {Start.ChargenDriver.Failure}" : "")}");
            Hero hero = Hero.MainHero;
            CultureObject culture = hero.Culture;
            Check(asked == null || culture?.StringId == asked, $"the culture asked for: {asked ?? "(none asked)"}, the hero's {culture?.StringId}");
            WindowBox box = Start.WindowStart.Box;
            Record($"  the world's land: scene {(box == null ? "unknown" : box.ToString())}, a hero kept {WindowRules.Rim:F0} m in from its edge");
            Vec2 nativeMap = culture != null && culture.StartingPoint.IsNonZero() ? culture.StartingPoint.ToVec2() : Vec2.Invalid;
            Vec2 nativeScene = nativeMap.IsValid ? LivingWorld.MapToScene(nativeMap) : Vec2.Invalid;
            bool nativeInside = nativeMap.IsValid && WindowRules.Inside(box, nativeScene.x, nativeScene.y);
            Record(nativeMap.IsValid
                ? $"  the {culture.Name} starting point: map ({nativeMap.x:F1},{nativeMap.y:F1}) = scene ({nativeScene.x:F0},{nativeScene.y:F0}), {(nativeInside ? "in the land" : "BEYOND the land")}"
                : $"  {culture?.Name} has no starting point");
            if (Start.WindowStart.NativeStartMap.IsValid)
                Record($"  where creation left the party: map ({Start.WindowStart.NativeStartMap.x:F1},{Start.WindowStart.NativeStartMap.y:F1}); moved before the world opened: {(Start.WindowStart.NewGameMoved ? "yes" : "no")}");
            yield return 2f;
            Agent me = _world.MainAgent;
            Check(me != null && me.IsActive(), "the player has an agent");
            if (me == null) yield break;
            Vec2 at = me.Position.AsVec2;
            Check(WindowRules.Inside(box, at.x, at.y), $"the player stands in the valley's land: scene ({at.x:F0},{at.y:F0})");
            bool hasGate = Start.WindowStart.StartScene(out Vec2 gate, out _, out string startName);
            if (nativeMap.IsValid && nativeInside)
            {
                float off = (at - nativeScene).Length;
                Check(off < 400f && !Start.WindowStart.NewGameMoved, $"a start in the land is kept: the world opened {off:F0} m from the {culture.Name} starting point, moved {(Start.WindowStart.NewGameMoved ? "yes" : "no")}");
            }
            else if (hasGate)
            {
                float off = (at - gate).Length;
                Check(off < 60f, $"a start beyond the land opens at {startName}'s gate ({Start.WindowStart.StartWhy}): the player {off:F0} m from it");
            }
            // On the walkable ground: a navmesh face under the feet and the feet on the terrain (beyond the land there is neither).
            var face = PathFaceRecord.NullFaceRecord;
            _world.Scene.GetNavMeshFaceIndex(ref face, me.Position, true);
            float ground = _world.Scene.GetTerrainHeight(at, true);
            Check(face.IsValid() && Math.Abs(me.Position.z - ground) < 3f,
                  $"on walkable ground: navmesh face {(face.IsValid() ? "found" : "NONE")}, feet {me.Position.z - ground:F1} m over the terrain");
            // A few seconds of play: the party's map place follows the player, and the frames (recorded, not judged: the first seconds load the town).
            CampaignTicker.TestWorstWallMs = 0;
            yield return 5f;
            me = _world.MainAgent;
            if (me == null) yield break;
            Vec2 party = LivingWorld.MapToScene(MobileParty.MainParty.Position.ToVec2());
            float lag = (party - me.Position.AsVec2).Length;
            Check(lag < 40f, $"the party's map place follows the player: {lag:F0} m off");
            Record($"  worst frame over the first 5 s: {CampaignTicker.TestWorstWallMs:F0} ms; window moves this game {Start.WindowStart.Moves}; last line on screen: {Start.WindowStart.LastLine ?? "(none)"}");
            Check(WorldRunning(), "world running");
        }
    }
}
