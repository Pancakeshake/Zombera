#if UNITY_EDITOR
namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>
        ///     Front 0..6 and 9..15, back 16..27, west 32..41. The east wall stays solid
        ///     (its only opening is the staff door 45).
        /// </summary>
        private static bool GymWindows(GenerationPlan plan, int level, int segmentIndex,
            int levelWidth, int levelDepth)
        {
            if (level != 0 || levelWidth != 16 || levelDepth != 11)
                return false;
            return segmentIndex <= 6 || (segmentIndex >= 9 && segmentIndex <= 27) ||
                   (segmentIndex >= 32 && segmentIndex <= 41);
        }
    }
}
#endif
