// Unity-free ground selection: prefer the highest surface the body may step onto, never a surface above it.
namespace Zombera.Riding
{
    /// <summary>
    ///     Picks one ground height from a caller-filtered set. Candidates are unordered; the highest at or
    ///     below <c>referenceY + maxStepUp</c> wins, and when every candidate is above that ceiling the lowest
    ///     candidate is returned instead so an isolated roof cannot leave the body without a surface.
    /// </summary>
    public static class GroundPick
    {
        /// <summary>
        ///     Chooses a height from <paramref name="heights" />. Returns false only when
        ///     <paramref name="count" /> is zero (or the buffer is null). The caller must already have removed
        ///     the body's own colliders, its rider and every other unit from the list.
        /// </summary>
        public static bool Choose(
            float[] heights,
            int count,
            float referenceY,
            float maxStepUp,
            out float chosen)
        {
            chosen = 0f;
            if (heights == null || count <= 0) return false;

            if (count > heights.Length) count = heights.Length;
            if (count == 0) return false;

            var ceiling = referenceY + maxStepUp;
            var highest = float.NegativeInfinity;
            var lowest = float.PositiveInfinity;
            var foundBelowCeiling = false;

            for (var i = 0; i < count; i++)
            {
                var height = heights[i];
                if (height < lowest) lowest = height;
                if (height > ceiling) continue;

                if (!foundBelowCeiling || height > highest)
                {
                    highest = height;
                    foundBelowCeiling = true;
                }
            }

            chosen = foundBelowCeiling ? highest : lowest;
            return true;
        }
    }
}
