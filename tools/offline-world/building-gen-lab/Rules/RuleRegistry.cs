using System.Collections.Generic;

namespace Zombera.BuildingGenLab
{
    /// <summary>
    ///     The stable rule order. The CLI prints PASS/FAIL in exactly this order, and the control table is
    ///     compared against it, so a rule can never be registered without a control.
    /// </summary>
    public static class RuleRegistry
    {
        public static List<IPlanRule> All(PlanDeterministicRule deterministic)
        {
            var rules = new List<IPlanRule>();
            rules.AddRange(PlanWideRules.All(deterministic));
            rules.AddRange(GridRules.All());
            rules.AddRange(InteriorWallRules.All());
            rules.AddRange(ArchRules.All());
            rules.AddRange(ReachabilityRules.All());
            rules.AddRange(DoorWindowRules.All());
            rules.AddRange(PerimeterRules.All());
            rules.AddRange(StairRules.All());
            return rules;
        }

        public static PlanDeterministicRule NewDeterministic() => new();
    }
}
