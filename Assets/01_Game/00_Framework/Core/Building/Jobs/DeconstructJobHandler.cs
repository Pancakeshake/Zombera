// `deconstruct` handler (PLAN §6.1): 0.5 x the current tier's build minutes, no materials reserved,
// and a 50%-of-current-tier refund rounded down per material when the work finishes (PLAN §4.5).
namespace Zombera.Building
{
    public sealed class DeconstructJobHandler : ConstructionJobHandlerBase
    {
        public DeconstructJobHandler(IConstructionJobContext context, ConstructionJobPoster poster)
            : base(context, poster)
        {
        }

        public override ConstructionJobType JobType => ConstructionJobType.Deconstruct;

        public override string TypeId => ConstructionJobSpec.DeconstructTypeId;
    }
}
