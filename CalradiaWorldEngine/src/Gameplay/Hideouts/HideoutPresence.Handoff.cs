using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Hideouts
{
    /// <summary>
    /// The camp parties' hand-offs with PartyPresence (battle_settings hideout_handoffs): a bandit party that goes into a
    /// hideout in the player's view hands its walking men to the camp (<see cref="Receive"/>: each walks to a place in the
    /// camp and is one of its people), and one that comes out takes its camp people with it (<see cref="Handout"/>: they
    /// walk out as its column). Before, the men faded at the camp's edge and the party spawned afresh once out of sight.
    /// </summary>
    public sealed partial class HideoutPresence
    {
        private readonly List<(Agent Agent, Vec2 To, float Since)> _arriving = new List<(Agent, Vec2, float)>();
        public int HandedIn { get; private set; }
        public int HandedOut { get; private set; }

        /// <summary>PartyPresence: a party has gone into a camp and these of its men are in view. They walk in; the camp now
        /// counts them among its people.</summary>
        public void Receive(MobileParty party, List<(Agent Agent, CharacterObject Troop)> men)
        {
            if (men.Count == 0) return;
            Settlement s = party.CurrentSettlement;
            if (s == null || !_camps.TryGetValue(s.StringId, out Camp c) || !c.Wanted || HideoutRaid.Running || !c.PeopleBuilt)
            {
                foreach (var (a, _) in men) Release(a);
                return;
            }
            bool boss = IsBoss(party);
            int taken = 0;
            foreach ((Agent a, CharacterObject troop) in men)
            {
                if (!a.IsActive()) continue;
                if (c.People.Count >= CampCap || !SpotFor(c, boss, out Vec3 at, false)) { Release(a); continue; }
                var wp = new WorldPosition(Mission.Scene, at);
                a.SetMaximumSpeedLimit(-1f, false);
                a.SetScriptedPosition(ref wp, false);
                c.People.Add((a, party, troop));
                _arriving.Add((a, at.AsVec2, _t));
                taken++;
            }
            HandedIn += taken;
            if (taken > 0) Log.Info($"hideouts: {party.Name} walks into {c.Spot.Id}: {taken} of its men are now the camp's people");
        }

        // A man the camp cannot take leaves as any man of a party gone into a settlement does: out of sight, then gone.
        private void Release(Agent a)
        {
            if (a == null || !a.IsActive()) return;
            Fade(a);
        }

        /// <summary>A party has left a camp (its settlement-left event): the camp people of that party, but for the sentries,
        /// become its walking men.</summary>
        private void Handout(Camp c, MobileParty party)
        {
            Party.PartyPresence pp = Party.PartyPresence.Instance;
            if (pp == null || party == null) return;
            var go = new List<(Agent, CharacterObject)>();
            for (int i = c.People.Count - 1; i >= 0; i--)
            {
                var (a, p, troop) = c.People[i];
                if (p != party) continue;
                if (!a.IsActive()) { c.People.RemoveAt(i); continue; }
                if (c.Sentries.Contains(a)) continue;
                c.People.RemoveAt(i);
                _arriving.RemoveAll(x => x.Agent == a);
                go.Add((a, troop));
            }
            c.Pending.RemoveAll(x => x.Party == party);
            go.Reverse();
            int n = pp.AdoptMen(party, go);
            HandedOut += n;
            if (n > 0) Log.Info($"hideouts: {party.Name} marches out of {c.Spot.Id} with {n} men from the camp");
        }

        /// <summary>Men sent to a place in the camp stop there (their scripted walk ends) and are people.</summary>
        private void TickArrivals()
        {
            for (int i = _arriving.Count - 1; i >= 0; i--)
            {
                var (a, to, since) = _arriving[i];
                if (!a.IsActive()) { _arriving.RemoveAt(i); continue; }
                if ((a.Position.AsVec2 - to).Length < 2.5f || _t - since > 45f)
                {
                    try { a.DisableScriptedMovement(); } catch (Exception) { }
                    _arriving.RemoveAt(i);
                }
            }
        }
    }
}
