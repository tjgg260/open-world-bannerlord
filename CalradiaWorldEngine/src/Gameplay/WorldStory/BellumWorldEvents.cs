using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;

namespace CalradiaWorldEngine.Gameplay.WorldStory
{
    /// <summary>
    /// Bellum Civile, when it is loaded, read by reflection: no reference to its assembly. Checked against v1.1.8's metadata; the two have never
    /// run together. Its civil wars go through native actions, so the native source already hears the new realm, the wars and the defections.
    /// What only it knows is who has formed against whom: its FactionManagerBehavior holds the list of FactionObjects, compared once a day.
    /// Anything not found or throwing turns this source off with one log line, and the story carries on from native events.
    /// </summary>
    internal sealed class BellumWorldEvents : IWorldEventSource, IWorldPolitics
    {
        /// <summary>The kinds that contest the realm; its four ideologies (Royalists...) are standing parties, not news.</summary>
        private static readonly HashSet<string> Contesting = new HashSet<string> { "Independence", "Abdication", "InstallRuler", "FiefRedistribution" };

        private readonly Assembly _asm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "BellumCivile");
        private Action<WorldEvent> _emit;
        private bool _broken, _bound;
        private PropertyInfo _instance, _parent, _leader, _type, _name;
        private FieldInfo _active;
        private MethodInfo _civilWar, _rebelKingdom;

        string IWorldEventSource.Name => "bellum";
        string IWorldPolitics.Name => "bellum";
        public bool Available => _asm != null && !_broken && Bind();

        private bool Bind()
        {
            if (_bound) return true;
            try
            {
                Type manager = _asm.GetType("BellumCivile.Behaviors.FactionManagerBehavior");
                Type faction = _asm.GetType("BellumCivile.FactionObject");
                _instance = manager?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static);
                _active = manager?.GetField("_activeFactions", BindingFlags.NonPublic | BindingFlags.Instance);
                _parent = faction?.GetProperty("ParentKingdom");
                _leader = faction?.GetProperty("Leader");
                _type = faction?.GetProperty("Type");
                _name = faction?.GetProperty("Name");
                _civilWar = faction?.GetMethod("IsCivilWarActive", Type.EmptyTypes);
                _rebelKingdom = faction?.GetMethod("GetRebelKingdom", Type.EmptyTypes);
                _bound = _instance != null && _active != null && _parent != null && _leader != null && _type != null && _civilWar != null;
                if (_bound) Log.Info("world story: reading Bellum Civile's factions");
                else
                {
                    _broken = true;
                    Log.Info("world story: Bellum Civile is loaded but its faction list was not found; reading native events only");
                }
            }
            catch (Exception e)
            {
                _broken = true;
                Log.Info($"world story: Bellum Civile not readable: {e.GetType().Name}: {e.Message}");
            }
            return _bound;
        }

        public void Start(CampaignBehaviorBase owner, Action<WorldEvent> emit) => _emit = emit;

        private sealed class Row
        {
            public string Key, Type, Name;
            public Kingdom Parent, Rebel;
            public Clan Leader;
            public bool War;
        }

        private List<Row> Read()
        {
            var rows = new List<Row>();
            object mgr = _instance.GetValue(null);
            if (mgr == null || !(_active.GetValue(mgr) is IEnumerable all)) return rows;
            foreach (object f in all)
            {
                if (f == null) continue;
                string type = _type.GetValue(f)?.ToString();
                if (!Contesting.Contains(type ?? "")) continue;
                var parent = _parent.GetValue(f) as Kingdom;
                var leader = _leader.GetValue(f) as Clan;
                if (parent == null || leader == null) continue;
                rows.Add(new Row
                {
                    Key = $"{parent.StringId}|{leader.StringId}|{type}", Type = type, Name = _name?.GetValue(f) as string, Parent = parent, Leader = leader,
                    War = _civilWar.Invoke(f, null) is bool b && b, Rebel = _rebelKingdom?.Invoke(f, null) as Kingdom,
                });
            }
            return rows;
        }

        private void Broke(Exception e)
        {
            _broken = true;
            Log.Info($"world story: reading Bellum Civile failed, reading native events only: {e.GetType().Name}: {e.Message}");
        }

        public void DailyPoll()
        {
            if (_emit == null || !Available) return;
            WorldStoryBehavior story = WorldStoryBehavior.Instance;
            if (story == null) return;
            try
            {
                List<Row> rows = Read();
                Dictionary<string, bool> seen = story.Data.BellumSeen;
                foreach (Row r in rows)
                {
                    if (!seen.TryGetValue(r.Key, out bool war))
                    {
                        seen[r.Key] = r.War;
                        _emit(new WorldEvent(WorldEventKind.FactionFormed, 2) { Source = "bellum", Detail = r.Type }.WithHero(r.Leader.Leader).WithClan(r.Leader).WithKingdom(r.Parent).At(NativeWorldEvents.RealmCentre(r.Parent)));
                    }
                    else if (r.War && !war)
                    {
                        seen[r.Key] = true;
                        _emit(new WorldEvent(WorldEventKind.CivilWarBegan, 2) { Source = "bellum", Detail = r.Type }.WithHero(r.Leader.Leader).WithClan(r.Leader).WithKingdom(r.Parent).WithKingdom2(r.Rebel).At(NativeWorldEvents.RealmCentre(r.Parent)));
                    }
                }
                foreach (string gone in seen.Keys.Where(k => rows.All(r => r.Key != k)).ToList())
                {
                    seen.Remove(gone);
                    string[] p = gone.Split('|');
                    Kingdom k = Kingdom.All.FirstOrDefault(x => x.StringId == p[0]);
                    Clan c = Clan.FindFirst(x => x.StringId == p[1]);
                    _emit(new WorldEvent(WorldEventKind.FactionEnded, 1) { Source = "bellum", Detail = p[2] }.WithHero(c?.Leader).WithClan(c).WithKingdom(k).At(NativeWorldEvents.RealmCentre(k)));
                }
            }
            catch (Exception e) { Broke(e); }
        }

        public List<Contest> Contests()
        {
            var list = new List<Contest>();
            if (!Available) return list;
            try
            {
                foreach (Row r in Read())
                    list.Add(new Contest { Id = "bellum:" + r.Key, Kind = "bellum:" + r.Type, Realm = r.Parent.StringId, RealmName = r.Parent.Name?.ToString(), Challenger = r.Leader.Leader?.StringId, ChallengerName = r.Leader.Leader?.Name?.ToString(), Why = r.Name ?? r.Type });
            }
            catch (Exception e) { Broke(e); }
            return list;
        }

        /// <summary>Its lords read native relations too, so it is the same push; and its rebellion score reads a lord's relation with the ruler
        /// (IdeologyBehavior.CalculateRebellionScore), so that moves the other way, by half.</summary>
        public void Nudge(Contest contest, Hero lord, int amount)
        {
            Hero challenger = contest?.Challenger != null ? Hero.Find(contest.Challenger) : null;
            if (challenger == null || lord == null || challenger == lord || !challenger.IsAlive || !lord.IsAlive) return;
            ChangeRelationAction.ApplyRelationChangeBetweenHeroes(challenger, lord, amount, false);
            Hero ruler = Kingdom.All.FirstOrDefault(k => k.StringId == contest.Realm)?.Leader;
            if (ruler != null && ruler != lord && ruler.IsAlive) ChangeRelationAction.ApplyRelationChangeBetweenHeroes(lord, ruler, -amount / 2, false);
        }
    }
}
