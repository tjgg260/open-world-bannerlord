using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Aftermath;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View;

namespace CalradiaWorldEngine.Gameplay.Camp
{
    /// <summary>
    /// R-143 camp_medic_tent (tools/design/AFTERMATH.md): a camp carrying <see cref="AftermathRules.MedicMinWounded"/> wounded or
    /// more pitches Persistent Bannerlord's surgeon's tent (pb_medic_tent: a Vlandian tent with a blood decal, a washtub and a
    /// mead tub) beyond the tent lines, its door to the street, and its wounded lie before it in two rows of three (posed visuals
    /// of the party's own wounded troops in native's dungeon prisoner's lying and sleeping cycles: no agents, no AI). The tent is
    /// one more of the camp's props (placed and struck unseen with them); the wounded are laid and lifted the same way.
    /// </summary>
    public partial class AiCamps
    {
        public static int MedicTents { get; private set; }
        public static int WoundedLaid { get; private set; }

        private static ActionIndexCache[] _lying;
        // (At first use, not in a static initialiser: the action caches are -1 before the engine has its actions, HOTFIX row 51.)
        private static ActionIndexCache[] Lying => _lying ?? (_lying = new[]
        {
            ActionIndexCache.Create("act_dungeon_prisoner_lay_cycle"), ActionIndexCache.Create("act_dungeon_prisoner_sleep_cycle"),
        });

        /// <summary>At the pitch: the tent and its wounded planned, if the party has the wounded and the ground takes it.</summary>
        private void PlanMedic(Site site, MobileParty p, Vec2 centre, Vec2 along)
        {
            if (!BattleSettings.CampMedicTent || !BattleSettings.PbAssets || !GameEntity.PrefabExists("pb_medic_tent")) return;
            int wounded = p.MemberRoster.TotalWounded;
            if (!AftermathRules.MedicTent(wounded)) return;
            Vec2 right = along.RightVec();
            foreach (float side in new[] { 1f, -1f })
            {
                Vec2 at = centre + right * (side * TentPitch * 2.6f);
                if (!Clear(at, TentRadius + 1f, centre)) continue;
                Vec2 toStreet = right * -side;
                float yaw = MathF.Atan2(toStreet.y, toStreet.x);
                if (!Plan(site, "pb_medic_tent", at, yaw)) return;
                MedicTents++;
                site.Medic = true;
                List<CharacterObject> who = WoundedOf(p, AftermathRules.WoundedShown(wounded));
                Vec2 across = toStreet.LeftVec();
                for (int i = 0; i < who.Count; i++)
                {
                    (float x, float y) = AftermathRules.WoundedSpot(i);
                    Vec2 spot = at + across * x + toStreet * y;
                    if (AftermathGround.Check(Mission.Scene, spot, 1f) != AftermathRules.Refusal.None) continue;
                    // Heads to the tent: lying along the door's line.
                    site.WoundedToLay.Add((who[i], AftermathGround.Frame(spot, MathF.Atan2(-toStreet.y, -toStreet.x) - MathF.PI / 2f)));
                }
                return;
            }
        }

        /// <summary>The party's wounded regulars, the most numerous first, up to <paramref name="n"/>.</summary>
        private static List<CharacterObject> WoundedOf(MobileParty p, int n)
        {
            var list = new List<CharacterObject>();
            TroopRoster r = p.MemberRoster;
            for (int pass = 0; pass < 8 && list.Count < n; pass++)
            {
                bool any = false;
                for (int i = 0; i < r.Count && list.Count < n; i++)
                {
                    TroopRosterElement e = r.GetElementCopyAtIndex(i);
                    if (e.Character == null || e.Character.IsHero || e.WoundedNumber <= pass) continue;
                    list.Add(e.Character);
                    any = true;
                }
                if (!any) break;
            }
            return list;
        }

        /// <summary>Every frame with the props: a few wounded laid, each only out of the camera's view. Returns the budget left.</summary>
        private static int LaySome(Site s, Party.PartyPresence presence, int budget)
        {
            for (int i = s.WoundedToLay.Count - 1; i >= 0 && budget > 0; i--)
            {
                (CharacterObject c, MatrixFrame frame) = s.WoundedToLay[i];
                if (!presence.Hidden(frame.origin)) continue;
                s.WoundedToLay.RemoveAt(i);
                budget--;
                try
                {
                    var data = new AgentVisualsData().UseMorphAnims(true).Equipment(c.Equipment.Clone()).BodyProperties(c.GetBodyProperties(c.Equipment))
                        .SkeletonType(c.IsFemale ? SkeletonType.Female : SkeletonType.Male).Scale(1f).Frame(frame)
                        .ActionSet(MBGlobals.GetActionSet("as_human_hideout_bandit")).Scene(Mission.Current.Scene).Monster(TaleWorlds.Core.FaceGen.GetBaseMonsterFromRace(c.Race))
                        .PrepareImmediately(false).UseScaledWeapons(true).CharacterObjectStringId(c.StringId).Race(c.Race);
                    AgentVisuals v = AgentVisuals.Create(data, "camp wounded " + c.Name, false, false, false);
                    if (v == null) continue;
                    WeakGameEntity e = v.GetWeakEntity();
                    e.Skeleton.SetAgentActionChannel(0, Lying[(s.Wounded.Count + i) % Lying.Length], MBRandom.NondeterministicRandomFloat);
                    v.Tick(null, 0.0001f, false, 0.25f);
                    e.Skeleton.ForceUpdateBoneFrames();
                    s.Wounded.Add((v, frame.origin));
                    WoundedLaid++;
                }
                catch (Exception ex) { Log.Info($"ai camps: a wounded man not laid: {ex.Message}"); }
            }
            return budget;
        }

        /// <summary>At the strike: the wounded lifted unseen (or all once late). True when none are left.</summary>
        private static bool LiftSome(Site s, Party.PartyPresence presence, bool late)
        {
            s.WoundedToLay.Clear();
            for (int i = s.Wounded.Count - 1; i >= 0; i--)
            {
                if (!late && presence != null && !presence.Hidden(s.Wounded[i].At)) continue;
                try { s.Wounded[i].Visuals.Reset(); } catch (Exception) { }
                s.Wounded.RemoveAt(i);
            }
            return s.Wounded.Count == 0;
        }

        private static void LiftAll(Site s) => LiftSome(s, null, true);
    }
}
