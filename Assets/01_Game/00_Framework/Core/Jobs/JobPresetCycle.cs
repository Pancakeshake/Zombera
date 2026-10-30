// The one preset click order: Builder -> Scavenger -> Guard -> Medic -> All-rounder -> Suggested.
// Custom is a player edit, never a stop in the cycle; a later click starts over at Builder.
namespace Zombera.Jobs
{
    public static class JobPresetCycle
    {
        public static readonly JobPreset[] Order =
        {
            JobPreset.Builder,
            JobPreset.Scavenger,
            JobPreset.Guard,
            JobPreset.Medic,
            JobPreset.AllRounder,
            JobPreset.Suggested
        };

        public static JobPreset Next(JobPreset current)
        {
            for (var i = 0; i < Order.Length; i++)
            {
                if (Order[i] == current)
                {
                    return Order[(i + 1) % Order.Length];
                }
            }

            return Order[0];
        }
    }
}
