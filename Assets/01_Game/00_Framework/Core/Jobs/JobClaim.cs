// One worker's reservation on a job, including the work point the handler asked for.
namespace Zombera.Jobs
{
    public readonly struct JobClaim
    {
        public JobId Id { get; }
        public JobVec2 WorkPoint { get; }
        public float Radius { get; }

        public JobClaim(JobId id, JobVec2 workPoint, float radius)
        {
            Id = id;
            WorkPoint = workPoint;
            Radius = radius;
        }
    }
}
