// The single master switch for hunger, thirst, weight and their effects. It lands off.
namespace Zombera.Needs
{
    public static class NeedsSwitch
    {
        public const bool DefaultEnabled = false;

        /// <summary>
        ///     Turns body simulation on for the session. Read at startup from FarmWorldHost's serialized
        ///     field; a probe or a test may also set it directly.
        /// </summary>
        public static bool Enabled { get; set; } = DefaultEnabled;

        /// <summary>Restores the shipped default so one test cannot leak the switch into the next.</summary>
        public static void ResetForTests()
        {
            Enabled = DefaultEnabled;
        }

        /// <summary>The pure advance gate: off, or no time, means SquadBodyService does nothing.</summary>
        public static bool ShouldAdvance(double hours)
        {
            return Enabled && hours > 0.0;
        }
    }
}
