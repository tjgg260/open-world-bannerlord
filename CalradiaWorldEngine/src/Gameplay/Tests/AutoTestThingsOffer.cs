using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Knowledge;
using CalradiaWorldEngine.Gameplay.Patches;
using CalradiaWorldEngine.Gameplay.Save;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.MapNotificationTypes;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:things_offer_save (HOTFIX row 18, 2026-11-13): an offer a rider carries, over a save and a load, twice in one run --
        /// first as shipped (couriers_offers_saved=0: the load should drop it, the defect), then with the switch set for the rest of
        /// the run (BattleSettings.Override, as set: does; it should be kept, rebuilt and shown). The test makes each offer: a lord
        /// taken into the player's party (TakePrisonerAction) and a ransom offer for him posted through native's own notice call
        /// (CampaignInformationManager.NewMapNoticeAdded), which the game's courier prefix takes off native and gives a rider. In the
        /// same step, before any tick lets the rider ride, the game is saved; then the main menu, the load, the world, and the rider's
        /// arrival (up to 4 min).
        /// </summary>
        private IEnumerable<float> ThingsOfferSave()
        {
            const string Key = "couriers_offers_saved";
            string was = BattleSettings.Raw(Key);
            Record($"  {Key} as the run started: {was ?? "unset (0)"}");
            try
            {
                foreach (bool fix in new[] { false, true })
                {
                    BattleSettings.Override(Key, fix ? "1" : "0");
                    Record($"-- arm {(fix ? "B, couriers_offers_saved=1" : "A, as shipped (couriers_offers_saved=0)")}");
                    foreach (float w in OfferOverLoad(fix)) yield return w;
                }
            }
            finally { BattleSettings.Override(Key, was); }
            Check(WorldRunning(), "world running");
        }

        private IEnumerable<float> OfferOverLoad(bool fix)
        {
            string arm = fix ? "B" : "A";
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            Check(k != null && Couriers.On, $"{arm}: the couriers are on (messengers {BattleSettings.Messengers}, knowledge {k != null})");
            if (k == null || !Couriers.On) yield break;
            Vec2 me = MobileParty.MainParty.Position.ToVec2();
            // The nearest lord at least 60 map units away, so the rider has a road to ride: a lord at the player's own gate gave a rider who arrived in 16 s, before the load's wait was over
            // (the "still on his way after the load" race, 15-11 runs); the nearest lord of all when none is that far.
            var held = Hero.AllAliveHeroes
                .Where(h => h.IsLord && h.Clan != null && h.Clan != Clan.PlayerClan && !h.IsPrisoner && !h.IsChild && !h.IsFactionLeader &&
                            h.PartyBelongedTo == null && h.CurrentSettlement != null && h != Hero.MainHero)
                .OrderBy(h => (h.CurrentSettlement.Position.ToVec2() - me).LengthSquared).ToList();
            Hero lord = held.FirstOrDefault(h => (h.CurrentSettlement.Position.ToVec2() - me).Length >= 60f) ?? held.FirstOrDefault();
            Check(lord != null, $"{arm}: a lord to hold: {lord?.Name} of {lord?.Clan?.Name} at {lord?.CurrentSettlement?.Name}");
            if (lord == null) yield break;
            string lordId = lord.StringId;
            TakePrisonerAction.Apply(PartyBase.MainParty, lord);
            Check(lord.IsPrisoner, $"{arm}: {lord.Name} held in the player's party");
            var before = new HashSet<int>(k.Errands.Select(e => e.Id));
            int sent = Couriers.Sent;
            Campaign.Current.CampaignInformationManager.NewMapNoticeAdded(
                new RansomOfferMapNotification(lord, new TextObject($"{lord.Name}'s kin offer a ransom for him (things_offer_save {arm}).")));
            Couriers.Errand rider = k.Errands.FirstOrDefault(e => e.Kind == "notice" && !before.Contains(e.Id));
            Check(rider != null && Couriers.Sent > sent, $"{arm}: a rider carries the offer (errand #{rider?.Id}, from {rider?.From}, party {rider?.Party})");
            if (rider == null) yield break;
            int riderId = rider.Id;
            Record($"  {arm}: kept with the errand: offer {rider.Offer ?? "none"} {rider.OfferA} '{rider.OfferText}'");
            if (fix) Check(rider.Offer == "Ransom" && rider.OfferA == lordId, $"{arm}: the offer is kept with the rider's errand");
            // Saved in this same step: no tick has moved the rider yet.
            string name = "cwe_test_offer_" + Guid.NewGuid().ToString("N").Substring(0, 8);
            Check(SaveService.SaveAs(name), $"{arm}: save as {name}");
            for (int i = 0; i < 60 && SaveService.IsSaving; i++) yield return 0.5f;
            Check(MBSaveLoad.IsSaveGameFileExists(name), $"{arm}: saved");
            GameplayPatches.AllowEndOpenWorld = true;
            Record($"  {arm}: ending the game (to the main menu)");
            MBGameManager.EndGame();
            for (int i = 0; i < 120 && !(Game.Current == null && GameStateManager.Current?.ActiveState is InitialState); i++) yield return 0.5f;
            GameplayPatches.AllowEndOpenWorld = false;
            Check(Game.Current == null, $"{arm}: back at the main menu");
            var loaded = MBSaveLoad.LoadSaveGameData(name);
            Check(loaded != null && loaded.Successful, $"{arm}: loaded {name}");
            if (loaded == null || !loaded.Successful) yield break;
            MBGameManager.StartNewGame(new SandBox.SandBoxGameManager(loaded));
            Mission old = _world;
            for (int i = 0; i < 400 && !(OpenWorldCampaignContext.Current != null && OpenWorldCampaignContext.Current.Mission != old && OpenWorldCampaignContext.Current.Mission.MainAgent != null && OpenWorldCampaignContext.Current.Mission.CurrentTime > 10f); i++) yield return 0.5f;
            if (OpenWorldCampaignContext.Current != null) _world = OpenWorldCampaignContext.Current.Mission;
            Check(_world != old && _world?.MainAgent != null, $"{arm}: the world opened again after the load");
            for (int i = 0; i < 10; i++) yield return 0.5f;
            k = KnowledgeBehavior.Instance;
            rider = k?.Errands.FirstOrDefault(e => e.Id == riderId);
            InformationData carried = Couriers.CarriedOffer(rider);
            bool kept = carried is RansomOfferMapNotification r && r.CaptiveHero?.StringId == lordId && carried.IsValid();
            Record($"  {arm}: after the load: errand #{riderId} {(rider == null ? "gone" : $"there, slot {rider.Notice}, offer {rider.Offer ?? "none"}")}; " +
                   $"rebuilt {Couriers.OffersRebuilt}, lapsed {Couriers.OffersLapsed}; carried {carried?.GetType().Name ?? "nothing"}");
            Check(rider != null, $"{arm}: the rider is still on his way after the load");
            // R3 and R4 (11-14): after a load the world holds the campaign's time for about a minute, and the rebuild runs on the first campaign tick, so the notice slot is rebuilt only then (the log
            // shows "carried offer(s) rebuilt" at the arrival's tick): what is read here is the errand's saved offer, and the rebuild and the shown offer are read at the arrival below.
            if (fix) Check(rider != null && rider.Offer != null, $"{arm}: the errand still holds the ransom offer for {lord.Name} after the load (saved, not yet rebuilt: {(kept ? "rebuilt" : "waits for the first tick")})");
            else Check(!kept, $"{arm}: as shipped the load drops the offer (the defect, HOTFIX row 18)");
            // His arrival: the offer shown (native's notice replayed), or nothing.
            int arrivals = Couriers.Arrivals;
            for (int i = 0; i < 480 && k != null && k.Errands.Any(e => e.Id == riderId); i++) yield return 0.5f;
            bool arrived = k != null && !k.Errands.Any(e => e.Id == riderId);
            bool shown = Couriers.LastReport.StartsWith("an offer from") && Couriers.LastReport.Contains(nameof(RansomOfferMapNotification));
            Record($"  {arm}: the rider {(arrived ? "arrived" : "not arrived in 240 s")}; arrivals {arrivals} -> {Couriers.Arrivals}; last: {Couriers.LastReport}");
            if (arrived)
            {
                if (fix) Check(shown && Couriers.OffersRebuilt >= 1, $"{arm}: his arrival shows the offer (rebuilt {Couriers.OffersRebuilt}, lapsed {Couriers.OffersLapsed})");
                else Check(!shown, $"{arm}: as shipped his arrival shows nothing");
            }
            Check(MBSaveLoad.DeleteSaveGame(name) && !MBSaveLoad.IsSaveGameFileExists(name), $"{arm}: test save {name} deleted");
        }
    }
}
