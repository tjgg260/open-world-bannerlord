using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Baggage;
using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// The roadside kinds added to the director (ALIVE_WORLD.md 1.2, each behind its own battle_settings switch):
    /// <list type="bullet">
    /// <item><b>Deserters</b> (alive_roadside_deserters): 4-8 men of a beaten side by the road, near a battle under three
    /// days old; hire them, hand them over, ask what they fled.</item>
    /// <item><b>Lost child</b> (alive_roadside_child): a child alone at a field edge, 250-1,100 m from a village, by day in
    /// good weather; take it home (it follows you; a parent runs out to meet you), or ignore it.</item>
    /// <item><b>Duel</b> (alive_roadside_duel): two lords at enmity (relation under -30) from a town or castle within 2.5 km
    /// fight on the field beside the road with a ring of onlookers, armed, both immortal, out at a quarter health; watch,
    /// stop it, second one, or challenge the winner. The loser is wounded, the result a fact.</item>
    /// <item><b>Funeral</b> (alive_roadside_funeral): a lord or notable who died a day or two ago is carried from his home
    /// to a grave 450 m along the road on a cart, with mourners; stand aside, walk with them, offer condolence.</item>
    /// </list>
    /// </summary>
    public sealed partial class Happenings
    {
        public const float GraveAhead = 450f;

        internal static Vec2 ScenePosition(Settlement s) => ScenePos(s);

        // ---------------------------------------------------------------- weights

        private void MoreWeights(Dictionary<Kind, float> w, Vec2 spot, bool day, Settlement near, HappeningsBehavior hb)
        {
            try
            {
                if (BattleSettings.AliveRoadsideDeserters && hb?.BattleNear(spot, 4000f, 72) != null) w[Kind.Deserters] = 3f;
                if (BattleSettings.AliveRoadsideChild && day && !Raining(spot) && VillageBetween(spot, 250f, 1100f) != null) w[Kind.LostChild] = 1f;
                if (BattleSettings.AliveRoadsideDuel && FindDuellists(spot, out _, out _) ) w[Kind.Duel] = 0.4f;
                if (BattleSettings.AliveRoadsideFuneral && hb?.FuneralNear(spot, 3000f) != null) w[Kind.Funeral] = 10f;
            }
            catch (Exception e)
            {
                Log.Info($"happenings: weights of the added kinds: {e.GetType().Name}: {e.Message}");
            }
        }

        private static Village VillageBetween(Vec2 at, float lo, float hi) =>
            Village.All.Where(v => v.VillageState != Village.VillageStates.Looted && v.Settlement != null)
                .Select(v => (v, d: (ScenePos(v.Settlement) - at).Length)).Where(x => x.d >= lo && x.d <= hi).OrderBy(x => x.d).Select(x => x.v).FirstOrDefault();

        /// <summary>Two heroes of one town or castle near the spot at enmity (relation under -30).</summary>
        private static bool FindDuellists(Vec2 spot, out Hero a, out Hero b)
        {
            a = b = null;
            foreach (Settlement s in Settlement.All.Where(x => (x.IsTown || x.IsCastle) && (ScenePos(x) - spot).Length < 2500f))
            {
                var heroes = s.HeroesWithoutParty.Concat(s.Parties.Where(p => p.LeaderHero != null).Select(p => p.LeaderHero))
                    .Where(h => h != null && h.IsAlive && h != Hero.MainHero && h.IsLord && !h.IsChild && h.CharacterObject != null).Distinct().ToList();
                for (int i = 0; i < heroes.Count; i++)
                {
                    for (int j = i + 1; j < heroes.Count; j++)
                    {
                        if (heroes[i].GetRelation(heroes[j]) < -30)
                        {
                            a = heroes[i];
                            b = heroes[j];
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        private CharacterObject TroopOf(Live l, CultureObject culture)
        {
            return MBObjectManager.Instance.GetObject<CharacterObject>(l.Battle?.Troop ?? "") ??
                   MBObjectManager.Instance.GetObject<CultureObject>(l.Battle?.LoserCulture ?? "")?.BasicTroop ?? culture.BasicTroop;
        }

        /// <summary>The first of the actions the agent's set has, played in a loop (false: none).</summary>
        internal static bool PoseAny(Agent a, params string[] actions)
        {
            if (a == null || !a.IsActive()) return false;
            foreach (string name in actions)
            {
                try
                {
                    ActionIndexCache act = ActionIndexCache.Create(name);
                    if (!MBActionSet.CheckActionAnimationClipExists(a.ActionSet, in act)) continue;
                    a.SetActionChannel(0, in act, ignorePriority: true, startProgress: KneelClip.StartOf(name));   // (anim_kneel_from)
                    return true;
                }
                catch (Exception) { }
            }
            Log.Info($"happenings: none of {string.Join(", ", actions)} in {a.Name}'s action set");
            return false;
        }

        // ---------------------------------------------------------------- building

        private void BuildMore(Kind kind, Live l, Vec2 at, Random rnd, CultureObject culture, Vec2 side)
        {
            switch (kind)
            {
                case Kind.Deserters:
                {
                    l.Battle = HappeningsBehavior.Instance?.BattleNear(at, 4500f, 72);
                    CharacterObject troop = TroopOf(l, culture);
                    int n = 4 + rnd.Next(5);
                    for (int i = 0; i < n; i++)
                    {
                        Agent a = Person(l, troop, at + side * (3f + i % 3) + Along(l, i * 1.3f - n * 0.6f), true);
                        if (a != null && i % 2 == 0) PoseAny(a, "act_sit_idle_on_floor_1", "act_dungeon_prisoner_sitting_ground_cycle");
                    }
                    l.Count = l.People.Count;
                    break;
                }
                case Kind.LostChild:
                {
                    l.Home = VillageBetween(at, 250f, 1100f)?.Settlement ?? Nearest(at, s => s.IsVillage);
                    CultureObject c = l.Home?.Culture ?? culture;
                    CharacterObject ch = rnd.Next(2) == 0 ? c.VillagerFemaleChild ?? c.VillagerMaleChild : c.VillagerMaleChild ?? c.VillagerFemaleChild;
                    l.Child = Person(l, ch, at + side * 6f, false, child: true);
                    PoseAny(l.Child, "act_scared_idle_1", "act_sit_idle_on_floor_1");
                    break;
                }
                case Kind.Duel:
                {
                    if (!FindDuellists(at, out Hero a, out Hero b)) break;
                    l.HeroA = a;
                    l.HeroB = b;
                    CharacterObject noble = culture.EliteBasicTroop ?? culture.BasicTroop;
                    Vec2 ring = at + side * 14f;
                    Vec2 dir = Heading(l);
                    l.DuelA = Person(l, a.Culture?.EliteBasicTroop ?? noble, ring - dir * 3f, true);
                    l.DuelB = Person(l, b.Culture?.EliteBasicTroop ?? noble, ring + dir * 3f, true);
                    if (l.DuelA == null || l.DuelB == null) break;
                    int seconds = 2;
                    for (int i = 0; i < 6 + rnd.Next(8); i++)
                    {
                        double ang = i * Math.PI * 2.0 / 10.0 + rnd.NextDouble() * 0.3;
                        Vec2 p = ring + new Vec2((float)Math.Cos(ang), (float)Math.Sin(ang)) * (7f + (float)rnd.NextDouble() * 2f);
                        Agent watcher = Person(l, i < seconds ? noble : (i % 2 == 0 ? culture.Villager : culture.Townsman ?? culture.Villager), p, false);
                        PoseAny(watcher, "act_duel_spectator_" + (1 + i % 4), "act_cheering_low_0" + (1 + i % 9), "act_applaud_" + (1 + i % 7));
                    }
                    break;
                }
                case Kind.Funeral:
                {
                    HappeningsBehavior.Death death = HappeningsBehavior.Instance?.FuneralNear(at, 3000f);
                    if (death == null) break;
                    l.Death = death;
                    l.Home = Settlement.Find(death.Home);
                    l.Near = l.Home ?? l.Near;
                    if (l.Home != null && l.Road >= 0)
                    {
                        // Away from the dead man's house, toward the grave.
                        Vec2 ahead = Roads.PointAt(l.Road, l.Along + 60f, out _), back = Roads.PointAt(l.Road, l.Along - 60f, out _);
                        l.Dir = (ScenePos(l.Home) - ahead).Length > (ScenePos(l.Home) - back).Length ? 1 : -1;
                    }
                    if (l.Road >= 0)
                    {
                        float graveAlong = MathF.Clamp(l.Along + l.Dir * GraveAhead, 0f, Roads.Length(l.Road));
                        l.GraveAt = Roads.PointAt(l.Road, graveAlong, out _);
                    }
                    else l.GraveAt = at + Heading(l) * l.Dir * GraveAhead;
                    CultureObject c = l.Home?.Culture ?? culture;
                    Beast(l, "mule", at + Along(l, 2f));   // index 0: the cart's draught animal
                    int n = 6 + rnd.Next(10);
                    for (int i = 0; i < n; i++)
                        Person(l, i % 3 == 1 ? c.VillageWoman ?? c.Villager : i % 3 == 2 ? c.Townsman ?? c.Villager : c.Villager, at + Along(l, -(i + 3) * 1.5f) + side * ((i % 2) * 1.3f - 0.65f), false);
                    l.Cart = CartRig.Create(Mission.Scene, at);
                    for (int i = 0; i < 2; i++)
                    {
                        GameEntity sack = null;
                        try { sack = GameEntity.Instantiate(Mission.Scene, "bd_sack_a", true); } catch (Exception) { }
                        if (sack != null) l.Shroud.Add(sack);
                    }
                    l.Speed = 0.9f;
                    HappeningsBehavior.Instance?.UseDeath(death);
                    break;
                }
            }
        }

        // ---------------------------------------------------------------- the added kinds, each half second

        private void MoreTick(Agent me, Live l)
        {
            switch (l.Kind)
            {
                case Kind.LostChild: TickChild(me, l); break;
                case Kind.Funeral: TickFuneral(me, l); break;
                case Kind.Duel: TickDuel(me, l); break;
                case Kind.Refugees: TickEscort(me, l); break;
            }
        }

        private void TickChild(Agent me, Live l)
        {
            Agent kid = l.Child;
            if (kid == null || !kid.IsActive() || !l.Following || l.Done) return;
            l.At = kid.Position.AsVec2;
            Vec2 home = l.Home != null ? ScenePos(l.Home) : l.At;
            float toHome = (home - me.Position.AsVec2).Length;
            if (toHome < 60f)
            {
                ChildHome(l);
                return;
            }
            // The child follows a step behind the player.
            Vec2 back = me.Position.AsVec2 - me.LookDirection.AsVec2.Normalized() * 2f;
            Vec3 at = OnNavmesh(back);
            if (!at.IsValid) return;
            kid.SetMaximumSpeedLimit(Math.Max(1.2f, me.GetCurrentVelocity().Length * 1.1f + 0.4f), false);
            var wp = new WorldPosition(Mission.Scene, at);
            kid.SetScriptedPosition(ref wp, false);
        }

        private void ChildHome(Live l)
        {
            if (l.Done) return;
            Agent kid = l.Child;
            kid?.DisableScriptedMovement();
            kid?.SetMaximumSpeedLimit(-1f, false);
            // A parent runs out from the village edge to meet it.
            Settlement home = l.Home;
            if (home != null)
            {
                foreach (Hero n in home.Notables) TaleWorlds.CampaignSystem.Actions.ChangeRelationAction.ApplyPlayerRelation(n, 3, false, true);
                RoadsideExtras.LongDeed(l, "brought a lost child home to " + home.Name);
            }
            Hero.MainHero.AddSkillXp(DefaultSkills.Charm, 20f);
            InformationManager.DisplayMessage(new InformationMessage($"A mother runs out to meet the child. {home?.Name.ToString() ?? "The village"} will remember who brought it home.", Colors.Green));
            Resolve(l, "took the child home");
            l.Following = false;
            if (kid != null && kid.IsActive())
            {
                Vec2 p = ScenePos(l.Home) + new Vec2(40f, 0f);
                Vec3 at = OnNavmesh(p);
                if (at.IsValid) { var wp = new WorldPosition(Mission.Scene, at); kid.SetScriptedPosition(ref wp, false); }
            }
        }

        private void TickFuneral(Agent me, Live l)
        {
            if (l.AtGrave)
            {
                if (l.Following && !l.Done && (me.Position.AsVec2 - l.GraveAt).Length < 40f)
                {
                    l.Walked = true;
                    Hero heir = Heir(l);
                    if (heir != null) TaleWorlds.CampaignSystem.Actions.ChangeRelationAction.ApplyPlayerRelation(heir, 5, false, true);
                    RoadsideExtras.LongDeed(l, "walked with the mourners of " + l.Death?.Name + " to the grave");
                    InformationManager.DisplayMessage(new InformationMessage($"You stood at the grave of {l.Death?.Name} with the mourners.", Colors.Green));
                    Resolve(l, "walked with them to the grave");
                    l.Following = false;
                }
                return;
            }
            if (l.Speed > 0f && (l.At - l.GraveAt).Length < 12f) ToGrave(l);
        }

        private void ToGrave(Live l)
        {
            l.AtGrave = true;
            l.Speed = 0f;
            Halt(l);
            string[] stones = { "stone_pile_a", "stone_pile_b", "stone_pile_c" };
            Vec2 side = RoadSide(l);
            for (int i = 0; i < 3; i++) Prop(l, stones[i], l.GraveAt + side * (7f + i * 1.8f), i * 1.7f);
            Prop(l, "log_pine_a", l.GraveAt + side * 7f - Along(l, 1.5f), 0f);
            foreach (Agent a in l.People.Skip(1)) PoseAny(a, "act_main_story_conspirator_kneel_down_1_continue", "act_main_story_conspirator_kneel_down_1", "act_sit_idle_on_floor_1");
            Log.Info($"happenings: the funeral of {l.Death?.Name} reached its grave at ({l.GraveAt.x:F0},{l.GraveAt.y:F0})");
        }

        internal static Hero Heir(Live l)
        {
            Clan clan = l.Death != null ? Clan.All.FirstOrDefault(c => c.StringId == l.Death.Clan) : null;
            return clan?.Leader != null && clan.Leader.IsAlive ? clan.Leader : l.Home?.Notables.FirstOrDefault();
        }

        /// <summary>After the walkers moved: the cart behind the mule, the shrouded body on it.</summary>
        private void AfterWalk(Live l)
        {
            if (l.Kind != Kind.Funeral || l.Cart == null || !l.Cart.Valid || l.People.Count == 0) return;
            Agent mule = l.People[0];
            if (!mule.IsActive()) return;
            Vec2 front = mule.Position.AsVec2;
            Vec2 heading = Heading(l) * l.Dir;
            l.Cart.Place(Mission.Scene, front, heading);
            Vec2 c = l.Cart.At;
            for (int i = 0; i < l.Shroud.Count; i++)
            {
                MatrixFrame f = MatrixFrame.Identity;
                f.rotation.RotateAboutUp((float)Math.Atan2(heading.y, heading.x) + 1.57f);
                Vec2 p = c + heading * (i * 0.9f - 0.4f);
                f.origin = new Vec3(p.x, p.y, Mission.Scene.GetTerrainHeight(p, true) + 0.9f);
                l.Shroud[i].SetGlobalFrame(in f);
            }
        }

        // ---------------------------------------------------------------- the duel

        private void TickDuel(Agent me, Live l)
        {
            if (l.DuelA == null || l.DuelB == null || !l.DuelA.IsActive() || !l.DuelB.IsActive()) return;
            FistFights ff = FistFights.Instance;
            if (ff == null) return;
            if (l.Bout == null && l.DuelWinner < 0 && !l.Done && (me.Position.AsVec2 - l.DuelA.Position.AsVec2).Length < 70f)
            {
                var lc = l;
                l.Bout = ff.Start(new[] { l.DuelA }, new[] { l.DuelB }, w => DuelOver(lc, w), 75f, "duel", armed: true);
                if (l.Bout != null) Log.Info($"happenings: {l.HeroA.Name} and {l.HeroB.Name} draw on the field near {l.Near?.Name}");
            }
        }

        private void DuelOver(Live l, int winner)
        {
            l.DuelWinner = winner == 1 ? 0 : winner == 2 ? 1 : 2;   // 0 = A, 1 = B, 2 = broken up
            Hero loser = winner == 1 ? l.HeroB : winner == 2 ? l.HeroA : null;
            Hero won = winner == 1 ? l.HeroA : winner == 2 ? l.HeroB : null;
            if (loser != null)
            {
                try { loser.HitPoints = Math.Max(1, loser.HitPoints / 2); }
                catch (Exception e) { Log.Info($"happenings: wounding {loser.Name}: {e.Message}"); }
                RoadsideExtras.DuelFact(l, won, loser);
            }
            Log.Info($"happenings: the duel ended: {(won != null ? won.Name + " beat " + loser.Name : "broken up")}");
            if (l.Bout != null) l.Bout = null;
        }

        /// <summary>The duel's side (0 = A, 1 = B) of the agent, or -1.</summary>
        internal static int DuelSide(Live l, Agent a) => a == l.DuelA ? 0 : a == l.DuelB ? 1 : -1;

        // ---------------------------------------------------------------- escorting refugees

        private void TickEscort(Agent me, Live l)
        {
            if (!l.Escort || l.Done) return;
            if (l.Goal != null && (ScenePos(l.Goal) - l.At).Length < FromSettlement + 40f)
            {
                foreach (Hero n in l.Goal.Notables) TaleWorlds.CampaignSystem.Actions.ChangeRelationAction.ApplyPlayerRelation(n, 3, false, true);
                TraitLevelingHelper.OnIncidentResolved(DefaultTraits.Mercy, 30);
                RoadsideExtras.LongDeed(l, "saw refugees safely to " + l.Goal.Name);
                InformationManager.DisplayMessage(new InformationMessage($"The refugees reach {l.Goal.Name}. They thank you before they go in.", Colors.Green));
                Resolve(l, "escorted them to town");
                l.Escort = false;
                return;
            }
            float away = (l.At - me.Position.AsVec2).Length;
            l.AwayFor = away > 250f ? l.AwayFor + 0.5f : 0f;
            if (l.AwayFor > 120f)
            {
                InformationManager.DisplayMessage(new InformationMessage("You have left the refugees to the road.", Colors.Red));
                Resolve(l, "left them on the road");
                l.Escort = false;
            }
        }
    }
}
