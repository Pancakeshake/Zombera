// The one speed formula: game minutes times skill ease times the fatigue needs multiplier.
namespace Zombera.Jobs
{
    public static class WorkSpeed
    {
        public static float DtWork(float gameMinutes, int level, float fatigue, ISkillCurve curve)
        {
            if (gameMinutes <= 0f)
            {
                return 0f;
            }

            var skillCurve = curve ?? DefaultSkillCurve.Instance;
            var skillMultiplier = 1f + skillCurve.Eased(level);
            return gameMinutes * skillMultiplier * FatigueModel.NeedsMultiplier(fatigue);
        }
    }
}
