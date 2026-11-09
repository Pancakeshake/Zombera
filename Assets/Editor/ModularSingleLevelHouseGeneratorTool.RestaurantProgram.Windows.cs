#if UNITY_EDITOR
namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>The reference's ring windows: front 0..2 and 7..9, back 19/20/25, left 28..34.</summary>
        private static bool RestaurantWindows(GenerationPlan plan, int level, int segmentIndex,
            int levelWidth, int levelDepth)
        {
            if (level != 0 || levelWidth != 14 || levelDepth != 12)
                return false;
            return segmentIndex == 0 || segmentIndex == 1 || segmentIndex == 2 ||
                   segmentIndex == 7 || segmentIndex == 8 || segmentIndex == 9 ||
                   segmentIndex == 19 || segmentIndex == 20 || segmentIndex == 25 ||
                   (segmentIndex >= 28 && segmentIndex <= 34);
        }

        /// <summary>The four reference cut-edge windows; every other owned/cut seam stays solid.</summary>
        private static bool RestaurantCutWindow(int level, (int ix, int iz) owned, (int ix, int iz) cut) =>
            level == 0 &&
            ((owned == (10, 3) && cut == (11, 3)) ||
             (owned == (10, 4) && cut == (11, 4)) ||
             (owned == (12, 7) && cut == (12, 6)) ||
             (owned == (13, 7) && cut == (13, 6)));
    }
}
#endif
