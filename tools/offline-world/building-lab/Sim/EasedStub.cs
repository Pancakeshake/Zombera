// EasedStub.cs — LAB STUB, not the product curve.
//
// PLAN §6.2 says dtWork = gameMinutes × (1 + 1.0 × Eased(level)) × fatigue, where Eased is Squad Jobs'
// curve. Squad Jobs does not exist in this worktree, so the lab substitutes this clearly-named
// smoothstep stub: t = level/maxLevel, Eased = t²(3−2t). At level 0 it is exactly 0, which is the
// level the construction scenario pins (30 game-min = 25 real s at timeScale 1). Any number produced
// at level > 0 is a stub number and is labelled as such in the report.
namespace Zombera.BuildingLab.Sim
{
    public static class EasedStub
    {
        public const string Description = "LAB STUB smoothstep(level/maxLevel), not Squad Jobs' curve";

        public static float Eased(int level, int maxLevel)
        {
            if (maxLevel <= 0 || level <= 0) return 0f;
            if (level >= maxLevel) return 1f;
            float t = level / (float)maxLevel;
            return t * t * (3f - 2f * t);
        }
    }
}
