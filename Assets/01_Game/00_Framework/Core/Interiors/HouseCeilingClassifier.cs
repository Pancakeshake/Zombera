// Owns the rule that tells ceiling geometry apart from the rest of a baked storey chunk, so the cutaway can
// render the focus storey's cap ShadowsOnly instead of covering the interior with a beige slab.
// Pure: path-string parsing only, no UnityEngine.Object and no allocation.

namespace Zombera.Interiors
{
    /// <summary>
    /// The generator hangs every ceiling unit under a top-level "Ceilings" folder
    /// ("Ceilings/Ground Floor/Ceiling_Bedroom_L0_3_0/SM_Floor"). The chunk bake keeps that folder in the
    /// storey chunk whose level matches the unit, and leaves it empty for levels that have no cap, so the
    /// folder segment is the whole rule. A leaf named "SM_Floor" is a floor when it sits under "Floors" and a
    /// ceiling when it sits under "Ceilings", which is why the name alone is never used.
    /// </summary>
    public static class HouseCeilingClassifier
    {
        private const char Separator = '/';
        private const string CeilingFolder = "Ceilings";

        /// <summary>
        /// True when a '/'-separated hierarchy path (with or without the chunk instance root in front)
        /// contains a "Ceilings" segment. Null/empty and every other folder are false.
        /// </summary>
        public static bool IsCeiling(string hierarchyPathOrName)
        {
            if (string.IsNullOrEmpty(hierarchyPathOrName)) return false;

            var start = 0;
            while (start < hierarchyPathOrName.Length)
            {
                var end = hierarchyPathOrName.IndexOf(Separator, start);
                if (end < 0) end = hierarchyPathOrName.Length;
                if (SegmentEquals(hierarchyPathOrName, start, end, CeilingFolder)) return true;
                start = end + 1;
            }

            return false;
        }

        private static bool SegmentEquals(string path, int start, int end, string value) =>
            end - start == value.Length
            && string.CompareOrdinal(path, start, value, 0, value.Length) == 0;
    }
}
