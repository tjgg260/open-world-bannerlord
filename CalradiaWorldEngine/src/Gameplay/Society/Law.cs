using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Conversation;
using CalradiaWorldEngine.Gameplay.Settlements;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Society
{
    /// <summary>
    /// Crime and law in the open world (WISHLIST_SOCIETY_WAR.md section 4; battle_settings <c>society_law</c>), and
    /// the disguise at a hostile gate (section 3, <c>society_recognition</c>). Native crime ratings, fines and
    /// judgement are used as they are; what is new:
    /// <list type="bullet">
    /// <item><b>Crime, when witnessed.</b> Hitting a townsman, villager or guard who is not an enemy: +2, knocking one
    /// down or killing: +15 (a guard: twice that), with the settlement's realm -- only if someone (not the victim) sees
    /// it: within 30 m and a clear line of sight. A guard who sees it comes to arrest the player at once.</item>
    /// <item><b>Arrest.</b> In a realm where the player's crime is Moderate (30+), a guard who recognises them
    /// (<see cref="Recognition"/>) walks up and speaks: pay the fine (native cost: what PayForCrimeAction takes), yield (the native judgement menu
    /// when inside the town, else taken prisoner), or resist (+10, the town's guards attack until the player is 120 m
    /// clear of them).</item>
    /// <item><b>A hostile town, disguised.</b> A town that will not let the player in (at war, or crime) lets them
    /// through if they are disguised by what they wear and the guards fail to see through it: the native
    /// DisguiseDetectionModel's chance, less for a known face (fame and familiarity). Inside, the native disguise
    /// limits apply (Campaign.IsMainHeroDisguised). Seen through: +10 and a guard's arrest. Not disguised, the guards of
    /// a realm at war attack a player they recognise near the gate.</item>
    /// <item><b>Contraband.</b> War gear in bulk (more than 10 weapons or armour pieces in the baggage) into a town of a
    /// realm at war, for anyone not of that realm (decision 2: the doc's "weapons into a town under a war policy";
    /// not a ruler's policy yet). The gate guards search half the time by day, a quarter at night, less with Roguery;
    /// the Roguery perk Smuggler Connections walks it through. Found: confiscated, +5 to +25.</item>
    /// </list>
    /// Decisions taken: only bounty hunters hunt outlaws, not lords' armies (decision 1, the doc's default); tolls do
    /// not charge AI caravans (3: toll points are not built yet); native execution stays a possible sentence (4: the
    /// native judgement is used unchanged). Outlaws and bounty hunters: <see cref="Bounties"/>.
    /// </summary>
    public class LawLogic : MissionLogic
    {
        /// <summary>Questioned (R-150 deeds_spoken): no arrest; a guard stops a bad name the town has heard of (crime or raid known).</summary>
        public enum Reason { Crime, Disguise, Enemy, Questioned }
        public enum Outcome { None, Pay, Surrender, Resist, Answer, Toll, Push }

        public static LawLogic Instance => Mission.Current?.GetMissionBehavior<LawLogic>();

        private const float WitnessRange = 30f, GuardSight = 20f, ResistClear = 120f;

        // ---- the arrest
        public Agent ArrestGuard { get; private set; }
        private float _lastCrimeDeed = -999f;
        private bool _lastDeedKill;
        public IFaction ArrestFaction { get; private set; }
        public Settlement ArrestSettlement { get; private set; }
        public Reason ArrestReason { get; private set; }
        public Outcome LastOutcome { get; private set; }
        public int Fine { get; private set; }
        private float _arrestFor, _cooldownUntil, _t, _timer, _sightingTimer;
        private bool _talking;
        private readonly Dictionary<Agent, float> _lookedAt = new Dictionary<Agent, float>();

        // ---- guards turned on the player: their team before
        private readonly Dictionary<Agent, Team> _hostile = new Dictionary<Agent, Team>();
        private float _hostileSince;
        private readonly Dictionary<Agent, float> _fleeing = new Dictionary<Agent, float>();
        private float _bareFor, _lastBlow = -100f;
        private bool _downInFight, _fightAnnounced;
        /// <summary>The town of the fight on now (or the last).</summary>
        public Settlement FightSettlement { get; private set; }
        public bool InTownFight => _hostile.Count > 0;
        public string LastFightEnd { get; private set; }
        public int FightsStarted { get; private set; }
        public int Fled { get; private set; }
        public int Murders { get; private set; }
        public int Wins { get; private set; }
        public int Escapes { get; private set; }
        public int Yields { get; private set; }
        public int Taken { get; private set; }

        // ---- stats (tests)
        public int Crimes { get; private set; }
        public int Unwitnessed { get; private set; }
        public int Arrests { get; private set; }
        public int DisguiseTries { get; private set; }
        public int DisguisePasses { get; private set; }
        public int Searches { get; private set; }
        public int Confiscations { get; private set; }
        public string LastCrime { get; private set; }
        public string LastGate { get; private set; }
        public int HostileGuards => _hostile.Keys.Count(a => a.IsActive());
        /// <summary>The hostile town the player walked into disguised (null: not disguised).</summary>
        public Settlement DisguisedIn { get; private set; }

        /// <summary>The disguise ends 400 m out of the town, or once the player wears war gear again.</summary>
        private void TickDisguise(Agent me)
        {
            Settlement s = DisguisedIn;
            if (s == null) return;
            float d = (LivingWorld.MapToScene(s.Position.ToVec2()) - me.Position.AsVec2).Length;
            bool gear = !Recognition.IsDisguised(me);
            if (d < 400f && !gear) return;
            DisguisedIn = null;
            if (Campaign.Current != null) Campaign.Current.IsMainHeroDisguised = false;
            Log.Info($"law: no longer in disguise ({(gear ? "war gear on, or your men near" : $"{d:F0} m from {s.Name}")})");
            if (gear && d < 400f) InformationManager.DisplayMessage(new InformationMessage($"Your disguise is gone -- the guards of {s.Name} may know you now."));
        }

        public override void AfterStart()
        {
            if (Campaign.Current != null && Campaign.Current.IsMainHeroDisguised && MobileParty.MainParty.CurrentSettlement == null)
            {
                // (DisguisedIn is not saved but native's flag is: a disguise from before the load would block trade, the port and
                // the arena everywhere until the next visit ended.)
                Campaign.Current.IsMainHeroDisguised = false;
                Log.Info("law: a disguise from before the load is dropped");
            }
            SettlementPresence.EnteredSettlement += OnEntered;
            SettlementPresence.LeftSettlement += OnLeft;
            SettlementPresence.RefusedSettlement += OnRefused;
        }

        public override void OnRemoveBehavior()
        {
            SettlementPresence.EnteredSettlement -= OnEntered;
            SettlementPresence.LeftSettlement -= OnLeft;
            SettlementPresence.RefusedSettlement -= OnRefused;
            if (Campaign.Current?.ConversationManager != null) Campaign.Current.ConversationManager.ConversationEnd -= OnArrestTalkEnd;
            base.OnRemoveBehavior();
        }

        // ------------------------------------------------------------------ crimes

        public override void OnAgentHit(Agent affectedAgent, Agent affectorAgent, in MissionWeapon affectorWeapon, in Blow blow, in AttackCollisionData attackCollisionData)
        {
            if (!BattleSettings.TownFights || affectorAgent == null || affectorAgent != Mission.MainAgent || affectedAgent == null || !affectedAgent.IsActive()) return;
            _lastBlow = _t;
            Crime(affectedAgent, false);
        }

        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            if (affectedAgent == null || agentState != AgentState.Killed && agentState != AgentState.Unconscious) return;
            // The player struck down by the guards of a town fight: taken, as native takes a hero who loses a fight there.
            if (WorkerMarshal.IsMain(affectedAgent) && _hostile.Count > 0 && agentState == AgentState.Unconscious) { _downInFight = true; return; }
            if (!BattleSettings.TownFights || affectorAgent == null || !WorkerMarshal.IsMain(affectorAgent)) return;
            Crime(affectedAgent, true, agentState == AgentState.Killed);
        }

        /// <summary>A blow by the player on someone: a crime if the victim is a peaceful subject of a settlement here and
        /// someone saw it (tests call it directly). Seen or not, the victim reacts -- flees, or fights back if armed -- and
        /// a hero killed is native's murder. Seen, a blow on a guard, a man knocked down or killed, or any blow while the
        /// guards are already on the player brings the guards near down on them (<see cref="TurnGuards"/>); a lesser blow a
        /// guard sees brings him to arrest the player.</summary>
        public bool Crime(Agent victim, bool downed, bool killed = false)
        {
            try
            {
                Agent me = Mission.MainAgent;
                if (me == null || victim == me || !victim.IsHuman || OpenWorldCampaignContext.InPlayerFight || PlayerCaptivity.IsCaptive || Interiors.Interiors.Current?.LocationId == "arena") return false;   // (arena bouts are sport)
                if (Party.PartyPresence.Instance?.PlayerMen.Contains(victim) == true) return false;
                _lastBlow = _t;
                bool turned = _hostile.ContainsKey(victim);
                if (victim.IsEnemyOf(me) && !turned) return false;   // an enemy: a fight, not a crime
                if (Quests.QuestScenes.Enabled && victim.GetComponent<SandBox.CampaignAgentComponent>()?.AgentNavigator?.MemberOfAlley is Alley gang &&
                    gang.Owner != Hero.MainHero) return false;   // native: a blow on a gang member starts the alley brawl (MissionAlleyHandler.OnAgentHit), no crime
                if (Party.PartyPresence.Instance?.PartyOf(victim) != null) return false;   // a party's man: native hostility rules (BeHostileAction)
                if (Raids.RaidPresence.Instance?.IsAiLooter(victim) == true) return false;   // a raider's looter (VC2): the blow is the native join, not a crime
                if (victim.Character is CharacterObject vc && vc.Occupation == Occupation.Bandit) return false;   // a hideout's bandits (Gameplay/Hideouts) are fair game
                if (MobileParty.MainParty.MapEvent != null || Raids.RaidPresence.Instance?.PlayerRaiding == true) return false;   // a raid or battle in place: native crime (BeHostileAction) already counts it
                Settlement s = SettlementHere(WorkerMarshal.PositionOf(victim).AsVec2);
                if (s?.MapFaction == null || s.MapFaction == MobileParty.MainParty.MapFaction && s.OwnerClan == Clan.PlayerClan) return false;
                bool guard = IsGuard(victim);
                Hero hero = (victim.Character as CharacterObject)?.HeroObject;
                bool murder = killed && hero != null && hero != Hero.MainHero && hero.IsAlive;
                float delta = murder ? 40f : (downed ? 15f : 2f) * (guard ? 2f : 1f) * (turned ? 0.5f : 1f);
                bool fightOn = _hostile.Keys.Any(a => a != null && a.IsActive() && IsGuard(a));   // before React: the guards are on the player (an armed townsman fighting back is not)
                React(victim, s);
                if (murder) Murder(hero);
                // (A guard struck knows who struck him: his own witness, and he calls the others.)
                Agent witness = Witness(WorkerMarshal.PositionOf(victim), victim) ?? (guard && victim.IsActive() ? victim : null);
                if (witness == null)
                {
                    Unwitnessed++;
                    LastCrime = $"{(killed ? "killed" : downed ? "downed" : "hit")} {victim.Name} in {s.Name}, unseen";
                    return false;
                }
                ChangeCrimeRatingAction.Apply(s.MapFaction, delta, true);
                SocietyBehavior.Instance?.AddRepute(s.StringId, 2f);
                SocietyBehavior.Instance?.NoteSighting(s.MapFaction, me.Position.AsVec2, s.StringId, witness.Name);
                Crimes++;
                if (_t - _lastCrimeDeed > 120f || killed && !_lastDeedKill)   // (a brawl is one piece of news, not one a blow; a killing is another)
                {
                    _lastCrimeDeed = _t;
                    _lastDeedKill = killed;
                    Companions.Deeds.Add(new Companions.Deed { Kind = Companions.DeedKind.Crime, When = CampaignTime.Now, Who = victim.Name?.ToString(), Against = s.MapFaction?.StringId,
                        Text = $"was seen to {(killed ? "kill" : downed ? "strike down" : "hit")} {(victim.IsFemale ? "a woman" : "a man")} in {s.Name}" });
                }
                LastCrime = $"{(killed ? "killed" : downed ? "downed" : "hit")} {victim.Name} in {s.Name}, seen by {witness.Name}: +{delta:F0} with {s.MapFaction.Name} (now {s.MapFaction.MainHeroCrimeRating:F0})";
                Log.Info("law: " + LastCrime);
                if (guard || downed || fightOn)
                {
                    if (ArrestGuard != null) EndArrest(0f);
                    TurnGuards(s, me, guard ? "a guard struck" : downed ? "a man struck down" : "the fight goes on");
                }
                else if (ArrestGuard == null && (IsGuard(witness) ? witness : Witness(WorkerMarshal.PositionOf(victim), victim, guardsOnly: true)) is Agent g) StartArrest(g, s, Reason.Crime);
                return true;
            }
            catch (Exception e)
            {
                Log.Info($"law: crime check failed: {e.GetType().Name}: {e.Message}");
                return false;
            }
        }

        /// <summary>The victim of a blow: an armed man (a guard, anyone with a weapon) fights back; anyone else runs from the
        /// player, and so do the unarmed who stand near (native's alarmed townsfolk: the world strips their flee behaviour
        /// with MissionAgentHandler's, so they are walked off by hand).</summary>
        private void React(Agent victim, Settlement s)
        {
            Agent me = Mission.MainAgent;
            if (me == null || _hostile.ContainsKey(victim) || _fleeing.ContainsKey(victim) && victim.IsActive()) return;
            if (victim.IsActive() && (IsGuard(victim) || Armed(victim)))
            {
                Hostile(victim, s);
                Log.Info($"law: {victim.Name} fights back");
                return;
            }
            foreach (Agent a in Mission.Agents.Where(a => a.IsActive() && a.IsHuman && !a.IsMainAgent && (a == victim || (a.Position - WorkerMarshal.PositionOf(victim)).Length < 12f)).ToList())
            {
                if (a != victim && (IsGuard(a) || Armed(a) || _fleeing.ContainsKey(a) || _hostile.ContainsKey(a) || a.IsEnemyOf(me))) continue;
                if (Party.PartyPresence.Instance?.PartyOf(a) != null || Party.PartyPresence.Instance?.PlayerMen.Contains(a) == true) continue;
                Vec2 away = a.Position.AsVec2 - me.Position.AsVec2;
                away = away.LengthSquared > 0.01f ? away.Normalized() : new Vec2(1f, 0f);
                Vec2 p = a.Position.AsVec2 + away * 30f;
                var wp = new WorldPosition(Mission.Scene, p.ToVec3(Mission.Scene.GetTerrainHeight(p, true)));
                if (a.IsAIControlled && a.HumanAIComponent == null) a.AddComponent(new HumanAIComponent(a));
                a.SetWatchState(Agent.WatchState.Alarmed);
                a.SetScriptedPosition(ref wp, false, Agent.AIScriptedFrameFlags.NoAttack);
                _fleeing[a] = _t;
                Fled++;
            }
        }

        private static bool Armed(Agent a)
        {
            for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.ExtraWeaponSlot; i++)
            {
                MissionWeapon w = a.Equipment[i];
                if (!w.IsEmpty && w.CurrentUsageItem != null && w.CurrentUsageItem.IsMeleeWeapon) return true;
            }
            return false;
        }

        /// <summary>A hero killed by the player: native's murder (the hero dies in the campaign, with native's relation and
        /// clan consequences -- KillCharacterAction's), not an agent that comes back next visit.</summary>
        private void Murder(Hero hero)
        {
            try
            {
                KillCharacterAction.ApplyByMurder(hero, Hero.MainHero, true);
                Murders++;
                Log.Info($"law: {hero.Name} murdered by the player (native KillCharacterAction.ApplyByMurder)");
            }
            catch (Exception e) { Log.Info($"law: the murder of {hero.Name} failed: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>Someone (not the victim, not the player or their men) who sees the spot: within 30 m, a clear line.</summary>
        public Agent Witness(Vec3 at, Agent victim, bool guardsOnly = false)
        {
            Agent me = Mission.MainAgent;
            var mine = new HashSet<Agent>(Party.PartyPresence.Instance?.PlayerMen ?? Enumerable.Empty<Agent>());
            foreach (Agent a in Mission.Agents.Where(a => a.IsActive() && a.IsHuman && a != victim && a != me && (a.Position - at).LengthSquared < WitnessRange * WitnessRange && !mine.Contains(a))
                         .OrderBy(a => (a.Position - at).LengthSquared))
            {
                if ((a.Position - at).Length > WitnessRange) break;
                if ((!guardsOnly || IsGuard(a)) && Sees(a, at)) return a;
            }
            return null;
        }

        private bool Sees(Agent a, Vec3 at)
        {
            Vec3 eye = a.Position + new Vec3(0f, 0f, 1.6f);
            Vec3 spot = at + new Vec3(0f, 0f, 1.2f);
            try { return Mission.Scene.CheckPointCanSeePoint(eye, spot, null); } catch (Exception) { return true; }
        }

        public static bool IsGuard(Agent a) =>
            a?.Character is CharacterObject c && !c.IsHero && (c.Occupation == Occupation.Guard || c.Occupation == Occupation.PrisonGuard || c.Occupation == Occupation.Soldier) &&
            Party.PartyPresence.Instance?.PartyOf(a) == null && Party.PartyPresence.Instance?.IsPrisonerWalker(a) != true &&
            Mission.Current?.GetMissionBehavior<OpenWorldBattles>()?.IsFighter(a) != true;   // (a field battle's man is no town guard: one came to arrest, was faded with his battle mid-talk, and the game died)

        /// <summary>The town, castle or village whose ground a point is on (its visit area, or 250 m of it).</summary>
        public static Settlement SettlementHere(Vec2 scene)
        {
            Settlement inside = SettlementPresence.Instance?.Inside;
            if (inside != null) return inside;
            Settlement s = Recognition.Nearest(scene);
            if (s == null) return null;
            return (LivingWorld.MapToScene(s.Position.ToVec2()) - scene).Length < 250f ? s : null;
        }

        // ------------------------------------------------------------------ the watch

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if ((_timer -= dt) > 0f) return;
            _timer = 1f;
            try
            {
                // Not over a battle, an encounter, a visible menu or a captivity (an arrest pending when a battle starts walked up and
                // opened its talk mid-fight; native's own crime handler asks for a free hero too).
                bool busy = OpenWorldCampaignContext.InPlayerFight || MobileParty.MainParty.MapEvent != null || PlayerCaptivity.IsCaptive
                            || Menus.OpenWorldMenuView.Instance?.MenuViewContext != null || Quests.WorldFightHandler.Instance?.IsThereActiveFight() == true;
                if (_downInFight) { if (busy) { _downInFight = false; StandDown("a battle took over"); } else TakenInFight(); return; }
                Agent me = Mission.MainAgent;
                if (me == null || !me.IsActive() || Campaign.Current == null) return;
                if (_fleeing.Count > 0) TickFleeing();
                if (_hostile.Count > 0) TickHostile(me);
                TickDisguise(me);
                if (!BattleSettings.TownFights && !BattleSettings.SocietyRecognition) return;
                if (ArrestGuard != null) { if (busy && !_talking) EndArrest(30f); else TickArrest(me); return; }
                if (busy || _t < _cooldownUntil || _hostile.Count > 0 || Campaign.Current.ConversationManager.IsConversationInProgress) return;
                WatchGuards(me);
                if ((_sightingTimer -= 1f) <= 0f) { _sightingTimer = 10f; NoteSightings(me); }
            }
            catch (Exception e)
            {
                Log.Info($"law: watch failed: {e.GetType().Name}: {e.Message}");
                _timer = 10f;
            }
        }

        /// <summary>Guards near the player look at them (each at most every 10 s): a wanted criminal recognised is arrested;
        /// an enemy of the realm recognised near its gate is attacked.</summary>
        /// <summary>Suspicion (battle_settings suspicion; WISHLIST_SOCIETY_WAR 3c, 3d): what the guards make of the player, 0..1. Each second
        /// the guard with the best chance of knowing them (<see cref="Recognition"/>) who has a clear line to them (Sees: a ray from his
        /// eye, so walls and houses hide the player) raises it by that chance x 0.25 (half as much again when the player runs, which draws
        /// the eye); out of sight it cools 0.06 a second. At 0.35 and 0.7 the player is told a guard is looking; at 1 that guard acts: the
        /// arrest, or the call to arms against an enemy. A disguise is held by keeping it low.</summary>
        public float Suspicion => _suspicion;
        private float _suspicion, _susTold;

        private void Cool()
        {
            _suspicion = Math.Max(0f, _suspicion - 0.06f);
            if (_suspicion < 0.2f) _susTold = 0f;
        }

        private void WatchGuards(Agent me)
        {
            Settlement s = SettlementHere(me.Position.AsVec2);
            if (s?.MapFaction == null || s.MapFaction == MobileParty.MainParty.MapFaction) { if (s != null) WatchName(me, s); Cool(); return; }
            bool wanted = BattleSettings.TownFights && (Campaign.Current.Models.CrimeModel.IsPlayerCrimeRatingModerate(s.MapFaction) || Campaign.Current.Models.CrimeModel.IsPlayerCrimeRatingSevere(s.MapFaction));
            bool enemy = BattleSettings.SocietyRecognition && s.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction) && !Campaign.Current.IsMainHeroDisguised;
            if (!wanted && !enemy) { WatchName(me, s); Cool(); return; }
            if (BattleSettings.Suspicion) { WatchSuspicion(me, s, wanted); return; }
            if (_lookedAt.Count > 256) _lookedAt.Clear();   // (removed agents would stay referenced for the whole session)
            foreach (Agent g in Mission.Agents.Where(a => a.IsActive() && (a.Position - me.Position).Length < GuardSight && IsGuard(a)).ToList())
            {
                if (_lookedAt.TryGetValue(g, out float at) && _t - at < 10f) continue;
                _lookedAt[g] = _t;
                if (!Sees(g, me.Position)) continue;
                Recognition.Cues cues = Recognition.Evaluate(g, me);
                if (MBRandom.RandomFloat >= cues.Total) continue;
                Log.Info($"law: {g.Name} in {s.Name} knows the player ({cues}) -- {(wanted ? "wanted" : "an enemy")}");
                SocietyBehavior.Instance?.NoteSighting(s.MapFaction, me.Position.AsVec2, s.StringId, g.Name);
                if (wanted) StartArrest(g, s, Reason.Crime);
                else TurnGuards(s, me, "an enemy of the realm, recognised");
                return;
            }
        }

        /// <summary>R-150 deeds_spoken: a town that has heard the player is a criminal or a raider (and thinks ill of them: standing at or
        /// under DeedStandingRules.SuspectAt) sends one guard who sees them to stop and question them, at most once a day a town and
        /// never past the arrest line (that is the arrest above). Looked at every 10 s.</summary>
        private void WatchName(Agent me, Settlement s)
        {
            if (!BattleSettings.DeedsSpoken || _t < _nameNext) return;
            _nameNext = _t + 10f;
            try
            {
                if (s.MapFaction == null || Companions.DeedsSpoken.QuestionedToday(s)) return;
                double standing = Companions.DeedsSpoken.Standing(s);
                if (!Companions.DeedStandingRules.GuardStops(standing, Companions.DeedsSpoken.CrimeKnown(s), s.MapFaction.MainHeroCrimeRating, 30f, false)) return;
                Agent guard = null;
                float best = GuardSight;
                foreach (Agent a in Mission.Agents)
                {
                    if (!a.IsActive() || !IsGuard(a)) continue;
                    float d = (a.Position - me.Position).Length;
                    if (d < best && Sees(a, me.Position)) { best = d; guard = a; }
                }
                if (guard == null) return;
                Companions.DeedsSpoken.MarkQuestioned(s);
                Log.Info($"law: {guard.Name} in {s.Name} stops the player to question them (standing {standing:F2}, a crime or raid known)");
                StartArrest(guard, s, Reason.Questioned);
            }
            catch (Exception e) { Log.Info($"law: the questioning check failed: {e.GetType().Name}: {e.Message}"); }
        }

        private float _nameNext;

        private void WatchSuspicion(Agent me, Settlement s, bool wanted)
        {
            Agent bestGuard = null;
            float best = 0f;
            Recognition.Cues bestCues = null;
            foreach (Agent g in Mission.Agents.Where(a => a.IsActive() && (a.Position - me.Position).Length < GuardSight && IsGuard(a)).ToList())
            {
                if (!Sees(g, me.Position)) continue;
                Recognition.Cues cues = Recognition.Evaluate(g, me);
                if (cues.Total > best) { best = cues.Total; bestGuard = g; bestCues = cues; }
            }
            if (bestGuard == null || best <= 0.01f) { Cool(); return; }
            float rate = best * 0.25f * (me.GetCurrentVelocity().Length > 5f ? 1.5f : 1f);
            _suspicion = Math.Min(1.2f, _suspicion + rate);
            if (_suspicion >= 0.7f && _susTold < 0.7f) { _susTold = 0.7f; InformationManager.DisplayMessage(new InformationMessage("A guard is watching you closely. He is suspicious.", Color.FromUint(0xFFE04040))); }
            else if (_suspicion >= 0.35f && _susTold < 0.35f) { _susTold = 0.35f; InformationManager.DisplayMessage(new InformationMessage("A guard's eyes linger on you.", Color.FromUint(0xFFE0A040))); }
            if (_suspicion < 1f) return;
            Log.Info($"law: {bestGuard.Name} in {s.Name} has made up his mind about the player ({bestCues}) -- {(wanted ? "wanted" : "an enemy")}");
            _suspicion = 0f;
            _susTold = 0f;
            SocietyBehavior.Instance?.NoteSighting(s.MapFaction, me.Position.AsVec2, s.StringId, bestGuard.Name);
            if (wanted) StartArrest(bestGuard, s, Reason.Crime);
            else TurnGuards(s, me, "an enemy of the realm, recognised");
        }

        /// <summary>Anyone of a realm hunting the player (outlaw there, or at war) who recognises them reports it: the
        /// realm's last sighting, which its bounty hunters ride to.</summary>
        private void NoteSightings(Agent me)
        {
            SocietyBehavior sb = SocietyBehavior.Instance;
            if (sb == null || !BattleSettings.SocietyRecognition) return;
            foreach (Agent a in Mission.Agents.Where(a => a.IsActive() && a.IsHuman && a != me && (a.Position - me.Position).Length < 60f).Take(40))
            {
                IFaction realm = Recognition.RealmOf(a);
                if (realm == null || realm == MobileParty.MainParty.MapFaction) continue;
                bool hunting = realm.IsAtWarWith(MobileParty.MainParty.MapFaction) || Campaign.Current.Models.CrimeModel.IsPlayerCrimeRatingSevere(realm);
                if (!hunting || MBRandom.RandomFloat >= Recognition.Chance(a, me)) continue;
                sb.NoteSighting(realm, me.Position.AsVec2, Recognition.Nearest(me.Position.AsVec2)?.StringId, a.Name);
                Sightings++;
                return;
            }
        }

        public int Sightings { get; private set; }

        // ------------------------------------------------------------------ the arrest

        public void StartArrest(Agent guard, Settlement s, Reason reason)
        {
            if (guard == null || !guard.IsActive() || ArrestGuard != null) return;
            ArrestGuard = guard;
            ArrestSettlement = s;
            ArrestFaction = s.MapFaction;
            ArrestReason = reason;
            _arrestFor = 0f;
            _talking = false;
            LastOutcome = Outcome.None;   // (an adopted talk that ends without a choice is a resist, not the last arrest's answer)
            float crime = ArrestFaction.MainHeroCrimeRating;
            Fine = reason == Reason.Questioned ? Companions.DeedStandingRules.Toll
                : IsCharged(ArrestFaction) ? (int)PayForCrimeAction.GetClearCrimeCost(ArrestFaction, CrimeModel.PaymentMethod.Gold) : crime > 0f ? PettyFine(ArrestFaction) : 0;
            Arrests++;
            if (guard.IsAIControlled && guard.HumanAIComponent == null) guard.AddComponent(new HumanAIComponent(guard));
            guard.SetWatchState(Agent.WatchState.Alarmed);
            InformationManager.DisplayMessage(new InformationMessage(reason == Reason.Questioned ? $"A guard of {s.Name} steps into your way." : $"A guard of {s.Name} comes for you!", Color.FromUint(0xFFE0A040)));
            Log.Info($"law: {guard.Name} of {s.Name} comes to arrest the player ({reason}; crime {crime:F0} with {ArrestFaction.Name}, fine {Fine})");
        }

        private void TickArrest(Agent me)
        {
            Agent g = ArrestGuard;
            if (_talking)
            {
                if (Campaign.Current.ConversationManager.IsConversationInProgress) return;   // the talk decides (OnArrestTalkEnd); its seconds do not count
                Campaign.Current.ConversationManager.ConversationEnd -= OnArrestTalkEnd;       // it never opened: walk up again
                _talking = false;
            }
            _arrestFor += 1f;
            if (g == null || !g.IsActive() || _arrestFor > 40f)
            {
                Log.Info($"law: the arrest is given up ({(g == null || !g.IsActive() ? "the guard is gone" : "he never reached the player")})");
                EndArrest(30f);
                return;
            }
            var cm = Campaign.Current.ConversationManager;
            if (cm.IsConversationInProgress && cm.OneToOneConversationAgent == g)
            {
                // A talk the player opened with the arresting guard is the arrest talk: its choice counts.
                cm.ConversationEnd -= OnArrestTalkEnd;
                cm.ConversationEnd += OnArrestTalkEnd;
                _talking = true;
                return;
            }
            float d = (g.Position - me.Position).Length;
            if (d > 3f)
            {
                WorldPosition wp = new WorldPosition(Mission.Scene, me.Position);
                g.SetScriptedPosition(ref wp, false, Agent.AIScriptedFrameFlags.NoAttack);
                return;
            }
            OpenWorldConversations talk = OpenWorldConversations.Instance;
            if (talk == null) { EndArrest(30f); return; }
            Campaign.Current.ConversationManager.ConversationEnd -= OnArrestTalkEnd;
            Campaign.Current.ConversationManager.ConversationEnd += OnArrestTalkEnd;
            LastOutcome = Outcome.None;
            _talking = talk.StartTalk(g);
            if (!_talking) Campaign.Current.ConversationManager.ConversationEnd -= OnArrestTalkEnd;
        }

        /// <summary>The arrest talk is this conversation (its lines' condition).</summary>
        public static bool IsArrestTalk()
        {
            LawLogic law = Instance;
            return law?.ArrestGuard != null && Campaign.Current.ConversationManager.OneToOneConversationAgent == law.ArrestGuard;
        }

        private void OnArrestTalkEnd()
        {
            Campaign.Current.ConversationManager.ConversationEnd -= OnArrestTalkEnd;
            // (The guard gone mid-talk -- faded, killed: the talk was ended for him, not walked out of. No resisting.)
            if (ArrestGuard == null || !ArrestGuard.IsActive()) { Log.Info("law: the arrest talk ended with the guard gone -- the arrest is dropped"); EndArrest(30f); return; }
            Settlement s = ArrestSettlement;
            IFaction f = ArrestFaction;
            if (ArrestReason == Reason.Questioned) { Questioned(f, LastOutcome); return; }
            Outcome o = LastOutcome == Outcome.None ? Outcome.Resist : LastOutcome;   // walked out of the talk: resisting
            Log.Info($"law: arrest talk over -- {o}");
            switch (o)
            {
                case Outcome.Pay:
                    if (IsCharged(f)) PayForCrimeAction.Apply(f, CrimeModel.PaymentMethod.Gold);
                    else
                    {
                        // (Below Moderate native has no judgement to pay into: a petty fine to the magistrate.)
                        GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, Math.Min(Fine, Hero.MainHero.Gold));
                        if (f != null) ChangeCrimeRatingAction.Apply(f, -f.MainHeroCrimeRating, false);
                    }
                    InformationManager.DisplayMessage(new InformationMessage($"You pay {Fine} denars. Your crimes in {f.Name} are forgiven."));
                    EndArrest(120f);
                    break;
                case Outcome.Surrender:
                    EndArrest(120f);
                    Surrender(s);
                    break;
                default:
                    if (f != null) ChangeCrimeRatingAction.Apply(f, 10f, true);
                    Agent me = Mission.MainAgent;
                    EndArrest(60f);
                    if (me != null) TurnGuards(s, me, "resisting arrest");
                    break;
            }
        }

        /// <summary>Yielding: the native judgement inside the town (fine, prison, worse), else taken to its prison.</summary>
        /// <summary>Charges native can judge: every option of town_inside_criminal needs Moderate or Severe crime (CrimeCampaignBehavior);
        /// below it the menu opened with no option at all and no way out.</summary>
        private static bool IsCharged(IFaction f)
        {
            CrimeModel cm = Campaign.Current.Models.CrimeModel;
            return f != null && (cm.IsPlayerCrimeRatingModerate(f) || cm.IsPlayerCrimeRatingSevere(f));
        }

        private static int PettyFine(IFaction f) => f == null ? 0 : 25 + (int)(f.MainHeroCrimeRating * 2.5f);   // 100 at 30; native's price from 31 up (continuous at the threshold)

        private static void Surrender(Settlement s)
        {
            try
            {
                IFaction f = s.MapFaction;
                bool atWar = f != null && f.IsAtWarWith(MobileParty.MainParty.MapFaction);
                if (!atWar && !IsCharged(f))
                {
                    int fine = f != null && f.MainHeroCrimeRating > 0f ? Math.Min(Hero.MainHero.Gold, PettyFine(f)) : 0;
                    if (fine > 0) GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, fine);
                    if (f != null && f.MainHeroCrimeRating > 0f) ChangeCrimeRatingAction.Apply(f, -f.MainHeroCrimeRating, false);
                    InformationManager.DisplayMessage(new InformationMessage(fine > 0 ? $"The magistrate of {s.Name} fines you {fine} denars for breaking the peace." : $"The magistrate of {s.Name} lets you go with a warning."));
                    Log.Info($"law: the player yields -- a petty offence in {s.Name}: fined {fine}");
                    return;
                }
                if (!atWar && MobileParty.MainParty.CurrentSettlement == s && s.IsTown)
                {
                    TaleWorlds.CampaignSystem.GameMenus.GameMenu.ActivateGameMenu("town_inside_criminal");
                    Log.Info($"law: the player yields -- the judgement of {s.Name} (native menu)");
                    return;
                }
                TakePrisonerAction.Apply(s.Party, Hero.MainHero);
                Log.Info($"law: the player yields -- taken prisoner to {s.Name}");
            }
            catch (Exception e) { Log.Info($"law: yielding failed: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>R-150: the questioning's end. Answered (the Charm check was rolled in the talk), a toll paid, or pushed past
        /// (+5 crime, no fight: the guard lets the player go and the town remembers). Walking out of the talk is pushing past.</summary>
        private void Questioned(IFaction f, Outcome o)
        {
            if (o == Outcome.None) o = Outcome.Push;
            Log.Info($"law: questioning over -- {o}");
            if (o == Outcome.Toll) GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, Math.Min(Fine, Hero.MainHero.Gold));
            else if (o == Outcome.Push && f != null) ChangeCrimeRatingAction.Apply(f, 5f, true);
            EndArrest(120f);
        }

        private void EndArrest(float cooldown)
        {
            if (ArrestGuard != null && ArrestGuard.IsActive())
            {
                ArrestGuard.DisableScriptedMovement();
                ArrestGuard.SetWatchState(Agent.WatchState.Patrolling);
            }
            ArrestGuard = null;
            _talking = false;
            _cooldownUntil = _t + cooldown;
        }

        /// <summary>The guards of a settlement near the player turn on them (on the battles' enemy team). The town is a fight
        /// until the player is 120 m clear of every one (escaped), every one is down (won), the player yields (weapons
        /// away beside a guard: the arrest talk) or is struck down (taken: native judgement or prison). More guards who
        /// see the player join while it lasts.</summary>
        public void TurnGuards(Settlement s, Agent me, string why)
        {
            int n = 0;
            foreach (Agent g in Mission.Agents.Where(a => a.IsActive() && (a.Position - me.Position).Length < 80f && IsGuard(a)).Take(12).ToList())
            {
                if (_hostile.ContainsKey(g)) continue;
                if (Hostile(g, s)) n++;
            }
            if (n == 0) return;
            if (!_fightAnnounced)
            {
                _fightAnnounced = true;
                InformationManager.DisplayMessage(new InformationMessage($"The guards of {s?.Name} attack!", Color.FromUint(0xFFE04040)));
            }
            Log.Info($"law: {n} guards of {s?.Name} turn on the player ({why}; {_hostile.Count} on them)");
        }

        /// <summary>One man turned on the player (a guard, or an armed victim fighting back).</summary>
        private bool Hostile(Agent g, Settlement s)
        {
            Team enemy = Mission.GetMissionBehavior<OpenWorldBattles>()?.EnemyTeam ?? Mission.PlayerEnemyTeam;
            if (enemy == null) { Log.Info("law: no enemy team for the guards"); return false; }
            if (_hostile.Count == 0) { _hostileSince = _t; FightSettlement = s; FightsStarted++; }
            _hostile[g] = g.Team;
            if (g == ArrestGuard) EndArrest(0f);
            if (g.IsAIControlled && g.HumanAIComponent == null) g.AddComponent(new HumanAIComponent(g));
            g.DisableScriptedMovement();
            g.SetTeam(enemy, true);
            g.SetWatchState(Agent.WatchState.Alarmed);
            g.SetAutomaticTargetSelection(true);
            return true;
        }

        private void TickHostile(Agent me)
        {
            var up = _hostile.Keys.Where(a => a.IsActive()).ToList();
            bool won = up.Count == 0;
            bool away = Interiors.Interiors.IsInside;   // (a pocket 400 m up: hold the fight, neither escaped nor lost)
            bool clear = !away && up.All(a => (a.Position - me.Position).Length > ResistClear);
            bool lost = !away && !won && !clear && _t - _hostileSince > 300f && up.All(a => (a.Position - me.Position).Length > 40f);   // (they lost the player in the streets)
            if (!won && !clear && !lost)
            {
                // More guards join: any who see the player within 40 m.
                if (_hostile.Count < 24)
                    foreach (Agent g in Mission.Agents.Where(a => a.IsActive() && (a.Position - me.Position).Length < 40f && !_hostile.ContainsKey(a) && IsGuard(a) && Sees(a, me.Position)).Take(3).ToList())
                        Hostile(g, FightSettlement);
                // Yielding: weapons away beside a guard -- the guards hold, and the nearest speaks (pay, yield or resist).
                bool bare = me.GetPrimaryWieldedItemIndex() == EquipmentIndex.None && me.GetOffhandWieldedItemIndex() == EquipmentIndex.None;
                _bareFor = bare ? _bareFor + 1f : 0f;
                Agent near = up.Where(a => IsGuard(a)).OrderBy(a => (a.Position - me.Position).LengthSquared).FirstOrDefault();
                // (Not while the player still fights bare-handed: no blow of theirs in the last 5 s -- a player who came in
                // with no weapon drawn yielded 2 s into the fight, combined run 2026-10-20 06:0x.)
                if (_bareFor >= 2f && _t - _lastBlow > 5f && near != null && (near.Position - me.Position).Length < 6f)
                {
                    Settlement s = FightSettlement;
                    StandDown("the player yields");
                    Yields++;
                    StartArrest(near, s, s?.MapFaction?.IsAtWarWith(MobileParty.MainParty.MapFaction) == true ? Reason.Enemy : Reason.Crime);
                }
                return;
            }
            StandDown(won ? "the guards are beaten" : clear ? "the player is clear of them" : "they lost the player");
            if (won) Wins++;
            else if (clear) Escapes++;
        }

        /// <summary>The fight is over: every guard still up goes back to his own side and his post.</summary>
        public void StandDown(string why)
        {
            foreach (var kv in _hostile)
            {
                Agent g = kv.Key;
                if (!g.IsActive()) continue;
                g.SetTeam(kv.Value ?? Team.Invalid, true);
                g.SetWatchState(Agent.WatchState.Patrolling);
                g.DisableScriptedMovement();
            }
            Log.Info($"law: the guards stand down ({why}; crime with {FightSettlement?.MapFaction?.Name} {FightSettlement?.MapFaction?.MainHeroCrimeRating:F0} -- the guards remember)");
            LastFightEnd = why;
            _hostile.Clear();
            _bareFor = 0f;
            _fightAnnounced = false;
            _cooldownUntil = _t + 60f;
        }

        /// <summary>Struck down by the guards: taken. Inside the town, the native judgement; outside it, its prison.</summary>
        private void TakenInFight()
        {
            _downInFight = false;
            Settlement s = FightSettlement;
            StandDown("the player is struck down");
            Taken++;
            Mission.GetMissionBehavior<OpenWorldPlayer>()?.Respawn();
            if (s != null) Surrender(s);
        }

        /// <summary>The unarmed who ran: they stop 20 s on, once the player is 25 m off.</summary>
        private void TickFleeing()
        {
            Agent me = Mission.MainAgent;
            foreach (Agent a in _fleeing.Keys.ToList())
            {
                if (!a.IsActive()) { _fleeing.Remove(a); continue; }
                if (_t - _fleeing[a] < 20f || me != null && (a.Position - me.Position).Length < 25f) continue;
                a.DisableScriptedMovement();
                a.SetWatchState(Agent.WatchState.Patrolling);
                _fleeing.Remove(a);
            }
        }

        // ------------------------------------------------------------------ gates

        private void OnEntered(Settlement s)
        {
            if (!BattleSettings.SocietyLaw || s == null || !s.IsTown) return;
            try { SearchAtGate(s); } catch (Exception e) { Log.Info($"law: gate search failed: {e.Message}"); }
        }

        private void OnLeft(Settlement s)
        {
            if (Campaign.Current != null && Campaign.Current.IsMainHeroDisguised && DisguisedIn == null)
            {
                Campaign.Current.IsMainHeroDisguised = false;
                Log.Info($"law: out of {s?.Name} -- no longer in disguise");
            }
        }

        /// <summary>War gear in bulk into a town of a realm at war (not the player's own realm): the guards may search.</summary>
        public bool SearchAtGate(Settlement s)
        {
            IFaction f = s.MapFaction;
            if (f == null || f == MobileParty.MainParty.MapFaction || !(f is Kingdom k) || !Kingdom.All.Any(o => o != k && k.IsAtWarWith(o))) return false;
            var contraband = MobileParty.MainParty.ItemRoster.Where(e => e.EquipmentElement.Item != null && (e.EquipmentElement.Item.HasWeaponComponent || e.EquipmentElement.Item.HasArmorComponent)).ToList();
            int count = contraband.Sum(e => e.Amount);
            if (count <= 10) return false;
            Searches++;
            float chance = (CampaignTime.Now.IsNightTime ? 0.25f : 0.5f) - Hero.MainHero.GetSkillValue(DefaultSkills.Roguery) * 0.002f;
            if (Hero.MainHero.GetPerkValue(DefaultPerks.Roguery.SmugglerConnections)) chance = 0f;
            if (BattleSettings.SocietyForceSearch) chance = 1f;
            if (MBRandom.RandomFloat >= chance)
            {
                LastGate = $"{count} pieces of war gear past the gate of {s.Name} (search chance {chance:P0})";
                InformationManager.DisplayMessage(new InformationMessage($"The gate guards of {s.Name} wave you through. Nobody looks in your baggage."));
                Log.Info("law: smuggled " + LastGate);
                return false;
            }
            // (Only what is over the ten pieces a traveller may carry, and a mild offence: the whole of a battle's loot at +25 crime made two
            // searches an outlaw and broke the loop of looting and selling in town.)
            int excess = count - 10;
            foreach (ItemRosterElement e in contraband.OrderByDescending(x => x.Amount))
            {
                if (excess <= 0) break;
                int take = Math.Min(excess, e.Amount);
                MobileParty.MainParty.ItemRoster.AddToCounts(e.EquipmentElement, -take);
                excess -= take;
            }
            float delta = Math.Min(10f, 2f + (count - 10) / 10f);
            ChangeCrimeRatingAction.Apply(f, delta, true);
            Confiscations++;
            LastGate = $"{count - 10} of {count} pieces of war gear confiscated at {s.Name}: +{delta:F0} with {f.Name}";
            InformationManager.DisplayMessage(new InformationMessage($"The guards of {s.Name} search your baggage: {count - 10} pieces of war gear seized as contraband.", Color.FromUint(0xFFE0A040)));
            Log.Info("law: " + LastGate);
            return true;
        }

        /// <summary>A town that will not let the player in: disguised, they may slip through.</summary>
        private void OnRefused(Settlement s)
        {
            if (!BattleSettings.SocietyRecognition || s == null || !(s.IsTown || s.IsCastle)) return;
            Agent me = Mission.MainAgent;
            if (me == null || _tryingDisguise || Campaign.Current.IsMainHeroDisguised || !Recognition.IsDisguised(me)) return;   // (a retry refused again lands here)
            try { TryDisguisedEntry(s, me); } catch (Exception e) { Log.Info($"law: disguised entry failed: {e.GetType().Name}: {e.Message}"); }
        }

        private bool _tryingDisguise;

        public bool TryDisguisedEntry(Settlement s, Agent me)
        {
            _tryingDisguise = true;
            try { return TryDisguisedEntryBody(s, me); }
            finally { _tryingDisguise = false; }
        }

        private bool TryDisguisedEntryBody(Settlement s, Agent me)
        {
            DisguiseTries++;
            float native = Campaign.Current.Models.DisguiseDetectionModel.CalculateDisguiseDetectionProbability(s);
            Settlement here = s;
            float known = 0.5f * MathF.Min(1f, (Clan.PlayerClan.Renown / 2500f) + Recognition.Familiarity(here));
            float pass = MathF.Clamp(native * (1f - known), 0.02f, 0.95f);
            if (BattleSettings.SocietyForceDisguise.HasValue) pass = BattleSettings.SocietyForceDisguise.Value ? 1f : 0f;
            bool through = MBRandom.RandomFloat < pass;
            LastGate = $"disguised at {s.Name}: pass chance {pass:P0} (native {native:P0}, known {known:F2}) -- {(through ? "through" : "seen through")}";
            Log.Info("law: " + LastGate);
            if (through)
            {
                // Native lets a disguised hero in only through its separate disguise mission (town_outside ->
                // disguise -> CampaignMission.OpenDisguiseMission); its "town" menu stays shut to an enemy, disguised or
                // not (integration run 2026-10-18: the retried visit was refused again). In the open world the disguise
                // is physical: native's flag is set (no trade, no arena, as in its disguise), the player walks in with
                // no native visit, and the guards do not challenge them (WatchGuards) until the disguise ends --
                // 400 m out of the town, or war gear back on (TickDisguise).
                Campaign.Current.IsMainHeroDisguised = true;
                DisguisedIn = s;
                DisguisePasses++;
                InformationManager.DisplayMessage(new InformationMessage($"The guards of {s.Name} let you pass. Nobody knows you in that garb."));
                return true;
            }
            ChangeCrimeRatingAction.Apply(s.MapFaction, 10f, true);
            InformationManager.DisplayMessage(new InformationMessage($"A guard of {s.Name} looks twice -- you are known!", Color.FromUint(0xFFE04040)));
            Agent g = Mission.Agents.Where(a => a.IsActive() && (a.Position - me.Position).Length < 60f && IsGuard(a)).OrderBy(a => (a.Position - me.Position).LengthSquared).FirstOrDefault();
            if (g != null) StartArrest(g, s, Reason.Disguise);
            return false;
        }

        // ------------------------------------------------------------------ dialogue

        internal static void AddDialogs(CampaignGameStarter starter)
        {
            starter.AddDialogLine("cwe_arrest_open", "start", "cwe_arrest_options", "{=!}{CWE_ARREST_LINE}", ArrestOpenCondition, null, 1100);
            starter.AddPlayerLine("cwe_arrest_pay", "cwe_arrest_options", "cwe_arrest_paid", "{=!}I'll pay the fine. ({CWE_ARREST_FINE}{GOLD_ICON})",
                () => Instance?.ArrestReason == Reason.Crime && Instance.Fine > 0, () => Instance.LastOutcome = Outcome.Pay, 100,
                (out TextObject why) => { why = new TextObject("{=!}You do not have enough gold."); return Hero.MainHero.Gold >= (Instance?.Fine ?? 0); });
            starter.AddDialogLine("cwe_arrest_paid_line", "cwe_arrest_paid", "close_window", "{=!}Then go, and keep the peace.", null, null);
            starter.AddPlayerLine("cwe_arrest_surrender", "cwe_arrest_options", "cwe_arrest_taken", "{=!}I yield. Take me to the magistrate.", () => Instance?.ArrestReason != Reason.Questioned, () => Instance.LastOutcome = Outcome.Surrender);
            starter.AddDialogLine("cwe_arrest_taken_line", "cwe_arrest_taken", "close_window", "{=!}Come along, then. Slowly.", null, null);
            starter.AddPlayerLine("cwe_arrest_resist", "cwe_arrest_options", "cwe_arrest_resisted", "{=!}You'll have to take me.", () => Instance?.ArrestReason != Reason.Questioned, () => Instance.LastOutcome = Outcome.Resist);
            starter.AddDialogLine("cwe_arrest_resist_line", "cwe_arrest_resisted", "close_window", "{=!}Guards! To me!", null, null);
            // R-150 deeds_spoken: questioned for a bad name, not arrested
            starter.AddPlayerLine("cwe_ask_answer", "cwe_arrest_options", "cwe_ask_answered", "{=!}I'm only passing through, and I want no trouble.",
                () => Instance?.ArrestReason == Reason.Questioned, AnswerGuard);
            starter.AddDialogLine("cwe_ask_answered_line", "cwe_ask_answered", "close_window", "{=!}{CWE_ASK_REPLY}", null, null);
            starter.AddPlayerLine("cwe_ask_toll", "cwe_arrest_options", "cwe_ask_tolled", "{=!}Here, for your trouble. ({CWE_ARREST_FINE}{GOLD_ICON})",
                () => Instance?.ArrestReason == Reason.Questioned, () => Instance.LastOutcome = Outcome.Toll, 100,
                (out TextObject why) => { why = new TextObject("{=!}You do not have enough gold."); return Hero.MainHero.Gold >= (Instance?.Fine ?? 0); });
            starter.AddDialogLine("cwe_ask_tolled_line", "cwe_ask_tolled", "close_window", "{=!}Hm. Go on, then. And mind yourself in here.", null, null);
            starter.AddPlayerLine("cwe_ask_push", "cwe_arrest_options", "cwe_ask_pushed", "{=!}Out of my way.",
                () => Instance?.ArrestReason == Reason.Questioned, () => Instance.LastOutcome = Outcome.Push);
            starter.AddDialogLine("cwe_ask_pushed_line", "cwe_ask_pushed", "close_window", "{=!}Mark me, I'll remember your face. So will the magistrate.", null, null);
        }

        /// <summary>R-150: "only passing through": a Charm check (DeedStandingRules.AnswerChance), Charm XP either way.</summary>
        private static void AnswerGuard()
        {
            LawLogic law = Instance;
            if (law == null) return;
            int charm = Hero.MainHero.GetSkillValue(DefaultSkills.Charm);
            bool passed = MBRandom.RandomFloat < Companions.DeedStandingRules.AnswerChance(charm);
            Hero.MainHero.AddSkillXp(DefaultSkills.Charm, passed ? 30f : 10f);
            law.LastOutcome = passed ? Outcome.Answer : Outcome.Push;
            MBTextManager.SetTextVariable("CWE_ASK_REPLY", passed ? "Mind you keep it that way. Go on." : "I've heard that before. Go on, but I'll be watching you, and so will the magistrate.");
            Log.Info($"law: questioned, the player answers (charm {charm}): {(passed ? "believed" : "not believed, +5 crime")}");
        }

        private static bool ArrestOpenCondition()
        {
            if (!IsArrestTalk()) return false;
            LawLogic law = Instance;
            string line = law.ArrestReason == Reason.Disguise ? $"Hold. I know your face, {Hero.MainHero.Name} -- an enemy of {law.ArrestFaction.Name}, sneaking in. You're coming with me."
                : law.ArrestReason == Reason.Enemy ? $"Lay down your arms, {Hero.MainHero.Name} -- you are an enemy of {law.ArrestFaction.Name}. You're coming with me."
                : law.ArrestReason == Reason.Questioned ? Companions.DeedsSpoken.GuardLine(law.ArrestSettlement)
                : $"Halt! You are wanted for crimes against {law.ArrestFaction.Name}. The fine is {law.Fine} denars. Pay it, or come quietly.";
            MBTextManager.SetTextVariable("CWE_ARREST_LINE", line);
            MBTextManager.SetTextVariable("CWE_ARREST_FINE", law.Fine);
            return true;
        }
    }

    /// <summary>
    /// Outlaws and bounty hunters (section 4). At Severe crime (65+) with a realm the player is its outlaw: a bounty of
    /// 500 + 20 x crime + renown / 2 gold is posted, and every three days at most a band of the realm's bounty hunters
    /// rides out of its town nearest the last sighting (8 + crime / 10 of its culture's tier-3 troops). They ride to
    /// where the player was last seen (<see cref="SocietyBehavior.Sighting"/>), and within 3 km of the player they
    /// engage. They are a bandit-like party (a bandit clan: at war with everyone), so their attack is a native
    /// encounter and an in-place battle; lords' armies do not hunt outlaws (decision 1). When the crime falls below
    /// Severe the bounty is lifted and the band disbands.
    /// </summary>
    public static class Bounties
    {
        public static int Spawned { get; private set; }
        public static string LastEvent { get; private set; }

        public static void DailyTick(SocietyBehavior sb)
        {
            foreach (Kingdom k in Kingdom.All.Where(k => !k.IsEliminated))
            {
                bool severe = Campaign.Current.Models.CrimeModel.IsPlayerCrimeRatingSevere(k);
                sb.D.Bounties.TryGetValue(k.StringId, out SocietyBehavior.Bounty b);
                if (!severe)
                {
                    if (b != null) Lift(sb, k.StringId, k, b);
                    continue;
                }
                if (b == null)
                {
                    b = sb.D.Bounties[k.StringId] = new SocietyBehavior.Bounty();
                    InformationManager.DisplayMessage(new InformationMessage($"You are outlawed in {k.Name}.", Color.FromUint(0xFFE04040)));
                }
                b.Gold = (int)(Math.Round((500f + 20f * k.MainHeroCrimeRating + Clan.PlayerClan.Renown * 0.5f) / 50f) * 50f);
                MobileParty hunters = Find(b.HunterParty);
                float today = (float)CampaignTime.Now.ToDays;
                if (hunters == null && today - b.LastSpawnDay >= 3f) Spawn(sb, k, b);
            }
        }

        public static void HourlyTick(SocietyBehavior sb)
        {
            foreach (var kv in sb.D.Bounties.ToList())
            {
                Kingdom k = Kingdom.All.FirstOrDefault(x => x.StringId == kv.Key);
                if (!BattleSettings.SocietyLaw || k == null || k.IsEliminated || !Campaign.Current.Models.CrimeModel.IsPlayerCrimeRatingSevere(k))
                {
                    Lift(sb, kv.Key, k, kv.Value);   // paid, judged, decayed (or the switch off, the realm gone): no hunting for the rest of the day
                    continue;
                }
                MobileParty p = Find(kv.Value.HunterParty);
                if (p == null || !p.IsActive || p.MapEvent != null || !MobileParty.MainParty.IsActive) continue;   // (a captive player: no engage on an inactive party)
                Steer(sb, kv.Key, p);
            }
        }

        public static void Steer(SocietyBehavior sb, string realmId, MobileParty p)
        {
            Vec2 player = MobileParty.MainParty.Position.ToVec2();
            float metres = (p.Position.ToVec2() - player).Length * LivingWorld.Scale;
            if (metres < 3000f)
            {
                if (p.TargetParty != MobileParty.MainParty) p.SetMoveEngageParty(MobileParty.MainParty, MobileParty.NavigationType.Default);
                return;
            }
            if (sb.D.Sightings.TryGetValue(realmId, out SocietyBehavior.Sighting s))
            {
                var at = new CampaignVec2(LivingWorld.SceneToMap(new Vec2(s.X, s.Y)), true);
                if (at.IsValid() && (p.TargetPosition.ToVec2() - at.ToVec2()).Length > 1f) p.SetMoveGoToPoint(at, MobileParty.NavigationType.Default);
            }
        }

        public static MobileParty Spawn(SocietyBehavior sb, Kingdom k, SocietyBehavior.Bounty b)
        {
            try
            {
                Vec2 from = sb.D.Sightings.TryGetValue(k.StringId, out SocietyBehavior.Sighting s) ? LivingWorld.SceneToMap(new Vec2(s.X, s.Y)) : MobileParty.MainParty.Position.ToVec2();
                Settlement home = k.Settlements.Where(x => x.IsTown).OrderBy(x => (x.Position.ToVec2() - from).LengthSquared).FirstOrDefault();
                Clan bandits = Clan.BanditFactions.FirstOrDefault(c => c.StringId == "looters") ?? Clan.BanditFactions.FirstOrDefault();
                if (home == null || bandits == null) return null;
                CharacterObject troop = TierTroop(k.Culture, 3);
                if (troop == null) return null;
                var roster = TroopRoster.CreateDummyTroopRoster();
                roster.AddToCounts(troop, 8 + (int)(k.MainHeroCrimeRating / 10f));
                MobileParty p = TaleWorlds.CampaignSystem.Party.PartyComponents.CustomPartyComponent.CreateCustomPartyWithTroopRoster(
                    home.GatePosition, 1f, home, new TextObject($"{{=!}}{k.Name}'s bounty hunters"), bandits, roster, TroopRoster.CreateDummyTroopRoster(), null);
                p.ItemRoster.AddToCounts(DefaultItems.Grain, 20);
                p.Ai.SetDoNotMakeNewDecisions(true);
                b.HunterParty = p.StringId;
                b.LastSpawnDay = (float)CampaignTime.Now.ToDays;
                Spawned++;
                Steer(sb, k.StringId, p);
                LastEvent = $"{p.Name} ({p.MemberRoster.TotalManCount} {troop.Name}) ride out of {home.Name} for a bounty of {b.Gold}";
                InformationManager.DisplayMessage(new InformationMessage($"Bounty hunters ride out of {home.Name} after you ({b.Gold} denars on your head).", Color.FromUint(0xFFE0A040)));
                Log.Info("law: " + LastEvent);
                return p;
            }
            catch (Exception e)
            {
                Log.Info($"law: bounty hunters for {k.Name} failed: {e.GetType().Name}: {e.Message}");
                return null;
            }
        }

        private static void Lift(SocietyBehavior sb, string realmId, Kingdom k, SocietyBehavior.Bounty b)
        {
            MobileParty p = Find(b.HunterParty);
            if (p != null && p.MapEvent != null) return;   // in a fight: keep the record, disband next hour (a record dropped under a live band left it hunting for ever)
            if (p != null && p.IsActive) DestroyPartyAction.ApplyForDisbanding(p, null);
            sb.D.Bounties.Remove(realmId);
            string name = k?.Name?.ToString() ?? realmId;
            LastEvent = $"the bounty in {name} is lifted";
            InformationManager.DisplayMessage(new InformationMessage($"You are no longer outlawed in {name}."));
            Log.Info("law: " + LastEvent);
        }

        public static MobileParty Find(string id) => id == null ? null : MobileParty.All.FirstOrDefault(m => m.StringId == id && m.IsActive);

        /// <summary>A culture's troop of a tier: up its basic troop's tree, riders first.</summary>
        private static CharacterObject TierTroop(CultureObject culture, int tier)
        {
            CharacterObject c = culture?.BasicTroop;
            while (c != null && c.Tier < tier && c.UpgradeTargets != null && c.UpgradeTargets.Length > 0)
                c = c.UpgradeTargets.OrderByDescending(u => u.IsMounted).First();
            return c;
        }
    }
}
