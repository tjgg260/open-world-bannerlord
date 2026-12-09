using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Pacing;
using CalradiaWorldEngine.Gameplay.Wildlife;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>"play:things_wolves" (wildlife_wolves as shipped): a night in the wild on foot, nothing forced. The stage: wild
        /// forest or plain (1.6 km from any town or castle, 700 m from a village), 23:00. First with wildlife_wolves=0: two minutes
        /// and no pack may come. Then on: a pack must come by itself (the 20 s rolls; no SpawnPack, no PackTimeScale); real arrows
        /// flown at its nearest wolves until it breaks (three hits or two dead, by its own rule) or two are down; a dead wolf skinned
        /// by the use key. Asserts: no pack with the switch off; a pack by itself with it on; wolves hit and killed by arrows in the
        /// air; the pack gone by its own rule; a hide from the carcass.</summary>
        private IEnumerable<float> ThingsWolves()
        {
            WildlifeLogic w = WildlifeLogic.Instance;
            if (w == null) { Fail("WildlifeLogic MISSING"); yield break; }
            Vec2? wild = FindSpot(_world.MainAgent.Position.AsVec2, 9000f, p =>
            {
                TerrainType t = WildlifeLogic.TerrainAt(p);
                return (t == TerrainType.Forest || t == TerrainType.Plain || t == TerrainType.Steppe) && FortFar(p, 1600f) && VillageFar(p, 700f);
            });
            if (wild == null) { Fail("no wild ground within 9 km"); yield break; }
            CampaignTicker.ForcedHour = 23f;
            _world.MainAgent.TeleportToPosition(Ground(wild.Value));
            yield return 2f;
            foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;   // (down in the wild, not at the town gate)
            Record($"  wild ground at ({wild.Value.x:F0},{wild.Value.y:F0}), {WildlifeLogic.TerrainAt(wild.Value)}");

            // Switched off: no pack.
            BattleSettings.Override("wildlife_wolves", "0");
            int packs0 = w.Packs;
            for (int i = 0; i < 120; i++) yield return 1f;
            Check(w.Packs == packs0 && w.Pack == null, $"with wildlife_wolves=0 no pack in two minutes of wild night ({w.Packs - packs0})");

            // On: a pack comes by itself.
            // (Run 20261124_194505: play:hunting's last pack, in the same run, left its 10 min pause running into this word's five minutes. A pack
            // a test word sets on itself no longer pauses the night's own (wildlife_packs_come: PackRules.Pauses), so nothing is cleared here: the 20 s
            // rolls go on by themselves, as a player's would. vc6 run 20261125_014037 failed this word on "forced steps: ClearPackCooldownForTest".)
            BattleSettings.Override("wildlife_wolves", "1");
            for (int i = 0; i < 300 && w.Pack == null; i++) yield return 1f;
            Check(w.Pack != null && w.Packs > packs0, $"a pack came by itself (wildlife_packs_come {(BattleSettings.WildlifePacksCome ? 1 : 0)}): {w.LastPack} ({w.PackReport})");
            if (w.Pack == null) { CampaignTicker.ForcedHour = -1f; yield break; }
            WildlifeLogic.Group pack = w.Pack;
            int attacks0 = w.PackAttacks, kills0 = w.Kills, hits0 = w.PlayerHits;
            for (int i = 0; i < 40 && pack.Members.Count(a => a.IsActive()) == 0; i++) yield return 0.5f;   // (its wolves come in out of view a moment later)
            foreach (float s in ThingsShots.Take("wolves", pack.Centre, Record)) yield return s;
            ItemObject arrows = MBObjectManager.Instance.GetObject<ItemObject>("default_arrows");
            if (arrows == null) { Fail("no arrows item"); yield break; }
            // let it close in first, as a pack does (it comes to ~70 m, then circles or goes in)
            for (int i = 0; i < 60 && pack.Members.Where(a => a.IsActive()).All(a => (a.Position - _world.MainAgent.Position).Length > 80f); i++) yield return 1f;
            int shots = 0;
            // (vc7 run 20261125_094441: 22 arrows, three hits on two wolves -- 23, then 26 and 25 -- and the pack ran on its third hit with the nearer wolf at 9 hp.
            // A wolf has 60 hp and an arrow takes 23-26 of it, so a kill is three hits on ONE wolf. An archer keeps to the beast he has hit, as the word now does:
            // the mark is kept while it lives and stays within reach, and changes only then.)
            Agent mark = null;
            for (int i = 0; i < 40 && w.Pack == pack && pack.Members.Count(a => a.IsActive()) > 0 && w.Kills - kills0 < 2; i++)
            {
                Agent me = _world.MainAgent;
                if (me == null) break;
                if (mark == null || !mark.IsActive() || (mark.Position - me.Position).Length > Logic.ArrowAim.Reach)
                    mark = pack.Members.Where(a => a.IsActive() && (a.Position - me.Position).Length <= Logic.ArrowAim.Reach).OrderBy(a => (a.Position - me.Position).LengthSquared).FirstOrDefault();
                if (mark == null) { yield return 1f; continue; }
                AimedArrow(me, mark, 1.0f);   // (as from a hunting bow, led and held over for the drop; AddCustomMissile's arrows carry no bow damage)
                shots++;
                yield return 1.2f;
            }
            string killed = w.Kills > kills0 ? w.LastKill : "no kill";
            Record($"  {shots} arrows; bites {w.PackAttacks - attacks0}; kills {w.Kills - kills0} ({killed}); hits {w.PlayerHits - hits0}; wolves that stood 10 s without a step {w.WolvesStill} of {pack.Size}; orders off the navmesh: {w.ScriptOffMesh} dropped, {w.ScriptMended} sent to a nearer point");
            Check(w.Kills > kills0 && w.LastKill.Contains("wolf") && w.LastKill.Contains(" with a "), $"a wolf killed with an arrow in the air: {killed}");
            for (int i = 0; i < 60 && w.Pack == pack; i++) yield return 1f;
            Check(w.Pack != pack, $"the pack broke and went by its own rule ({w.LastPack})");

            // The hide.
            Vec3? body = w.NearestCarcass(_world.MainAgent.Position, 250f);
            if (body == null) { Fail("no wolf carcass"); }
            else
            {
                foreach (float s in Glide(new List<Vec2> { body.Value.AsVec2 + new Vec2(1.2f, 0f) }, 6f, () => false, 40f)) yield return s;
                yield return 1.5f;
                int hides0 = MobileParty.MainParty.ItemRoster.GetItemNumber(DefaultItems.Hides), butchered0 = w.Butchered;
                SimInput sim = SimInput.Install();
                sim.Gamepad = false;
                sim.KeyboardMouse = true;
                sim.Press(Bound(Combat, 13, false), 2);
                for (int i = 0; i < 20 && w.Butchered == butchered0; i++) yield return 0.5f;
                Check(w.Butchered > butchered0 && MobileParty.MainParty.ItemRoster.GetItemNumber(DefaultItems.Hides) > hides0,
                      $"the wolf skinned by the use key: \"{w.LastButcher}\"; hides {hides0} -> {MobileParty.MainParty.ItemRoster.GetItemNumber(DefaultItems.Hides)}");
            }
            CampaignTicker.ForcedHour = -1f;
        }
    }
}
