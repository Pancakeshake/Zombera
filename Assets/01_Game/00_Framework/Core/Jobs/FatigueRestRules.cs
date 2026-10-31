// Pure resting rule shared by schedule sleep and the fatigue stop: a Sleep slot rests as it always has, and a
// fatigue-stopped member rests in any slot so the default Any schedule can recover instead of standing at 1.0.
// Orders, movement, fighting, a combat hold and direct control all keep a member out of rest.
namespace Zombera.Jobs
{
    public static class FatigueRestRules
    {
        public static bool IsResting(
            bool inSleepSlot,
            bool fatigueStopped,
            bool hasManualOrder,
            bool isMoving,
            bool isFighting,
            bool isHeldForCombat,
            bool isDirectlyControlled)
        {
            if (hasManualOrder || isMoving || isFighting || isHeldForCombat || isDirectlyControlled)
            {
                return false;
            }

            return inSleepSlot || fatigueStopped;
        }
    }
}
