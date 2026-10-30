// Per-star cooldown step and the memory re-raise rule.
namespace Zombera.Wanted
{
    public static class CooldownModel
    {
        public static float StepSeconds(int starsBeingLeft, WantedTuning tuning)
        {
            if (tuning == null || tuning.CooldownSecondsByStar == null || tuning.CooldownSecondsByStar.Length == 0) return 0f;
            int index = starsBeingLeft;
            if (index < 1) return 0f;
            if (index >= tuning.CooldownSecondsByStar.Length) index = tuning.CooldownSecondsByStar.Length - 1;
            return tuning.CooldownSecondsByStar[index];
        }

        public static int MemoryRaiseStars(int previousStars)
        {
            int raised = previousStars - 1;
            return raised < 1 ? 1 : raised;
        }
    }
}
