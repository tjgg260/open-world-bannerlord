using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Interaction;
using SandBox.Objects.AnimationPoints;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Hideouts
{
    /// <summary>
    /// The camp's alarm, a ghost clear and the signal (HIDEOUTS_GAMEPLAY 4.5 - 4.6), on top of the light stealth:
    /// <list type="bullet">
    /// <item><b>hideout_alarm:</b> a sentry's alarm no longer starts the raid at once. It starts the fail counter (15 s of
    /// alarm; it runs down at double speed when no sentry is alarmed any more). At 5 s a horn: the camp's men turn
    /// cautious and walk toward the alarm. At 15 s the camp either slips away into the hills (the flight of 3.5 E), or,
    /// if three or more of the player's men are inside its watch ring, the battle begins.</item>
    /// <item><b>hideout_ghost:</b> every man of a camp struck down by sneak attacks, with no alarm raised and the player
    /// not badly hurt, is a ghost clear: gold by the number taken, renown +3, Roguery XP.</item>
    /// <item><b>hideout_signal:</b> once a sneaking player has brought a camp to 60 % or less of its men, a signal point
    /// stands at the camp's middle ("Loose the signal"): the held men come in and the battle begins.</item>
    /// </list>
    /// </summary>
    public sealed partial class HideoutPresence
    {
        public const float AlarmHornAt = 5f, AlarmFailAt = 15f;

        private sealed class Alert
        {
            public float Counter;
            public bool Horn, Ghost = true, Rewarded;
            public int Initial;
            public string Level = "calm";
        }

        private readonly Dictionary<string, Alert> _alerts = new Dictionary<string, Alert>();
        public int Ghosts { get; private set; }
        public int Slips { get; private set; }
        public int Horns { get; private set; }
        public int Signals { get; private set; }
        public string LastAlarm { get; private set; } = "";

        private Alert AlertOf(Camp c)
        {
            if (!_alerts.TryGetValue(c.Spot.Id, out Alert a)) _alerts[c.Spot.Id] = a = new Alert();
            if (a.Initial == 0) a.Initial = Math.Max(1, c.People.Count);
            return a;
        }

        /// <summary>The camp's sentries each quarter second while the player sneaks at it: true when the alarm took over (the
        /// old immediate raid is not wanted).</summary>
        private bool AlarmTick(Camp c, Agent me, float dt)
        {
            Alert al = AlertOf(c);
            List<Agent> live = c.Sentries.Where(a => a.IsActive()).ToList();
            bool alarmed = live.Any(a => a.IsAlarmed());
            bool wary = live.Any(a => (a.AIStateFlags & (Agent.AIStateFlag.Cautious | Agent.AIStateFlag.PatrollingCautious)) != 0);
            if (me.Health < me.HealthLimit * 0.5f) al.Ghost = false;
            if (alarmed)
            {
                if (al.Level != "alarm")
                {
                    al.Level = "alarm";
                    al.Ghost = false;
                    LastAlarm = $"a sentry at {c.Spot.Id} is alarmed";
                    InformationManager.DisplayMessage(new InformationMessage("A sentry has seen you! Silence him before the horn.", Colors.Red));
                    Log.Info($"hideouts: {LastAlarm}");
                }
                al.Counter += dt;
            }
            else
            {
                al.Counter = Math.Max(0f, al.Counter - 2f * dt);
                if (al.Counter <= 0f)
                {
                    if (al.Level == "alarm") InformationManager.DisplayMessage(new InformationMessage("The alarm dies away. The camp settles.", Colors.Yellow));
                    al.Level = wary ? "wary" : "calm";
                    al.Horn = false;
                }
            }
            if (al.Level == "alarm" && al.Counter >= AlarmHornAt && !al.Horn)
            {
                al.Horn = true;
                Horns++;
                InformationManager.DisplayMessage(new InformationMessage("A horn sounds in the camp!", Colors.Red));
                Agent first = live.FirstOrDefault(a => a.IsAlarmed());
                foreach (var (a, _, _) in c.People.ToList())
                {
                    if (!a.IsActive()) continue;
                    try
                    {
                        a.SetAlarmState(Agent.AIStateFlag.Cautious);
                        if (first != null && first.IsActive())
                        {
                            Vec3 to = first.Position;
                            var wp = new WorldPosition(Mission.Scene, to);
                            a.SetScriptedPosition(ref wp, false);
                        }
                    }
                    catch (Exception e) { Log.Info($"hideouts: horn on a camp man: {e.Message}"); }
                }
                Log.Info($"hideouts: the horn at {c.Spot.Id}");
            }
            if (al.Counter < AlarmFailAt) return true;
            // The counter ran out.
            al.Counter = 0f;
            al.Level = "calm";
            al.Horn = false;
            int near = Party.PartyPresence.Instance?.PlayerMen.Count(a => (a.Position.AsVec2 - c.Spot.Centre).Length < c.Spot.WatchRing) ?? 0;
            if (near >= 3)
            {
                Log.Info($"hideouts: the alarm at {c.Spot.Id} ran out with {near} of the player's men inside -- battle");
                if (_inside != c && !EnterCamp(c)) return true;
                HideoutRaid.Begin(c, "the alarm ran out");
                return true;
            }
            Slips++;
            InformationManager.DisplayMessage(new InformationMessage("The camp packs and slips away into the hills.", Colors.Yellow));
            Log.Info($"hideouts: the alarm at {c.Spot.Id} ran out -- the camp slips away");
            foreach (var (a, _, _) in c.People.ToList()) if (a.IsActive()) { try { a.SetAlarmState(Agent.AIStateFlag.None); } catch (Exception) { } }
            FleeFromArmy(c, force: true);
            return true;
        }

        /// <summary>A camp man was struck down in a sneak: if that was the last of them and no alarm was raised, a ghost clear.</summary>
        private void GhostCheck(Camp c)
        {
            if (!BattleSettings.HideoutGhost || c.People.Any(p => p.Agent.IsActive())) return;
            Alert al = AlertOf(c);
            if (al.Rewarded || !al.Ghost || c.Takedowns < Math.Max(1, al.Initial / 2)) return;
            al.Rewarded = true;
            Ghosts++;
            int gold = Math.Min(400, 60 + 25 * c.Takedowns);
            GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, gold, false);
            GainRenownAction.Apply(Hero.MainHero, 3f, false);
            Hero.MainHero.AddSkillXp(DefaultSkills.Roguery, 150f);
            InformationManager.DisplayMessage(new InformationMessage($"A ghost clear: the camp never knew. {gold} denars from their hidden stores, renown +3.", Colors.Green));
            Log.Info($"hideouts: ghost clear of {c.Spot.Id} ({c.Takedowns} taken down, {gold} denars)");
        }

        // ---------------------------------------------------------------- the signal

        private GameEntity _signalEntity;
        private AnimationPoint _signal;
        private Camp _signalCamp;
        public AnimationPoint SignalPoint => _signal;
        public Camp SignalCamp => _signalCamp;

        /// <summary>Called with the sneaking player's camp: the signal point stands once 60 % or fewer of its men remain.</summary>
        private void SignalTick(Camp c)
        {
            if (!BattleSettings.HideoutSignal) return;
            Alert al = AlertOf(c);
            int live = c.People.Count(p => p.Agent.IsActive());
            bool ready = live > 0 && live <= al.Initial * 0.6f && al.Level != "alarm";
            if (ready && _signalCamp != c)
            {
                RemoveSignal();
                MatrixFrame f = MatrixFrame.Identity;
                Vec2 m = c.Spot.Centre;
                f.origin = new Vec3(m.x, m.y, Mission.Scene.GetTerrainHeight(m, true));
                _signalEntity = GameEntity.Instantiate(Mission.Scene, "sp_npc_wait_wall", f);
                _signal = _signalEntity != null ? MBExtensions.CollectScriptComponentsIncludingChildrenRecursive<AnimationPoint>(_signalEntity).FirstOrDefault() : null;
                _signalCamp = _signal != null ? c : null;
                if (_signalCamp != null) Log.Info($"hideouts: the signal point stands at {c.Spot.Id} ({live} of {al.Initial} men left)");
            }
            else if (!ready && _signalCamp == c) RemoveSignal();
        }

        private void RemoveSignal()
        {
            if (_signalEntity != null) { try { _signalEntity.Remove(0); } catch (Exception) { } }
            _signalEntity = null;
            _signal = null;
            _signalCamp = null;
        }

        /// <summary>The player looses the signal: the held men come in and the battle begins.</summary>
        public bool LooseSignal()
        {
            Camp c = _signalCamp;
            if (c == null) return false;
            Signals++;
            RemoveSignal();
            InformationManager.DisplayMessage(new InformationMessage("You loose the signal. Your men come in!", Colors.Yellow));
            Log.Info($"hideouts: the signal loosed at {c.Spot.Id}");
            if (_inside != c && !EnterCamp(c)) return false;
            return HideoutRaid.Begin(c, "you loosed the signal");
        }
    }

    /// <summary>"[F] Loose the signal" at the signal point of a camp half cleared in a sneak.</summary>
    public class HideoutSignalHandler : IInteractionHandler
    {
        public string Id => "hideout-signal";

        public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
        {
            verb = new TextObject("{=cwe_hideout_signal}Loose the signal");
            HideoutPresence h = HideoutPresence.Instance;
            return BattleSettings.HideoutSignal && h?.SignalPoint != null && target is UsableMissionObject u && u == h.SignalPoint && !HideoutRaid.Running;
        }

        public bool Interact(Agent player, IFocusable target) => HideoutPresence.Instance?.LooseSignal() ?? false;
    }
}
