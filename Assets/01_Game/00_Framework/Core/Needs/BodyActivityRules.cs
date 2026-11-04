// Which burn band an hour uses. Pure so the offline lab can prove the choice without Unity.
namespace Zombera.Needs
{
    public static class BodyActivityRules
    {
        /// <summary>
        ///     Work while the unit holds a job, Average while it is moving, otherwise Rest. The caller
        ///     supplies the two facts because only the Unity host can read a job claim or a move target.
        /// </summary>
        public static BodyActivity Choose(bool hasJob, bool isMoving)
        {
            if (hasJob)
            {
                return BodyActivity.Work;
            }

            return isMoving ? BodyActivity.Average : BodyActivity.Rest;
        }
    }
}
