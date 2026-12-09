using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Companions;
using CalradiaWorldEngine.Gameplay.Knowledge;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// What fills a tavern pocket beyond its music, board and brawls (ALIVE_WORLD.md 4.3 - 4.8), each behind its own switch:
    /// <list type="bullet">
    /// <item><b>alive_tavern_drink:</b> "A round for the house!" to the barmaid (3 denars a patron, recent morale +2):
    /// she walks the room serving, the patrons take the mug and cheer. Each drink makes you drunker (a level up to 4 that
    /// wears off in real minutes): slower on your feet, and a patron lets slip a rumour that is true.</item>
    /// <item><b>alive_tavern_group_brawl:</b> the patron's friends join his side (the player's companions yours), the
    /// bystanders back to the walls.</item>
    /// <item><b>alive_tavern_audience:</b> patrons gather round the board game and cheer when it ends.</item>
    /// <item><b>alive_tavern_dancing:</b> two patrons dance to the musicians, others applaud.</item>
    /// <item><b>alive_tavern_dice:</b> dice with a patron for 10, 25 or 50 denars; loading the dice is a Roguery check,
    /// and being caught is a brawl.</item>
    /// <item><b>alive_tavern_bard:</b> the bard sings your deeds as this town has heard them, in lines on the screen;
    /// renown +1 the first time a deed is sung here; a fee has him carry it to other towns, bigger.</item>
    /// </list>
    /// </summary>
    public sealed class TavernExtras : MissionLogic
    {
        public static TavernExtras Instance => Mission.Current?.GetMissionBehavior<TavernExtras>();

        /// <summary>How drunk the player is (0-4), wearing off one level in 150 real seconds.</summary>
        public static float Drunk { get; private set; }

        private float _t, _next, _drunkSince;
        private bool _slowed;
        private bool _boardWatched;
        private readonly List<Agent> _watchers = new List<Agent>();
        private float _watchEnds;
        private readonly List<Agent> _dancers = new List<Agent>();
        private float _danceUntil, _nextDance = 30f;
        private Agent _maid;
        private readonly Queue<Agent> _toServe = new Queue<Agent>();
        private float _nextServe;
        private readonly Queue<(float At, string Line)> _song = new Queue<(float, string)>();

        public int Rounds { get; private set; }
        public int DiceGames { get; private set; }
        public int Songs { get; private set; }
        public int Dances { get; private set; }
        public int Audiences { get; private set; }
        public string LastSong { get; private set; } = "";
        public string LastDice { get; private set; } = "";

        /// <summary>At a tavern: in its room, or by the drinkers before its shut door (alive_tavern_yard).</summary>
        private static bool InTavern => TavernLife.PlayerAtTavern;
        private static bool InRoom => Interiors.Interiors.IsInside && Interiors.Interiors.Current?.LocationId == "tavern";
        private static Settlement Town => TavernLife.TavernTown;

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            try
            {
                Sing();
                Serve();
                if (_t < _next) return;
                _next = _t + 0.5f;
                Sober();
                if (!InTavern) { Reset(); return; }
                if (!InRoom) return;   // (the yard's drinkers keep their chairs: no ring round the board, no dancing)
                if (BattleSettings.AliveTavernAudience) Audience();
                if (BattleSettings.AliveTavernDancing) Dancing();
            }
            catch (Exception e)
            {
                Log.Info($"tavern extras: {e.GetType().Name}: {e.Message}");
                _next = _t + 10f;
            }
        }

        protected override void OnEndMission() { Reset(); Drunk = 0f; }

        private void Reset()
        {
            _watchers.Clear();
            _dancers.Clear();
            _toServe.Clear();
            _song.Clear();
            _maid = null;
            _boardWatched = false;
        }

        internal static IEnumerable<Agent> PatronsNear(Agent me, float within) => Patrons(within);

        internal static void WalkTo(Agent a, Vec3 to, float speed) => Walk(a, to, speed);

        private static IEnumerable<Agent> Patrons(float within = 18f)
        {
            Agent me = Agent.Main;
            if (me == null) return Enumerable.Empty<Agent>();
            return Mission.Current.Agents.Where(a => TavernBrawl.IsPatron(a) && (a.Position - me.Position).Length < within);
        }

        private static bool Navigable(Vec3 p)
        {
            var face = PathFaceRecord.NullFaceRecord;
            Mission.Current.Scene.GetNavMeshFaceIndex(ref face, p, true);
            return face.IsValid();
        }

        private static void Walk(Agent a, Vec3 to, float speed = -1f)
        {
            if (a == null || !a.IsActive() || !a.IsAIControlled || !Navigable(to)) return;
            if (a.IsUsingGameObject && TavernLife.Instance?.IsYardDrinker(a) == true) return;   // (a yard's drinker on his chair stays on it)
            var wp = new WorldPosition(Mission.Current.Scene, to);
            if (speed > 0f) a.SetMaximumSpeedLimit(speed, false);
            a.SetScriptedPosition(ref wp, false);
        }

        // ---------------------------------------------------------------- drink

        private void Sober()
        {
            if (Drunk <= 0f && !_slowed) return;
            if (Drunk > 0f && _t - _drunkSince > 150f) { Drunk = Math.Max(0f, Drunk - 1f); _drunkSince = _t; }
            Agent me = Agent.Main;
            if (me == null || !me.IsActive()) return;
            // On their feet slower: a tenth a level (the engine's own limit multiplier).
            try
            {
                me.SetMaximumSpeedLimit(Drunk > 0f ? 1f - 0.1f * Drunk : -1f, Drunk > 0f);
                _slowed = Drunk > 0f;
            }
            catch (Exception) { }
        }

        public void BuyRound()
        {
            Agent me = Agent.Main;
            var patrons = Patrons(20f).ToList();
            int cost = Math.Max(15, Math.Min(60, 3 * patrons.Count));
            GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, cost, false);
            MobileParty.MainParty.RecentEventsMorale += 2f;
            Rounds++;
            Drunk = Math.Min(4f, Drunk + 1f);
            _drunkSince = _t;
            _maid = Mission.Current.Agents.Where(a => a.IsActive() && a.IsHuman && (a.Character as CharacterObject)?.Occupation == Occupation.TavernWench)
                .OrderBy(a => me != null ? (a.Position - me.Position).LengthSquared : 0f).FirstOrDefault();
            _toServe.Clear();
            foreach (Agent p in patrons.Take(6)) _toServe.Enqueue(p);
            _nextServe = _t + 1f;
            InformationManager.DisplayMessage(new InformationMessage($"A round for the house! ({cost} denars)", Colors.Yellow));
            Log.Info($"tavern: a round for {patrons.Count} patrons, {cost} denars, the maid {_maid?.Name.ToString() ?? "none"}");
        }

        private void Serve()
        {
            if (_toServe.Count == 0 || _t < _nextServe) return;
            Agent p = _toServe.Dequeue();
            _nextServe = _t + 4f;
            if (p == null || !p.IsActive()) return;
            if (_maid != null && _maid.IsActive())
            {
                Vec3 at = p.Position + (_maid.Position - p.Position).NormalizedCopy() * 1.1f;
                Walk(_maid, at);
                _maid.SetLookAgent(p);
                Happenings.PoseAny(_maid, "act_barmaid_serve_and_talk_to_customer", "act_barmaid_serve");
            }
            Happenings.PoseAny(p, "act_cheer_" + (1 + (int)(p.Index % 4)), "act_cheering_low_0" + (1 + (int)(p.Index % 9)));
        }

        /// <summary>A patron's loosened tongue: a rumour this town holds (true ones when you are drunk).</summary>
        public static string Rumour()
        {
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            Settlement town = Town;
            bool news = k != null && KnowledgeBehavior.Active && town != null;
            var facts = news ? k.HeldBy(town).Where(f => !f.PlayerKnows && (Drunk > 0f ? f.Truth == Truth.True : true)).OrderByDescending(f => f.When).Take(6).ToList() : null;
            // tavern_place_rumours (VALLEY_RPG_PLAN.md item 2): a place of the land's, by name and way, three times in five when the town has news, always when it has none.
            if (BattleSettings.TavernPlaceRumours && town != null && (facts == null || facts.Count == 0 || MBRandom.RandomFloat < 0.6f))
            {
                CalradiaWorldEngine.Gameplay.Logic.PlaceLead lead = ValleyLeads.Tell(town, "a patron");
                if (lead != null) return lead.Rumour;
            }
            if (!news) return "Nothing but the price of ale, friend.";
            if (facts.Count == 0) return "Nothing new, friend. Same old gossip.";
            Fact pick = facts[MBRandom.RandomInt(facts.Count)];
            k.PlayerLearn(pick, "a patron in " + town.Name + "'s tavern" + (Drunk > 0f ? ", drunk and talkative" : ""));
            return pick.Text;
        }

        // ---------------------------------------------------------------- the board game's audience

        private void Audience()
        {
            MissionBoardGameLogic_ logic = new MissionBoardGameLogic_(TavernLife.Instance);
            Agent me = Agent.Main;
            if (me == null) return;
            if (logic.InProgress && !_boardWatched)
            {
                _boardWatched = true;
                _watchers.Clear();
                int k = 0;
                foreach (Agent p in Patrons(14f).OrderBy(a => (a.Position - me.Position).LengthSquared).Take(4))
                {
                    double ang = 2.5 + k++ * 0.6;
                    Vec3 at = me.Position + new Vec3((float)Math.Cos(ang) * 2.3f, (float)Math.Sin(ang) * 2.3f, 0f);
                    Walk(p, at, 1.4f);
                    _watchers.Add(p);
                }
                if (_watchers.Count > 0) { Audiences++; Log.Info($"tavern: {_watchers.Count} patrons gather round the board game"); }
            }
            else if (_boardWatched && !logic.InProgress)
            {
                _boardWatched = false;
                int k = 0;
                foreach (Agent p in _watchers.Where(a => a.IsActive())) Happenings.PoseAny(p, "act_cheering_low_0" + (1 + k++ % 9), "act_applaud_" + (1 + k % 7));
                _watchEnds = _t + 8f;
            }
            else if (!_boardWatched && _watchers.Count > 0 && _t > _watchEnds)
            {
                foreach (Agent p in _watchers.Where(a => a.IsActive())) { try { p.DisableScriptedMovement(); p.SetMaximumSpeedLimit(-1f, false); p.SetActionChannel(0, ActionIndexCache.act_none, ignorePriority: true); } catch (Exception) { } }
                _watchers.Clear();
            }
            else if (_boardWatched && _watchers.Count > 0 && logic.InProgress)
            {
                // Hold the ring: heads turned to the board.
                foreach (Agent p in _watchers.Where(a => a.IsActive() && (a.Position - me.Position).Length < 3.2f)) p.SetLookAgent(me);
            }
        }

        /// <summary>Reads the board game logic (a thin wrapper so a missing logic is a plain "not in progress").</summary>
        private readonly struct MissionBoardGameLogic_
        {
            private readonly TavernLife _life;
            public MissionBoardGameLogic_(TavernLife life) { _life = life; }
            public bool InProgress { get { try { return _life?.BoardGame != null && _life.BoardGame.IsGameInProgress; } catch (Exception) { return false; } } }
        }

        // ---------------------------------------------------------------- dancing

        private void Dancing()
        {
            TavernLife life = TavernLife.Instance;
            if (life?.Group == null || life.Musicians == 0) return;
            if (_dancers.Count > 0)
            {
                if (_t > _danceUntil || _dancers.Any(d => !d.IsActive()))
                {
                    foreach (Agent d in _dancers.Where(a => a.IsActive())) { try { d.SetActionChannel(0, ActionIndexCache.act_none, ignorePriority: true); d.DisableScriptedMovement(); if (BattleSettings.AliveTavernFixes) d.SetMaximumSpeedLimit(-1f, false); } catch (Exception) { } }   // (alive_tavern_fixes: the dancers' 1.6 m/s walk to the floor is lifted after)
                    _dancers.Clear();
                    _nextDance = _t + 180f;
                }
                return;
            }
            if (_t < _nextDance) return;
            Vec3 c = life.Group.GameEntity.GlobalPosition;
            Vec2 fwd = life.Group.GameEntity.GetGlobalFrame().rotation.f.AsVec2.Normalized();
            var pool = Patrons(60f).Where(a => (a.Position - c).Length < 25f).OrderBy(a => (a.Position - c).LengthSquared).Take(5).ToList();
            if (pool.Count < 3) { _nextDance = _t + 60f; return; }
            Vec3 floor = c + new Vec3(fwd.x * 3.5f, fwd.y * 3.5f, 0f);
            for (int i = 0; i < 2; i++)
            {
                Agent d = pool[i];
                Walk(d, floor + new Vec3(i == 0 ? -0.7f : 0.7f, 0f, 0f), 1.6f);
                _dancers.Add(d);
            }
            _danceUntil = _t + 60f;
            Dances++;
            Log.Info($"tavern: {pool.Count - 2} patrons clap as two dance by the musicians");
            // Once they have arrived (the next ticks), the dance and the applause.
            _pendingDance = pool;
            _danceStart = _t + 5f;
        }

        private List<Agent> _pendingDance;
        private float _danceStart;

        private void StartDance()
        {
            if (_pendingDance == null || _t < _danceStart) return;
            var pool = _pendingDance;
            _pendingDance = null;
            for (int i = 0; i < pool.Count; i++)
            {
                if (!pool[i].IsActive()) continue;
                // (native's act_dance_norse is in the dancers' and musicians' sets only: a patron had no clip and stood still. town_idles
                // adds act_cwe_dance_norse to every town set.)
                if (i < 2) { if (BattleSettings.TownIdles) Happenings.PoseAny(pool[i], "act_dance_norse", "act_cwe_dance_norse"); else Happenings.PoseAny(pool[i], "act_dance_norse"); }
                else Happenings.PoseAny(pool[i], "act_applaud_" + (1 + i % 7), "act_cheering_low_0" + (1 + i % 9));
            }
        }

        // ---------------------------------------------------------------- dice

        private static int _stake;

        public static void AddDialogs(CampaignGameStarter st)
        {
            // The barmaid: a round for the house.
            st.AddPlayerLine("cwe_tavern_round", "tavernmaid_talk", "cwe_tavern_round_r", "{=cwe_tavern_round}A round for the house! (about {CWE_TAV_ROUND} denars)",
                RoundCondition, () => Instance?.BuyRound(), 90, RoundClickable);
            st.AddDialogLine("cwe_tavern_round_r", "cwe_tavern_round_r", "close_window", "{=cwe_tavern_round_r}Bless you, {?PLAYER.GENDER}madam{?}sir{\\?}! Mugs for everyone!", null, null);

            // A patron: dice, a rumour.
            st.AddPlayerLine("cwe_tavern_dice", "cwe_brawl", "cwe_dice", "{=cwe_tavern_dice}Care for a game of dice?", () => BattleSettings.AliveTavernDice && InTavern, null, 60);
            ArmWrestle.AddDialogs(st);
            st.AddPlayerLine("cwe_tavern_rumour", "cwe_brawl", "cwe_rumour_r", "{=cwe_tavern_rumour}Heard anything worth hearing?", () => BattleSettings.AliveTavernDrink && InTavern, Gossip, 55);
            st.AddDialogLine("cwe_rumour_r", "cwe_rumour_r", "close_window", "{=!}{CWE_TAV_ANSWER}", null, null);
            st.AddDialogLine("cwe_dice", "cwe_dice", "cwe_dice_bet", "{=cwe_tavern_dice_a}Aye, why not. How much?", null, null);
            st.AddPlayerLine("cwe_dice_10", "cwe_dice_bet", "cwe_dice_r", "{=cwe_tavern_dice_10}Ten denars.", null, () => Roll(10, false), 100, (out TextObject why) => CanBet(10, out why));
            st.AddPlayerLine("cwe_dice_25", "cwe_dice_bet", "cwe_dice_r", "{=cwe_tavern_dice_25}Twenty-five.", null, () => Roll(25, false), 100, (out TextObject why) => CanBet(25, out why));
            st.AddPlayerLine("cwe_dice_50", "cwe_dice_bet", "cwe_dice_r", "{=cwe_tavern_dice_50}Fifty.", null, () => Roll(50, false), 100, (out TextObject why) => CanBet(50, out why));
            st.AddPlayerLine("cwe_dice_cheat", "cwe_dice_bet", "cwe_dice_r", "{=cwe_tavern_dice_cheat}Fifty, and these dice are a little... kinder to me. (Roguery)", null, () => Roll(50, true), 90, (out TextObject why) => CanBet(50, out why));
            st.AddPlayerLine("cwe_dice_no", "cwe_dice_bet", "close_window", "{=cwe_tavern_dice_no}On second thought, no.", null, null, 1);
            st.AddDialogLine("cwe_dice_r", "cwe_dice_r", "close_window", "{=!}{CWE_TAV_ANSWER}", null, null);

            // The bard.
            st.AddDialogLine("cwe_bard_start", "start", "cwe_bard", "{=cwe_bard_greet}Aye? A song, perhaps? I know a few, and some of them are even true.", IsBard, null, 200);
            st.AddPlayerLine("cwe_bard_sing", "cwe_bard", "cwe_bard_r", "{=cwe_bard_sing}Sing of my deeds, bard.", null, () => SingGuarded(false));
            st.AddPlayerLine("cwe_bard_pay", "cwe_bard", "cwe_bard_r", "{=cwe_bard_pay}A hundred denars, and carry my song to the next towns.", null, () => SingGuarded(true), 90, (out TextObject why) => CanBet(100, out why));
            st.AddPlayerLine("cwe_bard_bye", "cwe_bard", "close_window", "{=cwe_bard_bye}Another time.", null, null, 1);
            st.AddDialogLine("cwe_bard_r", "cwe_bard_r", "close_window", "{=!}{CWE_TAV_ANSWER}", null, null);
        }

        private static bool RoundCondition()
        {
            if (!BattleSettings.AliveTavernDrink || !InTavern) return false;
            int n = Instance != null ? Patrons(20f).Count() : 0;
            _roundCost = Math.Max(15, Math.Min(60, 3 * n));
            MBTextManager.SetTextVariable("CWE_TAV_ROUND", _roundCost);
            return true;
        }

        private static int _roundCost = 15;

        private static bool RoundClickable(out TextObject why)
        {
            why = null;
            // alive_tavern_fixes: what the round will cost, not its least (15 let a purse of 20 buy a round of 60).
            if (Hero.MainHero.Gold >= (BattleSettings.AliveTavernFixes ? _roundCost : 15)) return true;
            why = new TextObject("{=cwe_alive_nocoin}You haven't the coin.");
            return false;
        }

        private static bool CanBet(int amount, out TextObject why)
        {
            why = null;
            if (Hero.MainHero.Gold >= amount) return true;
            why = new TextObject("{=cwe_alive_nocoin}You haven't the coin.");
            return false;
        }

        private static void Gossip()
        {
            MBTextManager.SetTextVariable("CWE_TAV_ANSWER", Rumour());
        }

        private static void Roll(int stake, bool cheat)
        {
            TavernExtras self = Instance;
            if (self != null) self.DiceGames++;
            int mine = MBRandom.RandomInt(1, 7) + MBRandom.RandomInt(1, 7), theirs = MBRandom.RandomInt(1, 7) + MBRandom.RandomInt(1, 7);
            string answer;
            bool caught = false;
            if (cheat)
            {
                float chance = 0.35f + Hero.MainHero.GetSkillValue(DefaultSkills.Roguery) / 400f;
                Hero.MainHero.AddSkillXp(DefaultSkills.Roguery, 20f);
                if (MBRandom.RandomFloat < chance) mine = Math.Max(mine, 10 + MBRandom.RandomInt(0, 3));
                else caught = true;
            }
            if (caught)
            {
                GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, stake, false);
                answer = "Those dice are loaded! Cheat! (You lose your stake.)";
                Agent patron = TavernBrawlPatron();
                if (patron != null && TavernBrawl.BrawlHere) TavernBrawl.StartSoon(patron);   // (tavern_brawl_room_cut: none inside)
            }
            else if (mine > theirs)
            {
                GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, stake, false);
                answer = $"You throw {mine}, he throws {theirs}. You win {stake} denars.";
            }
            else if (mine < theirs)
            {
                GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, stake, false);
                answer = $"You throw {mine}, he throws {theirs}. You lose {stake} denars.";
            }
            else answer = $"Both throw {mine}. The stake stands.";
            if (self != null) self.LastDice = answer;
            MBTextManager.SetTextVariable("CWE_TAV_ANSWER", answer);
            InformationManager.DisplayMessage(new InformationMessage(answer, caught ? Colors.Red : Colors.Yellow));
            try { Mission.Current.MakeSound(SoundEvent.GetEventIdFromString("event:/mission/movement/foley/minigame/stick_diceroll"), Agent.Main.Position, false, true, -1, -1); } catch (Exception) { }
            Log.Info($"tavern: dice for {stake}{(cheat ? " (loaded)" : "")}: {answer}");
        }

        private static Agent TavernBrawlPatron() => (Agent)Campaign.Current.ConversationManager.OneToOneConversationAgent;

        // ---------------------------------------------------------------- the bard

        private static bool IsBard()
        {
            if (!BattleSettings.AliveTavernBard || !InTavern) return false;
            Agent a = (Agent)Campaign.Current.ConversationManager.OneToOneConversationAgent;
            return a != null && (a.Character as CharacterObject)?.Occupation == Occupation.Musician;
        }

        private static readonly Dictionary<DeedKind, string[]> Verses = new Dictionary<DeedKind, string[]>
        {
            [DeedKind.Victory] = new[]
            {
                "Against {WHO} they stood, and the field was red;",
                "{PLAYER} held the line while the others fled.",
                "Sing of the hour when {WHO} broke and ran,",
                "And the captain walked home as a free man can.",
            },
            [DeedKind.Defeat] = new[]
            {
                "At {WHO}'s hands the day was lost, they say,",
                "But {PLAYER} marched on, and lived to fight another day.",
                "No song for the winners, no wreath for the dead;",
                "Sing of the ones who came home instead.",
            },
            [DeedKind.Raid] = new[]
            {
                "The smoke over {WHO} was seen for a day,",
                "And the hearths of the poor were taken away.",
                "{PLAYER} rode in with torches and left with the grain;",
                "The widows of {WHO} will not sing that refrain.",
            },
            [DeedKind.Execution] = new[]
            {
                "They brought out {WHO} in the cold of the morn;",
                "{PLAYER}'s word was the last that he heard.",
                "Justice, some call it; others, a sin;",
                "But the crowd stood silent, and the axe fell in.",
            },
            // (The kinds that only travel as news had no verses, and the newest deed is the one sung: a finished task made the
            // bard's line throw. Every finished quest is a Job deed.)
            [DeedKind.Helped] = new[]
            {
                "A cart in the ditch and the night coming on,",
                "And {PLAYER} got down where the others rode on.",
                "No battle, no banner, no blood on the hay;",
                "Sing of a hand lent along the way.",
            },
            [DeedKind.Contest] = new[]
            {
                "The flags were out and the field was full,",
                "And {PLAYER} stepped up when the day was dull.",
                "They cheered at the gate and they cheered at the stand;",
                "Sing of the prize and the steady hand.",
            },
            [DeedKind.Job] = new[]
            {
                "A task for {WHO}, and the road was long,",
                "But {PLAYER} came back, and so comes the song.",
                "Not every deed is a deed of the sword;",
                "Sing of a promise kept, and its small reward.",
            },
            [DeedKind.Crime] = new[]
            {
                "They say in the market, they say at the gate,",
                "That {PLAYER} was seen where the watch came late.",
                "I name no names and I point no hand;",
                "But the song goes round, as you'll understand.",
            },
        };

        /// <summary>The song of any other deed (0.1.1): help on the road, a contest, a task done, a crime seen. Verses holds the
        /// four fight kinds only, and the newest deed is the one sung: in 0.1 every finished quest (a Job deed) made "Sing of my
        /// deeds" throw in its conversation consequence.</summary>
        private static readonly string[] OtherDeed =
        {
            "They speak of {PLAYER} on the roads and in the square,",
            "Of a deed done lately, and done with care.",
            "I have not the whole of it, so I'll not pretend;",
            "But the tale is told, and the song has no end.",
        };

        private static int _songThrew;

        /// <summary>0.1.1: the song's line as a conversation consequence that can't take the game down (the voice lane's guard,
        /// CweVoiceOverModel): anything it throws is logged and the bard answers that he has lost the tune.</summary>
        private static void SingGuarded(bool pay)
        {
            try { Instance?.SingOfPlayer(pay); }
            catch (Exception e)
            {
                if (_songThrew++ < 5) Log.Info($"tavern: the bard's song threw {e.GetType().Name}: {e.Message}");
                MBTextManager.SetTextVariable("CWE_TAV_ANSWER", "Forgive me, friend, the tune's gone clean out of my head. Another time.");
            }
        }

        private static string Fill(string line, string who) =>
            line.Replace("{WHO}", string.IsNullOrEmpty(who) ? "the enemy" : who).Replace("{PLAYER}", Hero.MainHero.FirstName?.ToString() ?? Hero.MainHero.Name.ToString());

        public void SingOfPlayer(bool pay)
        {
            Settlement town = Town;
            string reply;
            // The deeds this town has heard: the session's own (Deeds) plus the deed facts it holds.
            var deeds = Deeds.All.Where(d => d.When.ElapsedDaysUntilNow <= 14f).ToList();
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            var heard = k != null && KnowledgeBehavior.Active && town != null
                ? k.HeldBy(town).Where(f => f.Kind == FactKind.Deed && f.Text.Contains("a stranger") || f.Kind == FactKind.Deed && f.Text.Contains(Hero.MainHero.Name.ToString())).OrderByDescending(f => f.When).Take(2).ToList()
                : new List<Fact>();
            if (deeds.Count == 0 && heard.Count == 0)
            {
                reply = "I've no song of you yet, friend. Come back after you have done something worth singing.";
                MBTextManager.SetTextVariable("CWE_TAV_ANSWER", reply);
                return;
            }
            Deed deed = deeds.LastOrDefault();
            _song.Clear();
            float at = _t + 3f;
            if (deed != null)
            {
                string[] verses = Verses.TryGetValue(deed.Kind, out string[] own) ? own : OtherDeed;
                foreach (string v in verses) { _song.Enqueue((at, Fill(v, deed.Who))); at += 4.5f; }
            }
            foreach (Fact f in heard) { _song.Enqueue((at, "And they say in the markets: " + f.Text)); at += 4.5f; }
            Songs++;
            LastSong = deed != null ? deed.Kind.ToString() : "heard";
            string key = "bard|" + (town?.StringId ?? "") + "|" + (deed != null ? deed.Kind + "|" + deed.Who + "|" + (int)deed.When.ToDays : "heard");
            bool first = HappeningsBehavior.Instance != null && !HappeningsBehavior.Instance.Outcomes.Any(o => o.StartsWith("Bard|") && o.EndsWith("|" + key));
            if (first)
            {
                if (deed == null || deed.Kind != DeedKind.Crime || !BattleSettings.AliveTavernFixes) GainRenownAction.Apply(Hero.MainHero, 1f, false);   // (alive_tavern_fixes: no renown for a song of your crimes)
                HappeningsBehavior.Instance?.Record("Bard", new Vec2(0f, 0f), key);
            }
            if (deed != null && (deed.Kind == DeedKind.Raid || deed.Kind == DeedKind.Execution) && town != null)
            {
                bool victims = !string.IsNullOrEmpty(deed.Who) && (town.Name.ToString() == deed.Who || town.BoundVillages.Any(v => v.Settlement.Name.ToString() == deed.Who));
                if (victims) foreach (Hero n in town.Notables) ChangeRelationAction.ApplyPlayerRelation(n, -3, false, true);
            }
            bool hearsay = BattleSettings.AliveTavernFixes && pay && deed == null;   // (alive_tavern_fixes) only market talk to sing: nothing of the player's to carry on, so no fee is taken
            if (hearsay) pay = false;
            if (pay)
            {
                GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, 100, false);
                if (k != null && KnowledgeBehavior.Active && deed != null)
                {
                    Vec2 map = town != null ? town.Position.ToVec2() : MobileParty.MainParty.Position.ToVec2();
                    k.Add(new Fact
                    {
                        Kind = FactKind.Deed, Importance = Importance.Regional, Truth = Truth.Distorted,
                        Text = $"A bard sings that {Hero.MainHero.Name} {(deed.Kind == DeedKind.Victory ? "broke " + deed.Who + " single-handed" : deed.Kind == DeedKind.Defeat ? "held out against " + deed.Who + " to the last" : deed.Kind == DeedKind.Raid ? "put " + deed.Who + " to the torch" : "had " + deed.Who + " put to the axe")}.",
                        X = map.x, Y = map.y, Settlement = town?.StringId, ByPlayer = true,
                    });
                }
            }
            reply = pay ? "A hundred denars buys a lot of verses. By the next full moon they'll be singing it in the next towns, and I might add a flourish or two."
                        : hearsay ? "I've only market talk of you, friend, and that travels by itself. Keep your silver. Listen, then."
                        : "Listen, then. I made this one on the road.";
            MBTextManager.SetTextVariable("CWE_TAV_ANSWER", reply);
            Log.Info($"tavern: the bard sings {LastSong} ({_song.Count} lines, {(pay ? "paid" : "free")}, {(first ? "first time here" : "heard before")})");
        }

        private void Sing()
        {
            StartDance();
            while (_song.Count > 0 && _t >= _song.Peek().At)
            {
                var line = _song.Dequeue();
                InformationManager.DisplayMessage(new InformationMessage("♪ " + line.Line, Colors.Yellow));
                if (_song.Count == 0)
                {
                    int k = 0;
                    foreach (Agent p in Patrons(14f).Take(5)) Happenings.PoseAny(p, "act_applaud_" + (1 + k++ % 7), "act_cheering_low_0" + (1 + k % 9));
                }
            }
        }

        // ---------------------------------------------------------------- the group brawl

        /// <summary>The patron's friends and the player's companions join; the rest of the room backs to the walls.</summary>
        public static void GatherSides(Agent me, Agent patron, List<Agent> sideA, List<Agent> sideB)
        {
            if (!BattleSettings.AliveTavernGroupBrawl) return;
            var rnd = new Random((int)(Mission.Current.CurrentTime * 100f));
            Vec3 centre = (me.Position + patron.Position) * 0.5f;
            // fist_fights_ai_fight: only men on the ring's floor join (a drinker on the room's gallery, 5 m up, cannot reach it: Sargot's
            // tavern room has its cast on more than one floor, L3 20261127_081859).
            bool floorOnly = BattleSettings.FistFightsAiFight;
            foreach (Agent p in Patrons(40f).Where(a => a != patron && (a.Position - centre).Length < 12f && (!floorOnly || Math.Abs(a.Position.z - me.Position.z) < 1.2f)).OrderBy(a => (a.Position - centre).LengthSquared).ToList())
            {
                if (sideB.Count < 4 && rnd.NextDouble() < 0.45) { sideB.Add(p); continue; }
                // Everyone else out of the ring.
                Vec3 away = p.Position + (p.Position - centre).NormalizedCopy() * 5f;
                Walk(p, away, 1.8f);
            }
            Banter b = Banter.Instance;
            if (b != null)
            {
                foreach (Agent c in b.NearCompanions().Where(a => (a.Position - centre).Length < 20f).Take(2)) if (!sideA.Contains(c)) sideA.Add(c);
            }
            Log.Info($"tavern: the brawl draws {sideA.Count - 1} more to the player's side and {sideB.Count - 1} to the patron's");
        }

        /// <summary>The ring clears: after a brawl the bystanders are let go.</summary>
        public static void Release()
        {
            foreach (Agent p in Patrons(40f)) { try { if (p.IsAIControlled && !FistFights.Instance.Fighting(p)) { p.DisableScriptedMovement(); p.SetMaximumSpeedLimit(-1f, false); } } catch (Exception) { } }
        }
    }
}
