// Named, observable guards for defensive checks on the landscaping hot path.
//
// A guard never swallows a problem silently: it records the name of the path that fired so the probe can
// put guard=<name> in its report, and the caller keeps running only when the alternative would be a
// NullReferenceException in the middle of a dig. The probe reads Last/Count after every tick.

namespace Zombera.Landscaping
{
    public static class LandscapeGuards
    {
        /// <summary>Name of the most recent guard that fired, or null when none has.</summary>
        public static string Last { get; private set; }

        /// <summary>How many guards have fired since the last Reset.</summary>
        public static int Count { get; private set; }

        public static void Fire(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                name = "unnamed";
            }

            Last = name;
            Count++;
        }

        public static void Reset()
        {
            Last = null;
            Count = 0;
        }
    }
}
