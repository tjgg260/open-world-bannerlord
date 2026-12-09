using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.TroopSuppliers;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine
{
    /// <summary>Campaign battles fought in the open world.
    /// <para>The player's own battles: when a hostile party engages the main party the campaign starts its encounter
    /// (PlayerEncounter + a field-battle MapEvent + the "encounter" menu, which nobody sees while the map is not up).
    /// Instead of the menu, both sides' troops are spawned where they stand and fight for real; every man who falls
    /// comes off his party's roster (killed or wounded), reinforcements come up from the rosters until one side has no
    /// one left standing, and the outcome goes back into the campaign (winner, prisoners, captured lord, destroyed party).
    /// Walking away from the fight is escaping it.</para>
    /// <para>Other parties' battles near the player (field battles, raids, sally-outs) are shown as fights between their
    /// troops; the campaign still decides those, and the fight clears when its MapEvent ends.</para></summary>
    public partial class OpenWorldBattles : MissionLogic
    {
        // Big battles: battle_settings.txt's battle_size on the field (half a side; default 2000 in all), within the engine's agent cap (2040 unless NativePatcher's agent_cap lifts
        // it; mounts take a slot each). Men come up a few at a time each frame -- at most SpawnBudgetMs of spawning per
        // frame -- so a 10,000-man battle builds up over seconds instead of freezing the game while it spawns.
        private static int PlayerFightMaxPerSide => Math.Max(10, BattleSettings.BattleSize / 2);   // battle_settings.txt
        private static float SpawnBudgetMs => BattleSettings.SpawnBudgetMs;
        private const int CapReserve = 80;   // slots kept free for the player, mirrored parties and townsfolk
        private const int ShownBattleMaxPerSide = 15;
        private const float ShowBattleRadius = 450f;
        private const float EscapeDistance = 160f;
        private const float EscapeSeconds = 8f;
        /// <summary>Walking men farther than this from a fight's centre are not taken into it (PartyPresence.TakeMen).</summary>
        private const float AdoptRange = 200f;

        private sealed class Fighter
        {
            public Agent Agent;
            public PartyBase Party;
            public CharacterObject Troop;
            public BattleSideEnum Side;
            public bool Waiting;   // in the reserve: AI paused, standing (see FrontLine)
            public bool Adopted;   // was walking in the world (PartyPresence) before the battle took him
            public float Idle;     // seconds with no target, not running (KeepFightGoing)
            public Agent Closing;  // the enemy he is being walked to (KeepFightGoing)
            public Vec2 ClosingAt; // where that enemy was when he was given his present leg (fight_close_in)
            public Formation Home; // the formation he joined (Gameplay/Battle/FieldTeamAI: a fall is counted a frame late, when his Formation is cleared)
            public float RanFor;   // seconds he has been running from the field (battle_morale, battle_orders: LeaveField)
            public float FleeingFor;   // seconds since his nerve went, wherever he is (battle_morale: a broken side's men leave in time)
        }

        private sealed class Battle
        {
            public MapEvent Event;
            public bool PlayerFight;
            public readonly List<Fighter> Fighters = new List<Fighter>();
            public readonly Dictionary<BattleSideEnum, PartyGroupTroopSupplier> Suppliers = new Dictionary<BattleSideEnum, PartyGroupTroopSupplier>();   // (native battles: for late joiners)
            public readonly Dictionary<BattleSideEnum, List<(PartyBase Party, CharacterObject Troop, IAgentOriginBase Origin)>> Reserve =
                new Dictionary<BattleSideEnum, List<(PartyBase, CharacterObject, IAgentOriginBase)>>();
            /// <summary>The player's battle, native aftermath: men come from the MapEvent's own troop suppliers, and
            /// every fall and hit is reported through their origins, as a native battle mission does.</summary>
            public bool Native;
            public IAgentOriginBase PlayerOrigin;
            public Agent PlayerAgent;          // the player's agent in this battle (Mission.MainAgent is already null when it falls)
            public bool PlayerFallReported;
            public Team AttackerTeam, DefenderTeam;
            public int Killed, Wounded, Fled;
            public readonly Dictionary<BattleSideEnum, int> Slot = new Dictionary<BattleSideEnum, int>();
            public readonly Dictionary<BattleSideEnum, int> Columns = new Dictionary<BattleSideEnum, int>();
            public readonly Dictionary<BattleSideEnum, int> Up = new Dictionary<BattleSideEnum, int>();
            public readonly Dictionary<BattleSideEnum, int> RearSlot = new Dictionary<BattleSideEnum, int>();
            public readonly Dictionary<BattleSideEnum, int> WaitingCount = new Dictionary<BattleSideEnum, int>();
            public readonly Dictionary<BattleSideEnum, int> Misses = new Dictionary<BattleSideEnum, int> { [BattleSideEnum.Attacker] = 0, [BattleSideEnum.Defender] = 0 };
            public readonly Dictionary<BattleSideEnum, int> Turn = new Dictionary<BattleSideEnum, int> { [BattleSideEnum.Attacker] = 0, [BattleSideEnum.Defender] = 0 };
            /// <summary>Full turns (all four directions) a side found no ground in, and when it may try again.</summary>
            public readonly Dictionary<BattleSideEnum, int> Circles = new Dictionary<BattleSideEnum, int> { [BattleSideEnum.Attacker] = 0, [BattleSideEnum.Defender] = 0 };
            public readonly Dictionary<BattleSideEnum, float> NoGroundUntil = new Dictionary<BattleSideEnum, float> { [BattleSideEnum.Attacker] = 0f, [BattleSideEnum.Defender] = 0f };
            public int Island = -1;   // navmesh island of the battle centre: soldiers spawn only on it
            public WorldPosition Centre;
            public bool CentreSet;
            public int Initial;               // enemies at the start (the player's battle)
            public float StragglersFor;       // how long the last few enemies have been out of the fight
            public bool StragglersBrought;    // they were brought back within reach once
            public int Adopted;               // men who were already walking in the world (PartyPresence)
            public int InFormation;           // men of the player's side put into the player's formations
            public Gameplay.Battle.FieldTeamAI FieldAI;   // the enemy as an army, this fight (enemy_formations); null: as they always were
            // A quest's own battle (Gameplay/Quests: an opener a quest called, fought here instead).
            public QuestFight Quest;
            public Vec2 Ahead;                // settlement placements: the direction the enemy stands in
            public bool Held;                 // everyone stands until the quest's talk ends (TalkFirst)
            public bool TalkStarted, Betrayed;
            public float HeldFor;
            public readonly HashSet<Agent> HeldAgents = new HashSet<Agent>();
            public bool Stood;                // a duel or a parley inside the fight (Gameplay/Hideouts/HideoutBoss): the rest stand
            public readonly HashSet<Agent> StoodAgents = new HashSet<Agent>();
            // KeepFightGoing: the fight never just stops.
            public float FightTime, LastHit = -1f;
            public float LastMenHit = -1f;    // a blow between the fight's men only, not on the player (fight_stall_men_clock, Logic/StallRule)
            public bool StallClosed, AnyHit;
            public readonly HashSet<BattleSideEnum> Routed = new HashSet<BattleSideEnum>();
            public int Engaged, Closed;
            // Field battles, phase 3 (OpenWorldBattles.Hud / Morale / Captains; all off by their switches).
            public bool HudOn;                // native's scoreboard shows this fight (battle_hud)
            public readonly HashSet<BattleSideEnum> HudFed = new HashSet<BattleSideEnum>();   // sides whose reserve the scoreboard has counted
            public string PanelHow;           // the fight is over and its end panel is up: how it ended...
            public BattleSideEnum? PanelWinner;   // ...and who won; EndPlayerFight goes on when the panel closes
            public bool PanelDone;
            public bool EndGcDone;            // battle_end_gc_before: its collection has run for this end
            public readonly Dictionary<BattleSideEnum, int> Total = new Dictionary<BattleSideEnum, int> { [BattleSideEnum.Attacker] = 0, [BattleSideEnum.Defender] = 0 };   // every man the side had
            public readonly Dictionary<BattleSideEnum, int> Fallen = new Dictionary<BattleSideEnum, int> { [BattleSideEnum.Attacker] = 0, [BattleSideEnum.Defender] = 0 };   // killed and wounded
            public float CaptainsIn;          // seconds to the next look at who leads what
            public readonly List<Team> CaptainTeams = new List<Team>();   // teams whose captains this fight set
            public readonly HashSet<BattleSideEnum> Breaking = new HashSet<BattleSideEnum>();   // an army going, a few hundred men a second (battle_morale)
            public readonly Dictionary<BattleSideEnum, RoutQueue> Rout = new Dictionary<BattleSideEnum, RoutQueue>();   // battle_rout_by_frame: what is left of this update's men
            // battle_open_spread: the start's stage still to come (0 = the fight is open), the player's agent it started with, and the
            // ticks spent bringing up each side's first man.
            public int Opening;
            public Agent OpeningAgent;
            public int OpeningTicks;
        }

        /// <summary>battle_rout_by_frame: a breaking side between two half-second updates -- the update's own list, how far the frames have got in it,
        /// how many of the update's men are still to go, and the part of a man carried from frame to frame.</summary>
        private sealed class RoutQueue
        {
            public List<Fighter> Men;
            public int Next, Left;
            public float Carry;
        }

        /// <summary>Where a quest's battle stands (Gameplay/Quests/QuestScenes): the native mission it replaces.</summary>
        /// <remarks>SallyOut: a besieged settlement's sally-out or a relief attack the player meets from inside its walls
        /// (Gameplay/Sieges/SallyInPlace): the fight stands outside the gate, the player's men come out behind them and the
        /// besiegers stand off in the field ahead.</remarks>
        public enum QuestPlacement { Field, Gate, AroundPlayer, SettlementCentre, SallyOut }

        /// <summary>A quest's battle (a native battle opener caught by Gameplay/Quests/QuestScenes), fought here: the native
        /// mission's troop caps and placement, no escaping, and at the end the result goes back the way MapState.OnActivate
        /// does it -- the menu that was up when the opener was called runs its init again and reads the MapEvent's winner.</summary>
        public sealed class QuestFight
        {
            public QuestPlacement Placement;
            public int CapMine = -1, CapTheirs = -1;   // -1: everyone
            public CharacterObject TalkFirst;           // a talk with this character before the fight (CombatMissionWithDialogue)
            public string ReturnMenu;                   // null or "encounter": the usual encounter menu
            public Action<bool> OnTalkReleased;         // (tests) the fight released after the talk: betrayed or not
        }

        private QuestFight _pendingQuest;

        /// <summary>The quest battle running now, or null.</summary>
        public QuestFight CurrentQuestFight => _battles.Values.FirstOrDefault(b => b.PlayerFight && b.Quest != null)?.Quest;

        /// <summary>An agent fighting in one of the world's battles (Gameplay/Quests keeps those out of street fights).</summary>
        public bool IsFighter(Agent a) => a != null && _byAgent.ContainsKey(a);
        /// <summary>The MapEvent of the shown (not the player's) battle this agent fights in, or null (Battle/JoinBattle).</summary>
        public MapEvent ShownEventOf(Agent a) => a != null && _byAgent.TryGetValue(a, out var x) && !x.Battle.PlayerFight ? x.Battle.Event : null;

        /// <summary>Gameplay/Quests: fight the player's MapEvent in place for a quest. False if it can't be done now (no
        /// player agent, a battle already on, no live MapEvent): the caller then lets the native opener run.</summary>
        public bool TakeFight(QuestFight q)
        {
            MapEvent ev = MobileParty.MainParty?.MapEvent;
            Agent me = Mission.MainAgent;
            if (me == null || !me.IsActive())
            {
                // Struck down in the fight before (a quest's next fight follows at once): back on their feet first, as for
                // a map talk. Refused, the quest's own mission was let through and took the world's place (combined run
                // 2026-10-20 01:08: questscenes, then every later feature with the world gone).
                Mission.GetMissionBehavior<OpenWorldPlayer>()?.Respawn();
                me = Mission.MainAgent;
            }
            ClearStalePlayerFights();
            if (q == null || ev == null || ev.IsFinalized || me == null || !me.IsActive() || InPlayerFight || _playerTeam == null)
            {
                Log.Info($"battles: a quest's fight not taken (event {(ev == null ? "none" : ev.IsFinalized ? "finalized" : "on")}, player agent {(me != null && me.IsActive() ? "up" : "missing")}, " +
                         $"fight on {InPlayerFight}, teams {_playerTeam != null})");
                return false;
            }
            _pendingQuest = q;
            try
            {
                StartPlayerFight(ev, me);
            }
            finally
            {
                _pendingQuest = null;
            }
            Battle b = _battles.TryGetValue(ev, out Battle x) ? x : null;
            return b != null && b.Quest == q;
        }

        /// <summary>The quest's talk is over (the quest's StartFight on our stand-in controller): the fight starts.
        /// changedSide: the player turned on their own side (Rival Gang's betrayal) -- the two gangs swap teams.</summary>
        public void ReleaseHeld(bool changedSide)
        {
            Battle b = _battles.Values.FirstOrDefault(x => x.PlayerFight && x.Quest != null && x.Held);
            if (b == null) return;
            b.Held = false;
            foreach (Agent a in b.HeldAgents.Where(a => a.IsActive())) Hold(a, false);
            b.HeldAgents.Clear();
            if (changedSide)
            {
                b.Betrayed = true;
                foreach (Fighter f in b.Fighters.Where(f => f.Agent.IsActive() && f.Party != PartyBase.MainParty))
                {
                    f.Agent.SetTeam(f.Agent.Team == _playerTeam ? _enemyTeam : _playerTeam, true);
                }
            }
            foreach (Fighter f in b.Fighters.Where(f => f.Agent.IsActive() && f.Agent != Mission.MainAgent))
            {
                f.Agent.SetWatchState(Agent.WatchState.Alarmed);
                f.Agent.SetAutomaticTargetSelection(true);
            }
            Log.Info($"battles: the quest's talk is over -- the fight starts{(changedSide ? " (the player changed sides)" : "")}");
            b.Quest.OnTalkReleased?.Invoke(changedSide);
        }

        /// <summary>The party a fighter of one of the world's battles fights for (Gameplay/Hideouts: the boss's men).</summary>
        public PartyBase FighterParty(Agent a) => a != null && _byAgent.TryGetValue(a, out var x) ? x.Fighter.Party : null;

        /// <summary>
        /// Gameplay/Hideouts/HideoutBoss (native's boss walk-out, talk and duel): stand=true -- every fighter of the
        /// player's battle but the player and <paramref name="free"/> stands where he is (held, as a reserve man), and the
        /// fight's own rules (the front, KeepFightGoing, escaping, the end) wait for the caller; stand=false -- everyone
        /// released to fight, the player's formations charging.
        /// </summary>
        public bool StandAllBut(MapEvent ev, bool stand, params Agent[] free)
        {
            if (ev == null || !_battles.TryGetValue(ev, out Battle b) || !b.PlayerFight) return false;
            var keep = new HashSet<Agent>(free ?? new Agent[0]);
            if (stand)
            {
                b.Stood = true;
                foreach (Fighter f in b.Fighters.Where(f => f.Agent.IsActive() && f.Agent != Mission.MainAgent && !keep.Contains(f.Agent) && !f.Waiting))
                {
                    if (b.StoodAgents.Add(f.Agent)) Hold(f.Agent, true);
                }
                foreach (Agent a in keep.Where(a => a != null && a.IsActive() && b.StoodAgents.Remove(a))) Hold(a, false);
                // A free man still in the reserve (AI paused, standing out of the fight) is woken: he has to walk.
                foreach (Fighter f in b.Fighters.Where(f => f.Waiting && keep.Contains(f.Agent) && f.Agent.IsActive()))
                {
                    Hold(f.Agent, false);
                    f.Waiting = false;
                    IntoFormationWoken(b, f);
                }
                return true;
            }
            b.Stood = false;
            foreach (Agent a in b.StoodAgents.Where(a => a.IsActive()))
            {
                Hold(a, false);
                a.SetAutomaticTargetSelection(true);
                a.SetWatchState(Agent.WatchState.Alarmed);
            }
            b.StoodAgents.Clear();
            foreach (Formation f in Mission.PlayerTeam?.FormationsIncludingEmpty ?? Enumerable.Empty<Formation>())
            {
                if (f.CountOfUnits > 0) f.SetMovementOrder(MovementOrder.MovementOrderCharge);
            }
            return true;
        }

        /// <summary>Gameplay/Hideouts/HideoutBoss: the duel decided the player's battle -- won (native: the rest of the
        /// camp surrenders, PlayerEncounter.EnemySurrender) or lost (the player's side loses, as native's duel rule).</summary>
        public bool EndPlayerFightNow(MapEvent ev, bool playerWon, string how)
        {
            if (ev == null || !_battles.TryGetValue(ev, out Battle b) || !b.PlayerFight) return false;
            foreach (Agent a in b.StoodAgents.Where(a => a.IsActive())) Hold(a, false);
            b.StoodAgents.Clear();
            b.Stood = false;
            BattleSideEnum mine = ev.PlayerSide;
            if (playerWon && PlayerEncounter.Current != null) PlayerEncounter.EnemySurrender = true;
            EndPlayerFight(b, how, playerWon ? mine : mine.GetOppositeSide());
            return true;
        }

        // ------------------------------------------------------------------ Gameplay/Hideouts (additive): late defenders and posts

        /// <summary>A party that joined a running battle's side after it began (party.MapEventSide = the side): its healthy men go
        /// to that side's reserve and come in as any reserve does. Native battles supply them through the battle's own troop
        /// supplier (so their falls report to the MapEvent); where that yields none, from the roster without an origin.
        /// Returns how many men were added.</summary>
        public int AddLateParty(MapEvent ev, BattleSideEnum side, PartyBase party)
        {
            if (ev == null || party == null || !_battles.TryGetValue(ev, out Battle b)) return 0;
            int added = 0;
            int healthy = party.MemberRoster.TotalHealthyCount;
            if (b.Suppliers.TryGetValue(side, out PartyGroupTroopSupplier supplier))
            {
                try
                {
                    foreach (IAgentOriginBase o in supplier.SupplyTroops(healthy))
                    {
                        var origin = (TaleWorlds.CampaignSystem.AgentOrigins.PartyGroupAgentOrigin)o;
                        if (origin.Troop == CharacterObject.PlayerCharacter) continue;
                        b.Reserve[side].Add((origin.Party, origin.Troop, o));
                        added++;
                    }
                }
                catch (Exception e)
                {
                    Log.Info($"battles: late party {party.Name}: the supplier gave none ({e.GetType().Name}: {e.Message})");
                }
            }
            if (added == 0)
            {
                foreach (TroopRosterElement e in party.MemberRoster.GetTroopRoster())
                {
                    int n = e.Character.IsHero ? (e.Character.HeroObject.IsWounded ? 0 : 1) : e.Number - e.WoundedNumber;
                    for (int i = 0; i < n; i++) { b.Reserve[side].Add((party, e.Character, null)); added++; }
                }
            }
            if (b.FieldAI != null)
            {
                Team team = side == BattleSideEnum.Attacker ? b.AttackerTeam : b.DefenderTeam;
                for (int i = b.Reserve[side].Count - added; i < b.Reserve[side].Count; i++) b.FieldAI.AddPower(team, b.Reserve[side][i].Troop);
            }
            HudLateParty(b, side, added);
            b.Total[side] += added;
            Log.Info($"battles: {party.Name} joined the {side} side late: {added} men to its reserve");
            return added;
        }

        /// <summary>The fights here now (Gameplay/Party/Witnesses): each one's MapEvent, whether it is the player's, and where its men
        /// standing in it are (every fourth, at most 40: enough to see it from).</summary>
        public List<(MapEvent Event, bool PlayerFight, List<Vec2> At)> FightsHere()
        {
            var list = new List<(MapEvent, bool, List<Vec2>)>();
            foreach (Battle b in _battles.Values)
            {
                if (b.Event.IsFinalized || b.Quest != null) continue;
                var at = new List<Vec2>();
                int i = 0;
                foreach (Fighter f in b.Fighters)
                {
                    if (!f.Agent.IsActive() || f.Waiting || (i++ % 4) != 0) continue;
                    at.Add(f.Agent.Position.AsVec2);
                    if (at.Count >= 40) break;
                }
                if (b.PlayerFight && Mission.MainAgent != null && Mission.MainAgent.IsActive()) at.Add(Mission.MainAgent.Position.AsVec2);
                if (at.Count > 0) list.Add((b.Event, b.PlayerFight, at));
            }
            return list;
        }

        /// <summary>A party has just joined a fight here on <paramref name="side"/> (its MapEventSide set, native's join: Witnesses,
        /// CallHelp). Its men walking within reach go in as they stand, with the battle's own origins; the rest come up from the
        /// reserve. Returns the men added to the reserve.</summary>
        public int JoinHere(MapEvent ev, BattleSideEnum side, MobileParty party)
        {
            if (ev == null || party == null || party.MapEvent != ev || !_battles.TryGetValue(ev, out Battle b)) return 0;
            int added = AddLateParty(ev, side, party.Party);
            Gameplay.Party.PartyPresence pp = Gameplay.Party.PartyPresence.Instance;
            if (pp != null && Gameplay.Party.PartyPresence.Enabled)
            {
                Vec2 centre = b.PlayerFight && Mission.MainAgent != null ? Mission.MainAgent.Position.AsVec2 : LivingWorld.MapToScene(ev.Position.ToVec2());
                List<Agent> men = pp.TakeMen(party, centre, AdoptRange + 100f);   // (a witness stood up to 250 m off)
                if (men.Count > 0 && Adopt(party, men)) b.Adopted += men.Count;
                Log.Info($"battles: {party.Name} came into the fight on the {side} side: {men.Count} of its men as they stood, {added} in all");
            }
            return added;
        }

        private readonly List<(Agent Agent, float Until, float Range)> _posts = new List<(Agent, float, float)>();
        private float _postNext;

        /// <summary>Sends one of the fight's men to a post and keeps him there (he still fights what comes in reach: his target
        /// selection stays on), released after <paramref name="seconds"/> or when an enemy fighter is within
        /// <paramref name="releaseRange"/> (Gameplay/Hideouts: archers on the platforms, melee at the camp's passes).</summary>
        public void Post(Agent a, Vec3 at, float seconds, float releaseRange)
        {
            if (a == null || !a.IsActive() || !_byAgent.ContainsKey(a)) return;
            var wp = new WorldPosition(Mission.Scene, at);
            a.SetScriptedPosition(ref wp, false);
            _posts.RemoveAll(p => p.Agent == a);
            _posts.Add((a, _t + seconds, releaseRange));
        }

        /// <summary>hideout_posts_roll: a man held at his post (KeepFightGoing walks him nowhere until the post lets him go). The list is short and only
        /// a raid fills it.</summary>
        private bool HeldAtPost(Agent a)
        {
            if (_posts.Count == 0 || !BattleSettings.HideoutPostsRoll) return false;
            for (int i = 0; i < _posts.Count; i++) if (_posts[i].Agent == a) return true;
            return false;
        }

        private void TickPosts()
        {
            if (_t < _postNext) return;
            _postNext = _t + 0.5f;
            for (int i = _posts.Count - 1; i >= 0; i--)
            {
                var p = _posts[i];
                if (!p.Agent.IsActive()) { _posts.RemoveAt(i); continue; }
                bool release = _t >= p.Until;
                if (!release && _byAgent.TryGetValue(p.Agent, out var mine))
                {
                    BattleSideEnum other = mine.Fighter.Side.GetOppositeSide();
                    foreach (Fighter f in mine.Battle.Fighters)
                    {
                        if (f.Side == other && f.Agent.IsActive() && (f.Agent.Position - p.Agent.Position).Length < p.Range) { release = true; break; }
                    }
                    // hideout_posts_roll: the player is no fighter of the battle, but he is an attacker as much as his men.
                    Agent me = Mission.MainAgent;
                    if (!release && BattleSettings.HideoutPostsRoll && me != null && me.IsActive() && me.Team != null && p.Agent.Team != null && me.Team.IsEnemyOf(p.Agent.Team) &&
                        (me.Position - p.Agent.Position).Length < p.Range) release = true;
                }
                if (release)
                {
                    try { p.Agent.DisableScriptedMovement(); } catch (Exception) { }
                    _posts.RemoveAt(i);
                }
            }
        }

        private readonly Dictionary<MapEvent, Battle> _battles = new Dictionary<MapEvent, Battle>();
        private readonly Dictionary<Agent, (Battle Battle, Fighter Fighter)> _byAgent = new Dictionary<Agent, (Battle, Fighter)>();
        private Team _playerTeam, _enemyTeam, _neutralA, _neutralB;

        /// <summary>The team hostile to the player's (Gameplay/Party/Scouts: men of a hostile party chasing a scout).</summary>
        public Team EnemyTeam => _enemyTeam;
        private float _timer, _escapeFor, _leaveFor, _respawnAt = -1f, _t;

        public int PlayerFights { get; private set; }
        public string LastOutcome { get; private set; } = "";
        public int ShownBattles => _battles.Values.Count(b => !b.PlayerFight);
        public bool InPlayerFight => _battles.Values.Any(b => b.PlayerFight);

        /// <summary>This map event is fought in place as the player's fight now (QuestScenes: battle_opener_running_fight).</summary>
        public bool FightsForPlayer(MapEvent ev) => ev != null && _battles.TryGetValue(ev, out Battle b) && b.PlayerFight;

        /// <summary>Player fights whose map event is no longer the player's (the player is in one map event at most): a
        /// raid's defence that stalled with two raiders up, and the next encounter found "a battle on" -- the quest opener
        /// let native's battle mission through and the game died in DeploymentMissionController (combined run 2026-10-20
        /// 03:10). Their fighters fade, the simulation is released, the battle forgotten.</summary>
        public int ClearStalePlayerFights()
        {
            MapEvent mine = MobileParty.MainParty?.MapEvent;
            var stale = _battles.Values.Where(b => b.PlayerFight && b.Event != mine).ToList();
            foreach (Battle b in stale)
            {
                Log.Info($"battles: a player fight no longer the player's ({b.Event.EventType}, finalized {b.Event.IsFinalized}, {b.Killed} fell) -- cleared");
                ReleaseCaptains(b);
                EndFieldAI(b);
                if (BattleSettings.PartyPermanent) StandDown(b, b.Fighters, BattleSideEnum.None);
                else
                foreach (Fighter f in b.Fighters)
                {
                    _byAgent.Remove(f.Agent);
                    if (f.Agent.IsActive() && f.Agent != Mission.MainAgent) f.Agent.FadeOut(false, true);
                }
                try { HoldSimulation(b.Event, false); } catch (Exception e) { Log.Info($"battles: releasing a stale fight's simulation threw {e.GetType().Name}: {e.Message}"); }
                _battles.Remove(b.Event);
            }
            return stale.Count;
        }

        /// <summary>The player's fight's enemies still counted standing, as this behavior counts them (tests).</summary>
        public List<Agent> PlayerFightEnemies() => _battles.Values.Where(b => b.PlayerFight && b.Event.PlayerSide != BattleSideEnum.None)
            .SelectMany(b => b.Fighters.Where(f => f.Side == b.Event.PlayerSide.GetOppositeSide() && f.Agent.IsActive()).Select(f => f.Agent)).ToList();

        /// <summary>The player's fight's fighters on the field, both sides, not waiting (tests: the fight's own size).</summary>
        public int PlayerFightFighters() => _battles.Values.Where(b => b.PlayerFight).Sum(b => b.Fighters.Count(f => !f.Waiting && f.Agent.IsActive()));

        public IEnumerable<string> Report() => _battles.Values.Select(b =>
            $"{(b.PlayerFight ? "YOUR BATTLE" : "battle")} {b.Event.EventType} {Names(b, BattleSideEnum.Attacker)} vs {Names(b, BattleSideEnum.Defender)}: " +
            $"standing {Standing(b, BattleSideEnum.Attacker)} / {Standing(b, BattleSideEnum.Defender)}, " +
            $"in reserve {b.Reserve[BattleSideEnum.Attacker].Count} / {b.Reserve[BattleSideEnum.Defender].Count}, fallen {b.Killed} killed {b.Wounded} wounded, {b.Fled} fled the field" +
            (b.PlayerFight ? $"; fighting {b.Fighters.Count(f => f.Side == BattleSideEnum.Attacker && !f.Waiting && f.Agent.IsActive())} / {b.Fighters.Count(f => f.Side == BattleSideEnum.Defender && !f.Waiting && f.Agent.IsActive())} (front line {FrontLine} a side); states {string.Join(" ", b.Fighters.GroupBy(f => f.Agent.State).Select(g => $"{g.Key}={g.Count()}"))}; {Engagement(b)}" : ""));

        /// <summary>Diagnostics: per side, where its fighters are and what they are after.</summary>
        private string Engagement(Battle b)
        {
            var waiting = new HashSet<Agent>(b.Fighters.Where(f => f.Waiting).Select(f => f.Agent));
            return string.Join("; ", new[] { BattleSideEnum.Attacker, BattleSideEnum.Defender }.Select(side =>
            {
                var act = b.Fighters.Where(f => f.Side == side && !f.Waiting && f.Agent.IsActive()).Select(f => f.Agent).ToList();
                if (act.Count == 0) return $"{side}: none";
                Vec2 c = act.Aggregate(Vec2.Zero, (s, a) => s + a.Position.AsVec2) * (1f / act.Count);
                float spread = act.Average(a => (a.Position.AsVec2 - c).Length);
                int none = act.Count(a => a.GetTargetAgent() == null);
                int atReserve = act.Count(a => a.GetTargetAgent() != null && waiting.Contains(a.GetTargetAgent()));
                float targetDist = act.Where(a => a.GetTargetAgent() != null).Select(a => (a.GetTargetAgent().Position - a.Position).Length).DefaultIfEmpty(0f).Average();
                int running = act.Count(a => a.IsRunningAway);
                return $"{side}: centre ({c.x:F0},{c.y:F0}) spread {spread:F0} m, no target {none}, targeting a reserve {atReserve}, mean target distance {targetDist:F0} m, running away {running}" +
                       (b.PlayerFight ? TargetCensus(b, act) : "");
            })) + (b.PlayerFight ? HeroLine(b) : "");
        }

        /// <summary>Report (tests; G3 11-11, the fight that never ends once the player's side breaks): what a side's men are after --
        /// the player, a fighter of the other side, a man leaving the field, or anything else (its team, running or not) -- with the
        /// mean distance of each, and how many of them are moving.</summary>
        private string TargetCensus(Battle b, List<Agent> act)
        {
            Agent me = Mission.MainAgent;
            var leaving = new HashSet<Agent>(_leavingField.Select(x => x.Agent));
            var kinds = new Dictionary<string, List<float>>();
            foreach (Agent a in act)
            {
                Agent t = a.GetTargetAgent();
                if (t == null) continue;
                string kind = t == me ? "the player"
                    : _byAgent.TryGetValue(t, out var bf) && bf.Battle == b ? (t.IsActive() ? "a fighter" : "a fighter no longer active")
                    : leaving.Contains(t) ? $"a man leaving the field (running {t.IsRunningAway})"
                    : Gameplay.Battle.CiviliansTeam.Is(t.Team) ? $"a civilian (world_civilians_team; running {t.IsRunningAway})"
                    : $"another agent (active {t.IsActive()}, team {(t.Team == null ? "none" : t.Team == a.Team ? "own" : t.Team.IsEnemyOf(a.Team) ? "enemy" : "other")}, running {t.IsRunningAway}, human {t.IsHuman})";
                if (!kinds.TryGetValue(kind, out var d)) kinds[kind] = d = new List<float>();
                d.Add((t.Position - a.Position).Length);
            }
            int moving = act.Count(a => (a.MountAgent ?? a).Velocity.AsVec2.LengthSquared > 0.25f);
            return $" [targets: {(kinds.Count == 0 ? "none" : string.Join(", ", kinds.OrderByDescending(k => k.Value.Count).Select(k => $"{k.Key} {k.Value.Count} at {k.Value.Average():F0} m")))}; moving {moving} of {act.Count}]";
        }

        /// <summary>Report (tests): the player in his fight -- controller, mortality, health, what he is after, the enemy near him.</summary>
        private string HeroLine(Battle b)
        {
            Agent me = Mission.MainAgent;
            if (me == null || !me.IsActive()) return "; the player: down or gone";
            BattleSideEnum theirs = b.Event.PlayerSide.GetOppositeSide();
            var foes = b.Fighters.Where(f => f.Side == theirs && f.Agent.IsActive()).Select(f => f.Agent).ToList();
            float nearest = foes.Select(a => (a.Position - me.Position).Length).DefaultIfEmpty(-1f).Min();
            Agent t = me.GetTargetAgent();
            return $"; the player: controller {me.Controller}, mortality {me.CurrentMortalityState}, health {me.Health:F0}, running {me.IsRunningAway}, " +
                   $"target {(t == null ? "none" : $"{(t.Position - me.Position).Length:F0} m off")}, nearest enemy {nearest:F0} m, enemies within 10 m {foes.Count(a => (a.Position - me.Position).Length < 10f)}, " +
                   $"within 30 m {foes.Count(a => (a.Position - me.Position).Length < 30f)}, targeting him {foes.Count(a => a.GetTargetAgent() == me)}, " +
                   $"escape clock {_escapeFor:F0} s";
        }

        private static string Names(Battle b, BattleSideEnum side) =>
            side != BattleSideEnum.Attacker && side != BattleSideEnum.Defender ? "?" :   // (the encounter gone under the fight)
            string.Join("+", b.Event.GetMapEventSide(side).Parties.Select(p => p.Party.Name.ToString()).Take(3));

        private static int Standing(Battle b, BattleSideEnum side) => b.Up[side];

        /// <summary>Standing / waiting counts from the fighters themselves: the running counts drifted low (a 2,000-man
        /// battle had 3,300 active, reinforcements topping up a count that removals had over-decremented).</summary>
        private static void Recount(Battle b)
        {
            foreach (BattleSideEnum side in new[] { BattleSideEnum.Attacker, BattleSideEnum.Defender })
            {
                int up = 0, waiting = 0;
                foreach (Fighter f in b.Fighters)
                {
                    if (f.Side != side || !f.Agent.IsActive()) continue;
                    up++;
                    if (f.Waiting) waiting++;
                }
                b.Up[side] = up;
                b.WaitingCount[side] = waiting;
            }
        }

        /// <summary>The neutral team on the player's battle side (it fights only the other neutral one): crews of parties
        /// that are merely passing (Gameplay/Naval/NavalPartyMirror's ships at sea).</summary>
        public Team NeutralTeam => _neutralB;
        /// <summary>The other side of the shown battles (AI fights near the player: _neutralA attacks, _neutralB defends).</summary>
        public Team NeutralAttackerTeam => _neutralA;

        /// <summary>The living world's teams: the player's, the player's enemies, and two that only fight each other
        /// (other parties' battles).</summary>
        public override void AfterStart()
        {
            // battle_end_fade_spread: a save never holds an inert man waiting for his fade -- the queue is faded first.
            if (Campaign.Current != null) CampaignEvents.OnBeforeSaveEvent.AddNonSerializedListener(this, () => { FlushEndFades("a save", true); ApplyDeferredResult("a save"); });
            Gameplay.Battle.JitWarm.Run();   // (battle_jit_warm: the first fight's cold code compiled here, in the load)
            Gameplay.Battle.JitWarm.RunScreens();   // (screen_jit_warm: the campaign screens' cold code, D120)
            Gameplay.Battle.RemovalTiming.Apply();   // (battle_open_parts only: in the mission's start, never at the main menu: there Harmony's compile of a patched method runs type initializers before the game is up (G3 11-12: MovementOrder..cctor threw, and the type stayed broken for the whole process -- the world's OpenWorldBattles stopped))
            Gameplay.Battle.ArrangeTiming.Apply();   // (battle_open_parts only: timing patches inside SetArrangementOrder; in the load)
            Gameplay.Battle.EndFrameParts.Apply();   // (battle_open_parts only: the end's frame and the three after it, split into the frame's big calls)
            Gameplay.SafeFade.Apply();   // (fade_mount_after_rider only, HOTFIX row 33: the prefix on Agent.FadeOut, in the mission's start)
            Gameplay.Sieges.AssaultWallsGuard.Apply();   // (siege_assault_walls_guard, HOTFIX row 50: in the mission's start -- at the mod's load it broke MovementOrder's type initializer)
            if (Mission.PlayerTeam == null)
            {
                _playerTeam = Mission.Teams.Add(BattleSideEnum.Defender, 0xFF3060C0u, 0xFFFFFFFFu, null, true, false, false);
                Mission.PlayerTeam = _playerTeam;
            }
            _playerTeam = Mission.PlayerTeam;
            _enemyTeam = Mission.Teams.Add(BattleSideEnum.Attacker, 0xFFC03030u, 0xFFFFFFFFu, null, false, false, false);
            _neutralA = Mission.Teams.Add(BattleSideEnum.Attacker, 0xFF808080u, 0xFFFFFFFFu, null, false, false, false);
            _neutralB = Mission.Teams.Add(BattleSideEnum.Defender, 0xFF606060u, 0xFFFFFFFFu, null, false, false, false);
            foreach (Team a in Mission.Teams)
            {
                foreach (Team b in Mission.Teams)
                {
                    if (a != b) a.SetIsEnemyOf(b, false);
                }
            }
            _playerTeam.SetIsEnemyOf(_enemyTeam, true);
            _enemyTeam.SetIsEnemyOf(_playerTeam, true);
            _neutralA.SetIsEnemyOf(_neutralB, true);
            _neutralB.SetIsEnemyOf(_neutralA, true);
        }

        /// <summary>Agents of a party the mirror was showing, handed over when that party's battle is shown here.
        /// Returns false when the battle is not shown (the mirror then removes them).</summary>
        public bool Adopt(MobileParty party, List<Agent> agents)
        {
            MapEvent ev = party.MapEvent;
            if (ev == null || ev.IsFinalized || !_battles.TryGetValue(ev, out Battle b))
            {
                return false;
            }
            BattleSideEnum side = party.Party.Side;
            foreach (Agent a in agents.Where(x => x.IsActive()))
            {
                var c = a.Character as CharacterObject;
                int k = b.Reserve[side].FindIndex(r => r.Party == party.Party && r.Troop == c);
                if (k < 0)
                {
                    // Not one of the battle's men (wounded since, or none of his kind left to take): with party_permanent he walks
                    // on with his party unless nobody sees him.
                    Gameplay.Party.PartyPresence pp = Gameplay.Party.PartyPresence.Instance;
                    if (BattleSettings.PartyPermanent && pp != null && !pp.Hidden(a.Position) && c != null) pp.WalkOn(party, a, c);
                    else a.FadeOut(true, true);
                    continue;
                }
                if (b.Reserve[side][k].Origin != null) a.Origin = b.Reserve[side][k].Origin;
                b.Reserve[side].RemoveAt(k);
                Enlist(b, a, party.Party, c, side).Adopted = true;
            }
            return true;
        }

        private bool _battlePhysicsSet, _battlePhysicsWanted;

        /// <summary>"battle_physics_hz" (0 = off, the default): PhysX's step rate while the player's own fight is on (box 3,
        /// 2026-11-08: in R4's fight the main thread waits 16-17 ms of a 43 ms frame on the PhysX step); the configured
        /// rate back when it ends.</summary>
        private void BattlePhysicsRate()
        {
            float hz = BattleSettings.BattlePhysicsHz;
            bool want = hz > 0f && _battles.Values.Any(b => b.PlayerFight);
            if (want == _battlePhysicsWanted) return;   // once per edge, applied or not (hp30: a refused set re-logged every frame)
            _battlePhysicsWanted = want;
            float? before = PhysicsTickRate.Configured;
            bool ok = want || _battlePhysicsSet ? PhysicsTickRate.Set(want ? hz : (float?)null) : true;
            _battlePhysicsSet = want && ok;
            Log.Info($"battle physics: {(want ? $"the player's fight began, PhysX at {hz:F0} Hz" : "the fight ended, PhysX back to the configured rate")} " +
                     $"(configured {before?.ToString("F2") ?? "?"} = {(before is float c ? PhysicsTickRate.Hz(c).ToString("F1") : "?")} Hz)" +
                     $"{(ok ? "" : " -- NOT applied: " + PhysicsTickRate.Why)}");
        }

        /// <summary>world_civilians_team: a team added after the civilians' is at peace with it too.</summary>
        public override void AfterAddTeam(Team team)
        {
            base.AfterAddTeam(team);
            Gameplay.Battle.CiviliansTeam.OnTeamAdded(team);
        }

        protected override void OnEndMission()
        {
            Gameplay.Battle.CiviliansTeam.Forget();   // (world_civilians_team: native clears the teams)
            CampaignEvents.OnBeforeSaveEvent.ClearListeners(this);
            FlushEndFades("the world's end", false);
            Gameplay.Battle.FormationRecache.DropAtWorldEnd();   // (battle_end_patch_early: never past the world)
            _applyResultNextTick = false;
            if (_battlePhysicsSet) { PhysicsTickRate.Set(null); _battlePhysicsSet = false; }
            base.OnEndMission();
        }

        /// <summary>OpenWorldBattles' ticks since the mission started (battle_end_menu_next_frame's log: the end's tick and the result's).</summary>
        public static long TickNo { get; private set; }

        public override void OnMissionTick(float dt)
        {
            TickNo++;
            Gameplay.Battle.FormationRecache.DropPendingTick();   // (battle_end_patch_early: the end's patches out the tick after the end)
            if (_applyResultNextTick) ApplyDeferredResult("the tick after the fight's end");   // (battle_end_menu_next_frame)
            Gameplay.Battle.RemovalTiming.OnTick(dt);   // (battle_open_parts: the removals in the 3 s after a player fight's end)
            if (_endFades.Count > 0) EndFadesTick();   // (battle_end_fade_spread)
            long perfStart = Perf.Start();
            _partsOn = BattleSettings.BattleOpenParts;
            if (_partsOn) { _parts.Clear(); _sub.Clear(); _subMen = 0; _partAt = Stopwatch.GetTimestamp(); _partsLabel = null; }
            try { MissionTickBody(dt); }
            finally
            {
                Perf.Add(GetType().Name, perfStart);
                if (_partsOn) PartsReport(perfStart);
            }
        }

        // battle_open_parts (diagnostic, default 0; G3 11-11): the battle's opening frames, timed by part. r1 (20261110_201839)
        // had a 188-193 ms frame at the fill with OpenWorldBattles 152 ms of it. For 10 s after a player fight starts, every
        // OpenWorldBattles tick of 30 ms or more is logged with its parts, and the start itself with StartPlayerFight's.
        // Each tick of a battle_open_spread stage is logged whatever it took ("opening stage N"), and inside the parts the men brought up
        // are timed by step (_sub: the island look-up, the spawn, and Enlist's team / AI component / field AI formation / party orders).
        private bool _partsOn;
        private string _partsLabel;
        private float _partsUntil = -1f;
        private long _partAt;
        private readonly List<KeyValuePair<string, double>> _parts = new List<KeyValuePair<string, double>>();
        private readonly Dictionary<string, double> _sub = new Dictionary<string, double>();
        private int _subMen;

        private void Part(string name)
        {
            if (!_partsOn) return;
            long now = Stopwatch.GetTimestamp();
            _parts.Add(new KeyValuePair<string, double>(name, (now - _partAt) * 1000.0 / Stopwatch.Frequency));
            _partAt = now;
        }

        /// <summary>battle_open_parts: a step inside a part, summed over the tick (the caller checks _partsOn).</summary>
        private void Sub(string name, ref long at)
        {
            long now = Stopwatch.GetTimestamp();
            _sub.TryGetValue(name, out double v);
            _sub[name] = v + (now - at) * 1000.0 / Stopwatch.Frequency;
            at = now;
        }

        private void PartsReport(long perfStart)
        {
            double total = (Stopwatch.GetTimestamp() - perfStart) * 1000.0 / Stopwatch.Frequency;
            if (_partsLabel == null && (_t > _partsUntil || total < 30.0)) return;
            string sub = _sub.Count == 0 ? "" : $"; in them ({_subMen} men enlisted): " +
                         string.Join(", ", _sub.Where(p => p.Value >= 0.1).Select(p => $"{p.Key} {p.Value:F1}"));
            Log.Info($"battle open parts: tick {total:F1} ms at t={_t:F2}{(_partsLabel != null ? $" ({_partsLabel})" : "")} -- " +
                     string.Join(", ", _parts.Where(p => p.Value >= 0.5).Select(p => $"{p.Key} {p.Value:F1}")) + sub);
        }

        // battle_open_spread (default 0, G3 11-11): the player fight's start, one stage a tick. The diag pair (20261111_212012 / _213054,
        // 2 x 1000, battle_open_parts on) had 179-182 ms of ours in the start's tick -- native's StartBattle 16, hold + new battle 27, field AI
        // 17, the scoreboard 43 + its numbers 31, update battles 30 -- and 90-95 ms in the next tick's reinforce for one man (his spawn 4 ms;
        // the rest is his joining, cold). Stage 0 (StartPlayerFight's tick): the hook, the hold, the battle, the teams, the sides' totals.
        // 1: the field AI. 2: the scoreboard. 3, 4: its numbers, a side each. 5: the men already there, the deployment, the start's line,
        // the listeners. 6 (OpeningFirstMen, in the reinforce loop): each side's first man, up to one a side, then the fight is open. No
        // reinforcement and no half-second update for the battle until then (nothing of it is on the field to update).
        private const int OpeningFirstMen = 6;

        private void OpeningStep()
        {
            Battle b = null;
            foreach (Battle x in _battles.Values)
            {
                if (x.Opening > 0 && x.Opening < OpeningFirstMen) { b = x; break; }
            }
            if (b == null) return;
            int stage = b.Opening;
            if (_partsOn) _partsLabel = $"opening stage {stage}";
            MapEvent ev = b.Event;
            try
            {
                switch (stage)
                {
                    case 1: BeginFieldAI(b, ev); Part("open 1: field AI"); break;
                    case 2: BattleHudUp(b, ev); Part("open 2: the scoreboard and feed"); break;
                    case 3: BattleHudNumbers(b, ev, BattleSideEnum.Attacker); Part("open 3: the scoreboard's numbers, attackers"); break;
                    case 4: BattleHudNumbers(b, ev, BattleSideEnum.Defender); Part("open 4: the scoreboard's numbers, defenders"); break;
                    default: OpenFight(b, ev, b.OpeningAgent, false); break;
                }
            }
            catch (Exception e)
            {
                // (the rest still comes up: a fight half set up and stuck would never end)
                Log.Info($"battles: the fight's opening stage {stage} threw {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
            }
            b.Opening = stage >= 5 ? OpeningFirstMen : stage + 1;
        }

        /// <summary>battle_open_spread's last stage, from the reinforce loop: each side's first man (one a side at most; the first of a
        /// fight joins cold), then the fight is open. At most 20 ticks of it.</summary>
        private void OpeningFirstMenTick(Battle b, bool any)
        {
            if (any)
            {
                if (_partsOn) _partsLabel = "opening: first men";
                Reinforce(b, 1);
                Part("open 6: first men");
            }
            bool done = !any || ++b.OpeningTicks >= 20;
            if (!done)
            {
                done = true;
                foreach (BattleSideEnum side in new[] { BattleSideEnum.Attacker, BattleSideEnum.Defender })
                {
                    if (b.Reserve[side].Count > 0 && Standing(b, side) < 1 && b.FightTime >= b.NoGroundUntil[side]) done = false;
                }
            }
            if (done)
            {
                b.Opening = 0;
                b.OpeningAgent = null;
            }
        }

        private void MissionTickBody(float dt)
        {
            _t += dt;
            if (Campaign.Current == null)
            {
                return;
            }
            BattlePhysicsRate();
            Part("physics rate");
            OpeningStep();   // (battle_open_spread: a fight still setting up, one stage a tick)
            // This frame's spawning budget, shared by every battle's reinforcements.
            _spawnUntil = Stopwatch.GetTimestamp() + (long)(SpawnBudgetMs * Stopwatch.Frequency / 1000.0);
            foreach (Battle b in _battles.Values)
            {
                if (b.Opening > 0 && b.Opening < OpeningFirstMen) continue;   // (battle_open_spread: not set up yet)
                bool any = b.PanelHow == null && b.Reserve[BattleSideEnum.Attacker].Count + b.Reserve[BattleSideEnum.Defender].Count > 0;
                if (b.Opening == OpeningFirstMen) OpeningFirstMenTick(b, any);
                else if (any) Reinforce(b, b.PlayerFight ? PlayerFightMaxPerSide : ShownBattleMaxPerSide);
            }
            Part("reinforce");
            if (_posts.Count > 0) TickPosts();
            ReportSpawning();
            if (_respawnAt > 0f && _t > _respawnAt)
            {
                _respawnAt = -1f;
                Mission.GetMissionBehavior<OpenWorldPlayer>()?.Respawn();
            }
            _frameDt = dt;
            Part("posts, report, respawn");
            RoutStep(dt);   // (battle_rout_by_frame; before the update below, so the frame an army breaks in takes one batch, not two)
            Part("rout step");
            if ((_timer -= dt) > 0f)
            {
                // battle_end_gc_before: the update that applies a closed panel's end comes when _timer runs out; this frame's dt
                // as the next frames' guess, so the collection lands one or two frames before it.
                if (_timer <= 2f * dt && BattleSettings.BattleEndGcBefore) GcBeforeEnd("in the mission's tick");
                return;
            }
            _timer = 0.5f;
            HoldRouters = (BattleSettings.BattleMorale || BattleSettings.BattleOrders || BattleSettings.FightShownEnds || BattleSettings.PartyPermanent) && !Gameplay.Sieges.SiegeModule.FightRunning;
            UpdateCloseInCap();
            TickLeavingField();
            Part("close-in cap, leaving the field");
            try
            {
                StartBattles();
                Part("start battles");
                foreach (Battle b in _battles.Values.ToList())
                {
                    if (b.Opening > 0) continue;   // (battle_open_spread: nothing of it on the field yet)
                    if (b.PlayerFight) UpdatePlayerFight(b, 0.5f);
                    else UpdateShownBattle(b);
                }
                Part("update battles");
            }
            catch (Exception ex)
            {
                Log.Info($"battles: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
                _timer = 5f;
            }
        }

        private void StartBattles()
        {
            Agent me = Mission.MainAgent;
            // The campaign's encounter with the player: a battle with an enemy is fought here. The rest goes the native
            // way (Gameplay/Conversation, Gameplay/Menus): the meeting is a conversation in the world, then the
            // encounter menu over the world -- leave, or attack.
            if (PlayerEncounter.Current != null && !InPlayerFight)
            {
                MapEvent ev = MobileParty.MainParty.MapEvent;
                if (Gameplay.Conversation.OpenWorldConversations.EncounterInNativeHands(ev))
                {
                    // a meeting talk, or the encounter menu with nobody hostile in it
                }
                else if (Gameplay.Raids.RaidPresence.Owns(ev) || Gameplay.Raids.RaidPresence.Surrenders(ev))
                {
                    // a village with no defenders left (a raid's looting, a levy after its fight): native hands it on (VC2)
                }
                else if (Gameplay.Hideouts.HideoutOrders.Owns(ev))
                {
                    // troops sent into a bandit camp: native's wait menu decides it (Gameplay/Hideouts)
                }
                else if (Gameplay.Battle.LeaveBehind.Debriefing)
                {
                    // got away leaving men behind: native's debrief menu ends the encounter
                }
                else if (ev != null && !ev.IsFinalized && me != null && !Gameplay.Sieges.CampaignAssault.Owns(ev) && !Gameplay.Naval.NavalFightGate.Takes(ev))   // a siege assault held in place: the encounter menu attacks (Gameplay/Sieges); a sea battle: Gameplay/Naval
                {
                    bool standOff = Gameplay.Society.Parley.Holds(ev, null);   // a lord's host: first the stand-off (society_parley)
                    if (!Gameplay.Battle.FieldDeployment.Holds(ev, null, standOff) && !standOff) StartPlayerFight(ev, me);   // (battle_deployment: the hosts form up first)
                }
                else if (ev == null)
                {
                    // A party meeting the player opens the campaign's "encounter_meeting" menu without a battle; with
                    // an enemy that meeting ends in the attack. There is no menu here, so a hostile one is the attack.
                    PartyBase other = PlayerEncounter.EncounteredParty;
                    bool hostile = me != null && other?.MapFaction != null && other.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction);
                    bool standOff = hostile && Gameplay.Society.Parley.Holds(null, other);   // a lord's host: the stand-off first (society_parley)
                    bool held = hostile && (Gameplay.Battle.FieldDeployment.Holds(null, other, standOff) || standOff);   // (battle_deployment: the hosts form up first)
                    if (hostile && !held)
                    {
                        PlayerEncounter.StartBattle();
                        ev = MobileParty.MainParty.MapEvent;
                    }
                    if (held)
                    {
                        // (the hosts stand: nothing until the parley ends)
                    }
                    else if (ev != null && !ev.IsFinalized && me != null && Gameplay.Naval.NavalFightGate.Takes(ev)) { }   // a sea battle fought in place (Gameplay/Naval)
                    else if (ev != null && !ev.IsFinalized && me != null)
                    {
                        Log.Info($"battles: {other?.Name} met the player as an enemy -- battle");
                        StartPlayerFight(ev, me);
                    }
                    else if (me != null && !PlayerEncounter.MeetingDone && Gameplay.Context.OpenWorldCampaignContext.Current != null && Campaign.Current.CurrentMenuContext == null)
                    {
                        // A peaceful party met without its meeting menu (opened outside the menu flow): the meeting
                        // menu starts the talk with its leader.
                        Log.Info($"battles: campaign encounter with {other?.Name} -- meeting");
                        TaleWorlds.CampaignSystem.GameMenus.GameMenu.ActivateGameMenu("encounter_meeting");
                    }
                    else
                    {
                        Log.Info($"battles: campaign encounter with {other?.Name} without a battle -- closed");
                        FinishEncounter();
                    }
                }
            }
            if (me == null)
            {
                return;
            }
            Vec2 here = me.Position.AsVec2;
            foreach (MapEvent ev in Campaign.Current.MapEventManager.MapEvents)
            {
                if (_battles.ContainsKey(ev) || ev.IsFinalized || ev.IsPlayerMapEvent || ev.IsSiegeAssault || ev.IsNavalMapEvent || Gameplay.Raids.RaidPresence.Owns(ev))   // sea battles: never as land fights (Gameplay/Naval)
                {
                    continue;
                }
                if ((LivingWorld.MapToScene(ev.Position.ToVec2()) - here).Length < ShowBattleRadius && !AtSea(ev))
                {
                    StartShownBattle(ev);
                }
            }
        }

        /// <summary>A battle between ships (War Sails): nobody can stand where it is, so it is not shown on foot -- every
        /// spawn failed and went back to the reserve, spending the whole spawn budget (and more) every frame.</summary>
        private static bool AtSea(MapEvent ev)
        {
            foreach (PartyBase p in ev.InvolvedParties)
            {
                if (p.MobileParty != null && p.MobileParty.IsCurrentlyAtSea) return true;
            }
            return false;
        }

        private Battle NewBattle(MapEvent ev, bool playerFight)
        {
            var b = new Battle { Event = ev, PlayerFight = playerFight, Native = playerFight && NativeAftermath, Quest = playerFight ? _pendingQuest : null };
            foreach (BattleSideEnum side in new[] { BattleSideEnum.Attacker, BattleSideEnum.Defender })
            {
                var list = new List<(PartyBase, CharacterObject, IAgentOriginBase)>();
                if (b.Native)
                {
                    // The MapEvent's own supplier: each man an allocated troop of its side (healthy ones only), with the
                    // origin that reports his fall, wounds and hits back to the MapEvent.
                    var supplier = new PartyGroupTroopSupplier(ev, side);
                    b.Suppliers[side] = supplier;
                    int count = Math.Max(1, ev.GetMapEventSide(side).TroopCount);
                    int cap = b.Quest == null ? -1 : side == ev.PlayerSide ? b.Quest.CapMine : b.Quest.CapTheirs;
                    if (cap >= 0) count = Math.Max(1, Math.Min(count, cap + (side == ev.PlayerSide ? 1 : 0)));   // (the player's own slot is in it)
                    foreach (IAgentOriginBase o in supplier.SupplyTroops(count))
                    {
                        var origin = (TaleWorlds.CampaignSystem.AgentOrigins.PartyGroupAgentOrigin)o;
                        if (origin.Troop == CharacterObject.PlayerCharacter) { b.PlayerOrigin = o; continue; }
                        list.Add((origin.Party, origin.Troop, o));
                    }
                }
                else
                foreach (MapEventParty mp in ev.GetMapEventSide(side).Parties)
                {
                    PartyBase p = mp.Party;
                    foreach (TroopRosterElement e in p.MemberRoster.GetTroopRoster())
                    {
                        if (e.Character == CharacterObject.PlayerCharacter) continue;
                        int healthy = e.Character.IsHero ? (e.Character.HeroObject.IsWounded ? 0 : 1) : e.Number - e.WoundedNumber;
                        for (int i = 0; i < healthy; i++) list.Add((p, e.Character, null));
                    }
                }
                b.Reserve[side] = list;
                b.Slot[side] = 0;
                b.Up[side] = 0;
                b.RearSlot[side] = 0;
                b.WaitingCount[side] = 0;
                // Ranks about three times wider than deep: 8 men across for a warband, 120 for 5,000.
                b.Columns[side] = Math.Max(8, Math.Min(120, (int)Math.Sqrt(Math.Min(list.Count, playerFight ? PlayerFightMaxPerSide : ShownBattleMaxPerSide) * 3f)));
            }
            _battles[ev] = b;
            return b;
        }

        /// <summary>Soldiers with full combat AI per side in the player's battle (0 = everyone). A soldier in combat costs
        /// the engine ~11 ms a frame per thousand, one standing still a fraction of that. Everyone is on the field: the
        /// first FrontLine of a side form up at the front, the rest form a reserve ReserveGap behind them with their AI
        /// paused, standing still; when a side's fighters drop below FrontLine, the reserves nearest the enemy wake
        /// and march in. Fighters are never put back to sleep (pausing soldiers in the melee left them walking on
        /// with their last order: the crush grew until frames took seconds). Set from tests ("front&lt;N&gt;").</summary>
        public static int FrontLine = 0;   // everyone fights (the user's call: 10,000-man battles, no reserves)
        private const float ReserveGap = 120f;
        private const int WakePerUpdate = 150;

        /// <summary>"none": reserves have no controller (no AI work at all until woken).
        /// "pause": reserves get the engine's AI pause flag (combat stopped everywhere in a test: no one fell
        /// in 4 minutes). "hold" (default): they keep their AI, stand on a scripted spot, pick no targets, at ease.</summary>
        public static string ReserveMode = "hold";

        private void Hold(Agent a, bool hold)
        {
            if (ReserveMode == "none")
            {
                // No controller: no AI tick, no path planning (both need Controller == AI); still rendered, physical.
                a.Controller = hold ? AgentControllerType.None : AgentControllerType.AI;
                if (!hold)
                {
                    a.SetAutomaticTargetSelection(true);
                    a.SetWatchState(Agent.WatchState.Alarmed);
                }
                return;
            }
            if (ReserveMode == "pause")
            {
                a.SetIsAIPaused(hold);
                if (hold) a.MovementInputVector = Vec2.Zero;
                return;
            }
            if (hold)
            {
                WorldPosition here = a.GetWorldPosition();
                a.SetScriptedPosition(ref here, false);
                a.SetAutomaticTargetSelection(false);
                a.SetWatchState(Agent.WatchState.Patrolling);
            }
            else
            {
                a.DisableScriptedMovement();
                a.SetAutomaticTargetSelection(true);
                a.SetWatchState(Agent.WatchState.Alarmed);
            }
        }

        private const float LeaveDistance = 80f;

        /// <summary>A routed soldier 80 m clear of the enemy leaves the battle and goes back to his party: a battle
        /// map's edge does that, the open world has none -- the beaten side ran off across the world with the winners
        /// chasing them on whole-navmesh path searches (kills stopped, frames climbed from 55 to 90 ms).</summary>
        private void LeaveField(Battle b)
        {
            var centre = new Dictionary<BattleSideEnum, Vec2>();
            foreach (BattleSideEnum side in new[] { BattleSideEnum.Attacker, BattleSideEnum.Defender })
            {
                Vec2 sum = Vec2.Zero;
                int n = 0;
                foreach (Fighter f in b.Fighters)
                {
                    if (f.Side != side || f.Waiting || !f.Agent.IsActive() || f.Agent.IsRunningAway) continue;
                    sum += f.Agent.Position.AsVec2;
                    n++;
                }
                if (n > 0) centre[side] = sum * (1f / n);
            }
            int left = 0;
            bool morale = BattleSettings.BattleMorale;
            List<Fighter> gone = null;
            foreach (Fighter f in b.Fighters)
            {
                Agent a = f.Agent;
                if (!a.IsActive() || a == Mission.MainAgent) continue;
                // battle_morale: every man of a broken side is on his way out, running flag or not -- one who reached his flee point
                // stands there "not running" and was never let go: the fight ran on 2.5 min past the break until the stragglers'
                // rule ended it (fieldmorale at Sargot, run 20261106_134636). EnemyWithin below still keeps one in a fight in it.
                bool fleeing = a.IsRunningAway || (morale && a.CommonAIComponent != null && a.CommonAIComponent.IsRetreating) ||
                               (morale && b.Routed.Contains(f.Side));
                if (!fleeing) { f.FleeingFor = 0f; continue; }
                f.FleeingFor += 0.5f;
                bool clear = !(centre.TryGetValue(f.Side.GetOppositeSide(), out Vec2 enemy) && (a.Position.AsVec2 - enemy).Length < LeaveDistance);
                // battle_morale: a broken side's men leave in time, wherever the winners' middle is: the pursuit kept the routed inside 80 m of
                // it, and a man at his flee point stood there no longer "running" (fieldmorale run 20261105_003834: 49 left two minutes on).
                if (!clear && morale && b.Routed.Contains(f.Side) && f.FleeingFor >= RoutedLeaveSeconds && !EnemyWithin(b, f, RoutedLeaveClear)) clear = true;
                // ... and after three times that, chased or not: the winners stayed within 12 m and no routed man ever left -- the
                // fight ran 2 min past the break, "men left it alive: 0" (fieldmorale at Sargot, run 20261106_135535).
                if (!clear && morale && b.Routed.Contains(f.Side) && f.FleeingFor >= RoutedLeaveSeconds * 3f) clear = true;
                if (!clear) continue;
                if (morale && BattleSettings.PartyPermanent)
                {
                    // Out of the fight, running on, gone once unseen (party_permanent): not a fighter left standing in view, the fight going on.
                    (gone ?? (gone = new List<Fighter>())).Add(f);
                    continue;
                }
                if (HoldRouters)
                {
                    // (Nobody leaves native's way now, CommonAIComponent's fade in place: here, gently, once out of the way of the eye.)
                    f.RanFor += 0.5f;
                    Gameplay.Party.PartyPresence pp = Gameplay.Party.PartyPresence.Instance;
                    // (party_permanent: no giving up in view -- he runs on, still the fight's, until nobody sees him or it ends.)
                    if ((f.RanFor < RunningGiveUp || BattleSettings.PartyPermanent) && pp != null && !pp.Hidden(a.Position)) continue;
                    a.FadeOut(false, true);
                    left++;
                    continue;
                }
                a.FadeOut(true, true);
                left++;
            }
            if (left > 0) b.Fled += left;
            if (gone == null) return;
            foreach (Fighter f in gone)
            {
                _byAgent.Remove(f.Agent);
                b.Fighters.Remove(f);
                if (b.Native) { try { f.Agent.Origin?.SetRouted(true); } catch (Exception) { } }   // (left the field, as a native battle counts it)
                b.Fled++;
                HudRouted(b, f.Side, f.Party, f.Troop);
                SendRunning(b, f);
            }
            Recount(b);
            RoutedLeft += gone.Count;
        }

        /// <summary>battle_morale: seconds a broken side's man flees before he leaves the field wherever he is, and the reach of a blow he must be out of.</summary>
        private const float RoutedLeaveSeconds = 10f, RoutedLeaveClear = 12f;

        /// <summary>Tests and logs: a broken side's men who left the field by the time rule.</summary>
        public static int RoutedLeft;

        /// <summary>A standing (not fleeing) enemy of this fight within this many metres of the man (native's nearby-agents query), the player too.</summary>
        private bool EnemyWithin(Battle b, Fighter f, float metres)
        {
            Vec2 at = f.Agent.Position.AsVec2;
            _nearby.Clear();
            Mission.GetNearbyAgents(at, metres, _nearby);
            Agent me = Mission.MainAgent;
            foreach (Agent o in _nearby)
            {
                if (o == f.Agent || !o.IsActive() || !o.IsHuman || o.IsRunningAway) continue;
                if (o == me) { if (f.Side != b.Event.PlayerSide) return true; continue; }
                if (_byAgent.TryGetValue(o, out var x) && x.Battle == b && x.Fighter.Side != f.Side) return true;
            }
            return false;
        }

        private bool ToReserve(Battle b, BattleSideEnum side) =>
            b.PlayerFight && FrontLine > 0 && Standing(b, side) - b.WaitingCount[side] >= FrontLine;

        /// <summary>Wakes reserves (nearest the enemy's centre first) while a side has fewer than FrontLine fighting.</summary>
        private void UpdateFront(Battle b)
        {
            LeaveField(b);
            if (FrontLine <= 0) return;
            foreach (BattleSideEnum side in new[] { BattleSideEnum.Attacker, BattleSideEnum.Defender })
            {
                int need = Math.Min(WakePerUpdate, FrontLine - (Standing(b, side) - b.WaitingCount[side]));
                if (need <= 0 || b.WaitingCount[side] == 0) continue;
                Vec2 centre = Vec2.Zero;
                int n = 0;
                foreach (Fighter f in b.Fighters)
                {
                    if (f.Side == side || f.Waiting || !f.Agent.IsActive()) continue;
                    centre += f.Agent.Position.AsVec2;
                    n++;
                }
                if (n > 0) centre *= 1f / n;
                foreach (Fighter f in b.Fighters.Where(x => x.Side == side && x.Waiting && x.Agent.IsActive())
                             .OrderBy(x => (x.Agent.Position.AsVec2 - centre).LengthSquared).Take(need).ToList())
                {
                    f.Waiting = false;
                    b.WaitingCount[side]--;
                    Hold(f.Agent, false);
                    IntoFormationWoken(b, f);
                }
            }
        }

        /// <summary>Tests: run once just before the next player battle reads the rosters.</summary>
        public static Action BeforePlayerFight;

        /// <summary>The men already walking in the world (Gameplay/Party/PartyPresence) are this battle's men: enlisted where
        /// they stand, with their campaign origins, instead of spawned again. Only once the battle has its teams (Enlist
        /// gives each man his side's team; adopted before that, they had none and nobody fought: turn 3c).</summary>
        private void AdoptPresent(Battle b, MapEvent ev)
        {
            var present = Gameplay.Party.PartyPresence.Instance;
            if (present == null || !Gameplay.Party.PartyPresence.Enabled) return;
            // Men within reach of the fight join it as they stand; any farther out (a party's straggling tail) stay with
            // their party, which fades them out of sight -- their places are filled at the fight like any reserve.
            Vec2 centre = b.PlayerFight && Mission.MainAgent != null ? Mission.MainAgent.Position.AsVec2 : LivingWorld.MapToScene(ev.Position.ToVec2());
            foreach (BattleSideEnum side in new[] { BattleSideEnum.Attacker, BattleSideEnum.Defender })
            {
                foreach (MapEventParty mp in ev.GetMapEventSide(side).Parties.ToList())
                {
                    MobileParty party = mp.Party.MobileParty;
                    if (party == null) continue;
                    List<Agent> men = present.TakeMen(party, centre, party == MobileParty.MainParty ? float.MaxValue : Gameplay.Battle.FieldDeployment.AdoptRange(AdoptRange));   // (the player's own men all come)
                    men.AddRange(Gameplay.Hideouts.HideoutPresence.TakeMen(party));   // a raided camp's men, where they stand (Gameplay/Hideouts)
                    men.AddRange(Gameplay.Raids.RaidPresence.TakeMen(party));   // a raider's looters, where they stand (VC2)
                    if (men.Count > 0 && Adopt(party, men)) b.Adopted += men.Count;
                }
            }
        }

        private static readonly System.Reflection.FieldInfo NextSimulationTime = HarmonyLib.AccessTools.Field(typeof(MapEvent), "_nextSimulationTime");
        private readonly HashSet<MapEvent> _simulationHeld = new HashSet<MapEvent>();

        /// <summary>A raid fought here: native's own simulation of it is held for the fight. MapEventManager updates every
        /// MapEvent but the player's -- except raids, always (MapEventManager.OnTick: IsRaid || not the player's) -- and the
        /// open world's campaign keeps ticking under the fight, so every few seconds native simulated a round of the
        /// player's raid: SimulateBattleSetup -> MakeReadyForSimulation cleared and re-made the sides' allocated troops,
        /// every origin our supplier had handed out lost its descriptor ("scoring a hit failed / reporting X's fall failed:
        /// the given key was not present in the dictionary"), its rounds killed men off the rosters behind the fight's
        /// back, and the game went down (VC2 raid in place, 2026-10-17). In a native raid mission the campaign does not
        /// tick, so this never happens there. Released when the fight ends: the raid's looting goes on natively.</summary>
        private void HoldSimulation(MapEvent ev, bool hold)
        {
            if (ev == null || NextSimulationTime == null) return;
            try
            {
                if (hold)
                {
                    if (!ev.IsRaid || ev.IsFinalized) return;
                    if (_simulationHeld.Add(ev)) Log.Info($"battles: native simulation of the raid on {ev.MapEventSettlement?.Name} held while it is fought here");
                    NextSimulationTime.SetValue(ev, CampaignTime.Never);
                }
                else if (_simulationHeld.Remove(ev) && !ev.IsFinalized)
                {
                    NextSimulationTime.SetValue(ev, CampaignTime.Now);
                    Log.Info($"battles: native simulation of the raid on {ev.MapEventSettlement?.Name} released");
                }
            }
            catch (Exception e) { Log.Info($"battles: holding the raid's simulation failed: {e.GetType().Name}: {e.Message}"); }
        }

        public override void OnRemoveBehavior()
        {
            // The world closing mid-fight (quit, load): a held raid must not stay unsimulated in the campaign.
            foreach (MapEvent ev in _simulationHeld.ToList()) HoldSimulation(ev, false);
            CampaignEvents.OnBeforeSaveEvent.ClearListeners(this);
            FlushEndFades("the world's end", false);
            Gameplay.Battle.FormationRecache.DropAtWorldEnd();
            _applyResultNextTick = false;
            foreach (Battle b in _battles.Values) b.FieldAI?.Close();   // (its A* cap must not outlive the world)
            _closeInCap?.Dispose();
            _closeInCap = null;
            base.OnRemoveBehavior();
        }

        private void StartPlayerFight(MapEvent ev, Agent me)
        {
            FlushEndFades("a new player fight", true);   // (battle_end_fade_spread: the last fight's unseen men gone before this one starts)
            if (_partsOn)
            {
                _partsLabel = "the fight started in it";
                _partsUntil = _t + 10f;
                Part("start: before");
            }
            Action before = BeforePlayerFight;
            BeforePlayerFight = null;
            before?.Invoke();
            Part("start: the before-fight hook");
            HoldSimulation(ev, true);   // (before the supplier hands out origins: a round in between would void them)
            Battle b = NewBattle(ev, true);
            Part("start: hold + new battle");
            BattleSideEnum mine = ev.PlayerSide;
            b.AttackerTeam = mine == BattleSideEnum.Attacker ? _playerTeam : _enemyTeam;
            b.DefenderTeam = mine == BattleSideEnum.Defender ? _playerTeam : _enemyTeam;
            if (me.Team != _playerTeam) me.SetTeam(_playerTeam, true);
            if (BattleSettings.BattleOpenSpread && b.Quest == null)
            {
                // battle_open_spread: the rest one stage a tick (OpeningStep); the totals now, so a late party adds to them.
                BattleTotals(b, ev);
                b.Opening = 1;
                b.OpeningAgent = me;
                b.OpeningTicks = 0;
                Part("start: teams, totals (the rest in stages)");
                return;
            }
            BeginFieldAI(b, ev);   // (before anyone joins: Enlist puts the enemy's men in their formations from the first)
            Part("start: field AI");
            BeginBattleSystems(b, ev);   // (battle_hud, battle_morale: while every man is still in the reserve, for the side's whole count)
            Part("start: battle systems");
            OpenFight(b, ev, me, true);
        }

        /// <summary>StartPlayerFight's end: the men already there, the deployment, the player in it, the start's line, the first
        /// reinforcement (not with battle_open_spread: its reinforce loop brings the first men), the listeners.</summary>
        private void OpenFight(Battle b, MapEvent ev, Agent me, bool firstReinforce)
        {
            BattleSideEnum mine = ev.PlayerSide;
            if (b.Quest == null) AdoptPresent(b, ev);
            else QuestFightSetup(b, me);
            Part("start: adopt present");
            if (BattleSettings.BattleDeployment) Gameplay.Battle.FieldDeployment.Instance?.FightStarted();   // (it has their men now)
            Part("start: deployment");
            b.PlayerAgent = me;
            if (b.PlayerOrigin != null)
            {
                _playerOriginBefore = me.Origin;
                me.Origin = b.PlayerOrigin;
            }
            PlayerFights++;
            FirstBlowAt = -1f;
            FirstMenBlowAt = -1f;
            FirstMineBlowAt = PlayerFellAt = -1f;
            _escapeFor = 0f;
            _leaveFor = 0f;
            _diagT = 0f; _diagNext = 0f;   // (each fight sampled: its first 32 s)
            Say($"{Names(b, mine.GetOppositeSide())} attack! ({b.Reserve[mine.GetOppositeSide()].Count} men against your {b.Reserve[mine].Count + 1})");
            Log.Info($"battles: player battle {ev.EventType} -- {Names(b, BattleSideEnum.Attacker)} vs {Names(b, BattleSideEnum.Defender)}, " +
                     $"{b.Reserve[BattleSideEnum.Attacker].Count} vs {b.Reserve[BattleSideEnum.Defender].Count}" +
                     (b.Native ? $"; native aftermath, the player's own troop slot {(b.PlayerOrigin != null ? "from the MapEvent" : "NOT supplied")}" : ""));
            Part("start: the start's log line");
            // Mirrored agents of the parties involved join in; then everyone else comes up.
            if (firstReinforce)
            {
                Reinforce(b, PlayerFightMaxPerSide);
                Part("start: first reinforce");
            }
            try { PlayerFightStarted?.Invoke(ev, b.AttackerTeam, b.DefenderTeam); }
            catch (Exception ex) { Log.Info($"battles: a player-fight listener failed: {ex.Message}"); }
            Part("start: player-fight listeners");
        }

        /// <summary>The enemy as an army for this fight, if it qualifies (Gameplay/Battle/FieldTeamAI). The power sums take every
        /// man of both sides, still all in the reserve here. Failing, the fight goes on as fights always did.</summary>
        private void BeginFieldAI(Battle b, MapEvent ev)
        {
            if (!Gameplay.Battle.FieldTeamAI.Wanted(Mission, ev, b.Quest != null)) return;
            Gameplay.Battle.FieldTeamAI ai = null;
            try
            {
                ai = new Gameplay.Battle.FieldTeamAI(Mission, ev, _playerTeam, _enemyTeam);
                foreach (BattleSideEnum side in new[] { BattleSideEnum.Attacker, BattleSideEnum.Defender })
                {
                    Team team = side == BattleSideEnum.Attacker ? b.AttackerTeam : b.DefenderTeam;
                    foreach (var man in b.Reserve[side]) ai.AddPower(team, man.Troop);
                }
                ai.AddPower(_playerTeam, CharacterObject.PlayerCharacter);
                ai.Install();
                b.FieldAI = ai;
            }
            catch (Exception e)
            {
                Log.Info($"battles: the enemy's field AI failed to set up ({e.GetType().Name}: {e.Message}\n{e.StackTrace}) -- they fight as individuals");
                try { ai?.End(); } catch (Exception e2) { Log.Info($"battles: and taking it off threw {e2.GetType().Name}: {e2.Message}"); }
            }
        }

        /// <summary>Every way a player fight ends comes through here, before its men stand down.</summary>
        private void EndFieldAI(Battle b, List<string> timed = null)
        {
            if (b.FieldAI == null) return;
            try { b.FieldAI.End(timed); }
            catch (Exception e) { Log.Info($"battles: taking the enemy's field AI off threw {e.GetType().Name}: {e.Message}\n{e.StackTrace}"); }
            b.FieldAI = null;
        }

        private void FieldAITick(Battle b, float dt)
        {
            Agent me = Mission.MainAgent;
            Vec2 at = me != null && me.IsActive() ? me.Position.AsVec2 : b.CentreSet ? b.Centre.AsVec2 : LivingWorld.MapToScene(b.Event.Position.ToVec2());
            if (!b.FieldAI.Update(dt, b.Up[BattleSideEnum.Attacker] + b.Up[BattleSideEnum.Defender], at, b.Island)) return;
            ReachabilityGuard guard = Mission.GetMissionBehavior<ReachabilityGuard>();
            if (guard == null || guard.HeldCount == 0) return;
            foreach (Fighter f in b.Fighters)
            {
                Agent a = f.Agent;
                if (f.Closing == null && a.IsActive() && a.Formation != null && a.Formation.IsAIControlled && guard.IsHeld(a)) guard.Release(a);
            }
        }

        /// <summary>A reserve man woken, with the field AI on: he stayed out of his formation while parked (a scripted spot beats
        /// formation movement, and a parked man inside one drags its centre and width), and joins it now.</summary>
        private void IntoFormationWoken(Battle b, Fighter f)
        {
            Agent a = f.Agent;
            if (b.FieldAI == null || !a.IsActive()) return;
            if (a.Team == b.FieldAI.Enemy) b.FieldAI.Assign(a, f.Troop);
            else if (Gameplay.Party.PartyPresence.Enabled && a.Team == Mission.PlayerTeam && a != Mission.MainAgent) Gameplay.Party.PartyOrders.Assign(a, f.Troop);
            f.Home = a.Formation;
        }

        /// <summary>The player's fight has started (the MapEvent, the attackers' and defenders' teams): Gameplay/Combat's
        /// ambush rule.</summary>
        public static event Action<MapEvent, Team, Team> PlayerFightStarted;

        /// <summary>The player's battle reports to the campaign the native way (Gameplay: loot, XP, renown, prisoners,
        /// captivity through the encounter menu). False: the older in-place roster edits.</summary>
        public static bool NativeAftermath = true;

        private IAgentOriginBase _playerOriginBefore;

        private void StartShownBattle(MapEvent ev)
        {
            Battle b = NewBattle(ev, false);
            b.AttackerTeam = _neutralA;
            b.DefenderTeam = _neutralB;
            EnsurePanicHandler();
            AdoptPresent(b, ev);
            Log.Info($"battles: showing {ev.EventType} {Names(b, BattleSideEnum.Attacker)} vs {Names(b, BattleSideEnum.Defender)} at " +
                     $"{LivingWorld.MapToScene(ev.Position.ToVec2())}");
            Reinforce(b, ShownBattleMaxPerSide);
        }

        /// <summary>Tops each side up to <paramref name="max"/> standing men from its parties' rosters, spawned at
        /// their party's position (a party engaging the player stands on top of it, so it comes in from 45 m out).</summary>
        private void Reinforce(Battle b, int max)
        {
            long subAt = _partsOn ? Stopwatch.GetTimestamp() : 0L;
            if (b.Island < 0)
            {
                Vec2 c = b.PlayerFight && Mission.MainAgent != null ? Mission.MainAgent.Position.AsVec2 : LivingWorld.MapToScene(b.Event.Position.ToVec2());
                var cf = PathFaceRecord.NullFaceRecord;
                Mission.Scene.GetNavMeshFaceIndex(ref cf, new Vec3(c.x, c.y, Mission.Scene.GetTerrainHeight(c, true) + 0.3f), true);
                if (cf.IsValid())
                {
                    b.Island = cf.FaceIslandIndex;
                    var wp = new WorldPosition(Mission.Scene, new Vec3(c.x, c.y, Mission.Scene.GetTerrainHeight(c, true) + 0.3f));
                    b.CentreSet = wp.GetNavMesh() != UIntPtr.Zero;   // ties the position to its navmesh face (else the walk starts nowhere)
                    b.Centre = wp;
                }
            }
            if (_partsOn) Sub("reinforce: the island look-up", ref subAt);
            Agent me = Mission.MainAgent;
            Vec2 centre = b.PlayerFight && me != null ? me.Position.AsVec2 : LivingWorld.MapToScene(b.Event.Position.ToVec2());
            // Both sides take turns, one man at a time, so neither side's whole army stands before the other's appears.
            var sides = new[] { BattleSideEnum.Attacker, BattleSideEnum.Defender };
            for (int turn = 0; ; turn++)
            {
                BattleSideEnum side = sides[turn & 1];
                BattleSideEnum other = sides[(turn + 1) & 1];
                bool can = b.Reserve[side].Count > 0 && Standing(b, side) < max && b.FightTime >= b.NoGroundUntil[side];
                bool otherCan = b.Reserve[other].Count > 0 && Standing(b, other) < max && b.FightTime >= b.NoGroundUntil[other];
                if (!can && !otherCan)
                {
                    return;
                }
                if (!can)
                {
                    continue;
                }
                // Out of time for this frame, or out of agent slots (a mounted man takes two).
                if (Stopwatch.GetTimestamp() > _spawnUntil || Mission.AllAgents.Count + 2 > AgentCap - CapReserve)
                {
                    return;
                }
                var reserve = b.Reserve[side];
                (PartyBase party, CharacterObject troop, IAgentOriginBase origin) = reserve[reserve.Count - 1];
                reserve.RemoveAt(reserve.Count - 1);
                long t0 = Stopwatch.GetTimestamp();
                Agent a = null;
                bool rear = ToReserve(b, side);
                // A camp raid's men of the player's come in at his side: with camp_waits_for_column only where he cannot see them (behind him, or turned with the
                // side's ranks until a slot is unseen); counted in view and unseen either way (Relay 11-27, CAMP_FIGHT_PLAN condition 2: 55 in the rally load).
                bool campMine = b.PlayerFight && b.Event.IsHideoutBattle && side == b.Event.PlayerSide;
                Gameplay.Party.PartyPresence seer = campMine ? Gameplay.Party.PartyPresence.Instance : null;
                bool unseenOnly = seer != null && BattleSettings.CampWaitsForColumn;
                bool cameInView = false;
                // A slot off the navmesh (water, cliffs, inside walls) is skipped: an agent put there sends the engine
                // on a whole-world nearest-face search.
                // 48 slots that a straight walk from the centre reaches, then (rather than lose the man) 16 on the island.
                for (int tries = 0; tries < 64 && a == null && Stopwatch.GetTimestamp() < _spawnUntil + Stopwatch.Frequency / 50; tries++)
                {
                    Vec2 at = rear ? SpawnPoint(b, party, side, centre, b.RearSlot[side]++, ReserveGap) : SpawnPoint(b, party, side, centre, b.Slot[side]++);
                    var face = PathFaceRecord.NullFaceRecord;
                    Vec3 pos = new Vec3(at.x, at.y, Mission.Scene.GetTerrainHeight(at, true) + 0.3f);
                    Mission.Scene.GetNavMeshFaceIndex(ref face, pos, true);
                    // ...and one on another part of the navmesh (inside a walled town, across water) can never reach
                    // the fight: an AI soldier there searches for a path to its target again and again.
                    if (face.IsValid() && (b.Island < 0 || face.FaceIslandIndex == b.Island) && (tries >= 48 || OpenLine(b, pos)) && (!unseenOnly || seer.Hidden(pos)))
                    {
                        cameInView = seer != null && !seer.Hidden(pos);
                        a = Spawn(troop, party, pos, centre - at, origin);
                        if (a == null) break;
                    }
                }
                long took = Stopwatch.GetTimestamp() - t0;
                _spawnTicks += took;
                _spawnWorst = Math.Max(_spawnWorst, took);
                if (_partsOn) Sub("reinforce: spawn (slots, the engine's spawn)", ref subAt);
                if (a == null)
                {
                    _noSlot++;
                    reserve.Add((party, troop, origin));   // tried again later rather than lost
                    // A side whose block keeps landing in the sea or on cliffs (a battle at a port) turns 90 degrees
                    // about the battle centre and starts its ranks again.
                    if (++b.Misses[side] >= 3)
                    {
                        b.Misses[side] = 0;
                        b.Turn[side] = (b.Turn[side] + 1) % 4;
                        b.Slot[side] = b.RearSlot[side] = 0;
                        // Round the whole circle with no ground (a hideout's ledge, a port's quay): the side waits 10 s before
                        // trying again. It retried every frame and logged each turn -- 486,412 lines in one hideout fight
                        // (combined run 2026-10-20 08:44-08:52).
                        if (b.Turn[side] == 0 && ++b.Circles[side] > 0)
                        {
                            b.NoGroundUntil[side] = b.FightTime + 10f;
                            if (b.Circles[side] <= 3 || b.Circles[side] % 30 == 0)
                                Log.Info($"battles: {side} found no ground for its ranks in any direction ({b.Circles[side]}x, {b.Reserve[side].Count} waiting) -- tried again in 10 s");
                        }
                        else if (b.Circles[side] == 0) Log.Info($"battles: {side} found no ground for its ranks; turning them {b.Turn[side] * 90} degrees");
                    }
                    if (Stopwatch.GetTimestamp() > _spawnUntil) return;
                }
                else
                {
                    b.Misses[side] = 0;
                }
                if (a != null)
                {
                    _spawned++;
                    if (campMine && seer != null) { if (cameInView) CampReservesInView++; else CampReservesUnseen++; }
                    Fighter f = Enlist(b, a, party, troop, side, rear);
                    if (rear)
                    {
                        f.Waiting = true;
                        b.WaitingCount[side]++;
                        Hold(a, true);
                    }
                }
                if (_partsOn) subAt = Stopwatch.GetTimestamp();   // (Enlist timed itself)
            }
        }

        private long _spawnUntil, _spawnTicks, _spawnWorst;
        private int _spawned, _noSlot, _noSlotLogged;
        private float _spawnLogAt;

        /// <summary>While men are coming up: spawns per 2 s, the time they took and the slowest single spawn.</summary>
        private void ReportSpawning()
        {
            if (_t < _spawnLogAt || _spawned == 0 && _noSlot == _noSlotLogged)
            {
                return;
            }
            double f = 1000.0 / Stopwatch.Frequency;
            Log.Info($"battles: spawned {_spawned} ({_spawnTicks * f:F0} ms spawning, slowest {_spawnWorst * f:F1} ms); " +
                     $"{Mission.AllAgents.Count} agents of {AgentCap}; {_noSlot} found no reachable slot so far; standing+reserve " + string.Join("; ", _battles.Values.Select(b =>
                         $"{Standing(b, BattleSideEnum.Attacker)}+{b.Reserve[BattleSideEnum.Attacker].Count} vs {Standing(b, BattleSideEnum.Defender)}+{b.Reserve[BattleSideEnum.Defender].Count}")));
            _spawned = 0;
            _noSlotLogged = _noSlot;
            _spawnTicks = _spawnWorst = 0;
            _spawnLogAt = _t + 2f;
        }

        private static int _agentCap;

        /// <summary>The engine's agent cap (MBAPI.IMBAgent.GetMaximumNumberOfAgents: 2040, or NativePatcher's agent_cap).</summary>
        private static int AgentCap
        {
            get
            {
                if (_agentCap > 0) return _agentCap;
                try
                {
                    var bf = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                    Type api = typeof(Mission).Assembly.GetType("TaleWorlds.MountAndBlade.MBAPI");
                    object agentApi = api?.GetField("IMBAgent", bf)?.GetValue(null) ?? api?.GetProperty("IMBAgent", bf)?.GetValue(null);
                    _agentCap = agentApi == null ? 2040 : (int)agentApi.GetType().GetMethod("GetMaximumNumberOfAgents").Invoke(agentApi, null);
                }
                catch (Exception)
                {
                    _agentCap = 2040;
                }
                return _agentCap;
            }
        }

        /// <summary>Slot i of the side's block of ranks, behind its front line (the side's party direction from the
        /// centre). Slots wrap after the whole army's block, so reinforcements fill the back ranks again.</summary>
        /// <summary>Whether a straight walk over the navmesh from the battle centre gets to p: the navmesh inside a
        /// town is the same island as outside (joined through the gate), but the gate faces are switched off while it is
        /// shut -- soldiers put in there spent the late battle searching the whole navmesh for a way out.</summary>
        private bool OpenLine(Battle b, Vec3 p)
        {
            if (!b.CentreSet) return true;
            WorldPosition from = b.Centre;
            Vec3 end = Mission.Scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref from, p.AsVec2);
            return (end.AsVec2 - p.AsVec2).LengthSquared < 4f;
        }

        private Vec2 SpawnPoint(Battle b, PartyBase party, BattleSideEnum side, Vec2 centre, int i, float back = 0f)
        {
            if (b.Quest != null && b.Quest.Placement != QuestPlacement.Field && b.CentreSet) return QuestSpawnPoint(b, side, i);
            // (A window laid the lines: behind his own, unless that ground has already failed this side.)
            if (BattleSettings.BattleDeployment && b.PlayerFight && b.Quest == null && b.Turn[side] == 0 &&
                Gameplay.Battle.FieldDeployment.Instance?.TryLine(side == b.Event.PlayerSide, i, b.Columns[side], back, out Vec2 behind) == true) return behind;
            Vec2 at = party.IsMobile ? LivingWorld.MapToScene(party.MobileParty.Position.ToVec2()) : centre;
            bool mine = b.PlayerFight && side == b.Event.PlayerSide;
            // A raid's defenders stand among their own houses (VC2: the village's spots), the raiders come from outside.
            if (!mine && side == BattleSideEnum.Defender && b.Event.IsRaid && back == 0f && Gameplay.Raids.RaidPresence.DefenderSpot(b.Event, i, out Vec2 spot)) return spot;
            // A raided camp's men stand in their camp, and the raiders, once their ranks found no ground, come up its approach
            // (Gameplay/Hideouts): 45 m out from the player at a camp on a sea cliff is water or rock face -- hideout_seaside_11's
            // 7 + 11 reserve men never stood, the raid ended with no winner (questlines, run 20261108_135952).
            if (b.PlayerFight && b.Event.IsHideoutBattle && (!mine || b.Circles[side] > 0) &&
                Gameplay.Hideouts.HideoutPresence.RaidSpot(b.Event, side == BattleSideEnum.Defender, i, b.Columns[side], out Vec2 campSpot)) return campSpot;
            Vec2 from = (at - centre).LengthSquared > 1f ? (at - centre).Normalized() : new Vec2(side == BattleSideEnum.Attacker ? 1f : -1f, 0f);
            int cols = b.Columns[side];
            float dist = (mine ? 8f : b.PlayerFight ? 45f + Math.Min(100f, cols) : 25f) + back;
            if (mine && Mission.MainAgent != null) from = -Mission.MainAgent.LookDirection.AsVec2.Normalized();
            for (int t = 0; t < b.Turn[side]; t++) from = new Vec2(-from.y, from.x);
            Vec2 side90 = new Vec2(-from.y, from.x);
            int ranks = Math.Max(1, (Math.Min(PlayerFightMaxPerSide, 1 + b.Reserve[side].Count + Standing(b, side)) + cols - 1) / cols) + 6;
            i %= cols * ranks;
            return centre + from * (dist + (i / cols) * 2.2f) + side90 * ((i % cols) - (cols - 1) * 0.5f) * 1.7f;
        }

        private Agent Spawn(CharacterObject c, PartyBase party, Vec3 pos, Vec2 facing, IAgentOriginBase origin = null)
        {
            try
            {
                Vec2 dir = facing.LengthSquared > 0.01f ? facing.Normalized() : new Vec2(0f, 1f);
                var data = new AgentBuildData(c).TroopOrigin(origin ?? new SimpleAgentOrigin(c, -1, party.Banner, default))
                    .InitialPosition(in pos).InitialDirection(in dir).Controller(AgentControllerType.AI);
                global::CalradiaWorldEngine.Gameplay.Party.Livery.Dress(data, party);   // troop_livery (R-102): the banner on shields, the side's colours
                return Mission.SpawnAgent(data);
            }
            catch (Exception ex)
            {
                Log.Info($"battles: spawn of {c.Name} failed: {ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }

        /// <summary>HumanAIComponents given to fighters as they joined a fight.</summary>
        public static int AIComponentsAdded;

        private Fighter Enlist(Battle b, Agent a, PartyBase party, CharacterObject troop, BattleSideEnum side, bool parked = false)
        {
            long subAt = _partsOn ? Stopwatch.GetTimestamp() : 0L;
            Mission.GetMissionBehavior<ReachabilityGuard>()?.Release(a);
            a.SetTeam(side == BattleSideEnum.Attacker ? b.AttackerTeam : b.DefenderTeam, true);
            a.SetWatchState(Agent.WatchState.Alarmed);
            a.SetAutomaticTargetSelection(true);
            if (a.MountAgent != null) a.MountAgent.SetTeam(a.Team, true);
            if (_partsOn) Sub("enlist: team, watch, targets", ref subAt);
            // Native battles give every AI human a HumanAIComponent (AgentHumanAILogic.OnAgentCreated): item pick-ups
            // (shields, a spare after a disarm, ammunition), usable objects, formation movement. The open world doesn't run
            // that logic, so a fighter gets it as he joins a fight (battle_settings fighter_ai_component, on).
            if (BattleSettings.FighterAIComponent && a.IsHuman && a.IsAIControlled && a.HumanAIComponent == null)
            {
                a.AddComponent(new HumanAIComponent(a));
                AIComponentsAdded++;
            }
            if (_partsOn) Sub("enlist: AI component", ref subAt);
            // A reserve man under the field AI joins his formation when woken (IntoFormationWoken).
            bool outOfFormation = parked && b.FieldAI != null;
            // The enemy, in this fight: in their class's formations, under their general (Gameplay/Battle/FieldTeamAI).
            if (b.FieldAI != null && a.Team == b.FieldAI.Enemy && !outOfFormation) b.FieldAI.Assign(a, troop);
            if (_partsOn) Sub("enlist: field AI's formation", ref subAt);
            // The player's side fights in the player's formations, under their orders (Gameplay/Party/PartyOrders).
            if (!outOfFormation && Gameplay.Party.PartyPresence.Enabled && b.PlayerFight && a.Team == Mission.PlayerTeam && a != Mission.MainAgent)
            {
                int limit = BattleSettings.FightFormationLimit;
                if (limit < 0 || b.InFormation < limit)
                {
                    Gameplay.Party.PartyOrders.Assign(a, troop);
                    b.InFormation++;
                }
                else if (a.Formation != null) a.Formation = null;   // (a walker adopted from the column)
            }
            if (_partsOn) Sub("enlist: party orders", ref subAt);
            var f = new Fighter { Agent = a, Party = party, Troop = troop, Side = side, Home = b.FieldAI != null || BattleSettings.BattleMorale ? a.Formation : null };
            b.Fighters.Add(f);
            b.Up[side]++;
            _byAgent[a] = (b, f);
            if (_partsOn) { Sub("enlist: the rest", ref subAt); _subMen++; }
            return f;
        }

        public override void OnAgentRemoved(Agent affected, Agent affector, AgentState state, KillingBlow blow)
        {
            Battle pb = _battles.Values.FirstOrDefault(x => x.PlayerFight);
            if (pb != null && (affected == pb.PlayerAgent || Gameplay.WorkerMarshal.IsMain(affected)))
            {
                _playerDown = true;
                ReportPlayerFall(pb);
            }
            if (!_byAgent.TryGetValue(affected, out var bf))
            {
                return;
            }
            _byAgent.Remove(affected);
            Battle b = bf.Battle;
            Fighter f = bf.Fighter;
            b.Up[f.Side]--;
            if (f.Waiting) b.WaitingCount[f.Side]--;
            b.FieldAI?.OnFallen(f.Home, f.Troop);
            FallNoted(b, f, affected, affector, state, blow);   // (battle_hud, battle_morale: the main thread, the agent a frame gone)
            bool killed = state == AgentState.Killed;
            if (state == AgentState.Routed && b.Native)
            {
                try { affected.Origin?.SetRouted(true); } catch (Exception) { }   // ran from the field, as a native battle counts it
                b.Fled++;
                return;
            }
            if (state != AgentState.Killed && state != AgentState.Unconscious)
            {
                return;   // fled the field (routed, faded out): still in his party, unhurt
            }
            if (killed) b.Killed++; else b.Wounded++;
            if (b.Native)
            {
                // The MapEvent's records (its rosters change at once; loot, prisoners and XP come from them).
                if (BattleSettings.BattleStaleOriginGuard && Gameplay.Battle.StaleOriginGuard.Stale(affected.Origin))
                {
                    // battle_stale_origin_guard: his troop already left the event (finalized before this fight's next update unbound
                    // its men: O5 run 20261116_060815). Nothing to report it to; a plain origin, as a stand-down gives.
                    int n = ++Gameplay.Battle.StaleOriginGuard.Unreported;
                    if (n <= 5) Log.Info($"battles: {f.Troop.Name} fell after his troop left the map event (finalized {b.Event.IsFinalized}) -- not reported to it, a plain origin (battle_stale_origin_guard, #{n})");
                    try { if (f.Troop.IsHero && f.Troop.HeroObject != null) f.Troop.HeroObject.HitPoints = 1; } catch (Exception) { }   // down, as below
                    Unbind(f);
                    return;
                }
                try
                {
                    if (f.Troop.IsHero && f.Troop.HeroObject != null) f.Troop.HeroObject.HitPoints = 1;   // down, as a native mission leaves a fallen hero
                    if (killed) affected.Origin?.SetKilled();
                    else affected.Origin?.SetWounded();
                }
                catch (Exception ex)
                {
                    Log.Info($"battles: reporting {f.Troop.Name}'s fall failed: {ex.Message}");
                }
                return;
            }
            if (!b.PlayerFight || !f.Party.IsActive)
            {
                return;
            }
            // The player's battle is decided here: the fallen come off their party's roster.
            try
            {
                if (f.Troop.IsHero)
                {
                    f.Troop.HeroObject.HitPoints = Math.Min(f.Troop.HeroObject.HitPoints, 1);
                }
                else if (killed)
                {
                    f.Party.MemberRoster.AddToCounts(f.Troop, -1);
                }
                else
                {
                    f.Party.MemberRoster.AddToCounts(f.Troop, 0, false, 1);
                }
            }
            catch (Exception ex)
            {
                Log.Info($"battles: roster update for {f.Troop.Name} failed: {ex.Message}");
            }
        }

        private bool _playerDown;

        /// <summary>The player's own fall, as a native battle reports it (wounded: the hero is not killed in the field),
        /// and the hero's health with it, as a native mission hands it back -- the encounter decides from it whether the
        /// player's side has lost. Once per battle.</summary>
        private static void ReportPlayerFall(Battle b)
        {
            if (!b.Native || b.PlayerFallReported) return;
            b.PlayerFallReported = true;
            if (b.PlayerFight && PlayerFellAt < 0f) PlayerFellAt = b.FightTime;   // (tests: camp_waits_for_column's words)
            HudPlayerFell(b);
            try { b.PlayerOrigin?.SetWounded(); } catch (Exception ex) { Log.Info($"battles: reporting the player's fall failed: {ex.Message}"); }
            Hero.MainHero.HitPoints = 1;
        }

        /// <summary>The player's battle (native aftermath): every hit scores for the hitter, as BattleAgentLogic does in a
        /// native battle mission -- skill XP for the hero and companions, troop XP toward upgrades.</summary>
        public override void OnAgentHit(Agent affectedAgent, Agent affectorAgent, in MissionWeapon attackerWeapon, in Blow blow, in AttackCollisionData attackCollisionData)
        {
            if (affectorAgent == null || affectedAgent.Character == null || affectorAgent.Character == null || affectedAgent.State != AgentState.Active) return;
            // A quest's talk first (Rival Gang): the player striking one of them starts the fight (native OnAgentHit).
            if (affectorAgent == Mission.MainAgent && _byAgent.TryGetValue(affectedAgent, out var held) && held.Battle.Held) ReleaseHeld(false);
            NoteBlowOnPlayer(affectedAgent, affectorAgent);
            // Only a hit between the two sides of one battle: the one hit is a fighter of a native battle, and the hitter a
            // fighter of the same battle or the player in it (not townsfolk, escorts or passers-by hit during a fight).
            if (!_byAgent.TryGetValue(affectedAgent, out var bf))
            {
                // (tests, world_civilians_team's proof: a man outside every fight hit by the player's fight -- counted by who struck, either arm)
                if (affectedAgent.IsHuman && affectorAgent.IsHuman)
                {
                    bool byPlayer = affectorAgent == Mission.MainAgent;
                    if (byPlayer || (_byAgent.TryGetValue(affectorAgent, out var hf) && hf.Battle.PlayerFight))
                        Gameplay.Battle.CiviliansTeam.NoteOutsiderHit(byPlayer ? 0 : affectorAgent.Team == Mission.PlayerTeam ? 1 : 2, Gameplay.Battle.CiviliansTeam.Is(affectedAgent.Team));
                }
                return;
            }
            bool hitterIn = _byAgent.TryGetValue(affectorAgent, out var af) ? af.Battle == bf.Battle : affectorAgent == Mission.MainAgent && bf.Battle.PlayerFight;
            if (!hitterIn) return;
            bf.Battle.LastHit = bf.Battle.FightTime;   // the fight is going (KeepFightGoing's stall rule)
            if (affectorAgent != Mission.MainAgent)
            {
                bf.Battle.LastMenHit = bf.Battle.FightTime;   // (between the fight's men: fight_stall_men_clock's close-in)
                if (bf.Battle.PlayerFight)
                {
                    MenBlows++;
                    if (FirstMenBlowAt < 0f) FirstMenBlowAt = bf.Battle.FightTime;
                    // (camp_waits_for_column's words: the first blow of the player's men on the other side)
                    if (FirstMineBlowAt < 0f && af.Fighter != null && bf.Fighter != null && af.Fighter.Side == bf.Battle.Event.PlayerSide && bf.Fighter.Side != af.Fighter.Side) FirstMineBlowAt = bf.Battle.FightTime;
                }
            }
            bf.Battle.AnyHit = true;
            if (bf.Battle.PlayerFight && FirstBlowAt < 0f) FirstBlowAt = bf.Battle.FightTime;
            if (!bf.Battle.Native) return;
            if (!(affectorAgent.Origin is TaleWorlds.CampaignSystem.AgentOrigins.PartyGroupAgentOrigin)) return;
            if (!Gameplay.Battle.BattleViewGate.ScoreHitAllowed) return;   // big-battle A/B (battle_view_gate)
            long scoreStart = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                bool fatal = affectedAgent.Health - blow.InflictedDamage < 1f;
                bool teamKill = affectedAgent.Team != null && affectorAgent.Team != null && affectedAgent.Team.Side == affectorAgent.Team.Side;
                affectorAgent.Origin.OnScoreHit(affectedAgent.Character, affectorAgent.Formation?.Captain?.Character, blow.InflictedDamage, fatal, teamKill, attackerWeapon.CurrentUsageItem);
            }
            catch (Exception ex)
            {
                Log.Info($"battles: scoring a hit failed: {ex.Message}");
            }
            finally
            {
                Gameplay.Battle.BattleViewGate.ScoreHitTimed(scoreStart);
            }
        }

        /// <summary>Diagnostics (turn 3c): adopted walkers and fresh battle spawns side by side, every 5 s for the first 30 s
        /// of the player's fight -- what differs between men who fight and men who don't.</summary>
        private float _diagT, _diagNext;

        private void Diagnose(Battle b, float dt)
        {
            _diagT += dt;
            if (_diagT > 32f || _diagT < _diagNext) return;
            _diagNext = _diagT + 5f;
            ReachabilityGuard guard = Mission.GetMissionBehavior<ReachabilityGuard>();
            foreach (BattleSideEnum side in new[] { BattleSideEnum.Attacker, BattleSideEnum.Defender })
            {
                var mine = b.Fighters.Where(f => f.Side == side && f.Agent.IsActive()).ToList();
                var picks = mine.Where(f => f.Adopted).Take(4).Concat(mine.Where(f => !f.Adopted).Take(4)).ToList();
                foreach (Fighter f in picks)
                {
                    Agent a = f.Agent;
                    float enemy = b.Fighters.Where(o => o.Side != side && o.Agent.IsActive()).Select(o => (o.Agent.Position.AsVec2 - a.Position.AsVec2).Length).DefaultIfEmpty(-1f).Min();
                    Vec2 tp = a.GetTargetPosition();
                    string comps;
                    try { comps = string.Join(",", a.Components.Select(c => c.GetType().Name)); } catch (Exception) { comps = "?"; }
                    Log.Info($"battles diag t={_diagT:F0}: #{a.Index} {(f.Adopted ? "ADOPTED" : "spawned")} {side} {f.Troop?.StringId}: team {a.Team?.Side} (player team {a.Team == Mission.PlayerTeam}), " +
                             $"formation {a.Formation?.FormationIndex.ToString() ?? "none"}, ctrl {a.Controller}, ai {a.IsAIControlled}, watch {a.CurrentWatchState}, flags {a.AIStateFlags}, " +
                             $"lock {a.MovementLockedState}, held {guard?.IsHeld(a)}, target agent {a.GetTargetAgent()?.Index.ToString() ?? "none"}, " +
                             $"target pos {(tp.IsValid ? (tp - a.Position.AsVec2).Length.ToString("F0") : "none")} m, nearest enemy {enemy:F0} m, speed {a.Velocity.Length:F1}, " +
                             $"speed limit {a.GetMaximumSpeedLimit():F1}, morale {a.GetMorale():F0}, human ai {a.HumanAIComponent != null}, mount {a.HasMount}, " +
                             $"origin {a.Origin?.GetType().Name}, components {comps}");
                }
            }
        }

        private void UpdatePlayerFight(Battle b, float dt)
        {
            if (b.PanelHow != null) { EndPanelTick(b); return; }   // (battle_hud: over, its results on the screen)
            // battle_diag (default 0, G3 11-11): the "battles diag" dump of a fight's first 30 s, now only when asked for (it ran in
            // every player battle). Its pair (20261111_212012 on / _213054 off, 2 x 1000): 124 lines and 0, OpenWorldBattles' worst in the
            // 10 s it ran 20 ms and 22 ms -- the dump cost no frame of note (r1's 91.5 ms frame beside it was not the dump).
            if (BattleSettings.BattleDiag)
            {
                try { Diagnose(b, dt); } catch (Exception e) { Log.Info($"battles diag failed: {e.Message}"); }
            }
            if (b.Native) HoldSimulation(b.Event, true);   // (kept held: nothing else may reschedule it mid-fight)
            BattleSideEnum mine = b.Event.PlayerSide, theirs = mine.GetOppositeSide();
            if (b.Event.IsFinalized || mine == BattleSideEnum.None)
            {
                EndPlayerFight(b, "the campaign ended it");
                return;
            }
            Recount(b);
            Part("update: hold, recount");
            if (b.Stood) return;   // the rest stand while a duel or a talk inside the fight goes on: its owner ends it
            Reinforce(b, PlayerFightMaxPerSide);
            Part("update: reinforce");
            if (BattleSettings.BattleStallWatch) StallWatch(b);   // (log only: a fight or a reserve that has stood still 30 s says so, with where each side is)
            if (b.FieldAI != null) FieldAITick(b, dt);
            Part("update: field AI");
            if (BattleSettings.BattleCaptains) CaptainsTick(b, dt);
            if (b.Quest != null && b.Held)
            {
                QuestTalkTick(b, dt);
                return;
            }
            UpdateFront(b);
            Part("update: captains, front");
            Agent me = Mission.MainAgent;
            if (b.Quest != null && b.Betrayed)
            {
                // The gangs swapped teams: count by team, not by MapEvent side (native counts after its own team switch).
                bool foes = b.Fighters.Any(f => f.Agent.IsActive() && f.Agent.Team == _enemyTeam);
                bool friends = (me != null && me.IsActive() && !_playerDown) || b.Fighters.Any(f => f.Agent.IsActive() && f.Agent.Team == _playerTeam);
                if (!foes) { EndPlayerFight(b, "victory", mine); return; }
                if (!friends) { EndPlayerFight(b, "defeat", theirs); return; }
                return;
            }
            CheckStragglers(b, mine, theirs);
            if ((b.Quest == null || b.Quest.Placement == QuestPlacement.SallyOut) && KeepFightGoing(b, mine, theirs, dt)) return;
            bool enemiesLeft = Standing(b, theirs) > 0 || b.Reserve[theirs].Count > 0;
            if (b.Event.IsFinalized)
            {
                EndPlayerFight(b, "the campaign ended it");
                return;
            }
            if (!enemiesLeft)
            {
                EndPlayerFight(b, "victory", mine);
                return;
            }
            // The player knocked down is not the battle lost: as in a native battle their men fight on, and the side
            // loses only when nobody of it is left standing or waiting to come up.
            bool playerUp = !_playerDown && me != null && me.IsActive();
            bool friendsLeft = Standing(b, mine) > 0 || b.Reserve[mine].Count > 0;
            if (!playerUp && !friendsLeft)
            {
                EndPlayerFight(b, "defeat", theirs);
                return;
            }
            if (!playerUp)
            {
                _escapeFor = 0f;
                _leaveFor = 0f;
                return;
            }
            // Escaped: nobody of the player's side near an enemy (the player away while their men fight on is not it).
            var enemyAt = b.Fighters.Where(f => f.Side == theirs && f.Agent.IsActive()).Select(f => f.Agent.Position.AsVec2).ToList();
            float nearest = enemyAt.Select(e => (e - me.Position.AsVec2).Length).DefaultIfEmpty(0f).Min();
            bool contact = nearest <= EscapeDistance || b.Fighters.Any(f => f.Side == mine && f.Agent.IsActive() &&
                enemyAt.Any(e => (e - f.Agent.Position.AsVec2).LengthSquared < EscapeDistance * EscapeDistance));
            // (Their last men running away is them fleeing, not the player escaping: CheckStragglers ends that one.)
            bool theyRun = b.Reserve[theirs].Count == 0 && b.Fighters.Where(f => f.Side == theirs && f.Agent.IsActive()).All(f => f.Agent.IsRunningAway);
            // (A side KeepFightGoing routed has fled, though some of it find their nerve far off: integration run 2026-10-18,
            // routed militia 160 m out ended a won fight as the player "escaped".)
            if (b.Routed.Contains(theirs) && b.Reserve[theirs].Count == 0) theyRun = true;
            _escapeFor = contact || theyRun || (b.Quest != null && b.Quest.Placement != QuestPlacement.Field) ? 0f : _escapeFor + dt;
            if (_escapeFor > EscapeSeconds)
            {
                EndPlayerFight(b, "escaped");
                return;
            }
            // Got away leaving men behind (native's "Try to get away"): the player clear of every enemy while their men
            // still fight. Native's rule may refuse (too few men): then the fight goes on, asked again a minute later.
            bool menHeld = nearest > EscapeDistance && b.Fighters.Any(f => f.Side == mine && f.Agent.IsActive() && f.Agent != me &&
                enemyAt.Any(e => (e - f.Agent.Position.AsVec2).LengthSquared < EscapeDistance * EscapeDistance));
            _leaveFor = b.Native && b.Quest == null && menHeld && !theyRun ? _leaveFor + dt : Math.Min(_leaveFor, 0f);
            if (_leaveFor > Gameplay.Battle.LeaveBehind.Seconds)
            {
                if (Gameplay.Battle.LeaveBehind.Try(b.Event, out string why)) EndPlayerFight(b, "got away");
                else
                {
                    Log.Info($"battles: the player rode clear of the fight, their men left fighting -- no getting away ({why})");
                    _leaveFor = -60f;
                }
            }
        }

        private const float EngageRange = 150f, IdleBeforeEngage = 6f, CloseEnough = 12f, StallSeconds = 40f, RoutAfter = 20f, RoutRatio = 4f;
        private const int EngagePerUpdate = 80;

        /// <summary>
        /// The player's fight always resolves (2026-10-18: 8 enemies stood spread over 73 m and nobody engaged):
        /// <list type="bullet">
        /// <item><b>Engage:</b> a fighter with no target for 6 s, not running, with an enemy within 150 m, is walked to the
        /// nearest enemy; within 12 m he is given that man as his target (both sides; on the player's side only men
        /// whose formation is charging -- the player's own hold or follow orders stand).</item>
        /// <item><b>Rout:</b> after 20 s, a side outnumbered four to one, with nobody left to come up, breaks: its men
        /// lose their nerve and run, and the straggler rule ends them as fled. The player is never made to run.</item>
        /// <item><b>Stall:</b> no hit between the sides for 40 s with both still standing: first everyone idle is walked
        /// to the nearest enemy, wherever he is; 40 s more without a hit, the weaker side leaves the field as native's
        /// "they flee" -- the enemy routed (a victory), or the player's side breaking off (escaped).</item>
        /// </list>
        /// True when it ended the fight.
        /// </summary>
        private bool KeepFightGoing(Battle b, BattleSideEnum mine, BattleSideEnum theirs, float dt)
        {
            b.FightTime += dt;
            if (b.LastHit < 0f) b.LastHit = b.FightTime;
            if (b.LastMenHit < 0f) b.LastMenHit = b.FightTime;
            Agent me = Mission.MainAgent;
            bool playerUp = !_playerDown && me != null && me.IsActive();
            // Formations walk up in order and may wait on each other: 40 s without a blow is no stall for them (armies start up
            // to 145 m apart, and an advance is at a walk). Without the field AI, as it always was.
            float stallSeconds = b.FieldAI != null ? BattleSettings.EnemyFormationsStallSeconds : StallSeconds;
            var sides = new Dictionary<BattleSideEnum, List<Fighter>>
            {
                [mine] = b.Fighters.Where(f => f.Side == mine && f.Agent.IsActive()).ToList(),
                [theirs] = b.Fighters.Where(f => f.Side == theirs && f.Agent.IsActive()).ToList(),
            };
            if (sides[theirs].Count == 0 || sides[mine].Count + (playerUp ? 1 : 0) == 0) return false;

            // Engage.
            int budget = EngagePerUpdate;
            // The field AI's men go by their formation's orders (a scripted walk would beat them); the stall below stays as
            // the late backstop for them. (Not when the player stands alone: FieldTeamAI.PlayerAlone.)
            bool formationsCommand = b.FieldAI != null && !b.FieldAI.PlayerAlone;
            bool closeIn = BattleSettings.FightCloseIn;
            foreach (BattleSideEnum side in new[] { mine, theirs })
            {
                List<Agent> foes = sides[side.GetOppositeSide()].Where(f => !f.Waiting).Select(f => f.Agent).ToList();
                if (side == theirs && playerUp) foes.Add(me);
                if (foes.Count == 0) continue;
                foreach (Fighter f in sides[side])
                {
                    Agent a = f.Agent;
                    if (f.Waiting || a.IsRunningAway || a == me) { f.Idle = 0f; continue; }
                    if (HeldAtPost(a)) { f.Closing = null; f.Idle = 0f; continue; }   // (hideout_posts_roll: his post's own walk; no close-in over it)
                    if (side == mine && a.Formation != null && a.Formation.GetReadonlyMovementOrderReference().OrderEnum != MovementOrder.MovementOrderEnum.Charge) { f.Idle = 0f; continue; }
                    if (closeIn)
                    {
                        CloseStep(b, f, foes, dt, ref budget, !(formationsCommand && a.Formation != null));
                        continue;
                    }
                    if (f.Closing != null)
                    {
                        if (!f.Closing.IsActive()) { a.DisableScriptedMovement(); f.Closing = null; continue; }
                        if ((f.Closing.Position - a.Position).Length <= CloseEnough || a.GetTargetAgent() != null)
                        {
                            a.DisableScriptedMovement();
                            if (a.GetTargetAgent() == null) a.SetTargetAgent(f.Closing);
                            a.SetAutomaticTargetSelection(true);
                            f.Closing = null;
                            b.Engaged++;
                            KeepEngaged++;
                        }
                        continue;
                    }
                    if (formationsCommand && a.Formation != null) { f.Idle = 0f; continue; }
                    f.Idle = a.GetTargetAgent() == null ? f.Idle + dt : 0f;
                    if (f.Idle < IdleBeforeEngage || budget <= 0) continue;
                    budget--;
                    Agent near = Nearest(a, foes, out float d);
                    if (near == null || d > EngageRange) continue;
                    CloseIn(f, near);
                }
            }

            // Rout.
            // (battle_morale decides routs itself -- outnumbered and bled is one of its break rules. The 4:1 rule is the stand-in
            // for when it is off; with both, the 4:1 fired first under live's switches and morale never broke a side:
            // fieldmorale at Sargot, run 20261106_143106.)
            if (!BattleSettings.BattleMorale && b.FightTime > RoutAfter && (b.AnyHit || b.StallClosed))   // (not before the lines have met)
            {
                foreach (BattleSideEnum side in new[] { mine, theirs })
                {
                    if (b.Routed.Contains(side)) continue;
                    int count = sides[side].Count + b.Reserve[side].Count + (side == mine && playerUp ? 1 : 0);
                    int other = sides[side.GetOppositeSide()].Count + b.Reserve[side.GetOppositeSide()].Count + (side != mine && playerUp ? 1 : 0);
                    if (count == 0 || count * RoutRatio > other || b.Reserve[side].Count > 0) continue;
                    b.Routed.Add(side);
                    int broke = 0;
                    foreach (Fighter f in sides[side])
                    {
                        if (f.Agent == me || !f.Agent.IsAIControlled) continue;
                        if (f.Closing != null) { f.Agent.DisableScriptedMovement(); f.Closing = null; }
                        f.Agent.ChangeMorale(-100f);
                        broke++;
                    }
                    KeepRouts++;
                    Log.Info($"battles: {Names(b, side)} outnumbered {other} to {count} -- {broke} break and run");
                    Say(side == theirs ? $"{Names(b, side)} break and run!" : "Your men break and run!");
                }
            }

            if (BattleSettings.BattleMorale && b.FightTime > RoutAfter && b.AnyHit) ArmyBreaks(b, mine, theirs, sides);

            // Stall (Logic/StallRule). fight_stall_men_clock: the close-in reads blows between the fight's men only, so blows on the player do not
            // hold it off while his men never reach the enemy (vc8 20261126_205141); the end below still reads every blow, his too.
            bool menClock = BattleSettings.FightStallMenClock;
            Gameplay.Logic.StallRule.Step step = Gameplay.Logic.StallRule.Next(menClock, b.FightTime, b.LastMenHit, b.LastHit, b.StallClosed, stallSeconds);
            if (step == Gameplay.Logic.StallRule.Step.None) return false;
            if (step == Gameplay.Logic.StallRule.Step.CloseIn)
            {
                bool struck = Gameplay.Logic.StallRule.HeldOffByBlowsOnPlayer(b.FightTime, b.LastMenHit, b.LastHit, stallSeconds);
                float struckAgo = b.FightTime - b.LastHit;
                b.StallClosed = true;
                b.LastHit = b.FightTime;
                b.LastMenHit = b.FightTime;
                int walked = 0, probes = 0, atWork = 0;
                foreach (BattleSideEnum side in new[] { mine, theirs })
                {
                    List<Agent> foes = sides[side.GetOppositeSide()].Select(f => f.Agent).ToList();
                    if (side == theirs && playerUp) foes.Add(me);
                    foreach (Fighter f in sides[side])
                    {
                        if (f.Agent == me || f.Agent.IsRunningAway || f.Closing != null || HeldAtPost(f.Agent)) continue;
                        if (f.Waiting) { Hold(f.Agent, false); f.Waiting = false; b.WaitingCount[side]--; IntoFormationWoken(b, f); }
                        Agent near = Nearest(f.Agent, foes, out float nd);
                        if (near == null) continue;
                        if (menClock && nd <= ReachOf(f.Agent)) { atWork++; continue; }   // (at his work already: the men striking the player)
                        // (with the switch, the first three men walked are probed wherever they stand: is there a way to the enemy at all)
                        if (probes < 6 && (nd < 40f || (menClock && probes < 3))) { StallProbe(f.Agent, near); probes++; }
                        CloseIn(f, near);
                        walked++;
                    }
                }
                b.Closed++;
                KeepCloseIns++;
                Log.Info(struck
                    ? $"battles: no blow between the men for {stallSeconds:F0} s, the player struck {struckAgo:F0} s ago ({sides[mine].Count} vs {sides[theirs].Count} standing) -- " +
                      $"{walked} men walked to the nearest enemy, {atWork} already at him (fight_stall_men_clock)"
                    : $"battles: no blow struck for {stallSeconds:F0} s ({sides[mine].Count} vs {sides[theirs].Count} standing) -- {walked} men walked to the nearest enemy");
                _diagT = 0f; _diagNext = 0f;   // (sampled again: why no blow lands)
                return false;
            }
            int ours = sides[mine].Count + b.Reserve[mine].Count + (playerUp ? 1 : 0), theirsLeft = sides[theirs].Count + b.Reserve[theirs].Count;
            KeepStallEnds++;
            Log.Info($"battles: still no blow struck {stallSeconds:F0} s after closing in ({ours} vs {theirsLeft}) -- the {(theirsLeft <= ours ? "enemy flees the field" : "player's side breaks off")}");
            if (theirsLeft <= ours)
            {
                foreach (Fighter f in sides[theirs])
                {
                    _byAgent.Remove(f.Agent);
                    b.Fighters.Remove(f);
                    if (b.Native) { try { f.Agent.Origin?.SetRouted(true); } catch (Exception) { } }
                    b.Fled++;
                    HudRouted(b, f.Side, f.Party, f.Troop);
                    if (BattleSettings.PartyPermanent) SendRunning(b, f);   // (they flee the field: running, not gone where they stand)
                    else f.Agent.FadeOut(false, true);
                }
                foreach (var r in b.Reserve[theirs].ToList())
                {
                    if (b.Native) { try { r.Origin?.SetRouted(true); } catch (Exception) { } }
                    b.Fled++;
                    HudRouted(b, theirs, r.Party, r.Troop);
                }
                b.Reserve[theirs].Clear();
                Recount(b);
                EndPlayerFight(b, "victory", mine);
            }
            else EndPlayerFight(b, "escaped");
            return true;
        }

        /// <summary>Why no blow lands (the stall's first close-in, a few pairs): both men's places, their navmesh faces and
        /// islands, and whether a path joins them (Forin's raid fights stood 13-15 m apart for minutes, combined runs
        /// 2026-10-20).</summary>
        private void StallProbe(Agent a, Agent e)
        {
            try
            {
                Scene scene = Mission.Scene;
                var fa = PathFaceRecord.NullFaceRecord; var fe = PathFaceRecord.NullFaceRecord;
                scene.GetNavMeshFaceIndex(ref fa, a.Position + new Vec3(0f, 0f, 0.3f), true);
                scene.GetNavMeshFaceIndex(ref fe, e.Position + new Vec3(0f, 0f, 0.3f), true);
                var wa = new WorldPosition(scene, a.Position); var we = new WorldPosition(scene, e.Position);
                bool exists = scene.DoesPathExistBetweenPositions(wa, we);
                Log.Info($"battles: stall probe -- {a.Name} at ({a.Position.x:F1},{a.Position.y:F1},{a.Position.z:F1}) face {fa.FaceIndex} island {fa.FaceIslandIndex} id {fa.FaceGroupIndex}; " +
                         $"{e.Name} at ({e.Position.x:F1},{e.Position.y:F1},{e.Position.z:F1}) face {fe.FaceIndex} island {fe.FaceIslandIndex} id {fe.FaceGroupIndex}; " +
                         $"{(e.Position - a.Position).Length:F1} m apart (dz {e.Position.z - a.Position.z:F1}), path {(exists ? "exists" : "NONE")}");
            }
            catch (Exception ex) { Log.Info($"battles: stall probe threw {ex.GetType().Name}: {ex.Message}"); }
        }

        /// <summary>KeepFightGoing's work so far (tests): men walked into contact, stall close-ins, routs, stalls ended.</summary>
        public static int KeepEngaged, KeepCloseIns, KeepRouts, KeepStallEnds;

        private static Agent Nearest(Agent a, List<Agent> foes, out float distance)
        {
            Agent best = null;
            float bd = float.MaxValue;
            Vec3 at = a.Position;
            foreach (Agent e in foes)
            {
                if (e == null || !e.IsActive()) continue;
                float d = (e.Position - at).LengthSquared;
                if (d < bd) { bd = d; best = e; }
            }
            distance = best == null ? float.MaxValue : (float)Math.Sqrt(bd);
            return best;
        }

        /// <summary>Walks a fighter to an enemy (scripted, attacking on the way) until he is within reach of him.</summary>
        private static void CloseIn(Fighter f, Agent enemy)
        {
            Agent a = f.Agent;
            WorldPosition wp = enemy.GetWorldPosition();
            a.SetWatchState(Agent.WatchState.Alarmed);
            a.SetAutomaticTargetSelection(true);
            a.SetScriptedPosition(ref wp, false);
            f.Closing = enemy;
            f.ClosingAt = enemy.Position.AsVec2;
            f.Idle = 0f;
        }

        // ------------------------------------------------------------------ fight_close_in

        private const float FootReach = 2.5f, RiderReach = 4f, ThrowReach = 15f, BowReach = 60f, NewLegMetres = 4f, MovingSquared = 0.25f;
        private const int ShownEngagePerUpdate = 20;
        /// <summary>Real seconds after which a beaten man still in view of the player goes anyway (party_permanent: walks off).</summary>
        private static float LeaveFieldGiveUp => TestLeaveFieldGiveUp ?? 120f;
        /// <summary>Tests (play:permanent): a shorter wait before a beaten man in view walks off, so a run sees it.</summary>
        public static float? TestLeaveFieldGiveUp;

        /// <summary>Tests and logs: men walked in, new legs after an enemy who moved, men of shown battles who ran, walked on, and
        /// went while in view; when the last player fight's first blow fell (either way; -1 none yet) and blows on the player.</summary>
        public static int CloseStarts, CloseLegs, ShownRan, ShownWalkedOn, ShownFadedInView;
        public static float FirstBlowAt = -1f;
        public static int BlowsOnPlayer;
        /// <summary>Tests: blows between the men of the player's fight (not his, not on him; fight_stall_men_clock's clock), and when the last fight's first one fell (-1 none).</summary>
        public static int MenBlows;
        public static float FirstMenBlowAt = -1f;
        /// <summary>Tests (camp_waits_for_column): the last player fight's first blow by one of his men on the other side, and the player's fall in it (fight
        /// seconds, -1 none); his men who came in from the reserve in a camp raid while in his view, and out of it (each run's totals).</summary>
        public static float FirstMineBlowAt = -1f, PlayerFellAt = -1f;
        public static int CampReservesInView, CampReservesUnseen;

        private IDisposable _closeInCap;
        private ReachabilityGuard _closeInGuard;
        private readonly List<(Agent Agent, float Since)> _leavingField = new List<(Agent, float)>();
        public int LeavingField => _leavingField.Count;

        /// <summary>How near a man must be to do his work: a bowman or a thrower with shots left stops where he can shoot, the rest
        /// go to blows. (Looters throw stones: at 20 m with stones in hand a man is not idle.)</summary>
        internal static float ReachOf(Agent a)
        {
            if (a.HasRangedWeapon(true)) return a.IsRangedCached ? BowReach : ThrowReach;
            return a.HasMount ? RiderReach : FootReach;
        }

        /// <summary>
        /// One man of a fight, one update (battle_settings fight_close_in; both the player's fights and the battles the world
        /// shows). Read from the code, not yet from a run: nothing walks a man without a formation to the target the engine's
        /// automatic selection gives him. The old rule read a target as not idle (Fighter.Idle counted only with none), and ended a
        /// walk as soon as he had one, so he stopped a moment after he was sent, and the stall rule took 40 s to send him again. Here
        /// a man out of his reach who is not moving is idle, target or not; a walk ends in reach, not at a target; and it follows an
        /// enemy who moves, a new leg when he has gone 4 m. Each start or new leg spends the shared budget. All under the fight's
        /// A* cap (<see cref="UpdateCloseInCap"/>).
        /// </summary>
        private void CloseStep(Battle b, Fighter f, List<Agent> foes, float dt, ref int budget, bool mayStart)
        {
            Agent a = f.Agent;
            if (f.Closing != null)
            {
                if (!f.Closing.IsActive()) { a.DisableScriptedMovement(); f.Closing = null; f.Idle = 0f; return; }
                if ((f.Closing.Position - a.Position).Length <= ReachOf(a))
                {
                    a.DisableScriptedMovement();
                    a.SetTargetAgent(f.Closing);
                    a.SetAutomaticTargetSelection(true);
                    f.Closing = null;
                    f.Idle = 0f;
                    b.Engaged++;
                    KeepEngaged++;
                    return;
                }
                if ((f.Closing.Position.AsVec2 - f.ClosingAt).LengthSquared > NewLegMetres * NewLegMetres && budget > 0)
                {
                    budget--;
                    CloseLegs++;
                    WorldPosition wp = f.Closing.GetWorldPosition();
                    a.SetScriptedPosition(ref wp, false);
                    f.ClosingAt = f.Closing.Position.AsVec2;
                }
                return;
            }
            if (!mayStart || _closeInGuard?.IsHeld(a) == true) { f.Idle = 0f; return; }   // (held: the guard knows no way there)
            Agent target = a.GetTargetAgent();
            bool idle = (a.MountAgent ?? a).Velocity.AsVec2.LengthSquared < MovingSquared && (target == null || !target.IsActive() || (target.Position - a.Position).Length > ReachOf(a));
            f.Idle = idle ? f.Idle + dt : 0f;
            if (f.Idle < BattleSettings.FightCloseInSeconds || budget <= 0) return;
            budget--;
            Agent near = Nearest(a, foes, out float d);
            if (near == null || d > EngageRange) return;
            CloseStarts++;
            CloseIn(f, near);
        }

        /// <summary>A hit on the player, by a fighter of his fight: the fight is going. The stall rule read only hits on fighters, so a
        /// man alone under a hail of stones or blows, not striking back, was a "stall", and after 80 s his attackers "fled" (with
        /// the switch off this only counts).</summary>
        private void NoteBlowOnPlayer(Agent affected, Agent affector)
        {
            if (affected != Mission.MainAgent || !_byAgent.TryGetValue(affector, out var by) || !by.Battle.PlayerFight) return;
            BlowsOnPlayer++;
            if (FirstBlowAt < 0f) FirstBlowAt = by.Battle.FightTime;
            if (!BattleSettings.FightCloseIn) return;
            by.Battle.LastHit = by.Battle.FightTime;
            by.Battle.AnyHit = true;
        }

        /// <summary>Paths while a fight runs: a man walked at an enemy across water or a wall must not search the 3.5M-face map (as a
        /// siege, FieldTeamAI and a chase).</summary>
        private void UpdateCloseInCap()
        {
            bool wanted = BattleSettings.FightCloseIn && BattleSettings.FightCloseInPathCap > 0 && _battles.Count > 0;
            if (_closeInGuard == null && BattleSettings.FightCloseIn) _closeInGuard = Mission.GetMissionBehavior<ReachabilityGuard>();   // (once: CloseStep asks it for every man)
            if (wanted && _closeInCap == null) _closeInCap = AStarCapPatch.Scope(BattleSettings.FightCloseInPathCap);
            else if (!wanted && _closeInCap != null)
            {
                _closeInCap.Dispose();
                _closeInCap = null;
            }
        }

        /// <summary>A battle the world shows, one update: its men close on each other, as the player's own (they have no formation
        /// either; a shown battle has no KeepFightGoing, the campaign decides it).</summary>
        private void ShownEngage(Battle b, float dt)
        {
            b.FightTime += dt;
            b.Fighters.RemoveAll(f => !f.Agent.IsActive());
            int budget = ShownEngagePerUpdate;
            foreach (BattleSideEnum side in new[] { BattleSideEnum.Attacker, BattleSideEnum.Defender })
            {
                List<Agent> foes = b.Fighters.Where(f => f.Side != side && !f.Waiting).Select(f => f.Agent).ToList();
                if (foes.Count == 0) continue;
                foreach (Fighter f in b.Fighters)
                {
                    if (f.Side != side) continue;
                    if (f.Waiting || f.Agent.IsRunningAway) { f.Idle = 0f; continue; }
                    CloseStep(b, f, foes, dt, ref budget, true);
                }
            }
        }

        /// <summary>A battle the world shows is over, and the player is near (fight_close_in_shown_ends). They all used to fade where
        /// they stood, in full view. Now whoever nobody sees goes; the beaten run (and go once unseen); the winners stand down and
        /// walk on, into their party's column when it is shown again (PartyPresence.WalkOn). Nobody vanishes before the player's
        /// eyes unless he watches one man for two minutes.</summary>
        private void ShownBattleEnds(Battle b)
        {
            BattleSideEnum beaten = b.Event.DefeatedSide;
            (int ran, int walked, int unseen) = StandDown(b, b.Fighters, beaten);
            ShownRan += ran;
            ShownWalkedOn += walked;
            Log.Info($"battles: the shown battle is over ({(beaten == BattleSideEnum.None ? "no side beaten" : beaten + " beaten")}, {b.Killed} fell here): {ran} run, {walked} walk on, {unseen} gone unseen");
        }

        /// <summary>Tests and logs (party_permanent): men of the player's fights who, as it ended, ran, walked on with their party, or
        /// went unseen; men the stall's "they flee" and the stragglers' rule sent running.</summary>
        public static int EndsRan, EndsWalkedOn, EndsUnseen, FledRunning;

        /// <summary>A fight here is over, its men leave it (ShownBattleEnds; with party_permanent every fight's end): whoever nobody
        /// sees goes; the beaten run (and go once unseen: TickLeavingField); everyone else stands down and walks on, back into his
        /// party's column when it is shown again (PartyPresence.WalkOn). Nobody vanishes before the player's eyes. A man of the player's
        /// fight first gets a plain origin, as the player's own men do (PartyPresence.ReturnPlayerMen): the battle's origin reports to
        /// a MapEvent that is over, and a later death there is the world's.</summary>
        private (int Ran, int Walked, int Unseen) StandDown(Battle b, IEnumerable<Fighter> fighters, BattleSideEnum beaten, bool spreadFades = false)
        {
            Gameplay.Party.PartyPresence pp = Gameplay.Party.PartyPresence.Instance;
            int ran = 0, walked = 0, unseen = 0;
            long at = _partsOn ? Stopwatch.GetTimestamp() : 0L;   // (battle_open_parts: its steps, summed in the tick's report)
            foreach (Fighter f in fighters.ToList())
            {
                _byAgent.Remove(f.Agent);
                Agent a = f.Agent;
                // (Nor a man at no health: killed in the fight's last moments, his removal still to come. Given a new origin, faded or
                // walked on with no team, he stayed "active" with his native side gone -- run 20261106_194410's looters #206-#208,
                // health 0, no team, wielded slots reading freed memory.)
                if (!a.IsActive() || a.Health <= 0f || a == Mission.MainAgent) continue;
                if (f.Closing != null) { a.DisableScriptedMovement(); f.Closing = null; }
                if (f.Waiting) { Hold(a, false); f.Waiting = false; }   // a reserve man never woken: his AI back first
                // A plain origin before anything else, for every fight with the campaign's own origins: one left on a finished
                // MapEvent's PartyGroupAgentOrigin throws in its OnAgentRemoved when he goes -- faded here unseen, or killed later
                // by an arrow inside native's MissileHitCallback, which took the game down (run 20261106_154403).
                if (b.PlayerFight || a.Origin is PartyGroupAgentOrigin) Unbind(f);
                if (_partsOn) Sub("stand down: scripts off, plain origins", ref at);
                bool hidden = pp == null || pp.Hidden(a.Position);
                if (_partsOn) Sub("stand down: the unseen look", ref at);
                if (hidden)
                {
                    if (spreadFades)
                    {
                        // battle_end_fade_spread: out of the player's view -- inert now (no controller: he can neither move nor
                        // strike), his fade a few ticks on (EndFadesTick), so ~990 fades and their removals don't all land in one frame.
                        a.Controller = AgentControllerType.None;
                        _endFades.Enqueue(a);
                    }
                    else a.FadeOut(false, true);
                    unseen++;
                    if (_partsOn) Sub(spreadFades ? "stand down: made inert, queued" : "stand down: fades", ref at);
                    continue;
                }
                if (f.Side == beaten)
                {
                    a.ChangeMorale(-100f);
                    _leavingField.Add((a, _t));
                    ran++;
                    if (_partsOn) Sub("stand down: runs", ref at);
                    continue;
                }
                a.SetAutomaticTargetSelection(false);
                a.DisableScriptedMovement();
                a.SetWatchState(Agent.WatchState.Patrolling);
                a.SetTeam(null, true);   // (back on walking terms, as Scouts.StandDown)
                if (a.MountAgent != null) a.MountAgent.SetTeam(null, true);
                pp.WalkOn(f.Party?.MobileParty, a, f.Troop);
                walked++;
                if (_partsOn) Sub("stand down: walks on", ref at);
            }
            return (ran, walked, unseen);
        }

        /// <summary>The man's origin no longer the battle's: a plain one of his troop under his party's banner.</summary>
        private static void Unbind(Fighter f)
        {
            try { f.Agent.Origin = new SimpleAgentOrigin(f.Troop, -1, f.Party?.Banner, default); }
            catch (Exception e) { Log.Info($"battles: a plain origin for {f.Troop?.Name} failed: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>party_permanent: a man the fight is done with who must not fade where he stands (the stall's "they flee", the
        /// stragglers): out of the fight and running, gone once unseen. Already out of the fight's lists, counted fled and routed by
        /// the caller (whose Recount books him gone, as it did his fade).</summary>
        private void SendRunning(Battle b, Fighter f)
        {
            Agent a = f.Agent;
            if (!a.IsActive()) return;
            if (f.Closing != null) { a.DisableScriptedMovement(); f.Closing = null; }
            if (f.Waiting) { Hold(a, false); f.Waiting = false; }
            Gameplay.Party.PartyPresence pp = Gameplay.Party.PartyPresence.Instance;
            if (b.PlayerFight || a.Origin is PartyGroupAgentOrigin) Unbind(f);   // (first: see StandDown, run 20261106_154403)
            if (pp == null || pp.Hidden(a.Position))
            {
                a.FadeOut(false, true);
                return;
            }
            a.ChangeMorale(-100f);
            _leavingField.Add((a, _t));
            FledRunning++;
        }

        /// <summary>The beaten of shown battles leave the world once nobody sees them. After LeaveFieldGiveUp still in view: with
        /// party_permanent he walks off, away from the camera, until unseen (PartyPresence.WalkAway); before, he faded there.</summary>
        private void TickLeavingField()
        {
            if (_leavingField.Count == 0) return;
            Gameplay.Party.PartyPresence pp = Gameplay.Party.PartyPresence.Instance;
            for (int i = _leavingField.Count - 1; i >= 0; i--)
            {
                (Agent a, float since) = _leavingField[i];
                if (!a.IsActive()) { _leavingField.RemoveAt(i); continue; }
                bool seen = pp != null && !pp.Hidden(a.Position);
                if (seen && _t - since < LeaveFieldGiveUp) continue;
                _leavingField.RemoveAt(i);
                if (seen && BattleSettings.PartyPermanent)
                {
                    a.SetAutomaticTargetSelection(false);
                    a.SetTeam(null, true);
                    if (a.MountAgent != null) a.MountAgent.SetTeam(null, true);
                    pp.WalkAway(a);
                    continue;
                }
                if (seen) ShownFadedInView++;
                a.FadeOut(false, true);
            }
        }

        /// <summary>The last few of the enemy (a tenth, at least two) with nobody of the player's side within 40 m for 20 s --
        /// cut off where no path reaches them, stuck, or running: they have fled the field (routed, as a native battle
        /// counts men who leave it), and the battle is won. Without this one unreachable man kept a battle going for
        /// ever.</summary>
        private void CheckStragglers(Battle b, BattleSideEnum mine, BattleSideEnum theirs)
        {
            var left = b.Fighters.Where(f => f.Side == theirs && f.Agent.IsActive()).ToList();
            if (b.Initial == 0) b.Initial = left.Count + b.Reserve[theirs].Count;
            // Men running away (routed) count as stragglers however many they are; of those still fighting, a few.
            bool routed = left.Count > 0 && (left.All(f => f.Agent.IsRunningAway) || b.Routed.Contains(theirs));   // (routed by KeepFightGoing)
            if (left.Count == 0 || b.Reserve[theirs].Count > 0 || (!routed && left.Count > Math.Max(2, b.Initial / 10)))
            {
                b.StragglersFor = 0f;
                return;
            }
            var ours = b.Fighters.Where(f => f.Side == mine && f.Agent.IsActive()).Select(f => f.Agent.Position.AsVec2).ToList();
            if (Mission.MainAgent != null && Mission.MainAgent.IsActive()) ours.Add(Mission.MainAgent.Position.AsVec2);
            bool engaged = left.Any(e => ours.Any(o => (o - e.Agent.Position.AsVec2).LengthSquared < 40f * 40f));
            b.StragglersFor = engaged ? 0f : b.StragglersFor + 0.5f;
            if (b.StragglersFor < 20f) return;
            if (!b.StragglersBrought && ours.Count > 0 && !routed)
            {
                // First, as a native battle's men would find them: each brought (out of everyone's sight, 40 m from all
                // of the player's side) to the nearest point the fight can reach, 15 m from the nearest of ours on the
                // way to him. Only if they are still out of it 20 s later have they fled.
                b.StragglersBrought = true;
                b.StragglersFor = 0f;
                int brought = 0;
                foreach (Fighter f in left)
                {
                    Vec2 at = f.Agent.Position.AsVec2;
                    Vec2 near = ours.OrderBy(o => (o - at).LengthSquared).First();
                    Vec2 dir = (at - near).LengthSquared > 1f ? (at - near).Normalized() : new Vec2(1f, 0f);
                    var from = new WorldPosition(Mission.Scene, new Vec3(near.x, near.y, Mission.Scene.GetTerrainHeight(near, true)));
                    Vec3 spot = Mission.Scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref from, near + dir * 15f);
                    if (!spot.IsValid || (spot.AsVec2 - near).Length > 20f) continue;
                    f.Agent.TeleportToPosition(spot);
                    brought++;
                }
                Log.Info($"battles: the last {left.Count} of {Names(b, theirs)} were out of the fight for 20 s -- {brought} brought back within reach");
                if (brought > 0) return;
            }
            foreach (Fighter f in left)
            {
                _byAgent.Remove(f.Agent);
                b.Fighters.Remove(f);   // (fading out takes a moment: not counted, nor routed, twice)
                if (b.Native) { try { f.Agent.Origin?.SetRouted(true); } catch (Exception) { } }
                b.Fled++;
                HudRouted(b, f.Side, f.Party, f.Troop);
                if (BattleSettings.PartyPermanent) SendRunning(b, f);
                else f.Agent.FadeOut(false, true);
            }
            Recount(b);
            Log.Info($"battles: the last {left.Count} of {Names(b, theirs)} were out of the fight for 20 s -- they fled the field");
        }

        /// <summary>music_end_by_result (D100): when the player's last fight ended (mission seconds; -1: none yet) and whether his side
        /// won it -- the result the encounter is given, read by the music for its end theme.</summary>
        public static float LastPlayerFightEndAt = -1f;
        public static bool LastPlayerFightWon;

        private void EndPlayerFight(Battle b, string how, BattleSideEnum? winner = null)
        {
            try
            {
                LastPlayerFightEndAt = Mission.CurrentTime;
                LastPlayerFightWon = winner.HasValue && b.Event != null && winner.Value == b.Event.PlayerSide;
            }
            catch (Exception) { }
            if (HoldForEndPanel(b, how, winner)) return;   // (battle_hud: first its results on the screen; EndPanelTick comes back here)
            // battle_open_parts: the end's tick logged with its steps (lone2 20261112_005716: the end's frame 1418 ms, ours 1201).
            long endAt = _partsOn ? Stopwatch.GetTimestamp() : 0L;
            if (_partsOn) _partsLabel = $"the fight's end ({how}, {b.Fighters.Count} men on the lists)";
            if (_partsOn) Gameplay.Battle.RemovalTiming.Open($"the 3 s from the fight's end ({how})", 3f);
            if (_partsOn) Gameplay.Battle.EndFrameParts.Arm();
            MapEvent ev = b.Event;
            BattleSideEnum mine = ev.PlayerSide, theirs = mine.GetOppositeSide();
            var enemies = mine == BattleSideEnum.None ? new List<PartyBase>() : ev.GetMapEventSide(theirs).Parties.Select(p => p.Party).ToList();
            string summary = $"{how}: {Names(b, theirs)} -- {b.Killed} killed, {b.Wounded} wounded on the field";
            if (b.PlayerOrigin != null && Mission.MainAgent != null && Mission.MainAgent.Origin == b.PlayerOrigin && _playerOriginBefore != null)
            {
                Mission.MainAgent.Origin = _playerOriginBefore;
            }
            if (b.Native && (_playerDown || how == "defeat")) ReportPlayerFall(b);
            if (b.Native)
            {
                // Heroes still standing keep the health they ended with (a native mission hands it back to the campaign).
                foreach (Fighter f in b.Fighters.Where(x => x.Agent.IsActive() && x.Troop.IsHero && x.Troop.HeroObject != null))
                {
                    f.Troop.HeroObject.HitPoints = Math.Max(1, (int)f.Agent.Health);
                }
                Agent player = Mission.MainAgent;
                if (player != null && player.IsActive() && !_playerDown) Hero.MainHero.HitPoints = Math.Max(1, (int)player.Health);
            }
            if (_partsOn) Sub("end: the player's fall, the heroes' health", ref endAt);
            if (b.Native && winner.HasValue && PlayerEncounter.Current != null && !ev.IsFinalized)
            {
                // As after a native battle mission (CampaignMissionComponent.OnMissionResultReady): the result goes to the
                // encounter, and its menu ("encounter") applies it -- casualties, XP, loot, prisoners, renown and
                // influence on a win; defeat and captivity on a loss.
                try
                {
                    if (winner == mine) PlayerEncounter.SetPlayerVictorious();
                    // battle_rout_ends_encounter: the enemy's men who are left all ran from this fight (none in reserve, none waiting
                    // to be supplied): the result says so, as a native battle mission's does. Without it native's
                    // FieldBattleEventComponent.CheckIfBattleShouldContinueAfterBattleMission (v1.5.6) keeps the encounter going
                    // whenever the beaten side still has one healthy man: the encounter stays in Wait with its menu up (184 of
                    // the 221 results in the retained logs of 11-05 to 11-12), and a defender's only ways on are another fight,
                    // "Try to get away" or surrender (ambushes, run 20261109_205858). A capped fight with men still to come keeps
                    // native's rule: the battle goes on.
                    bool routEndsIt = false;
                    if (BattleSettings.BattleRoutEndsEncounter && winner == mine && b.Fled > 0 && b.Reserve[theirs].Count == 0)
                    {
                        // (Not AnyTroopRemainsToBeSupplied: that flag starts true and only turns false when a request for n troops
                        // comes back short, and this fight asks for exactly the side's TroopCount, so it stays true and the fix never
                        // applied: run 20261114_183530, routend on, no "end it" in the summary and a second fight against the men who
                        // ran. NumTroopsNotSupplied is initial minus allocated: above 0 only when a quest cap held men back.)
                        routEndsIt = !(b.Suppliers.TryGetValue(theirs, out PartyGroupTroopSupplier theirSupply) && theirSupply.NumTroopsNotSupplied > 0);
                        if (routEndsIt) summary += $"; the {b.Fled} who ran end it (the enemy retreated)";
                    }
                    PlayerEncounter.CampaignBattleResult = CampaignBattleResult.GetResult(winner == BattleSideEnum.Attacker ? BattleState.AttackerVictory : BattleState.DefenderVictory, routEndsIt);
                    _resultPending = true;
                    summary += "; the encounter takes the result";
                }
                catch (Exception ex)
                {
                    Log.Info($"battles: handing the result to the encounter failed: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
                }
            }
            else if (how == "got away")
            {
                summary += $"; {Gameplay.Battle.LeaveBehind.Last}";   // (native's debrief menu ends the encounter)
            }
            else
            try
            {
                if (winner.HasValue && !ev.IsFinalized)
                {
                    ev.SetOverrideWinner(winner.Value);
                }
                FinishEncounter();
                if (winner == mine)
                {
                    // The beaten parties: their wounded are taken prisoner, their lords captured, the party is gone.
                    foreach (PartyBase p in enemies.Where(p => p.IsMobile && p.MobileParty.IsActive))
                    {
                        foreach (TroopRosterElement e in p.MemberRoster.GetTroopRoster().ToList())
                        {
                            if (e.Character.IsHero)
                            {
                                if (e.Character.HeroObject.PartyBelongedToAsPrisoner == null && !e.Character.HeroObject.IsDead)
                                {
                                    TakePrisonerAction.Apply(PartyBase.MainParty, e.Character.HeroObject);
                                    summary += $"; captured {e.Character.Name}";
                                }
                            }
                            else if (e.WoundedNumber > 0)
                            {
                                PartyBase.MainParty.PrisonRoster.AddToCounts(e.Character, e.WoundedNumber);
                            }
                        }
                        if (p.MobileParty.IsActive && p.NumberOfHealthyMembers == 0)
                        {
                            DestroyPartyAction.Apply(PartyBase.MainParty, p.MobileParty);
                            summary += $"; {p.Name} destroyed";
                        }
                    }
                }
                else
                {
                    foreach (PartyBase p in enemies.Where(p => p.IsMobile && p.MobileParty.IsActive))
                    {
                        p.MobileParty.Ai.SetDoNotAttackMainParty(2);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Info($"battles: ending the campaign battle failed: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
            }
            if (_partsOn)
            {
                Sub("end: the result (encounter or campaign)", ref endAt);
                Log.Info($"battles: the campaign's take, before the end's steps -- {CampaignTake(ev)}");
                endAt = Stopwatch.GetTimestamp();
            }
            LastOutcome = summary;
            Say(summary);
            Log.Info("battles: " + summary);
            if (BattleSettings.Raw("world_civilians_team") != null) Log.Info("battles: " + Gameplay.Battle.CiviliansTeam.Report());   // (world_civilians_team's proof, either arm)
            LastFightFled = b.Fled;
            ReleaseCaptains(b);   // (battle_captains)
            if (_partsOn) Sub("end: the summary, captains", ref endAt);
            EndFieldAI(b, _partsOn ? new List<string>() : null);   // (the enemy's men out of their formations, the player's back under them, before anyone stands down)
            if (_partsOn) Sub("end: the field AI off (the enemy's men out of their formations)", ref endAt);
            // Survivors stand down. The player's own men walk on with them in their formations (PartyPresence); the
            // others fade, and the mirror shows the parties again as they go on their way.
            var walkOn = new List<(Agent, CharacterObject)>();
            if (Gameplay.Party.PartyPresence.Enabled && Gameplay.Party.PartyPresence.Instance != null)
            {
                // Got away: the men still at the enemy are the ones left behind.
                List<Vec2> enemyAt = how == "got away" ? b.Fighters.Where(f => f.Side == theirs && f.Agent.IsActive()).Select(f => f.Agent.Position.AsVec2).ToList() : null;
                foreach (Fighter f in b.Fighters.Where(f => f.Party == PartyBase.MainParty && f.Agent.IsActive() && f.Agent != Mission.MainAgent))
                {
                    if (enemyAt != null && enemyAt.Any(e => (e - f.Agent.Position.AsVec2).LengthSquared < EscapeDistance * EscapeDistance)) continue;
                    if (f.Waiting) Hold(f.Agent, false);   // a reserve man never woken: his AI back first
                    walkOn.Add((f.Agent, f.Troop));
                }
            }
            var walking = new HashSet<Agent>(walkOn.Select(x => x.Item1));
            if (_partsOn) Sub("end: the player's men listed", ref endAt);
            if (BattleSettings.PartyPermanent)
            {
                // Nobody else fades where he stands either (finish list 16: twelve looters vanished in view as the player got
                // away): the beaten run, the rest -- the enemy the player got away from, the winners over them, other parties
                // on their side -- walk back into their own columns. Left behind (got away): the player's men there run.
                BattleSideEnum beaten = winner.HasValue ? winner.Value.GetOppositeSide() : how == "got away" ? mine : BattleSideEnum.None;
                foreach (Fighter f in b.Fighters) _byAgent.Remove(f.Agent);
                bool spread = BattleSettings.BattleEndFadeSpread > 0;
                int queued0 = _endFades.Count;
                (int ran, int walked, int unseen) = StandDown(b, b.Fighters.Where(f => !walking.Contains(f.Agent)), beaten, spread);
                if (spread && _endFades.Count > queued0)
                {
                    _endFadesEvent = ev;
                    _endFadesQueued += _endFades.Count - queued0;
                    _endFadesTicks = 0;
                    Log.Info($"battles: {_endFades.Count - queued0} unseen men made inert, their fades {BattleSettings.BattleEndFadeSpread} a tick (battle_end_fade_spread)");
                }
                EndsRan += ran;
                EndsWalkedOn += walked;
                EndsUnseen += unseen;
                if (ran + walked + unseen > 0) Log.Info($"battles: the fight's other men leave it ({how}): {ran} run, {walked} walk on with their party, {unseen} gone unseen");
            }
            else
            foreach (Fighter f in b.Fighters)
            {
                _byAgent.Remove(f.Agent);
                if (walking.Contains(f.Agent)) continue;
                if (f.Agent.IsActive() && f.Agent != Mission.MainAgent) f.Agent.FadeOut(false, true);
            }
            if (_partsOn)
            {
                Sub("end: the others stand down", ref endAt);
                Log.Info($"battles: the campaign's take, after the field AI's end and the stand-down{(BattleSettings.BattleEndBatch ? " (battle_end_batch)" : "")} -- {CampaignTake(ev)}");
                endAt = Stopwatch.GetTimestamp();
            }
            if (walkOn.Count > 0)
            {
                try { Gameplay.Party.PartyPresence.Instance.ReturnPlayerMen(walkOn); }
                catch (Exception ex)
                {
                    Log.Info($"battles: handing the player's men back to the column failed: {ex.GetType().Name}: {ex.Message}");
                    foreach (Agent a in walking) if (a.IsActive()) a.FadeOut(false, true);
                }
            }
            if (_partsOn) Sub("end: the player's men back to their column", ref endAt);
            HoldSimulation(ev, false);
            _battles.Remove(ev);
            if (b.Quest != null) QuestFightEnded(b);
            if (_partsOn) Sub("end: the simulation, the battle's lists", ref endAt);
            if (_resultPending && b.Quest != null && !string.IsNullOrEmpty(b.Quest.ReturnMenu) && b.Quest.ReturnMenu != "encounter")
            {
                _resultPending = false;
                ApplyQuestResult(b.Quest.ReturnMenu);
                bool lostQuest = winner.HasValue && winner.Value != mine;
                if (_playerDown && !lostQuest) _respawnAt = _t + 6f;
                _playerDown = false;
                return;
            }
            if (_resultPending)
            {
                _resultPending = false;
                if (BattleSettings.BattleEndMenuNextFrame)
                {
                    // battle_end_menu_next_frame: the encounter's result (its menu) applied at the next tick's start; campaign time is held
                    // until then (ResultApplyDeferred, OpenWorldCampaignContext), as the menu would hold it.
                    _applyResultNextTick = true;
                    _resultDeferredAt = TickNo;
                    Log.Info($"battles: the encounter's result is applied the tick after this one (battle_end_menu_next_frame; the end's tick {TickNo}); campaign time held meanwhile");
                }
                else ApplyResult();
                if (_partsOn)
                {
                    Sub("end: the result applied (the encounter's menu)", ref endAt);
                    Log.Info($"battles: the campaign's take, after the result applied -- {CampaignTake(ev)}");
                }
                // A defeat: the native path takes the player prisoner (Gameplay/Captivity puts them with their captor);
                // a win with the player knocked down: back on their feet after a while.
                bool lost = winner.HasValue && winner.Value != mine;
                if (_playerDown && !lost) _respawnAt = _t + 6f;
                _playerDown = false;
                return;
            }
            if (_playerDown || how == "defeat")
            {
                _playerDown = false;
                _respawnAt = _t + 6f;
                Say("You were struck down... you come to some time later.");
            }
        }

        private bool _resultPending;

        // battle_end_menu_next_frame (default 0, G3 11-12, lever (A)).
        private bool _applyResultNextTick;
        private long _resultDeferredAt;

        /// <summary>A result deferred to the next tick is waiting: campaign time is held (OpenWorldCampaignContext), as its menu holds it.</summary>
        public static bool ResultApplyDeferred => Mission.Current?.GetMissionBehavior<OpenWorldBattles>()?._applyResultNextTick == true;

        private void ApplyDeferredResult(string why)
        {
            if (!_applyResultNextTick) return;
            _applyResultNextTick = false;
            long t0 = Stopwatch.GetTimestamp();
            ApplyResult();
            Log.Info($"battles: the encounter's result applied at {why} (tick {TickNo}, the end's {_resultDeferredAt}) in {(Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency:F1} ms");
        }

        // battle_end_fade_spread (default 0, G3 11-12): the player fight's end's unseen men, inert, faded N a tick.
        private readonly Queue<Agent> _endFades = new Queue<Agent>();
        private MapEvent _endFadesEvent;
        private int _endFadesQueued, _endFadesSeen, _endFadesTicks;

        /// <summary>battle_end_fade_spread: the queue emptied at once -- each man still active faded now (a save, a new player fight),
        /// or the queue only forgotten when the world is closing (the mission takes every agent down itself; nothing is called on them
        /// there).</summary>
        private void FlushEndFades(string why, bool fade)
        {
            if (_endFades.Count == 0) return;
            int n = 0, left = _endFades.Count;
            if (fade)
            {
                while (_endFades.Count > 0)
                {
                    Agent a = _endFades.Dequeue();
                    if (a == null || !a.IsActive()) continue;
                    a.FadeOut(false, true);
                    n++;
                }
            }
            _endFades.Clear();
            Log.Info($"battles: the end's fade queue {(fade ? $"finished at once ({n} of {left} faded)" : $"dropped ({left} men; the world takes them down)")} -- {why}");
            _endFadesEvent = null;
            _endFadesQueued = _endFadesSeen = _endFadesTicks = 0;
        }

        private void EndFadesTick()
        {
            int n = Math.Max(1, BattleSettings.BattleEndFadeSpread);
            Gameplay.Party.PartyPresence pp = Gameplay.Party.PartyPresence.Instance;
            _endFadesTicks++;
            for (int i = 0; i < n && _endFades.Count > 0; i++)
            {
                Agent a = _endFades.Dequeue();
                if (a == null || !a.IsActive()) continue;
                if (pp != null && !pp.Hidden(a.Position)) _endFadesSeen++;   // (in view by his fade: counted, faded all the same)
                a.FadeOut(false, true);
            }
            if (_endFades.Count > 0) return;
            Log.Info($"battles: the end's unseen men faded over {_endFadesTicks} ticks ({_endFadesQueued} men, {n} a tick; {_endFadesSeen} in view by their fade)" +
                     (BattleSettings.BattleOpenParts && _endFadesEvent != null ? $"; the campaign's take now -- {CampaignTake(_endFadesEvent)}" : ""));
            _endFadesEvent = null;
            _endFadesQueued = _endFadesSeen = _endFadesTicks = 0;
        }

        /// <summary>battle_open_parts: what the campaign takes from the fight -- each party's died and wounded in the MapEvent, its roster
        /// and prisoners, the battle's state and the encounter's -- read at the end's steps, so a pair can show an end-step change leaves
        /// it as it was (G3 11-12, battle_end_batch).</summary>
        private static string CampaignTake(MapEvent ev)
        {
            try
            {
                var parts = new List<string>();
                foreach (BattleSideEnum side in new[] { BattleSideEnum.Attacker, BattleSideEnum.Defender })
                {
                    MapEventSide s = ev.GetMapEventSide(side);
                    if (s == null) continue;
                    foreach (MapEventParty p in s.Parties)
                    {
                        PartyBase pb = p.Party;
                        parts.Add($"{side} {pb?.Name}: died {p.DiedInBattle.TotalManCount}, wounded {p.WoundedInBattle.TotalManCount}, " +
                                  $"roster {pb?.MemberRoster.TotalManCount} ({pb?.MemberRoster.TotalWounded} wounded), prisoners {pb?.PrisonRoster.TotalManCount}");
                    }
                }
                return $"{string.Join("; ", parts)}; battle state {ev.BattleState}, finalized {ev.IsFinalized}, " +
                       $"encounter {(PlayerEncounter.Current != null ? PlayerEncounter.Current.EncounterState.ToString() : "closed")}";
            }
            catch (Exception e)
            {
                return $"(not read: {e.GetType().Name}: {e.Message})";
            }
        }

        // ---- quest fights (Gameplay/Quests) ----

        private void QuestFightSetup(Battle b, Agent me)
        {
            QuestFight q = b.Quest;
            b.Centre = me.GetWorldPosition();
            b.CentreSet = true;
            Vec2 look = me.LookDirection.AsVec2.LengthSquared > 1e-4f ? me.LookDirection.AsVec2.Normalized() : new Vec2(0f, 1f);
            b.Ahead = look;
            Settlement s = Settlement.CurrentSettlement ?? b.Event.MapEventSettlement;
            var sp = Gameplay.Settlements.SettlementPresence.Instance;
            if (s != null && sp != null && sp.GateOf(s, out Vec2 centre, out Vec2 gate))
            {
                if (q.Placement == QuestPlacement.SallyOut) SallyOutCentre(b, me, centre, gate);
                else
                {
                    Vec2 d = q.Placement == QuestPlacement.Gate ? centre - gate : centre - me.Position.AsVec2;
                    if (d.LengthSquared > 1f) b.Ahead = d.Normalized();
                }
            }
            b.Held = q.TalkFirst != null;
            Log.Info($"battles: a quest's battle in place -- {q.Placement}, caps {q.CapMine}/{q.CapTheirs}, return menu {q.ReturnMenu ?? "encounter"}" +
                     (q.TalkFirst != null ? $", a talk with {q.TalkFirst.Name} first" : ""));
        }

        /// <summary>A sally-out stands outside the gate, as native's sally_out_set does: the battle's centre the end of a
        /// navmesh walk 30 m out from the gate, away from the settlement's centre, the player brought there, the besiegers
        /// ahead (out in the field).</summary>
        private void SallyOutCentre(Battle b, Agent me, Vec2 centre, Vec2 gate)
        {
            Vec2 outward = gate - centre;
            if (outward.LengthSquared < 1f) return;
            outward = outward.Normalized();
            b.Ahead = outward;
            Vec3 g = new Vec3(gate.x, gate.y, Mission.Scene.GetGroundHeightAtPosition(new Vec3(gate.x, gate.y, me.Position.z + 50f)));
            var from = new WorldPosition(Mission.Scene, g);
            Vec3 end = Mission.Scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref from, gate + outward * 30f);
            if (!end.IsValid || end.AsVec2.DistanceSquared(gate) < 25f) return;
            b.Centre = new WorldPosition(Mission.Scene, end);
            if (me.Position.AsVec2.DistanceSquared(end.AsVec2) > 100f) me.TeleportToPosition(end);   // (the mount with the rider)
            Log.Info($"battles: a sally-out from the gate at ({gate.x:F0},{gate.y:F0}): the fight stands at ({end.x:F0},{end.y:F0}), facing {Math.Atan2(outward.y, outward.x) * 180 / Math.PI:F0} deg");
        }

        /// <summary>Settlement placements: the player's men just behind them, the enemy in a ring ahead (native: 20 m at a
        /// gate, a village's centre 25 m, 12 m when they walk up to talk), each spot the reachable end of a navmesh walk
        /// from the player (no men inside houses).</summary>
        private Vec2 QuestSpawnPoint(Battle b, BattleSideEnum side, int i)
        {
            bool mine = side == b.Event.PlayerSide;
            float ring = b.Quest.TalkFirst != null ? 12f : b.Quest.Placement == QuestPlacement.Gate ? 20f : b.Quest.Placement == QuestPlacement.SallyOut ? 45f : 25f;
            Vec2 dir = mine ? -b.Ahead : b.Ahead;
            float spread = (((i * 0.618f) % 1f) - 0.5f) * (mine ? 3f : 1.6f);
            dir = new Vec2(dir.x * (float)Math.Cos(spread) - dir.y * (float)Math.Sin(spread), dir.x * (float)Math.Sin(spread) + dir.y * (float)Math.Cos(spread));
            Vec2 want = b.Centre.AsVec2 + dir * ((mine ? 4f : ring) + (i / 8) * 1.5f);
            WorldPosition from = b.Centre;
            Vec3 end = Mission.Scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref from, want);
            return end.IsValid ? end.AsVec2 : want;
        }

        /// <summary>The talk before the fight (Rival Gang): everyone stands; the one to talk to walks up, then the talk;
        /// the quest's line calls StartFight on our stand-in controller, which releases everyone.</summary>
        private void QuestTalkTick(Battle b, float dt)
        {
            b.HeldFor += dt;
            foreach (Fighter f in b.Fighters)
            {
                if (f.Agent.IsActive() && f.Agent != Mission.MainAgent && b.HeldAgents.Add(f.Agent)) Hold(f.Agent, true);
            }
            Agent me = Mission.MainAgent;
            if (me == null || b.TalkStarted) return;
            Fighter talker = b.Fighters.FirstOrDefault(f => f.Agent.IsActive() && f.Troop == b.Quest.TalkFirst);
            if (talker == null)
            {
                if (b.HeldFor > 10f) { Log.Info("battles: the quest's talker never came up -- the fight starts"); ReleaseHeld(false); }
                return;
            }
            float d = (talker.Agent.Position - me.Position).Length;
            if (d > 3.5f && b.HeldFor < 20f)
            {
                WorldPosition to = me.GetWorldPosition();
                talker.Agent.SetScriptedPosition(ref to, false);
                return;
            }
            if (d > 3.5f) talker.Agent.TeleportToPosition(me.Position + me.LookDirection * 2f);
            b.TalkStarted = Gameplay.Conversation.OpenWorldConversations.Instance?.StartTalk(talker.Agent) == true;
            if (!b.TalkStarted && b.HeldFor > 25f) ReleaseHeld(false);
        }

        private void QuestFightEnded(Battle b)
        {
            foreach (Agent a in b.HeldAgents.Where(a => a.IsActive())) Hold(a, false);
            b.HeldAgents.Clear();
            Gameplay.Quests.QuestScenes.OnQuestFightEnded(b.Quest);
        }

        /// <summary>As MapState.OnActivate after a native battle mission: the quest's menu runs its init again (it reads the
        /// MapEvent's winner and finishes the encounter itself).</summary>
        private static void ApplyQuestResult(string menuId)
        {
            try
            {
                var menu = Campaign.Current.CurrentMenuContext;
                if (menu?.GameMenu?.StringId == menuId) menu.Refresh();
                else TaleWorlds.CampaignSystem.GameMenus.GameMenu.ActivateGameMenu(menuId);
                Log.Info($"battles: the quest's menu {menuId} takes the result -- menu now {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}, " +
                         $"encounter {(PlayerEncounter.Current != null ? "open" : "closed")}");
            }
            catch (Exception ex)
            {
                Log.Info($"battles: the quest's menu {menuId} failed on the result: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
            }
        }

        /// <summary>The encounter menu runs PlayerEncounter.Update with the result (the menu is shown over the world again
        /// now that the fight is over: loot and prisoner screens, the captured-lord talk, captivity).</summary>
        private void ApplyResult()
        {
            try
            {
                Gameplay.Battle.BattleSummary.Begin("field fight");   // battle_summary_in_world: the result applied unseen
                // The fight started from the encounter's first state (Begin): natively the encounter menu has already
                // stepped it to Wait before the battle mission opens. Step it now, so the menu's update reads the result
                // (else it only takes that first step, and the encounter offers the fight again).
                if (PlayerEncounter.Current != null && PlayerEncounter.Current.EncounterState == PlayerEncounterState.Begin) PlayerEncounter.Update();
                var menu = Campaign.Current.CurrentMenuContext;
                if (menu?.GameMenu?.StringId == "encounter") menu.Refresh();
                else TaleWorlds.CampaignSystem.GameMenus.GameMenu.ActivateGameMenu("encounter");
                Log.Info($"battles: result applied by the encounter -- menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}, encounter {(PlayerEncounter.Current != null ? PlayerEncounter.Current.EncounterState.ToString() : "closed")}");
            }
            catch (Exception ex)
            {
                Log.Info($"battles: applying the result failed: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
            }
        }

        private static void FinishEncounter()
        {
            if (PlayerEncounter.Current == null)
            {
                return;
            }
            try
            {
                PlayerEncounter.Finish(false);
            }
            catch (Exception ex)
            {
                Log.Info($"battles: PlayerEncounter.Finish: {ex.GetType().Name}: {ex.Message}");
                typeof(Campaign).GetProperty("PlayerEncounter")?.GetSetMethod(true)?.Invoke(Campaign.Current, new object[] { null });
            }
        }

        private void UpdateShownBattle(Battle b)
        {
            Agent me = Mission.MainAgent;
            bool over = b.Event.IsFinalized || b.Event.HasWinner || !Campaign.Current.MapEventManager.MapEvents.Contains(b.Event) || Gameplay.Raids.RaidPresence.Owns(b.Event);
            bool far = me != null && (LivingWorld.MapToScene(b.Event.Position.ToVec2()) - me.Position.AsVec2).Length > ShowBattleRadius + 150f;
            if (over || far)
            {
                Log.Info($"battles: {(over ? "over" : "out of sight")}: {b.Event.EventType} ({b.Killed} fell here)");
                if (over && !far && (BattleSettings.FightShownEnds || BattleSettings.PartyPermanent) && Gameplay.Party.PartyPresence.Instance != null && !Gameplay.Raids.RaidPresence.Owns(b.Event))
                {
                    ShownBattleEnds(b);
                    _battles.Remove(b.Event);
                    return;
                }
                foreach (Fighter f in b.Fighters)
                {
                    _byAgent.Remove(f.Agent);
                    if (f.Agent.IsActive()) f.Agent.FadeOut(false, true);
                }
                _battles.Remove(b.Event);
                return;
            }
            Reinforce(b, ShownBattleMaxPerSide);
            if (BattleSettings.FightCloseIn) ShownEngage(b, 0.5f);
        }

        private static void Say(string text)
        {
            InformationManager.DisplayMessage(new InformationMessage(text, Colors.Yellow));
        }
    }
}
