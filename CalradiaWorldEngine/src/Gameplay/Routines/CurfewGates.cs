using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Interaction;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Routines
{
    /// <summary>
    /// The curfew (tools/design/WISHLIST_WORLD.md 1, "Gates and curfew"; D2 taken as the section's own rule): every
    /// night, for everyone, the gates of every town in the world -- castles too (curfew_castles), villages never -- shut
    /// after dark and open at dawn (NativeSettlementLoader.SetGates, the siege code's swing and passage faces).
    /// The watch opens them again for the player:
    /// - the owner's clan, and renowned members of the owner's realm (clan tier 3+), are let through on approach;
    /// - anyone else not at war with the town talks to a guard near the gate and pays (curfew_bribe, plus the town's
    ///   prosperity / 100); with no guard about, standing at the gate a few seconds brings the watchman's offer.
    /// A pass lasts the night: the gate swings open while the player is near it and shuts behind them.
    /// Gates under siege are the siege's (the loader's siege state, Settlement.IsUnderSiege): never touched here.
    /// Not yet: campaign parties' walkers opening the wicket (3c), and a guard walking to the gate first (needs F3).
    /// </summary>
    public class CurfewGates : MissionLogic
    {
        private const float GuardReach = 35f, PassOpen = 45f, PassClose = 70f, AskAfter = 4f;

        /// <summary>Settlements whose watch lets the player through tonight (cleared at dawn).</summary>
        private readonly HashSet<string> _passes = new HashSet<string>();
        /// <summary>Gates this curfew shut (only these are opened again: a siege's or a test's shut gates stay theirs).</summary>
        private readonly HashSet<string> _ours = new HashSet<string>();
        private float _timer, _atGate;
        private string _asked, _askedAt;
        private bool _inquiry;

        public static CurfewGates Instance => Mission.Current?.GetMissionBehavior<CurfewGates>();
        public int Shut { get; private set; }
        public int Opened { get; private set; }
        public int Bribes { get; private set; }
        public int PassOpenings { get; private set; }
        public string LastPass { get; private set; }
        /// <summary>Gate passage face switches made apart from the doors' (tests).</summary>
        public int FaceSwitches { get; private set; }

        /// <summary>Tests: curfew as if dark (true), as if day (false), or the clock's (null).</summary>
        public static bool? ForcedNight;

        public static bool Night => ForcedNight ?? (RoutineClock.Known ? RoutineClock.Dark : World.WorldClock.Now().Dark);

        public static bool Applies(Settlement s) =>
            BattleSettings.Curfew && s != null && (s.IsTown || s.IsCastle && BattleSettings.CurfewCastles);

        public override void OnMissionTick(float dt)
        {
            if (!BattleSettings.Curfew) return;
            _atGate += dt;
            if ((_timer -= dt) > 0f) return;
            _timer = 1f;
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            if (loader == null) return;
            bool night = Night;
            if (!night) _passes.Clear();
            Agent me = Mission.MainAgent;
            Vec2 at = me != null && me.IsActive() ? me.Position.AsVec2 : Vec2.Invalid;
            bool nearAny = false;
            bool faceSwitched = false, swung = false;
            // Nearest first, one settlement's doors a step and the next step 0.25 s on: every town's gates swinging in one
            // frame cost 308-340 ms at each dusk and dawn (the door scripts and bodies; performance lane's rides, 2026-10-20).
            foreach ((string id, float near) in loader.GatedSettlements().Select(x => (x, at.IsValid ? Nearest(loader, x, at) : float.MaxValue)).OrderBy(x => x.Item2).ToList())
            {
                Settlement s = Settlement.Find(id);
                if (!Applies(s) || loader.InSiegeState(id) || s.IsUnderSiege || Sieges.SiegeAlarm.Holds(id)) continue;   // (R-146: gates the alarm holds are the alarm's)
                if (near < PassOpen + 30f) nearAny |= Approach(s, near);
                bool pass = _passes.Contains(id);
                bool isOpen = loader.GatesOpen(id);
                if (!isOpen && !_ours.Contains(id)) continue;   // shut by someone else
                bool open = !night || pass && near < (isOpen ? PassClose : PassOpen);
                // Doors only: the shut gate is physical -- the doors' own collision, the watch's talk for the player. The gate
                // passage faces stay as they are: each switch walks the whole map's navmesh (~0.6 s a face id), and dusk and
                // dawn froze the game 1.2-1.4 s per gated town (performance run 2026-10-20 07:22), still 0.7-1.2 s at the
                // player's own town when only that one switched (run 20261020_074022). Townsfolk and walkers whose path
                // crosses a shut gate wait at its doors till dawn. (Sieges still switch them: NativeSettlementLoader.SetGates.)
                if (open != isOpen && !swung)
                {
                    swung = true;
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    loader.SetGates(id, open, false);
                    double ms = sw.Elapsed.TotalMilliseconds;
                    if (open && !night) _ours.Remove(id);
                    else _ours.Add(id);
                    if (open) Opened++;
                    else Shut++;
                    if (open && pass) PassOpenings++;
                    if (!open && night && at.IsValid && Settlements.SettlementPresence.Instance?.Inside == s)
                    {
                        // (The visited town's watch goes to the gate as it shuts: curfew_guard_walk.)
                        Vec3 gate = loader.GatePositions(id).OrderBy(g2 => (g2.AsVec2 - at).LengthSquared).FirstOrDefault();
                        People.SettlementPeople.Instance?.GuardsToGate(gate, 2);
                    }
                    Log.Info($"curfew: {s.Name} gates {(open ? "open" : "shut")}{(pass ? " (the player's pass)" : night ? " for the night" : " at dawn")} ({ms:F0} ms, {near:F0} m off)");
                }
                // (Passage faces a build before this one left shut: open again, once.)
                if (!faceSwitched && !loader.FacesOpen(id))
                {
                    loader.SetGateFaces(id, true);
                    faceSwitched = true;
                    FaceSwitches++;
                }
            }
            if (!nearAny) _atGate = 0f;
            if (swung) _timer = 0.25f;   // (the next settlement's doors, if any, a quarter second on)
        }

        private static float Nearest(NativeSettlementLoader loader, string id, Vec2 at)
        {
            float best = float.MaxValue;
            foreach (Vec3 g in loader.GatePositions(id)) best = Math.Min(best, (g.AsVec2 - at).Length);
            return best;
        }

        /// <summary>The player at a shut gate: the trusted are let through, others hear the watch's terms. Returns
        /// whether the player is standing at it (for the watchman's wait).</summary>
        private bool Approach(Settlement s, float near)
        {
            if (!Night || _passes.Contains(s.StringId)) return false;
            if (Trusted(s))
            {
                Grant(s, "the watch knows you");
                return false;
            }
            if (near > 25f) return false;
            if (_atGate < AskAfter || _inquiry || _askedAt == s.StringId && _asked == Day()) return true;
            _askedAt = s.StringId;
            _asked = Day();
            if (Enemy(s))
            {
                Say($"The gates of {s.Name} are shut for the night, and the watch will not open to an enemy.");
                return true;
            }
            if (GuardNear(s) != null)
            {
                Say($"The gates of {s.Name} are shut for the night. Talk to a guard at the gate: the watch opens for {Price(s)} denars.");
                return true;
            }
            // No guard on the ground: the watchman on the wall calls down.
            int price = Price(s);
            bool can = Hero.MainHero.Gold >= price;
            _inquiry = true;
            InformationManager.ShowInquiry(new InquiryData(
                s.Name.ToString(),
                $"The gates of {s.Name} are shut for the night. A watchman calls down from the wall: \"{price} denars and we open for you.\"" +
                (can ? "" : $"\n\nYou have only {Hero.MainHero.Gold}."),
                can, true, $"Pay {price}", "Wait for dawn",
                () => { _inquiry = false; Pay(s); },
                () => { _inquiry = false; }), false);
            return true;
        }

        private static string Day() => ((int)CampaignTime.Now.ToDays).ToString();

        public static bool Trusted(Settlement s)
        {
            Clan me = Clan.PlayerClan;
            if (s == null || me == null) return false;
            if (s.OwnerClan == me) return true;
            return s.MapFaction != null && s.MapFaction == me.MapFaction && me.Kingdom != null && me.Tier >= 3;
        }

        public static bool Enemy(Settlement s) =>
            s?.MapFaction != null && MobileParty.MainParty?.MapFaction != null && s.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction);

        public static int Price(Settlement s) => BattleSettings.CurfewBribe + (s?.Town != null ? (int)(s.Town.Prosperity / 100f) : 0);

        /// <summary>The player asks the watch (the guard's or the watchman's offer): free if trusted, else paid. False: an
        /// enemy, or not enough gold.</summary>
        public bool Pay(Settlement s)
        {
            if (s == null || Enemy(s)) return false;
            int price = Price(s);
            if (!Trusted(s) && Hero.MainHero.Gold < price)
            {
                Say($"The watch wants {price} denars; you have {Hero.MainHero.Gold}.");
                return false;
            }
            if (Trusted(s))
            {
                Grant(s, "the watch knows you");
                return true;
            }
            GiveGoldAction.ApplyForCharacterToSettlement(Hero.MainHero, s, price);
            Bribes++;
            Grant(s, $"{price} denars to the watch");
            return true;
        }

        private void Grant(Settlement s, string why)
        {
            if (!_passes.Add(s.StringId)) return;
            LastPass = $"{s.StringId}: {why}";
            Log.Info($"curfew: the watch of {s.Name} lets the player through tonight ({why})");
            Say($"{s.Name}: the watch opens the gate for you ({why}).");
        }

        public bool HasPass(Settlement s) => s != null && _passes.Contains(s.StringId);

        /// <summary>The shut-gate settlement a guard stands by (within reach of one of its gates), or null.</summary>
        public Settlement ShutGateBy(Agent guard)
        {
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            if (loader == null || guard == null || !Night) return null;
            foreach (string id in loader.GatedSettlements())
            {
                if (loader.GatesOpen(id) || _passes.Contains(id)) continue;
                Settlement s = Settlement.Find(id);
                if (!Applies(s) || loader.InSiegeState(id) || s.IsUnderSiege || Sieges.SiegeAlarm.Holds(id)) continue;   // (R-146: gates the alarm holds are the alarm's)
                if (Nearest(loader, id, guard.Position.AsVec2) < GuardReach) return s;
            }
            return null;
        }

        private Agent GuardNear(Settlement s)
        {
            foreach (Agent a in Mission.Agents)
            {
                if (IsGuard(a) && ShutGateBy(a) == s) return a;
            }
            return null;
        }

        private static HashSet<CharacterObject> _guardTroops;

        /// <summary>One of the watch: a soldier of the visited settlement's cast (its guards), or any culture's town guard
        /// troop -- not a party's soldier passing by, not of the player's side.</summary>
        public static bool IsGuard(Agent a)
        {
            Agent me = Mission.Current?.MainAgent;
            if (a == null || a == me || !a.IsHuman || !a.IsActive() || !(a.Character is CharacterObject c) || c.IsHero) return false;
            if (me != null && (a.Team != null && a.Team == me.Team || a.IsEnemyOf(me))) return false;
            People.SettlementPeople.Person p = People.SettlementPeople.Instance?.Of(a);
            if (p != null) return c.IsSoldier || p.SpotTag != null && p.SpotTag.Contains("guard");
            if (_guardTroops == null)
            {
                _guardTroops = new HashSet<CharacterObject>(TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObjectTypeList<CultureObject>()
                    .SelectMany(k => new[] { k.Guard, k.PrisonGuard }).Where(x => x != null));
            }
            return _guardTroops.Contains(c);
        }

        private static void Say(string text) => InformationManager.DisplayMessage(new InformationMessage(text, new Color(0.85f, 0.8f, 0.65f)));

        protected override void OnEndMission()
        {
            _passes.Clear();
            _ours.Clear();
            ForcedNight = null;
        }
    }

    /// <summary>"Pay the watch to open the gate": a guard standing by a shut gate at night (CurfewGates). Registered
    /// ahead of the talk handlers so the guard's usual dialogue does not take it.</summary>
    public class CurfewGateHandler : IInteractionHandler
    {
        public string Id => "curfew";

        public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
        {
            verb = null;
            CurfewGates gates = CurfewGates.Instance;
            if (gates == null || !(target is Agent agent) || !CurfewGates.IsGuard(agent)) return false;
            Mission m = Mission.Current;
            if (m == null || m.Mode == MissionMode.Battle || m.Mode == MissionMode.Conversation) return false;
            Settlement s = gates.ShutGateBy(agent);
            if (s == null || CurfewGates.Enemy(s)) return false;
            verb = CurfewGates.Trusted(s) ? new TextObject("Ask the watch to open the gate") : new TextObject($"Pay the watch {CurfewGates.Price(s)} denars to open the gate");
            return true;
        }

        public bool Interact(Agent player, IFocusable target)
        {
            CurfewGates gates = CurfewGates.Instance;
            Settlement s = target is Agent agent ? gates?.ShutGateBy(agent) : null;
            if (s == null) return false;
            return gates.Pay(s);
        }
    }
}
