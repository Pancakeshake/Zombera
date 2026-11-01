// The one speed formula: game minutes times skill ease times the fatigue needs multiplier times the
// worker's body multiplier. A body value that cannot mean a rate (NaN, infinite, negative) counts as 1.
namespace Zombera.Jobs
{
    public static class WorkSpeed
    {
        public static float DtWork(
            float gameMinutes,
            int level,
            float fatigue,
            ISkillCurve curve,
            float bodyMultiplier)
        {
            if (gameMinutes <= 0f)
            {
                return 0f;
            }

            var skillCurve = curve ?? DefaultSkillCurve.Instance;
            var skillMultiplier = 1f + skillCurve.Eased(level);
            return gameMinutes * skillMultiplier * FatigueModel.NeedsMultiplier(fatigue) *
                BodyOrOne(bodyMultiplier);
        }

        private static float BodyOrOne(float bodyMultiplier) =>
            float.IsNaN(bodyMultiplier) || float.IsInfinity(bodyMultiplier) || bodyMultiplier < 0f
                ? 1f
                : bodyMultiplier;
    }
}
