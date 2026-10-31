// `build` handler (PLAN §6.1): the placement job. Work is the def's tier build minutes; the first
// tick takes the full tier cost once, and completion turns the site into a Complete structure.
namespace Zombera.Building
{
    public sealed class BuildJobHandler : ConstructionJobHandlerBase
    {
        public BuildJobHandler(IConstructionJobContext context, ConstructionJobPoster poster)
            : base(context, poster)
        {
        }

        public override ConstructionJobType JobType => ConstructionJobType.Build;

        public override string TypeId => ConstructionJobSpec.BuildTypeId;
    }
}
