// Structural classification half of HousePlanExtractor: only DIRECT children of the generator's containers
// (Floors/<Level>, Walls/External, Walls/Internal) are structural parts. Kit-prefab descendants are decoration.

using System;

namespace Zombera.Interiors
{
    public static partial class HousePlanExtractor
    {
        private enum StructuralContainer
        {
            None,
            FloorLevel,
            Exterior,
            Interior,
        }

        /// <summary>Which structural container owns this path directly, or None for the containers/descendants.</summary>
        private static StructuralContainer ClassifyStructuralParent(string path)
        {
            if (string.IsNullOrEmpty(path)) return StructuralContainer.None;

            var slash = path.LastIndexOf('/');
            if (slash < 0) return StructuralContainer.None;

            var parent = path.Substring(0, slash);
            if (parent == "Walls/External") return StructuralContainer.Exterior;
            if (parent == "Walls/Internal") return StructuralContainer.Interior;
            return IsFloorLevelFolder(parent) ? StructuralContainer.FloorLevel : StructuralContainer.None;
        }

        /// <summary>True for exactly "Floors/&lt;level folder&gt;", not for sub-objects inside a floor cell.</summary>
        private static bool IsFloorLevelFolder(string parent)
        {
            const string prefix = "Floors/";
            if (!parent.StartsWith(prefix, StringComparison.Ordinal)) return false;

            var levelName = parent.Substring(prefix.Length);
            return levelName.Length > 0 && levelName.IndexOf('/') < 0;
        }

        /// <summary>Non-wall pieces that legitimately sit directly under a structural container.</summary>
        private static bool IsIgnoredStructuralName(string name) =>
            name.StartsWith("Foundation_L", StringComparison.Ordinal)
            || name.StartsWith("Parapet_", StringComparison.Ordinal)
            || name.StartsWith("FuseBox_", StringComparison.Ordinal)
            || name.StartsWith("Ceiling_", StringComparison.Ordinal);
    }
}
