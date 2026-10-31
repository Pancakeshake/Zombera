// `repair` handler (PLAN §6.1): work and bill scale with the missing-HP fraction. Completion restores
// full HP, or 33% when the piece was Broken (PLAN §7.5 step 6), so the repair target stays reachable.
namespace Zombera.Building
{
    public sealed class RepairJobHandler : ConstructionJobHandlerBase
    {
        public RepairJobHandler(IConstructionJobContext context, ConstructionJobPoster poster)
            : base(context, poster)
        {
        }

        public override ConstructionJobType JobType => ConstructionJobType.Repair;

        public override string TypeId => ConstructionJobSpec.RepairTypeId;
    }
}
