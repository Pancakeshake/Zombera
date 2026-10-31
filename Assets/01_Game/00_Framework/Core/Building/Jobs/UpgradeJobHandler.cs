// `upgrade` handler (PLAN §6.1): in-place tier +1 on the same StructureId. Work is the delta between
// the two tiers' build minutes; completion preserves the HP fraction (PLAN §4.5).
namespace Zombera.Building
{
    public sealed class UpgradeJobHandler : ConstructionJobHandlerBase
    {
        public UpgradeJobHandler(IConstructionJobContext context, ConstructionJobPoster poster)
            : base(context, poster)
        {
        }

        public override ConstructionJobType JobType => ConstructionJobType.Upgrade;

        public override string TypeId => ConstructionJobSpec.UpgradeTypeId;
    }
}
