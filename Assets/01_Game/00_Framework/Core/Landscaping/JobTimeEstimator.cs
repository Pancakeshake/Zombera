// One-call job estimate: volume -> workAmount -> wall time -> real time.
namespace Zombera.Landscaping
{
    public readonly struct JobTimeEstimate
    {
        public readonly float WorkGameMinutes;
        public readonly float WallGameHours;
        public readonly float RealMinutes;

        public JobTimeEstimate(float workGameMinutes, float wallGameHours, float realMinutes)
        {
            WorkGameMinutes = workGameMinutes;
            WallGameHours = wallGameHours;
            RealMinutes = realMinutes;
        }
    }

    public static class JobTimeEstimator
    {
        public static JobTimeEstimate Estimate(float cutM3, float fillM3, LandscapeOp op,
                                               float stoneFraction, CrewMember[] crew, float rain01 = 0f)
        {
            float work = WorkRates.WorkAmountGameMinutes(cutM3, fillM3, op, stoneFraction);
            float wall = WorkRates.WallGameHours(work, crew, rain01);
            return new JobTimeEstimate(work, wall, WorkRates.RealMinutesForGameHours(wall));
        }
    }
}
