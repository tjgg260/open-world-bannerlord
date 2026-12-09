using System;
using NavalDLC.Missions;
using NavalDLC.Missions.Objects;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Combat
{
    /// <summary>
    /// Deck footing (combat_deck_footing; COMBAT.md 2.10): a man standing on a ship (War Sails' own
    /// AgentNavalComponent.SteppedShip) has a footing load from 0 to 1 from how the deck heaves under him. The load comes
    /// from the deck's tilt off level (from 4 degrees, full at 16) and how fast the hull turns (its physics' angular
    /// speed, from 0.05 rad/s, full at 0.3). A calm sea gives nothing; a storm's roll does. It works like wading
    /// (CombatTier2's water), through the same paths:
    /// <list type="bullet">
    /// <item>his feet are slower: up to x0.85;</item>
    /// <item>his swings are a little slower: up to x0.95;</item>
    /// <item>he spends wind faster: up to x1.6 a swing or step;</item>
    /// <item>he gets it back slower: down to x0.65.</item>
    /// </list>
    /// Read on the main thread (Step, every half second a man); a change of a fifth queues his stat refresh.
    /// </summary>
    public sealed partial class CombatMechanics
    {
        public static bool DeckOn => BattleSettings.CombatDeckFooting;
        public int OnHeavingDeck;

        /// <summary>Step: his footing on a deck (0 ashore or on a calm deck).</summary>
        private void StepDeck(Agent a, State s)
        {
            if (_t < s.DeckCheckAt) return;
            s.DeckCheckAt = _t + 0.5f;
            float load = 0f;
            try
            {
                AgentNavalComponent naval = s.Naval ?? (s.NavalLooked ? null : (s.Naval = a.GetComponent<AgentNavalComponent>()));
                s.NavalLooked = true;
                MissionShip ship = naval?.SteppedShip;
                if (ship != null && !ship.IsSinking)
                {
                    MatrixFrame f = ship.GlobalFrame;
                    float tilt = (float)Math.Acos(MathF.Clamp(f.rotation.u.z, -1f, 1f)) * 57.29578f;   // the deck's up off vertical
                    float spin = ship.Physics != null ? ship.Physics.AngularVelocity.Length : 0f;
                    load = Math.Max(MathF.Clamp((tilt - 4f) / 12f, 0f, 1f), MathF.Clamp((spin - 0.05f) / 0.25f, 0f, 1f));
                }
            }
            catch (Exception e)
            {
                if (_failures++ < 5) Log.Info($"combat: deck footing failed: {e.GetType().Name}: {e.Message}");
                s.NavalLooked = true;
                s.Naval = null;
            }
            if (load > 0.3f && s.Deck <= 0.3f) OnHeavingDeck++;
            s.Deck = load;
            if (a == Agent.Main && load > 0.6f && _t - s.DeckSaidAt > 30f)
            {
                s.DeckSaidAt = _t;
                Say(new TaleWorlds.Localization.TextObject("{=!}The deck heaves under you -- hard going."), 2f);
            }
        }
    }
}
