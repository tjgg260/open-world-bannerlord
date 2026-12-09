// WorldClock.Now() reads CampaignTicker.Hour (LivingWorld.cs, a MissionLogic: game code). The tests call WorldClock.At and the
// pure helpers only; this stand-in lets WorldClock.cs compile unchanged.
namespace CalradiaWorldEngine
{
    public class CampaignTicker
    {
        public static float Hour;
    }
}
