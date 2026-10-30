// Travel-cost seam shared by the NavMesh adapter and the offline lab.
namespace Zombera.Jobs
{
    public readonly struct TravelEstimate
    {
        public static readonly TravelEstimate Unreachable = new TravelEstimate(0f, 0f, false);

        public float Meters { get; }
        public float Seconds { get; }
        public bool Reachable { get; }

        public TravelEstimate(float meters, float seconds, bool reachable)
        {
            Meters = meters;
            Seconds = seconds;
            Reachable = reachable;
        }
    }

    public interface IJobTravelCost
    {
        TravelEstimate Estimate(long workerId, JobVec2 from, JobVec2 to);
    }
}
