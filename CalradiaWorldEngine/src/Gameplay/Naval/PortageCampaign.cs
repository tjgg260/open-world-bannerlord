using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.GameComponents;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Naval;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// Portage in the campaign: what Portage's "not yet" listed (tools/re/NAVAL_WISHLIST.md 1.3-1.5), each on its own
    /// switch. A hauling party is the player while PortageBehavior.Hauling, or an AI party in <see cref="AiHauling"/>.
    /// <list type="bullet">
    /// <item><b>naval_portage_speed</b>: on land a hauling party moves at <see cref="BattleSettings.PortageSpeed"/> of its
    /// pace ("Hauling ships"), so AI pursuers judge it right (a postfix on DefaultPartySpeedCalculatingModel's final speed,
    /// which War Sails' speed model calls, as the roads and the mud).</item>
    /// <item><b>naval_portage_launch</b>: a hauling party launches its ships at any shore in
    /// <see cref="LaunchHours"/> h -- they are at hand. (War Sails' NavalDLCPartyTransitionModel gives a party with no
    /// anchor 48 h; hauling clears the anchor. It does not call its base model, so the postfix is on it.)</item>
    /// <item><b>naval_portage_damage</b>: a hauling party beaten in a land battle has its hauled ships knocked about
    /// (each loses 15-35 % of its hit points, never below 10 %): native land battles ignore ships.</item>
    /// <item><b>naval_portage_tracks</b>: hauled ships leave drag marks: the tracks a hauling party lays (MapTracksCampaign
    /// Behavior's pool) live three times as long, are never skipped, show larger and read "Drag marks".</item>
    /// <item><b>naval_ai_portage</b>: AI parties haul. An AI party on land, all of whose ships qualify (Portage.Eligible:
    /// light, shallow hulls), that wants to go by water (DesiredAiNavigationType naval) while its parked fleet lies more
    /// than <see cref="AiHaulDistance"/> map units away takes its ships along instead of waiting for the fleet to come
    /// round: its anchor cleared, the ships kept, until it is at sea again. Saved (the parties' ids).</item>
    /// </list>
    /// </summary>
    public class PortageCampaignBehavior : CampaignBehaviorBase
    {
        public const float LaunchHours = 1f, AiHaulDistance = 20f;

        private static readonly HashSet<MobileParty> AiHauling = new HashSet<MobileParty>();
        private List<string> _saved = new List<string>();

        public static int AiStarted { get; private set; }

        /// <summary>The player hauling, or an AI party hauling.</summary>
        public static bool IsHauling(MobileParty p) =>
            p != null && (p == MobileParty.MainParty ? PortageBehavior.Hauling && BattleSettings.Portage : BattleSettings.NavalAiPortage && AiHauling.Contains(p));

        public override void RegisterEvents()
        {
            CampaignEvents.HourlyTickPartyEvent.AddNonSerializedListener(this, OnHourlyTickParty);
            CampaignEvents.MapEventEnded.AddNonSerializedListener(this, OnMapEventEnded);
            CampaignEvents.MobilePartyDestroyed.AddNonSerializedListener(this, (p, _) => AiHauling.Remove(p));
        }

        public override void SyncData(IDataStore dataStore)
        {
            if (dataStore.IsSaving) _saved = AiHauling.Where(p => p.IsActive).Select(p => p.StringId).ToList();
            dataStore.SyncData("cwe_portage_ai", ref _saved);
            if (dataStore.IsLoading)
            {
                AiHauling.Clear();
                foreach (string id in _saved ?? new List<string>())
                {
                    MobileParty p = MobileParty.All.FirstOrDefault(x => x.StringId == id);
                    if (p != null) AiHauling.Add(p);
                }
            }
        }

        /// <summary>A new or loaded game starts with no AI party hauling (a load sets them again in SyncData).</summary>
        internal static void Reset() => AiHauling.Clear();

        private static bool AllEligible(MobileParty p) => p.Ships.Count > 0 && p.Ships.All(s => Portage.Eligible(s, out _));

        private void OnHourlyTickParty(MobileParty p)
        {
            if (!BattleSettings.NavalAiPortage || p == null || p == MobileParty.MainParty) return;
            try
            {
                if (AiHauling.Contains(p))
                {
                    // Afloat again (it launched), or no longer able to: the haul is over.
                    if (!p.IsActive || p.IsCurrentlyAtSea || p.Ships.Count == 0) AiHauling.Remove(p);
                    return;
                }
                if (!p.IsActive || p.IsCurrentlyAtSea || p.CurrentSettlement != null || p.MapEvent != null || p.Army != null || p.IsTransitionInProgress) return;
                if (p.DesiredAiNavigationType != MobileParty.NavigationType.Naval || !p.Anchor.IsValid || !AllEligible(p)) return;
                if (p.Anchor.Position.Distance(p.Position) <= AiHaulDistance) return;   // the fleet comes round soon enough
                p.Anchor.ResetPosition();   // (never parked on land: no anchor while the ships travel with the party)
                AiHauling.Add(p);
                AiStarted++;
                if (AiStarted <= 20) Log.Info($"portage: {p.Name} hauls its {p.Ships.Count} ships overland toward the water");
            }
            catch (Exception e) { Log.Info($"portage: {p?.Name} hauling check failed: {e.GetType().Name}: {e.Message}"); }
        }

        private void OnMapEventEnded(MapEvent ev)
        {
            if (!BattleSettings.NavalPortageDamage || ev == null || ev.IsNavalMapEvent || ev.WinningSide == BattleSideEnum.None) return;
            MapEventSide beaten = ev.WinningSide == BattleSideEnum.Attacker ? ev.DefenderSide : ev.AttackerSide;
            foreach (MapEventParty mp in beaten.Parties.ToList())
            {
                MobileParty p = mp.Party?.MobileParty;
                if (!IsHauling(p)) continue;
                var hurt = new List<string>();
                foreach (Ship s in p.Ships.ToList())
                {
                    float before = s.HitPoints;
                    float hit = s.MaxHitPoints * (0.15f + MBRandom.RandomFloat * 0.2f);
                    s.HitPoints = Math.Max(s.MaxHitPoints * 0.1f, before - hit);
                    hurt.Add($"{s.Name} {before:F0} -> {s.HitPoints:F0}");
                }
                if (hurt.Count == 0) continue;
                Log.Info($"portage: {p.Name} beaten while hauling -- {string.Join(", ", hurt)}");
                if (p == MobileParty.MainParty)
                    InformationManager.DisplayMessage(new InformationMessage("The hauled ships were knocked about in the fighting: their hulls are damaged.", Colors.Red));
            }
        }
    }

    /// <summary>The model postfixes of PortageCampaignBehavior (speed, launch time, drag marks).</summary>
    internal static class PortagePatches
    {
        private static readonly TextObject HaulingText = new TextObject("{=!}Hauling ships");
        private static readonly TextObject DragTitle = new TextObject("{=!}Drag marks");
        private static readonly TextObject DragLine = new TextObject("{=!}A ship was hauled overland here.");
        private static readonly HashSet<Track> DragTracks = new HashSet<Track>();

        public static void Apply(Harmony h)
        {
            if (BattleSettings.NavalPortageSpeed)
                Patch(h, AccessTools.Method(typeof(DefaultPartySpeedCalculatingModel), nameof(DefaultPartySpeedCalculatingModel.CalculateFinalSpeed)), postfix: nameof(SpeedPostfix));
            if (BattleSettings.NavalPortageLaunch)
                Patch(h, AccessTools.Method(AccessTools.TypeByName("NavalDLC.GameComponents.NavalDLCPartyTransitionModel"), "GetTransitionTimeForEmbarking"), postfix: nameof(LaunchPostfix));
            if (BattleSettings.NavalPortageTracks)
            {
                Type pool = AccessTools.Inner(typeof(MapTracksCampaignBehavior), "TrackPool");
                Patch(h, pool == null ? null : AccessTools.Method(pool, "RequestTrack"), postfix: nameof(RequestTrackPostfix));
                Patch(h, pool == null ? null : AccessTools.Method(pool, "ReleaseTrack"), prefix: nameof(ReleaseTrackPrefix));
                Patch(h, AccessTools.Method(typeof(DefaultMapTrackModel), nameof(DefaultMapTrackModel.GetTrackLife)), postfix: nameof(LifePostfix));
                Patch(h, AccessTools.Method(typeof(DefaultMapTrackModel), nameof(DefaultMapTrackModel.GetSkipTrackChance)), postfix: nameof(SkipPostfix));
                Patch(h, AccessTools.Method(typeof(DefaultMapTrackModel), nameof(DefaultMapTrackModel.TrackTitle)), postfix: nameof(TitlePostfix));
                Patch(h, AccessTools.Method(typeof(DefaultMapTrackModel), nameof(DefaultMapTrackModel.GetTrackScale)), postfix: nameof(ScalePostfix));
                Patch(h, AccessTools.Method(typeof(DefaultMapTrackModel), nameof(DefaultMapTrackModel.GetTrackDescription)), postfix: nameof(DescriptionPostfix));
            }
        }

        private static void Patch(Harmony h, System.Reflection.MethodBase target, string prefix = null, string postfix = null)
        {
            string what = target == null ? (prefix ?? postfix) : $"{target.DeclaringType?.Name}.{target.Name}";
            try
            {
                if (target == null) throw new MissingMethodException(what);
                h.Patch(target, prefix: prefix == null ? null : new HarmonyMethod(typeof(PortagePatches), prefix),
                    postfix: postfix == null ? null : new HarmonyMethod(typeof(PortagePatches), postfix));
                GameplayHost.Patched.Add($"{what} (portage)");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add($"{what} (portage): {e.Message}");
                Log.Info($"portage: FAILED to patch {what}: {e.GetType().Name}: {e.Message}");
            }
        }

        private static void SpeedPostfix(MobileParty mobileParty, ref ExplainedNumber __result)
        {
            try
            {
                if (mobileParty == null || mobileParty.IsCurrentlyAtSea || !PortageCampaignBehavior.IsHauling(mobileParty)) return;
                __result.AddFactor(Math.Max(0.05f, BattleSettings.PortageSpeed) - 1f, HaulingText);
            }
            catch (Exception) { }
        }

        private static void LaunchPostfix(MobileParty mobileParty, ref CampaignTime __result)
        {
            if (PortageCampaignBehavior.IsHauling(mobileParty) && __result.ToHours > PortageCampaignBehavior.LaunchHours)
                __result = CampaignTime.Hours(PortageCampaignBehavior.LaunchHours);
        }

        private static void RequestTrackPostfix(MobileParty party, Track __result)
        {
            if (__result != null && PortageCampaignBehavior.IsHauling(party)) DragTracks.Add(__result);
        }

        private static void ReleaseTrackPrefix(Track track)
        {
            if (track != null) DragTracks.Remove(track);   // (the pool reuses it for any party next)
        }

        private static void LifePostfix(MobileParty mobileParty, ref int __result)
        {
            if (PortageCampaignBehavior.IsHauling(mobileParty)) __result *= 3;
        }

        private static void SkipPostfix(MobileParty mobileParty, ref float __result)
        {
            if (PortageCampaignBehavior.IsHauling(mobileParty)) __result = 0f;
        }

        private static void TitlePostfix(Track track, ref TextObject __result)
        {
            if (track != null && DragTracks.Contains(track)) __result = DragTitle;
        }

        private static void ScalePostfix(Track track, ref float __result)
        {
            if (track != null && DragTracks.Contains(track)) __result *= 1.6f;
        }

        private static void DescriptionPostfix(Track track, ref IEnumerable<(TextObject, string)> __result)
        {
            if (track != null && DragTracks.Contains(track)) __result = (__result ?? Enumerable.Empty<(TextObject, string)>()).Concat(new[] { (DragLine, "") });
        }
    }
}
