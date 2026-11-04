#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.City
{
    /// <summary>
    ///     Axis-aligned rectangle subtraction for the lot painter's layered sub-zones:
    ///     a later zone is stamped over an earlier one, so the earlier zone's visible
    ///     surface is its rect minus every later opaque rect.
    /// </summary>
    internal static class CityLotRectDifference
    {
        /// <summary>
        ///     The parts of <paramref name="rect" /> not covered by any of <paramref name="cuts" />.
        ///     One subtraction yields at most four axis-aligned parts (left, right, bottom and
        ///     top strips), and zero-area parts are dropped, so a fully covered rect yields none.
        /// </summary>
        internal static List<Rect> SubtractAll(Rect rect, IReadOnlyList<Rect> cuts)
        {
            var parts = new List<Rect>(4) { rect };
            if (cuts == null)
                return parts;

            for (var i = 0; i < cuts.Count; i++)
                Subtract(parts, cuts[i]);
            return parts;
        }

        /// <summary>
        ///     Replaces every rect in <paramref name="parts" /> with the pieces left after removing
        ///     <paramref name="cut" />. Rects that do not overlap are left untouched.
        /// </summary>
        internal static void Subtract(List<Rect> parts, Rect cut)
        {
            if (parts == null || parts.Count == 0)
                return;

            // Walk backwards: the replacement parts are appended past the current index, so a
            // part created by a subtraction is never subtracted from again in the same pass.
            for (var i = parts.Count - 1; i >= 0; i--)
            {
                var rect = parts[i];
                if (!Overlaps(rect, cut))
                    continue;

                parts.RemoveAt(i);
                AddRemainder(parts, rect, cut);
            }
        }

        private static void AddRemainder(List<Rect> parts, Rect rect, Rect cut)
        {
            var xMin = Mathf.Max(rect.xMin, cut.xMin);
            var xMax = Mathf.Min(rect.xMax, cut.xMax);
            var yMin = Mathf.Max(rect.yMin, cut.yMin);
            var yMax = Mathf.Min(rect.yMax, cut.yMax);

            AddIfSpanning(parts, Rect.MinMaxRect(rect.xMin, rect.yMin, xMin, rect.yMax));
            AddIfSpanning(parts, Rect.MinMaxRect(xMax, rect.yMin, rect.xMax, rect.yMax));
            AddIfSpanning(parts, Rect.MinMaxRect(xMin, rect.yMin, xMax, yMin));
            AddIfSpanning(parts, Rect.MinMaxRect(xMin, yMax, xMax, rect.yMax));
        }

        private static void AddIfSpanning(List<Rect> parts, Rect rect)
        {
            if (rect.width > 0f && rect.height > 0f)
                parts.Add(rect);
        }

        private static bool Overlaps(Rect a, Rect b) =>
            a.xMin < b.xMax && a.xMax > b.xMin && a.yMin < b.yMax && a.yMax > b.yMin;
    }
}
#endif
