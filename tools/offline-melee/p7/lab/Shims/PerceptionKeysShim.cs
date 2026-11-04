// Minimal PerceptionKeys stand-in: WitnessRules' key math compiles offline; the packed values match
// LIVE's stable-key ranges closely enough for classification tests (keys are opaque here).
namespace Zombera.Perception
{
    public static class PerceptionKeys
    {
        public static long Person(int personId)
        {
            return 0x4000_0000_0000_0000L | (uint)personId;
        }

        public static long Unit(int instanceId)
        {
            return 0x2000_0000_0000_0000L | (uint)instanceId;
        }
    }
}
