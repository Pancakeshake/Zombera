// Scope: the forced-labour column whitelist and work-speed multiplier.
namespace Zombera.Prison
{
    /// <summary>Pure forced-labour rules.</summary>
    public static class LabourRules
    {
        /// <summary>True only for the exact, case-sensitive column ids "haul" and "farm".</summary>
        public static bool IsColumnAllowed(string columnId)
        {
            return columnId == "haul" || columnId == "farm";
        }

        /// <summary>Prisoner work speed: the body multiplier times the labour multiplier.</summary>
        public static float WorkMultiplier(float bodyMultiplier, PrisonTuning t)
        {
            return bodyMultiplier * t.LabourWorkMultiplier;
        }
    }
}
