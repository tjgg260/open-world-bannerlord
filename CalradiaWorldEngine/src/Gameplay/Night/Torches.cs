using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Routines;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameComponents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Night
{
    /// <summary>
    /// Torches at night (tools/design/WISHLIST_WORLD.md 8, "Torches"):
    /// - the player lights or douses one with torch_key (Home; torch_pad for a controller button): the native "torch"
    ///   item into the extra slot, wielded in the off hand (the native wanderers' torch), with a point light added to
    ///   its entity (RaiseYourTorch's pattern, polled from the clock);
    /// - after dark one man in torch_column_every of the escort column carries one; at dawn, and when a fight starts,
    ///   theirs go out (they need their shields);
    /// - only the <see cref="LightCap"/> nearest torches keep a point light, the rest are flame only;
    /// - D12 (taken: on): a lit party is seen from farther at night. Hostile parties near the player see it x1.5 when
    ///   the player or the column carries a torch, x0.6 when dark (a MapVisibilityModel spotting-range postfix).
    /// Not yet: NightAtmosphere (darker curves, the moon: waits on the 20:29 day/night crash fix), Bearings and getting
    /// lost (the 3d map), NightAmbush (ROADS' ambush sites).
    /// </summary>
    public class Torches : MissionLogic
    {
        public const int LightCap = 20;
        private const float ColumnCheck = 2f;

        private static ItemObject _torch;
        private readonly HashSet<Agent> _lit = new HashSet<Agent>();
        private readonly Dictionary<Agent, Light> _lights = new Dictionary<Agent, Light>();
        private float _timer;
        private InputKey _key = InputKey.Invalid, _pad = InputKey.Invalid;

        public static Torches Instance => Mission.Current?.GetMissionBehavior<Torches>();
        public bool PlayerLit => Mission.MainAgent != null && _lit.Contains(Mission.MainAgent);
        public int ColumnLit => _lit.Count(a => a != Mission.MainAgent);
        public int Lights => _lights.Count;
        public int Lit => _lit.Count;
        /// <summary>The player's party shows a torch (the D12 spotting rule).</summary>
        public static bool PartyLit { get; private set; }

        /// <summary>Tests: night as if dark (true) or day (false), or the clock's (null).</summary>
        public static bool? ForcedNight;
        /// <summary>Tests: the column's torch-bearers held back (their torches left as they are).</summary>
        public static bool ColumnHeld;
        public static bool Night => ForcedNight ?? (RoutineClock.Known ? RoutineClock.Dark : World.WorldClock.Now().Dark);

        public override void AfterStart()
        {
            _key = Parse(BattleSettings.TorchKey);
            _pad = Parse(BattleSettings.TorchPad);
            Log.Info($"torches: key {_key}{(_pad != InputKey.Invalid ? $", pad {_pad}" : "")}, one in {BattleSettings.TorchColumnEvery} of the column after dark, item {(Item() != null ? "torch" : "MISSING")}");
        }

        private static InputKey Parse(string name) =>
            !string.IsNullOrWhiteSpace(name) && Enum.TryParse(name.Trim(), true, out InputKey k) ? k : InputKey.Invalid;

        private static ItemObject Item() => _torch ?? (_torch = MBObjectManager.Instance?.GetObject<ItemObject>("torch"));

        public override void OnMissionTick(float dt)
        {
            if (!BattleSettings.Torches) return;
            Agent me = Mission.MainAgent;
            if (me != null && me.IsActive() && (Pressed(_key) || Pressed(_pad)) && Mission.Mode != MissionMode.Conversation)
            {
                Toggle(me);
            }
            if ((_timer -= dt) > 0f) return;
            _timer = ColumnCheck;
            _lit.RemoveWhere(a => a == null || !a.IsActive() || !Holds(a));
            foreach (Agent gone in _lights.Keys.Where(a => !_lit.Contains(a)).ToList()) _lights.Remove(gone);
            Column();
            if (BattleSettings.NightTorchesAi) { try { Watchmen(); } catch (Exception e) { Log.Info($"torches: the watch failed: {e.GetType().Name}: {e.Message}"); } }
            CapLights();
            PartyLit = _lit.Count > 0;
        }

        private static bool Pressed(InputKey k) => k != InputKey.Invalid && Input.IsKeyPressed(k);

        /// <summary>The player's key: light or douse.</summary>
        public bool Toggle(Agent a)
        {
            bool now = _lit.Contains(a) ? !Douse(a) : Light(a);
            InformationManager.DisplayMessage(new InformationMessage(now ? "You light a torch." : "You put out your torch."));
            return now;
        }

        public bool Light(Agent a)
        {
            ItemObject torch = Item();
            if (a == null || !a.IsActive() || torch == null) return false;
            if (_lit.Contains(a) && Holds(a)) return true;
            var w = new MissionWeapon(torch, null, null);
            a.EquipWeaponToExtraSlotAndWield(ref w);
            if (PopIn.PopLog.On) PopIn.PopLog.Event("torch", true, a.Position + new Vec3(0f, 0f, 1.4f), 0.6f, 0.3f, 0f);   // (the pop-in gate: a flame lit in a hand, at once)
            if (!Holds(a)) return false;
            _lit.Add(a);
            PartyLit = true;
            return true;
        }

        public bool Douse(Agent a)
        {
            if (a == null || !_lit.Remove(a)) return false;
            if (_lights.TryGetValue(a, out Light l))
            {
                WeakGameEntity e = a.GetWeaponEntityFromEquipmentSlot(EquipmentIndex.ExtraWeaponSlot);
                if (e.IsValid) e.RemoveComponent(l);
                _lights.Remove(a);
            }
            if (a.IsActive() && Holds(a))
            {
                if (PopIn.PopLog.On) PopIn.PopLog.Event("torch", false, a.Position + new Vec3(0f, 0f, 1.4f), 0.6f, 0.3f, 0f);
                a.RemoveEquippedWeapon(EquipmentIndex.ExtraWeaponSlot);
                a.WieldInitialWeapons();
            }
            return true;
        }

        private static bool Holds(Agent a)
        {
            MissionWeapon w = a.Equipment[EquipmentIndex.ExtraWeaponSlot];
            return !w.IsEmpty && w.Item != null && w.Item.StringId == "torch";
        }

        /// <summary>One man in N of the escort column after dark; all out by day and in a fight.</summary>
        private void Column()
        {
            Party.PartyPresence presence = Party.PartyPresence.Instance;
            if (presence == null || ColumnHeld) return;
            int every = BattleSettings.TorchColumnEvery;
            bool want = Night && every > 0 && Mission.Mode != MissionMode.Battle;
            List<Agent> men = presence.PlayerMen.Where(a => a != Mission.MainAgent && a.IsHuman).ToList();
            for (int i = 0; i < men.Count; i++)
            {
                Agent a = men[i];
                if (Camp.PlayerCamp.Instance?.IsSentry(a) == true) continue;   // (night_torches_ai: the camp's watch keeps its own torch)
                bool bearer = want && i % every == every / 2;
                if (bearer && !_lit.Contains(a)) Light(a);
                else if (!bearer && _lit.Contains(a)) Douse(a);
            }
        }

        private readonly HashSet<Agent> _watch = new HashSet<Agent>();

        /// <summary>night_torches_ai: after dark the guards near the player in a town carry torches (eight at most, the nearest first);
        /// by day, in a town fight, or out of the town they put them out.</summary>
        private void Watchmen()
        {
            Agent me = Mission.MainAgent;
            bool want = Night && me != null && me.IsActive() && Settlement.CurrentSettlement != null && !Interiors.Interiors.IsInside
                        && Mission.Mode != MissionMode.Battle && !(Society.LawLogic.Instance?.InTownFight ?? false);
            foreach (Agent a in _watch.ToList())
            {
                if (want && a.IsActive() && Holds(a)) continue;
                Douse(a);
                _watch.Remove(a);
            }
            if (!want || _watch.Count >= 8) return;
            foreach (Agent g in Mission.Agents.Where(a => a.IsActive() && a.IsHuman && a != me && !_lit.Contains(a) && (a.Position - me.Position).Length < 90f && Society.LawLogic.IsGuard(a))
                         .OrderBy(a => (a.Position - me.Position).LengthSquared).Take(8 - _watch.Count).ToList())
            {
                if (Light(g)) _watch.Add(g);
            }
        }

        /// <summary>Point lights on the nearest torches only.</summary>
        private void CapLights()
        {
            Vec3 eye = Mission.Scene?.LastFinalRenderCameraPosition ?? Vec3.Invalid;
            if (!eye.IsValid && Mission.MainAgent != null) eye = Mission.MainAgent.Position;
            var order = _lit.OrderBy(a => eye.IsValid ? (a.Position - eye).LengthSquared : 0f).ToList();
            for (int i = 0; i < order.Count; i++)
            {
                Agent a = order[i];
                WeakGameEntity e = a.GetWeaponEntityFromEquipmentSlot(EquipmentIndex.ExtraWeaponSlot);
                bool has = _lights.TryGetValue(a, out Light l);
                if (i < LightCap && !has && e.IsValid)
                {
                    l = TaleWorlds.Engine.Light.CreatePointLight(9f);
                    l.LightColor = new Vec3(1f, 0.62f, 0.3f);
                    l.Intensity = 45f;
                    MatrixFrame f = MatrixFrame.Identity;
                    f.origin = new Vec3(0f, 0f, 0.55f);
                    l.Frame = f;
                    e.AddComponent(l);
                    _lights[a] = l;
                }
                else if (i >= LightCap && has)
                {
                    if (e.IsValid) e.RemoveComponent(l);
                    _lights.Remove(a);
                }
            }
        }

        public override void OnAgentRemoved(Agent affected, Agent affector, AgentState state, KillingBlow blow)
        {
            _watch.Remove(affected);
            _lit.Remove(affected);
            _lights.Remove(affected);
        }

        protected override void OnEndMission()
        {
            _lit.Clear();
            _watch.Clear();
            _lights.Clear();
            PartyLit = false;
            ForcedNight = null;
            ColumnHeld = false;
        }

        // ------------------------------------------------------------ D12: torches and spotting

        public static int SpottingAdjusted { get; private set; }

        public static void Apply(Harmony h)
        {
            try
            {
                var target = AccessTools.Method(typeof(DefaultMapVisibilityModel), nameof(DefaultMapVisibilityModel.GetPartySpottingRange));
                h.Patch(target, postfix: new HarmonyMethod(AccessTools.Method(typeof(Torches), nameof(SpottingPostfix))));
                GameplayHost.Patched.Add("DefaultMapVisibilityModel.GetPartySpottingRange (postfix, torches)");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add($"DefaultMapVisibilityModel.GetPartySpottingRange: {e.Message}");
                Log.Info($"torches: FAILED to patch the spotting range: {e.GetType().Name}: {e.Message}");
            }
        }

        private static readonly TextObject TorchText = new TextObject("Torchlight"), DarkText = new TextObject("A dark party");

        /// <summary>A hostile party near the player at night sees it farther when it carries torches, less far when dark.
        /// The engine has no per-target spotting, so the seer's range is scaled while the player is within its reach.</summary>
        private static void SpottingPostfix(MobileParty party, ref ExplainedNumber __result)
        {
            try
            {
                float f = SpottingFactor(party, __result.ResultNumber);
                if (f == 0f) return;
                __result.AddFactor(f, f > 0f ? TorchText : DarkText);
                SpottingAdjusted++;
            }
            catch (Exception)
            {
                // the campaign's own number stands
            }
        }

        /// <summary>The factor added to a party's spotting range (0: none): +0.5 a hostile party near the player sees
        /// it by its torches at night, -0.4 the player's party goes dark. Tests call it directly.</summary>
        public static float SpottingFactor(MobileParty party, float range)
        {
            if (!BattleSettings.TorchSpotting || !BattleSettings.Torches || Mission.Current == null || Instance == null || !Night) return 0f;
            MobileParty main = MobileParty.MainParty;
            if (party == null || main == null || party == main || party.MapFaction == null || !party.MapFaction.IsAtWarWith(main.MapFaction)) return 0f;
            float reach = range * 1.6f;
            if ((party.Position.ToVec2() - main.Position.ToVec2()).LengthSquared > reach * reach) return 0f;
            return PartyLit ? 0.5f : -0.4f;
        }
    }
}
