using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.World;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Wilderness
{
    /// <summary>
    /// Life in the wilderness (WILDERNESS_DESIGN.md phases B-D, the gameplay side), behind battle_settings wilderness=1.
    /// The sites come from tools/world/wilderness.py; this streams who lives at each within <see cref="ShowRadius"/> m of
    /// the player, and what comes and goes there with the campaign:
    /// <list type="bullet">
    /// <item><b>People</b>, from the owner's culture (the owner follows its castle or town: culture, garrison, realm):
    /// <list type="bullet">
    /// <item>inns: an innkeeper, a maid, a musician and travellers, who talk (WildDialogue): rest, a round of drinks,
    /// news, mercenaries from the owner town's pool;</item>
    /// <item>relay posts: a keeper and a groom;</item>
    /// <item>trading posts: a merchant trading from the owner town's market (the town's branch office: decision 4
    /// recommended);</item>
    /// <item>forts, towers and tolls: men of the owner's garrison (forts 6, towers 2, a toll guard who takes the toll);</item>
    /// <item>mills, working sites and shielings: villagers at work by day, gone at night and while the village is
    /// looted;</item>
    /// <item>hermitages: a hermit by day.</item>
    /// </list></item>
    /// <item><b>Camps that come and go</b> on the campgrounds outside towns and castles (derived each poll, nothing
    /// saved): an army gathering at the owner settlement pitches tents and fires there (its men are the real parties,
    /// shown by PartyPresence); a tournament in the town holds a fair (stalls, traders, a crowd); a bound village looted
    /// sends its refugees to camp there (decision 8 recommended: visual only). Each strikes when its cause ends.</item>
    /// <item><b>Signal fires</b> (decision 7 recommended: a warning only): a beacon lights when an enemy army is within
    /// <see cref="BeaconThreat"/> m, and the player hears of it when in the owner's realm.</item>
    /// <item><b>Ruins</b> (decision 10 recommended: loot caches only): a cache at a ruin, once every
    /// <see cref="RuinCooldownDays"/> days.</item>
    /// </list>
    /// Until the builder bakes the sites' scenery (phase A), each site is marked by a few native props placed at runtime
    /// (fires, tents, barrels, a banner, a barrier). Forts held by real parties, their patrols and AI caravans' tolls:
    /// FrontierBehavior (Frontier.cs); the beacon chain: BeaconChain.cs. Not yet: the inn's own interior and wanderers.
    /// </summary>
    public class WildernessLife : MissionLogic
    {
        public static float ShowRadius = 900f, HideRadius = 1100f, BeaconThreat = 2500f;
        public static int RuinCooldownDays = 10;

        public sealed class Live
        {
            public WildSite Site;
            public readonly List<Agent> People = new List<Agent>();
            public readonly Dictionary<Agent, int> Slot = new Dictionary<Agent, int>();   // the role each person was made for
            public readonly List<GameEntity> Props = new List<GameEntity>();
            public string Camp;           // army, fair, refugees (campgrounds)
            public bool Lit;              // beacons
            public bool Day;              // the workers' shift being shown
            public readonly List<GameEntity> NightProps = new List<GameEntity>();   // an inn's torches, up while it is dark (alive_inn_yard)
            public bool Night;
            /// <summary>pop_view_props: since when the yard's night props have waited for the player to look away (-1: not waiting).</summary>
            public float NightWait = -1f;
            public bool Adopted;          // the town lane's tavern things have the patrons (TavernLife.AdoptInnPatrons)
        }

        private readonly Dictionary<string, Live> _live = new Dictionary<string, Live>();
        private readonly Dictionary<Agent, Live> _of = new Dictionary<Agent, Live>();
        private float _t, _next;

        public static WildernessLife Instance => Mission.Current?.GetMissionBehavior<WildernessLife>();
        public IEnumerable<Live> Shown => _live.Values;
        public int Pitched { get; private set; }
        public int Struck { get; private set; }
        public int Lit { get; private set; }
        public string LastReport { get; private set; } = "";

        public Live Of(Agent a) => a != null && _of.TryGetValue(a, out Live l) ? l : null;

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (!BattleSettings.Wilderness || Campaign.Current == null)
            {
                if (_live.Count > 0) foreach (string id in _live.Keys.ToList()) Hide(id);
                return;
            }
            if (_t < _next) return;
            _next = _t + 2f;
            Agent me = Mission.MainAgent;
            if (me == null || !me.IsActive()) return;
            try { Poll(me); }
            catch (Exception e)
            {
                Log.Info($"wilderness: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                _next = _t + 10f;
            }
        }

        private void Poll(Agent me)
        {
            Vec2 p = me.Position.AsVec2;
            var sites = WildSites.Near(Mission.SceneName, p, ShowRadius).ToList();
            foreach (WildSite s in sites)
            {
                if (!_live.TryGetValue(s.Id, out Live l)) { l = new Live { Site = s }; _live[s.Id] = l; Show(l); }
                Update(l);
            }
            foreach (string id in _live.Keys.ToList())
            {
                if ((_live[id].Site.At - p).Length > HideRadius) Hide(id);
            }
        }

        // ---------------------------------------------------------------- showing

        private void Show(Live l)
        {
            WildSite s = l.Site;
            CultureObject c = s.Owner?.Culture ?? Hero.MainHero.Culture;
            string cult = c?.StringId ?? s.Culture;
            switch (s.Kind)
            {
                case "inn":
                    Props(l, Tent(cult), "burning_campfire", "bd_barrel_a", "bd_barrel_b", $"banner_{Banner(cult)}_village", "bd_hay_cart_a");
                    Person(l, c?.Tavernkeeper, 0);
                    Person(l, c?.TavernWench, 1);
                    Person(l, c?.Musician, 2);
                    Person(l, c?.Townsman, 3);
                    Person(l, c?.Townswoman, 4);
                    if (BattleSettings.AliveInnYard) Yard(l, c);
                    break;
                case "relay_post":
                    Props(l, "campfire", "bd_barrel_c", Hitch);
                    Person(l, c?.Tavernkeeper, 0);
                    Person(l, c?.Villager, 1);
                    break;
                case "trading_post":
                    Props(l, Tent(cult), Tent(cult), "bd_barrel_heap_a", $"banner_{Banner(cult)}_village");
                    Person(l, c?.Merchant ?? c?.Townsman, 0);
                    Person(l, c?.Townsman, 1);
                    break;
                case "fort":
                    if (BattleSettings.FrontierForts && FrontierBehavior.Instance?.IsBurnt(s.Id) == true)
                    {
                        // beaten: burnt and empty until the owner garrisons it again (Frontier.cs)
                        Props(l, "bd_cartbroken_b", "battleground_fire_smoke_vertical", "burning_campfire", "bd_barrel_heap_b");
                        break;
                    }
                    Props(l, $"banner_{Banner(cult)}_keep", "burning_campfire", "campfire", "bd_barrel_heap_b");
                    // a real garrison party holds it (frontier_forts): PartyPresence shows its men; else the stand-ins
                    if (!(BattleSettings.FrontierForts && FrontierBehavior.Instance?.GarrisonOf(s.Id) != null))
                        for (int i = 0; i < 6; i++) Person(l, Garrison(s, i), i, armed: true);
                    break;
                case "tower":
                    Props(l, $"banner_{Banner(cult)}_village", "campfire");
                    for (int i = 0; i < 2; i++) Person(l, Garrison(s, i), i, armed: true);
                    break;
                case "toll":
                    Props(l, "horse_barrier_a", "campfire");
                    Person(l, Garrison(s, 0), 0, armed: true);
                    break;
                case "hermitage":
                    Props(l, "campfire");
                    break;
                case "mill": case "working_site": case "shieling":
                    Props(l, s.Kind == "shieling" ? Tent(cult) : "bd_hay_cart_b", "bd_barrel_d");
                    break;
            }
        }

        // ---------------------------------------------------------------- an inn's yard (R-88, alive_inn_yard)

        /// <summary>Tables and chairs, a hitching rail and a trough, a sack or two, and three more patrons: the keeper's own cast stays as
        /// it was. Native props only (names the world already places elsewhere); the props go round the site as the others do, after theirs.</summary>
        private void Yard(Live l, CultureObject c)
        {
            Props(l, 6, "bd_table_a", "bd_chair_c", "bd_chair_c", "bd_table_a", "bd_chair_c", Hitch, Hitch, "trough", "bd_sack_a");
            Person(l, c?.Merchant ?? c?.Townsman, 5);
            Person(l, c?.Villager, 6);
            Person(l, c?.Townswoman, 7);
        }

        /// <summary>Once the game's own tick has set this inn out (TavernLife, within 140 m of the player), the townsfolk and the yard's patrons
        /// (slots 3 and up; not the keeper, the maid or the musician) are handed to the town lane's tavern things: Talk, the brawl, the contest seats
        /// (alive_tavern_inn_extras). Handed in again when the inn is set out anew after the player has been away.</summary>
        private static void AdoptPatrons(Live l)
        {
            Alive.TavernLife tl = Alive.TavernLife.Instance;
            bool mine = tl != null && tl.InnOpen && (tl.InnCentre - l.Site.At).LengthSquared < 4f;
            if (!mine) { l.Adopted = false; return; }
            if (l.Adopted) return;
            var patrons = l.People.Where(a => a != null && a.IsActive() && l.Slot.TryGetValue(a, out int sl) && sl >= 3).ToList();
            if (patrons.Count == 0) return;
            tl.AdoptInnPatrons(patrons);
            l.Adopted = true;
        }

        /// <summary>Torches and a fire at the door while it is dark; taken down at dawn.</summary>
        private void NightYard(Live l, bool dark)
        {
            if (dark == l.Night) { l.NightWait = -1f; return; }
            if (BattleSettings.PopViewProps)
            {
                // pop_view_props (D122): the door torches and fire go up at dusk and down at dawn only while the player cannot see
                // the yard (5 minutes at most), never in one frame before his eyes.
                Party.PartyPresence presence = Party.PartyPresence.Instance;
                float now = Mission.CurrentTime;
                if (presence != null)
                {
                    if (l.NightWait < 0f) l.NightWait = now;
                    Vec2 c = l.Site.At;
                    Vec3 at = new Vec3(c.x, c.y, Mission.Scene.GetTerrainHeight(c, true));
                    if (!Logic.PopWaitRules.MayChange(presence.Hidden(at, Logic.PopWaitRules.InnYardMetres), now - l.NightWait, Logic.PopWaitRules.LightCapSeconds)) return;
                }
                l.NightWait = -1f;
            }
            l.Night = dark;
            if (PopIn.PopLog.On)
            {
                Vec2 c = l.Site.At;
                PopIn.PopLog.Event("inn yard", dark, new Vec3(c.x, c.y, Mission.Scene.GetTerrainHeight(c, true)), Logic.PopWaitRules.InnYardMetres, 3f, 0f);
            }
            foreach (GameEntity e in l.NightProps) e?.Remove(0);
            l.NightProps.Clear();
            if (!dark) return;
            int before = l.Props.Count;
            Props(l, 16, "torch", "torch", "burning_campfire");
            l.NightProps.AddRange(l.Props.Skip(before));
            l.Props.RemoveRange(before, l.Props.Count - before);
        }

        private void Update(Live l)
        {
            WildSite s = l.Site;
            bool day = !WorldClock.Now().Dark;
            switch (s.Kind)
            {
                case "inn":
                    if (BattleSettings.AliveInnYard) { NightYard(l, !day); AdoptPatrons(l); }
                    break;
                case "mill": case "working_site": case "shieling": case "hermitage":
                    bool working = day && !(s.Owner?.IsVillage == true && s.Owner.Village.VillageState != Village.VillageStates.Normal);
                    if (working && l.People.Count == 0)
                    {
                        CultureObject c = s.Owner?.Culture ?? Hero.MainHero.Culture;
                        int n = s.Kind == "hermitage" ? 1 : 2 + (Math.Abs(s.Id.GetHashCode()) % 2);
                        for (int i = 0; i < n; i++) Person(l, c?.Villager, i);
                    }
                    else if (!working && l.People.Count > 0) ClearPeople(l);
                    break;
                case "campground":
                    string camp = CampAt(s);
                    if (camp != l.Camp)
                    {
                        Strike(l);
                        if (camp != null) Pitch(l, camp);
                    }
                    break;
                case "ruin":
                    Agent me = Mission.MainAgent;
                    if (me != null && (me.Position.AsVec2 - s.At).Length < s.Radius * 0.6f + 4f && WildernessBehavior.Instance?.RuinReady(s.Id, RuinCooldownDays) == true)
                        Loot(s);
                    break;
                case "beacon":
                    if (BattleSettings.BeaconChain) break;   // the chain lights it (BeaconChain.cs)
                    bool lit = Threat(s) != null;
                    if (lit != l.Lit)
                    {
                        l.Lit = lit;
                        foreach (GameEntity e in l.Props) e?.Remove(0);
                        l.Props.Clear();
                        if (lit)
                        {
                            Props(l, "burning_campfire_big");
                            Lit++;
                            MobileParty army = Threat(s);
                            IFaction mine = Hero.MainHero.MapFaction;
                            if (mine != null && s.Owner?.MapFaction == mine)
                                Say($"A beacon is lit near {s.Owner.Name}: an enemy army ({army?.Army?.Name ?? army?.Name}) is close.");
                        }
                    }
                    break;
            }
        }

        /// <summary>A ruin's cache: a few coins and an old trade good or two, once every RuinCooldownDays days.</summary>
        public int Loot(WildSite s)
        {
            WildernessBehavior.Instance?.RuinLooted(s.Id);
            var rnd = new Random(s.Id.GetHashCode() ^ (int)CampaignTime.Now.ToDays);
            int gold = 30 + rnd.Next(120);
            TaleWorlds.CampaignSystem.Actions.GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, gold, true);
            var goods = TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObjectTypeList<ItemObject>().Where(i => i.IsTradeGood && i.Value > 20 && i.Value < 300).ToList();
            string found = "";
            if (goods.Count > 0)
            {
                ItemObject item = goods[rnd.Next(goods.Count)];
                int n = 1 + rnd.Next(2);
                MobileParty.MainParty.ItemRoster.AddToCounts(item, n);
                found = $" and {n} {item.Name}";
            }
            Looted++;
            LastReport = $"in the ruins: {gold} denars{found}";
            Say($"Among the ruins you find a forgotten cache: {gold} denars{found}.");
            return gold;
        }

        public int Looted { get; private set; }

        /// <summary>What camps on a campground now: an army gathering at its owner, a fair while the town holds a
        /// tournament, refugees from a looted village bound to it.</summary>
        public static string CampAt(WildSite s)
        {
            Settlement owner = s.Owner;
            if (owner == null) return null;
            foreach (Kingdom k in Kingdom.All)
            {
                foreach (Army a in k.Armies)
                {
                    if (a.LeaderParty == null || !a.IsWaitingForArmyMembers()) continue;
                    Vec2 at = LivingWorld.MapToScene(a.LeaderParty.Position.ToVec2());
                    if ((at - s.At).Length < 600f || a.AiBehaviorObject == owner) return "army";
                }
            }
            if (owner.Town != null && owner.Town.HasTournament) return "fair";
            if (owner.BoundVillages.Any(v => v.VillageState == Village.VillageStates.Looted)) return "refugees";
            return null;
        }

        private void Pitch(Live l, string camp)
        {
            WildSite s = l.Site;
            CultureObject c = s.Owner?.Culture ?? Hero.MainHero.Culture;
            string cult = c?.StringId ?? s.Culture;
            l.Camp = camp;
            Pitched++;
            int tents = camp == "army" ? 8 : camp == "fair" ? 5 : 4;
            var names = new List<string>();
            for (int i = 0; i < tents; i++) names.Add(camp == "fair" ? Stall(cult, i) : Tent(cult, i));
            names.Add("burning_campfire");
            names.Add("campfire");
            if (camp == "army") names.Add($"banner_{Banner(cult)}_keep");
            Props(l, names.ToArray());
            if (camp == "fair")
            {
                Person(l, c?.Merchant ?? c?.Townsman, 0);
                for (int i = 1; i < 6; i++) Person(l, i % 2 == 0 ? c?.Townswoman : c?.Townsman, i);
            }
            else if (camp == "refugees")
            {
                for (int i = 0; i < 6; i++) Person(l, c?.Villager, i);
            }
            LastReport = $"{camp} camp pitched at {s.Name}";
            Log.Info("wilderness: " + LastReport);
        }

        private void Strike(Live l)
        {
            if (l.Camp == null) return;
            ClearPeople(l);
            foreach (GameEntity e in l.Props) e?.Remove(0);
            l.Props.Clear();
            Struck++;
            Log.Info($"wilderness: {l.Camp} camp struck at {l.Site.Name}");
            l.Camp = null;
        }

        /// <summary>An enemy army near a beacon (warning only).</summary>
        private static MobileParty Threat(WildSite s)
        {
            IFaction owner = s.Owner?.MapFaction;
            if (owner == null) return null;
            foreach (Kingdom k in Kingdom.All)
            {
                if (!k.IsAtWarWith(owner)) continue;
                foreach (Army a in k.Armies)
                {
                    if (a.LeaderParty == null) continue;
                    if ((LivingWorld.MapToScene(a.LeaderParty.Position.ToVec2()) - s.At).Length < BeaconThreat) return a.LeaderParty;
                }
            }
            return null;
        }

        private static CharacterObject Garrison(WildSite s, int i)
        {
            TroopRoster g = s.Market?.Town?.GarrisonParty?.MemberRoster;
            var troops = g?.GetTroopRoster().Where(e => !e.Character.IsHero && e.Number > 0).Select(e => e.Character).ToList();
            if (troops != null && troops.Count > 0) return troops[i % troops.Count];
            return (s.Owner?.Culture ?? Hero.MainHero.Culture)?.BasicTroop;
        }

        /// <summary>A relay post's or an inn yard's hitching rail. horse_barrier_a is native's street-end stone block (keeps horses out of a town's
        /// lanes), a ~2 m pale boulder in the open: D061 by Usanc's alehouse (run 20261125_002652, scene 3242.4,3254.3 = lp_alehouse_4's third prop).
        /// With wild_hitch_fence the rail is native's post-and-rail fence_a (5.5 m, Vlandia's field fence; the joust lanes' rail). A toll keeps its barrier.</summary>
        private static string Hitch => BattleSettings.WildHitchFence ? "fence_a" : "horse_barrier_a";

        private static string Tent(string culture, int i = 0)
        {
            switch (culture)
            {
                case "khuzait": return i % 2 == 0 ? "khuzait_tent_a" : "khuzait_tent_b";
                case "aserai": return i % 2 == 0 ? "aserai_street_tent_a" : "arabian_tower_tent_a";
                case "battania": return "battania_street_tent_a";
                case "sturgia": case "nord": return "sturgia_village_tent_a";
                default: return "empire_street_tent_0" + (1 + i % 6);
            }
        }

        private static string Stall(string culture, int i) => culture == "khuzait" ? "khuzait_grandbazaar_tent_a" : Tent(culture, i + 2);

        // ---------------------------------------------------------------- props and people

        private void Props(Live l, params string[] prefabs) => Props(l, 0, prefabs);

        /// <summary>The props round the site, each a golden angle on from the last; <paramref name="first"/> carries on from the props placed before (an inn's yard, after its tent and barrels).</summary>
        private void Props(Live l, int first, params string[] prefabs)
        {
            WildSite s = l.Site;
            Scene scene = Mission.Scene;
            float baseAng = s.Heading * (float)Math.PI / 180f;
            for (int i = 0; i < prefabs.Length; i++)
            {
                if (string.IsNullOrEmpty(prefabs[i])) continue;
                float a = baseAng + (first + i) * 2.399f;
                float r = Math.Min(s.Radius, 4f + (first + i) * 3.5f);
                Vec2 p = s.At + new Vec2((float)Math.Cos(a), (float)Math.Sin(a)) * r;
                try
                {
                    GameEntity e = GameEntity.Instantiate(scene, prefabs[i], true);
                    if (e == null) continue;
                    MatrixFrame f = MatrixFrame.Identity;
                    f.origin = new Vec3(p.x, p.y, scene.GetTerrainHeight(p, true));
                    f.rotation.RotateAboutUp(a + (float)Math.PI);
                    e.SetGlobalFrame(in f);
                    l.Props.Add(e);
                }
                catch (Exception e)
                {
                    Log.Info($"wilderness: prop {prefabs[i]} at {s.Id}: {e.Message}");
                }
            }
        }

        /// <summary>The banner prefabs exist for six cultures (aserai, battania, empire, khuzait, sturgia, vlandia): the Nord use Sturgia's.</summary>
        private static string Banner(string cult) => cult == "nord" ? "sturgia" : cult;

        private void Person(Live l, CharacterObject c, int slot, bool armed = false)
        {
            if (c == null) return;
            WildSite s = l.Site;
            float a = s.Heading * (float)Math.PI / 180f + slot * 1.1f + 0.6f;
            float r = Math.Min(Math.Max(3f, s.Radius * 0.6f), 3f + slot * 2.2f);
            Vec3 at = OnNavmesh(s.At + new Vec2((float)Math.Cos(a), (float)Math.Sin(a)) * r);
            if (!at.IsValid) at = OnNavmesh(s.At);
            // A site with a building (wild_build: inns, towers) has the navmesh cut out under its footprint: round it, further
            // out, from the slot's own bearing (group C 2026-10-19: the inn's keeper, maid and townswoman never stood).
            for (float rr = r + 2f; !at.IsValid && rr <= Math.Max(s.Radius, r) + 12f; rr += 2f)
            {
                for (int k = 0; k < 12 && !at.IsValid; k++)
                {
                    float b = a + k * (float)Math.PI / 6f;
                    at = OnNavmesh(s.At + new Vec2((float)Math.Cos(b), (float)Math.Sin(b)) * rr);
                }
            }
            if (!at.IsValid) return;
            Vec2 dir = (s.At - at.AsVec2).Normalized();
            if (!dir.IsNonZero()) dir = new Vec2(1f, 0f);
            try
            {
                var data = new AgentBuildData(c).TroopOrigin(new SimpleAgentOrigin(c)).InitialPosition(in at).InitialDirection(in dir)
                    .CivilianEquipment(!armed).NoHorses(true).Controller(AgentControllerType.AI);
                Agent agent = Mission.SpawnAgent(data);
                l.People.Add(agent);
                l.Slot[agent] = slot;
                _of[agent] = l;
            }
            catch (Exception e)
            {
                Log.Info($"wilderness: {c.Name} at {s.Id} could not be spawned: {e.Message}");
            }
        }

        private void ClearPeople(Live l)
        {
            foreach (Agent a in l.People) { _of.Remove(a); if (a.IsActive()) a.FadeOut(true, true); }
            l.People.Clear();
        }

        /// <summary>Tests: a site taken down so the next poll shows it anew with the switches as they are now (a word that turns alive_inn_yard on in-process
        /// may find the inn already shown from an earlier word, built without its yard).</summary>
        public void Refresh(string id) => Hide(id);

        private void Hide(string id)
        {
            if (!_live.TryGetValue(id, out Live l)) return;
            ClearPeople(l);
            foreach (GameEntity e in l.Props) e?.Remove(0);
            foreach (GameEntity e in l.NightProps) e?.Remove(0);
            _live.Remove(id);
        }

        private Vec3 OnNavmesh(Vec2 p)
        {
            Scene scene = Mission.Scene;
            float h = scene.GetTerrainHeight(p, true);
            var face = PathFaceRecord.NullFaceRecord;
            Vec3 at = new Vec3(p.x, p.y, h + 0.3f);
            scene.GetNavMeshFaceIndex(ref face, at, true);
            return face.IsValid() ? at : Vec3.Invalid;
        }

        public override void OnAgentRemoved(Agent affected, Agent affector, AgentState state, KillingBlow blow)
        {
            if (affected != null && _of.TryGetValue(affected, out Live l)) { l.People.Remove(affected); _of.Remove(affected); }
        }

        protected override void OnEndMission()
        {
            foreach (Live l in _live.Values) { foreach (GameEntity e in l.Props) e?.Remove(0); foreach (GameEntity e in l.NightProps) e?.Remove(0); }
            _live.Clear();
            _of.Clear();
        }

        /// <summary>Tests: a site shown now whatever its distance (it is then kept while the player is near it).</summary>
        public Live ShowNow(WildSite s)
        {
            if (!_live.TryGetValue(s.Id, out Live l)) { l = new Live { Site = s }; _live[s.Id] = l; Show(l); }
            Update(l);
            return l;
        }

        private static void Say(string text) => InformationManager.DisplayMessage(new InformationMessage(text, Colors.Yellow));
    }
}
