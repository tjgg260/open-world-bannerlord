using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Interaction;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>A public execution due in a town (ALIVE_WORLD 9.5).</summary>
    internal sealed class Execution
    {
        public Settlement Town;
        public CharacterObject Condemned;
        public Hero Hero;          // a lord: the real one (Live) or, natively executed already, re-enacted by a copy
        public bool Live;          // the lord is alive until the blow: KillCharacterAction.ApplyByExecution runs then
        public Hero By;
        public string Crime;
        public CampaignTime Due;
        public bool Done, Pardoned;
        public bool Forced;        // native's isForced, kept for the blow
        public bool Bandit => Hero == null;
    }

    /// <summary>
    /// Executions shown (ALIVE_WORLD 9.5; the user's decision, 2026-10-18: public executions in town squares are staged
    /// physically and attendable). Who:
    /// <list type="bullet">
    /// <item>a captured lord held in a town and sentenced by its captor (native's ExecutionCampaignBehavior: blood feuds,
    /// death marks, the AI's daily choices): KillCharacterAction.ApplyByExecution is held over to the town's square the
    /// next morning (a Harmony prefix, battle_settings alive_executions_staged) and runs there at the blow -- so native's
    /// consequences (blood feuds, relation and trait changes, the notices) follow the real execution; the player can send
    /// a lord in his own town's dungeon to the square too (the dungeon's "Sentence to a public execution");</item>
    /// <item>a lord executed natively and at once (the player's party screen, a field execution after a battle): held in
    /// a town, re-enacted there the next morning with a cosmetic copy; in the field, only news cried in the realm;</item>
    /// <item>bandits: one of a town's prisoners hanged at its gallows now and then under a harsh lord (the owner's Mercy
    /// below 0: 15 % a day; at 0: 3 %; a merciful lord, none) -- the lighter scene, the bandits the player hands in
    /// among them.</item>
    /// </list>
    /// Due at the next 09:00. Not saved: a lord's held-over execution is carried out natively if a load loses it (its
    /// prefix lets the next attempt through), and a bandit's is simply forgotten.
    /// </summary>
    public class ExecutionsBehavior : CampaignBehaviorBase
    {
        internal static readonly List<Execution> Due = new List<Execution>();
        private static bool _bypass;
        private Settlement _heldIn;

        /// <summary>One per campaign (GameplayHost.OnGameStart): nothing of the last game's held-over executions may run in this one.</summary>
        public ExecutionsBehavior() { Due.Clear(); _bypass = false; }

        public static bool Staged => BattleSettings.AliveEvents && BattleSettings.AliveExecutionsStaged;

        public override void RegisterEvents()
        {
            CampaignEvents.BeforeHeroKilledEvent.AddNonSerializedListener(this, BeforeKilled);
            CampaignEvents.HeroKilledEvent.AddNonSerializedListener(this, OnKilled);
            CampaignEvents.DailyTickSettlementEvent.AddNonSerializedListener(this, OnDailyTickSettlement);
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
        }

        public override void SyncData(IDataStore dataStore) { }

        // ------------------------------------------------------------------ the held-over execution (Harmony)

        public static void Patch(Harmony h)
        {
            try
            {
                var target = AccessTools.Method(typeof(KillCharacterAction), nameof(KillCharacterAction.ApplyByExecution));
                h.Patch(target, prefix: new HarmonyMethod(typeof(ExecutionsBehavior), nameof(ApplyByExecutionPrefix)));
                GameplayHost.Patched.Add("KillCharacterAction.ApplyByExecution (prefix, alive_executions_staged)");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add($"KillCharacterAction.ApplyByExecution: {e.Message}");
            }
        }

        /// <summary>A lord held in a town, sentenced by someone other than the player: to the square the next morning.</summary>
        private static bool ApplyByExecutionPrefix(Hero victim, Hero executer, bool isForced)
        {
            try
            {
                if (_bypass || !Staged || victim == null || victim == Hero.MainHero || executer == Hero.MainHero || !victim.IsAlive) return true;
                if (!isForced && !victim.CanDie(KillCharacterAction.KillCharacterActionDetail.Executed)) return true;   // native refuses it: let native refuse
                Settlement town = HeldTown(victim);
                if (town == null) return true;
                if (Due.Any(x => x.Hero == victim && !x.Done)) return false;
                Schedule(town, victim.CharacterObject, victim, executer, $"by the sentence of {executer?.Name.ToString() ?? "the realm"}", true).Forced = isForced;
                return false;
            }
            catch (Exception e)
            {
                Log.Info($"alive: the execution prefix failed ({e.GetType().Name}: {e.Message}) -- native goes ahead");
                return true;
            }
        }

        private static Settlement HeldTown(Hero h)
        {
            Settlement s = h.CurrentSettlement ?? h.PartyBelongedToAsPrisoner?.Settlement;
            return s != null && s.IsTown ? s : null;
        }

        /// <summary>The real execution of a held-over lord (at the blow, or unseen when the morning passed): native's
        /// action, so its consequences follow.</summary>
        /// <summary>A held-over lord still in that town's hands (or, for the player's own sentence, in the player's party).</summary>
        internal static bool StillHeld(Execution e) =>
            e.Hero != null && e.Hero.IsAlive && e.Hero.IsPrisoner &&
            (HeldTown(e.Hero) == e.Town || (e.By == Hero.MainHero && e.Hero.PartyBelongedToAsPrisoner == PartyBase.MainParty));

        internal static void Execute(Execution e)
        {
            if (!e.Live || e.Hero == null || !e.Hero.IsAlive) return;
            // (Held over a night or two: native frees prisoners by escape, peace, ransom or a rescue meanwhile.)
            if (!StillHeld(e)) { Log.Info($"alive: {e.Hero.Name} is no longer held in {e.Town.Name} -- the sentence lapses"); return; }
            _bypass = true;
            Hero killer = e.By ?? e.Town.OwnerClan?.Leader ?? e.Town.MapFaction?.Leader;
            if (killer == null) { Log.Info($"alive: no one to carry out {e.Hero.Name}'s sentence -- it lapses"); _bypass = false; return; }   // (native dereferences the executer)
            try { KillCharacterAction.ApplyByExecution(e.Hero, killer, true, e.Forced); }
            catch (Exception ex) { Log.Info($"alive: executing {e.Hero.Name} failed: {ex.GetType().Name}: {ex.Message}"); }
            finally { _bypass = false; }
            Log.Info($"alive: {e.Hero.Name} executed in {e.Town.Name} by {e.By?.Name} -- native's execution and its consequences (dead {e.Hero.IsDead})");
        }

        // ------------------------------------------------------------------ who is due

        private static CampaignTime NextMorning()
        {
            CampaignTime now = CampaignTime.Now;
            float h = now.CurrentHourInDay;
            return CampaignTime.Hours((float)now.ToHours + (h < 9f ? 9f - h : 33f - h));
        }

        private void BeforeKilled(Hero victim, Hero killer, KillCharacterAction.KillCharacterActionDetail detail, bool notify)
        {
            _heldIn = victim != null ? (victim.CurrentSettlement ?? victim.PartyBelongedToAsPrisoner?.Settlement ?? (killer?.CurrentSettlement)) : null;
        }

        private void OnKilled(Hero victim, Hero killer, KillCharacterAction.KillCharacterActionDetail detail, bool notify)
        {
            Settlement held = _heldIn;
            _heldIn = null;
            if (_bypass) return;   // our own scene's blow
            if (detail != KillCharacterAction.KillCharacterActionDetail.Executed && detail != KillCharacterAction.KillCharacterActionDetail.ExecutionAfterMapEvent) return;
            string by = killer != null ? killer.Name.ToString() : "the realm";
            if (held == null || !held.IsTown)
            {
                if (killer?.MapFaction is Kingdom k) ProclamationsBehavior.Add(k, $"{victim.Name} of {victim.Clan?.Name.ToString() ?? "no clan"} has been put to death by {by}.");
                return;
            }
            Schedule(held, victim.CharacterObject, victim, killer, $"by the sentence of {by}", false);
        }

        private void OnDailyTickSettlement(Settlement s)
        {
            if (!s.IsTown || s.Party?.PrisonRoster == null || s.OwnerClan?.Leader == null) return;
            if (Due.Any(x => x.Town == s && !x.Done)) return;
            int mercy = s.OwnerClan.Leader.GetTraitLevel(DefaultTraits.Mercy);
            float chance = mercy < 0 ? 0.15f : mercy == 0 ? 0.03f : 0f;
            if (chance <= 0f || MBRandom.RandomFloat > chance) return;
            CharacterObject bandit = s.Party.PrisonRoster.GetTroopRoster().Where(e => !e.Character.IsHero && e.Number > 0 && e.Character.Occupation == Occupation.Bandit)
                .Select(e => e.Character).FirstOrDefault();
            if (bandit != null) Schedule(s, bandit, null, s.OwnerClan.Leader, "for banditry on the roads", false);
        }

        internal static Execution Schedule(Settlement town, CharacterObject condemned, Hero hero, Hero by, string crime, bool live)
        {
            var e = new Execution { Town = town, Condemned = condemned, Hero = hero, Live = live, By = by ?? town.OwnerClan?.Leader, Crime = crime, Due = NextMorning() };
            Due.Add(e);
            Due.RemoveAll(x => x.Done && x.Due.ElapsedDaysUntilNow > 2f);
            Log.Info($"alive: {condemned.Name} to be executed in {town.Name} at {e.Due} -- {crime}{(hero != null ? (live ? " (held over: native's execution runs at the blow)" : " (a re-enactment: native's execution is done)") : " (at the gallows)")}");
            return e;
        }

        /// <summary>The sentence carried out where nobody saw it (the morning passed): a lord through native's action; a
        /// bandit gone from the prison.</summary>
        internal static void CarryOut(Execution e)
        {
            if (e.Done) return;
            e.Done = true;
            if (e.Pardoned) return;
            if (e.Live) Execute(e);
            else if (e.Bandit && e.Town.Party?.PrisonRoster != null && e.Town.Party.PrisonRoster.Contains(e.Condemned))
                e.Town.Party.PrisonRoster.AddToCounts(e.Condemned, -1);
        }

        // ------------------------------------------------------------------ the player's sentence

        /// <summary>A lord in the player's own town's dungeon (or the player's party) sent to the square the next morning.</summary>
        internal static Execution Sentence(Hero prisoner, Settlement town) =>
            Schedule(town, prisoner.CharacterObject, prisoner, Hero.MainHero, "by your sentence", true);

        private static IEnumerable<Hero> Sentenceable(Settlement town) =>
            (town?.Party?.PrisonRoster?.GetTroopRoster() ?? new List<TaleWorlds.CampaignSystem.Roster.TroopRosterElement>())
                .Concat(MobileParty.MainParty?.PrisonRoster?.GetTroopRoster() ?? new List<TaleWorlds.CampaignSystem.Roster.TroopRosterElement>())
                .Where(e => e.Character.IsHero && e.Character.HeroObject.IsAlive && e.Character.HeroObject.Clan != Clan.PlayerClan)
                .Select(e => e.Character.HeroObject)
                .Where(h => !Due.Any(x => x.Hero == h && !x.Done)).Distinct();

        private void OnSessionLaunched(CampaignGameStarter starter)
        {
            foreach (string menu in new[] { "town_keep_dungeon" })
            {
                starter.AddGameMenuOption(menu, "cwe_public_execution", "{=!}Sentence a prisoner to a public execution", args =>
                {
                    Settlement town = Settlement.CurrentSettlement;
                    return Staged && town != null && town.IsTown && town.OwnerClan == Clan.PlayerClan && Sentenceable(town).Any();
                }, args =>
                {
                    Settlement town = Settlement.CurrentSettlement;
                    var list = Sentenceable(town).Select(h => new InquiryElement(h, h.Name.ToString(), null)).ToList();
                    MBInformationManager.ShowMultiSelectionInquiry(new MultiSelectionInquiryData("Public execution",
                        "Who goes to the block on the square tomorrow morning?", list, true, 1, 1, "Sentence", "Not today",
                        chosen => { if (chosen.FirstOrDefault()?.Identifier is Hero h) Sentence(h, town); }, null), false);
                }, false, 3);
            }
        }
    }

    /// <summary>
    /// The scene (ALIVE_WORLD 9.5): in a town within 350 m of the player at 09:00 on the day due.
    /// <list type="bullet">
    /// <item><b>Who attends:</b> the town's people (more in a prosperous town; a few for a bandit), with its notables in the
    /// front row and, at a lord's execution, the lord who ordered it if he is in town; guards at the block.</item>
    /// <item><b>The build-up:</b> the crowd gathers on the square (the crier's preaching spot; a bandit at the town's own
    /// gallows if it has one, else the native gallows put up), murmuring; the bell (for a lord); the condemned is brought
    /// between two guards and kneels (act_main_story_conspirator_kneel_down_1, its loop); the sentence is read, the
    /// lord's word, the condemned's last words.</item>
    /// <item><b>The plea</b> (a bandit's only: a lord's sentence is his captor's): at the executioner or the condemned
    /// while it is read -- a blood price, or an appeal to the lord's mercy.</item>
    /// <item><b>The blow</b> (the culture's executioner, a two-handed axe, act_cutscene_executioner_action): a killing cut;
    /// for a held-over lord native's execution runs here, consequences and all.</item>
    /// <item><b>The aftermath:</b> the crowd recoils, or cheers a bandit's end; the news of a lord's death is cried in the
    /// realm; the people drift away in two waves, the guards stand by the body, and the square empties unseen.</item>
    /// </list>
    /// </summary>
    public class Executions : MissionLogic
    {
        public const float NearMetres = 350f, BloodPrice = 300;
        public static Executions Instance => Mission.Current?.GetMissionBehavior<Executions>();
        public static bool Enabled => BattleSettings.AliveEvents;
        /// <summary>Tests: stage it at once, not at 09:00 on the day due.</summary>
        public static bool TestNow;

        private static readonly string[] LastWords =
        {
            "I go to my death with a clear conscience.", "Tell my mother I'm sorry.", "Damn you all!", "Mercy... mercy, I beg you!",
            "You'll hang the wrong man one day.", "Make it quick.", "My kin will remember this.",
        };

        private sealed class Scene
        {
            public Execution Execution;
            public Vec3 Block;
            public Vec2 Facing;
            public GameEntity Gallows;
            public Agent Condemned, Executioner, Lord;
            public List<Agent> Guards = new List<Agent>(), Crowd = new List<Agent>(), Front = new List<Agent>();
            public string State = "gathering";   // gathering, procession, reading, blow, aftermath, leaving
            public float Since, LineAt;
            public int Line;
            public string[] Lines;
            public bool PleaOpen, PlayerSaw, FirstWave;
        }

        private Scene _now;
        private float _timer, _t;
        private readonly Random _rng = new Random(9);

        public int Staged { get; private set; }
        public int Carried { get; private set; }
        public int Pardons { get; private set; }
        public int Witnessed { get; private set; }
        public int CrowdReacting { get; private set; }
        public string State => _now?.State ?? "none";
        public Agent CondemnedAgent => _now?.Condemned;
        public Agent ExecutionerAgent => _now?.Executioner;
        public Agent LordAgent => _now?.Lord;
        public int FrontRow => _now?.Front.Count(a => a.IsActive()) ?? 0;
        public int CrowdThere => _now?.Crowd.Concat(_now.Front).Count(a => a.IsActive() && (a.Position.AsVec2 - _now.Block.AsVec2).Length < 16f) ?? 0;
        public int CrowdSize => _now == null ? 0 : _now.Crowd.Count + _now.Front.Count;
        public bool PleaOpen => _now != null && _now.PleaOpen;
        public bool AtGallows => _now?.Gallows != null || (_now != null && _now.Execution.Bandit && _ownGallows);
        internal Execution Current => _now?.Execution;
        private bool _ownGallows;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if ((_timer -= dt) > 0f) return;
            _timer = 0.25f;
            try { Update(); }
            catch (Exception e) { Log.Info($"alive: executions {e.GetType().Name}: {e.Message}\n{e.StackTrace}"); _timer = 5f; }
        }

        protected override void OnEndMission()
        {
            if (_now != null) Clear(_now);
            _now = null;
            base.OnEndMission();
        }

        private static IEnumerable<Agent> All(Scene s) => new[] { s.Condemned, s.Executioner, s.Lord }.Concat(s.Guards).Concat(s.Crowd).Concat(s.Front).Where(a => a != null);

        private void Update()
        {
            Agent me = Mission.MainAgent;
            if (_now != null) { Run(_now, me); return; }
            if (!Enabled || me == null || Context.OpenWorldCampaignContext.InPlayerFight) return;
            var table = AliveSpots.Table(Mission);
            if (table == null) return;
            float h = WorkCalendar.Hour;
            foreach (Execution e in ExecutionsBehavior.Due.Where(x => !x.Done).ToList())
            {
                if (e.Live && !ExecutionsBehavior.StillHeld(e)) { e.Done = true; continue; }   // freed, ransomed, escaped or taken away
                bool due = TestNow || (CampaignTime.Now >= e.Due && h >= 9f && h < 12f);
                if (!due) continue;
                if (!TestNow && CampaignTime.Now.ToHours > e.Due.ToHours + 3) { ExecutionsBehavior.CarryOut(e); Carried++; continue; }   // nobody saw it
                if (!table.TryGetValue(e.Town.StringId, out List<Spot> spots)) continue;
                var (centre, reach) = AliveSpots.Of(e.Town.StringId, spots);
                if ((centre - me.Position.AsVec2).Length - reach > NearMetres) continue;
                if (Stage(e, spots, me)) return;
            }
        }

        // ------------------------------------------------------------------ staging

        private bool Stage(Execution e, List<Spot> spots, Agent me)
        {
            var s = new Scene { Execution = e, Since = _t };
            _ownGallows = false;
            // A bandit at the town's own gallows when it has one; a lord (or a town without gallows) on the square.
            List<Vec3> gallows = e.Bandit ? (Mission.GetMissionBehavior<NativeSettlementLoader>()?.PropPositions(e.Town.StringId, n => n == "gallows") ?? new List<Vec3>()) : new List<Vec3>();
            Spot stand = spots.Where(x => x.Set == "sp_notable_preaching_with_listeners" && x.Name == "sp_npc_instructor").OrderBy(x => (x.At - me.Position).LengthSquared).FirstOrDefault()
                         ?? spots.OrderBy(x => (x.At.AsVec2 - AliveSpots.Of(e.Town.StringId, spots).Centre).LengthSquared).First();
            if (gallows.Count > 0)
            {
                Vec3 g = gallows.OrderBy(x => (x - me.Position).LengthSquared).First();
                Spot near = spots.OrderBy(x => (x.At - g).LengthSquared).First();
                s.Facing = (near.At - g).AsVec2.LengthSquared > 1f ? (near.At - g).AsVec2.Normalized() : new Vec2(0f, 1f);
                s.Block = AlivePeople.Ground(Mission, g + s.Facing.ToVec3() * 3f);
                _ownGallows = true;
            }
            else
            {
                s.Block = stand.At;
                s.Facing = stand.Facing.LengthSquared > 0.01f ? stand.Facing.Normalized() : new Vec2(0f, 1f);
            }
            Vec3 from = From(spots, s.Block);
            if (!from.IsValid) return false;
            CultureObject c = e.Town.Culture;
            s.Condemned = Plain(e.Condemned, from, (s.Block - from).AsVec2, null, standIn: e.Hero != null);
            if (s.Condemned == null) return false;
            for (int i = 0; i < 2; i++) { Agent g = Plain(c.Guard, from + new Vec3(i * 1.2f - 0.6f, -1.2f, 0f), (s.Block - from).AsVec2, null); if (g != null) s.Guards.Add(g); }
            s.Executioner = Plain(c.Executioner ?? c.Guard, From(spots, s.Block + s.Facing.RightVec().ToVec3() * 2f), s.Facing, "peasant_2haxe_1_t1");
            if (e.Bandit && !_ownGallows)   // (a lord on the square: no gallows; a bandit hangs, the native gallows put up)
            {
                try
                {
                    MatrixFrame f = MatrixFrame.Identity;
                    f.rotation.RotateAboutUp((float)Math.Atan2(-s.Facing.x, s.Facing.y));
                    f.origin = AlivePeople.Ground(Mission, s.Block - s.Facing.ToVec3() * 3f);
                    if (AlivePeople.Hidden(f.origin) && GameEntity.PrefabExists("gallows")) s.Gallows = GameEntity.Instantiate(Mission.Scene, "gallows", f, true);
                }
                catch (Exception) { }
            }
            // The front row: the lord who ordered it (a lord's execution, if he is in town) and the town's notables.
            if (!e.Bandit && e.By != null && e.By.IsAlive && e.By != Hero.MainHero && (e.By.CurrentSettlement == e.Town || TestNow))
            {
                s.Lord = Plain(e.By.CharacterObject, From(spots, s.Block + s.Facing.ToVec3() * 5f), -s.Facing, null);
                if (s.Lord != null) Walk(s.Lord, s.Block + s.Facing.ToVec3() * 5f, 1.2f);
            }
            foreach (Hero n in e.Town.Notables.Where(x => x.IsAlive).Take(e.Bandit ? 0 : 2))
            {
                Vec3 at = s.Block + (Rotate(s.Facing, s.Front.Count == 0 ? -0.5f : 0.5f) * 5.5f).ToVec3();
                Agent a = Plain(n.CharacterObject, From(spots, at), (s.Block - at).AsVec2, null);
                if (a == null) continue;
                s.Front.Add(a);
                Walk(a, at, 1.2f);
            }
            // The crowd: a lord draws the town (6 + its prosperity in thousands, at most 14); a bandit a few.
            int crowd = e.Bandit ? 3 + _rng.Next(3) : Math.Min(14, 6 + (int)((e.Town.Town?.Prosperity ?? 0f) / 1000f));
            for (int i = 0; i < crowd; i++)
            {
                float ang = (i - crowd / 2f) * (1.6f / crowd);
                Vec3 at = s.Block + (Rotate(s.Facing, ang) * (8f + (i % 3) * 1.4f)).ToVec3();
                Vec3 cf = From(spots, at);
                if (!cf.IsValid) continue;
                Agent a = AlivePeople.Spawn(Mission, e.Town, AlivePeople.Kind.Adult, AlivePeople.Ground(Mission, cf), (at - cf).AsVec2);
                if (a == null) continue;
                s.Crowd.Add(a);
                Walk(a, at, 1.4f);
            }
            string lord = e.By != null ? e.By.Name.ToString() : $"the lord of {e.Town.Name}";
            var lines = new List<string>
            {
                e.Bandit ? $"{e.Condemned.Name}, taken on the roads, is to hang {e.Crime}." : $"Hear the sentence! {e.Condemned.Name} of {e.Hero?.Clan?.Name.ToString() ?? "no clan"} is to die {e.Crime}.",
            };
            if (s.Lord != null) lines.Add($"{e.By.Name}: Let it be done.");
            lines.Add($"{e.Condemned.Name}: {LastWords[_rng.Next(LastWords.Length)]}");
            s.Lines = lines.ToArray();
            _now = s;
            Staged++;
            Log.Info($"alive: an execution in {e.Town.Name}: {e.Condemned.Name}, {e.Crime} -- {(e.Bandit ? (_ownGallows ? "at the town's gallows" : "at the gallows put up") : "on the square")}, {s.Crowd.Count} gathering, front row {s.Front.Count}{(s.Lord != null ? $", {e.By.Name} attending" : "")}");
            return true;
        }

        private static Vec2 Rotate(Vec2 v, float a) => new Vec2(v.x * MathF.Cos(a) - v.y * MathF.Sin(a), v.x * MathF.Sin(a) + v.y * MathF.Cos(a));

        /// <summary>A guard, the executioner, the condemned, a notable or the lord: the default (warrior) action set, which
        /// holds the kneel and the executioner's actions; civilian clothes; the executioner's axe in hand. standIn: a
        /// condemned lord is played by one of the culture's townsmen with his face and clothes -- a hero's agent is only
        /// ever knocked out by the native roll ("Unconscious" at the blow, run 20261019_013945); the lord himself dies by
        /// native's execution.</summary>
        private Agent Plain(CharacterObject c, Vec3 at, Vec2 dir, string weapon, bool standIn = false)
        {
            if (c == null || !at.IsValid) return null;
            try
            {
                Equipment eq = (c.IsHero ? c.HeroObject.CivilianEquipment : (c.RandomCivilianEquipment ?? c.FirstBattleEquipment)).Clone();
                CharacterObject body = c;
                if (standIn && c.IsHero)
                {
                    CultureObject culture = c.Culture ?? Settlement.CurrentSettlement?.Culture ?? Hero.MainHero.Culture;
                    body = (c.IsFemale ? culture.Townswoman : culture.Townsman) ?? c;
                }
                for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++) eq[i] = EquipmentElement.Invalid;
                eq[EquipmentIndex.Horse] = EquipmentElement.Invalid;
                eq[EquipmentIndex.HorseHarness] = EquipmentElement.Invalid;
                ItemObject w = weapon != null ? MBObjectManager.Instance.GetObject<ItemObject>(weapon) : null;
                if (w != null) eq[EquipmentIndex.WeaponItemBeginSlot] = new EquipmentElement(w);
                Vec2 d = dir.LengthSquared > 0.01f ? dir.Normalized() : new Vec2(0f, 1f);
                Vec3 p = AlivePeople.Ground(Mission, at);
                var data = new AgentBuildData(body).Team(global::CalradiaWorldEngine.Gameplay.Battle.CiviliansTeam.Or(Mission.PlayerTeam)).TroopOrigin(new SideOrigin(body)).Equipment(eq)
                    .InitialPosition(in p).InitialDirection(in d).Controller(AgentControllerType.AI).NoHorses(true).CivilianEquipment(true);
                if (body != c) data = data.BodyProperties(c.HeroObject.BodyProperties).IsFemale(c.IsFemale).Race(c.Race);
                Agent a = Mission.SpawnAgent(data);
                if (a != null && w != null) a.TryToWieldWeaponInSlot(EquipmentIndex.WeaponItemBeginSlot, Agent.WeaponWieldActionType.InstantAfterPickUp, true);
                return a;
            }
            catch (Exception ex)
            {
                Log.Info($"alive: spawning {c.Name} for an execution failed: {ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }

        private Vec3 From(List<Spot> spots, Vec3 there)
        {
            Spot s = spots.Where(x => (x.At - there).Length < 150f && (x.At - there).Length > 8f && AlivePeople.Hidden(x.At))
                .OrderBy(x => (x.At - there).LengthSquared).FirstOrDefault();
            return s?.At ?? Vec3.Invalid;
        }

        private void Walk(Agent a, Vec3 to, float speed)
        {
            if (a == null) return;
            var wp = new WorldPosition(Mission.Scene, AlivePeople.Ground(Mission, to));
            a.SetMaximumSpeedLimit(speed, false);
            a.SetScriptedPosition(ref wp, false);
        }

        private bool Pose(Agent a, string action)
        {
            if (a == null || !a.IsActive()) return false;
            var act = ActionIndexCache.Create(action);
            if (!MBActionSet.CheckActionAnimationClipExists(a.ActionSet, in act)) return false;
            a.SetActionChannel(0, in act, true, startProgress: KneelClip.StartOf(action));   // (anim_kneel_from)
            return true;
        }

        private void Face(Agent a, Vec3 at)
        {
            if (a == null || !a.IsActive()) return;
            Vec3 d = at - a.Position;
            d.z = 0f;
            if (d.LengthSquared > 0.01f) a.LookDirection = d.NormalizedCopy();
        }

        private void Say(Scene s, string line, Agent who, Agent me)
        {
            if (me == null || (me.Position - s.Block).Length > 40f) return;
            s.PlayerSaw = true;
            MBInformationManager.AddQuickInformation(new TextObject("{=!}" + line), 2500, who?.Character);
            InformationManager.DisplayMessage(new InformationMessage(line));
        }

        private static bool There(Agent a, Vec3 at, float within) => a != null && a.IsActive() && (a.Position.AsVec2 - at.AsVec2).Length < within;

        // ------------------------------------------------------------------ running

        private void Run(Scene s, Agent me)
        {
            Execution e = s.Execution;
            if (s.Condemned == null || (!s.Condemned.IsActive() && (s.State == "gathering" || s.State == "procession")))
            {
                Leave(s, "the condemned is gone");
            }
            switch (s.State)
            {
                case "gathering":
                    // The crowd first; the condemned waits out of sight with his guards.
                    s.Condemned.DisableScriptedMovement();
                    Murmur(s);
                    int there = s.Crowd.Concat(s.Front).Count(a => There(a, s.Block, 16f));
                    if (_t - s.Since > 8f && (there >= Math.Max(1, (s.Crowd.Count + s.Front.Count) / 2) || _t - s.Since > 40f))
                    {
                        if (!e.Bandit) Mission.MakeSound(SoundEvent.GetEventIdFromString("event:/mission/ambient/detail/distant_bells"), s.Block, false, true, -1, -1);
                        Walk(s.Condemned, s.Block, 1.1f);
                        for (int i = 0; i < s.Guards.Count; i++) Walk(s.Guards[i], Beside(s, i == 0 ? -1.5f : 1.5f), 1.1f);
                        if (s.Executioner != null) Walk(s.Executioner, s.Block + s.Facing.RightVec().ToVec3() * 1.3f, 1.2f);
                        s.State = "procession";
                        s.Since = _t;
                        Log.Info($"alive: {e.Condemned.Name} brought out ({there} watching)");
                    }
                    break;
                case "procession":
                    Murmur(s);
                    if (There(s.Executioner, s.Block + s.Facing.RightVec().ToVec3() * 1.3f, 1.5f))
                    {
                        Face(s.Executioner, s.Block);
                        if (s.Executioner.GetCurrentAction(0) == ActionIndexCache.act_none) Pose(s.Executioner, "act_cutscene_executioner_idle");
                    }
                    if (There(s.Condemned, s.Block, 1.5f))
                    {
                        s.Condemned.DisableScriptedMovement();
                        s.Condemned.LookDirection = s.Facing.ToVec3();
                        Pose(s.Condemned, "act_main_story_conspirator_kneel_down_1");
                        foreach (Agent g in s.Guards) Face(g, s.Block);
                        s.State = "reading";
                        s.Since = s.LineAt = _t;
                        s.Line = 0;
                        s.PleaOpen = e.Bandit;   // a lord's sentence is his captor's to give
                        Log.Info($"alive: the sentence on {e.Condemned.Name} read in {e.Town.Name} (the player {(me != null ? (me.Position - s.Block).Length : -1f):F0} m off, {CrowdThere} watching)");
                    }
                    else if (_t - s.Since > 120f) Leave(s, "the condemned never reached the block");
                    break;
                case "reading":
                    if (s.Condemned.GetCurrentAction(0).GetName() == "act_main_story_conspirator_kneel_down_1" && s.Condemned.GetCurrentActionProgress(0) > (BattleSettings.AnimKneelFrom ? KneelClip.Down : 0.95f))
                        Pose(s.Condemned, "act_main_story_conspirator_kneel_down_1_continue");
                    if (s.Line < s.Lines.Length && _t >= s.LineAt)
                    {
                        Agent who = s.Line == 0 ? s.Guards.FirstOrDefault() : s.Lines[s.Line].StartsWith(e.Condemned.Name.ToString()) ? s.Condemned : s.Lord;
                        Say(s, s.Lines[s.Line], who, me);
                        s.Line++;
                        s.LineAt = _t + 4f;
                    }
                    if (e.Pardoned)
                    {
                        s.PleaOpen = false;
                        s.Condemned.SetActionChannel(0, ActionIndexCache.act_none, true);
                        foreach (Agent a in s.Crowd) Pose(a, "act_cheer_" + (1 + _rng.Next(4)));
                        Say(s, $"{e.Condemned.Name} is spared.", s.Guards.FirstOrDefault(), me);
                        Pardons++;
                        ExecutionsBehavior.CarryOut(e);
                        s.State = "aftermath";
                        s.Since = _t;
                        break;
                    }
                    if (s.Line >= s.Lines.Length && _t >= s.LineAt)
                    {
                        s.PleaOpen = false;
                        if (!Pose(s.Executioner, "act_cutscene_executioner_action")) Log.Info("alive: the executioner's action has no clip in his set");
                        s.State = "blow";
                        s.Since = _t;
                    }
                    break;
                case "blow":
                    if (_t - s.Since > 1.4f)
                    {
                        if (s.Condemned.IsActive()) Behead(s);
                        if (e.Live) ExecutionsBehavior.Execute(e);   // native's execution and its consequences, here
                        CrowdReacting = 0;
                        foreach (Agent a in s.Crowd.Concat(s.Front))
                        {
                            bool ok = e.Bandit && _rng.Next(3) != 0 ? Pose(a, "act_cheer_" + (1 + _rng.Next(4))) : Pose(a, "act_scared_reaction_" + (1 + _rng.Next(2)));
                            if (ok) CrowdReacting++;
                        }
                        if (s.PlayerSaw || (me != null && (me.Position - s.Block).Length < 40f)) Witnessed++;
                        if (!e.Bandit && e.Town.MapFaction is Kingdom k)
                            ProclamationsBehavior.Add(k, $"{e.Condemned.Name} was put to death in {e.Town.Name} {e.Crime}.");
                        ExecutionsBehavior.CarryOut(e);
                        Carried++;
                        Log.Info($"alive: {e.Condemned.Name} executed in {e.Town.Name} ({CrowdReacting} of {s.Crowd.Count + s.Front.Count} reacting; witnessed by the player {s.PlayerSaw})");
                        s.State = "aftermath";
                        s.Since = _t;
                    }
                    break;
                case "aftermath":
                    // Reactions settle into talk; the first wave goes at 8 s, the rest at 20 s; the guards stand by the body.
                    if (_t - s.Since > 4f) foreach (Agent a in s.Crowd.Where(x => x.IsActive() && x.GetCurrentAction(0) == ActionIndexCache.act_none)) Pose(a, _rng.Next(2) == 0 ? "act_gossip_2" : "act_listen_1");
                    if (!s.FirstWave && _t - s.Since > 8f)
                    {
                        s.FirstWave = true;
                        foreach (Agent a in s.Crowd.Where((x, i) => i % 2 == 0)) Off(s, a);
                        Pose(s.Executioner, "act_none");
                        if (s.Executioner != null) s.Executioner.SetActionChannel(0, ActionIndexCache.act_none, true);
                    }
                    if (_t - s.Since > 20f) Leave(s, "done");
                    break;
                case "leaving":
                    foreach (Agent a in All(s).Where(x => x.IsActive() || x.State == AgentState.Killed).ToList())
                    {
                        if (!AlivePeople.Hidden(a.Position)) continue;
                        a.FadeOut(!a.IsActive(), true);
                    }
                    if (s.Gallows != null && AlivePeople.Hidden(s.Gallows.GlobalPosition)) { try { s.Gallows.Remove(0); } catch (Exception) { } s.Gallows = null; }
                    if (All(s).All(x => !x.IsActive() && x.State != AgentState.Killed) && s.Gallows == null) { _now = null; Log.Info($"alive: the square of {e.Town.Name} empty again"); }
                    else if (_t - s.Since > 30f) { s.Since = _t; foreach (Agent a in All(s).Where(x => x.IsActive())) Off(s, a); }
                    break;
            }
            if (me != null && (me.Position - s.Block).Length > 700f && s.State != "leaving") Leave(s, "the player went away");
        }

        private Vec3 Beside(Scene s, float side) => s.Block + s.Facing.RightVec().ToVec3() * side - s.Facing.ToVec3() * 0.8f;

        /// <summary>The gathered crowd faces the block and talks among itself.</summary>
        private void Murmur(Scene s)
        {
            foreach (Agent a in s.Crowd.Concat(s.Front).Where(x => There(x, s.Block, 16f) && x.GetCurrentAction(0) == ActionIndexCache.act_none))
            {
                a.DisableScriptedMovement();
                Face(a, s.Block);
                Pose(a, _rng.Next(3) == 0 ? "act_scared_idle_1" : _rng.Next(2) == 0 ? "act_gossip_2" : "act_listen_1");
            }
            if (s.Lord != null && There(s.Lord, s.Block + s.Facing.ToVec3() * 5f, 1.5f)) Face(s.Lord, s.Block);
        }

        /// <summary>The blow: a cut from the executioner, killing (Mission.KillAgentCheat's blunt blow only knocked the
        /// condemned out: "Unconscious", run 20261018_185703).</summary>
        private void Behead(Scene s)
        {
            Agent c = s.Condemned;
            Arena.ArenaPocket.Doomed.Add(c);
            try
            {
                var b = new Blow(s.Executioner?.Index ?? -1)
                {
                    DamageType = DamageTypes.Cut,
                    BoneIndex = c.Monster.HeadLookDirectionBoneIndex,
                    GlobalPosition = c.Position + new Vec3(0f, 0f, c.GetEyeGlobalHeight()),
                    BaseMagnitude = 2000f,
                    InflictedDamage = 2000,
                    SwingDirection = c.LookDirection,
                    DamagedPercentage = 1f,
                };
                b.WeaponRecord.FillAsMeleeBlow(null, null, -1, -1);
                c.Die(b, Agent.KillInfo.Invalid);
            }
            catch (Exception e)
            {
                Log.Info($"alive: the blow failed ({e.GetType().Name}: {e.Message}) -- the cheat blow instead");
                Mission.KillAgentCheat(c);
            }
        }

        private void Leave(Scene s, string why)
        {
            if (s.State == "leaving") return;
            if (!s.Execution.Done) ExecutionsBehavior.CarryOut(s.Execution);
            Log.Info($"alive: the execution scene in {s.Execution.Town.Name} breaks up -- {why}");
            s.State = "leaving";
            s.Since = _t;
            s.PleaOpen = false;
            foreach (Agent a in All(s).Where(x => x.IsActive() && !s.Guards.Contains(x))) Off(s, a);
            foreach (Agent g in s.Guards) Off(s, g);   // (they go last: the body is out of sight by then or the square empty)
        }

        private void Off(Scene s, Agent a)
        {
            if (a == null || !a.IsActive()) return;
            a.SetActionChannel(0, ActionIndexCache.act_none, true);
            var spots = AliveSpots.Table(Mission)?.TryGetValue(s.Execution.Town.StringId, out List<Spot> l) == true ? l : null;
            Spot to = spots?.Where(x => AlivePeople.Hidden(x.At) && (x.At - a.Position).Length > 10f).OrderBy(x => (x.At - a.Position).LengthSquared).FirstOrDefault();
            if (to != null) Walk(a, to.At, 1.3f);
        }

        private void Clear(Scene s)
        {
            foreach (Agent a in All(s)) if (a.IsActive() || a.State == AgentState.Killed) { try { a.FadeOut(true, true); } catch (Exception) { } }
            try { s.Gallows?.Remove(0); } catch (Exception) { }
        }

        /// <summary>The player's plea for a condemned bandit (tests call it directly): a blood price to the lord, or an
        /// appeal to his mercy (a harsh lord, Mercy below 0, holds it against the player: relation -2; another +1).</summary>
        internal bool Plead(bool pay)
        {
            if (_now == null || !_now.PleaOpen) return false;
            Execution e = _now.Execution;
            Hero lord = e.Town.OwnerClan?.Leader;
            if (pay)
            {
                if (Hero.MainHero.Gold < BloodPrice) return false;
                GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, lord, (int)BloodPrice);
            }
            else if (lord != null)
            {
                int mercy = lord.GetTraitLevel(DefaultTraits.Mercy);
                ChangeRelationAction.ApplyPlayerRelation(lord, mercy < 0 ? -2 : 1);
            }
            e.Pardoned = true;
            Log.Info($"alive: the player pleads for {e.Condemned.Name} in {e.Town.Name} -- {(pay ? $"a blood price of {BloodPrice} to {lord?.Name}" : $"an appeal to {lord?.Name}'s mercy")}; spared");
            return true;
        }

        internal bool IsPleaTarget(Agent a) => _now != null && _now.PleaOpen && (a == _now.Executioner || a == _now.Condemned);
    }

    /// <summary>"Plead for mercy", at the executioner or the condemned bandit while the sentence is read.</summary>
    public class PleadHandler : IInteractionHandler
    {
        public string Id => "plead";

        public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
        {
            verb = new TextObject("{=!}Plead for mercy");
            Executions x = Executions.Instance;
            return x != null && target is Agent a && x.IsPleaTarget(a);
        }

        public bool Interact(Agent player, IFocusable target)
        {
            Executions x = Executions.Instance;
            if (x == null) return false;
            Execution e = x.Current;
            InformationManager.ShowInquiry(new InquiryData("Plead for mercy",
                $"{e?.Condemned.Name} kneels at the gallows. You may pay the lord a blood price of {Executions.BloodPrice} denars, or appeal to his mercy.",
                true, true, $"Pay {Executions.BloodPrice}", "Appeal to mercy",
                () => x.Plead(true), () => x.Plead(false)), true);
            return true;
        }
    }
}
