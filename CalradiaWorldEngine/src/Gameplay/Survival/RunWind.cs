using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Survival
{
    /// <summary>
    /// The player's own wind on foot (party_pursuit_run_wind, only with party_pursuit), HorseWind's rule for a man: without it
    /// nobody on foot ever catches a runner (the player runs 6 m/s in light kit, play:movement; no party holds more than 5).
    /// Running tires, at any time and not only in a chase, or being chased would change how the legs work. A full run
    /// lasts <see cref="SecondsToWind"/>, about what a horse's gallop covers (150 s and 900 m at Athletics 25, 240 s at 100,
    /// 480 s at 300; a slower run lasts longer, heavy armour and a tired march shorten it). Winded, the player is held to a
    /// jog (World/MountLimit, reason "run_wind") until he has eased off: 21 s standing, 42 s walking, or 210 s if he
    /// just jogs on, so holding the key never traps him there. The cue: the combat HUD's wind bar shows the lower of
    /// the two winds, and a line at hard breathing, out of breath and breath back.
    /// <list type="bullet">
    /// <item>In a fight combat_stamina already spends a run (CombatMechanics: its bar, its slower feet), so with it on a
    /// fight hands over: nothing is spent here and the jog is lifted, the wind coming back as at a walk. BattleFatigue
    /// only scales stats in a fight, and multiplies with stamina; the march's fatigue it reads shortens the wind
    /// here, as it slows combat stamina's return.</item>
    /// <item>MovementFeel's sprint (move_sprint, off) spends combat stamina by its own rule, and here by its speed.</item>
    /// <item>Not in an interior pocket (rooms), and the jog is not held while Portage holds the stride itself.</item>
    /// </list>
    /// </summary>
    public class RunWind : MissionLogic
    {
        public const string Reason = "run_wind";
        /// <summary>Exertion a second at a full run is 1 / SecondsToWind; this is what counts as that run (m/s).</summary>
        public const float FullRun = 6f;
        private const float WalkBelow = 2.5f, StandBelow = 0.3f;
        private const float Interval = 0.25f;

        public static bool On => BattleSettings.PartyPursuitRunWind;
        public static RunWind Instance => Mission.Current?.GetMissionBehavior<RunWind>();

        /// <summary>Wind left, 0-1 (CombatHudView); 1 with the switch off.</summary>
        public static float Share { get; private set; } = 1f;

        public float Exertion { get; private set; }
        public bool Winded { get; private set; }
        public int TimesWinded { get; private set; }

        private Agent _held;
        private float _timer;
        private bool _warned;

        /// <summary>Seconds of a full run from rested: by Athletics, less in heavy armour and worn out on the march.</summary>
        public static float SecondsToWind(float athletics, float armour, float fatigue) =>
            BattleSettings.PartyPursuitRunSeconds * (1f + Math.Max(0f, athletics) / 100f) * (1f - 0.3f * MBMath.ClampFloat(fatigue, 0f, 100f) / 100f) / (1f + 0.5f * Math.Max(0f, armour) / 45f);

        public override void OnMissionTick(float dt)
        {
            if (!On)
            {
                if (_held != null || Exertion > 0f) Reset();
                return;
            }
            if ((_timer -= dt) > 0f) return;
            float step = Interval - _timer;
            _timer = Interval;
            Agent me = Mission.MainAgent;
            if (me == null || !me.IsActive() || Campaign.Current == null)
            {
                Hold(null);
                return;
            }
            bool mounted = me.HasMount;
            // (A swing, a kick or a hit keeps a man "in combat" 20 s: arena bouts and street fights hand over too.)
            bool handedOver = Combat.CombatMechanics.StaminaOn && (Context.OpenWorldCampaignContext.InPlayerFight || (Combat.CombatMechanics.Instance?.InFight(me) ?? false));
            bool indoors = Interiors.Interiors.IsInside;
            float armour = me.AgentDrivenProperties?.ArmorEncumbrance ?? 0f;
            float fatigue = SurvivalBehavior.Enabled ? SurvivalBehavior.Instance?.Fatigue ?? 0f : 0f;
            float seconds = SecondsToWind(Hero.MainHero.GetSkillValue(DefaultSkills.Athletics), armour, fatigue);
            // On a horse the legs rest as at a walk; so they do while another system has the run.
            Exert(step, mounted || handedOver || indoors ? 1f : me.MovementVelocity.Length, seconds);
            Hold(Winded && !mounted && !handedOver && !indoors && !(Naval.Portage.Instance?.Hauling ?? false) ? me : null);
        }

        /// <summary>A step at this speed on foot (tests call it). HorseWind's arithmetic: faster winds faster, then the rest.</summary>
        public void Exert(float dt, float speed, float secondsToWind)
        {
            float jog = BattleSettings.PartyPursuitJogSpeed;
            float running = jog + 0.4f;   // (what the jog itself reads as, with a slope's slack)
            if (speed > running) Exertion += dt * (0.6f + 0.4f * (speed - running) / Math.Max(0.5f, FullRun - running)) / secondsToWind;
            else Exertion -= dt * (speed < StandBelow ? 1f / 30f : speed < WalkBelow ? 1f / 60f : 1f / 300f);
            Exertion = MBMath.ClampFloat(Exertion, 0f, 1.2f);
            Share = 1f - Math.Min(1f, Exertion);
            if (!_warned && Exertion >= 0.7f)
            {
                _warned = true;
                InformationManager.DisplayMessage(new InformationMessage("You are breathing hard.", new Color(0.9f, 0.8f, 0.6f)));
            }
            else if (_warned && !Winded && Exertion <= 0.4f) _warned = false;
            if (!Winded && Exertion >= 1f)
            {
                Winded = true;
                TimesWinded++;
                InformationManager.DisplayMessage(new InformationMessage("You are out of breath -- ease to a walk to get it back.", new Color(0.95f, 0.6f, 0.4f)));
                Log.Info($"survival: the player is out of breath (held to {jog:F1} m/s; a full run lasts {secondsToWind:F0} s)");
            }
            else if (Winded && Exertion <= 0.3f)
            {
                Winded = false;
                _warned = false;
                InformationManager.DisplayMessage(new InformationMessage("You have your breath back."));
                Log.Info("survival: the player has his breath back");
            }
        }

        /// <summary>The jog on this agent, off any other. Set again while it holds: Tavern's drink and Portage set the player's
        /// limit directly, and lift it with -1.</summary>
        private void Hold(Agent who)
        {
            if (_held != null && _held != who) World.MountLimit.Clear(_held, Reason);
            _held = who;
            if (who != null) World.MountLimit.Set(who, Reason, BattleSettings.PartyPursuitJogSpeed, false);
        }

        private void Reset()
        {
            Hold(null);
            Exertion = 0f;
            Winded = false;
            _warned = false;
            Share = 1f;
        }

        public override void OnRemoveBehavior()
        {
            Reset();
            base.OnRemoveBehavior();
        }
    }
}
