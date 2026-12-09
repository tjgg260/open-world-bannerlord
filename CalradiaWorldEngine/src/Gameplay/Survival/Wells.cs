using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Interaction;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Survival
{
    /// <summary>
    /// Wells, fountains and troughs as water (WISHLIST_WORLD 7g; battle_settings water_wells, with fatigue): in a town or village the
    /// native props the settlements are built with -- bd_waterwell_a/b, arabian_waterwell_a, the street and market fountains,
    /// bd_trough_a -- are drinking places. Standing within <see cref="UseMetres"/> of one the use key (F) drinks: a well or fountain
    /// on foot slakes the party's thirst (SurvivalBehavior.Drink), a trough with the horse under you gives it its wind back
    /// (HorseWind.Watered). Each place can be used once in <see cref="CooldownSeconds"/> s. The props are found by prefab name in the
    /// settlements the loader holds near the player; no new assets.
    /// </summary>
    public class Wells : MissionLogic
    {
        public const float UseMetres = 2.8f, NearMetres = 400f, Every = 0.4f, CooldownSeconds = 45f;

        private sealed class Place
        {
            public Vec3 At;
            public bool Trough;
            public float Used = -999f;
            public bool Announced;
        }

        private readonly Dictionary<string, List<Place>> _held = new Dictionary<string, List<Place>>();
        private float _timer, _t;
        private Place _near;

        public static Wells Instance => Mission.Current?.GetMissionBehavior<Wells>();
        public static int Drinks { get; private set; }
        public static int Waterings { get; private set; }
        public string Last { get; private set; } = "";
        public int Known => _held.Values.Sum(l => l.Count);
        /// <summary>Tests: where the known wells and fountains (or troughs) stand.</summary>
        internal IEnumerable<Vec3> Places(bool troughs) => _held.Values.SelectMany(l => l).Where(p => p.Trough == troughs).Select(p => p.At);
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        protected override void OnEndMission() => _held.Clear();

        /// <summary>A prefab name that is somewhere to drink (a trough, a well or a fountain; not an inkwell or a map icon).</summary>
        public static bool IsWater(string n) =>
            !string.IsNullOrEmpty(n) && !n.StartsWith("map_icon") && !n.Contains("inkwell") && (n.Contains("trough") || n.Contains("waterwell") || n.Contains("fountain") || n.EndsWith("_well") || n.Contains("quad_well"));

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (!BattleSettings.WaterWells) return;
            Agent me = Mission.MainAgent;
            if (me == null || !me.IsActive()) return;
            try
            {
                if (_near != null && UsePressed()) Use(me, _near);
                if ((_timer -= dt) > 0f) return;
                _timer = Every;
                Tend(me);
            }
            catch (Exception e)
            {
                Log.Info($"wells: {e.GetType().Name}: {e.Message}");
                _timer = 10f;
            }
        }

        private static bool UsePressed() =>
            InteractionHub.Instance?.Focused == null && Mission.Current.InputManager != null && Mission.Current.InputManager.IsGameKeyPressed(13);

        private bool Busy(Agent me) =>
            Mission.Current.Mode == MissionMode.Battle || Mission.Current.Mode == MissionMode.Conversation || Campaign.Current.CurrentMenuContext != null
            && !Settlements.SettlementPresence.IsHiddenVisitMenu(Campaign.Current.CurrentMenuContext)
            || Campaign.Current.ConversationManager.IsConversationInProgress || Context.OpenWorldCampaignContext.InPlayerFight || Interiors.Interiors.IsInside;

        private void Tend(Agent me)
        {
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            if (loader == null) return;
            Vec2 here = me.Position.AsVec2;
            // The places of the settlements near enough (read once, from the prop rows).
            foreach (var s in loader.LiveSettlements)
            {
                if (!s.Assembled || (s.Centre - here).Length > NearMetres + 150f || _held.ContainsKey(s.Id)) continue;
                var list = new List<Place>();
                foreach (Vec3 at in loader.PropPositions(s.Id, n => IsWater(n) && !n.Contains("trough"))) list.Add(new Place { At = at });
                foreach (Vec3 at in loader.PropPositions(s.Id, n => n.Contains("trough") && IsWater(n))) list.Add(new Place { At = at, Trough = true });
                _held[s.Id] = list;
                if (list.Count > 0) Log.Info($"wells: {s.Id} has {list.Count(p => !p.Trough)} wells or fountains and {list.Count(p => p.Trough)} troughs");
            }
            // Forget the far ones.
            foreach (string id in _held.Keys.ToList())
            {
                var live = loader.LiveSettlements.FirstOrDefault(x => x.Id == id);
                if (live.Id == null || (live.Centre - here).Length > NearMetres * 3f) _held.Remove(id);
            }
            Place best = null;
            float bestD = UseMetres;
            if (!Busy(me))
                foreach (Place p in _held.Values.SelectMany(l => l))
                {
                    float d = (p.At.AsVec2 - here).Length;
                    if (d < bestD) { bestD = d; best = p; }
                }
            if (best != _near)
            {
                _near = best;
                if (best != null && !best.Announced)
                {
                    best.Announced = true;
                    string key = GameTexts.FindText("str_ui_agent_interaction_use").ToString();
                    Say(best.Trough ? (me.MountAgent != null ? $"[{key}] Water your horse" : "A trough: for the horses.") : (me.MountAgent != null ? "A well: dismount to drink." : $"[{key}] Drink"));
                }
            }
        }

        private void Use(Agent me, Place p)
        {
            if (Busy(me) || (p.At.AsVec2 - me.Position.AsVec2).Length > UseMetres + 0.5f) return;
            if (_t - p.Used < CooldownSeconds) { Say(p.Trough ? "The trough is drained for now." : "You have drunk your fill."); return; }
            if (p.Trough)
            {
                if (me.MountAgent == null) return;
                HorseWind.Instance?.Watered();
                p.Used = _t;
                Waterings++;
                Last = "the horse watered at a trough";
                Say("Your horse drinks at the trough and gets its breath back.");
            }
            else
            {
                if (me.MountAgent != null) return;
                SurvivalBehavior.Instance?.Drink("a well");
                p.Used = _t;
                Drinks++;
                Last = "the party drank at a well";
                Say("You draw water and drink; your men fill their skins.");
            }
            Log.Info("wells: " + Last);
        }

        private static void Say(string text) => InformationManager.DisplayMessage(new InformationMessage(text));
    }
}
