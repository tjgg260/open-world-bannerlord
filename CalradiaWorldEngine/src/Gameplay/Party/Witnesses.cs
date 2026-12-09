using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Party
{
    /// <summary>
    /// Parties that see a fight react to it (finish list 17, the user: "multiple actors can come together emergently and fight";
    /// battle_settings party_witnesses). Before, a fight here took only the parties in its MapEvent and a caravan walked past
    /// looters falling on the player.
    /// <list type="bullet">
    /// <item><b>Who sees it.</b> A party shown in the full tier (PartyPresence), free (no battle, siege, settlement or sea), with a
    /// man within <see cref="SightMetres"/> of the fight's men and a clear line from him to one of them, or within
    /// <see cref="HearMetres"/> whatever stands between. An army's leader decides for it (its attached parties go with it).</item>
    /// <item><b>Which side.</b> Only one native's own rule lets it take (MapEvent.CanPartyJoinBattle: at war with the whole other
    /// side, with nobody on this one). Bandits can only pile onto bandits; a lord at war with the player and with the looters
    /// fighting him can take neither side.</item>
    /// <item><b>What it does</b>, by role (<see cref="Decide"/>): villagers and unarmed caravans flee a fight with an enemy of
    /// theirs in it; armed caravans fight bandits at odds of 1.5; lords' parties and patrols join their own realm's side or fight
    /// bandits at 1.2, and an enemy of their enemy at 1.6, the leader's Valor lowering the bar, his Calculating raising it, Mercy
    /// and Honor sending him to the weaker side's help, his regard for the player (on that side) keeping him out at -20 or
    /// worse; bandits join bandits at 1.5. Odds: native's estimated strength of both sides with the party counted in. Badly
    /// outmatched by an enemy of theirs, armed parties flee too. Otherwise it keeps out of it.</item>
    /// <item><b>The campaign's way.</b> Joining is native's own join, the party put on the MapEvent's side
    /// (PlayerEncounter.OnPartyJoinEncounter and EncounterManager do the same), then OpenWorldBattles.JoinHere takes its men
    /// walking within reach into the fight as they stand: native's aftermath decides casualties, prisoners, loot and renown.
    /// Fleeing is native's own state: avoid initiative for three hours and a march away, both saved with the party.</item>
    /// <item>One decision per party and fight; a party that kept out looks again if the odds swing by half. Nothing outlives the
    /// MapEvent. Where the world shows no men, native's AI decides as ever.</item>
    /// </list>
    /// </summary>
    public class Witnesses : MissionLogic
    {
        public static bool On => BattleSettings.PartyWitnesses;
        public static Witnesses Instance => Mission.Current?.GetMissionBehavior<Witnesses>();

        public const float SightMetres = 250f, HearMetres = 80f;
        private const float Interval = 0.5f;
        /// <summary>Metres a fleeing party marches away before native's AI takes it on.</summary>
        private const float FleeMetres = 900f;

        public enum Choice { Stay, Join, Flee }

        public sealed class Verdict
        {
            public Choice Choice;
            public BattleSideEnum Side = BattleSideEnum.None;
            public float Odds, Bar;
            public string Why = "";
            public override string ToString() => Choice == Choice.Join ? $"joins the {Side} side (odds {Odds:F1}, needs {Bar:F1}): {Why}" : $"{Choice.ToString().ToLowerInvariant()}s: {Why}";
        }

        private readonly Dictionary<(MobileParty, MapEvent), Verdict> _decided = new Dictionary<(MobileParty, MapEvent), Verdict>();
        private float _timer;

        // ---- tests and logs
        public static int Joined { get; private set; }
        public static int Fled { get; private set; }
        public static int Kept { get; private set; }
        public static string Last { get; private set; } = "";
        public Verdict VerdictOf(MobileParty p, MapEvent ev) => p != null && ev != null && _decided.TryGetValue((p, ev), out Verdict v) ? v : null;

        public override void OnMissionTick(float dt)
        {
            if (!On || (_timer -= dt) > 0f) return;
            _timer = Interval;
            try { Tick(); }
            catch (Exception e) { Log.Info($"witnesses: tick failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace}"); }
        }

        private void Tick()
        {
            if (Campaign.Current == null) return;
            OpenWorldBattles battles = Mission.GetMissionBehavior<OpenWorldBattles>();
            PartyPresence pp = PartyPresence.Instance;
            if (battles == null || pp == null) return;
            // (Fights over: their decisions go with them.)
            foreach (var key in _decided.Keys.Where(k => k.Item2.IsFinalized || !Campaign.Current.MapEventManager.MapEvents.Contains(k.Item2)).ToList()) _decided.Remove(key);
            var fights = battles.FightsHere();
            if (fights.Count == 0) return;
            foreach (var column in pp.FullColumns())
            {
                MobileParty w = column.Party;
                if (!Free(w) || (w.Army != null && w.Army.LeaderParty != w)) continue;
                List<Agent> men = pp.MenOf(w).ToList();
                if (men.Count == 0) continue;
                foreach (var fight in fights)
                {
                    if (!Sees(men, fight.At)) continue;
                    _decided.TryGetValue((w, fight.Event), out Verdict before);
                    if (before != null && before.Choice != Choice.Stay) continue;
                    Verdict v = Decide(w, fight.Event, false);
                    if (before != null && v.Choice == Choice.Stay) continue;   // (still out of it)
                    if (before != null && v.Choice == Choice.Join && v.Odds < before.Odds * 1.5f) continue;   // (looks again only when the odds swing by half)
                    _decided[(w, fight.Event)] = v;
                    Act(w, fight.Event, fight.PlayerFight, v, false);
                    break;   // (one fight a party)
                }
            }
        }

        internal static bool Free(MobileParty w) =>
            w != null && w.IsActive && w != MobileParty.MainParty && w.MapEvent == null && w.SiegeEvent == null && w.CurrentSettlement == null &&
            !w.IsCurrentlyAtSea && w.MemberRoster.TotalHealthyCount > 0 && (w.Army == null || w.Army != MobileParty.MainParty.Army);

        /// <summary>One of its men sees the fight: within sight with a clear line to one of its men, or within earshot.</summary>
        private bool Sees(List<Agent> men, List<Vec2> fight)
        {
            float best = float.MaxValue;
            Agent who = null;
            Vec2 nearest = Vec2.Invalid;
            foreach (Agent m in men)
            {
                if (!m.IsActive()) continue;
                Vec2 at = m.Position.AsVec2;
                foreach (Vec2 f in fight)
                {
                    float d = (f - at).LengthSquared;
                    if (d < best) { best = d; who = m; nearest = f; }
                }
            }
            if (who == null) return false;
            float dist = (float)Math.Sqrt(best);
            if (dist <= HearMetres) return true;
            if (dist > SightMetres) return false;
            Vec3 eye = who.Position + new Vec3(0f, 0f, 1.7f);
            Vec3 there = new Vec3(nearest.x, nearest.y, Mission.Scene.GetTerrainHeight(nearest, true) + 1.2f);
            float length = (there - eye).Length;
            return !Mission.Scene.RayCastForClosestEntityOrTerrain(eye, there, out float hit, 0.01f, BodyFlags.None) || hit >= length - 1f;
        }

        // ------------------------------------------------------------------ the rule

        private static float Strength(MapEvent ev, BattleSideEnum side) =>
            ev.GetMapEventSide(side).Parties.Sum(p => p.Party.IsActive ? p.Party.EstimatedStrength : 0f);

        /// <summary>What this party does about the fight. asked: the player called it to help (CallHelp).</summary>
        internal static Verdict Decide(MobileParty w, MapEvent ev, bool asked)
        {
            var v = new Verdict();
            if (!Free(w)) { v.Why = "not free to"; return v; }
            if (ev == null || ev.IsFinalized) { v.Why = "the fight is over"; return v; }
            BattleSideEnum side = ev.CanPartyJoinBattle(w.Party, BattleSideEnum.Attacker) ? BattleSideEnum.Attacker
                : ev.CanPartyJoinBattle(w.Party, BattleSideEnum.Defender) ? BattleSideEnum.Defender : BattleSideEnum.None;
            IFaction mine = w.MapFaction;
            // An enemy of theirs in it: the danger a weak party flees from.
            bool danger = mine != null && ev.InvolvedParties.Any(p => p.MapFaction != null && p.MapFaction.IsAtWarWith(mine));
            // (R-160: a companion riding with a letter keeps to her errand; run 20261202_202214 had her join a passing fight.)
            if (w.IsVillager || (w.IsCaravan && !Armed(w)) || Knowledge.Couriers.IsLetterParty(w))
            {
                v.Choice = danger ? Choice.Flee : Choice.Stay;
                v.Why = danger ? "no fighters, an enemy in the fight" : "no fighters, nobody of theirs threatened";
                return v;
            }
            if (side == BattleSideEnum.None)
            {
                v.Why = "neither side will have them (native's rule)";
                return v;
            }
            BattleSideEnum other = side.GetOppositeSide();
            float ours = Strength(ev, side), theirs = Math.Max(1f, Strength(ev, other)), own = w.Party.EstimatedStrength;
            v.Side = side;
            v.Odds = (ours + own) / theirs;
            bool againstBandits = ev.GetMapEventSide(other).Parties.All(p => p.Party.MobileParty != null && p.Party.MobileParty.IsBandit);
            bool ownRealm = mine != null && ev.GetMapEventSide(side).Parties.Any(p => p.Party.MapFaction == mine);
            bool playerThere = ev.GetMapEventSide(side).Parties.Any(p => p.Party == PartyBase.MainParty);
            Hero leader = w.LeaderHero ?? w.Owner;
            float bar;
            if (w.IsBandit)
            {
                bool withBandits = ev.GetMapEventSide(side).Parties.All(p => p.Party.MobileParty != null && p.Party.MobileParty.IsBandit);
                if (!withBandits) { v.Why = "bandits help only bandits"; return v; }
                bar = 1.5f;
                v.Why = "jackals: a fight their own kind are winning";
            }
            else if (w.IsCaravan)
            {
                if (!againstBandits) { v.Why = "not a caravan's quarrel"; return v; }
                if (playerThere && leader != null && leader.GetRelationWithPlayer() < -10f) { v.Why = $"{leader.Name} has no love for you"; return v; }
                bar = 1.5f;
                v.Why = "the guards clear bandits off the road";
            }
            else
            {
                bar = ownRealm ? 1f : againstBandits ? 1.2f : 1.6f;
                v.Why = ownRealm ? "their own realm's fight" : againstBandits ? "bandits on the road" : "an enemy of their enemy";
                if (leader != null)
                {
                    bar -= 0.15f * leader.GetTraitLevel(DefaultTraits.Valor);
                    bar += 0.15f * leader.GetTraitLevel(DefaultTraits.Calculating);
                    int kind = leader.GetTraitLevel(DefaultTraits.Mercy) + leader.GetTraitLevel(DefaultTraits.Honor);
                    if (kind > 0 && ours < theirs) bar -= 0.1f * kind;   // (to the weaker side's help)
                    if (playerThere)
                    {
                        float rel = leader.GetRelationWithPlayer();
                        if (rel <= -20f) { v.Why = $"{leader.Name} won't lift a hand for you"; return v; }
                        if (rel >= 20f) bar -= 0.2f;
                    }
                }
            }
            if (asked && playerThere) { bar -= 0.25f; v.Why += ", and you asked"; }
            v.Bar = Math.Max(0.5f, bar);
            if (v.Odds >= v.Bar)
            {
                v.Choice = Choice.Join;
                return v;
            }
            bool threatened = mine != null && ev.GetMapEventSide(other).Parties.Any(p => p.Party.MapFaction != null && p.Party.MapFaction.IsAtWarWith(mine));
            if (threatened && own < theirs * 0.5f)
            {
                v.Choice = Choice.Flee;
                v.Why = "outmatched by an enemy of theirs";
                return v;
            }
            v.Why = $"odds {v.Odds:F1}, they want {v.Bar:F1}";
            return v;
        }

        /// <summary>Enough fighters to stand: a caravan's guards, not its drovers.</summary>
        private static bool Armed(MobileParty w) => w.MemberRoster.TotalHealthyCount >= 8 || (w.CaravanPartyComponent?.IsElite ?? false);

        // ------------------------------------------------------------------ doing it

        /// <summary>Carries the verdict out the campaign's way. Returns whether the party is now in the fight.</summary>
        internal static bool Act(MobileParty w, MapEvent ev, bool playerFight, Verdict v, bool asked)
        {
            Last = $"{w.Name} {v}";
            Log.Info($"witnesses: {w.Name} ({Kind(w)}, {w.MemberRoster.TotalHealthyCount} men) sees {Names(ev)}{(asked ? ", asked to help" : "")} -- {v}");
            switch (v.Choice)
            {
                case Choice.Join:
                    try
                    {
                        if (!ev.CanPartyJoinBattle(w.Party, v.Side)) return false;
                        // Native's own join (PlayerEncounter.OnPartyJoinEncounter): the party on the side; its attached parties follow it.
                        w.Party.MapEventSide = ev.GetMapEventSide(v.Side);
                        OpenWorldBattles battles = Mission.Current?.GetMissionBehavior<OpenWorldBattles>();
                        foreach (MobileParty m in new[] { w }.Concat(w.AttachedParties).ToList())
                            if (m.MapEvent == ev) battles?.JoinHere(ev, v.Side, m);
                        Joined++;
                        if (playerFight) Say(v.Side == ev.PlayerSide ? $"{w.Name} come to your aid!" : $"{w.Name} join the fight against you!");
                        return w.MapEvent == ev;
                    }
                    catch (Exception e)
                    {
                        Log.Info($"witnesses: {w.Name} joining failed: {e.GetType().Name}: {e.Message}");
                        return false;
                    }
                case Choice.Flee:
                    try
                    {
                        Vec2 at = LivingWorld.MapToScene(w.Position.ToVec2()), fight = LivingWorld.MapToScene(ev.Position.ToVec2());
                        Vec2 away = (at - fight).LengthSquared > 1f ? (at - fight).Normalized() : new Vec2(0f, 1f);
                        w.Ai.SetInitiative(0f, 1f, 3f);   // (native: no attacking, all avoiding, for three hours)
                        w.SetMoveGoToPoint(new CampaignVec2(LivingWorld.SceneToMap(at + away * FleeMetres), true), MobileParty.NavigationType.Default);
                        Fled++;
                        if (playerFight) Say($"{w.Name} flee the fight!");
                    }
                    catch (Exception e)
                    {
                        Log.Info($"witnesses: {w.Name} fleeing failed: {e.GetType().Name}: {e.Message}");
                    }
                    return false;
                default:
                    Kept++;
                    return false;
            }
        }

        private static string Kind(MobileParty p) => p.IsLordParty ? "lord" : p.IsCaravan ? "caravan" : p.IsVillager ? "villagers" : p.IsBandit ? "bandits" : p.IsPatrolParty ? "patrol" : "party";

        private static string Names(MapEvent ev) =>
            $"{string.Join("+", ev.AttackerSide.Parties.Select(p => p.Party.Name.ToString()).Take(2))} against {string.Join("+", ev.DefenderSide.Parties.Select(p => p.Party.Name.ToString()).Take(2))}";

        private static void Say(string text) => InformationManager.DisplayMessage(new InformationMessage(text, Colors.Yellow));
    }
}
