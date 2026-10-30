// Light-registry seam used by the night rule (a lit spot lets an outdoor job run alone).
namespace Zombera.Jobs
{
    public interface IJobLightQuery
    {
        bool IsLit(JobVec2 position);
    }
}
