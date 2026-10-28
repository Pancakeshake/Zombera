// Picks the exterior wall edges of one storey that face the camera (the "walls down" set) from the baked
// floor plan. Plan-local XZ only; outward normals come from the occupancy on either side of each edge.

using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Interiors
{
    public struct HouseEdgeRef
    {
        public int storey;
        public bool vertical;
        public int line;
        public int span;
    }

    public static class CutawayWallSelector
    {
        /// <summary>
        /// Fills <paramref name="results"/> with the exterior edges of <paramref name="storey"/> whose outward
        /// normal dotted with the normalised XZ camera forward is below <paramref name="threshold"/>.
        /// Returns the count; allocation-free.
        /// </summary>
        public static int SelectCameraFacing(
            HousePlanData plan,
            int storey,
            Vector3 cameraForwardLocal,
            float threshold,
            List<HouseEdgeRef> results)
        {
            if (results == null) return 0;
            results.Clear();
            if (plan == null || !plan.InStorey(storey)) return 0;

            var forwardX = cameraForwardLocal.x;
            var forwardZ = cameraForwardLocal.z;
            var lengthSquared = forwardX * forwardX + forwardZ * forwardZ;
            if (lengthSquared < 1e-8f) return 0;

            var inverseLength = 1f / Mathf.Sqrt(lengthSquared);
            forwardX *= inverseLength;
            forwardZ *= inverseLength;

            SelectAxis(plan, storey, true, forwardX, threshold, results);
            SelectAxis(plan, storey, false, forwardZ, threshold, results);
            return results.Count;
        }

        /// <summary>Adds the camera-facing exterior edges of one plan axis; the twins differ only by axis.</summary>
        private static void SelectAxis(
            HousePlanData plan,
            int storey,
            bool vertical,
            float forward,
            float threshold,
            List<HouseEdgeRef> results)
        {
            var lineCount = vertical ? plan.width : plan.depth;
            var spanCount = vertical ? plan.depth : plan.width;
            for (var line = 0; line <= lineCount; line++)
            for (var span = 0; span < spanCount; span++)
            {
                if (!IsCameraFacingEdge(plan, storey, vertical, line, span, forward, threshold)) continue;
                results.Add(new HouseEdgeRef { storey = storey, vertical = vertical, line = line, span = span });
            }
        }

        private static bool IsCameraFacingEdge(
            HousePlanData plan,
            int storey,
            bool vertical,
            int line,
            int span,
            float forward,
            float threshold)
        {
            if (vertical)
            {
                if (!plan.IsExteriorVEdge(storey, line, span)) return false;
                if (plan.GetVEdge(storey, line, span) == HouseEdgeKind.None) return false;

                var outwardX = plan.IsOccupied(storey, line, span) ? -1f : 1f;
                return outwardX * forward < threshold;
            }

            if (!plan.IsExteriorHEdge(storey, line, span)) return false;
            if (plan.GetHEdge(storey, line, span) == HouseEdgeKind.None) return false;

            var outwardZ = plan.IsOccupied(storey, span, line) ? -1f : 1f;
            return outwardZ * forward < threshold;
        }
    }
}
